using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Platforms.MacOS;

namespace Watermark.Avalonia;

/// <summary>Shared desktop window frame migrated from FKFinder's AppWindow for ARM macOS.</summary>
public abstract class DesktopChromeWindow : Window
{
    public static readonly StyledProperty<bool> ShowTitleBarProperty =
        AvaloniaProperty.Register<DesktopChromeWindow, bool>(nameof(ShowTitleBar), true);

    public static readonly StyledProperty<bool> ShowTitleBarDividerProperty =
        AvaloniaProperty.Register<DesktopChromeWindow, bool>(nameof(ShowTitleBarDivider), true);

    public static readonly StyledProperty<bool> ExtendContentToTopProperty =
        AvaloniaProperty.Register<DesktopChromeWindow, bool>(nameof(ExtendContentToTop));

    public static readonly StyledProperty<bool> FullHeightContentProperty =
        AvaloniaProperty.Register<DesktopChromeWindow, bool>(nameof(FullHeightContent));

    public static readonly StyledProperty<Control?> TitleBarContentProperty =
        AvaloniaProperty.Register<DesktopChromeWindow, Control?>(nameof(TitleBarContent));

    internal static readonly StyledProperty<bool> IsCaptionBlockedProperty =
        AvaloniaProperty.Register<DesktopChromeWindow, bool>(nameof(IsCaptionBlocked));

    internal static readonly StyledProperty<bool> CanCloseProperty =
        AvaloniaProperty.Register<DesktopChromeWindow, bool>(nameof(CanClose), true);

    private int captionBlockCount;
    private WindowState stateBeforeFullScreen = WindowState.Normal;
    private bool nativeChromeRefreshPending;
    private Control? titleBar;
    private ContentPresenter? contentPresenter;
    private Border? windowFrame;
    private Control? pendingToast;

    public bool ShowTitleBar { get => GetValue(ShowTitleBarProperty); set => SetValue(ShowTitleBarProperty, value); }
    public bool ShowTitleBarDivider { get => GetValue(ShowTitleBarDividerProperty); set => SetValue(ShowTitleBarDividerProperty, value); }
    public bool ExtendContentToTop { get => GetValue(ExtendContentToTopProperty); set => SetValue(ExtendContentToTopProperty, value); }
    public bool FullHeightContent { get => GetValue(FullHeightContentProperty); set => SetValue(FullHeightContentProperty, value); }
    public Control? TitleBarContent { get => GetValue(TitleBarContentProperty); set => SetValue(TitleBarContentProperty, value); }
    internal bool IsCaptionBlocked => GetValue(IsCaptionBlockedProperty);
    internal bool CanClose { get => GetValue(CanCloseProperty); set => SetValue(CanCloseProperty, value); }
    /// <summary>Full-window modal overlay host spanning both the title bar and content, seated below window traffic lights.</summary>
    internal Grid? WindowOverlayHost { get; private set; }
    /// <summary>Full-window toast layer seated above modal overlays and below window traffic lights.</summary>
    internal Grid? WindowToastHost { get; private set; }
    internal Grid GetModalOverlayHost(Grid fallback) => WindowOverlayHost ?? fallback;

    internal void AttachToast(Control toast)
    {
        pendingToast = toast;
        if (WindowToastHost is null) return;
        if (toast.Parent is Panel oldParent && !ReferenceEquals(oldParent, WindowToastHost))
            oldParent.Children.Remove(toast);
        if (!WindowToastHost.Children.Contains(toast))
            WindowToastHost.Children.Add(toast);
    }

