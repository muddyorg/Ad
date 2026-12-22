using System.Text.RegularExpressions;

namespace AdSkip.Core;

public enum SkipLabelKind
{
    None = 0,
    CloseGeneric = 1,
    PlainSkip = 2,
    StrongSkip = 3,
    UnlabeledCorner = 4,
}

public readonly record struct Bounds(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public long Area => (long)Width * Height;
    public float CenterX => (Left + Right) / 2f;
    public float CenterY => (Top + Bottom) / 2f;
}

public readonly record struct SkipCandidate(SkipLabelKind Kind, int Priority, string Label, Bounds Bounds);

/// <summary>
/// 纯规则引擎：不依赖 Android API，方便单元测试。
/// 只负责“像不像广告跳过/关闭按钮”的判断，真正点击由无障碍服务完成。
/// </summary>
public static class AdRules
{
    public const int PriorityBoostAdLabel = 20;

    private static readonly string[] ShakeMarkers =
    {
        "摇一摇", "摇动手机", "摇晃手机", "摇一摇手机", "扭一扭", "摇动即可", "摇动跳转",
        "摇一摇跳转", "摇一摇查看", "摇一摇打开", "摇一摇进入", "shake to", "shake your phone",
    };

    private static readonly string[] AdContextMarkers =
    {
        "广告", "摇一摇", "摇动手机", "摇晃手机", "扭一扭", "跳转第三方", "跳转至第三方",
        "第三方应用", "跳过", "赞助", "推广", "sponsored", "advertisement",
    };

    private static readonly string[] AdJumpHintMarkers =
    {
        "上滑或点击", "跳转至详情页", "跳转至详情", "上滑跳转", "上滑查看详情", "上滑打开", "点击跳转至详情",
    };

    private static readonly string[] ExternalOpenMarkers =
    {
        "即将离开", "即将跳转", "即将打开", "即将前往", "打开其他应用", "打开第三方应用",
        "跳转到第三方", "跳转至第三方", "离开当前应用", "离开此应用", "打开外部应用",
        "open with", "leaving this app", "open in another app",
    };

    private static readonly string[] CancelExactLabels =
    {
        "取消", "不允许", "禁止", "拒绝", "暂不", "以后再说", "取消打开", "不了",
        "cancel", "no", "not now", "never", "deny",
    };

