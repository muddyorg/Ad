using System.Text;
using AdSkip.Core;
using Android.AccessibilityServices;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Views.Accessibility;
using Android.Widget;

namespace AdSkip.App.Services;

[Service(
    Name = "com.losti.adskip.AdSkipAccessibilityService",
    Permission = "android.permission.BIND_ACCESSIBILITY_SERVICE",
    Exported = true,
    Label = "@string/accessibility_service_label")]
[IntentFilter(new[] { "android.accessibilityservice.AccessibilityService" })]
[MetaData("android.accessibilityservice", Resource = "@xml/accessibility_service_config")]
public class AdSkipAccessibilityService : AccessibilityService
{
    public static volatile bool IsConnected;

    private const long FreshWindowMs = 5000;
    private const long ScanBurstAfterWindowMs = 15000;
    private const long IdlePollMs = 700;
    private const long ScanIntervalMs = 150;
    private const long GuardPollMs = 320;
    private const int MaxTraversalNodes = 320;
    private const int MaxTraversalDepth = 28;

    private Handler? _handler;
    private bool _scanScheduled;
    private long _nextScanDueMs;
    private long _scanBurstUntilMs;
    private string _foregroundPackage = string.Empty;
    private string _lastMainPackage = string.Empty;
    private long _lastForegroundChangeMs;
    private long _adContextUntilMs;
    private long _jumpGuardUntilMs;
    private long _lastClickMs;
    private string _lastClickKey = string.Empty;
    private long _lastAdSeenLogMs;
    private long _lastDumpMs;
    private long _splashDialogUntilMs;
    private long _splashDialogEventMs;
    private string _splashDialogPkg = string.Empty;
    private long _lastSplashTapMs;
    private long _lastWindowDumpMs;
    private long _lastDialogCancelMs;
    private bool _returningFromAd;
    private string _pendingJumpTarget = string.Empty;
    private long _pendingJumpDeadlineMs;
    private int _pendingJumpBacks;

    private static long NowMs => SystemClock.ElapsedRealtime();

    protected override void OnServiceConnected()
    {
        base.OnServiceConnected();
        _handler = new Handler(Looper.MainLooper!);
        _scanScheduled = false;
        _nextScanDueMs = 0;
        IsConnected = true;
        AdSkipStore.AddLog("system", "服务已启动", "无障碍服务已连接，打开任意 App 即可生效");
        ScheduleScan(50);
    }

    public override void OnInterrupt()
    {
    }

    public override bool OnUnbind(Intent? intent)
    {
        IsConnected = false;
        _scanScheduled = false;
        _nextScanDueMs = 0;
        return base.OnUnbind(intent);
    }

    public override void OnDestroy()
    {
        IsConnected = false;
        _scanScheduled = false;
        _nextScanDueMs = 0;
        _handler?.RemoveCallbacksAndMessages(null);
        _handler = null;
        base.OnDestroy();
    }

    public override void OnAccessibilityEvent(AccessibilityEvent? e)
    {
        if (e is null || _handler is null) return;

        long now = NowMs;
        string pkg = e.PackageName ?? string.Empty;
        string eventText = CollectEventText(e);
        bool eventShake = AdRules.IsShakeAdMarker(eventText);
        bool eventAd = eventShake || AdRules.IsAdContextMarker(eventText);

        if (e.EventType == EventTypes.WindowStateChanged)
        {
            string winCls = e.ClassName?.ToString() ?? string.Empty;
            Android.Util.Log.Debug("AdSkipScan", $"win pkg={pkg} cls={winCls}");
            if (winCls.Contains("Splash", StringComparison.OrdinalIgnoreCase))
            {
                _splashDialogUntilMs = now + 1500;
                _splashDialogEventMs = now;
                _splashDialogPkg = pkg;
                Android.Util.Log.Debug("AdSkipScan", $"SPLASH_WINDOW cls={winCls}");
            }
            HandleWindowChanged(pkg, eventShake, eventAd, now);
        }
        else if (e.EventType == EventTypes.WindowContentChanged)
        {
            if (eventShake) MarkShakeAd(now);
            if (eventAd)
            {
                _adContextUntilMs = Math.Max(_adContextUntilMs, now + 1800);
                _scanBurstUntilMs = Math.Max(_scanBurstUntilMs, now + 1200);
            }
            if (now <= _scanBurstUntilMs || now <= _jumpGuardUntilMs || eventAd)
            {
                ScheduleScan(70);
            }
        }
    }

