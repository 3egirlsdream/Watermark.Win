using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Export;
using Watermark.Avalonia.Galleries;
using Watermark.Avalonia.Rendering;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Owns a temporary, single-purpose editing session for an explicit gallery selection.</summary>
internal sealed partial class DesktopGalleryImageTool : Grid, IAsyncDisposable
{
    private readonly string directory;
    private readonly WMNativeWorkspaceHost host;
    private readonly WMWorkspaceController controller;
    private readonly NativePreviewBitmapCache pixels = new();
    private readonly Image image = new() { Stretch = Stretch.Uniform };
    public Grid PreviewSurface { get; } = new();
    public DesktopMediaStrip Inputs { get; } = new();
    private Dictionary<string, string> inputIds = new(PhotoGalleryCatalog.Paths);
    private IReadOnlyList<WMWorkspaceMedia>? shownMedia;
    private IReadOnlyDictionary<string, WMFrameRole?>? shownRoles;
    private string? shownCurrentId;
    private Action<string?, IReadOnlySet<string>>? presentInputs;
    private readonly TextBlock status = new() { Margin = new Thickness(12, 6), TextWrapping = TextWrapping.Wrap };
    private readonly Button cancelJob;
    private readonly ColorGradeControls? color;
    private readonly NativeColorPreview? gpu;
    private readonly MultiFrameControls? stack;
    private readonly NativeSelect presets = new() { PlaceholderText = "调色风格" };
    private IReadOnlyList<WMColorRecipe>? shownPresets;
    private readonly Button? batch, undo, redo;
    private NativePreviewBitmapCache.Lease? displayed, reference;
    private string? displayedUrl, referenceUrl;
    private bool presenting, disposed, generating, applyingColor;
    private int refreshQueued, initialCursor;
    private readonly CancellationTokenSource lifetime = new();
    public WMNativeWorkspaceHost Host => host;
    private int inputCount;
    public bool Ready { get; private set; }

    public WMMediaImportState ImportProgress
    {
        get
        {
            var import = controller.State.MediaImport;
            if (Ready || import.IsBusy) return import;
            if (import.Stage == WMOperationStage.Completed)
                return import with { IsBusy = true, Progress = 98, Stage = WMOperationStage.Writing,
                    Message = IsColor ? "正在准备调色预览…" : "正在准备星轨帧列表…" };
            return new(true, 0, inputCount, 0, WMOperationStage.Staging,
                IsColor ? "正在检查调色素材…" : "正在检查星轨素材…", -1);
        }
    }
    public bool CanOpenExport => Ready && !applyingColor && !generating && !controller.State.MultiFrameTool.IsBusy && !controller.State.ColorGradeTool.IsBusy;
    public bool IsColor => color is not null;
    public string ToolTitle => IsColor ? "照片调色" : "星轨合成";
    public string? GalleryId { get; }
    public event Action? AvailabilityChanged;

