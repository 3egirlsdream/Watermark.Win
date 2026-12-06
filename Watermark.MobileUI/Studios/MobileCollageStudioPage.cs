using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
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
    private readonly Image lineImage = new() { Stretch = Stretch.Uniform };
    private readonly ScrollViewer lineStage;
    private readonly Border swapPrompt;
    private readonly Button posterMode, lineMode;
    private readonly MobileNumericField marginField, spacingField, radiusField, lineGapField;
    private readonly WMCanvas? initialTemplate;
    private readonly int launchCount;
    private CancellationTokenSource? lineRequest;
    private Task linePreview = Task.CompletedTask;
    private NativePreviewBitmapCache.Lease? lineBitmap;
    private WMTemplateEditorState? fieldTransaction;
    private string? swapSource, lineMediaId, lineFingerprint;
    private WMCollageDirection lineDirection = WMCollageDirection.Vertical;
    private string lineBackground = "#FFFFFF";
    private bool linear, syncing;
    private int lineGap;

    public MobileCollageStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, string cacheDir, MobileStudioLaunchContext context, CancellationToken ct = default)
        : base(services, gallery, preferences, "导出拼图")
    {
        initialTemplate = context.Template?.Canvas;
        launchCount = context.PhotoCount;
        posterMode = ActionButton("海报拼图", () => SetLinearModeAsync(false), height: 32);
        lineMode = ActionButton("长图拼接", () => SetLinearModeAsync(true), height: 32);
        foreach (var button in new[] { posterMode, lineMode })
        {
            button.Padding = new(12, 0);
            button.MinHeight = 32;
            button.CornerRadius = new(8);
            if (button.Content is TextBlock label) label.FontSize = 13;
        }
        var segGrid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 2 };
        segGrid.Children.Add(posterMode);
        Grid.SetColumn(lineMode, 1);
        segGrid.Children.Add(lineMode);
        var segTrack = MobileGalleryUi.SegmentedTrack(segGrid, radius: 10);
        segTrack.MinHeight = 36;
        segTrack.HorizontalAlignment = HorizontalAlignment.Left;
        Heading.Child = segTrack;
        lineStage = Vertical(lineImage);
        lineStage.IsVisible = false;
        lineStage.SizeChanged += (_, _) => ArrangeLinearImage();
        Stage.Children.Insert(0, lineStage);
        swapPrompt = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Background = StudioTheme.Accent, CornerRadius = new(18), Margin = new(12, 10, 12, 0), Padding = new(12, 4, 6, 4),
            Child = Row(8, MobileVisuals.Text("轻点另一个照片框完成互换", 12, Brushes.White),
                ActionButton("取消", () => { SetSwapSource(null); return Task.CompletedTask; }, primary: true, height: 34)),
            IsVisible = false
        };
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
        PresentModes();
        Start(cacheDir, "collage", context, false, ct);
    }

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

    protected override string? ActionState(IWMControl control) => control is WMContainer frame
        ? string.IsNullOrEmpty(frame.Path) ? "empty" : "filled" : null;
    protected override void SelectionChanged() { if (Ready && ActiveTab == 2) RefreshPanel(); }
    protected override void EditorChanged()
    {
        if (swapSource is { } source && FindFrame(source) is not { IsLocked: false, Path.Length: > 0 })
            SetSwapSource(null);
        if (!syncing && Editor?.IsTransactionActive != true) PresentGridFields();
    }
    protected override void OnElementAdded() => SelectTab(2);

    private WMContainer? FindFrame(string id) => Editor is { } editor && WMControlTree.Find(editor.Draft, id) is WMContainer frame
        && WMCollageTemplate.IsFrame(editor.Draft, frame) ? frame : null;

    public Task ReplaceFrameAsync(string id) => Run(async () =>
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
        var dialog = Gallery.ShowSheet<string>(content);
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
        var dialog = Gallery.Dialogs.Show<bool>(content, appearance: new(new(16, 16, 0, 0), StudioTheme.CardSurface)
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
        const WMTemplateMarketCategory category = WMTemplateMarketCategory.Collage;
        var presets = Row(4);
        var count = Math.Max(launchCount, Editor is { } editor ? WMCollageTemplate.Frames(editor.Draft).Count(f => !string.IsNullOrEmpty(f.Path)) : 0);
        foreach (var preset in MobileCollageGridPresets.ForPhotoCount(count))
            presets.Children.Add(ActionButton(preset.Name, () => { ApplyGrid(preset); return Task.CompletedTask; }, icon: "squares-four"));
        var tabs = Row(4, LocalTemplateButton(), MarketTemplateButton(category), ActionButton("另存为拼图模板", SaveTemplateAsync));
        var templates = ShowingTemplateMarket
            ? MarketTemplates(category, UseCollageTemplateAsync)
            : LocalTemplates(WMTemplateKind.Collage, item => Run(() => UseCollageTemplateAsync(item), exclusive: true), count);
        return PanelContent(Horizontal(presets), Horizontal(tabs), templates);
    }

    private Task UseCollageTemplateAsync(WMTemplateList item)
    {
        if (item.Canvas.PosterManifest.Kind != WMTemplateKind.Collage)
            throw new InvalidDataException("此模板缺少拼图照片框。");
        var draft = WMTemplateEditorState.Create(item.Canvas).Draft;
        WMTemplateDocument.ResolveResourcePaths(draft, Path.GetDirectoryName(item.Path)!);
        ApplyLayout(draft, true);
        return Task.CompletedTask;
    }

    public void ApplyGrid(MobileCollageGridPreset preset) => ApplyLayout(preset.Create(), false);

    private void ApplyLayout(WMCanvas layout, bool localTemplate)
    {
        if (!Ready || !CloseInputs() || Editor is not { } editor) return;
        var draft = editor.Draft;
        var prior = WMCollageTemplate.Frames(draft).Where(frame => !string.IsNullOrEmpty(frame.Path)).ToArray();
        var next = WMCollageTemplate.Frames(layout);
        if (next.Count < prior.Length)
        {
            Gallery.ShowToast("此版式的照片框数量不足", true);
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

    private Task SaveTemplateAsync() => Run(async () =>
    {
        if (!CloseInputs() || Editor is not { } editor) return;
        var name = await ReadTemplateNameAsync("另存为拼图模板", editor.Draft.Name);
        if (name is null) return;
        var copy = WMTemplateEditorState.Create(editor.Draft).Draft;
        copy.ID = Guid.NewGuid().ToString("N").ToUpperInvariant();
        copy.Name = name;
        await Services.Templates.SaveAsync(copy, Token);
        Gallery.ShowToast("已保存拼图模板");
        RefreshPanel();
    }, exclusive: true);

    private Control ProportionPanel()
    {
        var row = Row(4);
        foreach (var ratio in new[] { "1:1", "4:5", "3:4", "9:16", "3:2", "16:9" })
            row.Children.Add(ActionButton(ratio, () => { SetAspect(ratio); return Task.CompletedTask; }));
        return PanelContent(Horizontal(row), marginField, spacingField, radiusField, ColorPicker(false));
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
        var row = Row(4);
        foreach (var (name, hex) in Colors)
        {
            var swatch = new Border { Background = MobileVisuals.Brush(hex), Width = 26, Height = 26,
                CornerRadius = new(13), BorderThickness = new(1), BorderBrush = StudioTheme.Border };
            var button = MobileMotion.CapsuleButton(MobileVisuals.Button(name, swatch));
            button.Width = button.Height = button.MinHeight = 36;
            button.CornerRadius = new(18);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Click += (_, _) =>
            {
                if (line) { lineBackground = hex; QueueLinePreview(); }
                else if (Editor is { IsTransactionActive: false } editor)
                    editor.Mutate("修改背景色", () => editor.Draft.BackgroundColor = hex, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
            };
            row.Children.Add(button);
        }
        return Column(MobileVisuals.Text("背景色", 12, CurrentInk, FontWeight.SemiBold), row);
    }

    public Task SetLinearModeAsync(bool enabled)
    {
        if (!Ready || IsBusy || linear == enabled || !CloseInputs()) return Task.CompletedTask;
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
        MobileGalleryUi.StyleSegment(posterMode, !linear);
        MobileGalleryUi.StyleSegment(lineMode, linear);
        lineStage.IsVisible = linear;
        ArrangeLinearImage();
    }

    private void ArrangeLinearImage()
    {
        var horizontal = lineDirection == WMCollageDirection.Horizontal;
        lineStage.HorizontalScrollBarVisibility = horizontal ? global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
            : global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        lineStage.VerticalScrollBarVisibility = horizontal ? global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
            : global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        if (lineImage.Source is not { } image || image.Size.Width <= 0 || image.Size.Height <= 0) return;
        var scale = horizontal ? (lineStage.Bounds.Height - 14) / image.Size.Height
            : (lineStage.Bounds.Width - 14) / image.Size.Width;
        scale = Math.Clamp(scale, .01, 4);
        lineImage.Width = image.Size.Width * scale;
        lineImage.Height = image.Size.Height * scale;
    }

    protected override Control? AlternatePanel()
    {
        RebuildLinePanel();
        return linePanel;
    }

    private void RebuildLinePanel()
    {
        var directions = Row(5, ActionButton("纵向长图", () => ChangeDirection(WMCollageDirection.Vertical), primary: lineDirection == WMCollageDirection.Vertical),
            ActionButton("横向长图", () => ChangeDirection(WMCollageDirection.Horizontal), primary: lineDirection == WMCollageDirection.Horizontal));
        var order = Row(6);
        foreach (var id in lineOrder)
        {
            var thumbnail = new Image { Width = 60, Height = 52, Source = MediaThumbnail(materials[id]), Stretch = Stretch.UniformToFill };
            var actions = Row();
            foreach (var (label, icon, offset) in new[] { ("前移", "caret-left", -1), ("后移", "caret-right", 1), ("移除", "x", 0) })
            {
                var button = IconButton(label + materials[id].DisplayName, icon, () => { ChangeOrder(id, offset); return Task.CompletedTask; });
                button.Width = 20;
                button.Height = button.MinHeight = 24;
                button.Content = MobileVisuals.Icon(icon, 14, CurrentInk);
                actions.Children.Add(button);
            }
            var card = new StackPanel { Children = { thumbnail, actions } };
            order.Children.Add(new Border { Width = 64, Height = 80, Padding = new(2), CornerRadius = new(8),
                ClipToBounds = true, Background = StudioTheme.AccentSoft, Child = card });
        }
        order.Children.Add(ActionButton("添加", () => Run(async () =>
        {
            var added = await ImportPhotosAsync(true);
            if (added.Count == 0) return;
            lineOrder.AddRange(added.Select(media => media.Id));
            RebuildLinePanel();
            QueueLinePreview();
        }, exclusive: true), icon: "plus-circle", height: 80));
        linePanel.Content = Vertical(PanelContent(Horizontal(directions), lineGapField, ColorPicker(true), Horizontal(order)));
    }

    public Task ChangeDirection(WMCollageDirection direction)
    {
        if (!Ready || !linear || IsBusy || lineDirection == direction) return Task.CompletedTask;
        lineDirection = direction;
        RebuildLinePanel();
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
                    Gallery.ShowToast(ex.Message, true);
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
        lineRequest?.Cancel();
        lineImage.Source = null;
        lineBitmap?.Dispose();
        foreach (var field in new[] { marginField, spacingField, radiusField, lineGapField }) field.Dispose();
    }
}
