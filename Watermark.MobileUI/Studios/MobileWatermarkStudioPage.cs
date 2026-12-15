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
    private readonly MobileCanvasControls canvasControls;
    private readonly Image original = new() { IsVisible = false, IsHitTestVisible = false, Stretch = Stretch.Uniform, Margin = new(18) };
    private readonly List<WMZipedTemplate> market = [];
    private readonly NativeMarketImageCache remotePreviews = new(null, decodeWidth: 180);
    private Bitmap? originalBitmap;
    private readonly WMCanvas? initialTemplate;
    private string? currentId;
    private WMTemplateEditorState? observedEditor;
    private bool layerRefreshQueued;
    private bool marketSelected, marketMore = true;
    private int marketStart;

    public MobileWatermarkStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, string cacheDir, MobileStudioLaunchContext context,
        CancellationToken ct = default) : this(services, gallery, preferences, cacheDir, context, CompareButton(), ct) { }

    private MobileWatermarkStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, string cacheDir, MobileStudioLaunchContext context,
        Button compare, CancellationToken ct) : base(services, gallery, preferences, "导出水印", [compare])
    {
        initialTemplate = context.Template is { IsBatchWatermark: true } selection ? selection.Canvas : null;
        Heading.Child = new TextBlock
        {
            Text = context.PhotoCount > 1 ? $"{context.PhotoCount}张" : "",
            FontWeight = FontWeight.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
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

        canvasControls = new(() => Editor, () => Ready, services.Haptic, services.Back,
            () => (Proxy?.SourceWidth ?? 1, Proxy?.SourceHeight ?? 1));
        canvasControls.Notice += gallery.ShowToast;
        canvasControls.ChoosePrimaryRequested += () => _ = Run(async () =>
        {
            var path = await PickFileAsync("选择默认主图", ["*.jpg", "*.jpeg", "*.png", "*.webp"]);
            if (path is not null) canvasControls.Mutate("更换默认主图", canvas => canvas.Path = path);
        });
        var layerPanel = PanelContent(Layers);
        Layers.AttachedToVisualTree += LayerPanelAttached;
        SetTabs(("模板", "layout", TemplatePanel), ("画布", "frame-corners", CanvasPanel),
            ("元素", "sliders", () => PanelContent(ElementInspector())), ("图层", "stack", () => layerPanel),
            ("添加", "plus-circle", () => PanelContent(AddElements(true))));
        services.Templates.Library.Changed += LibraryChanged;
        Start(cacheDir, "watermark", context, true, ct);
    }

    public bool ApplyToAll { get; private set; }
    public bool IsComparingOriginal => original.IsVisible;
    public string? CurrentMediaId => currentId;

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
    protected override void SelectionChanged() { if (Ready && ActiveTab == 2) RefreshPanel(); }
    protected override void OnElementAdded() => SelectTab(2);

    protected override void EditorChanged() => canvasControls.Present();

    private void LayerPanelAttached(object? sender, VisualTreeAttachmentEventArgs e) => QueueLayerRefresh();

    private void QueueLayerRefresh()
    {
        if (layerRefreshQueued || !Ready || !Layers.IsAttachedToVisualTree()) return;
        layerRefreshQueued = true;
        // Let a layer command finish its own refresh and selection before presenting the latest draft.
        Dispatcher.UIThread.Post(() =>
        {
            layerRefreshQueued = false;
            if (Ready && Layers.IsAttachedToVisualTree()) Layers.Present(Editor);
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

    protected override bool CommitFeatureInputs()
    {
        var valid = canvasControls.CommitPendingInputs();
        canvasControls.CloseEditors();
        return valid;
    }

    private Control CanvasPanel()
    {
        canvasControls.Present();
        return PanelContent(canvasControls.Views.Values.ToArray());
    }

    private Control TemplatePanel()
    {
        var localBtn = MobileGalleryUi.SubTabButton("本地模板", !marketSelected, () => { marketSelected = false; RefreshPanel(); });
        var marketBtn = MobileGalleryUi.SubTabButton("模板市场", marketSelected, () => _ = Run(async () =>
        {
            marketSelected = true;
            RefreshPanel();
            if (market.Count == 0 && marketMore) await LoadMarketAsync();
        }));
        var importBtn = MobileGalleryUi.SubTabButton("导入配置", false, () => _ = ImportTemplateAsync(), pillWhenSelected: false);
        global::Avalonia.Automation.AutomationProperties.SetName(importBtn, "导入 config.json");
        var saveBtn = MobileGalleryUi.SubTabButton("另存模板", false, () => _ = SaveNewTemplateAsync(), pillWhenSelected: false);
        global::Avalonia.Automation.AutomationProperties.SetName(saveBtn, "另存为新模板");
        var row = Row(4, localBtn, marketBtn, importBtn, saveBtn);
        var currentTemplateId = Editor?.Draft.ID;
        var isNone = Editor is null || Editor.Draft.Children.Count == 0;
        if (!marketSelected)
        {
            var noneCard = MobileGalleryUi.StudioToolCard("无水印", "无",
                MobileVisuals.Icon("prohibit", 24, MobileVisuals.Muted), isNone,
                () => _ = UseTemplateAsync(NewCanvas()), width: 80, height: 96);
            return PanelContent(Horizontal(row), LocalTemplates(WMTemplateKind.Watermark,
                item => UseTemplateAsync(item.Canvas, Path.GetDirectoryName(item.Path)),
                selectedTemplateId: isNone ? null : currentTemplateId,
                leadingCards: [noneCard]));
        }
        var marketRow = Row(8);
        foreach (var item in market)
        {
            var downloaded = Services.Templates.Library.FindPackage(item.WatermarkId, null) is not null;
            marketRow.Children.Add(TemplateCard(item.Name ?? "未命名模板", item.Src, () => DownloadAsync(item), remotePreviews,
                selected: !isNone && currentTemplateId == item.WatermarkId, showDownloadBadge: !downloaded));
        }
        if (marketMore)
        {
            var moreLabel = market.Count == 0 ? "加载模板" : "加载更多";
            marketRow.Children.Add(MobileGalleryUi.StudioToolCard(moreLabel, moreLabel,
                MobileVisuals.Icon("cloud-arrow-down", 22, CurrentInk), false,
                () => _ = Run(LoadMarketAsync), width: 84, height: 96));
        }
        Control marketStrip = marketRow.Children.Count == 0
            ? new TextBlock { Text = "暂无市场模板", Foreground = MobileVisuals.Muted, FontSize = 12.5, Margin = new(6, 12) }
            : Horizontal(marketRow);
        return PanelContent(Horizontal(row), marketStrip);
    }

    private async Task LoadMarketAsync()
    {
        if (!marketMore) return;
        var page = await Services.Marketplace.SearchAsync(new(WMTemplateMarketCategory.Recommended, "", marketStart), Token);
        if (!page.IsSuccess) throw new IOException(page.Message ?? "无法读取模板市场。");
        market.AddRange(page.Items.Where(item => !market.Any(existing => existing.WatermarkId == item.WatermarkId)));
        marketStart = page.NextStart;
        marketMore = page.HasMore;
        if (marketSelected) RefreshPanel();
    }

    private Task DownloadAsync(WMZipedTemplate item) =>
        DownloadMarketTemplateAsync(item, local => UseTemplateCoreAsync(local.Canvas, Path.GetDirectoryName(local.Path)));

    private Task ImportTemplateAsync() => Run(async () =>
    {
        var path = await PickFileAsync("导入 config.json", ["*.json"], useLocalPath: true);
        if (path is null) return;
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path, Token));
        if (!json.RootElement.TryGetProperty("LayoutSchemaVersion", out var version) || !version.TryGetInt32(out var value) || value != 2)
            throw new InvalidDataException("请选择 LayoutSchemaVersion 为 2 的模板配置。");
        var canvas = await WMTemplateDocument.LoadAsync(path, Token);
        if (canvas.PosterManifest.Kind == WMTemplateKind.Collage) throw new InvalidDataException("请选择水印模板配置。");
        var errors = WMTemplateValidator.Validate(canvas, Path.GetDirectoryName(path)!);
        if (errors.FirstOrDefault(error => error.Severity == WMValidationSeverity.Error) is { } error)
            throw new InvalidDataException(error.Message);
        var id = await Services.Templates.ImportWithConfirmationAsync(path,
            name => Gallery.Dialogs.ConfirmAsync("替换模板", $"替换“{name}”？", "替换", Token), Token);
        if (id is null) return;
        var saved = Services.Templates.Library.FindPackage(id, null);
        if (saved?.Canvas is { } installed) await UseTemplateCoreAsync(installed, Path.GetDirectoryName(saved.Path));
        Gallery.ShowToast("已导入模板");
    }, exclusive: true);

    private Task SaveNewTemplateAsync() => Run(async () =>
    {
        if (Editor is not { } editor || !CloseInputs()) return;
        var name = await ReadTemplateNameAsync("另存为新模板", editor.Draft.Name);
        if (name is null) return;
        await FlushAsync();
        await Services.Templates.SavePhotoTemplateAsync(editor.Draft, Session!.Host.Controller.State.CurrentMedia!.Artifact,
            name, token: Token);
        Gallery.ShowToast("已保存模板");
    }, exclusive: true);

    public Task UseTemplateAsync(WMCanvas canvas, string? packageDirectory = null) =>
        Run(() => UseTemplateCoreAsync(canvas, packageDirectory), exclusive: true);

    private async Task UseTemplateCoreAsync(WMCanvas canvas, string? packageDirectory)
    {
        if (!CloseInputs() || Editor is not { } editor || canvas.PosterManifest.Kind == WMTemplateKind.Collage) return;
        var document = WMTemplateEditorState.Create(canvas).Draft;
        if (packageDirectory is not null) WMTemplateDocument.ResolveResourcePaths(document, packageDirectory);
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
        Services.Haptic?.Perform();
        if (ActiveTab == 0) RefreshPanel();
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

    private void LibraryChanged() => Dispatcher.UIThread.Post(() => { if (Ready && !marketSelected && ActiveTab == 0) RefreshPanel(); });

    protected override void ReleaseFeatureControls()
    {
        Services.Templates.Library.Changed -= LibraryChanged;
        if (observedEditor is not null) observedEditor.DetailedChanged -= StudioEditorChanged;
        Layers.AttachedToVisualTree -= LayerPanelAttached;
        canvasControls.Dispose();
        remotePreviews.Dispose();
        original.Source = null;
        originalBitmap?.Dispose();
    }
}
