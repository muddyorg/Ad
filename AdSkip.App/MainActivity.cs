using AdSkip.App.Services;
using AdSkip.Core;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;

namespace AdSkip.App;

[Activity(
    Name = "com.losti.adskip.MainActivity",
    Label = "@string/app_name",
    MainLauncher = true,
    Exported = true,
    Theme = "@android:style/Theme.Material.Light.NoActionBar")]
public class MainActivity : Activity
{
    private static readonly Color ColorBg = Color.ParseColor("#F4F7F6");
    private static readonly Color ColorCard = Color.ParseColor("#FFFFFF");
    private static readonly Color ColorPrimary = Color.ParseColor("#0F766E");
    private static readonly Color ColorText = Color.ParseColor("#112322");
    private static readonly Color ColorMuted = Color.ParseColor("#667776");
    private static readonly Color ColorDivider = Color.ParseColor("#E7EEEC");
    private static readonly Color ColorGreen = Color.ParseColor("#16A34A");
    private static readonly Color ColorAmber = Color.ParseColor("#F59E0B");
    private static readonly Color ColorRed = Color.ParseColor("#DC2626");
    private static readonly Color ColorLogText = Color.ParseColor("#334746");

    private readonly Handler _handler = new Handler(Looper.MainLooper!);
    private Action? _tickAction;
    private bool _updatingSwitches;

    private TextView? _statusTitle;
    private TextView? _statusHint;
    private View? _statusDot;
    private Button? _enableButton;
    private Switch? _splashSwitch;
    private Switch? _shakeSwitch;
    private TextView? _skipCountText;
    private TextView? _blockedCountText;
    private TextView? _logsText;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var root = BuildUi();
        SetContentView(root);
        ConfigureWindow();
        root.RequestApplyInsets();

