using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

public sealed class MobileColorStudioPage : MobileMediaStudioPage
{
    private sealed record Adjustment(string Label, string Icon, Func<WMColorGradeSettings, float> Read,
        Action<WMColorGradeSettings, float> Write, double Limit = 100, double Step = 1, string Unit = "",
        IBrush? RailGradient = null);

    private static readonly IBrush TempGradient = DesktopColorSlider.HorizontalGradient(
        (0, "#3B82F6"), (0.46, "#CBD5E1"), (0.54, "#CBD5E1"), (1, "#F59E0B"));
    private static readonly IBrush TintGradient = DesktopColorSlider.HorizontalGradient(
        (0, "#22C55E"), (0.46, "#CBD5E1"), (0.54, "#CBD5E1"), (1, "#EC4899"));
    private static readonly IBrush SaturationGradient = DesktopColorSlider.HorizontalGradient(
        (0, "#94A3B8"), (0.55, "#818CF8"), (1, "#EC4899"));
    private static readonly IBrush HueGradient = DesktopColorSlider.HorizontalGradient(
        (0, "#EF4444"), (0.17, "#F59E0B"), (0.33, "#22C55E"), (0.5, "#06B6D4"),
        (0.67, "#3B82F6"), (0.83, "#8B5CF6"), (1, "#EC4899"));

    private static readonly Adjustment[] Light =
    [
        new("曝光", "sun", g => g.Exposure, (g, v) => g.Exposure = v, 5, .05, "EV"),
        new("对比", "circle-half", g => g.Contrast, (g, v) => g.Contrast = v),
        new("高光", "sun-dim", g => g.Highlights, (g, v) => g.Highlights = v),
        new("阴影", "moon", g => g.Shadows, (g, v) => g.Shadows = v),
        new("白色", "circle", g => g.Whites, (g, v) => g.Whites = v),
        new("黑色", "diamond", g => g.Blacks, (g, v) => g.Blacks = v)
    ];

    private static readonly Adjustment[] ColorAdjustments =
    [
        new("色温", "thermometer", g => g.Temperature, (g, v) => g.Temperature = v, RailGradient: TempGradient),
        new("色调", "drop-half", g => g.Tint, (g, v) => g.Tint = v, RailGradient: TintGradient),
        new("自然饱和", "swatches", g => g.Vibrance, (g, v) => g.Vibrance = v, RailGradient: SaturationGradient),
        new("饱和度", "palette", g => g.Saturation, (g, v) => g.Saturation = v, RailGradient: SaturationGradient)
    ];

    private static readonly (WMHslBand Band, string Name, string Tint)[] Bands =
    [
        (WMHslBand.Red, "红", "#EF4444"), (WMHslBand.Orange, "橙", "#F97316"),
        (WMHslBand.Yellow, "黄", "#EAB308"), (WMHslBand.Green, "绿", "#22C55E"),
        (WMHslBand.Aqua, "青", "#06B6D4"), (WMHslBand.Blue, "蓝", "#3B82F6"),
        (WMHslBand.Purple, "紫", "#8B5CF6"), (WMHslBand.Magenta, "品红", "#EC4899")
    ];

    private static readonly string[] Channels = ["RGB", "R", "G", "B"];
    private static readonly WMColorRecipe[] BuiltInFilmLooks = WMFilmLooks.CreatePresets();
    private static readonly WMColorRecipe[] LegacyFilmLooks =
    [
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
    private readonly List<MobileNumericField>[] colorTabFields = Enumerable.Range(0, 8).Select(_ => new List<MobileNumericField>()).ToArray();
    private readonly Action?[] colorTabPresenters = new Action?[8];
    private readonly bool[] colorTabDirty = new bool[8];
    private readonly List<(WMHslBand Band, string Tint, Border Dot, Border OuterRing, Border ModDot)> hslDotVisuals = [];
    private Button? hslResetBtn;
    private MobileNumericField? hslHueField, hslSatField, hslLumField;
    private readonly List<(int Index, Border Pill, TextBlock Label)> curveSegVisuals = [];
    private Button? curveSCurveBtn;
    private Border? curveSCurvePill;
    private TextBlock? curveSCurveText;
    private bool syncingColorFields;
    private int currentBuildTab = -1;
    private ColorCurveEditor? curve;
    private PhotoHistogramData? latestHistogram;
    private CancellationTokenSource? referenceCancellation;
    private Task referenceOperation = Task.CompletedTask;
    private IPointer? comparePointer;
    private bool keyboardCompare, inGesture, previewChanged, showHistogram, hasGpuHistogram;
    private string? histogramUrl;
    private int historyFloor, channel;
    private WMHslBand band;
    private WMColorRecipe Draft => State.ColorGradeTool.Draft;
    public WMHslBand SelectedBand => band;
    public string SelectedCurveChannel => Channels[channel];

    public MobileColorStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, MobilePhotoBrowserStateStore galleryState,
        string cacheDir, MobileStudioLaunchContext context, CancellationToken launchCancellation = default)
        : this(services, gallery, preferences, galleryState, cacheDir, context, launchCancellation,
            CreateCompareButton(), CreateHistogramButton())
    {
    }

    private static Button CreateCompareButton() =>
        MobileGalleryUi.FloatingCircleButton("对比原图", "circle-half", () => { }, circleSize: 34, iconSize: 17);

    private static Button CreateHistogramButton() =>
        MobileGalleryUi.FloatingCircleButton("直方图", "chart-bar", () => { }, circleSize: 34, iconSize: 17);

