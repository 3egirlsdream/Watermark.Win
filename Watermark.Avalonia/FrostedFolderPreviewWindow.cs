using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

/// <summary>
/// Standalone showcase window faithfully replicating the Frosted PP Portfolio Folder prototype
/// with live theme/view switching, parameter sliders, hover/expand animations, and modal preview.
/// </summary>
public sealed class FrostedFolderPreviewWindow : Window
{
    private readonly IReadOnlyList<FrostedFolderItem> folders = FrostedFolderArtworks.CreateDemoFolders();
    private readonly List<FrostedFolderControl> folderControls = [];

    private FrostedFolderTheme currentTheme = FrostedFolderTheme.Warm;
    private FrostedFolderViewMode currentView = FrostedFolderViewMode.Flat;
    private double currentSpread = 1.0;
    private double currentBlur = 11.0;
    private double currentSize = 200.0;
    private bool forceHover;
    private string? selectedFolderId;

    // Themed UI elements updated on theme switch
    private readonly Border canvasRoot;
    private readonly Border toolbarCard;
    private readonly TextBlock toolbarBrandText;
    private readonly Border toolbarDivider;
    private readonly Border viewSegmentTrack;
    private readonly Border themeSegmentTrack;
    private readonly PillButton btnViewFlat;
    private readonly PillButton btnViewTilted;
    private readonly PillButton btnThemeWarm;
    private readonly PillButton btnThemeLight;
    private readonly PillButton btnThemeDark;
    private readonly PillButton btnForceHover;
    private readonly List<MinimalRangeSlider> rangeSliders = [];
    private readonly List<TextBlock> secondaryLabels = [];
    private readonly List<TextBlock> primaryLabels = [];
    private readonly UniformGrid folderGrid;

    // Modal overlay elements & animation state
    private readonly Grid modalBackdrop;
    private readonly Border modalScrim;
    private readonly Border modalPanel;
    private readonly TextBlock modalTitle;
    private readonly TextBlock modalMeta;
    private readonly PillButton btnCloseModal;
    private readonly Grid modalCardsGrid;
    private readonly ScaleTransform modalScaleTransform = new(0.95, 0.95);
    private readonly TranslateTransform modalTranslateTransform = new(0, 10);

    private double modalProgress;
    private double modalTarget;
    private bool modalFramePending;
    private TimeSpan? modalLastTime;

