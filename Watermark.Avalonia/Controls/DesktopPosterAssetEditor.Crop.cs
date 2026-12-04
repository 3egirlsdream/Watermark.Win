using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopPosterAssetEditor
{
    private static readonly (WMPosterAssetFit Fit, string Label, string Description, string Icon)[] Fits =
    [
        (WMPosterAssetFit.Cover, "裁满", "填满槽位", "arrows-out-line-horizontal"),
        (WMPosterAssetFit.Contain, "完整", "显示全图", "resize"),
        (WMPosterAssetFit.Fill, "拉伸", "铺满边界", "arrows-left-right")
    ];

    private readonly Dictionary<WMPosterAssetFit, (Button Button, PhosphorIcon Icon, NativeCssTextBlock Label)> fits = [];
    private readonly CropControls cropTools = new(assetPresentation: true);
    private readonly Grid crop;
    private Button complete = null!;
    private string? cropSource;

    private void BeginCrop()
    {
        if (closing || importing || session.SelectedAsset is not { } asset) return;
        Report(() =>
        {
            var key = $"asset:{asset.Id}:{asset.PreviewUrl}:{asset.ResourcePath}";
            if (cropSource != key)
            {
                if (Thumbnail(asset.PreviewUrl) is { } bitmap)
                    CropView.PresentSharedSource(key, bitmap, asset.PixelWidth, asset.PixelHeight);
                else if (File.Exists(asset.ResourcePath) && asset.PixelWidth > 0 && asset.PixelHeight > 0)
                {
                    using var stream = File.OpenRead(asset.ResourcePath);
                    CropView.SetSource(key, stream, asset.PixelWidth, asset.PixelHeight);
                }
                else CropView.SetSource(key, null, asset.PixelWidth, asset.PixelHeight);
                cropSource = key;
            }
            cropTools.ResetPresentation();
            RefreshFit();
            RefreshCrop();
            CropView.FitView();
            drawer.IsVisible = false;
            crop.IsVisible = true;
            CropVisibilityChanged?.Invoke(true);
            complete.Focus();
        });
    }

    private void ChangeFit(WMPosterAssetFit fit) => Report(() =>
    {
        if (session.Fit != fit) session.PreviewFit(fit);
        RefreshFit();
        RefreshCrop();
    });

    private void ChangeCrop(WMCropSettings settings) => Report(() =>
    {
        if (session.SelectedAsset is { PixelWidth: > 0, PixelHeight: > 0 } && session.CropSettings != settings)
            session.PreviewCrop(settings);
        RefreshCrop();
    });

    private void ResetCrop() => Report(() =>
    {
        if (session.Fit != WMPosterAssetFit.Cover) session.PreviewFit(WMPosterAssetFit.Cover);
        if (session.CropSettings != WMCropSettings.Identity) session.PreviewCrop(WMCropSettings.Identity);
        RefreshFit();
        RefreshCrop();
        CropView.FitView();
    });

    private void RefreshFit()
    {
        foreach (var (fit, choice) in fits)
        {
            var active = fit == session.Fit;
            choice.Button.Background = Brush(active ? "#fff8d9" : "#f2f2f3");
            choice.Button.BorderBrush = active ? Brush("#e4be1b") : Brushes.Transparent;
            choice.Label.Foreground = Brush(active ? "#332b00" : "#34353a");
            TextElement.SetForeground(choice.Icon, Brush(active ? "#594900" : "#66676d"));
        }
    }

    private void RefreshCrop()
    {
        var settings = session.CropSettings;
        var asset = session.SelectedAsset!;
        cropTools.IsEnabled = asset.PixelWidth > 0 && asset.PixelHeight > 0 && (!collageFrame || session.Fit == WMPosterAssetFit.Cover);
        CropView.IsEnabled = cropTools.IsEnabled;
        cropTools.Present(settings, asset.PixelWidth, asset.PixelHeight);
        CropView.SetSettings(collageFrame && session.Fit == WMPosterAssetFit.Contain ? WMCropSettings.Identity : settings);
    }

    private void Complete()
    {
        if (closing || session.SelectedAsset is not { } asset) return;
        Report(() =>
        {
            session.Confirm();
            if (!collageFrame) Track(RememberAsync(asset));
            CloseRequested?.Invoke();
        });
    }

    private async Task RememberAsync(WMPosterAssetReference asset)
    {
        try { await library.RememberUseAsync(asset); }
        catch (Exception error) { Notice?.Invoke($"素材已替换，但最近记录保存失败：{error.Message}", true); }
    }

    private Grid BuildCrop(string targetName)
    {
        var layout = new Grid { RowDefinitions = new("58,*,61") };
        var step = new Border { CornerRadius = new(24), Background = Brush("#f0f0f1"), Padding = new Thickness(9, 5),
            VerticalAlignment = VerticalAlignment.Center, Child = Copy("2 / 2", 10, 15, "#73747a", 720) };
        AutomationProperties.SetName(step, "第 2 步，共 2 步");
        step.IsVisible = !collageFrame;
        layout.Children.Add(Header("裁剪与适配", $"调整 {targetName} · 完成后记入一次撤销",
            collageFrame ? "返回拼图" : "返回素材资源库", step, out _));

        var options = collageFrame ? Fits[..2] : Fits;
        var fitButtons = new Grid { ColumnDefinitions = new(collageFrame ? "*,*" : "*,*,*"), ColumnSpacing = 7 };
        for (var i = 0; i < options.Length; i++)
        {
            var option = options[i];
            var icon = Icon(option.Icon, "#66676d");
            var label = Copy(option.Label, 11, 13.2, "#34353a", 700);
            var descriptions = new StackPanel { Children = { label, Copy(option.Description, 9, 11.7, "#8a8b90") } };
            var row = new Grid { ColumnDefinitions = new("24,*"), ColumnSpacing = 4, Children = { icon } };
            Place(row, descriptions, 0, 1);
            var button = Surface(row, option.Label, () => ChangeFit(option.Fit), 48, "#f2f2f3", 8, new Thickness(8, 0));
            button.BorderThickness = new(1);
            fits.Add(option.Fit, (button, icon, label));
            Place(fitButtons, button, 0, i);
        }
        var fitGroup = new StackPanel { Spacing = 7, Children = { Copy("适配方式", 10, 15, "#5c5d63", 720), fitButtons } };
        cropTools.SettingsChanged += ChangeCrop;
        CropView.SettingsChanged += ChangeCrop;
        CropView.ApplyRequested += Complete;
        CropView.CancelRequested += Back;
        var body = new StackPanel { Margin = new Thickness(18), Spacing = 11, Children = { fitGroup, cropTools } };
        Place(layout, BodyScroll(body), 1);

        var resetContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children =
        {
            Icon("arrow-counter-clockwise", "#68696f"), Copy("重置", 11, 16.5, "#68696f")
        } };
        var reset = Surface(resetContent, "重置", ResetCrop, 36, "transparent", 8, new Thickness(10, 0));
        reset.Classes.Add("designer-asset-plain");
        reset.HorizontalContentAlignment = HorizontalAlignment.Center;
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        complete = Command("完成", Complete, 36, "#ffc400", "#292300", 7, weight: 760, padding: new Thickness(18, 0));
        complete.MinWidth = 88;
        complete.HorizontalAlignment = HorizontalAlignment.Right;
        var commands = new Grid { Margin = new Thickness(18, 12), Children = { reset, complete } };
        Place(layout, new Border { BorderBrush = Brush("#e3e3e5"), BorderThickness = new Thickness(0, 1, 0, 0), Child = commands }, 2);
        return layout;
    }

    private Border Header(string title, string subtitle, string backLabel, Control trailing, out Button back)
    {
        back = Surface(Icon("arrow-left", "#5f6065"), backLabel, Back, 38, "transparent", 8);
        back.Classes.Add("designer-asset-plain");
        var description = Copy(subtitle, 10, 15, "#85858a");
        description.TextTrimming = TextTrimming.CharacterEllipsis;
        var copy = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
            Children = { Copy(title, 15, 18, "#20242a", 760), description } };
        var row = new Grid { ColumnDefinitions = new("38,*,Auto"), ColumnSpacing = 10, Margin = new Thickness(12, 7), Children = { back } };
        Place(row, copy, 0, 1);
        Place(row, trailing, 0, 2);
        return Separator(row, "#e1e4e9");
    }

    private static ScrollViewer BodyScroll(Control content) => new()
    {
        Content = content,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Top,
        AllowAutoHide = false,
        Classes = { "desktop-webview-scroll" }
    };

    private static Button Command(string label, Action action, double height, string background,
        string foreground, double corner, int weight, Thickness padding)
    {
        var content = Copy(label, 12, 18, foreground, weight);
        content.TextAlignment = TextAlignment.Center;
        return Surface(content, label, action, height, background, corner, padding);
    }

    private static Button Surface(Control content, string label, Action action, double height,
        string background, double corner = 0, Thickness padding = default)
    {
        var button = new Button
        {
            Content = content, Height = height, Padding = padding, MinWidth = 0, MinHeight = 0, BorderThickness = default,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brush(background), CornerRadius = new(corner), Cursor = new Cursor(StandardCursorType.Hand),
            Classes = { "designer-asset-command" }
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => { if (button.IsEffectivelyEnabled && button.IsEffectivelyVisible) action(); };
        return button;
    }

    private static PhosphorIcon Icon(string name, string color, double size = 24)
    {
        var icon = new PhosphorIcon(name) { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(icon, Brush(color));
        return icon;
    }

    private static NativeCssTextBlock Copy(string text, double size, double lineHeight, string color, int weight = 400)
    {
        var label = new NativeCssTextBlock
        {
            Text = text, FontSize = size, LineHeight = lineHeight, Foreground = Brush(color),
            VerticalAlignment = VerticalAlignment.Center
        };
        SetWeight(label, weight);
        return label;
    }

    private static void SetWeight(NativeCssTextBlock label, int weight)
    {
        var family = DesktopColorTypography.Family;
        label.FontWeight = (FontWeight)weight;
        label.FontFamily = weight == 400 ? family : NativeCssSystemFonts.Resolve(family, label.FontWeight);
    }

    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));

    private static Border Separator(Control content, string color) => new()
    {
        Child = content, BorderBrush = Brush(color), BorderThickness = new Thickness(0, 0, 0, 1)
    };

    private static void Place(Grid grid, Control control, int row, int column = 0)
    {
        SetRow(control, row);
        SetColumn(control, column);
        grid.Children.Add(control);
    }
}
