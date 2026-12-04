using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Watermark.Avalonia.Controls;

namespace Watermark.MobileUI;

/// <summary>The original FirstPage layout, with an independently scrolling body and fixed choices.</summary>
public sealed class MobilePrivacyOnboardingView : UserControl, IMobileSafeAreaAware, IDisposable
{
    private readonly Border scrollFrame, actions, access, logoSurface;
    private readonly StackPanel body = new() { MaxWidth = 720 }, hero = new(), choices = new() { MaxWidth = 720 };
    private readonly Grid brand = new() { ColumnSpacing = 10 }, content = new();
    private readonly TextBlock title = Copy("你的照片，只留在设备里", 32, weight: FontWeight.Bold);
    private readonly Border badge;
    private readonly List<Border> accessRows = [];
    private readonly Image logo;
    private readonly Button agree, decline, protocol, privacy;
    private readonly TextBlock agreeLabel = Copy("同意并开始使用", 12.64, Brushes.White, (FontWeight)780);
    private Thickness safe;
    private bool disposed;
    internal Bitmap AppIcon { get; }
    public event Action<bool>? ChoiceRequested;
    public event Action<string>? LinkRequested;

    public MobilePrivacyOnboardingView()
    {
        Focusable = true; TopLevel.SetAutoSafeAreaPadding(this, false);
        using (var stream = AssetLoader.Open(new Uri("avares://Watermark.MobileUI/Assets/app-icon.png"))) AppIcon = Bitmap.DecodeToWidth(stream, 92);
        logo = new() { Source = AppIcon, Stretch = Stretch.UniformToFill };
        logoSurface = new() { Child = logo, Background = Brushes.White, BorderBrush = MobileVisuals.Brush("#141E293B"), BorderThickness = new(1), CornerRadius = new(13), ClipToBounds = true, BoxShadow = new(new BoxShadow { Blur = 20, OffsetY = 8, Color = Color.Parse("#1F1E3D6E") }) }; brand.Children.Add(logoSurface);
        var names = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Copy("水印相框软件", 13.44, weight: FontWeight.Bold)); var subtitle = Copy("轻影 · LITOGRAPH", 8.32, Muted, (FontWeight)750); subtitle.LetterSpacing = 8.32 * .13; names.Children.Add(subtitle); Grid.SetColumn(names, 1); brand.Children.Add(names);
        var step = Copy("首次使用设置", 10.24, Blue, (FontWeight)750); step.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(step, 2); brand.Children.Add(step); body.Children.Add(brand);
        var kicker = Copy("隐私优先 · 本地创作", 10.56, Blue, (FontWeight)820); kicker.LetterSpacing = 10.56 * .11; hero.Children.Add(kicker); title.Margin = new(0, 5, 0, 0); hero.Children.Add(title);
        var introduction = Copy("模板、调色与导出默认在本机完成，不会为了处理照片而上传原图。", 12, Muted); introduction.LineHeight = 18.6; introduction.Margin = new(0, 8, 0, 0); hero.Children.Add(introduction);
        var local = new Grid { ColumnDefinitions = new("16,*"), ColumnSpacing = 6 }; local.Children.Add(MobileVisuals.Icon("device-mobile", 16, Blue)); var localText = Copy("默认本地处理 · 启动时不索取相册权限", 9.92, Blue, (FontWeight)750); Grid.SetColumn(localText, 1); local.Children.Add(localText);
        badge = new() { Child = local, MinHeight = 32, Padding = new(11, 0), CornerRadius = new(999), Background = MobileVisuals.Brush("#CCFFFFFF"), BorderBrush = MobileVisuals.Brush("#21155FCF"), BorderThickness = new(1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 10, 0, 0) }; hero.Children.Add(badge); content.Children.Add(hero);
        var accessBody = new StackPanel(); var accessKicker = Copy("按需授权", 9.6, Blue, FontWeight.ExtraBold); accessKicker.LetterSpacing = .96; accessBody.Children.Add(accessKicker); var accessTitle = Copy("只在你使用对应功能时访问", 14.4, weight: FontWeight.Bold); accessTitle.LetterSpacing = -.02 * 14.4; accessTitle.Margin = new(0, 2, 0, 8); accessBody.Children.Add(accessTitle);
        foreach (var (label, description, icon, background, color) in new[] {
            ("选择照片", "点击导入时才打开系统相册，不扫描整个相册。", "images", "#E9F2FF", "#155FCF"),
            ("保存作品", "点击导出时才写入照片或你选择的位置。", "tray-arrow-down", "#E9F7F1", "#187052"),
            ("联网服务", "仅用于账号、模板市场、收藏与版本更新。", "cloud", "#FFF2DF", "#A85E0A") })
        {
            var row = new Grid { ColumnDefinitions = new("38,*"), ColumnSpacing = 11 };
            row.Children.Add(new Border { Width = 38, Height = 38, CornerRadius = new(12), Background = MobileVisuals.Brush(background), Child = MobileVisuals.Icon(icon, 15.2, MobileVisuals.Brush(color)), VerticalAlignment = VerticalAlignment.Center });
            var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center }; copy.Children.Add(Copy(label, 11.84, weight: FontWeight.Bold)); var detail = Copy(description, 10.08, Muted); detail.LineHeight = 14.112; copy.Children.Add(detail); Grid.SetColumn(copy, 1); row.Children.Add(copy);
            var surface = new Border { Child = row, BorderBrush = Line, BorderThickness = new(0, accessRows.Count == 0 ? 0 : 1, 0, 0), Padding = new(0, 7), MinHeight = 57 }; accessRows.Add(surface); accessBody.Children.Add(surface);
        }
        var commitment = new Grid { ColumnDefinitions = new("22,*"), ColumnSpacing = 8 }; commitment.Children.Add(MobileVisuals.Icon("eye-slash", 14.4, Blue)); var promise = Copy("创作图片默认不上云，权限可在系统设置中随时修改。", 9.76, Muted); promise.LineHeight = 13.664; Grid.SetColumn(promise, 1); commitment.Children.Add(promise);
        accessBody.Children.Add(new Border { Child = commitment, Padding = new(10, 9), Background = MobileVisuals.Brush("#11155FCF"), CornerRadius = new(12), Margin = new(0, 8, 0, 0) });
        access = new() { Child = accessBody, Padding = new(15, 14, 15, 12), CornerRadius = new(20), Background = MobileVisuals.Brush("#E6FFFFFF"), BorderBrush = Line, BorderThickness = new(1), BoxShadow = new(new BoxShadow { OffsetY = 13, Blur = 34, Color = Color.Parse("#12293954") }), VerticalAlignment = VerticalAlignment.Top }; content.Children.Add(access); body.Children.Add(content);
        scrollFrame = new() { Child = body }; var scroll = new ScrollViewer { Content = scrollFrame, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        var terms = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Orientation = Orientation.Horizontal, Margin = new(0, 0, 0, 7) }; terms.Children.Add(Copy("继续即表示你已阅读并同意", 9.44, Muted));
        protocol = Link("《用户协议》", "https://thankful.top/protocol"); terms.Children.Add(protocol); terms.Children.Add(Copy("和", 9.44, Muted)); privacy = Link("《隐私协议》", "https://thankful.top/private"); terms.Children.Add(privacy); choices.Children.Add(terms);
        agree = MobileApplicationForms.Action("同意并开始使用", "", new LinearGradientBrush { StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(1, 1, RelativeUnit.Relative), GradientStops = new() { new(Color.Parse("#1767DA"), 0), new(Color.Parse("#0F50AF"), 1) } }, Brushes.White);
        var primary = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; primary.Children.Add(agreeLabel); primary.Children.Add(MobileVisuals.Icon("arrow-right", 20, Brushes.White)); agree.Content = primary; agree.MinHeight = 48; agree.CornerRadius = new(14); agree.Padding = new(12, 0); agree.Click += (_, _) => ChoiceRequested?.Invoke(true);
        var primarySurface = new Border { Child = agree, CornerRadius = new(14), BoxShadow = new(new BoxShadow { Blur = 22, OffsetY = 9, Color = Color.Parse("#38155FCF") }) }; choices.Children.Add(primarySurface);
        decline = MobileApplicationForms.Action("暂不同意，先浏览应用", "暂不同意，先浏览应用", foreground: Muted); decline.Content = Copy("暂不同意，先浏览应用", 10.88, Muted, (FontWeight)680); decline.MinHeight = 38; decline.CornerRadius = new(14); decline.Click += (_, _) => ChoiceRequested?.Invoke(false); choices.Children.Add(decline);
        actions = new() { Child = choices, Background = MobileVisuals.Brush("#F7FFFFFF"), BorderBrush = Line, BorderThickness = new(0, 1, 0, 0), BoxShadow = new(new BoxShadow { OffsetY = -10, Blur = 28, Color = Color.Parse("#0F1E293B") }) };
        var rows = new Grid { RowDefinitions = new("*,Auto") }; rows.Children.Add(scroll); Grid.SetRow(actions, 1); rows.Children.Add(actions);
        var root = new Grid(); root.Children.Add(new PrivacyPaper()); root.Children.Add(rows); Content = root; SizeChanged += (_, _) => Resize(); Resize();
    }
    private static readonly IBrush Blue = MobileVisuals.Brush("#155FCF"), Muted = MobileVisuals.Brush("#69758A"), Line = MobileVisuals.Brush("#171E293B");
    private static readonly FontFamily UiFonts = new("Microsoft YaHei UI,PingFang SC,sans-serif");
    private static TextBlock Copy(string text, double size, IBrush? brush = null, FontWeight? weight = null)
    {
        var face = NativeCssFontWeight.SystemTypeface(UiFonts, weight ?? FontWeight.Normal);
        var copy = MobileVisuals.Text(text, size, brush ?? MobileVisuals.Brush("#142038"), face.Weight); copy.FontFamily = face.FontFamily; copy.TextWrapping = TextWrapping.Wrap; return copy;
    }
    private Button Link(string label, string url)
    {
        var button = MobileApplicationForms.Action(label, "", foreground: Blue); button.Content = Copy(label, 9.44, Blue, (FontWeight)720); button.MinHeight = 0; button.Padding = new(1, 0); button.CornerRadius = new(0); button.Click += (_, _) => LinkRequested?.Invoke(url); return button;
    }
    public void SetWorking(bool busy) { agree.IsEnabled = decline.IsEnabled = protocol.IsEnabled = privacy.IsEnabled = !busy; agreeLabel.Text = busy ? "正在保存…" : "同意并开始使用"; }
    public void ApplySafeArea(Thickness padding) { safe = padding; Resize(); }
    private void Resize()
    {
        var wide = Bounds.Width >= 720; var shortScreen = Bounds.Height <= 700;
        scrollFrame.Padding = new(Math.Max(wide ? 32 : 18, safe.Left), Math.Max(wide ? 28 : shortScreen ? 8 : 12, safe.Top), Math.Max(wide ? 32 : 18, safe.Right), wide ? 28 : 14);
        brand.ColumnDefinitions = new($"{(shortScreen ? 40 : 46)},*,Auto"); logoSurface.Width = logoSurface.Height = shortScreen ? 40 : 46; logoSurface.CornerRadius = new(shortScreen ? 11 : 13);
        content.ColumnDefinitions = new(wide ? "0.9*,1.1*" : "*"); if (wide) content.ColumnDefinitions[1].MinWidth = 360; content.RowDefinitions = new(wide ? "Auto" : "Auto,Auto"); content.ColumnSpacing = wide ? 34 : 0; content.RowSpacing = shortScreen ? 10 : 14; content.Margin = new(0, wide ? 44 : shortScreen ? 10 : 16, 0, 0); Grid.SetColumn(access, wide ? 1 : 0); Grid.SetRow(access, wide ? 0 : 1);
        // Use the font's line metrics so the title's glyphs fit within the TextBlock.
        title.FontSize = Math.Clamp(Bounds.Width * .071, 27.52, 40.8); title.LetterSpacing = -.055 * title.FontSize; hero.Margin = new(0, wide ? 8 : 0, 0, 0);
        ((TextBlock)hero.Children[2]).Margin = new(0, shortScreen ? 5 : 8, 0, 0); badge.MinHeight = shortScreen ? 29 : 32; badge.Margin = new(0, shortScreen ? 7 : 10, 0, 0);
        access.Padding = new(15, shortScreen ? 10 : 14, 15, shortScreen ? 9 : 12); foreach (var row in accessRows) { row.MinHeight = shortScreen ? 51 : 57; row.Padding = new(0, shortScreen ? 5 : 7); }
        actions.Padding = new(Math.Max(wide ? 32 : 18, safe.Left), shortScreen ? 7 : 9, Math.Max(wide ? 32 : 18, safe.Right), Math.Max(8, safe.Bottom));
        ((Border)agree.Parent!).MaxWidth = decline.MaxWidth = wide ? 520 : double.PositiveInfinity;
    }
    public void Dispose() { if (disposed) return; disposed = true; logo.Source = null; AppIcon.Dispose(); }
    private sealed class PrivacyPaper : Control
    {
        public PrivacyPaper() => IsHitTestVisible = false;
        public override void Render(DrawingContext context)
        {
            var rect = new Rect(Bounds.Size);
            context.FillRectangle(new LinearGradientBrush { StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative), GradientStops = new() { new(Color.Parse("#F8FBFF"), 0), new(Color.Parse("#F4F7FB"), 1) } }, rect);
            var radius = Math.Sqrt(Bounds.Width * Bounds.Width * .92 * .92 + Bounds.Height * Bounds.Height) * .3;
            context.FillRectangle(new RadialGradientBrush { Center = new(.92, 0, RelativeUnit.Relative), GradientOrigin = new(.92, 0, RelativeUnit.Relative), RadiusX = new(radius, RelativeUnit.Absolute), RadiusY = new(radius, RelativeUnit.Absolute), GradientStops = new() { new(Color.Parse("#21155FCF"), 0), new(Colors.Transparent, 1) } }, rect);
        }
    }
}
