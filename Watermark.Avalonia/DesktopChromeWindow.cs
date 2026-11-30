using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

/// <summary>Shared desktop frame adapted from FKFinder's AppWindow.</summary>
public abstract class DesktopChromeWindow : Window
{
    private static readonly IBrush FrameSurface = StudioTheme.Brush("#F3F4F6");
    private static readonly IBrush FrameOutline = StudioTheme.Brush("#E8E8E8");
    internal static readonly StyledProperty<bool> IsCaptionBlockedProperty =
        AvaloniaProperty.Register<DesktopChromeWindow, bool>(nameof(IsCaptionBlocked));

    private int captionBlockCount;
    private WindowState stateBeforeFullScreen = WindowState.Normal;

    internal bool IsCaptionBlocked => GetValue(IsCaptionBlockedProperty);

    protected DesktopChromeWindow()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsWindows()) return;

        // Keep the platform resize frame. AppKit requires an extended client area
        // to let the custom caption occupy the hidden system title bar.
        SystemDecorations = SystemDecorations.BorderOnly;
        ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.NoChrome;
        ExtendClientAreaTitleBarHeightHint = 0;
        ExtendClientAreaToDecorationsHint = OperatingSystem.IsMacOS();
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        TransparencyBackgroundFallback = FrameSurface;
        Template = new FuncControlTemplate<DesktopChromeWindow>((window, names) => window.BuildFrame(names));
    }

    protected override Type StyleKeyOverride => typeof(Window);

    internal void SetCaptionBlocked(bool blocked)
    {
        captionBlockCount = blocked ? captionBlockCount + 1 : Math.Max(0, captionBlockCount - 1);
        SetValue(IsCaptionBlockedProperty, captionBlockCount > 0);
    }

    internal void ToggleMaximize()
    {
        if (!CanMaximize || IsCaptionBlocked || WindowState is not (WindowState.Normal or WindowState.Maximized))
            return;

        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    internal void ToggleFullScreen()
    {
        if (!CanMaximize || IsCaptionBlocked) return;
        WindowState = WindowState == WindowState.FullScreen ? stateBeforeFullScreen : WindowState.FullScreen;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || IsCaptionBlocked) return;

        var mac = OperatingSystem.IsMacOS();
        var closeRequested = mac
            ? e.Key == Key.W && e.KeyModifiers == KeyModifiers.Meta
            : OperatingSystem.IsWindows() && e.Key == Key.F4 && e.KeyModifiers == KeyModifiers.Alt;
        if (closeRequested)
        {
            e.Handled = true;
            Close();
        }
        else if (mac && e.Key == Key.F && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Meta) && CanMaximize)
        {
            e.Handled = true;
            ToggleFullScreen();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && WindowState is WindowState.Normal or WindowState.Maximized)
            stateBeforeFullScreen = WindowState;
    }

    private Control BuildFrame(INameScope names)
    {
        var fallback = new Border { Name = "PART_TransparencyFallback", IsHitTestVisible = false };
        names.Register(fallback.Name, fallback);

        var content = new ContentPresenter { Name = "PART_ContentPresenter" };
        names.Register(content.Name, content);
        content[!ContentPresenter.ContentProperty] = new TemplateBinding(ContentProperty);
        content[!ContentPresenter.ContentTemplateProperty] = new TemplateBinding(ContentTemplateProperty);
        content[!ContentPresenter.HorizontalContentAlignmentProperty] = new TemplateBinding(HorizontalContentAlignmentProperty);
        content[!ContentPresenter.VerticalContentAlignmentProperty] = new TemplateBinding(VerticalContentAlignmentProperty);
        content[!MarginProperty] = new TemplateBinding(PaddingProperty);

        var caption = new DesktopWindowTitleBar(this);
        caption.Bind(IsEnabledProperty, this.GetObservable(IsCaptionBlockedProperty, blocked => !blocked));
        var captionShield = new Border { Background = Brushes.Black, Opacity = .32 };
        captionShield.Bind(IsVisibleProperty, this.GetObservable(IsCaptionBlockedProperty));
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(content, 1);
        grid.Children.Add(caption);
        grid.Children.Add(captionShield);
        grid.Children.Add(content);

        var outline = new Border { IsHitTestVisible = false };
        var frame = new Border
        {
            Background = FrameSurface,
            ClipToBounds = true,
            Child = new Panel { Children = { new VisualLayerManager { Child = grid }, outline } }
        };
        frame.Bind(Border.CornerRadiusProperty, this.GetObservable(WindowStateProperty, state =>
            state is WindowState.Maximized or WindowState.FullScreen ? default : new CornerRadius(OperatingSystem.IsMacOS() ? 14 : 8)));
        outline.Bind(Border.CornerRadiusProperty, frame.GetObservable(Border.CornerRadiusProperty));
        outline.Bind(IsVisibleProperty, this.GetObservable(WindowStateProperty, state =>
            state is not (WindowState.Maximized or WindowState.FullScreen)));
        outline.BorderBrush = FrameOutline;
        outline.BorderThickness = new Thickness(OperatingSystem.IsMacOS() ? .5 : 1);

        return new Panel { Children = { fallback, frame } };
    }
}