    protected DesktopChromeWindow()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsWindows()) return;

        WindowDecorations = global::Avalonia.Controls.WindowDecorations.BorderOnly;
        // Draw the custom caption through the native frame while retaining its resize hit targets.
        ExtendClientAreaToDecorationsHint = true;
        if (OperatingSystem.IsMacOS())
            ExtendClientAreaTitleBarHeightHint = 44;
        Focusable = true;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        TransparencyBackgroundFallback = Brushes.Transparent;
        Template = new FuncControlTemplate<DesktopChromeWindow>((window, names) => window.BuildFrame(names));

        AddHandler(WindowOpenedEvent, (_, _) => MacWindowChrome.PrepareToShow(this));
        Opened += (_, _) =>
        {
            ApplyNativeWindowChrome();
            UpdateWindowPseudoClasses();
        };
        Closed += (_, _) => MacWindowChrome.RemoveVibrancy(this);
        Activated += (_, _) => { RequestNativeWindowChrome(); UpdateWindowPseudoClasses(); };
        Deactivated += (_, _) => UpdateWindowPseudoClasses();
        ActualThemeVariantChanged += (_, _) => RequestNativeWindowChrome();
        UpdateWindowPseudoClasses();
    }

    protected override Type StyleKeyOverride => typeof(Window);

    internal void ApplyNativeWindowChrome()
    {
        nativeChromeRefreshPending = false;
        MacWindowChrome.MakeTransparent(this);
    }

    private void RequestNativeWindowChrome()
    {
        if (nativeChromeRefreshPending) return;
        nativeChromeRefreshPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (nativeChromeRefreshPending) ApplyNativeWindowChrome();
        });
    }

    internal void SetCaptionBlocked(bool blocked)
    {
        captionBlockCount = blocked ? captionBlockCount + 1 : Math.Max(0, captionBlockCount - 1);
        var isBlocked = captionBlockCount > 0;
        SetValue(IsCaptionBlockedProperty, isBlocked);
        if (titleBar is not null)
            KeyboardNavigation.SetTabNavigation(titleBar, isBlocked ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
        UpdateWindowPseudoClasses();
    }

    internal void ToggleMaximize()
    {
        if (!CanMaximize || WindowState is not (WindowState.Normal or WindowState.Maximized))
            return;

        if (MacWindowChrome.TryToggleZoom(this, maximized =>
        {
            if (!IsVisible || WindowState == WindowState.FullScreen) return;
            var finalState = maximized ? WindowState.Maximized : WindowState.Normal;
            if (WindowState != finalState) WindowState = finalState;
        }))
            return;

        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    internal void ToggleFullScreen()
    {
        if (!CanMaximize) return;
        if (WindowState == WindowState.FullScreen)
        {
            WindowState = stateBeforeFullScreen;
            return;
        }
        stateBeforeFullScreen = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        WindowState = WindowState.FullScreen;
    }

    internal void OnCaptionPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || IsCaptionBlocked || WindowState == WindowState.FullScreen
            || !e.Pointer.IsPrimary
            || e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
            return;

        e.Handled = true;
        var isDoubleClick = OperatingSystem.IsMacOS() && e.Pointer.Type == PointerType.Mouse
            ? MacWindowChrome.IsCurrentMouseDoubleClick() || e.ClickCount == 2
            : e.ClickCount == 2;
        if (isDoubleClick)
            ToggleMaximize();
        else
            BeginMoveDrag(e);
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
        if (change.Property == WindowStateProperty)
        {
            if (OperatingSystem.IsWindows() && WindowState is (WindowState.Normal or WindowState.Maximized))
            {
                var hasResizeFrame = WindowState == WindowState.Normal;
                ExtendClientAreaToDecorationsHint = hasResizeFrame;
                WindowDecorations = hasResizeFrame ? global::Avalonia.Controls.WindowDecorations.BorderOnly : global::Avalonia.Controls.WindowDecorations.None;
            }
            if (WindowState is WindowState.Normal or WindowState.Maximized)
                stateBeforeFullScreen = WindowState;
            UpdateWindowPseudoClasses();
            RequestNativeWindowChrome();
        }
        else if (change.Property == IsVisibleProperty)
        {
            RequestNativeWindowChrome();
        }
        else if (change.Property == IsCaptionBlockedProperty
                 || change.Property == ExtendContentToTopProperty
                 || change.Property == FullHeightContentProperty
                 || change.Property == ShowTitleBarProperty)
        {
            UpdateWindowPseudoClasses();
            UpdateContentPlacement();
        }
    }

    private void UpdateWindowPseudoClasses()
    {
        PseudoClasses.Set(":titlebar-hidden", !ShowTitleBar);
        PseudoClasses.Set(":extended-content", ExtendContentToTop);
        PseudoClasses.Set(":full-height-content", FullHeightContent);
        PseudoClasses.Set(":normal", WindowState == WindowState.Normal);
        PseudoClasses.Set(":maximized", WindowState == WindowState.Maximized);
        PseudoClasses.Set(":fullscreen", WindowState == WindowState.FullScreen);
        PseudoClasses.Set(":active", IsActive);
        PseudoClasses.Set(":inactive", !IsActive);
        PseudoClasses.Set(":modal-blocked", IsCaptionBlocked);
    }

    private void UpdateContentPlacement()
    {
        if (contentPresenter is not null)
        {
            if (!ShowTitleBar)
            {
                Grid.SetRow(contentPresenter, 0);
                Grid.SetRowSpan(contentPresenter, 2);
                contentPresenter.Margin = default;
            }
            else if (ExtendContentToTop)
            {
                Grid.SetRow(contentPresenter, 0);
                Grid.SetRowSpan(contentPresenter, 2);
                contentPresenter.Margin = FullHeightContent ? default : new Thickness(0, 44, 0, 0);
            }
            else
            {
                Grid.SetRow(contentPresenter, 1);
                Grid.SetRowSpan(contentPresenter, 1);
                contentPresenter.Margin = default;
            }
        }
        if (windowFrame is not null)
        {
            var bgKey = ExtendContentToTop || this is DesktopDialogWindow ? "DialogContentBrush" : "WindowBackgroundBrush";
            windowFrame[!Border.BackgroundProperty] = windowFrame.GetResourceObservable(bgKey).ToBinding();
        }
    }

    private Control BuildFrame(INameScope names)
    {
        var fallback = new Border { Name = "PART_TransparencyFallback", IsHitTestVisible = false };
        names.Register(fallback.Name, fallback);

        var content = contentPresenter = new ContentPresenter { Name = "PART_ContentPresenter" };
        names.Register(content.Name, content);
        content[!ContentPresenter.ContentProperty] = new TemplateBinding(ContentProperty);
        content[!ContentPresenter.ContentTemplateProperty] = new TemplateBinding(ContentTemplateProperty);
        content[!ContentPresenter.HorizontalContentAlignmentProperty] = new TemplateBinding(HorizontalContentAlignmentProperty);
        content[!ContentPresenter.VerticalContentAlignmentProperty] = new TemplateBinding(VerticalContentAlignmentProperty);
        content[!MarginProperty] = new TemplateBinding(PaddingProperty);

        Control caption;
        Control? windowControls = null;
        if (this is DesktopDialogWindow)
        {
            var dialogCaption = new FKDialogTitleBar();
            dialogCaption.Bind(FKDialogTitleBar.TitleProperty, this.GetObservable(TitleProperty));
            dialogCaption.Bind(FKDialogTitleBar.CanCloseProperty, this.GetObservable(CanCloseProperty));
            dialogCaption.Bind(FKDialogTitleBar.ShowDividerProperty, this.GetObservable(ShowTitleBarDividerProperty));
            dialogCaption.CloseRequested += Close;
            dialogCaption.PointerPressed += OnCaptionPressed;
            AutomationProperties.SetAutomationId(dialogCaption, "desktop-window-title-bar");
            AutomationProperties.SetAutomationId(dialogCaption.CloseButton, "desktop-window-close");
            caption = dialogCaption;
        }
        else
        {
            var windowCaption = new DesktopWindowTitleBar(this);
            windowCaption.Bind(DesktopWindowTitleBar.TitleBarContentProperty, this.GetObservable(TitleBarContentProperty));
            windowCaption.Bind(DesktopWindowTitleBar.ShowDividerProperty, this.GetObservable(ShowTitleBarDividerProperty));
            windowControls = windowCaption.WindowControlsOverlay;
            windowControls.Bind(IsVisibleProperty, this.GetObservable(ShowTitleBarProperty));
            caption = windowCaption;
        }

        titleBar = caption;
        caption.Bind(IsVisibleProperty, this.GetObservable(ShowTitleBarProperty));
        caption.Bind(IsEnabledProperty, this.GetObservable(IsCaptionBlockedProperty, blocked => !blocked));
        if (IsCaptionBlocked)
            KeyboardNavigation.SetTabNavigation(caption, KeyboardNavigationMode.None);

        var overlayHost = WindowOverlayHost = new Grid { Name = "PART_WindowOverlayHost" };
        names.Register(overlayHost.Name, overlayHost);
        Grid.SetRow(overlayHost, 0);
        Grid.SetRowSpan(overlayHost, 2);

        var toastHost = WindowToastHost = new Grid { Name = "PART_WindowToastHost" };
        names.Register(toastHost.Name, toastHost);
        Grid.SetRow(toastHost, 0);
        Grid.SetRowSpan(toastHost, 2);
        if (pendingToast is not null) AttachToast(pendingToast);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(content, 1);
        grid.Children.Add(content);
        grid.Children.Add(caption);
        grid.Children.Add(overlayHost);
        grid.Children.Add(toastHost);
        if (windowControls is not null) grid.Children.Add(windowControls);

        var outline = new Border { IsHitTestVisible = false };
        outline[!Border.BorderBrushProperty] = outline.GetResourceObservable("WindowBorderBrush").ToBinding();
        outline.BorderThickness = new Thickness(OperatingSystem.IsMacOS() ? 0.5 : 1);

        var layers = new VisualLayerManager { Name = "PART_VisualLayerManager", EnableOverlayLayer = true, Child = grid };
        names.Register(layers.Name, layers);
        var frame = windowFrame = new Border
        {
            Name = "WindowFrame",
            ClipToBounds = true,
            Child = new Panel { Children = { layers, outline } }
        };
        names.Register(frame.Name, frame);
        UpdateContentPlacement();

        frame.Bind(Border.CornerRadiusProperty, this.GetObservable(WindowStateProperty, state =>
            state is WindowState.FullScreen ? default : new CornerRadius(OperatingSystem.IsMacOS() ? 14 : 8)));
        outline.Bind(Border.CornerRadiusProperty, frame.GetObservable(Border.CornerRadiusProperty));
        outline.Bind(IsVisibleProperty, this.GetObservable(WindowStateProperty, state => state != WindowState.FullScreen));

        return new Panel { Children = { fallback, frame } };
    }
}

/// <summary>Migrated from MacExplorer/FKFinder DialogWindow for compact modal macOS/Windows dialog windows.</summary>
public abstract class DesktopDialogWindow : DesktopChromeWindow
{
    protected DesktopDialogWindow()
    {
        ExtendContentToTop = true;
        CanResize = false;
        CanMinimize = false;
        CanMaximize = false;
        ShowTitleBarDivider = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled) return;
            if (this.GetVisualDescendants().OfType<Button>().Any(button =>
                    button.IsCancel && button.IsEffectivelyVisible && button.IsEffectivelyEnabled))
                return;
            e.Handled = true;
            HandleEscape();
        };
    }

    protected virtual void HandleEscape() => Close();
}