        _tickAction = () =>
        {
            RefreshUi();
            if (_tickAction is not null) _handler.PostDelayed(_tickAction, 1000);
        };
    }

    protected override void OnResume()
    {
        base.OnResume();
        RefreshUi();
        if (_tickAction is not null)
        {
            _handler.RemoveCallbacks(_tickAction);
            _handler.PostDelayed(_tickAction, 800);
        }
    }

    protected override void OnPause()
    {
        if (_tickAction is not null) _handler.RemoveCallbacks(_tickAction);
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        _handler.RemoveCallbacksAndMessages(null);
        base.OnDestroy();
    }

    private void ConfigureWindow()
    {
        var window = Window;
        if (window is null) return;

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(35))
            {
                window.SetDecorFitsSystemWindows(false);
                window.SetStatusBarColor(Color.Transparent);
                window.SetNavigationBarColor(ColorBg);
            }
            var controller = window.InsetsController;
            if (controller is not null)
            {
                int light = (int)WindowInsetsControllerAppearance.LightStatusBars;
                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    light |= (int)WindowInsetsControllerAppearance.LightNavigationBars;
                }
                controller.SetSystemBarsAppearance(light, light);
            }
        }
        else
        {
            var flags = SystemUiFlags.LightStatusBar;
            if (OperatingSystem.IsAndroidVersionAtLeast(26)) flags |= SystemUiFlags.LightNavigationBar;
            window.DecorView.SystemUiFlags = flags;
        }
    }

    private View BuildUi()
    {
        var root = new ScrollView(this);
        root.SetBackgroundColor(ColorBg);
        root.SetClipToPadding(false);
        root.SetOnApplyWindowInsetsListener(new InsetsListener(this));

        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.SetBackgroundColor(ColorBg);
        root.AddView(content, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        AddText(content, "广告跳过助手", 27, ColorText, bold: true, topDp: 4, bottomDp: 4);
        AddText(content, "开屏广告自动跳过 · 摇一摇跳转拦截 · 免 Root", 13, ColorMuted, bottomDp: 4);

        BuildStatusCard(content);
        BuildControlsCard(content);
        BuildStatsCard(content);
        BuildLogsCard(content);
        BuildHelpCard(content);

        root.RequestApplyInsets();
        return root;
    }

    private void BuildStatusCard(LinearLayout parent)
    {
        var card = AddCard(parent);

        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);

        _statusDot = new View(this);
        var dotLp = new LinearLayout.LayoutParams(Dp(10), Dp(10));
        dotLp.RightMargin = Dp(8);
        row.AddView(_statusDot, dotLp);

        _statusTitle = new TextView(this);
        _statusTitle.TextSize = 17;
        _statusTitle.SetTextColor(ColorText);
        _statusTitle.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
        row.AddView(_statusTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        card.AddView(row);

        _statusHint = AddText(card, string.Empty, 12.5f, ColorMuted, topDp: 8, bottomDp: 12);

        _enableButton = new Button(this);
        _enableButton.SetAllCaps(false);
        _enableButton.TextSize = 15;
        _enableButton.SetTextColor(Color.White);
        _enableButton.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
        _enableButton.Background = Rounded(ColorPrimary, 12f);
        _enableButton.Click += (s, e) => OpenAccessibilitySettings();
        card.AddView(_enableButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(46)));
    }

    private void BuildControlsCard(LinearLayout parent)
    {
        var card = AddCard(parent);
        AddText(card, "防护功能", 13, ColorMuted, bold: true, bottomDp: 2);

        _splashSwitch = AddSwitchRow(
            card,
            "开屏广告自动跳过",
            "自动点击开屏广告的「跳过」或「关闭」按钮",
            AdSkipStore.SplashSkipEnabled,
            value => AdSkipStore.SplashSkipEnabled = value);

        var divider = new View(this);
        divider.SetBackgroundColor(ColorDivider);
        var dividerLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(1));
        dividerLp.TopMargin = Dp(2);
        dividerLp.BottomMargin = Dp(2);
        card.AddView(divider, dividerLp);

        _shakeSwitch = AddSwitchRow(
            card,
            "摇一摇跳转拦截",
            "识别摇一摇广告；拉起淘宝/京东等 App 时自动返回，弹窗询问时自动点「取消」",
            AdSkipStore.ShakeGuardEnabled,
            value => AdSkipStore.ShakeGuardEnabled = value);
    }

    private Switch AddSwitchRow(LinearLayout parent, string title, string description, bool initial, Action<bool> onChanged)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);

        var texts = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleView = new TextView(this) { Text = title, TextSize = 16 };
        titleView.SetTextColor(ColorText);
        texts.AddView(titleView);

        var descView = new TextView(this) { Text = description, TextSize = 12 };
        descView.SetTextColor(ColorMuted);
        var descLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        descLp.TopMargin = Dp(2);
        texts.AddView(descView, descLp);

        var textLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        textLp.RightMargin = Dp(10);
        row.AddView(texts, textLp);

        var toggle = new Switch(this);
        toggle.Checked = initial;
        toggle.CheckedChange += (s, e) =>
        {
            if (_updatingSwitches) return;
            onChanged(e.IsChecked);
            RefreshUi();
        };
        row.AddView(toggle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        var rowLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        rowLp.TopMargin = Dp(10);
        rowLp.BottomMargin = Dp(10);
        parent.AddView(row, rowLp);
        return toggle;
    }

    private void BuildStatsCard(LinearLayout parent)
    {
        var card = AddCard(parent);

        var headerRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        headerRow.SetGravity(GravityFlags.CenterVertical);

        var header = new TextView(this) { Text = "累计战果", TextSize = 13 };
        header.SetTextColor(ColorMuted);
        header.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
        headerRow.AddView(header, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var reset = new TextView(this) { Text = "重置统计", TextSize = 13 };
        reset.SetTextColor(ColorPrimary);
        reset.SetPadding(Dp(8), Dp(4), Dp(8), Dp(4));
        reset.Click += (s, e) => ConfirmResetStats();
        headerRow.AddView(reset);
        card.AddView(headerRow);

        var statsRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var statsLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        statsLp.TopMargin = Dp(8);
        card.AddView(statsRow, statsLp);

        _skipCountText = AddStatColumn(statsRow, "已跳过广告");
        _blockedCountText = AddStatColumn(statsRow, "已拦截摇一摇");
    }

    private TextView AddStatColumn(LinearLayout row, string caption)
    {
        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };

        var number = new TextView(this) { Text = "0", TextSize = 28 };
        number.SetTextColor(ColorPrimary);
        number.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
        column.AddView(number);

        var label = new TextView(this) { Text = caption, TextSize = 12 };
        label.SetTextColor(ColorMuted);
        column.AddView(label);

        row.AddView(column, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        return number;
    }

    private void BuildLogsCard(LinearLayout parent)
    {
        var card = AddCard(parent);
        AddText(card, "最近记录", 13, ColorMuted, bold: true, bottomDp: 6);
        _logsText = AddText(card, string.Empty, 12.5f, ColorLogText);
        _logsText.SetLineSpacing(Dp(2), 1.15f);
    }

    private void BuildHelpCard(LinearLayout parent)
    {
        var card = AddCard(parent);
        AddText(card, "使用说明", 13, ColorMuted, bold: true, bottomDp: 6);
        AddText(
            card,
            "1. 点击上方「去开启无障碍服务」，在系统列表中找到「广告跳过助手」并开启。\n" +
            "2. 之后正常打开任意 App，出现开屏广告时会自动点击「跳过/关闭」。\n" +
            "3. 识别到摇一摇广告并拉起淘宝、京东等 App 时，会自动按返回键回到原 App。\n\n" +
            "说明：本应用完全在本地运行，不联网、不上传任何数据（Release 版未声明任何权限）。它通过无障碍服务识别界面按钮，" +
            "部分自绘广告、没有跳过按钮的广告或系统级广告可能无法处理；如遇误点，可随时单独关闭对应开关。",
            12.5f,
            ColorLogText);
    }

    private void RefreshUi()
    {
        bool enabled = IsAccessibilityServiceEnabled();
        bool connected = AdSkipAccessibilityService.IsConnected;
        bool running = enabled && connected;

        if (_statusTitle is not null)
        {
            _statusTitle.Text = running ? "无障碍服务运行中" : enabled ? "已开启，等待系统连接" : "无障碍服务未开启";
        }
        if (_statusHint is not null)
        {
            _statusHint.Text = running
                ? "一切就绪。切到其他 App 试试，开屏广告会自动跳过。"
                : enabled
                    ? "服务已勾选但尚未连接，如长时间如此请关闭后重新开启。"
                    : "需要开启无障碍服务才能自动跳过广告，所有识别只在本机完成。";
        }
        if (_statusDot is not null)
        {
            _statusDot.Background = Rounded(running ? ColorGreen : enabled ? ColorAmber : ColorRed, 8f);
        }
        if (_enableButton is not null)
        {
            _enableButton.Text = enabled ? "查看无障碍设置" : "去开启无障碍服务";
        }

        _updatingSwitches = true;
        if (_splashSwitch is not null) _splashSwitch.Checked = AdSkipStore.SplashSkipEnabled;
        if (_shakeSwitch is not null) _shakeSwitch.Checked = AdSkipStore.ShakeGuardEnabled;
        _updatingSwitches = false;

        if (_skipCountText is not null) _skipCountText.Text = AdSkipStore.SkipCount.ToString();
        if (_blockedCountText is not null) _blockedCountText.Text = AdSkipStore.BlockedCount.ToString();

        if (_logsText is not null)
        {
            var logs = AdSkipStore.GetLogs();
            if (logs.Count == 0)
            {
                _logsText.Text = "暂无记录。开启服务后，打开任意 App 就会自动开始工作。";
            }
            else
            {
                var lines = new List<string>();
                int shown = 0;
                foreach (var log in logs)
                {
                    lines.Add($"{log.Time}  {log.Action} · {FriendlyPackage(log.Package)}\n    {log.Detail}");
                    shown++;
                    if (shown >= 12) break;
                }
                _logsText.Text = string.Join("\n", lines);
            }
        }
    }

    private bool IsAccessibilityServiceEnabled()
    {
        if (AdSkipAccessibilityService.IsConnected) return true;
        try
        {
            string expected = PackageName + "/com.losti.adskip.AdSkipAccessibilityService";
            string raw = Settings.Secure.GetString(ContentResolver, "enabled_accessibility_services") ?? string.Empty;
            foreach (var entry in raw.Split(':'))
            {
                if (string.Equals(entry.Trim(), expected, StringComparison.Ordinal)) return true;
            }
        }
        catch
        {
            // 读取系统设置失败时按未开启处理
        }
        return false;
    }

    private void OpenAccessibilitySettings()
    {
        try
        {
            var intent = new Intent(Settings.ActionAccessibilitySettings);
            intent.AddFlags(ActivityFlags.NewTask);
            StartActivity(intent);
        }
        catch
        {
            try
            {
                StartActivity(new Intent("android.settings.SETTINGS"));
            }
            catch
            {
                Toast.MakeText(this, "无法打开系统设置，请手动前往设置 → 无障碍", ToastLength.Short)?.Show();
            }
        }
    }

    private void ConfirmResetStats()
    {
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("重置统计");
        builder.SetMessage("将清空跳过/拦截次数和最近记录，确定吗？");
        builder.SetPositiveButton("重置", (s, e) =>
        {
            AdSkipStore.ResetStats();
            RefreshUi();
            Toast.MakeText(this, "统计已重置", ToastLength.Short)?.Show();
        });
        builder.SetNegativeButton("取消", (s, e) => { });
        builder.Show();
    }

    private static string FriendlyPackage(string package)
    {
        if (package == "system") return "系统";
        if (AdRules.GetJumpTargetName(package) is { } known) return known;
        return package switch
        {
            "com.tencent.mm" => "微信",
            "com.tencent.mobileqq" => "QQ",
            "com.tencent.mtt" => "QQ浏览器",
            "com.UCMobile" => "UC浏览器",
            "com.android.chrome" => "Chrome",
            "com.android.settings" => "系统设置",
            _ => package,
        };
    }

    private TextView AddText(LinearLayout parent, string text, float sp, Color color, bool bold = false, float topDp = 0, float bottomDp = 0)
    {
        var view = new TextView(this) { Text = text, TextSize = sp };
        view.SetTextColor(color);
        if (bold) view.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Dp(topDp);
        lp.BottomMargin = Dp(bottomDp);
        parent.AddView(view, lp);
        return view;
    }

    private LinearLayout AddCard(LinearLayout parent, float marginTopDp = 14f)
    {
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.SetPadding(Dp(18), Dp(16), Dp(18), Dp(16));
        card.Background = Rounded(ColorCard, 18f);
        card.Elevation = Dp(1);

        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Dp(marginTopDp);
        parent.AddView(card, lp);
        return card;
    }

    private GradientDrawable Rounded(Color fill, float radiusDp)
    {
        var drawable = new GradientDrawable();
        drawable.SetColor(fill.ToArgb());
        drawable.SetCornerRadius(Dp(radiusDp));
        return drawable;
    }

    private int Dp(float value)
        => (int)Math.Round(value * (Resources?.DisplayMetrics?.Density ?? 1f));

    private sealed class InsetsListener : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        private readonly MainActivity _owner;

        public InsetsListener(MainActivity owner) => _owner = owner;

        public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
        {
            int top;
            int bottom;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var bars = insets.GetInsets(WindowInsets.Type.SystemBars());
                top = bars.Top;
                bottom = bars.Bottom;
            }
            else
            {
                top = insets.SystemWindowInsetTop;
                bottom = insets.SystemWindowInsetBottom;
            }

            v.SetPadding(_owner.Dp(18), _owner.Dp(16) + top, _owner.Dp(18), _owner.Dp(24) + bottom);
            return insets;
        }
    }
}
