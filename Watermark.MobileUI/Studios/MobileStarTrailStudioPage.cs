using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

public sealed class MobileStarTrailStudioPage : MobileMediaStudioPage
{
    private sealed record Algorithm(WMReductionMode Reduction, string Label, bool Automatic = false)
    {
        public override string ToString() => Label;
    }

    private static readonly Algorithm[] StarAlgorithms =
    [
        new(WMReductionMode.Maximum, "最大值"),
        new(WMReductionMode.Lighten, "变亮"),
        new(WMReductionMode.WinsorizedMean, "稳健平均")
    ];
    private static readonly Algorithm[] SkyAlgorithms =
    [
        new(WMReductionMode.SigmaClippedMean, "自动", Automatic: true),
        new(WMReductionMode.WinsorizedMean, "Winsorized 平均"),
        new(WMReductionMode.SigmaClippedMean, "Sigma-Clipped 平均")
    ];

    private static readonly IBrush DarkFrame = StudioTheme.Brush("#553B80");
    private readonly HashSet<string> entryIds;
    private readonly HashSet<string> entryPaths;
    private readonly HashSet<string> importedPaths = new(StringComparer.Ordinal);
    private readonly TextBlock stageMessage = MobileVisuals.Text("", 12, Brushes.White);
    private readonly ProgressBar stageProgress = new() { Minimum = 0, Maximum = 100, Height = 4 };
    private readonly Border progressOverlay;
    private readonly Button cancel;
    private Task stackOperation = Task.CompletedTask;
    private CancellationTokenSource? stackCancellation;
    private bool dirty = true, frameShown;
    private TextBlock? statistics;
    private Button? update, panelCancel;
    private WMMultiFrameDraft Draft => State.MultiFrameTool.Draft;
    private WMMultiFrameAdvancedDraft Advanced => Draft.Advanced ?? WMMultiFrameAdvancedDraft.CreateDefault(Draft.Mode);
    public IReadOnlyList<string> AvailableAlgorithms =>
        (Draft.Mode == WMStackMode.StarTrail ? StarAlgorithms : SkyAlgorithms).Select(option => option.Label).ToArray();
    public (int Light, int Dark, int Excluded) FrameCounts
    {
        get
        {
            var lights = Draft.Roles.Count(pair => pair.Value == WMFrameRole.Light);
            var darks = Draft.Roles.Count(pair => pair.Value == WMFrameRole.Dark);
            return (lights, darks, Draft.Roles.Count - lights - darks);
        }
    }