    // 只匹配“按钮样式”的短文案，避免把“已跳过：广告关闭”“跳过广告即可继续”这类正文当成按钮
    // 可匹配：跳过广告、跳过 3s、3s 跳过、5秒跳过广告、跳过3、Skip Ad、跳过广告按钮、跳过广告 | 5s
    private static readonly Regex StrongSkipRegex = new(
        @"^(?:\d+(?:\.\d+)?(?:s|秒)?[\s|｜·\-:：]*)?(?:跳过|skip)(?:广告|ad)?[\s|｜·\-:：]*(?:\(?\d+(?:\.\d+)?(?:s|秒)?\)?)?(?:广告)?(?:按钮)?[»>›→]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // 可匹配：关闭广告、关闭此广告、关闭该广告、关闭推广、关闭广告按钮
    private static readonly Regex CloseAdRegex = new(
        @"^(?:关闭|close)(?:本|此|该)?(?:广告|推广|ad)(?:按钮)?[\s|｜·\-:：]*(?:\(?\d+(?:\.\d+)?(?:s|秒)?\)?)?[»>›→]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // 单独的“跳过”/“Skip”（可带箭头或“按钮”）：跳过、Skip、跳过 >、跳过按钮
    private static readonly Regex PlainSkipRegex = new(@"^(?:跳过|skip)(?:按钮)?[»>›→…\.]*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // 单独的“关闭/×”
    private static readonly Regex CloseRegex = new(@"^(?:(?:关闭|close)(?:按钮)?|[×x✕✖╳❌])$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // 独立的倒计时短文本：3s、5秒、3s后、跳过3s、关闭5秒（Normalize 会去掉空白）
    private static readonly Regex CountdownOnlyRegex = new(@"^(?:(?:跳过|关闭)\s*)?\d{1,2}(?:\.\d+)?(?:s|秒)(?:后)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    /// <summary>常见“被摇一摇广告拉起”的第三方 App 包名。</summary>
    public static IReadOnlyDictionary<string, string> KnownJumpTargets { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["com.taobao.taobao"] = "淘宝",
        ["com.tmall.wireless"] = "天猫",
        ["com.taobao.idlefish"] = "闲鱼",
        ["com.taobao.litetao"] = "淘特",
        ["com.jingdong.app.mall"] = "京东",
        ["com.jd.jdlite"] = "京喜",
        ["com.xunmeng.pinduoduo"] = "拼多多",
        ["com.sankuai.meituan"] = "美团",
        ["com.dianping.v1"] = "大众点评",
        ["com.ss.android.ugc.aweme"] = "抖音",
        ["com.ss.android.ugc.aweme.lite"] = "抖音极速版",
        ["com.smile.gifmaker"] = "快手",
        ["com.kuaishou.nebula"] = "快手极速版",
        ["com.eg.android.AlipayGphone"] = "支付宝",
        ["com.xingin.xhs"] = "小红书",
        ["com.sina.weibo"] = "微博",
        ["com.achievo.vipshop"] = "唯品会",
        ["com.sdu.didi.psnger"] = "滴滴出行",
        ["com.autonavi.minimap"] = "高德地图",
        ["com.baidu.BaiduMap"] = "百度地图",
        ["me.ele"] = "饿了么",
        ["com.ctrip.ctrip"] = "携程旅行",
        ["com.taobao.trip"] = "飞猪",
        ["com.qunar"] = "去哪儿",
        ["com.wuba"] = "58同城",
        ["com.zhihu.android"] = "知乎",
        ["tv.danmaku.bili"] = "哔哩哔哩",
        ["com.netease.cloudmusic"] = "网易云音乐",
        ["com.tencent.mm"] = "微信",
        ["com.tencent.mobileqq"] = "QQ",
    };

    /// <summary>
    /// 开屏启动页窗口（如 12306 的 SplashAdDialog）不暴露给无障碍树时，
    /// 右上角“跳过”胶囊按钮的相对中心位置（屏幕宽/高比例）。按实测校准。
    /// </summary>
    public static IReadOnlyDictionary<string, (float X, float Y)> SplashDialogSkipAnchors { get; } = new Dictionary<string, (float, float)>(StringComparer.Ordinal)
    {
        ["com.MobileTicket"] = (0.877f, 0.079f),
    };

    public static (float X, float Y)? GetSplashDialogSkipAnchor(string? packageName)
        => packageName is not null && SplashDialogSkipAnchors.TryGetValue(packageName, out var anchor) ? anchor : null;

    /// <summary>系统级弹窗/窗口的包名，不应当作“跳转目标 App”。</summary>
    public static bool IsSystemDialogPackage(string? packageName)
        => packageName is "android" or "com.android.systemui" or "com.google.android.permissioncontroller"
           or "com.android.permissioncontroller" or "com.miui.securitycenter" or "com.lbe.security.miui";

    public static string? GetJumpTargetName(string? packageName)
        => packageName is not null && KnownJumpTargets.TryGetValue(packageName, out var name) ? name : null;

    public static bool ShouldGuardJumpTarget(string? packageName)
        => packageName is not null && KnownJumpTargets.ContainsKey(packageName);

    /// <summary>清理并压缩空白，便于匹配（保留中文与字母数字）。</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var trimmed = text.Trim();
        if (trimmed.Length > 64) trimmed = trimmed[..64];
        return WhitespaceRegex.Replace(trimmed, string.Empty);
    }

    public static SkipLabelKind ClassifyLabel(string? text)
    {
        var s = Normalize(text);
        if (s.Length == 0) return SkipLabelKind.None;

        bool isSkipWord = s.Contains("跳过", StringComparison.Ordinal) || s.Contains("skip", StringComparison.OrdinalIgnoreCase);
        bool hasCountdownOrAd = s.Contains("广告", StringComparison.Ordinal) || s.Any(char.IsDigit)
                                || s.Contains("秒", StringComparison.Ordinal) || s.Contains("ad", StringComparison.OrdinalIgnoreCase);

        // 带“广告”字样或数字/秒数倒计时的跳过按钮：可信度最高，但必须是按钮样式的短文案
        if (isSkipWord && hasCountdownOrAd && StrongSkipRegex.IsMatch(s))
            return SkipLabelKind.StrongSkip;

        // “关闭广告 / 关闭此广告”等明确关闭广告的按钮
        if (CloseAdRegex.IsMatch(s))
            return SkipLabelKind.StrongSkip;

        if (PlainSkipRegex.IsMatch(s)) return SkipLabelKind.PlainSkip;
        if (CloseRegex.IsMatch(s)) return SkipLabelKind.CloseGeneric;

        return SkipLabelKind.None;
    }

    /// <summary>
    /// 比“页面上出现广告字样”更强的开屏广告信号：摇一摇特征，或独立倒计时短文本（3s、5秒、跳过3s 等）。
    /// 用于单独“关闭/×”按钮的放行，避免系统安装页、普通弹窗里的“关闭”被误点。
    /// </summary>
    public static bool IsStrongAdSignal(string? text)
    {
        var s = Normalize(text);
        if (s.Length == 0) return false;
        if (ContainsAnyMarker(s, ShakeMarkers)) return true;
        return CountdownOnlyRegex.IsMatch(s);
    }

    /// <summary>根据按钮位置与上下文判断是否允许点击，避免误点正常页面的“跳过/关闭”。</summary>
    public static bool IsPositionAllowed(SkipLabelKind kind, string? label, Bounds bounds, int screenWidth, int screenHeight, bool adContext, bool freshWindow, bool strongAdContext = false)
    {
        if (kind == SkipLabelKind.None || screenWidth <= 0 || screenHeight <= 0) return false;
        if (bounds.Width <= 0 || bounds.Height <= 0) return false;

        long screenArea = (long)screenWidth * screenHeight;
        if (bounds.Area > screenArea / 5) return false; // 文本节点不该占据屏幕大块区域

        float cx = bounds.CenterX / screenWidth;
        float cy = bounds.CenterY / screenHeight;
        if (cx < 0f || cx > 1f || cy < 0f || cy > 1f) return false;

        var normalized = Normalize(label);

        switch (kind)
        {
            case SkipLabelKind.StrongSkip:
                // 明确写了“广告”的跳过/关闭广告按钮，位置要求可放宽
                if (normalized.Contains("广告", StringComparison.Ordinal)) return true;
                // 其余强规则一般也在顶部：跳过 3s 等
                return cy <= 0.38f;

            case SkipLabelKind.PlainSkip:
                // 单独的“跳过”最容易被正常引导页误伤：必须在顶部偏右，并且处于刚启动窗口或检测到广告上下文
                return (adContext || freshWindow)
                       && cy <= 0.32f
                       && cx >= 0.45f
                       && bounds.Area <= screenArea / 15;

            case SkipLabelKind.CloseGeneric:
                // 单独的“关闭/×”太容易误伤系统弹窗/页面按钮：必须有强开屏信号（摇一摇特征或倒计时），
                // 仅有“广告”字样不够；同时要求小尺寸、位于顶部或右侧
                return strongAdContext
                       && bounds.Area <= screenArea / 12
                       && (cy <= 0.40f || cx >= 0.65f);

            default:
                return false;
        }
    }

    /// <summary>综合文本、内容描述、位置、上下文给出最佳候选。</summary>
    public static SkipCandidate? Decide(string? text, string? description, Bounds bounds, int screenWidth, int screenHeight, bool adContext, bool freshWindow, bool strongAdContext = false)
    {
        SkipCandidate? best = null;
        EvaluateOne(text);
        EvaluateOne(description);
        return best;

        void EvaluateOne(string? raw)
        {
            var kind = ClassifyLabel(raw);
            if (kind == SkipLabelKind.None) return;
            if (!IsPositionAllowed(kind, raw, bounds, screenWidth, screenHeight, adContext, freshWindow, strongAdContext)) return;

            var label = Normalize(raw);
            int priority = (int)kind * 100;
            if (label.Contains("广告", StringComparison.Ordinal)) priority += PriorityBoostAdLabel;

            var candidate = new SkipCandidate(kind, priority, label, bounds);
            if (best is null || candidate.Priority > best.Value.Priority
                || (candidate.Priority == best.Value.Priority && candidate.Bounds.Area < best.Value.Bounds.Area))
            {
                best = candidate;
            }
        }
    }

    private static bool ContainsAnyMarker(string normalizedText, string[] markers)
    {
        foreach (var marker in markers)
        {
            if (normalizedText.Contains(Normalize(marker), StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static bool IsShakeAdMarker(string? text)
    {
        var s = Normalize(text);
        return s.Length != 0 && ContainsAnyMarker(s, ShakeMarkers);
    }

    public static bool IsAdContextMarker(string? text)
    {
        var s = Normalize(text);
        return s.Length != 0 && ContainsAnyMarker(s, AdContextMarkers);
    }

    /// <summary>开屏广告常见的“上滑/点击跳转”提示文案，配合“广告”标记可确认是开屏广告页。</summary>
    public static bool IsAdJumpHint(string? text)
    {
        var s = Normalize(text);
        return s.Length != 0 && ContainsAnyMarker(s, AdJumpHintMarkers);
    }

    /// <summary>
    /// 右上角无文字的可点击小按钮（“跳过”二字自绘在 TextView/图标上，无障碍读不到文字）。
    /// 只在明确的开屏广告页放行，避免误点普通页面右上角的搜索/更多等无文字按钮。
    /// </summary>
    public static bool IsUnlabeledCornerSkip(Bounds bounds, int screenWidth, int screenHeight, bool pageIsSplashAd)
    {
        if (!pageIsSplashAd || screenWidth <= 0 || screenHeight <= 0) return false;
        if (bounds.Width <= 0 || bounds.Height <= 0) return false;

        long screenArea = (long)screenWidth * screenHeight;
        if (bounds.Area > screenArea / 30) return false;
        if (bounds.Width > screenWidth * 0.25f || bounds.Height > screenHeight * 0.12f) return false;

        float cx = bounds.CenterX / screenWidth;
        float cy = bounds.CenterY / screenHeight;
        return cx >= 0.72f && cx <= 1f && cy >= 0f && cy <= 0.20f;
    }

    public static bool IsExternalOpenDialogText(string? text)
    {
        var s = Normalize(text);
        if (s.Length == 0) return false;

        if (ContainsAnyMarker(s, ExternalOpenMarkers)) return true;

        // “要在“淘宝”中打开吗？”、“将在淘宝中打开”
        bool ambiguousOpen = (s.Contains("要在", StringComparison.Ordinal) || s.Contains("将在", StringComparison.Ordinal))
                             && s.Contains("打开", StringComparison.Ordinal);
        if (ambiguousOpen) return true;

        // 英文系统弹窗：Open with / Just once / Always
        bool englishDialog = (s.Contains("just once", StringComparison.OrdinalIgnoreCase) || s.Contains("always", StringComparison.OrdinalIgnoreCase))
                             && s.Contains("open", StringComparison.OrdinalIgnoreCase);
        return englishDialog;
    }

    public static bool IsCancelLabel(string? text)
    {
        var s = Normalize(text);
        if (s.Length == 0) return false;
        foreach (var label in CancelExactLabels)
        {
            if (string.Equals(s, Normalize(label), StringComparison.OrdinalIgnoreCase)) return true;
        }
        // “取消(3s)”等带倒计时后缀的变体；不能把“取消订单并退款”当成取消按钮
        if (s.Length <= 8 && s.StartsWith("取消", StringComparison.Ordinal))
        {
            bool suffixOnlyCountdown = true;
            for (int i = 2; i < s.Length; i++)
            {
                char c = s[i];
                if (!(char.IsDigit(c) || c is '.' or '(' or ')' or '（' or '）' or ':' or '：' or 's' or 'S' or '秒'))
                {
                    suffixOnlyCountdown = false;
                    break;
                }
            }
            if (suffixOnlyCountdown) return true;
        }
        if (s.Length <= 10 && s.Contains("以后再说", StringComparison.Ordinal)) return true;
        return false;
    }
}