    public DesktopGalleryImageTool(bool colorGrade, string? galleryId, IWMExportSink? sink,
        Func<Task<WMNativePhotoSelection?>> pickReference, Func<Task> export, Func<Func<Task>, Task> run)
    {
        GalleryId = galleryId;
        directory = Directory.CreateTempSubdirectory("Litograph-tool-").FullName;
        host = new WMNativeWorkspaceHost(directory, exportSink: sink);
        controller = host.Controller;
        RowDefinitions = new("Auto,*,Auto,Auto");
        Background = StudioTheme.PanelSurface;
        AutomationProperties.SetAutomationId(this, "desktop-gallery-image-tool");
        PreviewSurface.Children.Add(image);
        Inputs.UseToolInputs();
        Inputs.Selected += path =>
        {
            if (CanOpenExport && inputIds.TryGetValue(path, out var id))
                _ = run(() => controller.SelectMediaAsync(id, lifetime.Token));
        };
        Inputs.Toggled += path =>
        {
            if (!CanOpenExport || !inputIds.TryGetValue(path, out var id)) return;
            if (colorGrade) _ = run(() => controller.ToggleMediaSelectionAsync(id, lifetime.Token));
            else
            {
                var draft = controller.State.MultiFrameTool.Draft;
                var roles = new Dictionary<string, WMFrameRole?>(draft.Roles);
                roles[id] = roles.GetValueOrDefault(id) is null ? WMFrameRole.Light : null;
                _ = run(() => controller.UpdateMultiFrameDraftAsync(draft with { Roles = roles }, lifetime.Token));
            }
        };
        Inputs.BoxSelected += paths =>
        {
            if (!CanOpenExport) return;
            var ids = paths.Where(inputIds.ContainsKey).Select(path => inputIds[path]).ToHashSet();
            if (colorGrade) _ = run(() => controller.SetMediaSelectionAsync(ids, controller.State.SessionGeneration, lifetime.Token));
            else
            {
                var draft = controller.State.MultiFrameTool.Draft;
                var roles = inputIds.Values.ToDictionary(id => id, id => ids.Contains(id) ? draft.Roles.GetValueOrDefault(id) ?? WMFrameRole.Light : (WMFrameRole?)null);
                _ = run(() => controller.UpdateMultiFrameDraftAsync(draft with { Roles = roles }, lifetime.Token));
            }
        };
        var footer = new DockPanel { LastChildFill = true };
        Grid.SetRow(footer, 3);
        Children.Add(footer);

        Button Action(string label, Func<Task> command)
        {
            var button = new Button { Content = label, Classes = { "ghost", "compact" } };
            AutomationProperties.SetName(button, label);
            button.Click += async (_, _) => await run(command);
            return button;
        }

        cancelJob = Action("取消任务", controller.CancelActiveJobAsync);
        DockPanel.SetDock(cancelJob, Dock.Right);
        footer.Children.Add(cancelJob);
        footer.Children.Add(status);
        if (colorGrade)
        {
            color = new ColorGradeControls(galleryTool: true);
            gpu = new NativeColorPreview(host.ColorEngine);
            PreviewSurface.Children.Add(gpu);
            gpu.FrameChanged += () => image.IsVisible = !gpu.HasFrame;
            gpu.CapabilityChanged += async capability => { if (Ready) await run(() => controller.SetColorPreviewCapabilityAsync(capability)); };
            gpu.PerformanceMeasured += async sample => { if (Ready) await run(() => controller.RecordColorPreviewPerformanceAsync(sample)); };
            undo = Action("撤销", () => MoveHistoryAsync(false));
            redo = Action("重做", () => MoveHistoryAsync(true));

            async Task ChooseReferenceAsync()
            {
                await using var picked = await pickReference();
                if (!disposed && picked?.Sources.FirstOrDefault() is { } source)
                    await controller.ImportColorReferenceDraftAsync(source, lifetime.Token);
            }
            AutomationProperties.SetName(presets, "调色风格");
            presets.SelectionChanged += async (_, _) =>
            {
                if (!presenting && Ready && presets.SelectedItem is PresetOption item)
                    await run(() => item == ImportCubeOption ? ChooseCubeAsync() : controller.PreviewColorPresetAsync(item.Id, lifetime.Token));
            };
            var looks = new StackPanel { Margin = new Thickness(12, 8), Spacing = 6 };
            var actions = new WrapPanel();
            actions.Children.Add(Action("选择参考图…", ChooseReferenceAsync));
            actions.Children.Add(undo);
            actions.Children.Add(redo);
            looks.Children.Add(actions);
            looks.Children.Add(presets);
            looks.Children.Add(lutSpace);
            Children.Add(looks);
            Grid.SetRow(color, 1);
            Children.Add(color);
            batch = Action("应用到已选照片", () => ApplyColorAsync(WMApplyScope.Selected));
            batch.Margin = new Thickness(12, 0, 12, 8);
            batch.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetRow(batch, 2);
            Children.Add(batch);
            color.RecipeChanged += async recipe => await run(() => controller.UpdateColorDraftAsync(recipe, lifetime.Token));
            color.ApplyRequested += async () => await run(() => ApplyColorAsync(WMApplyScope.Current));
            color.ChooseReferenceRequested += async () => await run(ChooseReferenceAsync);
            color.ClearReferenceRequested += async () => await run(() => controller.ClearColorReferenceDraftAsync(lifetime.Token));
            color.PresetSelected += async id => await run(() => controller.PreviewColorPresetAsync(id, lifetime.Token));
            color.SavePresetRequested += async name => await run(() => controller.SaveColorPresetAsync(name, lifetime.Token));
            color.DeletePresetRequested += async id => await run(() => controller.DeleteColorPresetAsync(id, lifetime.Token));
            color.CancelRequested += async () => await run(() => controller.DiscardTransientEditsAsync(lifetime.Token));
            color.ExportRequested += async () => await run(export);
        }
        else
        {
            stack = new MultiFrameControls(starTrailOnly: true);
            Grid.SetRowSpan(stack, 3);
            Children.Add(stack);
            stack.DraftChanged += async draft => await run(() => controller.UpdateMultiFrameDraftAsync(draft, lifetime.Token));
            stack.PreviewRequested += async () => await run(() => controller.PreviewMultiFrameAsync(true, lifetime.Token));
            stack.ApplyRequested += async () => await run(async () => await GenerateMasterAsync());
            stack.CancelRequested += async () => await run(controller.CancelActiveJobAsync);
            stack.ExportRequested += async () => await run(export);
        }
        controller.Changed += OnStateChanged;
        Present();
    }