    private void HandleWindowChanged(string pkg, bool eventShake, bool eventAd, long now)
    {
        if (string.IsNullOrEmpty(pkg)) pkg = _foregroundPackage;
        bool pkgChanged = !string.Equals(pkg, _foregroundPackage, StringComparison.Ordinal);

        if (pkgChanged)
        {
            _foregroundPackage = pkg;
            _lastForegroundChangeMs = now;
            _lastClickKey = string.Empty;
            _adContextUntilMs = 0;

            if (pkg != PackageName)
            {
                if (_returningFromAd && !string.Equals(pkg, _pendingJumpTarget, StringComparison.Ordinal))
                {
                    // 已经回到原来的 App
                    _returningFromAd = false;
                    _pendingJumpTarget = string.Empty;
                }

                bool isTarget = AdRules.ShouldGuardJumpTarget(pkg);
                if (isTarget && now <= _jumpGuardUntilMs && AdSkipStore.ShakeGuardEnabled && !_returningFromAd)
                {
                    BeginJumpReturn(pkg, now);
                }
                else if (!isTarget && !AdRules.IsSystemDialogPackage(pkg))
                {
                    _lastMainPackage = pkg;
                }
            }
        }

        _scanBurstUntilMs = Math.Max(_scanBurstUntilMs, now + (pkgChanged ? ScanBurstAfterWindowMs : 2500));
        if (eventShake) MarkShakeAd(now);
        else if (eventAd) _adContextUntilMs = Math.Max(_adContextUntilMs, now + 1800);
        ScheduleScan(60);
    }

    private void MarkShakeAd(long now)
    {
        _adContextUntilMs = Math.Max(_adContextUntilMs, now + 4000);
        if (AdSkipStore.ShakeGuardEnabled)
        {
            _jumpGuardUntilMs = Math.Max(_jumpGuardUntilMs, now + 10000);
        }
        _scanBurstUntilMs = Math.Max(_scanBurstUntilMs, now + 2500);
    }

    private void ScheduleScan(long delayMs)
    {
        if (_handler is null) return;
        long delay = Math.Max(30, delayMs);
        long due = NowMs + delay;
        if (_scanScheduled)
        {
            // 已有更早或同样早的排期就不动；否则取消旧排期，抢占为更早执行
            if (due >= _nextScanDueMs) return;
            _handler.RemoveCallbacks(RunScheduledScan);
        }
        _scanScheduled = true;
        _nextScanDueMs = due;
        _handler.PostDelayed(RunScheduledScan, delay);
    }

    private void RunScheduledScan()
    {
        _scanScheduled = false;
        long now = NowMs;
        try
        {
            RunScan(now);
        }
        catch (Exception ex)
        {
            AdSkipStore.AddLog("system", "扫描异常", ex.GetType().Name + ": " + ex.Message);
        }

        now = NowMs;
        if (now <= _jumpGuardUntilMs)
        {
            ScheduleScan(GuardPollMs);
        }
        else if (now <= _scanBurstUntilMs)
        {
            ScheduleScan(ScanIntervalMs);
        }
        else if (IsScreenInteractive() && IsPollableForeground(_foregroundPackage))
        {
            // 兜底：广告可能晚于窗口切换出现，或只是同窗口内容变化（事件文本不含“广告”），
            // 只要前台是普通 App 就保持低频轮询，广告页特征出现时会自动切回高频。
            ScheduleScan(IdlePollMs);
        }
    }

