using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

public sealed class MobileCollageStudioPage : MobileStudioPage
{
    private static readonly (string Name, string Hex)[] Colors =
    [
        ("纯白", "#FFFFFF"), ("暖米", "#F6F3EC"), ("浅灰", "#ECEFF4"), ("深炭", "#1B1D21"), ("纯黑", "#0D0F12")
    ];
    private readonly Dictionary<string, WMWorkspaceMedia> materials = new(StringComparer.Ordinal);
    private readonly List<string> lineOrder = [];
    private readonly ContentControl linePanel = new();
    private Grid? linePanelRoot;
    private Control? lineOrderView;
    private Control? lineStyleView;
    private Border? lineTabOrderPill, lineTabStylePill;
    private PhosphorIcon? lineTabOrderIcon, lineTabStyleIcon;
    private TextBlock? lineTabOrderLabel, lineTabStyleLabel;
    private readonly List<(string Ratio, Button Button)> ratioButtons = [];
    private readonly List<(string Hex, Border Ring)> posterColorRings = [];
    private readonly List<(string Hex, Border Ring)> lineColorRings = [];
    private Button? lineVertChip, lineHorizChip;
    private Slider? lineGapSlider;
    private TextBlock? lineGapReadout;
    private bool lineOrderDirty = true;
    private readonly Image lineImage = new() { Stretch = Stretch.Uniform };
    private readonly ScrollViewer lineStage;
    private readonly Border swapPrompt;
    private readonly Button posterMode, lineMode;
    private readonly MobileNumericField marginField, spacingField, radiusField, lineGapField;
    private readonly WMCanvas? initialTemplate;
    private readonly MobileTemplateDesignContext? designContext;
    private readonly int launchCount;
    private readonly TextBlock designHeading = new()
    {
        FontWeight = FontWeight.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };
    private CancellationTokenSource? lineRequest;
    private Task linePreview = Task.CompletedTask;
    private NativePreviewBitmapCache.Lease? lineBitmap;
    private WMTemplateEditorState? fieldTransaction;
    private string? swapSource, lineMediaId, lineFingerprint, selectedLayoutKey;
    private WMCollageDirection lineDirection = WMCollageDirection.Vertical;
    private string lineBackground = "#FFFFFF";
    private bool linear, syncing;
    private int lineGap, lineTab;
    private sealed record LinearCardItem(string Id, Border Card, TranslateTransform Transform, TextBlock IndexLabel, Button RemoveButton);
    private readonly List<LinearCardItem> linearCards = [];
    private DispatcherTimer? reorderHold;
    private IPointer? reorderPointer;
    private Panel? reorderStrip;
    private LinearCardItem? reorderItem;
    private int reorderStartIndex, reorderCurrentIndex;
    private Point reorderOrigin;
    private double reorderStride;
    private bool reorderDragging;

