using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

public sealed class MobileColorStudioPage : MobileMediaStudioPage
{
    private sealed record Adjustment(string Label, Func<WMColorGradeSettings, float> Read,
        Action<WMColorGradeSettings, float> Write, double Limit = 100, double Step = 1, string Unit = "");

    private static readonly Adjustment[] Light =
    [
        new("曝光", g => g.Exposure, (g, v) => g.Exposure = v, 5, .05, "EV"),
        new("对比", g => g.Contrast, (g, v) => g.Contrast = v),
        new("高光", g => g.Highlights, (g, v) => g.Highlights = v),
        new("阴影", g => g.Shadows, (g, v) => g.Shadows = v),
        new("白色", g => g.Whites, (g, v) => g.Whites = v),
        new("黑色", g => g.Blacks, (g, v) => g.Blacks = v)
    ];

    private static readonly Adjustment[] ColorAdjustments =
    [
        new("色温", g => g.Temperature, (g, v) => g.Temperature = v),
        new("色调", g => g.Tint, (g, v) => g.Tint = v),
        new("自然饱和", g => g.Vibrance, (g, v) => g.Vibrance = v),
        new("饱和度", g => g.Saturation, (g, v) => g.Saturation = v)
    ];

    private static readonly (WMHslBand Band, string Name, string Tint)[] Bands =
    [
        (WMHslBand.Red, "红", "#E85A64"), (WMHslBand.Orange, "橙", "#EA863D"),
        (WMHslBand.Yellow, "黄", "#D7A61C"), (WMHslBand.Green, "绿", "#41A76A"),
        (WMHslBand.Aqua, "青", "#2AA9AC"), (WMHslBand.Blue, "蓝", "#4D83E7"),
        (WMHslBand.Purple, "紫", "#9664D7"), (WMHslBand.Magenta, "洋红", "#D25A9E")
    ];

    private static readonly string[] Channels = ["RGB", "R", "G", "B"];
    private static readonly WMColorRecipe[] FilmLooks =
    [
        .. WMFilmLooks.CreatePresets(),
        new() { Id = WMFilmLooks.ClassicChrome, FilmLookId = WMFilmLooks.ClassicChrome, Name = "经典正片 · 旧版" },
        new() { Id = WMFilmLooks.ClassicNeg, FilmLookId = WMFilmLooks.ClassicNeg, Name = "经典负片 · 旧版" }
    ];

    private readonly MobilePhotoBrowserStateStore galleryState;
    private readonly Button compare, histogramButton, cancelReference;
    private readonly MobileRgbHistogramView histogram = new() { IsVisible = false };
    private readonly Dictionary<string, string> savedRecipes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> thumbnailButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NativePreviewBitmapCache.Lease> referenceImages = new(StringComparer.Ordinal);
    private readonly List<MobileNumericField> fields = [];
    private ColorCurveEditor? curve;
    private CancellationTokenSource? referenceCancellation;
    private Task referenceOperation = Task.CompletedTask;
    private IPointer? comparePointer;
    private bool keyboardCompare, inGesture, previewChanged, showHistogram;
    private string? histogramUrl;
    private int historyFloor, lightIndex, colorIndex, channel;
    private WMHslBand band;
    private WMColorRecipe Draft => State.ColorGradeTool.Draft;
    public WMHslBand SelectedBand => band;
    public string SelectedCurveChannel => Channels[channel];

