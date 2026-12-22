using AdSkip.Core;

namespace AdSkip.Tests;

public class AdRulesTests
{
    private const int W = 1080;
    private const int H = 2400;

    private static Bounds TopRightSmall => new(880, 120, 1040, 220);
    private static Bounds TopLeftSmall => new(40, 120, 200, 220);
    private static Bounds BottomRightSmall => new(880, 2100, 1040, 2200);
    private static Bounds Center => new(440, 1100, 640, 1300);

    [Theory]
    [InlineData("跳过", SkipLabelKind.PlainSkip)]
    [InlineData("Skip", SkipLabelKind.PlainSkip)]
    [InlineData("跳过 >", SkipLabelKind.PlainSkip)]
    [InlineData("跳过广告", SkipLabelKind.StrongSkip)]
    [InlineData("跳过 3s", SkipLabelKind.StrongSkip)]
    [InlineData("3s 跳过", SkipLabelKind.StrongSkip)]
    [InlineData("5秒跳过", SkipLabelKind.StrongSkip)]
    [InlineData("跳过3", SkipLabelKind.StrongSkip)]
    [InlineData("跳过广告 3秒", SkipLabelKind.StrongSkip)]
    [InlineData("跳过广告按钮", SkipLabelKind.StrongSkip)]
    [InlineData("Skip Ad", SkipLabelKind.StrongSkip)]
    [InlineData("关闭广告", SkipLabelKind.StrongSkip)]
    [InlineData("关闭此广告", SkipLabelKind.StrongSkip)]
    [InlineData("关闭", SkipLabelKind.CloseGeneric)]
    [InlineData("关闭按钮", SkipLabelKind.CloseGeneric)]
    [InlineData("×", SkipLabelKind.CloseGeneric)]
    [InlineData("X", SkipLabelKind.CloseGeneric)]
    [InlineData("close", SkipLabelKind.CloseGeneric)]
    [InlineData("跳过按钮", SkipLabelKind.PlainSkip)]
    [InlineData("跳过此步骤", SkipLabelKind.None)]
    [InlineData("已跳过：广告关闭", SkipLabelKind.None)]
    [InlineData("跳过广告即可继续", SkipLabelKind.None)]
    [InlineData("已跳过广告", SkipLabelKind.None)]
    [InlineData("广告已关闭", SkipLabelKind.None)]
    [InlineData("立即下载", SkipLabelKind.None)]
    [InlineData("", SkipLabelKind.None)]
    [InlineData(null, SkipLabelKind.None)]
    public void ClassifyLabel_Works(string? text, SkipLabelKind expected)
    {
        Assert.Equal(expected, AdRules.ClassifyLabel(text));
    }

    [Fact]
    public void PlainSkip_TopRight_Allowed_OnFreshLaunch_Or_AdContext()
    {
        Assert.True(AdRules.IsPositionAllowed(SkipLabelKind.PlainSkip, "跳过", TopRightSmall, W, H, adContext: false, freshWindow: true));
        Assert.True(AdRules.IsPositionAllowed(SkipLabelKind.PlainSkip, "跳过", TopRightSmall, W, H, adContext: true, freshWindow: false));
    }

    [Fact]
    public void PlainSkip_Rejected_When_Not_Fresh_And_No_AdContext()
    {
        Assert.False(AdRules.IsPositionAllowed(SkipLabelKind.PlainSkip, "跳过", TopRightSmall, W, H, adContext: false, freshWindow: false));
    }

    [Fact]
    public void PlainSkip_Rejected_Outside_TopRight()
    {
        Assert.False(AdRules.IsPositionAllowed(SkipLabelKind.PlainSkip, "跳过", TopLeftSmall, W, H, adContext: true, freshWindow: true));
        Assert.False(AdRules.IsPositionAllowed(SkipLabelKind.PlainSkip, "跳过", BottomRightSmall, W, H, adContext: true, freshWindow: true));
    }