    public MobileCollageStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, string cacheDir, MobileStudioLaunchContext context, CancellationToken ct = default)
        : base(services, gallery, preferences, "导出拼图")
    {
        initialTemplate = context.Template?.Canvas;
        launchCount = context.PhotoCount;
        posterMode = CreateModeSwitchButton("拼图", "海报拼图", () => SetLinearModeAsync(false));
        lineMode = CreateModeSwitchButton("长图", "长图拼接", () => SetLinearModeAsync(true));
        var segGrid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 2 };
        segGrid.Children.Add(posterMode);
        Grid.SetColumn(lineMode, 1);
        segGrid.Children.Add(lineMode);
        var segTrack = MobileGalleryUi.FrostedSurface(
            segGrid,
            new CornerRadius(20),
            FrostedGlassTone.Floating,
            FrostedShadowLevel.Floating,
            liveBlur: true,
            blurSigma: 14,
            padding: new Thickness(3));
        segTrack.Height = 40;
        segTrack.HorizontalAlignment = HorizontalAlignment.Center;
        segTrack.VerticalAlignment = VerticalAlignment.Center;
        Heading.Child = segTrack;
        var lineFrame = new Border
        {
            CornerRadius = new(10),
            ClipToBounds = true,
            BoxShadow = MobileGalleryUi.AppleCardShadow,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new(16, 8, 16, 16),
            Child = lineImage
        };
        lineStage = Vertical(lineFrame);
        lineStage.IsVisible = false;
        lineStage.SizeChanged += (_, _) => ArrangeLinearImage();
        Stage.Children.Insert(0, lineStage);
        swapPrompt = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            CornerRadius = new(20), Margin = new(12, 10, 12, 0), Padding = new(14, 4, 6, 4),
            BoxShadow = MobileGalleryUi.FloatingCircleShadow,
            Child = Row(8, MobileVisuals.Text("轻点另一个照片框完成互换", 12, Brushes.White),
                ActionButton("取消", () => { SetSwapSource(null); return Task.CompletedTask; }, primary: true, height: 34)),
            IsVisible = false
        };
        MobileGalleryUi.Surface(swapPrompt, "MobilePrimaryCtaBgBrush");
        Stage.Children.Add(swapPrompt);
        Canvas.CollagePhotoPreview = true;
        Canvas.MobileCollageFrameTapped += TapFrame;
        Canvas.MobileCollageFrameSwapped += SwapFrames;
        Canvas.PickCollagePhotoRequested += id => _ = ReplaceFrameAsync(id);

        marginField = Field("外边距", "%", 18);
        spacingField = Field("格内间距", "%", 8);
        radiusField = Field("相框圆角", "%", 45);
        BindGridField(marginField, value => UpdateGrid(outer: value));
        BindGridField(spacingField, value => UpdateGrid(gap: value));
        BindGridField(radiusField, value => UpdateGrid(radius: value));
        lineGapField = Field("间距", "px", 80);
        lineGapField.ValueChanged += value =>
        {
            if (syncing || !Ready) return;
            lineGap = (int)value;
            QueueLinePreview();
        };

        SetTabs(("版式", "squares-four", LayoutPanel), ("比例与间距", "frame-corners", ProportionPanel),
            ("装饰", "sparkle", () => PanelContent(AddElements(false), Layers, ElementInspector())));
        services.Templates.Library.Changed += CollageLibraryChanged;
        PresentModes();
        Start(cacheDir, "collage", context, false, ct);
    }

    internal MobileCollageStudioPage(IMobileStudioHost host, MobileTemplateDesignContext design,
        IWMTemplateMarketplaceService? marketplace = null, IWMHapticFeedback? haptic = null,
        IWMSystemBackDispatcher? back = null, IWMResourceLibraryService? resources = null)
        : base(null, host, null, "保存模板", extraToolbar: null, mediaStudio: false, showHistory: true,
            haptic: haptic, back: back, marketplace: marketplace, templateLibrary: design.Library, resources: resources)
    {
        designContext = design;
        initialTemplate = design.Document;
        launchCount = WMCollageTemplate.Frames(design.Document).Count;
        posterMode = CreateModeSwitchButton("拼图", "海报拼图", () => SetLinearModeAsync(false));
        lineMode = CreateModeSwitchButton("长图", "长图拼接", () => SetLinearModeAsync(true));
        designHeading.Text = string.IsNullOrWhiteSpace(design.Document.Name) ? "未命名拼图模板" : design.Document.Name;
        Heading.Child = designHeading;
        lineStage = Vertical(new Border());
        lineStage.IsVisible = false;
        swapPrompt = new Border { IsVisible = false };

        Canvas.CollagePhotoPreview = true;
        Canvas.MobileCollageFrameTapped += TapFrame;
        Canvas.MobileCollageFrameSwapped += SwapFrames;
        Canvas.PickCollagePhotoRequested += id => _ = ReplaceFrameAsync(id);

        marginField = Field("外边距", "%", 18);
        spacingField = Field("格内间距", "%", 8);
        radiusField = Field("相框圆角", "%", 45);
        BindGridField(marginField, value => UpdateGrid(outer: value));
        BindGridField(spacingField, value => UpdateGrid(gap: value));
        BindGridField(radiusField, value => UpdateGrid(radius: value));
        lineGapField = Field("间距", "px", 80);

        SetTabs(("版式", "squares-four", LayoutPanel), ("比例与间距", "frame-corners", ProportionPanel),
            ("装饰", "sparkle", () => PanelContent(AddElements(false), Layers, ElementInspector())));
        design.Library.Library.Changed += CollageLibraryChanged;
        InitializeDesignHost(design);
        selectedLayoutKey = $"template:{design.Document.ID}";
        PresentGridFields();
        UpdateDesignHeading();
    }

    protected override void UpdateDesignHeading()
    {
        if (designContext is null || Editor is null) return;
        designHeading.Text = (string.IsNullOrWhiteSpace(Editor.Draft.Name) ? "未命名拼图模板" : Editor.Draft.Name) + (IsDirty ? " •" : "");
    }

    private void CollageLibraryChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (!Ready) return;
        RefreshMarketBadges();
        MarkLocalTemplatesDirty();
    });

    protected override bool DesignMode => !linear;
    protected override bool CanExport => linear ? lineOrder.Count >= 2
        : Editor is { } editor && (initialTemplate is not null && launchCount == 0 && editor.Draft.CanvasSizing.Mode == WMCanvasSizingMode.Fixed
            || WMCollageTemplate.Frames(editor.Draft).Any(frame => !string.IsNullOrEmpty(frame.Path))
            || editor.Draft.Children.Any(node => !WMCollageTemplate.IsFrame(editor.Draft, node)));
    public bool IsLinear => linear;
    public string? SwapSourceId => swapSource;
    public IReadOnlyList<string> LinearOrder => lineOrder.AsReadOnly();
    public string? LinearMediaId => lineMediaId;
    public Task PendingLinearPreview => linePreview;

    protected override async Task InitializeEditorAsync(CancellationToken ct)
    {
        foreach (var media in Session!.Host.Controller.State.Media)
        {
            materials.Add(media.Id, media);
            lineOrder.Add(media.Id);
        }
        var canvas = initialTemplate is null ? MobileCollageGridPresets.ForPhotoCount(launchCount)[0].Create()
            : WMTemplateEditorState.Create(initialTemplate).Draft;
        selectedLayoutKey = initialTemplate is null ? $"preset:{canvas.Name}" : $"template:{canvas.ID}";
        foreach (var (frame, media) in WMCollageTemplate.Frames(canvas).Zip(materials.Values))
            Assign(canvas, frame, media);
        if (materials.Count > 0) await AcquireProxyAsync(ct);
        PresentEditor(WMTemplateEditorState.Create(canvas));
        PresentGridFields();
    }

    public void TapFrame(string id)
    {
        if (!Ready || IsBusy || Editor is not { } editor || FindFrame(id) is null) return;
        if (swapSource is { } source && source != id) SwapFrames(source, id);
        else editor.Select(id);
    }

    public void SetSwapSource(string? id)
    {
        if (id is not null && FindFrame(id) is not { IsLocked: false, Path.Length: > 0 }) return;
        swapSource = id;
        swapPrompt.IsVisible = !linear && id is not null;
        Canvas.SetMobileCollageSwapSource(id);
    }

    protected override bool CloseFeatureOverlay()
    {
        if (swapSource is null) return false;
        SetSwapSource(null);
        return true;
    }

    public void SwapFrames(string from, string to)
    {
        if (!Ready || IsBusy || Editor is not { IsTransactionActive: false } editor ||
            FindFrame(from) is not { IsLocked: false, Path.Length: > 0 } source ||
            FindFrame(to) is not { IsLocked: false } target || from == to) return;

        var draft = editor.Draft;
        // MovePhoto inserts into the ordered frame list. Restrict its view to the
        // two participating frames to exchange them without shifting other photos.
        var pair = new WMCanvas { Children = [source, target], PosterManifest = draft.PosterManifest, Exif = draft.Exif };
        var sourceSlot = WMPosterAssetSlots.Find(draft, source)!;
        var targetSlot = WMPosterAssetSlots.Find(draft, target)!;
        editor.Mutate("互换照片", () =>
        {
            WMCollageTemplate.MovePhoto(pair, from, to);
            (sourceSlot.Crop, targetSlot.Crop) = (targetSlot.Crop, sourceSlot.Crop);
            (sourceSlot.Fit, targetSlot.Fit) = (targetSlot.Fit, sourceSlot.Fit);
            (sourceSlot.ContainedPhotoView, targetSlot.ContainedPhotoView) = (targetSlot.ContainedPhotoView, sourceSlot.ContainedPhotoView);
        }, WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint, [from, to]);
        SetSwapSource(null);
        editor.Select(to);
        Services.Haptic?.Perform();
    }

    protected override Control? SelectionActions()
    {
        if (Selected is not WMContainer slot || Editor is not { } editor || !WMCollageTemplate.IsFrame(editor.Draft, slot))
            return base.SelectionActions();
        if (slot.IsLocked) return null;
        var filled = !string.IsNullOrEmpty(slot.Path);
        var row = Row(2, Compact("换图", "image", () => ReplaceFrameAsync(slot.ID)));
        foreach (var b in new[]
        {
            Compact("互换", "arrows-left-right", () => { SetSwapSource(slot.ID); return Task.CompletedTask; }),
            Compact("裁切", "crop", () => CropFrameAsync(slot.ID)),
            Compact("旋转", "arrow-clockwise", () => { RotateFrame(slot.ID); return Task.CompletedTask; }),
            Compact("清空", "x", () => { ReplaceFrame(slot.ID, null); return Task.CompletedTask; })
        })
        {
            b.IsEnabled = filled;
            row.Children.Add(b);
        }
        return Horizontal(row);
    }

    protected override bool ShouldShowSelectionActions
    {
        get
        {
            if (Selected is null || Editor is not { } editor) return false;
            var isFrame = Selected is WMContainer slot && WMCollageTemplate.IsFrame(editor.Draft, slot);
            return isFrame ? ActiveTab == 0 : ActiveTab == 2;
        }
    }

    protected override void OnTabSelected(int index)
    {
        if (index != 0)
        {
            if (swapSource is not null) SetSwapSource(null);
            if (ShowingTemplateMarket)
                SyncTemplateMarketVisibility(false);
        }
        if (index == 1) UpdateRatioButtons();
        if (index == 1) UpdateColorRings(posterColorRings, Editor?.Draft.BackgroundColor);
        if (index == 2) UpdateElementInspectorHost();
    }

    protected override void OnTabActivated(int index)
    {
        if (index == 1)
        {
            UpdateRatioButtons();
            UpdateColorRings(posterColorRings, Editor?.Draft.BackgroundColor);
        }
        else if (index == 2)
        {
            UpdateElementInspectorHost();
        }
    }

    protected override string? ActionState(IWMControl control) => control is WMContainer frame
        ? string.IsNullOrEmpty(frame.Path) ? "empty" : "filled" : null;
    protected override void SelectionChanged() { if (Ready && ActiveTab == 2) UpdateElementInspectorHost(); }
    protected override void EditorChanged()
    {
        if (swapSource is { } source && FindFrame(source) is not { IsLocked: false, Path.Length: > 0 })
            SetSwapSource(null);
        if (designContext is not null) UpdateDesignHeading();
        if (!syncing && Editor?.IsTransactionActive != true) PresentGridFields();
    }
    protected override void OnElementAdded() => SelectTab(2);

    private WMContainer? FindFrame(string id) => Editor is { } editor && WMControlTree.Find(editor.Draft, id) is WMContainer frame
        && WMCollageTemplate.IsFrame(editor.Draft, frame) ? frame : null;

    public Task ReplaceFrameAsync(string id)
    {
        if (designContext is not null)
        {
            if (FindFrame(id) is { IsLocked: false } slot) OpenAssets(slot);
            return Task.CompletedTask;
        }
        return Run(async () =>
    {
        if (FindFrame(id) is not { IsLocked: false }) return;
        var cards = new WrapPanel { ItemWidth = 80, ItemHeight = 86 };
        foreach (var item in materials.Values)
        {
            var thumbnail = new Border
            {
                Width = 62,
                Height = 62,
                CornerRadius = new(8),
                ClipToBounds = true,
                Child = new Image { Source = MediaThumbnail(item), Stretch = Stretch.UniformToFill }
            };
            var card = MobileMotion.SurfaceButton(MobileVisuals.Button(item.DisplayName, thumbnail));
            card.Padding = new(4);
            card.CornerRadius = new(12);
            card.HorizontalContentAlignment = HorizontalAlignment.Center;
            cards.Children.Add(card);
        }
        var add = ActionButton("从手机另选照片", () => Task.CompletedTask, icon: "plus-circle");
        var content = Column(new TextBlock { Text = "更换槽位照片", FontSize = 18, FontWeight = FontWeight.SemiBold }, Vertical(cards), add);
        content.Margin = new(12);
        if (content.Children[1] is ScrollViewer scroll) scroll.MaxHeight = 245;
        var dialog = StudioHost.ShowSheet<string>(content);
        foreach (var (card, media) in cards.Children.OfType<Button>().Zip(materials.Values))
            card.Click += (_, _) => dialog.Close(media.Id);
        add.Click += (_, _) => dialog.Close("");
        var choice = await dialog.Result.WaitAsync(Token);
        if (choice is null) return;
        if (choice.Length == 0)
        {
            var picked = await ImportPhotosAsync(false);
            if (picked.Count == 0) return;
            choice = picked[0].Id;
        }
        ReplaceFrame(id, choice);
        }, exclusive: true);
    }

    public void ReplaceFrame(string id, string? mediaId)
    {
        if (!Ready || Editor is not { IsTransactionActive: false } editor || FindFrame(id) is not { IsLocked: false } frame) return;
        if (mediaId is not null && !materials.ContainsKey(mediaId)) return;
        editor.Mutate(mediaId is null ? "清空照片框" : "更换照片", () =>
        {
            Assign(editor.Draft, frame, mediaId is null ? null : materials[mediaId]);
            var slot = WMPosterAssetSlots.Find(editor.Draft, frame)!;
            slot.Crop = new WMPosterAssetCrop();
            slot.ContainedPhotoView = null;
        }, WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint, [id]);
        SetSwapSource(null);
        Services.Haptic?.Perform();
    }

    private static string RenderablePath(WMWorkspaceMedia media)
    {
        using var codec = WMImageBitmap.OpenCodec(media.Artifact.FilePath);
        return codec is null ? media.Artifact.PreviewPath ?? media.Artifact.FilePath : media.Artifact.FilePath;
    }

    private static void Assign(WMCanvas canvas, WMContainer frame, WMWorkspaceMedia? media)
    {
        WMCollageTemplate.Assign(canvas, frame, media is null ? null : RenderablePath(media));
        if (media is not null && media.Artifact.Exif.Count > 0)
            canvas.Exif[frame.ID] = new(media.Artifact.Exif);
    }

    private async Task<IReadOnlyList<WMWorkspaceMedia>> ImportPhotosAsync(bool multiple)
    {
        var sources = await Services.Storage!.PickPhotosAsync(multiple, true, Token);
        await using var selected = new WMNativePhotoSelection(sources);
        var added = await Session!.Host.Controller.ImportMediaWithResultAsync(selected.Sources, Token);
        foreach (var media in added) materials.TryAdd(media.Id, media);
        return added;
    }

    private static (int Width, int Height) FramePhotoSize(WMContainer frame)
    {
        using var codec = WMImageBitmap.OpenCodec(frame.Path) ?? throw new IOException("无法读取槽位照片。");
        var size = codec.Info;
        return (int)codec.EncodedOrigin >= 5 ? (size.Height, size.Width) : (size.Width, size.Height);
    }

    private void RotateFrame(string id)
    {
        if (Editor is not { IsTransactionActive: false } editor || FindFrame(id) is not { IsLocked: false, Path.Length: > 0 } frame) return;
        var size = FramePhotoSize(frame);
        var slot = WMPosterAssetSlots.Find(editor.Draft, frame)!;
        editor.Mutate("旋转槽位照片", () =>
        {
            var settings = slot.GetCropSettings(size.Width, size.Height);
            slot.SetCropSettings(WMCropPlanner.RotateClockwise(settings, size.Width, size.Height), size.Width, size.Height);
            slot.Fit = WMPosterAssetFit.Cover;
        }, WMTemplateChangeKind.Paint, [id]);
    }

    private Task CropFrameAsync(string id) => Run(async () =>
    {
        if (Editor is not { IsTransactionActive: false } editor || FindFrame(id) is not { IsLocked: false, Path.Length: > 0 } frame) return;
        var path = frame.Path;
        var size = FramePhotoSize(frame);
        var slot = WMPosterAssetSlots.Find(editor.Draft, frame)!;
        var cropDocument = new WMPosterAssetCrop { Settings = slot.GetCropSettings(size.Width, size.Height) };
        if (Canvas.CurrentFrame?.Layers.FirstOrDefault(layer => layer.NodeId == id)?.Bounds is { Height: > 0 } bounds)
            WMPosterCropEditor.SetAspect(cropDocument, size.Width, size.Height, bounds.Width / bounds.Height);
        var settings = cropDocument.ResolveSettings(size.Width, size.Height);

        using var stage = new CropCanvas { PosterAssetStyle = true, MinHeight = 210, Height = Math.Clamp(Bounds.Height * .36, 210, 420) };
        using var tools = new MobileCropControls(Services.Haptic, Services.Back);
        var zoom = new Slider { Minimum = 1, Maximum = 8, Value = 1, Height = 34 };
        var cropSeed = settings;
        AutomationProperties.SetName(zoom, "槽位照片缩放");
        using var source = Bitmaps.AcquirePhotoThumbnail(path + ":crop", () => File.OpenRead(path), 1200)
            ?? throw new IOException("无法显示槽位照片。");
        stage.PresentSharedSource(path, source.Bitmap, size.Width, size.Height);
        stage.SetSettings(settings);
        tools.SetPosterStyle(true);
        tools.Present(settings, size.Width, size.Height);
        stage.SettingsChanged += value => { settings = value; tools.Present(value, size.Width, size.Height); };
        tools.SettingsChanged += value => { settings = value; cropSeed = value; stage.SetSettings(value); };
        zoom.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty) return;
            settings = WMCropPlanner.Normalize(settings with
            {
                VisibleWidth = cropSeed.VisibleWidth / zoom.Value, VisibleHeight = cropSeed.VisibleHeight / zoom.Value
            }, size.Width, size.Height);
            stage.SetSettings(settings);
            tools.Present(settings, size.Width, size.Height);
        };
        var content = new DockPanel { Margin = new(12) };
        var footer = Row(7);
        DockPanel.SetDock(footer, Dock.Bottom);
        content.Children.Add(footer);
        content.Children.Add(Vertical(Column(stage, zoom, tools)));
        var dialog = StudioHost.Dialogs.Show<bool>(content, appearance: new(new(16, 16, 0, 0), StudioTheme.CardSurface)
        { MaximumHeightFraction = .9 });
        footer.Children.Add(ActionButton("取消", () => { dialog.Close(); return Task.CompletedTask; }));
        footer.Children.Add(ActionButton("确认裁切", () => { dialog.Close(true); return Task.CompletedTask; }, primary: true));
        stage.ApplyRequested += () => dialog.Close(true);
        stage.CancelRequested += () => dialog.Close();
        if (await dialog.Result.WaitAsync(Token) != true || !ReferenceEquals(editor, Editor) ||
            FindFrame(id) is not { IsLocked: false } current || current.Path != path) return;
        editor.Mutate("裁切槽位照片", () =>
        {
            var currentSlot = WMPosterAssetSlots.Find(editor.Draft, current)!;
            currentSlot.Fit = WMPosterAssetFit.Cover;
            currentSlot.SetCropSettings(settings, size.Width, size.Height);
        }, WMTemplateChangeKind.Paint, [id]);
    });

    private Control LayoutPanel()
    {
        var count = Math.Max(launchCount, Editor is { } editor ? WMCollageTemplate.Frames(editor.Draft).Count(f => !string.IsNullOrEmpty(f.Path)) : 0);
        var actions = new List<Control>();
        if (Session is not null)
        {
            var saveTab = MobileGalleryUi.SubTabButton("另存", false, () => _ = SaveNewCollageTemplateAsync(), pillWhenSelected: false);
            AutomationProperties.SetName(saveTab, "另存为拼图模板");
            actions.Add(saveTab);
        }

        // Rich built-in grid presets displayed below downloaded collage templates
        var presets = MobileCollageGridPresets.ForPhotoCount(count);
        Control? presetsSection = null;
        if (presets.Count > 0)
        {
            var presetGrid = new UniformGrid { Columns = Bounds.Width >= 720 ? 3 : 2, ColumnSpacing = 8, RowSpacing = 8 };
            foreach (var preset in presets)
            {
                var isSelected = selectedLayoutKey == $"preset:{preset.Name}";
                presetGrid.Children.Add(RichActionTemplateCard(
                    preset.Name,
                    $"{preset.Cells.Count} 格网格",
                    new CollagePresetPreview(preset.Cells, isSelected),
                    () => { ApplyGrid(preset); return Task.CompletedTask; },
                    selected: isSelected));
            }
            var presetLabel = MobileVisuals.Text("内置网格版式", 11.5, MobileVisuals.Muted, FontWeight.SemiBold);
            presetsSection = Column(presetLabel, presetGrid);
        }

        var selectedLocalId = selectedLayoutKey?.StartsWith("template:", StringComparison.Ordinal) == true
            ? selectedLayoutKey["template:".Length..] : null;

        return BuildRichTemplateTab(
            WMTemplateKind.Collage,
            UseCollageTemplateAsync,
            photoCount: count,
            selectedTemplateId: selectedLocalId,
            extraSectionBelow: presetsSection,
            headerActions: actions);
    }

    private Task UseCollageTemplateAsync(WMTemplateList item)
    {
        if (item.Canvas.PosterManifest.Kind != WMTemplateKind.Collage)
            throw new InvalidDataException("此模板缺少拼图照片框。");
        var draft = WMTemplateEditorState.Create(item.Canvas).Draft;
        WMTemplateDocument.ResolveResourcePaths(draft, Path.GetDirectoryName(item.Path)!);
        selectedLayoutKey = $"template:{item.ID}";
        ApplyLayout(draft, true);
        InvalidateTab(0, refreshIfActive: ActiveTab == 0 && !ShowingTemplateMarket);
        UpdateRatioButtons();
        UpdateColorRings(posterColorRings, Editor?.Draft.BackgroundColor);
        return Task.CompletedTask;
    }

    public void ApplyGrid(MobileCollageGridPreset preset)
    {
        selectedLayoutKey = $"preset:{preset.Name}";
        ApplyLayout(preset.Create(), false);
        InvalidateTab(0, refreshIfActive: ActiveTab == 0 && !ShowingTemplateMarket);
    }

    private void ApplyLayout(WMCanvas layout, bool localTemplate)
    {
        if (!Ready || !CloseInputs() || Editor is not { } editor) return;
        var draft = editor.Draft;
        var prior = WMCollageTemplate.Frames(draft).Where(frame => !string.IsNullOrEmpty(frame.Path)).ToArray();
        var next = WMCollageTemplate.Frames(layout);
        if (next.Count < prior.Length)
        {
            StudioHost.ShowToast("此版式的照片框数量不足", true);
            return;
        }
        var positions = draft.PosterManifest.AssetSlots.Where(slot => !slot.IsCollageFrame).ToArray();
        var decorations = draft.Children.Where(node => !WMCollageTemplate.IsFrame(draft, node)).ToArray();
        var transfer = prior.ToDictionary(frame => frame.ID, frame =>
        {
            var slot = WMPosterAssetSlots.Find(draft, frame)!;
            return (slot.Crop, slot.Fit, Contained: slot.ContainedPhotoView, Exif: draft.Exif.GetValueOrDefault(frame.ID));
        });
        editor.Mutate("套用拼图版式", () =>
        {
            foreach (var old in WMCollageTemplate.Frames(draft)) draft.Exif.Remove(old.ID);
            if (localTemplate)
            {
                draft.CanvasSizing = layout.CanvasSizing;
                draft.BackgroundColor = layout.BackgroundColor;
                draft.PosterManifest = layout.PosterManifest;
                draft.Children = layout.Children;
            }
            else
            {
                draft.Children = [.. next, .. decorations];
                draft.PosterManifest.AssetSlots = [.. layout.PosterManifest.AssetSlots, .. positions];
            }

            if (prior.Length == 0 && localTemplate)
            {
                foreach (var (frame, media) in next.Zip(materials.Values)) Assign(draft, frame, media);
            }
            else
            {
                for (var i = 0; i < next.Count; i++)
                {
                    var frame = next[i];
                    var old = i < prior.Length ? prior[i] : null;
                    // Preserve the source, its EXIF and slot crop as the image moves to a new grid.
                    frame.Path = old?.Path ?? "";
                    var slot = WMPosterAssetSlots.Find(draft, frame)!;
                    slot.DefaultAssetId = old is null ? null : $"template:{frame.ID}";
                    if (old is not null && transfer.TryGetValue(old.ID, out var photo))
                    {
                        slot.Crop = photo.Crop;
                        slot.Fit = photo.Fit;
                        slot.ContainedPhotoView = photo.Contained;
                        if (photo.Exif is not null) draft.Exif[frame.ID] = photo.Exif;
                    }
                }
            }
        }, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint);
        SetSwapSource(null);
        editor.Select(null);
        Services.Haptic?.Perform();
    }

    private Task SaveNewCollageTemplateAsync() => Run(async () =>
    {
        if (!CloseInputs() || Editor is not { } editor) return;
        var name = await ReadTemplateNameAsync("另存为拼图模板", editor.Draft.Name);
        if (name is null) return;
        var copy = WMTemplateEditorState.Create(editor.Draft).Draft;
        copy.ID = Guid.NewGuid().ToString("N").ToUpperInvariant();
        copy.Name = name;
        await Services.Templates.SaveAsync(copy, Token);
        ShowNotice("已保存拼图模板");
        MarkLocalTemplatesDirty();
    }, exclusive: true);

    private Control ProportionPanel()
    {
        ratioButtons.Clear();
        var row = Row(4);
        foreach (var ratio in new[] { "1:1", "4:5", "3:4", "9:16", "3:2", "16:9" })
        {
            var r = ratio;
            var btn = MobileGalleryUi.SubTabButton(r, false, () =>
            {
                SetAspect(r);
                UpdateRatioButtons();
            }, pillWhenSelected: true);
            ratioButtons.Add((r, btn));
            row.Children.Add(btn);
        }
        UpdateRatioButtons();
        return PanelContent(Horizontal(row), marginField, spacingField, radiusField, ColorPicker(false));
    }

    private void UpdateRatioButtons()
    {
        if (ratioButtons.Count == 0) return;
        var currentAspect = Editor?.Draft.CanvasSizing is { ReferenceWidth: > 0, ReferenceHeight: > 0 } sizing
            ? (double)sizing.ReferenceWidth / sizing.ReferenceHeight : 0;
        foreach (var (ratio, btn) in ratioButtons)
        {
            var selected = WMAspectRatio.Parse(ratio) is { Width: > 0, Height: > 0 } parsed
                && currentAspect > 0 && Math.Abs(currentAspect - (double)parsed.Width / parsed.Height) < 0.015;
            if (btn.Content is Border pill && pill.Child is TextBlock tb)
            {
                tb.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
                if (selected)
                {
                    MobileGalleryUi.Surface(pill, "MobileToolTileBrush");
                    MobileVisuals.BindToken(tb, TextBlock.ForegroundProperty, "TextPrimaryBrush");
                }
                else
                {
                    pill.Background = Brushes.Transparent;
                    MobileVisuals.BindToken(tb, TextBlock.ForegroundProperty, "TextMutedBrush");
                }
            }
        }
    }

    public void SetAspect(string ratio)
    {
        if (!Ready || !CloseInputs() || Editor is not { } editor || WMAspectRatio.Parse(ratio) is not { } parsed) return;
        editor.Mutate("调整画幅比例", () => WMCollageTemplate.SetAspect(editor.Draft.CanvasSizing, parsed),
            WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Layout);
        Canvas.Fit();
        Services.Haptic?.Perform();
    }

    private MobileNumericField Field(string label, string unit, double max) => new(Services.Haptic, Services.Back)
    { Label = label, Unit = unit, Minimum = 0, Maximum = max, Step = 1, MinHeight = 40 };

    private void BindGridField(MobileNumericField field, Action<double> change)
    {
        field.InteractionStarted += () =>
        {
            if (syncing || !Ready || Editor is not { IsTransactionActive: false } editor) return;
            fieldTransaction = editor;
            editor.BeginTransaction(field.Label, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint);
        };
        field.ValueChanged += value => { if (!syncing && Ready) change(value); };
        field.InteractionEnded += FinishGridField;
    }

    private void FinishGridField()
    {
        var editor = fieldTransaction;
        fieldTransaction = null;
        if (editor?.IsTransactionActive == true) editor.CommitTransaction();
    }

    protected override bool CommitFeatureInputs()
    {
        foreach (var field in new[] { marginField, spacingField, radiusField, lineGapField }) field.ClosePicker();
        FinishGridField();
        return true;
    }

    private static Rect Rectangle(WMContainer frame)
    {
        var style = frame.Style;
        var left = style.Left is { IsAuto: false } l ? l.Value : 100 - (style.Right?.Value ?? 0) - style.Width.Value;
        var top = style.Top is { IsAuto: false } t ? t.Value : 100 - (style.Bottom?.Value ?? 0) - style.Height.Value;
        return new(left, top, style.Width.Value, style.Height.Value);
    }

    private static (double Outer, double Gap) ReadGrid(IReadOnlyList<Rect> boxes)
    {
        if (boxes.Count == 0) return (0, 0);
        var outer = Math.Min(boxes.Min(b => b.Left), boxes.Min(b => b.Top));
        var gap = double.PositiveInfinity;
        foreach (var a in boxes)
            foreach (var b in boxes)
            {
                if (a.Bottom > b.Top + .001 && a.Top < b.Bottom - .001 && b.Left >= a.Right - .001)
                    gap = Math.Min(gap, b.Left - a.Right);
                if (a.Right > b.Left + .001 && a.Left < b.Right - .001 && b.Top >= a.Bottom - .001)
                    gap = Math.Min(gap, b.Top - a.Bottom);
            }
        return (Math.Clamp(outer, 0, 30), double.IsFinite(gap) ? Math.Max(0, gap) : 0);
    }

    private void PresentGridFields()
    {
        if (Editor is not { } editor || linear || marginField is null) return;
        var frames = WMCollageTemplate.Frames(editor.Draft);
        var (outer, gap) = ReadGrid(frames.Select(Rectangle).ToArray());
        syncing = true;
        try
        {
            marginField.Value = outer;
            spacingField.Value = gap;
            radiusField.Value = frames.FirstOrDefault()?.ContainerProperties is { EnableRadius: true } style ? style.CornerRadius : 0;
            spacingField.IsEnabled = frames.Count > 1;
        }
        finally { syncing = false; }
    }

    public void UpdateGrid(double? outer = null, double? gap = null, double? radius = null)
    {
        if (!Ready || Editor is not { } editor || editor.IsTransactionActive && fieldTransaction != editor) return;
        var frames = WMCollageTemplate.Frames(editor.Draft);
        var boxes = frames.Select(Rectangle).ToArray();
        var old = ReadGrid(boxes);
        var border = Math.Clamp(outer ?? old.Outer, 0, 18);
        var scale = (100 - 2 * border) / (100 - 2 * old.Outer);
        var delta = Math.Clamp(gap ?? old.Gap * scale, 0, 8) - old.Gap * scale;
        var hull = boxes.Length == 0 ? default : boxes.Aggregate((a, b) => a.Union(b));
        editor.Mutate("调整拼图间距与圆角", () =>
        {
            foreach (var (frame, box) in frames.Zip(boxes))
            {
                if (outer.HasValue || gap.HasValue)
                {
                    var left = border + (box.Left - old.Outer) * scale + (box.Left > hull.Left + .001 ? delta / 2 : 0);
                    var top = border + (box.Top - old.Outer) * scale + (box.Top > hull.Top + .001 ? delta / 2 : 0);
                    var width = box.Width * scale - (box.Left > hull.Left + .001 ? delta / 2 : 0) - (box.Right < hull.Right - .001 ? delta / 2 : 0);
                    var height = box.Height * scale - (box.Top > hull.Top + .001 ? delta / 2 : 0) - (box.Bottom < hull.Bottom - .001 ? delta / 2 : 0);
                    frame.Style.Left = WMStyleLength.Percent(left);
                    frame.Style.Top = WMStyleLength.Percent(top);
                    frame.Style.Right = null;
                    frame.Style.Bottom = null;
                    frame.Style.Width = WMStyleLength.Percent(Math.Max(.25, width));
                    frame.Style.Height = WMStyleLength.Percent(Math.Max(.25, height));
                }
                if (radius is { } value)
                {
                    frame.ContainerProperties.EnableRadius = value > 0;
                    frame.ContainerProperties.CornerRadius = (int)Math.Clamp(value, 0, 45);
                }
            }
        }, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint);
    }

    private Control ColorPicker(bool line)
    {
        var rings = line ? lineColorRings : posterColorRings;
        rings.Clear();
        var activeHex = line ? lineBackground : Editor?.Draft.BackgroundColor;
        var row = Row(10);
        foreach (var (name, hex) in Colors)
        {
            var colorHex = hex;
            var swatch = new Border
            {
                Background = MobileVisuals.Brush(colorHex),
                Width = 28,
                Height = 28,
                CornerRadius = new(14),
                BorderThickness = new(0),
                BoxShadow = MobileGalleryUi.LiquidGlassShadow,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var ring = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new(18),
                BorderThickness = new(0),
                ClipToBounds = false,
                Child = swatch
            };
            rings.Add((colorHex, ring));
            var button = MobileMotion.CapsuleButton(MobileVisuals.Button(name, ring));
            button.Width = button.Height = button.MinHeight = 40;
            button.CornerRadius = new(20);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Click += (_, _) =>
            {
                if (line)
                {
                    lineBackground = colorHex;
                    UpdateColorRings(lineColorRings, lineBackground);
                    QueueLinePreview();
                }
                else if (Editor is { IsTransactionActive: false } editor)
                {
                    editor.Mutate("修改背景色", () => editor.Draft.BackgroundColor = colorHex, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
                    UpdateColorRings(posterColorRings, colorHex);
                }
            };
            row.Children.Add(button);
        }
        UpdateColorRings(rings, activeHex);
        return Column(MobileVisuals.Text("背景色", 12.5, MobileVisuals.Muted, FontWeight.Medium), row);
    }

    private static void UpdateColorRings(List<(string Hex, Border Ring)> rings, string? activeHex)
    {
        foreach (var (hex, ring) in rings)
        {
            var isSelected = string.Equals(activeHex, hex, StringComparison.OrdinalIgnoreCase);
            ring.Background = isSelected ? Brushes.White : Brushes.Transparent;
            ring.BoxShadow = isSelected ? MobileGalleryUi.SelectedCardGlow : default;
        }
    }

    private Button CreateModeSwitchButton(string label, string automation, Func<Task> action)
    {
        var text = MobileVisuals.Text(label, 13, weight: FontWeight.Medium);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        var button = MobileMotion.SurfaceButton(MobileVisuals.Button(automation, text));
        button.Height = button.MinHeight = 34;
        button.MinWidth = 60;
        button.Padding = new(14, 0);
        button.CornerRadius = new(17);
        button.BorderThickness = new(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Click += async (_, _) => await action();
        return button;
    }

    private static void StyleModeSwitchButton(Button button, bool active)
    {
        if (active)
        {
            MobileGalleryUi.Token(button, TemplatedControl.BackgroundProperty, "MobilePrimaryCtaBgBrush");
            if (button.Content is TextBlock label)
            {
                label.FontWeight = FontWeight.SemiBold;
                MobileGalleryUi.Token(label, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            }
        }
        else
        {
            button.Background = Brushes.Transparent;
            if (button.Content is TextBlock label)
            {
                label.FontWeight = FontWeight.Medium;
                MobileGalleryUi.Token(label, TextBlock.ForegroundProperty, "TextSecondaryBrush");
            }
        }
    }

    public Task SetLinearModeAsync(bool enabled)
    {
        if (!Ready || IsBusy || linear == enabled || !CloseInputs()) return Task.CompletedTask;
        CancelReorderDrag();
        linear = enabled;
        SetSwapSource(null);
        SetDesignMode(!enabled);
        PresentModes();
        if (enabled) QueueLinePreview();
        else
        {
            lineRequest?.Cancel();
            SetLoading(null);
            PresentGridFields();
        }
        return Task.CompletedTask;
    }

    private void PresentModes()
    {
        StyleModeSwitchButton(posterMode, !linear);
        StyleModeSwitchButton(lineMode, linear);
        lineStage.IsVisible = linear;
        ArrangeLinearImage();
    }

    private void ArrangeLinearImage()
    {
        var horizontal = lineDirection == WMCollageDirection.Horizontal;
        lineStage.HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        lineStage.VerticalScrollBarVisibility = horizontal ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        if (lineImage.Source is not { } image || image.Size.Width <= 0 || image.Size.Height <= 0) return;
        var scale = horizontal ? Math.Max(1, lineStage.Bounds.Height - 36) / image.Size.Height
            : Math.Max(1, lineStage.Bounds.Width - 36) / image.Size.Width;
        scale = Math.Clamp(scale, .01, 4);
        lineImage.Width = image.Size.Width * scale;
        lineImage.Height = image.Size.Height * scale;
    }

    protected override Control? AlternatePanel()
    {
        EnsureLinePanel();
        SyncLinePanelVisuals();
        return linePanel;
    }

    private void EnsureLinePanel()
    {
        if (linePanelRoot is not null) return;
        var body = new Grid { RowDefinitions = new("*,Auto") };
        var contentHost = new Grid();
        body.Children.Add(contentHost);

        lineOrderView = BuildLinearOrderTab();
        lineStyleView = BuildLinearStyleTab();
        contentHost.Children.Add(lineOrderView);
        contentHost.Children.Add(lineStyleView);
        lineOrderDirty = false;

        var orderBtn = LinearRailTab("排序", "arrows-left-right", 0, out lineTabOrderPill, out lineTabOrderIcon, out lineTabOrderLabel);
        var styleBtn = LinearRailTab("样式", "palette", 1, out lineTabStylePill, out lineTabStyleIcon, out lineTabStyleLabel);
        var railRow = Row(8, orderBtn, styleBtn);
        railRow.HorizontalAlignment = HorizontalAlignment.Center;
        railRow.VerticalAlignment = VerticalAlignment.Center;
        var railHost = new Border { Height = 68, Padding = new(14, 8, 14, 10), Child = railRow };
        Grid.SetRow(railHost, 1);
        body.Children.Add(railHost);

        linePanelRoot = body;
        linePanel.Content = body;
    }

    private void RebuildLinePanel()
    {
        CancelReorderDrag();
        lineOrderDirty = true;
        EnsureLinePanel();
        if (linePanelRoot is { Children.Count: > 0 } && linePanelRoot.Children[0] is Grid contentHost && lineTab == 0)
        {
            if (lineOrderView is not null) contentHost.Children.Remove(lineOrderView);
            lineOrderView = BuildLinearOrderTab();
            contentHost.Children.Insert(0, lineOrderView);
            lineOrderDirty = false;
        }
        SyncLinePanelVisuals();
    }

    private void SyncLinePanelVisuals()
    {
        if (linePanelRoot is null) return;
        if (lineTab == 0 && lineOrderDirty && linePanelRoot.Children[0] is Grid contentHost)
        {
            if (lineOrderView is not null) contentHost.Children.Remove(lineOrderView);
            lineOrderView = BuildLinearOrderTab();
            contentHost.Children.Insert(0, lineOrderView);
            lineOrderDirty = false;
        }
        if (lineOrderView is not null) lineOrderView.IsVisible = lineTab == 0;
        if (lineStyleView is not null) lineStyleView.IsVisible = lineTab == 1;
        StyleLinearRailTab(lineTabOrderPill, lineTabOrderIcon, lineTabOrderLabel, lineTab == 0);
        StyleLinearRailTab(lineTabStylePill, lineTabStyleIcon, lineTabStyleLabel, lineTab == 1);
        UpdateDirectionChips();
        UpdateColorRings(lineColorRings, lineBackground);
        if (lineGapSlider is not null && lineGapReadout is not null)
        {
            lineGapReadout.Text = $"{lineGap} px";
            if (Math.Abs(lineGapSlider.Value - lineGap) > 0.5)
            {
                syncing = true;
                try { lineGapSlider.Value = lineGap; }
                finally { syncing = false; }
            }
        }
    }

    private void StyleLinearRailTab(Border? pill, PhosphorIcon? icon, TextBlock? label, bool selected)
    {
        if (pill is null || icon is null || label is null) return;
        var ink = selected ? CurrentInk : MobileVisuals.Muted;
        global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, ink);
        label.Foreground = ink;
        label.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Medium;
        if (selected)
        {
            MobileGalleryUi.Surface(pill, "SurfaceBrush");
            pill.BoxShadow = MobileGalleryUi.ActiveTabPillShadow;
        }
        else
        {
            pill.Background = Brushes.Transparent;
            pill.BoxShadow = default;
        }
    }

    private Button LinearRailTab(string label, string icon, int index, out Border pill, out PhosphorIcon glyph, out TextBlock text)
    {
        glyph = MobileVisuals.Icon(icon, 20, MobileVisuals.Muted);
        text = new TextBlock
        {
            Text = label,
            FontSize = 10.5,
            FontWeight = FontWeight.Medium,
            Foreground = MobileVisuals.Muted,
            TextAlignment = TextAlignment.Center
        };
        var stack = new StackPanel
        {
            Spacing = 2.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { glyph, text }
        };
        pill = new Border
        {
            Height = 48,
            MinWidth = 88,
            CornerRadius = new(24),
            Padding = new(16, 4),
            Child = stack
        };
        var button = MobileMotion.CapsuleButton(MobileVisuals.Button(label, pill));
        button.MinWidth = 88;
        button.Height = button.MinHeight = 50;
        button.Padding = new(0);
        button.Click += (_, _) =>
        {
            if (lineTab == index) return;
            lineTab = index;
            SyncLinePanelVisuals();
        };
        return button;
    }

    private Control BuildLinearOrderTab()
    {
        var hint = MobileVisuals.Text($"{lineOrder.Count} 张照片 · 长按拖动排序", 12.5, MobileVisuals.Muted, FontWeight.Medium);
        hint.VerticalAlignment = VerticalAlignment.Center;

        var dirToggle = BuildDirectionSegmented();
        var topRow = new Grid { ColumnDefinitions = new("*,Auto"), Margin = new(14, 8, 14, 10) };
        topRow.Children.Add(hint);
        Grid.SetColumn(dirToggle, 1);
        topRow.Children.Add(dirToggle);

        const double cardWidth = 76;
        const double cardHeight = 98;
        const double cardSpacing = 10;
        const double stride = cardWidth + cardSpacing;
        CancelReorderDrag();
        linearCards.Clear();
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = cardSpacing, Margin = new(14, 6, 14, 8), ClipToBounds = false };
        reorderStrip = strip;
        reorderStride = stride;

        for (var i = 0; i < lineOrder.Count; i++)
        {
            var id = lineOrder[i];
            var media = materials[id];
            var item = CreateDraggablePhotoCard(id, media, i, cardWidth, cardHeight);
            linearCards.Add(item);
            strip.Children.Add(item.Card);
        }

        // Trailing add-photo card
        var addContent = new StackPanel
        {
            Spacing = 5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                MobileVisuals.Icon("plus", 22, CurrentInk),
                MobileVisuals.Text("添加", 11.5, CurrentInk, FontWeight.Medium)
            }
        };
        var addTile = new Border
        {
            Width = cardWidth,
            Height = cardHeight,
            CornerRadius = new(14),
            Child = addContent
        };
        MobileGalleryUi.Surface(addTile, "MobileToolTileBrush");
        var addButton = MobileMotion.CapsuleButton(MobileVisuals.Button("添加", addTile));
        addButton.MinWidth = cardWidth;
        addButton.MinHeight = cardHeight;
        addButton.Padding = new(0);
        addButton.Click += async (_, _) => await Run(async () =>
        {
            var added = await ImportPhotosAsync(true);
            if (added.Count == 0) return;
            lineOrder.AddRange(added.Select(media => media.Id));
            RebuildLinePanel();
            QueueLinePreview();
        }, exclusive: true);
        strip.Children.Add(addButton);

        var stripScroll = Horizontal(strip);
        stripScroll.ClipToBounds = false;
        AttachLinearReorderHandlers(strip);

        var stack = new Grid { RowDefinitions = new("Auto,*") };
        stack.Children.Add(topRow);
        Grid.SetRow(stripScroll, 1);
        stack.Children.Add(stripScroll);
        return stack;
    }

    private Border BuildDirectionSegmented()
    {
        lineVertChip = DirectionChip("纵向", "纵向长图", "rows", lineDirection == WMCollageDirection.Vertical, WMCollageDirection.Vertical);
        lineHorizChip = DirectionChip("横向", "横向长图", "columns", lineDirection == WMCollageDirection.Horizontal, WMCollageDirection.Horizontal);
        var grid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 2 };
        grid.Children.Add(lineVertChip);
        Grid.SetColumn(lineHorizChip, 1);
        grid.Children.Add(lineHorizChip);
        var track = new Border { Child = grid, CornerRadius = new(16), Padding = new(2.5), Height = 32 };
        MobileGalleryUi.Surface(track, "MobileSegmentedTrackBrush");
        return track;
    }

    private void UpdateDirectionChips()
    {
        StyleDirectionChip(lineVertChip, lineDirection == WMCollageDirection.Vertical);
        StyleDirectionChip(lineHorizChip, lineDirection == WMCollageDirection.Horizontal);
    }

    private void StyleDirectionChip(Button? button, bool selected)
    {
        if (button is null) return;
        if (selected) MobileGalleryUi.Token(button, TemplatedControl.BackgroundProperty, "MobileSegmentedThumbBrush");
        else button.Background = Brushes.Transparent;
        if (button.Content is StackPanel row && row.Children.Count >= 2)
        {
            var ink = selected ? CurrentInk : MobileVisuals.Muted;
            global::Avalonia.Controls.Documents.TextElement.SetForeground(row.Children[0], ink);
            if (row.Children[1] is TextBlock tb)
            {
                tb.Foreground = ink;
                tb.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Medium;
            }
        }
    }

    private Button DirectionChip(string label, string automation, string icon, bool selected, WMCollageDirection direction)
    {
        var glyph = MobileVisuals.Icon(icon, 13.5, selected ? CurrentInk : MobileVisuals.Muted);
        var text = MobileVisuals.Text(label, 12, selected ? CurrentInk : MobileVisuals.Muted, selected ? FontWeight.SemiBold : FontWeight.Medium);
        var content = Row(4, glyph, text);
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        var button = MobileMotion.SurfaceButton(MobileVisuals.Button(automation, content));
        button.Height = button.MinHeight = 27;
        button.MinWidth = 58;
        button.Padding = new(10, 0);
        button.CornerRadius = new(13.5);
        button.BorderThickness = new(0);
        if (selected)
        {
            MobileGalleryUi.Token(button, TemplatedControl.BackgroundProperty, "MobileSegmentedThumbBrush");
        }
        else button.Background = Brushes.Transparent;
        button.Click += async (_, _) => await ChangeDirection(direction);
        return button;
    }

    private LinearCardItem CreateDraggablePhotoCard(string id, WMWorkspaceMedia media, int index, double width, double height)
    {
        var photo = new Image { Source = MediaThumbnail(media), Stretch = Stretch.UniformToFill };
        var indexLabel = new TextBlock
        {
            Text = (index + 1).ToString(),
            FontSize = 10.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var indexPill = new Border
        {
            MinWidth = 20,
            Height = 18,
            Padding = new(5, 0),
            CornerRadius = new(9),
            Background = MobileVisuals.Brush("#C418181C"),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new(5),
            IsHitTestVisible = false,
            Child = indexLabel
        };
        var grip = new Border
        {
            Width = 20,
            Height = 18,
            CornerRadius = new(9),
            Background = MobileVisuals.Brush("#9618181C"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new(5),
            IsHitTestVisible = false,
            Child = MobileVisuals.Icon("dots-six", 11, Brushes.White)
        };
        var removeIcon = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new(11),
            Background = MobileVisuals.Brush("#CC18181C"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new(0, 4, 4, 0),
            Child = MobileVisuals.Icon("x", 11, Brushes.White)
        };
        var remove = MobileMotion.TileButton(MobileVisuals.Button("移除" + media.DisplayName, removeIcon));
        remove.Width = remove.Height = 32;
        remove.MinWidth = remove.MinHeight = 32;
        remove.HorizontalAlignment = HorizontalAlignment.Right;
        remove.VerticalAlignment = VerticalAlignment.Top;
        remove.Padding = new(0);
        remove.Click += (_, _) => ChangeOrder(id, 0);

        var inner = new Grid { Children = { photo, indexPill, grip, remove } };
        var clipped = new Border
        {
            CornerRadius = new(12),
            ClipToBounds = true,
            Child = inner
        };
        MobileGalleryUi.Surface(clipped, "SurfaceMutedBrush");

        var transform = new TranslateTransform();
        var card = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new(14),
            Padding = new(2),
            BorderThickness = new(2),
            BorderBrush = Brushes.Transparent,
            RenderTransform = transform,
            Child = clipped
        };
        MobileGalleryUi.Surface(card, "SurfaceBrush");
        AutomationProperties.SetAutomationId(card, $"linear-photo-{index}");
        AutomationProperties.SetName(card, $"长图照片 {index + 1} {media.DisplayName}");
        return new(id, card, transform, indexLabel, remove);
    }

    private void AttachLinearReorderHandlers(Panel strip)
    {
        strip.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Pointer.Type != PointerType.Touch && !e.GetCurrentPoint(strip).Properties.IsLeftButtonPressed) return;
            if (e.Source is Visual source && source.GetSelfAndVisualAncestors().OfType<Button>().Any()) return;
            var hitCard = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>()
                .FirstOrDefault(border => linearCards.Any(item => ReferenceEquals(item.Card, border)));
            if (hitCard is null) return;
            var startIndex = linearCards.FindIndex(item => ReferenceEquals(item.Card, hitCard));
            if (startIndex < 0) return;

            // Always clear any stale press before tracking a new finger.
            if (reorderPointer is not null) CancelReorderDrag();
            var item = linearCards[startIndex];
            reorderPointer = e.Pointer;
            reorderItem = item;
            reorderStartIndex = startIndex;
            reorderCurrentIndex = startIndex;
            reorderOrigin = e.GetPosition(strip);
            reorderDragging = false;
            reorderHold?.Stop();
            reorderHold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
            reorderHold.Tick += (_, _) =>
            {
                reorderHold.Stop();
                if (reorderPointer is null || !ReferenceEquals(reorderItem, item) || !ReferenceEquals(reorderStrip, strip)) return;
                reorderDragging = true;
                reorderPointer.Capture(strip);
                item.Card.ZIndex = 20;
                item.Card.BorderBrush = MobileGalleryUi.Amber;
                item.Card.Opacity = 0.94;
                item.Transform.Y = -4;
                Services.Haptic?.Perform();
            };
            reorderHold.Start();
        }, RoutingStrategies.Tunnel);

        strip.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (reorderPointer != e.Pointer || reorderItem is not { } item) return;
            var pos = e.GetPosition(strip);
            if (!reorderDragging)
            {
                if (((Vector)(pos - reorderOrigin)).Length > 8) CancelReorderDrag();
                return;
            }
            e.PreventGestureRecognition();
            e.Handled = true;

            var stride = Math.Max(1, reorderStride);
            var minDx = -reorderStartIndex * stride - 14;
            var maxDx = (linearCards.Count - 1 - reorderStartIndex) * stride + 14;
            var dx = Math.Clamp(pos.X - reorderOrigin.X, minDx, maxDx);
            item.Transform.X = dx;

            var targetIndex = Math.Clamp(reorderStartIndex + (int)Math.Round(dx / stride), 0, linearCards.Count - 1);
            if (targetIndex != reorderCurrentIndex)
            {
                reorderCurrentIndex = targetIndex;
                UpdateLinearDragPreviewOffsets();
                Services.Haptic?.Perform();
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        strip.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (reorderPointer != e.Pointer) return;
            // Let PointerReleased bubble to ScrollContentPresenter so ScrollGestureRecognizer clears tracking cleanly.
            if (reorderDragging) e.PreventGestureRecognition();
            FinishReorderDrag(commit: true);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        strip.PointerCaptureLost += (_, e) =>
        {
            if (reorderPointer != e.Pointer) return;
            FinishReorderDrag(commit: true);
        };

        strip.DetachedFromVisualTree += (_, _) =>
        {
            if (ReferenceEquals(reorderStrip, strip)) CancelReorderDrag();
        };
    }

    private void UpdateLinearDragPreviewOffsets()
    {
        var stride = reorderStride;
        for (var i = 0; i < linearCards.Count; i++)
        {
            var card = linearCards[i];
            if (i == reorderStartIndex)
            {
                card.IndexLabel.Text = (reorderCurrentIndex + 1).ToString();
                continue;
            }
            if (reorderStartIndex < reorderCurrentIndex && i > reorderStartIndex && i <= reorderCurrentIndex)
            {
                card.Transform.X = -stride;
                card.IndexLabel.Text = i.ToString();
            }
            else if (reorderStartIndex > reorderCurrentIndex && i >= reorderCurrentIndex && i < reorderStartIndex)
            {
                card.Transform.X = stride;
                card.IndexLabel.Text = (i + 2).ToString();
            }
            else
            {
                card.Transform.X = 0;
                card.IndexLabel.Text = (i + 1).ToString();
            }
        }
    }

    private void FinishReorderDrag(bool commit)
    {
        var shouldCommit = commit && reorderDragging && reorderStartIndex != reorderCurrentIndex
            && reorderStartIndex >= 0 && reorderStartIndex < linearCards.Count
            && reorderCurrentIndex >= 0 && reorderCurrentIndex < linearCards.Count;
        var from = reorderStartIndex;
        var to = reorderCurrentIndex;
        var moved = shouldCommit ? linearCards[from] : null;
        var strip = reorderStrip;

        CancelReorderDrag();

        if (!shouldCommit || moved is null) return;
        lineOrder.RemoveAt(from);
        lineOrder.Insert(to, moved.Id);
        linearCards.RemoveAt(from);
        linearCards.Insert(to, moved);
        if (strip is not null && from < strip.Children.Count)
        {
            strip.Children.RemoveAt(from);
            strip.Children.Insert(to, moved.Card);
        }
        RefreshLinearCardBadges();
        QueueLinePreview();
    }

    private void RefreshLinearCardBadges()
    {
        for (var i = 0; i < linearCards.Count; i++)
        {
            var item = linearCards[i];
            item.Transform.X = 0;
            item.Transform.Y = 0;
            item.IndexLabel.Text = (i + 1).ToString();
            AutomationProperties.SetAutomationId(item.Card, $"linear-photo-{i}");
        }
    }

    private void CancelReorderDrag()
    {
        reorderHold?.Stop();
        var pointer = reorderPointer;
        var strip = reorderStrip;
        var item = reorderItem;
        reorderPointer = null;
        reorderItem = null;
        reorderDragging = false;
        if (strip is not null && pointer?.Captured == strip)
            pointer.Capture(null);
        if (item is not null)
        {
            item.Card.ZIndex = 0;
            item.Card.BorderBrush = Brushes.Transparent;
            item.Card.Opacity = 1;
        }
        RefreshLinearCardBadges();
    }

    private Control BuildLinearStyleTab()
    {
        lineGapReadout = MobileVisuals.Text($"{lineGap} px", 13.5, CurrentInk, FontWeight.SemiBold);
        lineGapReadout.FontFamily = StudioTheme.MonoFont;
        var gapHeader = new Grid { ColumnDefinitions = new("*,Auto") };
        gapHeader.Children.Add(MobileVisuals.Text("照片间距", 13, MobileVisuals.Muted, FontWeight.Medium));
        Grid.SetColumn(lineGapReadout, 1);
        gapHeader.Children.Add(lineGapReadout);

        lineGapSlider = new Slider { Minimum = 0, Maximum = 80, Value = lineGap };
        AutomationProperties.SetName(lineGapSlider, "照片间距");
        lineGapSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty || syncing || !Ready || lineGapSlider is null || lineGapReadout is null) return;
            var next = (int)Math.Round(lineGapSlider.Value);
            lineGapReadout.Text = $"{next} px";
            if (lineGap == next) return;
            lineGap = next;
            QueueLinePreview();
        };

        var stack = Column(gapHeader, lineGapSlider, ColorPicker(true));
        stack.Spacing = 10;
        stack.Margin = new(16, 10, 16, 6);
        return Vertical(stack);
    }

    public Task ChangeDirection(WMCollageDirection direction)
    {
        if (!Ready || !linear || IsBusy || lineDirection == direction) return Task.CompletedTask;
        lineDirection = direction;
        UpdateDirectionChips();
        QueueLinePreview();
        return Task.CompletedTask;
    }

    public void ChangeOrder(string id, int offset)
    {
        if (!Ready || !linear || IsBusy) return;
        var index = lineOrder.IndexOf(id);
        if (index < 0 || index + offset < 0 || index + offset >= lineOrder.Count) return;
        lineOrder.RemoveAt(index);
        if (offset != 0) lineOrder.Insert(index + offset, id);
        RebuildLinePanel();
        QueueLinePreview();
    }

    private void QueueLinePreview()
    {
        lineRequest?.Cancel();
        var request = lineRequest = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var order = lineOrder.ToArray();
        var settings = new WMCollageSettings(order, lineDirection, lineGap, lineBackground);
        var fingerprint = $"{settings.Direction}|{settings.GapPixels}|{settings.BackgroundColor}|{string.Join(",", order)}";
        RefreshCommands();
        if (order.Length < 2)
        {
            lineImage.IsVisible = false;
            SetLoading("请至少添加两张照片", false);
        }
        else SetLoading("正在生成拼接预览…");

        var prior = linePreview;
        linePreview = Track(async () =>
        {
            var ct = request.Token;
            try
            {
                await Task.Delay(220, ct);
                await prior;
                ct.ThrowIfCancellationRequested();
                if (order.Length < 2) return;
                if (lineFingerprint != fingerprint || lineMediaId is null)
                {
                    var controller = Session!.Host.Controller;
                    await controller.UpdateCollageDraftAsync(new(order, settings.Direction), ct);
                    var id = await controller.CreateDerivedMediaAsync(
                        new(WMDerivedMediaKind.Collage, order, "长图拼接", settings, "长图拼接.png", false), ct);
                    var previous = lineMediaId;
                    lineMediaId = id;
                    lineFingerprint = fingerprint;
                    if (previous is not null && previous != id)
                        await controller.RemoveMediaAsync([previous], Token);
                }
                ct.ThrowIfCancellationRequested();
                var media = Session!.Host.Controller.State.Media.FirstOrDefault(item => item.Id == lineMediaId)
                    ?? throw new IOException(Session.Host.Controller.State.ErrorMessage ?? "无法生成长图。");
                if (lineBitmap?.Key != media.Artifact.FilePath)
                {
                    var lease = await Bitmaps.AcquirePhotoThumbnailAsync(media.Artifact.FilePath,
                        () => File.OpenRead(media.Artifact.FilePath), 2200, ct);
                    if (ct.IsCancellationRequested) { lease?.Dispose(); ct.ThrowIfCancellationRequested(); }
                    lineImage.Source = lease?.Bitmap;
                    lineBitmap?.Dispose();
                    lineBitmap = lease;
                }
                lineImage.IsVisible = lineImage.Source is not null;
                ArrangeLinearImage();
                SetLoading(lineImage.Source is null ? "无法显示长图预览" : null, false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!Disposing && !request.IsCancellationRequested)
                {
                    SetLoading("生成长图失败", false);
                    StudioHost.ShowToast(ex.Message, true);
                }
            }
            finally
            {
                if (ReferenceEquals(lineRequest, request)) lineRequest = null;
                request.Dispose();
            }
        });
    }

    protected override async Task<IMobileExportAdapter?> PrepareExportAsync()
    {
        if (!linear)
        {
            var snapshot = WMTemplateEditorState.Create(Editor!.Draft).Draft;
            return new CollageMobileExportAdapter(Session!.Host, Services.ExportSink, Preferences, () => snapshot);
        }
        await linePreview;
        var controller = Session!.Host.Controller;
        var fingerprint = $"{lineDirection}|{lineGap}|{lineBackground}|{string.Join(",", lineOrder)}";
        if (lineMediaId is null || lineFingerprint != fingerprint ||
            !controller.State.Media.Any(media => media.Id == lineMediaId)) return null;
        await controller.CommitCollageDraftAsync(Token);
        return new CollageMobileExportAdapter(Session.Host, Services.ExportSink, Preferences, lineMediaId);
    }

    protected override void ReleaseFeatureControls()
    {
        if (LibraryHost is not null) LibraryHost.Library.Changed -= CollageLibraryChanged;
        CancelReorderDrag();
        lineRequest?.Cancel();
        lineImage.Source = null;
        lineBitmap?.Dispose();
        foreach (var field in new[] { marginField, spacingField, radiusField, lineGapField }) field.Dispose();
    }
}