    private static readonly PresetOption ImportCubeOption = new("import-cube", "导入 .cube…");
    private bool choosingCube;

    private async Task ChooseCubeAsync()
    {
        if (choosingCube || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        choosingCube = true;
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "导入 sRGB 调色 LUT",
                FileTypeFilter = [new FilePickerFileType("Cube LUT") { Patterns = ["*.cube", "*.CUBE"] }]
            });
            using var file = files.FirstOrDefault();
            if (disposed || file is null) return;
            await using var source = await file.OpenReadAsync();
            await controller.ImportCubePresetAsync(file.Name, source, lifetime.Token);
        }
        finally
        {
            choosingCube = false;
            if (!disposed) Present();
        }
    }

    private sealed record PresetOption(string Id, string Name) { public override string ToString() => Name; }

    public void BindInputs(DesktopAssetRow[] rows,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load,
        Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?> cached)
    {
        inputCount = rows.Length;
        presentInputs = (current, selected) => Inputs.PresentGallery(rows, current, load, _ => false, selected, cached);
    }

    private void PresentInputs(WMWorkspaceState state)
    {
        var roles = IsColor ? null : state.MultiFrameTool.Draft.Roles;
        if (!Ready || ReferenceEquals(shownMedia, state.Media) && ReferenceEquals(shownRoles, roles) && shownCurrentId == state.CurrentMediaId) return;
        shownMedia = state.Media;
        shownRoles = roles;
        shownCurrentId = state.CurrentMediaId;
        var selected = state.Media.Where(m => roles is null ? m.IsSelected : roles.GetValueOrDefault(m.Id) is not null)
            .Select(m => m.OriginalReference!).ToHashSet(PhotoGalleryCatalog.Paths);
        presentInputs?.Invoke(state.CurrentMedia?.OriginalReference, selected);
    }

    public Task CompareAsync(bool original) => Ready && !disposed && IsColor
        ? controller.SetCompareOriginalAsync(original, lifetime.Token) : Task.CompletedTask;

    public async Task InitializeAsync(string[] paths, IReadOnlyDictionary<string, string>? recipes = null)
    {
        var token = lifetime.Token;
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
        await Task.Run(() =>
        {
            foreach (var path in paths)
            {
                token.ThrowIfCancellationRequested();
                if (!File.Exists(path)) throw new FileNotFoundException($"找不到照片「{Path.GetFileName(path)}」，请刷新图库。", path);
            }
        }, token);
        var id = await host.Sessions.CreateEmptyAsync(mode: IsColor ? WMWorkspaceMode.ColorGrade : WMWorkspaceMode.MultiFrame, token: token);
        if (!await host.OpenAsync(id, token)) throw new IOException("无法打开照片工具。");
        await host.GalleryPhotos.ImportAsync(paths, controller.State.SessionGeneration);
        token.ThrowIfCancellationRequested();
        var state = controller.State;
        if (state.Media.Count != paths.Length) throw new IOException(state.ErrorMessage ?? "部分照片读取失败，请检查文件后重试。");
        inputIds = state.Media.ToDictionary(m => m.OriginalReference!, m => m.Id, PhotoGalleryCatalog.Paths);
        controller.SetApplyScope(WMApplyScope.Current);
        if (IsColor)
        {
            await controller.SetAllMediaSelectionAsync(true, state.SessionGeneration, token);
            await RestoreColorAssignmentsAsync(recipes);
            if (gpu?.Capability is { } capability) await controller.SetColorPreviewCapabilityAsync(capability);
        }
        else
        {
            var draft = state.MultiFrameTool.Draft with
            {
                Roles = state.Media.ToDictionary(m => m.Id, _ => (WMFrameRole?)WMFrameRole.Light)
            };
            await controller.UpdateMultiFrameDraftAsync(draft, token);
            await controller.CommitMultiFrameDraftAsync(token);
        }
        token.ThrowIfCancellationRequested();
        initialCursor = controller.State.HistoryCursor;
        Ready = true;
        Present();
    }

    private Task MoveHistoryCoreAsync(bool forward)
    {
        var state = controller.State;
        if (!Ready || applyingColor || !IsColor || state.HasTransientEdits || state.ColorGradeTool.IsBusy) return Task.CompletedTask;
        if (forward && state.CanRedo) return controller.RedoAsync(lifetime.Token);
        return !forward && state.HistoryCursor > initialCursor ? controller.UndoAsync(lifetime.Token) : Task.CompletedTask;
    }

    private async Task<bool> ApplyColorAsync(WMApplyScope scope)
    {
        if (!Ready || disposed || applyingColor || controller.State.ColorGradeTool.IsBusy) return false;
        applyingColor = true;
        Present();
        try
        {
            controller.ClearExportResults();
            await controller.CommitColorDraftAsync(scope, lifetime.Token);
            PublishColorAssignments();
            return controller.State.CurrentMediaId is { } id && controller.HasAppliedColorGrade(id) && !controller.State.HasTransientEdits;
        }
        finally { applyingColor = false; if (!disposed) Present(); }
    }

    private async Task<bool> GenerateMasterAsync()
    {
        if (!Ready || disposed || generating || controller.State.MultiFrameTool.IsBusy) return false;
        generating = true;
        Present();
        try
        {
            if (controller.GetGalleryStarTrailMasterId() is null) controller.ClearExportResults();
            if (controller.State.HasTransientEdits) await controller.CommitMultiFrameDraftAsync(lifetime.Token);
            await controller.ExecuteMultiFrameAsync(true, lifetime.Token);
            return controller.GetGalleryStarTrailMasterId() is not null;
        }
        finally { generating = false; if (!disposed) Present(); }
    }

    public IDesktopExportAdapter CreateExportAdapter(IWMExternalActionService external, Func<WMWorkspaceMedia, IImage?> thumbnail) => IsColor
        ? new ColorGradeDesktopExportAdapter(host, external, thumbnail, commitPendingGradeAsync: () => ApplyColorAsync(WMApplyScope.Current))
        : new StarTrailDesktopExportAdapter(host, external, thumbnailProvider: thumbnail, commitPendingStackAsync: GenerateMasterAsync);

    private void OnStateChanged(WMWorkspaceState state)
    {
        if (Interlocked.Exchange(ref refreshQueued, 1) == 0)
            Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref refreshQueued, 0); if (!disposed) Present(); });
    }

    private void Present()
    {
        var state = controller.State;
        presenting = true;
        try
        {
            if (displayedUrl != state.PreviewUrl)
            {
                var previous = displayed;
                displayed = pixels.AcquirePublished(host, state);
                image.Source = displayed?.Bitmap;
                displayedUrl = state.PreviewUrl;
                previous?.Dispose();
            }
            if (displayed is not null) pixels.AssociatePublished(displayed, host, state);
            if (color is not null)
            {
                var url = state.ColorGradeTool.Reference.PreviewUrl;
                var previous = reference;
                if (url != referenceUrl)
                {
                    reference = url is null ? null : pixels.Acquire(url, () => host.Surfaces.OpenRead(url));
                    referenceUrl = url;
                }
                if (!ReferenceEquals(shownPresets, state.ColorGradeTool.Presets))
                {
                    shownPresets = state.ColorGradeTool.Presets;
                    presets.ItemsSource = shownPresets.Select(p => new PresetOption(p.Id, p.Name)).Append(ImportCubeOption).ToArray();
                    presets.IsVisible = true;
                }
                presets.SelectedItem = presets.Items.OfType<PresetOption>().FirstOrDefault(p => p.Id == state.ColorGradeTool.SelectedPresetId);
                lutSpace.Text = WMFilmLooks.InputSpaceNote(state.ColorGradeTool.Draft.FilmLookId);
                lutSpace.IsVisible = lutSpace.Text is not null;
                color.Present(state, host.ColorEngine.Capability.IsAvailable, reference?.Bitmap);
                if (previous != reference) previous?.Dispose();
                gpu!.Present(state.PreviewPresentation, key =>
                {
                    if (key == displayedUrl && displayed is not null) return NativeColorSource.Capture(key, displayed.Bitmap);
                    using var lease = pixels.Acquire(key, () => host.Surfaces.OpenRead(key));
                    return lease is null ? null : NativeColorSource.Capture(key, lease.Bitmap);
                });
                color.IsEnabled = Ready && !applyingColor && host.ColorEngine.Capability.IsAvailable;
                var count = state.Media.Count(m => m.IsSelected);
                batch!.IsVisible = count > 1;
                batch.IsEnabled = color.IsEnabled && !state.ColorGradeTool.IsBusy;
                batch.Content = $"应用到已选 {count} 张";
                AutomationProperties.SetName(batch, (string)batch.Content);
                undo!.IsEnabled = Ready && !applyingColor && !state.HasTransientEdits && state.HistoryCursor > initialCursor;
                redo!.IsEnabled = Ready && !applyingColor && !state.HasTransientEdits && state.CanRedo;
            }
            else
            {
                stack!.IsEnabled = Ready && !generating;
                stack.Present(state, preparingMaster: generating);
            }
            Inputs.IsEnabled = CanOpenExport;
            PresentInputs(state);
            status.Text = state.ErrorMessage ?? (IsColor && !host.ColorEngine.Capability.IsAvailable
                ? host.ColorEngine.Capability.Error : !Ready ? "正在载入照片…" : state.Message);
            status.IsVisible = !string.IsNullOrWhiteSpace(status.Text);
            cancelJob.IsVisible = state.MultiFrameTool.IsBusy;
        }
        finally { presenting = false; }
        AvailabilityChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        Ready = false;
        lifetime.Cancel();
        controller.Changed -= OnStateChanged;
        Inputs.CloseMenus();
        Inputs.ClearThumbnails();
        image.Source = null;
        gpu?.Dispose();
        color?.Present(controller.State, false, null);
        reference?.Dispose();
        displayed?.Dispose();
        pixels.Dispose();
        await host.DisposeAsync();
        lifetime.Dispose();
        Directory.Delete(directory, recursive: true);
    }
}