    private bool IsPollableForeground(string? pkg)
    {
        if (string.IsNullOrEmpty(pkg)) return false;
        if (string.Equals(pkg, PackageName, StringComparison.Ordinal)) return false;
        if (AdRules.IsSystemDialogPackage(pkg)) return false;
        if (pkg.Contains("launcher", StringComparison.OrdinalIgnoreCase)) return false;
        if (pkg.Contains("screenshot", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private bool IsScreenInteractive()
    {
        try
        {
            var pm = GetSystemService(Context.PowerService) as PowerManager;
            return pm?.IsInteractive ?? true;
        }
        catch
        {
            return true;
        }
    }

    private void RunScan(long now)
    {
        if (string.Equals(_foregroundPackage, PackageName, StringComparison.Ordinal)) return;

        DumpWindowsIfNeeded(now);

        var root = RootInActiveWindow;
        if (root is null)
        {
            if (now - _lastDumpMs >= 100)
            {
                _lastDumpMs = now;
                Android.Util.Log.Debug("AdSkipScan", $"root=null fg={_foregroundPackage}");
            }
            return;
        }

        string rootPkg = root.PackageName ?? _foregroundPackage;
        if (string.Equals(rootPkg, PackageName, StringComparison.Ordinal)) return;

        bool freshWindow = now - _lastForegroundChangeMs <= FreshWindowMs;
        var scan = ScanTree(root, now, freshWindow);

        DumpTicketScan(rootPkg, scan, now);

        if (scan.HasShakeMarker) MarkShakeAd(now);
        if (scan.HasAdContext || scan.HasFullscreenAdImage || scan.HasAdJumpHint || scan.HasShakeMarker)
        {
            // 广告页还在就持续扫描，覆盖广告晚出现、节点延迟加载的情况
            _scanBurstUntilMs = Math.Max(_scanBurstUntilMs, now + 1500);
        }
        if (scan.HasAdContext && (scan.HasFullscreenAdImage || scan.HasAdJumpHint || scan.HasShakeMarker)
            && now - _lastAdSeenLogMs >= 2000)
        {
            _lastAdSeenLogMs = now;
            Android.Util.Log.Info("AdSkip", $"ad page pkg={rootPkg} best={(scan.BestCandidate is { } seen ? seen.Label + "/" + seen.Kind : "-")}");
        }
        if (scan.HasAdContext)
        {
            _adContextUntilMs = Math.Max(_adContextUntilMs, now + 1800);
        }

        if (AdSkipStore.ShakeGuardEnabled && now <= _jumpGuardUntilMs
            && scan.IsExternalOpenDialog && scan.CancelCandidates.Count > 0)
        {
            TryCancelExternalOpen(scan, rootPkg, now);
        }

        // 启动页（SplashAdDialog 等）不暴露给无障碍树：在窗口出现后约 250ms 按实测锚点坐标点击右上角“跳过”胶囊。
        // 已有节点候选时优先走节点点击，不做坐标点击。
        if (AdSkipStore.SplashSkipEnabled && now <= _splashDialogUntilMs
            && string.Equals(_splashDialogPkg, rootPkg, StringComparison.Ordinal)
            && now - _splashDialogEventMs >= 50 && now - _splashDialogEventMs <= 1200
            && now - _lastSplashTapMs >= 2500
            && (scan.BestCandidate is null || scan.BestNode is null))
        {
            var anchor = AdRules.GetSplashDialogSkipAnchor(rootPkg);
            if (anchor is { } a)
            {
                int sw = Math.Max(1, Resources?.DisplayMetrics?.WidthPixels ?? 1080);
                int sh = Math.Max(1, Resources?.DisplayMetrics?.HeightPixels ?? 2400);
                int x = (int)(sw * a.X);
                int y = (int)(sh * a.Y);
                if (TapCenter(new Bounds(x - 1, y - 1, x + 1, y + 1)))
                {
                    _lastSplashTapMs = now;
                    Android.Util.Log.Info("AdSkip", $"splash tap pkg={rootPkg} x={x} y={y}");
                }
            }
        }

        if (AdSkipStore.SplashSkipEnabled && scan.BestCandidate is { } best && scan.BestNode is not null)
        {
            TryClickCandidate(best, scan.BestNode, rootPkg, now);
        }
    }

    private TreeScanResult ScanTree(AccessibilityNodeInfo root, long now, bool freshWindow)
    {
        var result = new TreeScanResult();
        var rawCandidates = new List<RawCandidate>();
        var allText = new StringBuilder(512);
        int sw = Math.Max(1, Resources?.DisplayMetrics?.WidthPixels ?? 1080);
        int sh = Math.Max(1, Resources?.DisplayMetrics?.HeightPixels ?? 2400);
        var stack = new Stack<(AccessibilityNodeInfo Node, int Depth)>();
        stack.Push((root, 0));
        int visited = 0;

        while (stack.Count > 0 && visited < MaxTraversalNodes)
        {
            var (node, depth) = stack.Pop();
            visited++;

            try
            {
                if (node.VisibleToUser)
                {
                    string text = node.Text ?? string.Empty;
                    string desc = node.ContentDescription ?? string.Empty;

                    if (text.Length > 0) AppendMarkerText(text, allText, result);
                    if (desc.Length > 0) AppendMarkerText(desc, allText, result);

                    // 临时诊断：记录节点结构（定位 12306 启动页的跳过按钮）
                    if (result.DebugNodes.Count < 60)
                    {
                        bool dbgClick = false;
                        try { dbgClick = node.Clickable; } catch { }
                        if (text.Length > 0 || desc.Length > 0 || dbgClick)
                        {
                            var db = GetBounds(node);
                            string cls = string.Empty;
                            try
                            {
                                cls = node.ClassName?.ToString() ?? string.Empty;
                                int dot = cls.LastIndexOf('.');
                                if (dot >= 0 && dot + 1 < cls.Length) cls = cls[(dot + 1)..];
                            }
                            catch
                            {
                                // 忽略
                            }
                            string t = text.Replace('\n', ' ').Replace('|', '/');
                            string d = desc.Replace('\n', ' ').Replace('|', '/');
                            if (t.Length > 40) t = t[..40];
                            if (d.Length > 40) d = d[..40];
                            result.DebugNodes.Add($"{db.Left},{db.Top},{db.Right},{db.Bottom}|{(dbgClick ? "C" : "-")}|{cls}|{t}|{d}");
                        }
                    }

                    // 自绘“跳过”文字的无障碍节点：文字和描述都为空，只能靠位置 + 广告页上下文识别
                    if (text.Length == 0 && desc.Length == 0 && result.UnlabeledClickables.Count < 12)
                    {
                        bool nodeClickable = false;
                        try { nodeClickable = node.Clickable; } catch { }
                        if (nodeClickable)
                        {
                            var ub = GetBounds(node);
                            if (ub.Width > 0 && ub.Height > 0)
                            {
                                result.UnlabeledClickables.Add(new UnlabeledCandidate(node, ub));
                            }
                        }
                    }

                    // 全屏广告图：可点击、描述含“广告”、覆盖屏幕 70% 以上
                    if (!result.HasFullscreenAdImage && desc.Contains("广告", StringComparison.Ordinal))
                    {
                        bool imgClickable = false;
                        string imgCls = string.Empty;
                        try
                        {
                            imgClickable = node.Clickable;
                            imgCls = node.ClassName?.ToString() ?? string.Empty;
                        }
                        catch
                        {
                            // 忽略
                        }
                        if (imgClickable && imgCls.Contains("Image", StringComparison.OrdinalIgnoreCase))
                        {
                            var fb = GetBounds(node);
                            if (fb.Area >= (long)sw * sh * 7 / 10) result.HasFullscreenAdImage = true;
                        }
                    }

                    if (AdRules.IsCancelLabel(text) || AdRules.IsCancelLabel(desc))
                    {
                        var cancelBounds = GetBounds(node);
                        if (cancelBounds.Width > 0 && cancelBounds.Height > 0 && result.CancelCandidates.Count < 12)
                        {
                            result.CancelCandidates.Add(new CancelCandidate(string.IsNullOrEmpty(text) ? desc : text, node, cancelBounds));
                        }
                    }

                    if ((!string.IsNullOrEmpty(text) || !string.IsNullOrEmpty(desc)) && rawCandidates.Count < 48)
                    {
                        var kind = AdRules.ClassifyLabel(text);
                        if (kind == SkipLabelKind.None) kind = AdRules.ClassifyLabel(desc);
                        if (kind != SkipLabelKind.None)
                        {
                            rawCandidates.Add(new RawCandidate(text, desc, node, GetBounds(node)));
                        }
                    }
                }

                if (depth < MaxTraversalDepth)
                {
                    int count = node.ChildCount;
                    for (int i = count - 1; i >= 0; i--)
                    {
                        AccessibilityNodeInfo? child = null;
                        try
                        {
                            child = node.GetChild(i);
                        }
                        catch
                        {
                            // 忽略已失效节点
                        }
                        if (child is not null) stack.Push((child, depth + 1));
                    }
                }
            }
            catch
            {
                // 单个节点异常不影响整体扫描
            }
        }

        string combinedText = allText.ToString();
        if (AdRules.IsExternalOpenDialogText(combinedText)) result.IsExternalOpenDialog = true;

        bool adContext = result.HasAdContext || now <= _adContextUntilMs;
        bool strongAdContext = result.HasStrongAdSignal;

        foreach (var rc in rawCandidates)
        {
            var candidate = AdRules.Decide(rc.Text, rc.Description, rc.Bounds, sw, sh, adContext, freshWindow, strongAdContext);
            if (candidate is null) continue;

            if (result.BestCandidate is null
                || candidate.Value.Priority > result.BestCandidate.Value.Priority
                || (candidate.Value.Priority == result.BestCandidate.Value.Priority
                    && candidate.Value.Bounds.Area < result.BestCandidate.Value.Bounds.Area))
            {
                result.BestCandidate = candidate;
                result.BestNode = rc.Node;
            }
        }

        // 明确的开屏广告页：有广告上下文，并且出现全屏广告图 / 上滑跳转提示 / 倒计时 / 摇一摇特征之一
        bool pageIsSplashAd = adContext
                              && (strongAdContext || result.HasShakeMarker || result.HasFullscreenAdImage || result.HasAdJumpHint);
        if (pageIsSplashAd)
        {
            foreach (var uc in result.UnlabeledClickables)
            {
                if (!AdRules.IsUnlabeledCornerSkip(uc.Bounds, sw, sh, true)) continue;
                var candidate = new SkipCandidate(SkipLabelKind.UnlabeledCorner, 50, "右上角无文字按钮", uc.Bounds);
                if (result.BestCandidate is null
                    || candidate.Priority > result.BestCandidate.Value.Priority
                    || (candidate.Priority == result.BestCandidate.Value.Priority
                        && candidate.Bounds.Area < result.BestCandidate.Value.Bounds.Area))
                {
                    result.BestCandidate = candidate;
                    result.BestNode = uc.Node;
                }
            }
        }

        return result;
    }

    private static void AppendMarkerText(string text, StringBuilder allText, TreeScanResult result)
    {
        if (text.Length > 160) text = text[..160];
        if (allText.Length < 1600) allText.Append(text).Append(' ');
        if (AdRules.IsShakeAdMarker(text)) result.HasShakeMarker = true;
        if (AdRules.IsAdContextMarker(text)) result.HasAdContext = true;
        if (AdRules.IsStrongAdSignal(text)) result.HasStrongAdSignal = true;
        if (AdRules.IsAdJumpHint(text)) result.HasAdJumpHint = true;
    }

    // 临时诊断：窗口切换后 20 秒内每 100ms 输出节点结构
    private void DumpTicketScan(string pkg, TreeScanResult scan, long now)
    {
        if (now - _lastForegroundChangeMs > 20000) return;
        if (now - _lastDumpMs < 100) return;
        _lastDumpMs = now;

        var sb = new StringBuilder();
        sb.Append("pkg=").Append(pkg)
          .Append(" ad=").Append(scan.HasAdContext ? 1 : 0)
          .Append(" full=").Append(scan.HasFullscreenAdImage ? 1 : 0)
          .Append(" hint=").Append(scan.HasAdJumpHint ? 1 : 0)
          .Append(" strong=").Append(scan.HasStrongAdSignal ? 1 : 0)
          .Append(" fresh=").Append(now - _lastForegroundChangeMs <= FreshWindowMs ? 1 : 0)
          .Append(" best=").Append(scan.BestCandidate is { } b ? b.Label + "/" + b.Kind : "-")
          .Append('\n');
        foreach (var d in scan.DebugNodes) sb.Append(d).Append('\n');

        string text = sb.ToString();
        const int chunk = 3500;
        for (int i = 0; i < text.Length; i += chunk)
        {
            Android.Util.Log.Debug("AdSkipScan", text.Substring(i, Math.Min(chunk, text.Length - i)));
        }
    }

    private static string DiagTrim(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        s = s.Replace('\n', ' ').Replace('\r', ' ').Replace('|', '/');
        return s.Length > 40 ? s[..40] : s;
    }

    // 临时诊断：SplashAdDialog 窗口出现后枚举所有窗口的节点结构
    private void DumpWindowsIfNeeded(long now)
    {
        if (now > _splashDialogUntilMs) return;
        if (now - _lastWindowDumpMs < 350) return;
        _lastWindowDumpMs = now;

        var sb = new StringBuilder();
        try
        {
            var wins = Windows;
            sb.Append("windows=").Append(wins?.Count ?? 0).Append('\n');
            if (wins is not null)
            {
                foreach (var w in wins)
                {
                    var r = w.Root;
                    if (r is null)
                    {
                        sb.Append($"  w type={w.Type} layer={w.Layer} root=null\n");
                        continue;
                    }
                    string title = string.Empty;
                    try { title = w.Title ?? string.Empty; } catch { }
                    sb.Append($"  w type={w.Type} layer={w.Layer} title={title} root={r.ClassName} pkg={r.PackageName}\n");
                    var st = new Stack<(AccessibilityNodeInfo Node, int Depth)>();
                    st.Push((r, 0));
                    int n = 0;
                    while (st.Count > 0 && n < 60)
                    {
                        var (node, d) = st.Pop();
                        n++;
                        try
                        {
                            if (node.VisibleToUser)
                            {
                                string t = node.Text ?? string.Empty;
                                string ds = node.ContentDescription ?? string.Empty;
                                bool ck = false;
                                try { ck = node.Clickable; } catch { }
                                string cls = node.ClassName?.ToString() ?? string.Empty;
                                if (t.Length > 0 || ds.Length > 0 || ck || cls.Contains("Image", StringComparison.OrdinalIgnoreCase) || cls.Contains("Button", StringComparison.OrdinalIgnoreCase))
                                {
                                    var b = GetBounds(node);
                                    sb.Append($"    {b.Left},{b.Top},{b.Right},{b.Bottom}|{(ck ? "C" : "-")}|{cls}|{DiagTrim(t)}|{DiagTrim(ds)}\n");
                                }
                            }
                            if (d < 20)
                            {
                                int c = node.ChildCount;
                                for (int k = c - 1; k >= 0; k--)
                                {
                                    var ch = node.GetChild(k);
                                    if (ch is not null) st.Push((ch, d + 1));
                                }
                            }
                        }
                        catch
                        {
                            // 忽略
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            sb.Append("ex ").Append(ex.Message);
        }

        string text = sb.ToString();
        const int chunk = 3000;
        for (int i = 0; i < text.Length; i += chunk)
        {
            Android.Util.Log.Debug("AdSkipScan", text.Substring(i, Math.Min(chunk, text.Length - i)));
        }
    }

    private void TryClickCandidate(SkipCandidate best, AccessibilityNodeInfo node, string pkg, long now)
    {
        string key = pkg + "|" + best.Label;
        if (now - _lastClickMs < 300) return;
        if (key == _lastClickKey && now - _lastClickMs < 900) return;

        bool clicked = ClickNode(node);
        if (!clicked) clicked = TapCenter(best.Bounds);
        if (!clicked) return;

        _lastClickMs = now;
        _lastClickKey = key;
        _adContextUntilMs = Math.Max(_adContextUntilMs, now + 1800);
        _scanBurstUntilMs = Math.Max(_scanBurstUntilMs, now + 700);

        if (AdSkipStore.ShakeGuardEnabled)
        {
            // 刚关闭的开屏/弹窗很可能是摇一摇广告：短时间内防止它把用户带走
            _jumpGuardUntilMs = Math.Max(_jumpGuardUntilMs, now + 2500);
        }

        AdSkipStore.IncrementSkipCount();
        string action = best.Kind switch
        {
            SkipLabelKind.StrongSkip => "跳过广告",
            SkipLabelKind.PlainSkip => "跳过开屏",
            SkipLabelKind.UnlabeledCorner => "跳过开屏",
            _ => "关闭广告",
        };
        AdSkipStore.AddLog(pkg, action, $"点击“{best.Label}”");
        Android.Util.Log.Info("AdSkip", $"clicked pkg={pkg} kind={best.Kind} label={best.Label}");
    }

    private void TryCancelExternalOpen(TreeScanResult scan, string pkg, long now)
    {
        if (now - _lastDialogCancelMs < 1200) return;

        CancelCandidate target = default;
        bool found = false;
        foreach (var c in scan.CancelCandidates)
        {
            if (!found || c.Bounds.Area < target.Bounds.Area)
            {
                target = c;
                found = true;
            }
        }
        if (!found) return;

        bool clicked = ClickNode(target.Node);
        if (!clicked) clicked = TapCenter(target.Bounds);
        if (!clicked) return;

        _lastDialogCancelMs = now;
        _lastClickMs = now;
        _lastClickKey = "dialog-cancel";
        _scanBurstUntilMs = Math.Max(_scanBurstUntilMs, now + 900);
        _jumpGuardUntilMs = Math.Max(_jumpGuardUntilMs, now + 1500);

        AdSkipStore.IncrementBlockedCount();
        AdSkipStore.AddLog(pkg, "取消外部跳转", $"点击“{target.Label}”，阻止离开 {_lastMainPackage}");
        ShowToast("已拦截摇一摇跳转");
    }

    private void BeginJumpReturn(string targetPkg, long now)
    {
        _returningFromAd = true;
        _pendingJumpTarget = targetPkg;
        _pendingJumpBacks = 0;
        _pendingJumpDeadlineMs = now + 1800;

        string targetName = AdRules.GetJumpTargetName(targetPkg) ?? targetPkg;
        string source = string.IsNullOrEmpty(_lastMainPackage) ? "原应用" : _lastMainPackage;
        AdSkipStore.IncrementBlockedCount();
        AdSkipStore.AddLog(targetPkg, "拦截摇一摇跳转", $"{targetName} 被自动拉起，正在返回 {source}");
        ShowToast($"已拦截{targetName}跳转，正在返回…");
        _handler?.PostDelayed(PerformBackForJump, 260);
    }

    private void PerformBackForJump()
    {
        if (!_returningFromAd) return;

        long now = NowMs;
        if (now > _pendingJumpDeadlineMs || _pendingJumpBacks >= 2
            || !string.Equals(_foregroundPackage, _pendingJumpTarget, StringComparison.Ordinal))
        {
            _returningFromAd = false;
            _pendingJumpTarget = string.Empty;
            return;
        }

        _pendingJumpBacks++;
        PerformGlobalAction(GlobalAction.Back);
        _handler?.PostDelayed(PerformBackForJump, 600);
    }

    private static bool ClickNode(AccessibilityNodeInfo node)
    {
        AccessibilityNodeInfo? current = node;
        for (int i = 0; current is not null && i < 5; i++, current = current.Parent)
        {
            try
            {
                if (current.Clickable && current.Enabled
                    && current.PerformAction(Android.Views.Accessibility.Action.Click))
                {
                    return true;
                }
            }
            catch
            {
                // 继续尝试父节点
            }
        }

        try
        {
            return node.PerformAction(Android.Views.Accessibility.Action.Click);
        }
        catch
        {
            return false;
        }
    }

    private bool TapCenter(Bounds bounds)
    {
        if (_handler is null || bounds.Width <= 0 || bounds.Height <= 0) return false;
        try
        {
            var path = new Android.Graphics.Path();
            path.MoveTo(bounds.CenterX, bounds.CenterY);
            var stroke = new GestureDescription.StrokeDescription(path, 0, 60);
            var builder = new GestureDescription.Builder();
            builder.AddStroke(stroke);
            var gesture = builder.Build();
            if (gesture is null) return false;
            return DispatchGesture(gesture, new NoopGestureCallback(), _handler);
        }
        catch
        {
            return false;
        }
    }

    private static Bounds GetBounds(AccessibilityNodeInfo node)
    {
        try
        {
            var rect = new Rect();
            node.GetBoundsInScreen(rect);
            return new Bounds(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }
        catch
        {
            return default;
        }
    }

    private static string CollectEventText(AccessibilityEvent e)
    {
        var sb = new StringBuilder(128);
        try
        {
            var texts = e.Text;
            if (texts is not null)
            {
                foreach (var t in texts)
                {
                    if (t is not null) sb.Append(t.ToString()).Append(' ');
                }
            }
            if (!string.IsNullOrEmpty(e.ContentDescription)) sb.Append(e.ContentDescription);
        }
        catch
        {
            // 忽略异常事件内容
        }
        return sb.ToString();
    }

    private void ShowToast(string message)
    {
        try
        {
            Toast.MakeText(this, message, ToastLength.Short)?.Show();
        }
        catch
        {
            // 桌面可能在限制后台 Toast，忽略
        }
    }

    private sealed class NoopGestureCallback : AccessibilityService.GestureResultCallback
    {
        public override void OnCompleted(GestureDescription? gestureDescription)
        {
        }

        public override void OnCancelled(GestureDescription? gestureDescription)
        {
        }
    }

    private readonly record struct RawCandidate(string Text, string Description, AccessibilityNodeInfo Node, Bounds Bounds);

    private readonly record struct CancelCandidate(string Label, AccessibilityNodeInfo Node, Bounds Bounds);

    private readonly record struct UnlabeledCandidate(AccessibilityNodeInfo Node, Bounds Bounds);

    private sealed class TreeScanResult
    {
        public SkipCandidate? BestCandidate;
        public AccessibilityNodeInfo? BestNode;
        public bool HasAdContext;
        public bool HasStrongAdSignal;
        public bool HasShakeMarker;
        public bool HasFullscreenAdImage;
        public bool HasAdJumpHint;
        public bool IsExternalOpenDialog;
        public List<CancelCandidate> CancelCandidates { get; } = new();
        public List<UnlabeledCandidate> UnlabeledClickables { get; } = new();
        public List<string> DebugNodes { get; } = new();
    }
}