    [Fact]
    public void StrongSkip_Allowed_Near_Top_Or_Anywhere_When_Label_Says_Ad()
    {
        Assert.True(AdRules.IsPositionAllowed(SkipLabelKind.StrongSkip, "跳过 3s", TopRightSmall, W, H, false, false));
        Assert.False(AdRules.IsPositionAllowed(SkipLabelKind.StrongSkip, "跳过 3s", BottomRightSmall, W, H, false, false));
        Assert.True(AdRules.IsPositionAllowed(SkipLabelKind.StrongSkip, "关闭广告", Center, W, H, false, false));
    }

    [Fact]
    public void CloseGeneric_Needs_StrongAdSignal_And_Corner_Position()
    {
        Assert.True(AdRules.IsPositionAllowed(SkipLabelKind.CloseGeneric, "关闭", TopRightSmall, W, H, adContext: true, freshWindow: false, strongAdContext: true));
        Assert.True(AdRules.IsPositionAllowed(SkipLabelKind.CloseGeneric, "关闭", TopRightSmall, W, H, adContext: false, freshWindow: false, strongAdContext: true));
        // 仅仅页面上有“广告”字样不够：系统安装页/普通弹窗里的“关闭”不能被误点
        Assert.False(AdRules.IsPositionAllowed(SkipLabelKind.CloseGeneric, "关闭", TopRightSmall, W, H, adContext: true, freshWindow: true, strongAdContext: false));
        Assert.False(AdRules.IsPositionAllowed(SkipLabelKind.CloseGeneric, "关闭", TopRightSmall, W, H, adContext: false, freshWindow: true));
        Assert.False(AdRules.IsPositionAllowed(SkipLabelKind.CloseGeneric, "关闭", Center, W, H, adContext: true, freshWindow: true, strongAdContext: true));
    }

    [Theory]
    [InlineData("摇一摇 跳转第三方应用", true)]
    [InlineData("摇动手机打开淘宝", true)]
    [InlineData("3s", true)]
    [InlineData("5秒", true)]
    [InlineData("3s后", true)]
    [InlineData("跳过 3s", true)]
    [InlineData("关闭5秒", true)]
    [InlineData("广告", false)]
    [InlineData("广告 推广", false)]
    [InlineData("关闭", false)]
    [InlineData("设置", false)]
    [InlineData("", false)]
    public void StrongAdSignal(string text, bool expected)
        => Assert.Equal(expected, AdRules.IsStrongAdSignal(text));

    [Fact]
    public void Decide_CloseGeneric_Requires_StrongAdSignal()
    {
        var allowed = AdRules.Decide("关闭", null, TopRightSmall, W, H, adContext: true, freshWindow: false, strongAdContext: true);
        Assert.NotNull(allowed);
        Assert.Equal(SkipLabelKind.CloseGeneric, allowed!.Value.Kind);

        var rejected = AdRules.Decide("关闭", null, TopRightSmall, W, H, adContext: true, freshWindow: true, strongAdContext: false);
        Assert.Null(rejected);
    }

    [Fact]
    public void Decide_Prefers_Stronger_Label_And_Checks_Description()
    {
        var fromDesc = AdRules.Decide(null, "跳过广告 3秒", TopRightSmall, W, H, false, false);
        Assert.NotNull(fromDesc);
        Assert.Equal(SkipLabelKind.StrongSkip, fromDesc!.Value.Kind);

        var plain = AdRules.Decide("跳过", null, TopRightSmall, W, H, false, true);
        Assert.NotNull(plain);
        Assert.Equal(SkipLabelKind.PlainSkip, plain!.Value.Kind);

        var rejected = AdRules.Decide("跳过", null, BottomRightSmall, W, H, true, true);
        Assert.Null(rejected);
    }

    [Theory]
    [InlineData("摇一摇跳转详情", true)]
    [InlineData("摇动手机 打开淘宝", true)]
    [InlineData("扭一扭 查看更多", true)]
    [InlineData("Shake to open", true)]
    [InlineData("点击跳过", false)]
    public void ShakeMarker(string text, bool expected)
        => Assert.Equal(expected, AdRules.IsShakeAdMarker(text));

