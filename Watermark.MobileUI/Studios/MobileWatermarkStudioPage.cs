using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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

public sealed class MobileWatermarkStudioPage : MobileStudioPage
{
    private readonly Dictionary<string, WMTemplateEditorState> edits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, WMWorkspaceTemplateEdit> applied = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Border> filmBorders = new(StringComparer.Ordinal);
    private readonly NativeImageDimensions imageDimensions = new();
    private readonly MobileCanvasControls canvasControls;
    private readonly Image original = new() { IsVisible = false, IsHitTestVisible = false, Stretch = Stretch.Uniform, Margin = new(18) };
    private readonly TextBlock headingTitle = new()
    {
        FontWeight = FontWeight.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };
    private Bitmap? originalBitmap;
    private TextBox? templateNameBox;
    private readonly WMCanvas? initialTemplate;
    private readonly MobileTemplateDesignContext? designContext;
    private string? currentId;
    private WMTemplateEditorState? observedEditor;
    private bool layerRefreshQueued;
    private bool canvasControlsDirty = true;

    public MobileWatermarkStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, string cacheDir, MobileStudioLaunchContext context,
        CancellationToken ct = default) : this(services, gallery, preferences, cacheDir, context, CompareButton(), ct) { }

    public MobileWatermarkStudioPage(MobilePageNavigator navigator, MobileTemplateDesignContext design,
        IWMTemplateMarketplaceService? marketplace = null, IWMHapticFeedback? haptic = null,
        IWMSystemBackDispatcher? back = null, IWMResourceLibraryService? resources = null)
        : this(new NavigatorStudioHost(navigator), design, marketplace, haptic, back, resources) { }

    internal MobileWatermarkStudioPage(IMobileStudioHost host, MobileTemplateDesignContext design,
        IWMTemplateMarketplaceService? marketplace = null, IWMHapticFeedback? haptic = null,
        IWMSystemBackDispatcher? back = null, IWMResourceLibraryService? resources = null)
        : base(null, host, null, "保存模板", extraToolbar: null, mediaStudio: false, showHistory: true,
            haptic: haptic, back: back, marketplace: marketplace, templateLibrary: design.Library, resources: resources)
    {
        designContext = design;
        headingTitle.Text = string.IsNullOrWhiteSpace(design.Document.Name) ? "未命名模板" : design.Document.Name;
        Heading.Child = headingTitle;
        canvasControls = new(() => Editor, () => Ready, Haptic, BackDispatcher, ReadSourceSize);
        canvasControls.Notice += ShowNotice;
        canvasControls.ChoosePrimaryRequested += () => _ = PickForInspectorAsync(InspectorResourceKind.Photo, primary: true);

        var layerPanel = PanelContent(Layers);
        Layers.AttachedToVisualTree += LayerPanelAttached;
        SetTabs(("模板", "layout", TemplatePanel), ("画布", "frame-corners", CanvasPanel),
            ("元素", "sliders", () => ElementInspector()), ("图层", "stack", () => layerPanel),
            ("添加", "plus-circle", () => PanelContent(AddElements(true))));

        design.Library.Library.Changed += LibraryChanged;
        InitializeDesignHost(design);
        UpdateDesignHeading();
    }

    private MobileWatermarkStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, string cacheDir, MobileStudioLaunchContext context,
        Button compare, CancellationToken ct) : base(services, gallery, preferences, "导出水印", [compare])
    {
        initialTemplate = context.Template is { IsBatchWatermark: true } selection ? selection.Canvas : null;
        headingTitle.Text = context.PhotoCount > 1 ? $"{context.PhotoCount}张" : "";
        Heading.Child = headingTitle;
        Stage.Children.Insert(1, original);
        compare.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Pointer.Type != PointerType.Touch && !e.GetCurrentPoint(compare).Properties.IsLeftButtonPressed) return;
            if (!SetCompareOriginal(true)) return;
            e.PreventGestureRecognition();
            e.Pointer.Capture(compare);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        compare.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            SetCompareOriginal(false);
            if (ReferenceEquals(e.Pointer.Captured, compare)) e.Pointer.Capture(null);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        compare.PointerCaptureLost += (_, _) => SetCompareOriginal(false);

        canvasControls = new(() => Editor, () => Ready, services.Haptic, services.Back, ReadSourceSize);
        canvasControls.Notice += gallery.ShowToast;
        canvasControls.ChoosePrimaryRequested += () => _ = Run(async () =>
        {
            var path = await PickFileAsync("选择默认主图", ["*.jpg", "*.jpeg", "*.png", "*.webp"]);
            if (path is not null) canvasControls.Mutate("更换默认主图", canvas => canvas.Path = path);
        });
        var layerPanel = PanelContent(Layers);
        Layers.AttachedToVisualTree += LayerPanelAttached;
        SetTabs(("模板", "layout", TemplatePanel), ("画布", "frame-corners", CanvasPanel),
            ("元素", "sliders", () => ElementInspector()), ("图层", "stack", () => layerPanel),
            ("添加", "plus-circle", () => PanelContent(AddElements(true))));
        services.Templates.Library.Changed += LibraryChanged;
        if (context.PhotoCount > 1) ReserveFilmstrip(52);
        Start(cacheDir, "watermark", context, true, ct);
    }

    private (int Width, int Height) ReadSourceSize()
    {
        if (designContext is not null)
        {
            if (designContext.InstancePreview is { } preview) return preview.SourceSize;
            var draft = Editor?.Draft ?? designContext.Document;
            return imageDimensions.Read(draft.Path, draft.CanvasSizing.ReferenceWidth, draft.CanvasSizing.ReferenceHeight);
        }
        return (Proxy?.SourceWidth ?? 1, Proxy?.SourceHeight ?? 1);
    }

    public bool ApplyToAll { get; private set; }
    public bool IsComparingOriginal => original.IsVisible;
    public string? CurrentMediaId => currentId;

    protected override void UpdateDesignHeading()
    {
        if (designContext is null || Editor is null) return;
        headingTitle.Text = (string.IsNullOrWhiteSpace(Editor.Draft.Name) ? "未命名模板" : Editor.Draft.Name) + (IsDirty ? " •" : "");
        if (templateNameBox is { IsKeyboardFocusWithin: false } input && input.Text != Editor.Draft.Name)
            input.Text = Editor.Draft.Name;
    }

    private static Button CompareButton() =>
        MobileGalleryUi.FloatingCircleButton("按住对比原图", "eye", () => { }, circleSize: 34, iconSize: 17);

    protected override async Task InitializeEditorAsync(CancellationToken ct)
    {
        var media = Session!.Host.Controller.State.Media;
        foreach (var item in media)
        {
            edits.Add(item.Id, WMTemplateEditorState.Create(initialTemplate ?? NewCanvas()));
            if (initialTemplate is not null)
                applied[item.Id] = WMWorkspaceTemplateEdit.FromCanvas(initialTemplate, initialTemplate.Path);
        }
        currentId = Session.Host.Controller.State.CurrentMediaId ?? media.First().Id;
        await AcquireProxyAsync(ct);
        ShowCurrentEditor();
        if (media.Count > 1) BuildFilmstrip(media);
    }

    private static WMCanvas NewCanvas()
    {
        var canvas = new WMCanvas
        {
            Name = "水印", LayoutSchemaVersion = 2, ImageProperties = new WMImage { Show = true },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary }
        };
        WMPosterAssetSlots.EnsurePrimary(canvas);
        return canvas;
    }

    private void BuildFilmstrip(IReadOnlyList<WMWorkspaceMedia> media)
    {
        var row = Row(5);
        foreach (var item in media)
        {
            var border = new Border { Width = 40, Height = 40, ClipToBounds = true, CornerRadius = new(7),
                BorderThickness = new(0), Child = new Image { Source = MediaThumbnail(item), Stretch = Stretch.UniformToFill } };
            filmBorders[item.Id] = border;
            var button = MobileVisuals.Button(item.DisplayName, border);
            button.MinHeight = 48;
            button.Click += async (_, _) => await SelectPhotoAsync(item.Id);
            row.Children.Add(button);
        }
        var batch = new ToggleSwitch
        {
            OnContent = $"套用全部 ({media.Count})", OffContent = $"套用全部 ({media.Count})",
            FontSize = 11, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(batch, $"套用全部 ({media.Count})");
        batch.IsCheckedChanged += (_, _) => SetApplyToAll(batch.IsChecked == true);
        var strip = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Height = 52, Margin = new(8, 0) };
        strip.Children.Add(Horizontal(row));
        Grid.SetColumn(batch, 1);
        strip.Children.Add(batch);
        ShowFilmstrip(strip);
        UpdateFilmstrip();
    }

    public void SetApplyToAll(bool enabled)
    {
        if (!Ready || IsBusy || Editor is null) return;
        ApplyToAll = enabled;
        if (!enabled && currentId is { } id && edits.Any(item => item.Key != id && ReferenceEquals(item.Value, Editor)))
        {
            // Preserve other photos' current edits while the selected photo retains its Undo stack.
            foreach (var other in edits.Where(item => item.Key != id && ReferenceEquals(item.Value, Editor)).Select(item => item.Key).ToArray())
                edits[other] = WMTemplateEditorState.Create(Editor.Draft);
        }
    }

    public Task SelectPhotoAsync(string id) => Run(async () =>
    {
        if (id == currentId || !edits.ContainsKey(id) || !CloseInputs()) return;
        await FlushAsync();
        SetCompareOriginal(false);
        var controller = Session!.Host.Controller;
        var previous = currentId!;
        await controller.SelectMediaAsync(id, Token);
        try { await AcquireProxyAsync(Token); }
        catch
        {
            if (!Token.IsCancellationRequested) await controller.SelectMediaAsync(previous, Token);
            throw;
        }
        currentId = id;
        original.Source = null;
        originalBitmap?.Dispose();
        originalBitmap = null;
        ShowCurrentEditor();
        UpdateFilmstrip();
    }, exclusive: true);

    private void ShowCurrentEditor()
    {
        var editor = edits[currentId!];
        if (observedEditor is not null) observedEditor.DetailedChanged -= StudioEditorChanged;
        observedEditor = editor;
        PresentEditor(editor);
        editor.DetailedChanged += StudioEditorChanged;
        canvasControls.Present();
    }

    private void UpdateFilmstrip()
    {
        foreach (var (id, border) in filmBorders)
            border.BoxShadow = id == currentId ? MobileGalleryUi.SelectedCardGlow : MobileGalleryUi.LiquidGlassShadow;
    }

    public bool SetCompareOriginal(bool show)
    {
        if (show)
        {
            if (!Ready || IsBusy || Proxy is not { } source) return false;
            originalBitmap ??= NativePreviewBitmapCache.CopyBgra8888Pixels(source.Bitmap);
            original.Source = originalBitmap;
        }
        original.IsVisible = show;
        Canvas.IsVisible = !show;
        return true;
    }

    protected override bool ShouldShowSelectionActions => ActiveTab is 2 or 3;
    protected override void SelectionChanged()
    {
        if (Ready && ActiveTab == 2)
        {
            Inspector.SectionFilter = null;
            UpdateElementInspectorHost();
        }
    }
    protected override void OnElementAdded() => SelectTab(2);
    protected override void OnTabSelected(int index)
    {
        if (index != 0 && ShowingTemplateMarket)
            SyncTemplateMarketVisibility(false);
        if (index == 1 && canvasControlsDirty)
        {
            canvasControls.Present();
            canvasControlsDirty = false;
        }
        else if (index == 2)
        {
            UpdateElementInspectorHost();
        }
        else if (index == 3)
        {
            QueueLayerRefresh();
        }
    }

    protected override void OnTabActivated(int index)
    {
        if (index == 1 && canvasControlsDirty)
        {
            canvasControls.Present();
            canvasControlsDirty = false;
        }
        else if (index == 2)
        {
            UpdateElementInspectorHost();
        }
        else if (index == 3)
        {
            QueueLayerRefresh();
        }
    }

    protected override bool TryHandleFeatureBack() => canvasControls.TryHandleBack();

    protected override void EditorChanged()
    {
        if (ActiveTab == 1)
        {
            canvasControls.Present();
            canvasControlsDirty = false;
        }
        else
        {
            canvasControlsDirty = true;
        }
        if (designContext is not null) UpdateDesignHeading();
    }

    private void LayerPanelAttached(object? sender, VisualTreeAttachmentEventArgs e) => QueueLayerRefresh();

    private void QueueLayerRefresh()
    {
        if (layerRefreshQueued || !Ready || ActiveTab != 3 || !Layers.IsAttachedToVisualTree()) return;
        layerRefreshQueued = true;
        // Let a layer command finish its own refresh and selection before presenting the latest draft.
        Dispatcher.UIThread.Post(() =>
        {
            layerRefreshQueued = false;
            if (Ready && ActiveTab == 3 && Layers.IsAttachedToVisualTree()) Layers.Present(Editor);
        });
    }

    private void StudioEditorChanged(WMTemplateChangeSet change)
    {
        if (change.Phase is WMTemplateChangePhase.Commit or WMTemplateChangePhase.Cancel)
            QueueLayerRefresh();

        if (!ApplyToAll || change.IsSelectionOnly || Editor is not { IsTransactionActive: false } editor
            || change.Phase is WMTemplateChangePhase.Begin or WMTemplateChangePhase.Cancel) return;
        foreach (var id in edits.Keys.ToArray()) edits[id] = editor;
    }

    private void CommitTemplateName()
    {
        if (designContext is null || !Ready || Editor is not { } editor || templateNameBox is not { } input) return;
        if (input.Text != editor.Draft.Name)
            editor.Mutate("修改模板名称", () => editor.Draft.Name = input.Text ?? "", WMTemplateChangeKind.Selection);
    }

    protected override bool CommitFeatureInputs()
    {
        CommitTemplateName();
        var valid = canvasControls.CommitPendingInputs();
        canvasControls.CloseEditors();
        return valid;
    }

    private Control CanvasPanel()
    {
        canvasControls.Present();
        canvasControlsDirty = false;
        var items = new List<Control>();
        if (designContext is not null && Editor is not null)
        {
            if (templateNameBox is null)
            {
                templateNameBox = new TextBox
                {
                    Text = Editor.Draft.Name,
                    Watermark = "模板名称",
                    MinHeight = 40,
                    FontSize = 13.5,
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                AutomationProperties.SetName(templateNameBox, "模板名称");
                templateNameBox.LostFocus += (_, _) => CommitTemplateName();
                templateNameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitTemplateName(); e.Handled = true; } };
            }
            else if (!templateNameBox.IsKeyboardFocusWithin)
            {
                templateNameBox.Text = Editor.Draft.Name;
            }
            items.Add(templateNameBox);
        }
        items.AddRange(canvasControls.Views.Values);
        return PanelContent(items.ToArray());
    }

    private Control TemplatePanel()
    {
        var actions = new List<Control>();
        var importBtn = MobileGalleryUi.SubTabButton("导入", false, () => _ = ImportTemplateAsync(), pillWhenSelected: false);
        AutomationProperties.SetName(importBtn, "导入 config.json");
        actions.Add(importBtn);
        if (Session is not null)
        {
            var saveBtn = MobileGalleryUi.SubTabButton("另存", false, () => _ = SaveNewTemplateAsync(), pillWhenSelected: false);
            AutomationProperties.SetName(saveBtn, "另存为新模板");
            actions.Add(saveBtn);
        }

        var currentTemplateId = Editor?.Draft.ID;
        var isNone = Editor is null || Editor.Draft.Children.Count == 0;
        var noneCard = RichActionTemplateCard("无水印", "清除水印图层",
            MobileVisuals.Icon("prohibit", 24, MobileVisuals.Muted),
            () => UseTemplateAsync(NewCanvas()), selected: isNone);

        return BuildRichTemplateTab(
            WMTemplateKind.Watermark,
            item => UseTemplateCoreAsync(item.Canvas, Path.GetDirectoryName(item.Path)),
            selectedTemplateId: isNone ? null : currentTemplateId,
            leadingCards: [noneCard],
            headerActions: actions);
    }

    private Task ImportTemplateAsync() => Run(async () =>
    {
        var path = await PickFileAsync("导入 config.json", ["*.json"], useLocalPath: true);
        if (path is null || LibraryHost is not { } lib) return;
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path, Token));
        if (!json.RootElement.TryGetProperty("LayoutSchemaVersion", out var version) || !version.TryGetInt32(out var value) || value != 2)
            throw new InvalidDataException("请选择 LayoutSchemaVersion 为 2 的模板配置。");
        var canvas = await WMTemplateDocument.LoadAsync(path, Token);
        if (canvas.PosterManifest.Kind == WMTemplateKind.Collage) throw new InvalidDataException("请选择水印模板配置。");
        var errors = WMTemplateValidator.Validate(canvas, Path.GetDirectoryName(path)!);
        if (errors.FirstOrDefault(error => error.Severity == WMValidationSeverity.Error) is { } error)
            throw new InvalidDataException(error.Message);
        var id = await lib.ImportWithConfirmationAsync(path,
            name => StudioHost.Dialogs.ConfirmAsync("替换模板", $"替换“{name}”？", "替换", Token), Token);
        if (id is null) return;
        var saved = lib.Library.FindPackage(id, null);
        if (saved?.Canvas is { } installed) await UseTemplateCoreAsync(installed, Path.GetDirectoryName(saved.Path));
        ShowNotice("已导入模板");
    }, exclusive: true);

    private Task SaveNewTemplateAsync() => Run(async () =>
    {
        if (Editor is not { } editor || Session is null || !CloseInputs()) return;
        var name = await ReadTemplateNameAsync("另存为新模板", editor.Draft.Name);
        if (name is null) return;
        await FlushAsync();
        await Services.Templates.SavePhotoTemplateAsync(editor.Draft, Session.Host.Controller.State.CurrentMedia!.Artifact,
            name, token: Token);
        ShowNotice("已保存模板");
    }, exclusive: true);

    public Task UseTemplateAsync(WMCanvas canvas, string? packageDirectory = null) =>
        Run(() => UseTemplateCoreAsync(canvas, packageDirectory), exclusive: true);

    private async Task UseTemplateCoreAsync(WMCanvas canvas, string? packageDirectory)
    {
        if (!CloseInputs() || Editor is not { } editor || canvas.PosterManifest.Kind == WMTemplateKind.Collage) return;
        var document = WMTemplateEditorState.Create(canvas).Draft;
        if (packageDirectory is not null) WMTemplateDocument.ResolveResourcePaths(document, packageDirectory);
        if (designContext is not null)
        {
            editor.ReplaceDocument(document, "套用模板");
            UpdateDesignHeading();
            Haptic?.Perform();
            InvalidateTab(0, refreshIfActive: ActiveTab == 0 && !ShowingTemplateMarket);
            return;
        }
        var targets = ApplyToAll ? edits.Keys.ToArray() : [currentId!];
        var edit = WMWorkspaceTemplateEdit.FromCanvas(document) with { LibraryFolder = packageDirectory is null ? null : Path.GetFileName(packageDirectory) };
        await CommitAsync(edit, targets);
        Token.ThrowIfCancellationRequested();
        editor.ReplaceDocument(document, "套用模板");
        foreach (var id in targets)
        {
            edits[id] = editor;
            applied[id] = edit;
        }
        Haptic?.Perform();
        InvalidateTab(0, refreshIfActive: ActiveTab == 0 && !ShowingTemplateMarket);
    }

    private async Task FlushAsync()
    {
        var dirty = edits.Where(item => item.Value.IsDirty || applied.ContainsKey(item.Key))
            .GroupBy(item => item.Value);
        foreach (var group in dirty)
        {
            var ids = group.Select(item => item.Key).ToArray();
            var edit = WMWorkspaceTemplateEdit.FromCanvas(group.Key.Draft) with
            {
                LibraryFolder = ids.Select(id => applied.GetValueOrDefault(id)).FirstOrDefault(previous =>
                    previous?.TemplateId == group.Key.Draft.ID)?.LibraryFolder
            };
            var changed = ids.Where(id => !applied.TryGetValue(id, out var previous) || previous != edit).ToArray();
            if (changed.Length == 0) continue;
            await CommitAsync(edit, changed);
            foreach (var id in changed) applied[id] = edit;
        }
    }

    private async Task CommitAsync(WMWorkspaceTemplateEdit edit, IReadOnlyList<string> ids)
    {
        var controller = Session!.Host.Controller;
        await controller.CommitTemplateForMediaAsync(edit, ids, controller.SessionGeneration, Token);
        if (controller.State.ErrorMessage is { Length: > 0 } error) throw new IOException(error);
    }

    protected override async Task<IMobileExportAdapter?> PrepareExportAsync()
    {
        SetCompareOriginal(false);
        await FlushAsync();
        var controller = Session!.Host.Controller;
        await controller.SetAllMediaSelectionAsync(true, controller.SessionGeneration, Token);
        return new WatermarkMobileExportAdapter(Session.Host, Services.ExportSink, Preferences, thumbnail: MediaThumbnail);
    }

    private void LibraryChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (!Ready) return;
        RefreshMarketBadges();
        MarkLocalTemplatesDirty();
    });

    protected override void ReleaseFeatureControls()
    {
        if (LibraryHost is not null) LibraryHost.Library.Changed -= LibraryChanged;
        if (observedEditor is not null) observedEditor.DetailedChanged -= StudioEditorChanged;
        Layers.AttachedToVisualTree -= LayerPanelAttached;
        canvasControls.Dispose();
        original.Source = null;
        originalBitmap?.Dispose();
    }
}