    public MobileStarTrailStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, string cacheDir, MobileStudioLaunchContext context,
        CancellationToken launchCancellation = default)
        : base(services, gallery, preferences, context, "导出星轨", showHistory: false)
    {
        entryIds = context.Entries.Select(entry => entry.EntryId).ToHashSet(StringComparer.Ordinal);
        entryPaths = context.Entries.Select(entry => entry.SourceUriOrPath).ToHashSet(StringComparer.Ordinal);
        SetHeading($"{context.Entries.Count}帧");
        cancel = ActionButton("取消", CancelAsync);
        ((TextBlock)cancel.Content!).Foreground = Brushes.White;
        var status = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        stageMessage.TextWrapping = TextWrapping.Wrap;
        status.Children.Add(stageMessage);
        Grid.SetColumn(cancel, 1);
        status.Children.Add(cancel);
        progressOverlay = new Border
        {
            Child = Column(status, stageProgress), Padding = new(14, 10, 10, 10), Margin = new(12),
            VerticalAlignment = VerticalAlignment.Top, Background = StudioTheme.Brush("#E021252E"),
            CornerRadius = StudioTheme.RadiusLg, IsVisible = false
        };
        Stage.Children.Add(progressOverlay);
        SetTabs(("帧清单", "images", FramePanel), ("叠加设置", "stack", SettingsPanel), ("操作", "sliders-horizontal", OperationsPanel));
        if (context.Entries.Count < 2)
        {
            AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(async () =>
            {
                if (!ReferenceEquals(Gallery.CurrentPage, this)) return;
                Gallery.ShowToast("星轨合成至少需要 2 张照片", true);
                await Gallery.PopPageAsync();
            });
            return;
        }
        Start(cacheDir, "star-trail", context, watermarkOnly: false, launchCancellation, WMWorkspaceMode.MultiFrame);
    }

    protected override async Task InitializeEditorAsync(CancellationToken ct)
    {
        importedPaths.UnionWith(Session!.LocalPaths);
        await Controller.UpdateMultiFrameDraftAsync(Draft with
        {
            Roles = State.Media.ToDictionary(m => m.Id, _ => (WMFrameRole?)WMFrameRole.Light, StringComparer.Ordinal)
        }, ct);
        await Controller.CommitMultiFrameDraftAsync(ct);
        AttachPreview();
    }

    private Control FramePanel()
    {
        var frames = Row(8);
        foreach (var media in State.Media)
        {
            var role = Draft.Roles.GetValueOrDefault(media.Id);
            var roleName = role switch { WMFrameRole.Light => "亮场", WMFrameRole.Dark => "暗场", _ => "排除" };
            var picture = new Border
            {
                CornerRadius = new(6),
                ClipToBounds = true,
                Child = new Image { Source = MediaThumbnail(media), Stretch = Stretch.UniformToFill }
            };
            var preview = MobileMotion.SurfaceButton(MobileVisuals.Button($"预览 {media.DisplayName}", picture));
            preview.Height = preview.MinHeight = 58;
            preview.Width = 76;
            preview.Padding = new(2);
            preview.CornerRadius = new(10);
            preview.BorderThickness = new(0);
            preview.Background = Brushes.Transparent;
            picture.BoxShadow = frameShown && State.CurrentMediaId == media.Id ? MobileGalleryUi.SelectedCardGlow : MobileGalleryUi.LiquidGlassShadow;
            preview.Click += async (_, _) => await SelectFrameAsync(media.Id);
            var roleButton = ActionButton(roleName, () => SetFrameRoleAsync(media.Id, role switch
            {
                WMFrameRole.Light => WMFrameRole.Dark,
                WMFrameRole.Dark => null,
                _ => WMFrameRole.Light
            }), $"{media.DisplayName} {roleName}", height: 34);
            roleButton.Background = role switch { WMFrameRole.Light => MobileGalleryUi.Amber, WMFrameRole.Dark => MobileVisuals.Indigo, _ => MobileVisuals.Muted };
            ((TextBlock)roleButton.Content!).Foreground = role == WMFrameRole.Light ? MobileVisuals.PrimaryInk : Brushes.White;
            frames.Children.Add(Column(preview, roleButton));
        }
        var add = ActionButton("增补帧", AddFramesAsync, icon: "plus", height: 58);
        MobileVisuals.BindToken(add, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "MobileToolTileBrush");
        add.CornerRadius = new(15);
        add.Padding = new(14, 0);
        frames.Children.Add(add);
        return PanelContent(Horizontal(frames));
    }

    private Control SettingsPanel()
    {
        var star = ModeButton("星轨合成", WMStackMode.StarTrail);
        var sky = ModeButton("静态星空", WMStackMode.StaticSky);
        var algorithms = Draft.Mode == WMStackMode.StarTrail ? StarAlgorithms : SkyAlgorithms;
        var current = algorithms.FirstOrDefault(option => option.Automatic ? Advanced.AutomaticReduction
            : !Advanced.AutomaticReduction && option.Reduction == Advanced.Reduction) ?? algorithms[0];
        var select = Select("混合算法", algorithms, current);
        select.SelectionChanged += async (_, _) =>
        {
            if (select.SelectedItem is Algorithm algorithm) await ChangeDraftAsync(d => d with
            {
                Advanced = Advanced with { Reduction = algorithm.Reduction, AutomaticReduction = algorithm.Automatic }
            });
        };
        var alignment = Toggle("星点自动对齐", Advanced.Alignment == WMAlignmentMode.Stars, value =>
            ChangeDraftAsync(d => d with { Advanced = Advanced with { Alignment = value ? WMAlignmentMode.Stars : WMAlignmentMode.None } }));
        var crop = Toggle("自动裁切黑边", Draft.AutoCrop, value => ChangeDraftAsync(d => d with { AutoCrop = value }));
        // The shared static-sky settings always normalize alignment to Stars, while star-trail skips cropping.
        alignment.IsEnabled = Draft.Mode == WMStackMode.StarTrail;
        crop.IsEnabled = Draft.Mode == WMStackMode.StaticSky;
        var repair = Toggle("暗场降噪与坏点修复", Draft.RepairHotPixels && !Draft.SkipDarkFrames, value =>
            ChangeDraftAsync(d => d with { RepairHotPixels = value, SkipDarkFrames = !value }));
        var segGrid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 2 };
        segGrid.Children.Add(star);
        Grid.SetColumn(sky, 1);
        segGrid.Children.Add(sky);
        return PanelContent(MobileGalleryUi.SegmentedTrack(segGrid, radius: 10), select, alignment, crop, repair, UpdateButton());
    }

    private Button ModeButton(string label, WMStackMode mode)
    {
        var button = ActionButton(label, () => SetStackModeAsync(mode), height: 34);
        MobileGalleryUi.StyleSegment(button, mode == Draft.Mode);
        return button;
    }

    private Control OperationsPanel()
    {
        statistics = MobileVisuals.Text("", 13, CurrentInk);
        var button = UpdateButton();
        panelCancel = ActionButton("取消", CancelAsync);
        var result = PanelContent(statistics, button, panelCancel);
        PresentOperation(State);
        return result;
    }

    private Button UpdateButton()
    {
        update = ActionButton("更新预览", UpdatePreviewAsync, primary: true, height: 48);
        PresentOperation(State);
        return update;
    }

    protected override void PresentMediaState(WMWorkspaceState state) => PresentOperation(state);

    private void PresentOperation(WMWorkspaceState state)
    {
        var running = stackCancellation is not null || state.MultiFrameTool.IsBusy;
        var (lights, darks, excluded) = FrameCounts;
        if (statistics is not null) statistics.Text = $"亮场 {lights} / 暗场 {darks} / 排除 {excluded}";
        if (update is not null)
        {
            var label = dirty ? "参数已改，点击更新预览" : "更新预览";
            ((TextBlock)update.Content!).Text = label;
            AutomationProperties.SetName(update, "更新预览");
            AutomationProperties.SetHelpText(update, label);
            update.Background = dirty ? MobileVisuals.Primary : MobileVisuals.Secondary;
            update.IsEnabled = !running && CanExport;
        }
        if (panelCancel is not null) panelCancel.IsEnabled = running;
        progressOverlay.IsVisible = running;
        stageProgress.Value = state.Progress;
        stageProgress.IsIndeterminate = !state.MultiFrameTool.IsBusy;
        stageMessage.Text = running && state.MultiFrameTool.IsBusy && !string.IsNullOrWhiteSpace(state.Message)
            ? state.Message : "正在准备多帧预览…";
    }

    public Task SetFrameRoleAsync(string id, WMFrameRole? role) => ChangeDraftAsync(draft =>
        !draft.Roles.TryGetValue(id, out var previous) || previous == role ? draft : draft with
        { Roles = new Dictionary<string, WMFrameRole?>(draft.Roles, StringComparer.Ordinal) { [id] = role } }, rebuild: true);

    public Task SetStackModeAsync(WMStackMode mode) => ChangeDraftAsync(draft =>
    {
        if (mode == draft.Mode) return draft;
        var defaults = WMMultiFrameStackSettings.CreateDefault(mode);
        return draft with
        {
            Mode = mode, Advanced = WMMultiFrameAdvancedDraft.CreateDefault(mode),
            NormalizeExposure = defaults.NormalizeExposure, AutoCrop = defaults.AutoCrop
        };
    }, rebuild: true);

    private Task ChangeDraftAsync(Func<WMMultiFrameDraft, WMMultiFrameDraft> change, bool rebuild = false) => Run(async () =>
    {
        if (stackCancellation is not null) return;
        var current = Draft;
        var next = change(current);
        if (ReferenceEquals(current, next)) return;
        await Controller.UpdateMultiFrameDraftAsync(next, Token);
        dirty = true;
        if (rebuild) InvalidateAllTabs();
        PresentState();
    });

    public Task SelectFrameAsync(string id) => Run(async () =>
    {
        if (stackCancellation is not null) return;
        frameShown = true;
        if (State.CurrentMediaId != id)
        {
            // Selection preserves the current stack draft and uses the controller's source preview.
            await Controller.SelectMediaAsync(id, Token);
        }
        await Controller.SetCompareOriginalAsync(true, Token);
        InvalidateTab(0, refreshIfActive: ActiveTab == 0);
    }, exclusive: true);

    private Task AddFramesAsync() => Run(async () =>
    {
        var sources = await PickGallerySourcesAsync("增补帧", multiple: true, entryIds, entryPaths);
        await using var selection = new WMNativePhotoSelection(sources);
        var batch = new HashSet<string>(importedPaths, StringComparer.Ordinal);
        var newSources = selection.Sources.Where(source => source.LocalPath is not { } path || batch.Add(path)).ToArray();
        if (newSources.Length == 0)
        {
            if (sources.Count > 0) Gallery.ShowToast("所选照片已在帧清单中");
            return;
        }
        var previousDraft = Draft;
        var added = await Controller.ImportMediaWithResultAsync(newSources, Token, State.SessionGeneration);
        if (added.Count == 0) throw new IOException("未能添加照片帧，请检查所选文件。");
        foreach (var media in added)
            if (media.OriginalReference is { } path)
            {
                importedPaths.Add(path);
                entryPaths.Add(path);
            }
        var roles = new Dictionary<string, WMFrameRole?>(previousDraft.Roles, StringComparer.Ordinal);
        foreach (var media in added) roles[media.Id] = WMFrameRole.Light;
        await Controller.UpdateMultiFrameDraftAsync(previousDraft with { Roles = roles }, Token);
        SetHeading($"星轨 · {State.Media.Count}帧");
        dirty = true;
        InvalidateAllTabs();
        PresentState();
        if (added.Count != newSources.Length) Gallery.ShowToast("部分照片帧未能导入", true);
    }, exclusive: true);

    public Task UpdatePreviewAsync()
    {
        if (stackCancellation is not null) return stackOperation;
        return stackOperation = Run(async () =>
        {
            if (!CanExport) return;
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
            stackCancellation = cancellation;
            PresentState();
            try
            {
                await Controller.SetCompareOriginalAsync(false, cancellation.Token);
                if (Services.LongOperation is { } operation)
                    await operation.RunAsync("Litograph.StarTrail", PreviewAsync, cancellation.Token);
                else await PreviewAsync(cancellation.Token);
            }
            finally
            {
                stackCancellation = null;
                if (!Disposing) { PresentState(); InvalidateAllTabs(); }
            }

            async Task PreviewAsync(CancellationToken token)
            {
                await Controller.PreviewMultiFrameAsync(true, token);
                token.ThrowIfCancellationRequested();
                if (State.ErrorMessage is null && State.Progress == 100)
                {
                    dirty = false;
                    frameShown = false;
                }
                else if (State.ErrorMessage is { } error) Gallery.ShowToast(error, true);
            }
        });
    }

    public async Task CancelAsync()
    {
        stackCancellation?.Cancel();
        if (Session is not null) await Controller.CancelActiveJobAsync();
    }

    protected override bool CanExport => Session is not null && stackCancellation is null &&
        State.MultiFrameTool.Capability?.IsAvailable == true &&
        FrameCounts.Light >= (Draft.Mode == WMStackMode.StarTrail ? 2 : 3);

    protected override Task<IMobileExportAdapter?> PrepareExportAsync() => Task.FromResult<IMobileExportAdapter?>(
        new StarTrailMobileExportAdapter(Session!.Host, Services.ExportSink, Preferences));

    protected override async Task<bool> ConfirmLeaveAsync()
    {
        if (stackCancellation is null) return true;
        if (!await Gallery.Dialogs.ConfirmAsync("取消合成并返回？", "当前预览合成将停止。", "取消合成并返回", Token)) return false;
        await CancelAsync();
        await stackOperation;
        return true;
    }

    protected override void ReleaseFeatureControls()
    {
        stackCancellation?.Cancel();
        base.ReleaseFeatureControls();
    }
}