    private MobileColorStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, MobilePhotoBrowserStateStore galleryState,
        string cacheDir, MobileStudioLaunchContext context, CancellationToken ct, Button compare, Button histogramButton)
        : base(services, gallery, preferences, context, "导出调色", showHistory: true, [compare, histogramButton])
    {
        this.compare = compare;
        this.histogramButton = histogramButton;
        this.galleryState = galleryState;
        SetHeading(context.Entries.Count == 1 ? "" : $"{context.Entries.Count}张");
        WireCompare();
        histogramButton.Click += (_, _) =>
        {
            showHistogram = !showHistogram;
            PresentHistogram();
        };

        histogram.Margin = new(0, 14, 20, 0);
        histogram.HorizontalAlignment = HorizontalAlignment.Right;
        histogram.VerticalAlignment = VerticalAlignment.Top;
        cancelReference = ActionButton("取消参考图分析", () =>
        {
            referenceCancellation?.Cancel();
            return Controller.CancelActiveJobAsync();
        });
        cancelReference.HorizontalAlignment = HorizontalAlignment.Center;
        cancelReference.VerticalAlignment = VerticalAlignment.Top;
        MobileVisuals.BindToken(cancelReference, TemplatedControl.BackgroundProperty, "MobileFloatingPillBrush");
        cancelReference.IsVisible = false;
        Stage.Children.AddRange([histogram, cancelReference]);

        SetTabs(
            ("配置", "aperture", () => BuildPanel(0, CameraProfilePanel)),
            ("胶片/LUT", "film-strip", () => BuildPanel(1, FilmPanel)),
            ("光影", "sun", () => BuildPanel(2, () => AdjustmentPanel(2, "光影调节", Light, ResetLightAsync))),
            ("色彩", "palette", () => BuildPanel(3, () => AdjustmentPanel(3, "色彩调节", ColorAdjustments, ResetColorAsync))),
            ("HSL", "swatches", () => BuildPanel(4, HslPanel)),
            ("曲线", "chart-line-up", () => BuildPanel(5, CurvePanel)),
            ("参考图", "image", () => BuildPanel(6, ReferencePanel)),
            ("预设", "grid-nine", () => BuildPanel(7, PresetPanel)));
        if (context.Entries.Count > 1) ReserveFilmstrip(52);
        Start(cacheDir, "color", context, watermarkOnly: false, ct, WMWorkspaceMode.ColorGrade);
    }

    // Adapt compact panel height per tab so sparse tabs stay snug while Curve gets generous height.
    // Tab 0 (initial tab) uses a consistent height before and after Ready so Stage never jumps on load.
    protected override bool AdaptiveCompactPanelHeight => true;

    protected override double InitialCompactPanelHeight(double viewportHeight, double filmstripHeight) => 152;

    protected override double PreferredCompactPanelHeight(double viewportHeight, double filmstripHeight) =>
        ActiveTab == 0
            ? 152
            : ActiveTab == 5
                ? Math.Clamp(viewportHeight * 0.30 - filmstripHeight * 0.35, 198, 232)
                : double.NaN;

    protected override double MaxCompactPanelHeight(double viewportHeight, double filmstripHeight) =>
        Math.Clamp(viewportHeight * 0.42 - filmstripHeight * 0.4, 224, 300);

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
        Preview.GpuHistogramUpdated += OnGpuHistogramUpdated;
        if (State.Media.Count > 1) BuildFilmstrip();
        UpdateTabIndicators();
    }

    private void OnGpuHistogramUpdated(PhotoHistogramData? data)
    {
        if (Disposing || data is null) return;
        hasGpuHistogram = true;
        latestHistogram = data;
        curve?.SetHistogram(data);
        if (showHistogram)
            histogram.Present(ToMobileHistogram(data));
    }

    private static MobileRgbHistogram ToMobileHistogram(PhotoHistogramData data)
    {
        var len = data.Red.Length;
        var r = new float[len];
        var g = new float[len];
        var b = new float[len];
        var l = new float[len];
        var peak = Math.Max(1f, data.Peak);
        var lPeak = Math.Max(1f, data.LuminancePeak);
        for (var i = 0; i < len; i++)
        {
            r[i] = MathF.Sqrt(data.Red[i] / peak);
            g[i] = MathF.Sqrt(data.Green[i] / peak);
            b[i] = MathF.Sqrt(data.Blue[i] / peak);
            l[i] = MathF.Sqrt(data.Luminance[i] / lPeak);
        }
        return new(r, g, b, l);
    }

    private void BuildFilmstrip()
    {
        var rail = Row(6);
        foreach (var media in State.Media)
        {
            var image = new Border
            {
                CornerRadius = new(9),
                ClipToBounds = true,
                Child = new Image { Source = MediaThumbnail(media), Stretch = Stretch.UniformToFill }
            };
            var button = MobileMotion.CapsuleButton(MobileVisuals.Button($"调色 {media.DisplayName}", image));
            button.Height = button.MinHeight = 48;
            button.Width = 54;
            button.Padding = new(2);
            button.CornerRadius = new(11);
            button.BorderThickness = new(0);
            button.ClipToBounds = false;
            button.Click += async (_, _) => await SelectPhotoAsync(media.Id);
            rail.Children.Add(button);
            thumbnailButtons.Add(media.Id, button);
        }

        var strip = new Grid { Height = 52, ColumnDefinitions = new("*,Auto"), Margin = new(12, 0), ColumnSpacing = 8 };
        strip.Children.Add(Horizontal(rail));
        var sync = ActionButton($"同步到全部 ({State.Media.Count})", SyncAllAsync, height: 36);
        MobileVisuals.BindToken(sync, TemplatedControl.BackgroundProperty, "MobileToolTileBrush");
        Grid.SetColumn(sync, 1);
        strip.Children.Add(sync);
        ShowFilmstrip(strip);
        PresentMediaState(State);
    }

    private static void StyleTopToggleCircle(Button button, bool active) =>
        MobileGalleryUi.SetFloatingCircleActive(button, active);

    protected override void PresentMediaState(WMWorkspaceState state)
    {
        compare.IsEnabled = state.CurrentMediaId is not null;
        StyleTopToggleCircle(compare, state.IsComparingOriginal);
        foreach (var (id, button) in thumbnailButtons)
            if (button.Content is Border thumb)
                thumb.BoxShadow = id == state.CurrentMediaId ? MobileGalleryUi.SelectedCardGlow : MobileGalleryUi.LiquidGlassShadow;
        cancelReference.IsVisible = state.ColorGradeTool.ReferenceImportPending;
        UpdateTabIndicators();
        PresentHistogram();
    }

    private void UpdateTabIndicators()
    {
        if (!Ready || Session is null) return;
        var g = Draft.Grade;
        var hasProfile = Controller.IsCurrentMediaRaw()
            && !string.IsNullOrWhiteSpace(Draft.CameraProfileId)
            && Draft.CameraProfileId != WMCameraProfiles.DefaultRawProfileId;
        var hasFilm = !string.IsNullOrWhiteSpace(Draft.FilmLookId);
        var hasLight = Math.Abs(g.Exposure) > .01f || Math.Abs(g.Contrast) > .4f
            || Math.Abs(g.Highlights) > .4f || Math.Abs(g.Shadows) > .4f
            || Math.Abs(g.Whites) > .4f || Math.Abs(g.Blacks) > .4f;
        var hasColor = Math.Abs(g.Temperature) > .4f || Math.Abs(g.Tint) > .4f
            || Math.Abs(g.Vibrance) > .4f || Math.Abs(g.Saturation) > .4f;
        var hasHsl = g.Hsl.Values.Any(v => Math.Abs(v.Hue) > .4f || Math.Abs(v.Saturation) > .4f || Math.Abs(v.Luminance) > .4f);
        var hasCurve = IsCurveModified(g.MasterCurve) || IsCurveModified(g.RedCurve)
            || IsCurveModified(g.GreenCurve) || IsCurveModified(g.BlueCurve);
        var hasRef = Draft.ReferenceProfile is not null && Draft.ReferenceMapping.Enabled;

        SetTabModified(0, hasProfile);
        SetTabModified(1, hasFilm);
        SetTabModified(2, hasLight);
        SetTabModified(3, hasColor);
        SetTabModified(4, hasHsl);
        SetTabModified(5, hasCurve);
        SetTabModified(6, hasRef);
    }

    private static bool IsCurveModified(IReadOnlyList<WMCurvePoint> pts) =>
        pts.Any(p => Math.Abs(p.X - p.Y) > 0.008f);

    private void PresentHistogram()
    {
        histogram.IsVisible = showHistogram;
        StyleTopToggleCircle(histogramButton, showHistogram);
        if (Preview?.DisplayedBitmap is not { } bitmap || State.HasTransientEdits) return;
        if (hasGpuHistogram && latestHistogram is not null)
        {
            curve?.SetHistogram(latestHistogram);
            if (showHistogram) histogram.Present(ToMobileHistogram(latestHistogram));
            return;
        }
        if (histogramUrl == Preview.DisplayedUrl && latestHistogram is not null)
        {
            if (showHistogram) histogram.Present(ToMobileHistogram(latestHistogram));
            return;
        }
        histogramUrl = Preview.DisplayedUrl;
        if (!showHistogram && curve is null) return;
        latestHistogram = PhotoHistogramData.FromBitmap(bitmap);
        curve?.SetHistogram(latestHistogram);
        if (showHistogram && latestHistogram is not null)
            histogram.Present(ToMobileHistogram(latestHistogram));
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

    private Control BuildPanel(int index, Func<Control> content)
    {
        DisposeTabControls(index);
        colorTabPresenters[index] = null;
        colorTabDirty[index] = false;
        currentBuildTab = index;
        try { return content(); }
        finally { currentBuildTab = -1; }
    }

    private void DisposeTabControls(int index)
    {
        if (index < 0 || index >= colorTabFields.Length) return;
        foreach (var field in colorTabFields[index])
        {
            fields.Remove(field);
            field.Dispose();
        }
        colorTabFields[index].Clear();
        if (index == 4)
        {
            hslDotVisuals.Clear();
            hslResetBtn = null;
            hslHueField = hslSatField = hslLumField = null;
        }
        else if (index == 5)
        {
            curveSegVisuals.Clear();
            curveSCurveBtn = null;
            curveSCurvePill = null;
            curveSCurveText = null;
            curve?.Dispose();
            curve = null;
        }
        colorTabPresenters[index] = null;
    }

    private void DisposePanelControls()
    {
        for (var i = 0; i < colorTabFields.Length; i++) DisposeTabControls(i);
        foreach (var field in fields) field.Dispose();
        fields.Clear();
        curve?.Dispose();
        curve = null;
    }

    protected override void OnTabActivated(int index)
    {
        if (index >= 0 && index < colorTabDirty.Length && colorTabDirty[index])
            RefreshColorTab(index);
    }

    private void RefreshColorTab(int index, bool structural = false)
    {
        if (index < 0 || index >= colorTabDirty.Length) return;
        colorTabDirty[index] = false;
        if (!structural && colorTabPresenters[index] is { } presenter)
        {
            presenter();
            return;
        }
        InvalidateTab(index, refreshIfActive: ActiveTab == index);
    }

    private void RefreshActiveColorTabAndMarkOthers(bool structuralActive = false)
    {
        for (var i = 0; i < colorTabDirty.Length; i++)
            colorTabDirty[i] = i != ActiveTab;
        RefreshColorTab(ActiveTab, structural: structuralActive);
    }

    private Control AdjustmentPanel(int tabIndex, string headingLabel, Adjustment[] options, Func<Task> resetGroup)
    {
        var header = new Grid { ColumnDefinitions = new("*,Auto"), Margin = new(0, 0, 0, 8), ClipToBounds = false };
        var title = MobileVisuals.Text(headingLabel, 12.5, CurrentSecondaryInk, FontWeight.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(title);

        var resetBtn = FlatResetButton("重置", "重置", resetGroup);
        Grid.SetColumn(resetBtn, 1);
        header.Children.Add(resetBtn);

        var pairs = new List<(MobileNumericField Field, Adjustment Spec)>(options.Length);
        var stack = new StackPanel { Spacing = 8, ClipToBounds = false };
        foreach (var spec in options)
        {
            var currentSpec = spec;
            var slider = Field(currentSpec.Label, currentSpec.Read(Draft.Grade),
                -currentSpec.Limit, currentSpec.Limit, currentSpec.Step, currentSpec.Unit, 0,
                (recipe, value) => currentSpec.Write(recipe.Grade, value),
                showLabel: true, compact: true, railGradient: currentSpec.RailGradient);
            pairs.Add((slider, currentSpec));
            stack.Children.Add(slider);
        }

        void Present()
        {
            var anyChanged = options.Any(spec => Math.Abs(spec.Read(Draft.Grade)) > 0.001);
            resetBtn.IsEnabled = anyChanged;
            resetBtn.Opacity = anyChanged ? 1 : 0.45;
            syncingColorFields = true;
            try
            {
                foreach (var (slider, spec) in pairs)
                    slider.Value = spec.Read(Draft.Grade);
            }
            finally { syncingColorFields = false; }
        }
        colorTabPresenters[tabIndex] = Present;
        Present();

        return Vertical(new StackPanel { Spacing = 0, Margin = new Thickness(6, 4, 6, 8), ClipToBounds = false, Children = { header, stack } });
    }

    private Task ResetLightAsync() => CommitChangeAsync(r =>
    {
        r.Grade.Exposure = 0;
        r.Grade.Contrast = 0;
        r.Grade.Highlights = 0;
        r.Grade.Shadows = 0;
        r.Grade.Whites = 0;
        r.Grade.Blacks = 0;
    });

    private Task ResetColorAsync() => CommitChangeAsync(r =>
    {
        r.Grade.Temperature = 0;
        r.Grade.Tint = 0;
        r.Grade.Vibrance = 0;
        r.Grade.Saturation = 0;
    });

    private Button FlatResetButton(string label, string automationName, Func<Task> action, bool showIcon = true)
    {
        var text = MobileVisuals.Text(label, 12, CurrentSecondaryInk, FontWeight.Medium);
        Control inner = showIcon
            ? Row(4, MobileVisuals.Icon("arrow-counter-clockwise", 13, CurrentSecondaryInk), text)
            : text;
        var pill = MobileGalleryUi.FrostedSurface(
            inner,
            new CornerRadius(14),
            FrostedGlassTone.Button,
            FrostedShadowLevel.Button,
            liveBlur: false,
            padding: new Thickness(10, 0));
        pill.Height = 28;
        pill.VerticalAlignment = VerticalAlignment.Center;
        var btn = MobileMotion.CapsuleButton(MobileVisuals.Button(automationName, pill));
        btn.Height = btn.MinHeight = 28;
        btn.MinWidth = 40;
        btn.Padding = new(0);
        btn.ClipToBounds = false;
        btn.HorizontalContentAlignment = HorizontalAlignment.Center;
        btn.Click += async (_, _) => await action();
        return btn;
    }

    private Control HslPanel()
    {
        hslDotVisuals.Clear();
        var dotsRow = Row(7);
        dotsRow.VerticalAlignment = VerticalAlignment.Center;

        for (var i = 0; i < Bands.Length; i++)
        {
            var (color, name, tint) = Bands[i];
            var colorBrush = StudioTheme.Brush(tint);
            var dot = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new(12),
                Background = colorBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var outerRing = new Border
            {
                Width = 28, Height = 28, CornerRadius = new(14),
                BorderThickness = new(0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                ClipToBounds = false,
                Child = dot
            };
            var modDot = new Border
            {
                Width = 4, Height = 4, CornerRadius = new(2),
                Background = CurrentInk,
                Margin = new(0, 3, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                IsHitTestVisible = false
            };
            hslDotVisuals.Add((color, tint, dot, outerRing, modDot));
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Children = { outerRing, modDot } };
            var button = MobileMotion.CapsuleButton(MobileVisuals.Button($"{name} HSL", stack));
            button.Width = button.MinWidth = 28;
            button.Height = button.MinHeight = 35;
            button.Padding = new(0);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Click += (_, _) => SelectBand(color);
            dotsRow.Children.Add(button);
        }

        hslResetBtn = FlatResetButton("重置", "重置分色", () => CommitChangeAsync(r => r.Grade.Hsl[band] = new WMHslAdjustment()));

        var topRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Margin = new(0, 0, 0, 8), ClipToBounds = false };
        dotsRow.Margin = new Thickness(6, 6, 6, 6);
        dotsRow.ClipToBounds = false;
        var dotsScroll = Horizontal(dotsRow);
        dotsScroll.Margin = new(0);
        topRow.Children.Add(dotsScroll);
        Grid.SetColumn(hslResetBtn, 1);
        topRow.Children.Add(hslResetBtn);

        hslHueField = Field("色相", 0, -100, 100, 1, "", 0, (r, v) => r.Grade.Hsl[band].Hue = v, compact: true, railGradient: HueGradient);
        hslSatField = Field("饱和度", 0, -100, 100, 1, "", 0, (r, v) => r.Grade.Hsl[band].Saturation = v, compact: true);
        hslLumField = Field("明度", 0, -100, 100, 1, "", 0, (r, v) => r.Grade.Hsl[band].Luminance = v, compact: true);

        colorTabPresenters[4] = PresentHsl;
        PresentHsl();

        var sliderStack = new StackPanel
        {
            Spacing = 10,
            Children = { hslHueField, hslSatField, hslLumField }
        };
        var hslBody = new StackPanel
        {
            Spacing = 0,
            Margin = new Thickness(6, 4, 6, 8),
            ClipToBounds = false,
            Children = { topRow, sliderStack }
        };
        return Vertical(hslBody);
    }

    private void PresentHsl()
    {
        if (hslHueField is null || hslSatField is null || hslLumField is null || hslResetBtn is null) return;
        var selectedBand = band;
        var selectedTint = "#EF4444";
        foreach (var (color, tint, dot, outerRing, modDot) in hslDotVisuals)
        {
            var isSelected = color == selectedBand;
            if (isSelected) selectedTint = tint;
            var adj = Draft.Grade.Hsl[color];
            var modified = Math.Abs(adj.Hue) > .4f || Math.Abs(adj.Saturation) > .4f || Math.Abs(adj.Luminance) > .4f;
            dot.Width = isSelected ? 22 : 24;
            dot.Height = isSelected ? 22 : 24;
            outerRing.Background = isSelected ? Brushes.White : Brushes.Transparent;
            outerRing.BoxShadow = isSelected ? BoxShadows.Parse($"0 1 6 0 #66{tint.TrimStart('#')}") : default;
            modDot.Opacity = modified ? 0.7 : 0;
        }
        var current = Draft.Grade.Hsl[selectedBand];
        var bandModified = Math.Abs(current.Hue) > .4f || Math.Abs(current.Saturation) > .4f || Math.Abs(current.Luminance) > .4f;
        hslResetBtn.IsEnabled = bandModified;
        hslResetBtn.Opacity = bandModified ? 1 : 0.45;
        hslSatField.SetRailGradient(DesktopColorSlider.HorizontalGradient((0, "#9CA3AF"), (1, selectedTint)));
        hslLumField.SetRailGradient(DesktopColorSlider.HorizontalGradient((0, "#1F2937"), (0.5, selectedTint), (1, "#F9FAFB")));
        syncingColorFields = true;
        try
        {
            hslHueField.Value = current.Hue;
            hslSatField.Value = current.Saturation;
            hslLumField.Value = current.Luminance;
        }
        finally { syncingColorFields = false; }
    }

    public void SelectBand(WMHslBand next)
    {
        if (!Ready || !CloseInputs()) return;
        band = next;
        Services.Haptic?.Perform();
        if (colorTabPresenters[4] is not null) PresentHsl();
        else InvalidateTab(4);
    }

    private Control CurvePanel()
    {
        curveSegVisuals.Clear();
        var channelMeta = new[]
        {
            (Index: 0, AutoName: "主", Display: "RGB", Hex: "#9CA3AF"),
            (Index: 1, AutoName: "R", Display: "R", Hex: "#EF4444"),
            (Index: 2, AutoName: "G", Display: "G", Hex: "#22C55E"),
            (Index: 3, AutoName: "B", Display: "B", Hex: "#3B82F6")
        };

        var segRow = Row(2);
        for (var i = 0; i < channelMeta.Length; i++)
        {
            var meta = channelMeta[i];
            var dot = new Border
            {
                Width = 6, Height = 6, CornerRadius = new(3),
                Background = StudioTheme.Brush(meta.Hex),
                VerticalAlignment = VerticalAlignment.Center
            };
            var lbl = MobileVisuals.Text(meta.Display, 11.5, CurrentSecondaryInk, FontWeight.SemiBold);
            var pill = new Border
            {
                Height = 26,
                CornerRadius = new(8),
                Padding = new(9, 0),
                Child = Row(4, dot, lbl)
            };
            ((StackPanel)pill.Child!).HorizontalAlignment = HorizontalAlignment.Center;
            curveSegVisuals.Add((meta.Index, pill, lbl));

            var btn = MobileMotion.CapsuleButton(MobileVisuals.Button(meta.AutoName, pill));
            btn.MinHeight = 26;
            btn.Height = 26;
            btn.MinWidth = 30;
            btn.Padding = new(0);
            btn.Click += (_, _) => SelectCurveChannel(meta.Index);
            segRow.Children.Add(btn);
        }

        var segHost = new Border
        {
            CornerRadius = new(10),
            Padding = new(2),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = segRow
        };
        MobileGalleryUi.Surface(segHost, "MobileSegmentedTrackBrush");

        curveSCurveText = MobileVisuals.Text("S 曲线", 11.5, weight: FontWeight.SemiBold);
        curveSCurvePill = MobileGalleryUi.FrostedSurface(
            curveSCurveText,
            new CornerRadius(14),
            FrostedGlassTone.Button,
            FrostedShadowLevel.Button,
            liveBlur: false,
            padding: new Thickness(10, 0));
        curveSCurvePill.Height = 28;
        curveSCurvePill.VerticalAlignment = VerticalAlignment.Center;
        curveSCurveBtn = MobileMotion.CapsuleButton(MobileVisuals.Button("S 曲线", curveSCurvePill));
        curveSCurveBtn.Height = curveSCurveBtn.MinHeight = 28;
        curveSCurveBtn.MinWidth = 44;
        curveSCurveBtn.Padding = new(0);
        curveSCurveBtn.ClipToBounds = false;
        curveSCurveBtn.Click += async (_, _) => await ApplySCurveAsync();

        var reset = FlatResetButton("重置", "重置当前通道", ResetCurveAsync, showIcon: false);
        var actions = Row(6, curveSCurveBtn, reset);
        actions.VerticalAlignment = VerticalAlignment.Center;

        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, ClipToBounds = false };
        header.Children.Add(segHost);
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);

        curve = new ColorCurveEditor
        {
            MobileStyle = true,
            Height = double.NaN,
            MinHeight = 156,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        curve.MobileGestureStarted += BeginContinuous;
        curve.MobileGestureEnded += cancelled => { if (cancelled) CancelContinuous(); else EndContinuous(); };
        curve.PointsChanged += points =>
        {
            if (!Ready || IsBusy) return;
            if (inGesture) UpdateContinuous(r => SetCurve(r.Grade, points));
            else _ = CommitChangeAsync(r => SetCurve(r.Grade, points), refresh: false);
        };

        colorTabPresenters[5] = PresentCurve;
        PresentCurve();

        var layout = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 10, Margin = new Thickness(6, 4, 6, 4), ClipToBounds = false };
        layout.Children.Add(header);
        Grid.SetRow(curve, 1);
        layout.Children.Add(curve);
        return layout;
    }

    private void PresentCurve()
    {
        if (curve is null) return;
        foreach (var (index, pill, lbl) in curveSegVisuals)
        {
            var active = channel == index;
            pill.BoxShadow = active ? MobileGalleryUi.AppleSegmentShadow : default;
            lbl.Foreground = active ? CurrentInk : CurrentSecondaryInk;
            if (active) MobileGalleryUi.Surface(pill, "MobileSegmentedThumbBrush");
            else pill.Background = Brushes.Transparent;
        }
        var currentCurve = GetCurve(Draft.Grade);
        var isSCurve = IsSCurve(currentCurve);
        if (curveSCurveText is not null)
            MobileVisuals.BindToken(curveSCurveText, TextBlock.ForegroundProperty, isSCurve ? "MobilePrimaryCtaFgBrush" : "TextPrimaryBrush");
        if (curveSCurvePill is not null && MobileGalleryUi.GetFrostedBackdrop(curveSCurvePill) is { } glass)
        {
            glass.Tone = isSCurve ? FrostedGlassTone.PrimaryCta : FrostedGlassTone.Button;
            glass.Shadow = isSCurve ? FrostedShadowLevel.Primary : FrostedShadowLevel.Button;
        }
        curve.SetPoints(currentCurve, SelectedCurveChannel);
        if (latestHistogram is null && Preview?.DisplayedBitmap is { } bmp)
            latestHistogram = PhotoHistogramData.FromBitmap(bmp);
        curve.SetHistogram(latestHistogram);
    }

    private static bool IsSCurve(IReadOnlyList<WMCurvePoint> pts) =>
        pts.Count == 5
        && Math.Abs(pts[1].X - 0.25f) < 0.02f && Math.Abs(pts[1].Y - 0.20f) < 0.02f
        && Math.Abs(pts[3].X - 0.75f) < 0.02f && Math.Abs(pts[3].Y - 0.80f) < 0.02f;

    private Task ApplySCurveAsync() => CommitChangeAsync(r => SetCurve(r.Grade,
        IsSCurve(GetCurve(r.Grade))
            ? WMCurvePoint.Identity()
            : [
                new() { X = 0f, Y = 0f },
                new() { X = 0.25f, Y = 0.20f },
                new() { X = 0.50f, Y = 0.50f },
                new() { X = 0.75f, Y = 0.80f },
                new() { X = 1f, Y = 1f }
            ]));

    public void SelectCurveChannel(int index)
    {
        if (!Ready || index < 0 || index >= Channels.Length || !CloseInputs()) return;
        channel = index;
        if (colorTabPresenters[5] is not null) PresentCurve();
        else InvalidateTab(5);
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

    private Control CameraProfilePanel()
    {
        var rawMeta = Controller.GetCurrentMediaRawColorMetadata();
        if (rawMeta is null)
        {
            var (_, _, allImported) = WMCameraProfiles.MatchForCamera(null, null, null);
            var note = MobileVisuals.Text(
                allImported.Count > 0
                    ? $"当前为非 RAW 图像，相机配置文件仅对 RAW 生效。已导入 {allImported.Count} 个 .dcp 配置文件。"
                    : "当前为非 RAW 图像，相机配置文件仅对 RAW 照片生效。可预先导入 .dcp / .zip 配置文件供后续 RAW 使用。",
                12.5, MobileVisuals.Muted);
            note.TextWrapping = TextWrapping.Wrap;
            var actions = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };
            foreach (var action in new[]
            {
                ActionButton("导入 .dcp / .zip", ImportDcpAsync, icon: "file-arrow-up"),
                ActionButton("管理配置", OpenCameraProfileManagerAsync, icon: "sliders-horizontal"),
                ActionButton("获取指引", ShowCameraProfileGuideAsync, icon: "info")
            })
            {
                action.Padding = new(10, 0);
                actions.Children.Add(action);
            }
            return PanelContent(note, actions);
        }

        var (builtIn, matched, _) = Controller.GetCameraProfilesForCurrentMedia();
        var activeId = string.IsNullOrWhiteSpace(Draft.CameraProfileId)
            ? WMCameraProfiles.DefaultRawProfileId
            : Draft.CameraProfileId!;

        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        var matchSuffix = matched.Count > 0 ? $"匹配 {matched.Count} 个 .dcp" : "内置开源矩阵";
        var modelText = MobileVisuals.Text(
            string.IsNullOrWhiteSpace(rawMeta.DisplayCameraName)
                ? $"RAW · {matchSuffix}"
                : $"{rawMeta.DisplayCameraName} · {matchSuffix}",
            12, MobileVisuals.Muted);
        modelText.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(modelText);

        var headerActions = Row(6,
            ActionButton("管理", OpenCameraProfileManagerAsync, icon: "sliders-horizontal", height: 28),
            ActionButton("指引", ShowCameraProfileGuideAsync, icon: "info", height: 28));
        Grid.SetColumn(headerActions, 1);
        header.Children.Add(headerActions);

        var row = Row(8);
        foreach (var item in builtIn)
            row.Children.Add(CameraProfileCard(item, activeId == item.Id));
        foreach (var item in matched)
            row.Children.Add(CameraProfileCard(item, activeId == item.Id));
        if (!builtIn.Any(x => x.Id == activeId) && !matched.Any(x => x.Id == activeId)
            && WMCameraProfiles.FindById(activeId) is { } extra)
            row.Children.Add(CameraProfileCard(extra, true));

        var importVisual = MobileVisuals.Icon("plus", 22, CurrentInk);
        row.Children.Add(MobileGalleryUi.StudioToolCard("导入 .dcp", "导入 .dcp", importVisual, false,
            () => _ = ImportDcpAsync(), width: 80, height: 78));

        return PanelContent(header, Horizontal(row));
    }

    private Button CameraProfileCard(WMCameraProfileDescriptor item, bool selected)
    {
        var iconName = item.Mode switch
        {
            WMCameraProfileMode.BuiltinStandard => "aperture",
            WMCameraProfileMode.BuiltinNeutral => "sliders-horizontal",
            WMCameraProfileMode.BuiltinVivid => "sparkle",
            WMCameraProfileMode.BuiltinAgx => "film-strip",
            _ => "file-code"
        };
        var badge = MobileVisuals.Icon(iconName, 21, selected ? MobileVisuals.Primary : CurrentSecondaryInk);
        var shortName = ShortFilmLabel(item.Name);
        return MobileGalleryUi.StudioToolCard(item.Name, shortName, badge, selected,
            () => _ = SelectCameraProfileAsync(item.Id), width: 78, height: 74);
    }

    public Task SelectCameraProfileAsync(string profileId) =>
        CommitChangeAsync(r => r.CameraProfileId = profileId);

    private Task OpenCameraProfileManagerAsync()
    {
        var rawMeta = Controller.GetCurrentMediaRawColorMetadata();
        var isRaw = rawMeta is not null;
        var (builtIn, matched, others) = WMCameraProfiles.MatchForCamera(rawMeta?.Make, rawMeta?.Model, rawMeta?.UniqueCameraModel);
        var activeId = string.IsNullOrWhiteSpace(Draft.CameraProfileId)
            ? WMCameraProfiles.DefaultRawProfileId
            : Draft.CameraProfileId!;

        MobileDialog<bool>? dialog = null;
        var title = MobileGalleryUi.Text("相机配置文件 (.dcp)", 16.5, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var list = new StackPanel { Spacing = 8 };
        if (isRaw && !string.IsNullOrWhiteSpace(rawMeta!.DisplayCameraName))
            list.Children.Add(MobileGalleryUi.MutedText($"当前机身：{rawMeta.DisplayCameraName}", 12.5));

        AddGroup("内置开源基准配置", builtIn, allowDelete: false);
        if (matched.Count > 0) AddGroup("匹配当前机型的 .dcp", matched, allowDelete: true);
        if (others.Count > 0) AddGroup("已导入的其他 .dcp", others, allowDelete: true);

        var actions = Row(8,
            ActionButton("导入 .dcp / .zip", async () => { dialog?.Close(); await ImportDcpAsync(); }, icon: "file-arrow-up", primary: true),
            ActionButton("获取指引", async () => { dialog?.Close(); await ShowCameraProfileGuideAsync(); }, icon: "info"));
        list.Children.Add(Horizontal(actions));

        var body = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 8, Margin = new(16, 0, 16, 16) };
        body.Children.Add(title);
        var scroller = Vertical(list);
        Grid.SetRow(scroller, 1);
        body.Children.Add(scroller);
        dialog = Gallery.ShowSheet<bool>(body);
        return Task.CompletedTask;

        void AddGroup(string groupTitle, IReadOnlyList<WMCameraProfileDescriptor> items, bool allowDelete)
        {
            list.Children.Add(MobileGalleryUi.SectionLabel(groupTitle, new Thickness(4, 6, 0, 2)));
            var rows = new List<Control>(items.Count);
            foreach (var item in items)
            {
                var selected = isRaw && activeId == item.Id;
                var sub = item.Source == WMCameraProfileSource.BuiltInOpenSource
                    ? "内置开源"
                    : string.IsNullOrWhiteSpace(item.UniqueCameraModel) ? "外部 .dcp" : item.UniqueCameraModel;
                var labels = MobileGalleryUi.Column(2,
                    MobileGalleryUi.Text(item.Name, 14.5, selected, selected ? MobileGalleryUi.AmberText : null),
                    MobileGalleryUi.MutedText(sub, 11.5));
                labels.VerticalAlignment = VerticalAlignment.Center;

                var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
                row.Children.Add(labels);

                var right = Row(4);
                if (selected) right.Children.Add(MobileGalleryUi.Icon("check", 18, MobileGalleryUi.AmberText));
                if (allowDelete && item.Source == WMCameraProfileSource.UserImported)
                {
                    var del = MobileMotion.ChromeButton(MobileGalleryUi.Button("删除配置 " + item.Name, () =>
                    {
                        if (WMCameraProfiles.RemoveImported(item.Id))
                        {
                            dialog?.Close();
                            if (activeId == item.Id && isRaw)
                                _ = SelectCameraProfileAsync(WMCameraProfiles.DefaultRawProfileId);
                            else
                                InvalidateTab(0);
                            Gallery.ShowToast($"已删除「{item.Name}」");
                        }
                    }, "trash", ink: MobileGalleryUi.AppleRed));
                    del.Width = del.Height = 36;
                    del.CornerRadius = new(18);
                    right.Children.Add(del);
                }
                Grid.SetColumn(right, 1);
                row.Children.Add(right);

                var btn = MobileMotion.RowButton(MobileGalleryUi.Button(item.Name, () =>
                {
                    if (!isRaw) { Gallery.ShowToast("相机配置仅对 RAW 照片生效"); return; }
                    dialog?.Close();
                    _ = SelectCameraProfileAsync(item.Id);
                }));
                btn.HorizontalAlignment = HorizontalAlignment.Stretch;
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                btn.MinHeight = 52;
                btn.Padding = new(14, 8);
                btn.CornerRadius = new(0);
                btn.Content = row;
                rows.Add(btn);
            }
            list.Children.Add(MobileGalleryUi.InsetGroup(14, "SurfaceBrush", rows.ToArray()));
        }
    }

    private Task ImportDcpAsync() => Run(async () =>
    {
        var path = await PickFileAsync("导入相机配置文件 (.dcp / .zip)", ["*.dcp", "*.DCP", "*.zip", "*.ZIP"]);
        if (path is null) return;
        await using var file = File.OpenRead(path);
        var result = await Controller.ImportCameraProfilesAsync([(Path.GetFileName(path), file)], Token);
        if (result.ImportedCount > 0)
        {
            Gallery.ShowToast($"已导入 {result.ImportedCount} 个相机配置文件");
            if (Controller.IsCurrentMediaRaw() && result.ImportedIds.FirstOrDefault() is { } firstId)
                await CommitChangeAsync(r => r.CameraProfileId = firstId);
            InvalidateTab(0);
        }
        else if (result.Errors.Count > 0)
        {
            Gallery.ShowToast(result.Errors[0], true);
        }
        else
        {
            Gallery.ShowToast("所选配置文件已存在，无需重复导入。");
        }
    }, exclusive: true);

    private Task ShowCameraProfileGuideAsync()
    {
        var body = new StackPanel { Spacing = 10, Margin = new Thickness(16, 12, 16, 18) };
        body.Children.Add(MobileVisuals.Text("获取与导入相机配置文件 (.dcp)", 15, CurrentInk, FontWeight.SemiBold));
        var adobeDesc = MobileVisuals.Text(
            "1. Adobe 官方配置文件（免费）：在电脑上安装免费版 Adobe DNG Converter 后，可将 CameraProfiles 目录下的 .dcp 文件（或打包成 .zip）传到手机导入。",
            12, MobileVisuals.Muted);
        adobeDesc.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(adobeDesc);

        var openDesc = MobileVisuals.Text(
            "2. 开源配置文件：应用已内置 4 套开源基准配置（标准 / 中性 / 鲜艳 / AgX）。也支持导入 RawTherapee 开源仓库或 ColorChecker 自制的 .dcp 文件。",
            12, MobileVisuals.Muted);
        openDesc.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(openDesc);

        var actions = Row(8,
            ActionButton("导入 .dcp / .zip", async () => { await ImportDcpAsync(); }, icon: "file-arrow-up"),
            ActionButton("Adobe 下载页", () => OpenExternalUrlAsync(WMCameraProfiles.AdobeDngConverterUrl), icon: "arrow-square-out"),
            ActionButton("开源 DCP 仓库", () => OpenExternalUrlAsync(WMCameraProfiles.OpenSourceDcpGuideUrl), icon: "arrow-square-out"));
        body.Children.Add(Horizontal(actions));
        _ = Gallery.ShowSheet<string>(body);
        return Task.CompletedTask;
    }

    private async Task OpenExternalUrlAsync(string url)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher)
            {
                await launcher.LaunchUriAsync(new Uri(url));
                return;
            }
            Gallery.ShowToast(url);
        }
        catch (Exception ex)
        {
            Gallery.ShowToast($"无法打开链接：{ex.Message}", true);
        }
    }

    private Control FilmPanel()
    {
        var activeId = Draft.FilmLookId;
        var activeName = activeId is null
            ? "未应用胶片模拟"
            : BuiltInFilmLooks.FirstOrDefault(l => l.FilmLookId == activeId)?.Name
                ?? DraftPresets.FirstOrDefault(l => l.FilmLookId == activeId)?.Name
                ?? LegacyFilmLooks.FirstOrDefault(l => l.FilmLookId == activeId)?.Name
                ?? "胶片模拟";
        var spaceNote = WMFilmLooks.InputSpaceNote(activeId);

        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Margin = new(2, 0) };
        var labelStack = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        labelStack.Children.Add(MobileVisuals.Text(activeName, 12.5, CurrentInk, FontWeight.SemiBold));
        if (!string.IsNullOrWhiteSpace(spaceNote))
        {
            var note = MobileVisuals.Text(spaceNote, 10.5, MobileVisuals.Muted);
            note.TextTrimming = TextTrimming.CharacterEllipsis;
            labelStack.Children.Add(note);
        }
        header.Children.Add(labelStack);

        if (activeId is not null && DraftPresets.FirstOrDefault(p => IsCube(p) && p.FilmLookId == activeId) is { } activeCube)
        {
            var deleteCube = ActionButton("删除 LUT", () => Run(async () =>
            {
                if (!await Gallery.Dialogs.ConfirmAsync("删除 LUT", $"删除「{activeCube.Name}」？", "删除", Token)) return;
                await Controller.DeleteColorPresetAsync(activeCube.Id, Token);
                InvalidateTab(1);
                InvalidateTab(7, refreshIfActive: false);
            }, exclusive: true), icon: "trash", height: 28);
            Grid.SetColumn(deleteCube, 1);
            header.Children.Add(deleteCube);
        }

        var row = Row(8, FilmCard("无", null));
        foreach (var look in BuiltInFilmLooks)
            row.Children.Add(FilmCard(look.Name, look.FilmLookId));
        foreach (var look in DraftPresets.Where(IsCube))
            row.Children.Add(FilmCard(look.Name, look.FilmLookId));
        // Only show retired legacy looks if currently active on this photo.
        foreach (var legacy in LegacyFilmLooks.Where(l => l.FilmLookId == activeId))
            row.Children.Add(FilmCard(legacy.Name, legacy.FilmLookId));
        var importVisual = MobileVisuals.Icon("plus", 22, CurrentInk);
        row.Children.Add(MobileGalleryUi.StudioToolCard("导入 .cube", "导入 LUT", importVisual, false, () => _ = ImportCubeAsync(), width: 78, height: 80));
        return PanelContent(header, Horizontal(row));
    }

    private Button FilmCard(string label, string? id)
    {
        var selected = Draft.FilmLookId == id;
        Control visual;
        if (id is null)
        {
            visual = MobileVisuals.Icon("prohibit", 24, MobileVisuals.Muted);
        }
        else
        {
            var presetIcon = new FilmPresetIcon(id)
            {
                Width = 40,
                Height = 30,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            global::Avalonia.Controls.Documents.TextElement.SetForeground(presetIcon, selected ? MobileVisuals.Primary : CurrentSecondaryInk);
            visual = presetIcon;
        }
        var displayName = ShortFilmLabel(label);
        return MobileGalleryUi.StudioToolCard(label, displayName, visual, selected, () => _ = SelectFilmAsync(id), width: 76, height: 74);
    }

    private static string ShortFilmLabel(string label)
    {
        var slash = label.LastIndexOf('/');
        if (slash >= 0 && slash + 1 < label.Length)
            return label[(slash + 1)..].Trim();
        var dot = label.IndexOf('·');
        if (dot >= 0 && dot + 1 < label.Length)
            return label[(dot + 1)..].Trim();
        return label;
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
        InvalidateTab(1);
        InvalidateTab(7, refreshIfActive: false);
    }, exclusive: true);

    private Control ReferencePanel()
    {
        var choose = ActionButton("选择参考图", PickReferenceAsync, icon: "image");
        if (Draft.ReferenceProfile is not { } reference)
        {
            var hint = MobileVisuals.Text("选择一张参考图，自动提取影调与色相分布进行智能匹配", 12.5, CurrentSecondaryInk);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.TextAlignment = TextAlignment.Center;
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            choose.HorizontalAlignment = HorizontalAlignment.Center;
            var box = MobileGalleryUi.FrostedSurface(
                Column(hint, choose),
                new CornerRadius(14),
                FrostedGlassTone.Button,
                FrostedShadowLevel.Card,
                liveBlur: false,
                padding: new Thickness(12, 14));
            return PanelContent(box);
        }
        var source = ReferenceImage(reference);
        var image = new Image { Width = 44, Height = 36, Source = source, Stretch = Stretch.UniformToFill,
            IsVisible = source is not null };
        var imageFrame = new Border { CornerRadius = new(6), ClipToBounds = true, Child = image, IsVisible = source is not null };
        var enableToggle = Toggle("启用", Draft.ReferenceMapping.Enabled, value =>
            CommitChangeAsync(r => { r.ReferenceMapping.Enabled = value; r.ReferenceMapping.IsConfigured = true; }));
        var heading = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 8 };
        heading.Children.Add(imageFrame);
        var nameText = MobileVisuals.Text(reference.SourceName, 12.5, CurrentInk, FontWeight.Medium);
        nameText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(nameText, 1);
        heading.Children.Add(nameText);
        Grid.SetColumn(enableToggle, 2);
        heading.Children.Add(enableToggle);

        var strengthField = Field("迁移强度", Draft.ReferenceMapping.Strength, 0, 100, 1, "%", 55,
            (r, v) => { r.ReferenceMapping.Strength = v; r.ReferenceMapping.IsConfigured = true; }, compact: true);
        strengthField.IsEnabled = Draft.ReferenceMapping.Enabled;

        var bottomRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        var preserve = Toggle("保留亮度", Draft.ReferenceMapping.PreserveLuminance, value =>
            CommitChangeAsync(r => { r.ReferenceMapping.PreserveLuminance = value; r.ReferenceMapping.IsConfigured = true; }));
        preserve.IsEnabled = Draft.ReferenceMapping.Enabled;
        bottomRow.Children.Add(preserve);
        var actions = Row(6, choose, ActionButton("清除参考图", ClearReferenceAsync));
        Grid.SetColumn(actions, 1);
        bottomRow.Children.Add(actions);

        return PanelContent(heading, strengthField, bottomRow);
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
            InvalidateTab(6);
        }
        finally { referenceCancellation = null; }
    }

    private Task ClearReferenceAsync() => Run(async () =>
    {
        await Controller.ClearColorReferenceAsync(Token);
        InvalidateTab(6);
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
            InvalidateTab(7);
            InvalidateTab(1, refreshIfActive: false);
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
        InvalidateTab(7);
        Gallery.ShowToast("调色预设已保存");
    }, exclusive: true);

    private Task ApplyPresetAsync(string id) => Run(async () =>
    {
        await Controller.ApplyColorPresetAsync(id, Token);
        RefreshActiveColorTabAndMarkOthers(structuralActive: true);
    }, exclusive: true);

    private Task ResetAsync() => Run(async () =>
    {
        if (Draft.ReferenceProfile is not null) await Controller.ClearColorReferenceDraftAsync(Token);
        await Controller.UpdateColorDraftAsync(new WMColorRecipe { Name = "工作台调整" }, Token);
        await CommitDraftAsync(WMApplyScope.Current);
        RefreshActiveColorTabAndMarkOthers(structuralActive: true);
    }, exclusive: true);

    private MobileNumericField Field(string label, double value, double min, double max, double step, string unit,
        double reset, Action<WMColorRecipe, float> change, bool showLabel = true, bool compact = false, IBrush? railGradient = null)
    {
        var field = new MobileNumericField(Services.Haptic, Services.Back, reset, inlineTrackLabel: compact)
        {
            Label = label, Value = 0, Minimum = min, Maximum = max, Step = step, Unit = unit, ShowLabel = showLabel
        };
        field.Value = value;
        if (railGradient is not null) field.SetRailGradient(railGradient);
        field.InteractionStarted += BeginContinuous;
        field.ValueChanged += next => { if (!syncingColorFields) UpdateContinuous(r => change(r, (float)next)); };
        field.InteractionEnded += EndContinuous;
        field.InteractionCancelled += CancelContinuous;
        fields.Add(field);
        if (currentBuildTab >= 0 && currentBuildTab < colorTabFields.Length)
            colorTabFields[currentBuildTab].Add(field);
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
            UpdateTabIndicators();
        }, exclusive: true);
    }

    private void CancelContinuous()
    {
        inGesture = false;
        if (!previewChanged || Disposing) return;
        _ = Run(async () =>
        {
            await Controller.DiscardTransientEditsAsync(Token);
            RefreshActiveColorTabAndMarkOthers();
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
        if (refresh) RefreshActiveColorTabAndMarkOthers();
        else UpdateTabIndicators();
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
        RefreshActiveColorTabAndMarkOthers();
        Services.Haptic?.Perform();
    }, exclusive: true);

    public Task SelectPhotoAsync(string id) => Run(async () =>
    {
        FinishCompare();
        await Controller.SelectMediaAsync(id, Token);
        RefreshActiveColorTabAndMarkOthers(structuralActive: ActiveTab is 0 or 1 or 6 or 7);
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
        if (Preview is not null) Preview.GpuHistogramUpdated -= OnGpuHistogramUpdated;
        referenceCancellation?.Cancel();
        DisposePanelControls();
        foreach (var image in referenceImages.Values) image.Dispose();
        referenceImages.Clear();
        base.ReleaseFeatureControls();
    }
}