    public FrostedFolderPreviewWindow()
    {
        Title = "磨砂 PP 文件夹交互组件 — Frosted Portfolio Folder";
        Width = 1240;
        Height = 840;
        MinWidth = 680;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = StudioTheme.UiFont;

        // 1. Root canvas with smooth 350ms background color transition across themes
        canvasRoot = new Border
        {
            Transitions =
            [
                new BrushTransition
                {
                    Property = Border.BackgroundProperty,
                    Duration = TimeSpan.FromMilliseconds(350),
                    Easing = new CubicEaseOut()
                }
            ]
        };

        var rootOverlay = new Grid();

        // 2. Main scrollable explorer content (scrolls smoothly beneath the sticky glass toolbar)
        var mainStack = new StackPanel
        {
            MaxWidth = 1152,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(24, 108, 24, 64),
            Spacing = 24
        };

        // Page header
        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 0) };
        var titleStack = new StackPanel { Spacing = 4 };
        var pageTitle = new TextBlock
        {
            Text = "文件资源管理器 · 磨砂文件夹预览",
            FontSize = 20,
            FontWeight = FontWeight.SemiBold
        };
        primaryLabels.Add(pageTitle);

        var pageSubtitle = new TextBlock
        {
            Text = "将鼠标悬停在文件夹上查看 3D 翻盖与三图扇形展开动效，点击文件夹可打开内部预览。",
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap
        };
        secondaryLabels.Add(pageSubtitle);

        titleStack.Children.Add(pageTitle);
        titleStack.Children.Add(pageSubtitle);
        headerGrid.Children.Add(titleStack);

        var statusText = new TextBlock
        {
            Text = $"{folders.Count} 个文件夹",
            FontSize = 12,
            FontFamily = StudioTheme.MonoFont,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(16, 0, 0, 2)
        };
        secondaryLabels.Add(statusText);
        Grid.SetColumn(statusText, 1);
        headerGrid.Children.Add(statusText);
        mainStack.Children.Add(headerGrid);

        // Responsive folder grid
        folderGrid = new UniformGrid
        {
            Columns = 3,
            ColumnSpacing = 28,
            RowSpacing = 28,
            ClipToBounds = false
        };

        foreach (var folder in folders)
        {
            var control = new FrostedFolderControl
            {
                Item = folder,
                FolderSize = currentSize,
                BlurAmount = currentBlur,
                Spread = currentSpread,
                ViewMode = currentView,
                FolderTheme = currentTheme,
                ForceHover = forceHover,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            control.Activated += (_, activatedItem) => SelectAndOpenFolder(activatedItem);
            folderControls.Add(control);
            folderGrid.Children.Add(control);
        }

        mainStack.Children.Add(folderGrid);

        var scroller = new ScrollViewer
        {
            Content = mainStack,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        rootOverlay.Children.Add(scroller);

        // 3. Sticky floating frosted glass control toolbar
        var toolbarHost = new Grid
        {
            MaxWidth = 1200,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(20, 16, 20, 0)
        };

        var toolbarBlur = new FrostedBackdropSurface { Sigma = 14, Radius = 16, MirrorEdges = true };
        var toolbarCard = this.toolbarCard = new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 10),
            BoxShadow = BoxShadows.Parse("0 10 30 -10 #18000000")
        };

        var toolbarWrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 10,
            LineSpacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };

        // Brand badge
        var brandRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        brandRow.Children.Add(new Ellipse
        {
            Width = 10,
            Height = 10,
            Fill = new SolidColorBrush(Color.Parse("#10B981")),
            VerticalAlignment = VerticalAlignment.Center
        });
        toolbarBrandText = new TextBlock
        {
            Text = "PP Frosted Folder",
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        primaryLabels.Add(toolbarBrandText);
        brandRow.Children.Add(toolbarBrandText);

        toolbarDivider = new Border
        {
            Width = 1,
            Height = 18,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        brandRow.Children.Add(toolbarDivider);
        toolbarWrap.Children.Add(brandRow);

        // View mode pill switcher
        btnViewFlat = new PillButton("正视平面", isActive: true);
        btnViewTilted = new PillButton("微斜透视", isActive: false);
        btnViewFlat.Clicked += () => SetViewMode(FrostedFolderViewMode.Flat);
        btnViewTilted.Clicked += () => SetViewMode(FrostedFolderViewMode.Tilted);
        viewSegmentTrack = CreateSegmentTrack(btnViewFlat, btnViewTilted);
        toolbarWrap.Children.Add(viewSegmentTrack);

        // Theme pill switcher
        btnThemeWarm = new PillButton("暖调工作室", isActive: true);
        btnThemeLight = new PillButton("极简浅色", isActive: false);
        btnThemeDark = new PillButton("柔和暗色", isActive: false);
        btnThemeWarm.Clicked += () => SetTheme(FrostedFolderTheme.Warm);
        btnThemeLight.Clicked += () => SetTheme(FrostedFolderTheme.Light);
        btnThemeDark.Clicked += () => SetTheme(FrostedFolderTheme.Dark);
        themeSegmentTrack = CreateSegmentTrack(btnThemeWarm, btnThemeLight, btnThemeDark);
        toolbarWrap.Children.Add(themeSegmentTrack);

        // Parameter sliders
        var spreadSlider = CreateSliderGroup("展开幅度", 0.5, 1.6, 0.05, currentSpread, v => $"{v:0.0}x", v =>
        {
            currentSpread = v;
            foreach (var c in folderControls) c.Spread = v;
        });
        var blurSlider = CreateSliderGroup("磨砂雾度", 4, 20, 1, currentBlur, v => $"{Math.Round(v):0}px", v =>
        {
            currentBlur = Math.Round(v);
            foreach (var c in folderControls) c.BlurAmount = currentBlur;
        });
        var sizeSlider = CreateSliderGroup("图标尺寸", 140, 260, 4, currentSize, v => $"{Math.Round(v):0}px", v =>
        {
            currentSize = Math.Round(v);
            foreach (var c in folderControls) c.FolderSize = currentSize;
        });
        toolbarWrap.Children.Add(spreadSlider);
        toolbarWrap.Children.Add(blurSlider);
        toolbarWrap.Children.Add(sizeSlider);

        // Force hover toggle
        btnForceHover = new PillButton("预览全部展开", isActive: false, cornerRadius: 12, padding: new Thickness(12, 6));
        btnForceHover.Clicked += ToggleForceHover;
        toolbarWrap.Children.Add(btnForceHover);

        toolbarCard.Child = toolbarWrap;

        var toolbarStack = new Grid();
        toolbarStack.Children.Add(toolbarBlur);
        toolbarStack.Children.Add(toolbarCard);
        toolbarHost.Children.Add(toolbarStack);
        toolbarHost.SizeChanged += (_, e) =>
        {
            var topClearance = Math.Max(92, e.NewSize.Height + 48);
            mainStack.Margin = new Thickness(24, topClearance, 24, 64);
        };
        rootOverlay.Children.Add(toolbarHost);

        // 4. Animated lightbox preview modal
        modalBackdrop = new Grid
        {
            IsVisible = false,
            IsHitTestVisible = false,
            Opacity = 0
        };
        modalBackdrop.Children.Add(new FrostedBackdropSurface { Sigma = 5, Radius = 0, MirrorEdges = false });
        modalScrim = new Border { Background = new SolidColorBrush(Color.FromArgb(115, 0, 0, 0)) };
        modalScrim.PointerPressed += (_, e) =>
        {
            if (ReferenceEquals(e.Source, modalScrim))
            {
                CloseModal();
                e.Handled = true;
            }
        };
        modalBackdrop.Children.Add(modalScrim);

        modalPanel = new Border
        {
            MaxWidth = 768,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24),
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(24),
            BorderThickness = new Thickness(1),
            BoxShadow = BoxShadows.Parse("0 25 50 -12 #55000000"),
            RenderTransformOrigin = RelativePoint.Center,
            RenderTransform = new TransformGroup
            {
                Children = { modalScaleTransform, modalTranslateTransform }
            }
        };

        var modalBody = new StackPanel { Spacing = 20 };
        var modalHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var modalTitleStack = new StackPanel { Spacing = 3 };
        modalTitle = new TextBlock { FontSize = 18, FontWeight = FontWeight.SemiBold };
        modalMeta = new TextBlock { FontSize = 12 };
        primaryLabels.Add(modalTitle);
        secondaryLabels.Add(modalMeta);
        modalTitleStack.Children.Add(modalTitle);
        modalTitleStack.Children.Add(modalMeta);
        modalHeader.Children.Add(modalTitleStack);

        btnCloseModal = new PillButton("×", isActive: false, cornerRadius: 18, padding: new Thickness(0))
        {
            Width = 36,
            Height = 36,
            FontSize = 20
        };
        btnCloseModal.Clicked += CloseModal;
        Grid.SetColumn(btnCloseModal, 1);
        modalHeader.Children.Add(btnCloseModal);
        modalBody.Children.Add(modalHeader);

        modalCardsGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            ColumnSpacing = 16,
            MinWidth = 640
        };
        modalBody.Children.Add(modalCardsGrid);

        modalPanel.Child = modalBody;
        modalBackdrop.Children.Add(modalPanel);
        rootOverlay.Children.Add(modalBackdrop);

        canvasRoot.Child = rootOverlay;
        Content = canvasRoot;

        ApplyTheme(currentTheme);

        SizeChanged += (_, e) => UpdateResponsiveColumns(e.NewSize.Width);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && modalTarget > 0.5)
            {
                CloseModal();
                e.Handled = true;
            }
        };
    }

    private void UpdateResponsiveColumns(double width)
    {
        var cols = width >= 920 ? 3 : width >= 620 ? 2 : 1;
        if (folderGrid.Columns != cols)
            folderGrid.Columns = cols;
    }

    internal void SetViewMode(FrostedFolderViewMode mode)
    {
        currentView = mode;
        btnViewFlat.SetActive(mode == FrostedFolderViewMode.Flat);
        btnViewTilted.SetActive(mode == FrostedFolderViewMode.Tilted);
        foreach (var c in folderControls) c.ViewMode = mode;
    }

    internal void SetTheme(FrostedFolderTheme theme)
    {
        currentTheme = theme;
        btnThemeWarm.SetActive(theme == FrostedFolderTheme.Warm);
        btnThemeLight.SetActive(theme == FrostedFolderTheme.Light);
        btnThemeDark.SetActive(theme == FrostedFolderTheme.Dark);
        foreach (var c in folderControls) c.FolderTheme = theme;
        ApplyTheme(theme);
    }

    internal void ToggleForceHover()
    {
        forceHover = !forceHover;
        btnForceHover.SetActive(forceHover);
        btnForceHover.Label = forceHover ? "恢复默认收起" : "预览全部展开";
        foreach (var c in folderControls) c.ForceHover = forceHover;
    }

    private void ApplyTheme(FrostedFolderTheme theme)
    {
        var p = FrostedFolderPalette.ForTheme(theme);
        var canvasBrush = new SolidColorBrush(p.CanvasBackground);
        var toolbarBrush = new SolidColorBrush(p.ToolbarBackground);
        var toolbarBorderBrush = new SolidColorBrush(p.ToolbarBorder);
        var primaryBrush = new SolidColorBrush(p.TextPrimary);
        var secondaryBrush = new SolidColorBrush(p.TextSecondary);
        var segmentTrackBrush = new SolidColorBrush(p.IsDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(13, 0, 0, 0));

        canvasRoot.Background = canvasBrush;
        toolbarCard.Background = toolbarBrush;
        toolbarCard.BorderBrush = toolbarBorderBrush;
        toolbarDivider.Background = new SolidColorBrush(p.IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0));

        viewSegmentTrack.Background = segmentTrackBrush;
        themeSegmentTrack.Background = segmentTrackBrush;

        foreach (var label in primaryLabels) label.Foreground = primaryBrush;
        foreach (var label in secondaryLabels) label.Foreground = secondaryBrush;

        btnViewFlat.ApplyPalette(p);
        btnViewTilted.ApplyPalette(p);
        btnThemeWarm.ApplyPalette(p);
        btnThemeLight.ApplyPalette(p);
        btnThemeDark.ApplyPalette(p);
        btnForceHover.ApplyPalette(p);
        btnCloseModal.ApplyPalette(p);

        foreach (var slider in rangeSliders) slider.ApplyPalette(p);

        modalPanel.Background = canvasBrush;
        modalPanel.BorderBrush = new SolidColorBrush(p.IsDark ? Color.FromArgb(38, 255, 255, 255) : Color.FromArgb(50, 255, 255, 255));
    }

    internal void SelectAndOpenFolder(FrostedFolderItem item)
    {
        selectedFolderId = item.Id;
        foreach (var c in folderControls)
            c.IsSelected = c.Item?.Id == selectedFolderId;

        modalTitle.Text = item.Name;
        modalMeta.Text = $"{item.Code} · {item.Subtitle}";

        modalCardsGrid.Children.Clear();
        for (var i = 0; i < Math.Min(3, item.Cards.Count); i++)
        {
            var card = item.Cards[i];
            var cardFrame = new Border
            {
                Background = Brushes.White,
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(8),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(14, 0, 0, 0)),
                BoxShadow = BoxShadows.Parse("0 6 16 -4 #22000000")
            };

            var stack = new StackPanel { Spacing = 8 };
            stack.Children.Add(new FrostedFolderCardSurface
            {
                Card = card,
                CornerRadius = 11,
                Width = 196,
                Height = 254.8 // exact 10:13 aspect ratio
            });

            var metaRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Margin = new Thickness(4, 0, 4, 2)
            };
            metaRow.Children.Add(new TextBlock
            {
                Text = card.Title,
                FontSize = 12,
                FontWeight = FontWeight.Medium,
                Foreground = new SolidColorBrush(Color.Parse("#404040")),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var idxLabel = new TextBlock
            {
                Text = $"0{i + 1}",
                FontSize = 10.5,
                FontFamily = StudioTheme.MonoFont,
                Foreground = new SolidColorBrush(Color.Parse("#A3A3A3")),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(idxLabel, 1);
            metaRow.Children.Add(idxLabel);
            stack.Children.Add(metaRow);

            cardFrame.Child = stack;
            Grid.SetColumn(cardFrame, i);
            modalCardsGrid.Children.Add(cardFrame);
        }

        OpenModal();
    }

    private void OpenModal()
    {
        modalBackdrop.IsVisible = true;
        modalBackdrop.IsHitTestVisible = true;
        modalTarget = 1.0;
        EnsureModalAnimation();
    }

    internal void CloseModal()
    {
        modalTarget = 0.0;
        modalBackdrop.IsHitTestVisible = false;
        EnsureModalAnimation();
    }

    internal void SnapAllAnimations()
    {
        foreach (var c in folderControls) c.SnapAnimationsToTarget();
        modalProgress = modalTarget;
        modalBackdrop.Opacity = modalProgress;
        modalBackdrop.IsVisible = modalProgress > 0.001;
        modalBackdrop.IsHitTestVisible = modalTarget > 0.5;
        var scale = 0.95 + 0.05 * modalProgress;
        modalScaleTransform.ScaleX = scale;
        modalScaleTransform.ScaleY = scale;
        modalTranslateTransform.Y = 10.0 * (1.0 - modalProgress);
    }

    private void EnsureModalAnimation()
    {
        if (modalFramePending) return;
        modalFramePending = true;
        RequestAnimationFrame(OnModalFrame);

        void OnModalFrame(TimeSpan time)
        {
            modalFramePending = false;
            var dt = modalLastTime is { } prev && time > prev
                ? Math.Clamp((time - prev).TotalMilliseconds, 0.5, 40.0)
                : 16.666;
            modalLastTime = time;

            var duration = modalTarget > 0.5 ? 280.0 : 210.0;
            var step = dt / duration;
            if (modalTarget > modalProgress)
                modalProgress = Math.Min(1.0, modalProgress + step);
            else
                modalProgress = Math.Max(0.0, modalProgress - step);

            // Spring-like ease-out curve for the panel transform
            var eased = 1.0 - Math.Pow(1.0 - modalProgress, 3.0);
            modalBackdrop.Opacity = modalProgress;
            var scale = 0.95 + 0.05 * eased;
            modalScaleTransform.ScaleX = scale;
            modalScaleTransform.ScaleY = scale;
            modalTranslateTransform.Y = 10.0 * (1.0 - eased);

            if (Math.Abs(modalProgress - modalTarget) > 0.001)
            {
                EnsureModalAnimation();
            }
            else
            {
                modalLastTime = null;
                if (modalTarget < 0.5)
                    modalBackdrop.IsVisible = false;
            }
        }
    }

    private static Border CreateSegmentTrack(params Control[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var b in buttons) panel.Children.Add(b);
        return new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = panel
        };
    }

    private StackPanel CreateSliderGroup(
        string label, double min, double max, double step, double initial,
        Func<double, string> format, Action<double> onChanged)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        var title = new TextBlock
        {
            Text = label,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        secondaryLabels.Add(title);

        var readout = new TextBlock
        {
            Text = format(initial),
            FontSize = 11,
            FontFamily = StudioTheme.MonoFont,
            MinWidth = 30,
            VerticalAlignment = VerticalAlignment.Center
        };
        primaryLabels.Add(readout);

        var slider = new MinimalRangeSlider(min, max, step, initial) { Width = 62, Height = 22 };
        slider.ValueChanged += v =>
        {
            readout.Text = format(v);
            onChanged(v);
        };
        rangeSliders.Add(slider);

        row.Children.Add(title);
        row.Children.Add(slider);
        row.Children.Add(readout);
        return row;
    }

    /// <summary>Themed pill toggle button matching the HTML prototype's .pill-btn styling.</summary>
    private sealed class PillButton : Border
    {
        private readonly TextBlock text;
        private FrostedFolderPalette palette = FrostedFolderPalette.Warm;
        private bool isActive;
        private bool isHovered;

        public event Action? Clicked;

        public string Label
        {
            get => text.Text ?? string.Empty;
            set => text.Text = value;
        }

        public double FontSize
        {
            get => text.FontSize;
            set => text.FontSize = value;
        }

        public PillButton(string label, bool isActive, double cornerRadius = 8, Thickness? padding = null)
        {
            this.isActive = isActive;
            CornerRadius = new CornerRadius(cornerRadius);
            Padding = padding ?? new Thickness(9, 5);
            Cursor = new Cursor(StandardCursorType.Hand);
            VerticalAlignment = VerticalAlignment.Center;
            Transitions =
            [
                new BrushTransition { Property = BackgroundProperty, Duration = TimeSpan.FromMilliseconds(180) }
            ];

            text = new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = FontWeight.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Child = text;

            PointerEntered += (_, _) => { isHovered = true; UpdateVisuals(); };
            PointerExited += (_, _) => { isHovered = false; UpdateVisuals(); };
            PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                {
                    Clicked?.Invoke();
                    e.Handled = true;
                }
            };
            UpdateVisuals();
        }

        public void SetActive(bool active)
        {
            if (isActive == active) return;
            isActive = active;
            UpdateVisuals();
        }

        public void ApplyPalette(FrostedFolderPalette p)
        {
            palette = p;
            UpdateVisuals();
        }

        private void UpdateVisuals()
        {
            if (isActive)
            {
                Background = new SolidColorBrush(palette.ChipActiveBackground);
                text.Foreground = new SolidColorBrush(palette.ChipActiveText);
            }
            else
            {
                Background = new SolidColorBrush(palette.ChipBackground);
                text.Foreground = new SolidColorBrush(isHovered ? palette.TextPrimary : palette.TextSecondary);
            }
        }
    }

    /// <summary>Custom minimal range slider matching the prototype's 4px pill track and ringed circular thumb.</summary>
    private sealed class MinimalRangeSlider : Control
    {
        private readonly double min, max, step;
        private double value;
        private bool dragging;
        private bool hovered;
        private FrostedFolderPalette palette = FrostedFolderPalette.Warm;

        public event Action<double>? ValueChanged;

        public MinimalRangeSlider(double min, double max, double step, double initial)
        {
            this.min = min;
            this.max = max;
            this.step = step;
            value = Math.Clamp(initial, min, max);
            Cursor = new Cursor(StandardCursorType.Hand);
            ClipToBounds = false;
        }

        public void ApplyPalette(FrostedFolderPalette p)
        {
            palette = p;
            InvalidateVisual();
        }

        protected override void OnPointerEntered(PointerEventArgs e)
        {
            base.OnPointerEntered(e);
            hovered = true;
            InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            hovered = false;
            InvalidateVisual();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            dragging = true;
            e.Pointer.Capture(this);
            UpdateFromPointer(e.GetPosition(this).X);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (dragging) UpdateFromPointer(e.GetPosition(this).X);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!dragging) return;
            dragging = false;
            e.Pointer.Capture(null);
            InvalidateVisual();
        }

        private void UpdateFromPointer(double x)
        {
            const double pad = 7;
            var usable = Math.Max(1, Bounds.Width - pad * 2);
            var ratio = Math.Clamp((x - pad) / usable, 0, 1);
            var raw = min + ratio * (max - min);
            var snapped = Math.Clamp(Math.Round((raw - min) / step) * step + min, min, max);
            if (Math.Abs(snapped - value) > 1e-6)
            {
                value = snapped;
                ValueChanged?.Invoke(value);
                InvalidateVisual();
            }
        }

        public override void Render(DrawingContext context)
        {
            var w = Bounds.Width;
            var h = Bounds.Height;
            if (w <= 14 || h <= 0) return;

            const double pad = 7;
            var cy = h * 0.5;
            var trackRect = new Rect(pad, cy - 2, w - pad * 2, 4);
            context.DrawRectangle(new SolidColorBrush(palette.ChipBackground), null, new RoundedRect(trackRect, 2));

            var ratio = (value - min) / (max - min);
            var thumbX = pad + ratio * (w - pad * 2);
            var radius = (hovered || dragging) ? 7.8 : 7.0;

            var thumbFill = new SolidColorBrush(palette.TextPrimary);
            var thumbRing = new Pen(new SolidColorBrush(palette.CanvasBackground), 2);
            context.DrawEllipse(thumbFill, thumbRing, new Point(thumbX, cy), radius, radius);
        }
    }
}