    [Fact]
    public void AdContextMarker()
    {
        Assert.True(AdRules.IsAdContextMarker("广告"));
        Assert.True(AdRules.IsAdContextMarker("摇一摇"));
        Assert.True(AdRules.IsAdContextMarker("跳过 3s"));
        Assert.False(AdRules.IsAdContextMarker("设置"));
    }

    [Theory]
    [InlineData("即将离开当前应用，打开淘宝", true)]
    [InlineData("要在“淘宝”中打开吗？", true)]
    [InlineData("将在淘宝中打开", true)]
    [InlineData("打开其他应用", true)]
    [InlineData("Open with", true)]
    [InlineData("取消", false)]
    [InlineData("这是一个普通页面", false)]
    public void ExternalOpenDialog(string text, bool expected)
        => Assert.Equal(expected, AdRules.IsExternalOpenDialogText(text));

    [Theory]
    [InlineData("取消", true)]
    [InlineData("不允许", true)]
    [InlineData("以后再说", true)]
    [InlineData("Cancel", true)]
    [InlineData("取消打开", true)]
    [InlineData("确定", false)]
    [InlineData("取消订单并退款", false)]
    public void CancelLabel(string text, bool expected)
        => Assert.Equal(expected, AdRules.IsCancelLabel(text));

    [Fact]
    public void KnownTargets()
    {
        Assert.True(AdRules.ShouldGuardJumpTarget("com.taobao.taobao"));
        Assert.True(AdRules.ShouldGuardJumpTarget("com.xunmeng.pinduoduo"));
        Assert.False(AdRules.ShouldGuardJumpTarget("com.example.other"));
        Assert.False(AdRules.ShouldGuardJumpTarget(null));
        Assert.Equal("淘宝", AdRules.GetJumpTargetName("com.taobao.taobao"));
        Assert.True(AdRules.IsSystemDialogPackage("android"));
    }

    [Fact]
    public void UnlabeledCornerSkip_Matches_12306_Ad_Page()
    {
        // 12306 开屏广告：右上角“跳过”TextView，文字和描述都为空
        var skip = new Bounds(864, 150, 1008, 225);
        Assert.True(AdRules.IsUnlabeledCornerSkip(skip, W, H, pageIsSplashAd: true));
        // 非广告页不能点
        Assert.False(AdRules.IsUnlabeledCornerSkip(skip, W, H, pageIsSplashAd: false));
    }

    [Fact]
    public void UnlabeledCornerSkip_Rejects_Non_Skip_Nodes()
    {
        // 顶部左侧、中间、全屏、过大的右上角容器都不算
        Assert.False(AdRules.IsUnlabeledCornerSkip(TopLeftSmall, W, H, pageIsSplashAd: true));
        Assert.False(AdRules.IsUnlabeledCornerSkip(Center, W, H, pageIsSplashAd: true));
        Assert.False(AdRules.IsUnlabeledCornerSkip(new Bounds(0, 0, W, H), W, H, pageIsSplashAd: true));
        Assert.False(AdRules.IsUnlabeledCornerSkip(new Bounds(720, 0, 1080, 390), W, H, pageIsSplashAd: true));
        // 右下角也不算
        Assert.False(AdRules.IsUnlabeledCornerSkip(BottomRightSmall, W, H, pageIsSplashAd: true));
    }

    [Fact]
    public void SplashDialogSkipAnchor_Known_For_12306()
    {
        var anchor = AdRules.GetSplashDialogSkipAnchor("com.MobileTicket");
        Assert.NotNull(anchor);
        Assert.InRange(anchor!.Value.X, 0.7f, 0.95f);
        Assert.InRange(anchor.Value.Y, 0.03f, 0.15f);
        Assert.Null(AdRules.GetSplashDialogSkipAnchor("com.example.other"));
        Assert.Null(AdRules.GetSplashDialogSkipAnchor(null));
    }

    [Theory]
    [InlineData("上滑或点击跳转至详情页", true)]
    [InlineData("跳转至详情页", true)]
    [InlineData("上滑跳转", true)]
    [InlineData("广告", false)]
    [InlineData("查看详情", false)]
    [InlineData("", false)]
    public void AdJumpHint(string text, bool expected)
        => Assert.Equal(expected, AdRules.IsAdJumpHint(text));
}