    public MobileColorStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, MobilePhotoBrowserStateStore galleryState,
        string cacheDir, MobileStudioLaunchContext context, CancellationToken launchCancellation = default)
        : this(services, gallery, preferences, galleryState, cacheDir, context, launchCancellation,
            MobileVisuals.Button("对比原图", MobileVisuals.Icon("circle-half", 20)))
    {
    }

    private MobileColorStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, MobilePhotoBrowserStateStore galleryState,
        string cacheDir, MobileStudioLaunchContext context, CancellationToken ct, Button compare)
        : base(services, gallery, preferences, context, "导出调色", showHistory: true, [compare])
    {
        this.compare = MobileMotion.ChromeButton(compare);
        this.galleryState = galleryState;
        SetHeading(context.Entries.Count == 1 ? "调色" : $"调色 · {context.Entries.Count}张");
        compare.Width = compare.Height = compare.MinHeight = 44;
        compare.CornerRadius = new(22);
        compare.HorizontalContentAlignment = HorizontalAlignment.Center;
        WireCompare();

        histogramButton = MobileMotion.SurfaceButton(IconButton("直方图", "chart-bar", () =>
        {
            showHistogram = !showHistogram;
            PresentHistogram();
            return Task.CompletedTask;
        }));
        histogramButton.Foreground = Brushes.White;
        histogramButton.Content = MobileVisuals.Icon("chart-bar", 18, Brushes.White);
        histogramButton.Width = histogramButton.Height = 40;
        histogramButton.CornerRadius = new(20);
        histogramButton.BorderBrush = MobileGalleryUi.PhotoGlassRim;
        histogramButton.BorderThickness = new(0.6);
        histogramButton.HorizontalAlignment = HorizontalAlignment.Right;
        histogramButton.VerticalAlignment = VerticalAlignment.Top;
        histogramButton.Margin = new(12);
        histogram.Margin = new(12, 62, 12, 12);
        histogram.HorizontalAlignment = HorizontalAlignment.Right;
        histogram.VerticalAlignment = VerticalAlignment.Top;
        cancelReference = ActionButton("取消参考图分析", () =>
        {
            referenceCancellation?.Cancel();
            return Controller.CancelActiveJobAsync();
        });
        cancelReference.HorizontalAlignment = HorizontalAlignment.Center;
        cancelReference.VerticalAlignment = VerticalAlignment.Top;
        cancelReference.Background = StudioTheme.ChromeSurface;
        cancelReference.IsVisible = false;
        Stage.Children.AddRange([histogramButton, histogram, cancelReference]);

        SetTabs(
            ("胶片/LUT", "film-strip", () => BuildPanel(FilmPanel)),
            ("光影", "sun", () => BuildPanel(() => AdjustmentPanel(Light, lightIndex, i => lightIndex = i))),
            ("色彩", "palette", () => BuildPanel(() => AdjustmentPanel(ColorAdjustments, colorIndex, i => colorIndex = i))),
            ("HSL", "swatches", () => BuildPanel(HslPanel)),
            ("曲线", "chart-line-up", () => BuildPanel(CurvePanel)),
            ("参考图", "image", () => BuildPanel(ReferencePanel)),
            ("预设", "grid-nine", () => BuildPanel(PresetPanel)));
        Start(cacheDir, "color", context, watermarkOnly: false, ct, WMWorkspaceMode.ColorGrade);
    }

    protected override async Task InitializeEditorAsync(CancellationToken ct)
    {
        Controller.SetApplyScope(WMApplyScope.Current);
        await Controller.SetAllMediaSelectionAsync(true, State.SessionGeneration, ct);
        foreach (var (id, entry) in Session!.EntryByMediaId)
            if (await galleryState.GetColorRecipe(entry, ct) is { } json) savedRecipes[id] = json;
        await Controller.RestoreGalleryColorAssignmentsAsync(savedRecipes, ct);
        foreach (var (id, json) in Controller.GetGalleryColorAssignments()) savedRecipes[id] = json;
        historyFloor = State.HistoryCursor;
        AttachPreview();
        if (State.Media.Count > 1) BuildFilmstrip();
    }

    private void BuildFilmstrip()
    {
        var rail = Row(6);
        foreach (var media in State.Media)
        {
            var image = new Border
            {
                CornerRadius = new(6),
                ClipToBounds = true,
                Child = new Image { Source = MediaThumbnail(media), Stretch = Stretch.UniformToFill }
            };
            var button = MobileMotion.SurfaceButton(MobileVisuals.Button($"调色 {media.DisplayName}", image));
            button.Height = button.MinHeight = 48;
            button.Width = 54;
            button.Padding = new(2);
            button.CornerRadius = new(8);
            button.Click += async (_, _) => await SelectPhotoAsync(media.Id);
            rail.Children.Add(button);
            thumbnailButtons.Add(media.Id, button);
        }

        var strip = new Grid { Height = 52, ColumnDefinitions = new("*,Auto"), Margin = new(12, 0), ColumnSpacing = 8 };
        strip.Children.Add(Horizontal(rail));
        var sync = ActionButton($"同步到全部 ({State.Media.Count})", SyncAllAsync);
        Grid.SetColumn(sync, 1);
        strip.Children.Add(sync);
        ShowFilmstrip(strip);
        PresentMediaState(State);
    }

    protected override void PresentMediaState(WMWorkspaceState state)
    {
        compare.IsEnabled = state.CurrentMediaId is not null;
        compare.Background = state.IsComparingOriginal ? MobileVisuals.PrimarySoft : Brushes.Transparent;
        foreach (var (id, button) in thumbnailButtons)
            button.Background = id == state.CurrentMediaId ? MobileVisuals.Primary : Brushes.Transparent;
        cancelReference.IsVisible = state.ColorGradeTool.ReferenceImportPending;
        PresentHistogram();
    }

    private void PresentHistogram()
    {
        histogram.IsVisible = showHistogram;
        histogramButton.Background = showHistogram ? MobileVisuals.Primary : MobileGalleryUi.PhotoGlass;
        if (!showHistogram || Preview?.DisplayedBitmap is not { } bitmap || State.HasTransientEdits
            || histogramUrl == Preview.DisplayedUrl) return;
        histogramUrl = Preview.DisplayedUrl;
        histogram.Present(MobileThumbnailAndMetadataService.ComputeHistogram(bitmap, Token));
    }

    private void WireCompare()
    {
        compare.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!Ready || comparePointer is not null || !e.GetCurrentPoint(compare).Properties.IsLeftButtonPressed) return;
            comparePointer = e.Pointer;
            e.Pointer.Capture(compare);
            Preview.StartStudioCompare(delayed: false);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        compare.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (comparePointer != e.Pointer) return;
            FinishCompare();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        compare.PointerCaptureLost += (_, _) => FinishCompare();
        compare.LostFocus += (_, _) => FinishCompare();
        compare.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!Ready || e.Key is not (Key.Space or Key.Enter)) return;
            if (!keyboardCompare) Preview.StartStudioCompare(delayed: false);
            keyboardCompare = true;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        compare.AddHandler(KeyUpEvent, (_, e) =>
        {
            if (!keyboardCompare || e.Key is not (Key.Space or Key.Enter)) return;
            FinishCompare();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    private void FinishCompare()
    {
        var owner = comparePointer;
        comparePointer = null;
        keyboardCompare = false;
        Preview?.CancelPress();
        if (owner?.Captured == compare) owner.Capture(null);
    }

    private Control BuildPanel(Func<Control> content)
    {
        DisposePanelControls();
        return content();
    }

    private void DisposePanelControls()
    {
        foreach (var field in fields) field.Dispose();
        fields.Clear();
        curve?.Dispose();
        curve = null;
    }

    private Button Chip(string label, bool selected, Func<Task> change)
    {
        var button = ActionButton(label, change, height: 36);
        button.CornerRadius = new(18);
        if (selected)
        {
            button.Background = MobileVisuals.PrimarySoft;
            if (button.Content is TextBlock tb) tb.Foreground = MobileVisuals.Primary;
        }
        else
        {
            MobileVisuals.BindToken(button, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
        }
        return button;
    }

    private Control AdjustmentPanel(Adjustment[] options, int selected, Action<int> select)
    {
        var chips = Row(6, options.Select((spec, index) => Chip(spec.Label, index == selected, () =>
        {
            CloseInputs();
            select(index);
            RefreshPanel();
            return Task.CompletedTask;
        })).ToArray());
        var current = options[selected];
        return PanelContent(Horizontal(chips), Field(current.Label, current.Read(Draft.Grade),
            -current.Limit, current.Limit, current.Step, current.Unit, 0,
            (recipe, value) => current.Write(recipe.Grade, value), showLabel: false));
    }

    private Control HslPanel()
    {
        var choices = Row(4);
        foreach (var (color, name, tint) in Bands)
        {
            var adjustment = Draft.Grade.Hsl[color];
            var dot = new Border { Width = 23, Height = 23, CornerRadius = new(12), Background = StudioTheme.Brush(tint),
                BorderThickness = new(2), BorderBrush = color == band ? Brushes.White : Brushes.Transparent };
            if (adjustment.Hue != 0 || adjustment.Saturation != 0 || adjustment.Luminance != 0)
                dot.Child = new Border { Width = 5, Height = 5, CornerRadius = new(3), Background = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var button = MobileMotion.SurfaceButton(MobileVisuals.Button($"{name} HSL", dot));
            button.Background = color == band ? StudioTheme.Accent : StudioTheme.InputSurface;
            button.Width = button.Height = 44;
            button.CornerRadius = new(22);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Click += (_, _) => SelectBand(color);
            choices.Children.Add(button);
        }
        var selected = band;
        var current = Draft.Grade.Hsl[selected];
        return PanelContent(Horizontal(choices),
            Field("色相", current.Hue, -100, 100, 1, "", 0, (r, v) => r.Grade.Hsl[selected].Hue = v, compact: true),
            Field("饱和度", current.Saturation, -100, 100, 1, "", 0, (r, v) => r.Grade.Hsl[selected].Saturation = v, compact: true),
            Field("明度", current.Luminance, -100, 100, 1, "", 0, (r, v) => r.Grade.Hsl[selected].Luminance = v, compact: true));
    }

    public void SelectBand(WMHslBand next)
    {
        if (!Ready || !CloseInputs()) return;
        band = next;
        Services.Haptic?.Perform();
        RefreshPanel();
    }

    private Control CurvePanel()
    {
        var chips = Row(6, Channels.Select((key, index) => Chip(index == 0 ? "主" : key, channel == index, () =>
        {
            SelectCurveChannel(index);
            return Task.CompletedTask;
        })).ToArray());
        chips.Children.Add(ActionButton("重置当前通道", ResetCurveAsync));
        curve = new ColorCurveEditor { MobileStyle = true, Height = 160 };
        curve.SetPoints(GetCurve(Draft.Grade), SelectedCurveChannel);
        curve.MobileGestureStarted += BeginContinuous;
        curve.MobileGestureEnded += cancelled => { if (cancelled) CancelContinuous(); else EndContinuous(); };
        curve.PointsChanged += points =>
        {
            if (!Ready || IsBusy) return;
            if (inGesture) UpdateContinuous(r => SetCurve(r.Grade, points));
            else _ = CommitChangeAsync(r => SetCurve(r.Grade, points), refresh: false);
        };
        return PanelContent(Horizontal(chips), curve);
    }

    public void SelectCurveChannel(int index)
    {
        if (!Ready || index < 0 || index >= Channels.Length || !CloseInputs()) return;
        channel = index;
        RefreshPanel();
    }

    public Task ResetCurveAsync() => CommitChangeAsync(r => SetCurve(r.Grade, WMCurvePoint.Identity()));
    private IReadOnlyList<WMCurvePoint> GetCurve(WMColorGradeSettings grade) => channel switch
    {
        1 => grade.RedCurve, 2 => grade.GreenCurve, 3 => grade.BlueCurve, _ => grade.MasterCurve
    };

    private void SetCurve(WMColorGradeSettings grade, IReadOnlyList<WMCurvePoint> points)
    {
        var next = WMCurvePoint.Normalize(points);
        switch (channel)
        {
            case 1: grade.RedCurve = next; break;
            case 2: grade.GreenCurve = next; break;
            case 3: grade.BlueCurve = next; break;
            default: grade.MasterCurve = next; break;
        }
    }

    private Control FilmPanel()
    {
        var row = Row(8, FilmCard("无", null, null));
        foreach (var look in FilmLooks)
            row.Children.Add(FilmCard(look.Name, look.FilmLookId, WMFilmLooks.GetPresetAbbreviation(look.FilmLookId)));
        foreach (var look in DraftPresets.Where(IsCube))
            row.Children.Add(FilmCard(look.Name, look.FilmLookId, "LUT"));
        row.Children.Add(ActionButton("导入 .cube", ImportCubeAsync, icon: "plus", height: 76));
        return PanelContent(Horizontal(row));
    }

    private Button FilmCard(string label, string? id, string? abbreviation)
    {
        var selected = Draft.FilmLookId == id;
        var button = ActionButton(label, () => SelectFilmAsync(id), height: 74);
        button.Width = 96;
        button.Padding = new(8, 6);
        button.CornerRadius = new(12);
        button.BorderThickness = new(selected ? 1.75 : 0);
        button.BorderBrush = selected ? MobileVisuals.Primary : Brushes.Transparent;
        if (selected) button.Background = MobileVisuals.PrimarySoft;
        else MobileVisuals.BindToken(button, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
        var title = MobileVisuals.Text(label, 11, selected ? MobileVisuals.Primary : CurrentInk, selected ? FontWeight.SemiBold : FontWeight.Normal);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var badge = MobileVisuals.Text(abbreviation ?? (id is null ? "—" : "35"), 18, MobileVisuals.Primary, FontWeight.Bold);
        badge.FontFamily = StudioTheme.MonoFont;
        badge.HorizontalAlignment = HorizontalAlignment.Center;
        button.Content = Column(badge, title);
        return button;
    }

    public Task SelectFilmAsync(string? filmId) => CommitChangeAsync(r => r.FilmLookId = filmId);
    private IReadOnlyList<WMColorRecipe> DraftPresets => State.ColorGradeTool.Presets;
    private static bool IsCube(WMColorRecipe recipe) =>
        recipe.Id == recipe.FilmLookId && recipe.Id.StartsWith("cube-v1-", StringComparison.Ordinal);

    private Task ImportCubeAsync() => Run(async () =>
    {
        var path = await PickFileAsync("导入 .cube", ["*.cube"]);
        if (path is null) return;
        var previous = CopyDraft();
        await using var file = File.OpenRead(path);
        await Controller.ImportCubePresetAsync(Path.GetFileName(path), file, Token);
        if (State.TransientEditMode != WMWorkspaceMode.ColorGrade) return;
        previous.FilmLookId = Draft.FilmLookId;
        await Controller.UpdateColorDraftAsync(previous, Token);
        await CommitDraftAsync(WMApplyScope.Current);
        RefreshPanel();
    }, exclusive: true);

    private Control ReferencePanel()
    {
        var choose = ActionButton("选择参考图", PickReferenceAsync, icon: "image");
        if (Draft.ReferenceProfile is not { } reference) return PanelContent(choose);
        var source = ReferenceImage(reference);
        var image = new Image { Width = 48, Height = 44, Source = source, Stretch = Stretch.UniformToFill,
            IsVisible = source is not null };
        var heading = Row(6, image, MobileVisuals.Text(reference.SourceName, 12, CurrentInk));
        return PanelContent(heading,
            Field("迁移强度", Draft.ReferenceMapping.Strength, 0, 100, 1, "%", 55,
                (r, v) => { r.ReferenceMapping.Strength = v; r.ReferenceMapping.IsConfigured = true; }),
            Toggle("保留亮度", Draft.ReferenceMapping.PreserveLuminance, value =>
                CommitChangeAsync(r => { r.ReferenceMapping.PreserveLuminance = value; r.ReferenceMapping.IsConfigured = true; })),
            Horizontal(Row(4, choose, ActionButton("清除参考图", ClearReferenceAsync))));
    }

    private IImage? ReferenceImage(WMColorReferenceProfile reference)
    {
        if (referenceImages.TryGetValue(reference.SourceHash, out var image)) return image.Bitmap;
        if (PresetManager.GetReferenceThumbnailPath(Draft) is not { } path || !File.Exists(path)) return null;
        if (Bitmaps.AcquirePhotoThumbnail(path, () => File.OpenRead(path), 144) is not { } lease) return null;
        referenceImages.Add(reference.SourceHash, lease);
        return lease.Bitmap;
    }

    private Task PickReferenceAsync() => StartReferenceOperation(async () =>
    {
        var sources = await PickGallerySourcesAsync("选择参考图", multiple: false);
        await using var selection = new WMNativePhotoSelection(sources);
        if (selection.Sources.FirstOrDefault() is { } source) await ImportReferenceCoreAsync(source);
    });

    public Task ImportReferenceAsync(IWMPhotoImportSource source)
    {
        if (!Ready || IsBusy) return source.DisposeAsync().AsTask();
        return StartReferenceOperation(async () =>
        {
            await using var selection = new WMNativePhotoSelection([source]);
            await ImportReferenceCoreAsync(selection.Sources[0]);
        });
    }

    private Task StartReferenceOperation(Func<Task> action) => referenceOperation = Run(action, exclusive: true);

    private async Task ImportReferenceCoreAsync(IWMPhotoImportSource source)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        referenceCancellation = cancellation;
        try
        {
            var edited = CopyDraft();
            await Controller.ImportColorReferenceDraftAsync(source, cancellation.Token);
            // Once the controller has published a reference, commit its complete recipe.
            var imported = Draft;
            edited.ReferenceProfile = imported.ReferenceProfile;
            edited.ReferenceMapping = imported.ReferenceMapping;
            edited.ReferenceThumbnailFileName = imported.ReferenceThumbnailFileName;
            if (imported.ReferenceProfile is { } profile && State.ColorGradeTool.Reference.PreviewUrl is { } url &&
                !referenceImages.ContainsKey(profile.SourceHash) &&
                Bitmaps.AcquirePhotoThumbnail(url, () => Session!.Host.Surfaces.OpenRead(url), 144) is { } lease)
                referenceImages.Add(profile.SourceHash, lease);
            await Controller.UpdateColorDraftAsync(edited, Token);
            await CommitDraftAsync(WMApplyScope.Current);
            RefreshPanel();
        }
        finally { referenceCancellation = null; }
    }

    private Task ClearReferenceAsync() => Run(async () =>
    {
        await Controller.ClearColorReferenceAsync(Token);
        RefreshPanel();
    }, exclusive: true);

    private Control PresetPanel()
    {
        var presets = DraftPresets.Where(value => !WMFilmLooks.IsBuiltInPreset(value.Id) && !IsCube(value)).ToArray();
        var options = presets.Select(value => new PresetOption(value)).ToArray();
        var select = Select("用户预设", options, options.FirstOrDefault(value => value.Recipe.Id == Draft.Id));
        select.PlaceholderText = presets.Length == 0 ? "暂无用户预设" : "选择用户预设";
        select.SelectionChanged += async (_, _) =>
        {
            if (select.SelectedItem is PresetOption option) await ApplyPresetAsync(option.Recipe.Id);
        };
        var delete = ActionButton("删除预设", () => Run(async () =>
        {
            if (select.SelectedItem is not PresetOption selected) return;
            if (!await Gallery.Dialogs.ConfirmAsync("删除预设", $"删除“{selected.Recipe.Name}”？", "删除", Token)) return;
            await Controller.DeleteColorPresetAsync(selected.Recipe.Id, Token);
            RefreshPanel();
        }, exclusive: true));
        delete.IsEnabled = select.SelectedItem is PresetOption;
        return PanelContent(select, Horizontal(Row(6,
                ActionButton("保存当前为预设", SavePresetAsync), delete)),
            Horizontal(Row(6, ActionButton("复位全部参数", ResetAsync),
                ActionButton("保存配方到图库", SaveRecipesAsync, primary: true))));
    }

    private sealed record PresetOption(WMColorRecipe Recipe)
    {
        public override string ToString() => Recipe.Name;
    }

    private Task SavePresetAsync() => Run(async () =>
    {
        var name = await ReadTemplateNameAsync("保存当前为预设", "", "预设名称");
        if (name is null) return;
        await Controller.SaveColorPresetAsync(name, Token);
        RefreshPanel();
        Gallery.ShowToast("调色预设已保存");
    }, exclusive: true);

    private Task ApplyPresetAsync(string id) => Run(async () =>
    {
        await Controller.ApplyColorPresetAsync(id, Token);
        RefreshPanel();
    }, exclusive: true);

    private Task ResetAsync() => Run(async () =>
    {
        if (Draft.ReferenceProfile is not null) await Controller.ClearColorReferenceDraftAsync(Token);
        await Controller.UpdateColorDraftAsync(new WMColorRecipe { Name = "工作台调整" }, Token);
        await CommitDraftAsync(WMApplyScope.Current);
        RefreshPanel();
    }, exclusive: true);

    private MobileNumericField Field(string label, double value, double min, double max, double step, string unit,
        double reset, Action<WMColorRecipe, float> change, bool showLabel = true, bool compact = false)
    {
        var field = new MobileNumericField(Services.Haptic, Services.Back, reset, inlineTrackLabel: compact)
        {
            Label = label, Value = 0, Minimum = min, Maximum = max, Step = step, Unit = unit, ShowLabel = showLabel
        };
        field.Value = value;
        field.InteractionStarted += BeginContinuous;
        field.ValueChanged += value => UpdateContinuous(r => change(r, (float)value));
        field.InteractionEnded += EndContinuous;
        field.InteractionCancelled += CancelContinuous;
        fields.Add(field);
        return field;
    }

    private WMColorRecipe CopyDraft() => WMColorRecipeSnapshot.Copy(Draft)!;

    private void BeginContinuous()
    {
        if (!Ready || IsBusy || inGesture) return;
        inGesture = true;
        previewChanged = false;
    }

    private void UpdateContinuous(Action<WMColorRecipe> change)
    {
        if (!Ready || !inGesture || IsBusy) return;
        var recipe = CopyDraft();
        change(recipe);
        recipe.UserAdjustments = recipe.Grade;
        try
        {
            _ = Controller.UpdateColorDraftAsync(recipe, Token);
            previewChanged = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Gallery.ShowToast(ex.Message, true); }
    }

    private void EndContinuous()
    {
        if (!inGesture) return;
        inGesture = false;
        if (!previewChanged || Disposing) return;
        _ = Run(async () =>
        {
            await CommitDraftAsync(WMApplyScope.Current);
            if (ActiveTab == 3) RefreshPanel();
        }, exclusive: true);
    }

    private void CancelContinuous()
    {
        inGesture = false;
        if (!previewChanged || Disposing) return;
        _ = Run(async () =>
        {
            await Controller.DiscardTransientEditsAsync(Token);
            RefreshPanel();
        }, exclusive: true);
    }

    private Task CommitChangeAsync(Action<WMColorRecipe> change, bool refresh = true) => Run(async () =>
    {
        FinishCompare();
        var recipe = CopyDraft();
        change(recipe);
        recipe.UserAdjustments = recipe.Grade;
        await Controller.UpdateColorDraftAsync(recipe, Token);
        await CommitDraftAsync(WMApplyScope.Current);
        if (refresh) RefreshPanel();
    }, exclusive: true);

    private Task CommitDraftAsync(WMApplyScope scope) => Controller.CommitColorDraftAsync(scope, Token);

    protected override bool CommitFeatureInputs()
    {
        FinishCompare();
        foreach (var field in fields.ToArray()) field.FinishInput();
        curve?.FinishMobileGesture();
        return !inGesture;
    }

    protected override bool CanMoveHistory(bool forward) => Session is not null &&
        (forward ? State.CanRedo : State.HistoryCursor > historyFloor);

    protected override Task MoveHistoryAsync(bool forward) => MoveColorHistoryAsync(forward);
    public Task MoveColorHistoryAsync(bool forward) => Run(async () =>
    {
        if (!CanMoveHistory(forward)) return;
        FinishCompare();
        await Controller.SetHistoryCursorAsync(State.HistoryCursor + (forward ? 1 : -1), Token);
        RefreshPanel();
        Services.Haptic?.Perform();
    }, exclusive: true);

    public Task SelectPhotoAsync(string id) => Run(async () =>
    {
        FinishCompare();
        await Controller.SelectMediaAsync(id, Token);
        RefreshPanel();
    }, exclusive: true);

    public Task SyncAllAsync() => Run(async () =>
    {
        if (State.Media.Count < 2) return;
        await Controller.SetAllMediaSelectionAsync(true, State.SessionGeneration, Token);
        await CommitDraftAsync(WMApplyScope.Selected);
        Gallery.ShowToast($"配方已同步到 {State.Media.Count} 张照片");
    }, exclusive: true);

    private IEnumerable<(string Id, string? Recipe)> ChangedRecipes()
    {
        var current = Controller.GetGalleryColorAssignments();
        foreach (var id in Session!.EntryByMediaId.Keys)
        {
            var value = current.GetValueOrDefault(id);
            if (savedRecipes.GetValueOrDefault(id) != value) yield return (id, value);
        }
    }

    public Task SaveRecipesAsync() => Run(async () =>
    {
        await PersistRecipesAsync();
        Gallery.ShowToast("调色配方已保存到图库");
    }, exclusive: true);

    private async Task PersistRecipesAsync()
    {
        foreach (var (id, json) in ChangedRecipes().ToArray())
        {
            await galleryState.SaveColorRecipeAsync(Session!.EntryByMediaId[id], json, Token);
            if (json is null) savedRecipes.Remove(id); else savedRecipes[id] = json;
        }
    }

    protected override async Task<bool> ConfirmLeaveAsync()
    {
        CommitFeatureInputs();
        if (referenceCancellation is not null)
        {
            if (!await Gallery.Dialogs.ConfirmAsync("取消参考图分析？", "返回图库将停止当前分析。", "取消分析并返回", Token)) return false;
            referenceCancellation?.Cancel();
            await referenceOperation;
        }
        await WaitForWorkAsync();
        if (!Ready || !ChangedRecipes().Any()) return true;
        if (!await Gallery.Dialogs.ConfirmAsync("保存配方到图库？", "将当前工坊中的调色配方保存到对应照片。", "保存配方到图库",
                Token, cancelText: "不保存", preferConfirm: true)) return true;
        try { await PersistRecipesAsync(); return true; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Gallery.ShowToast(ex.Message, true);
            return false;
        }
    }

    protected override Task<IMobileExportAdapter?> PrepareExportAsync() => Task.FromResult<IMobileExportAdapter?>(
        new ColorGradeMobileExportAdapter(Session!.Host, Services.ExportSink, Preferences, thumbnail: MediaThumbnail));

    protected override void ReleaseFeatureControls()
    {
        FinishCompare();
        referenceCancellation?.Cancel();
        DisposePanelControls();
        foreach (var image in referenceImages.Values) image.Dispose();
        referenceImages.Clear();
        base.ReleaseFeatureControls();
    }
}
