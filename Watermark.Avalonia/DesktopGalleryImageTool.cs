using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    private readonly Border statusBar;
    private readonly PhosphorIcon statusInfoIcon = new("info") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly PhosphorIcon statusErrorIcon = new("warning-circle") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly TextBlock status = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button cancelJob;
    private readonly ColorGradeControls? color;
    private readonly NativeColorPreview? gpu;
    private readonly MultiFrameControls? stack;
    private readonly NativeSelect presets = new() { PlaceholderText = "选择调色风格", Height = 30, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Grid? presetRow;
    private readonly Button? deletePreset, chooseRefButton;
    private readonly TextBlock? photoCountText, batchLabel;
    private IReadOnlyList<WMColorRecipe>? shownPresets;
    private readonly Button? batch, undo, redo;
    private NativePreviewBitmapCache.Lease? displayed, reference;
    private string? displayedUrl, referenceUrl;
    private bool presenting, disposed, generating, applyingColor, presetMutationBusy;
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
    public bool IsBusy => !Ready || applyingColor || generating || controller.State.MultiFrameTool.IsBusy ||
        controller.State.ColorGradeTool is { IsBusy: true } or { ReferenceImportPending: true };
    public bool CanOpenExport => !IsBusy;
    public bool IsColor => color is not null;
    public string ToolTitle => IsColor ? "照片调色" : "星轨合成";
    public string? GalleryId { get; }
    public event Action? AvailabilityChanged;

    public DesktopGalleryImageTool(bool colorGrade, string? galleryId, IWMExportSink? sink,
        Func<Task<WMNativePhotoSelection?>> pickReference, Func<Task> export, Func<Func<Task>, Task> run,
        IWMColorPresetLibrary? presetLibrary = null, IWMImageStackEngine? imageStackEngine = null)
    {
        GalleryId = galleryId;
        directory = Directory.CreateTempSubdirectory("Litograph-tool-").FullName;
        host = new WMNativeWorkspaceHost(directory, exportSink: sink, colorPresetLibrary: presetLibrary, imageStackEngine: imageStackEngine);
        controller = host.Controller;
        RowDefinitions = new("Auto,*,Auto");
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

        Button IconAction(string label, string iconName, string tip, Func<Task> command, int size = 28, IBrush? iconBrush = null)
        {
            var icon = new PhosphorIcon(iconName) { Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(icon, iconBrush ?? StudioTheme.InkSecondary);
            var button = new Button
            {
                Content = icon,
                Width = size,
                Height = size,
                MinWidth = 0,
                MinHeight = 0,
                Padding = default,
                CornerRadius = new CornerRadius(7),
                Background = StudioTheme.CardSurface,
                BorderBrush = StudioTheme.Border,
                BorderThickness = new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            AutomationProperties.SetName(button, label);
            ToolTip.SetTip(button, tip);
            button.Click += async (_, _) => await run(command);
            return button;
        }

        cancelJob = new Button
        {
            Height = 26,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(8, 0),
            CornerRadius = new CornerRadius(6),
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Brush("#FCA5A5"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        var cancelIcon = new PhosphorIcon("x-circle") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(cancelIcon, StudioTheme.Brush("#B91C1C"));
        cancelJob.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                cancelIcon,
                new TextBlock { Text = "取消任务", FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = StudioTheme.Brush("#B91C1C"), VerticalAlignment = VerticalAlignment.Center }
            }
        };
        AutomationProperties.SetName(cancelJob, "取消任务");
        cancelJob.Click += async (_, _) => await run(controller.CancelActiveJobAsync);

        TextElement.SetForeground(statusInfoIcon, StudioTheme.Accent);
        TextElement.SetForeground(statusErrorIcon, StudioTheme.Brush("#B91C1C"));
        var statusIconHost = new Panel { VerticalAlignment = VerticalAlignment.Center, Children = { statusInfoIcon, statusErrorIcon } };
        var statusCopy = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        statusCopy.Children.Add(statusIconHost);
        Grid.SetColumn(status, 1);
        statusCopy.Children.Add(status);
        var footer = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(cancelJob, Dock.Right);
        footer.Children.Add(cancelJob);
        footer.Children.Add(statusCopy);
        statusBar = new Border
        {
            Child = footer,
            Padding = new Thickness(12, 8),
            Background = StudioTheme.Brush("#F4F7FC"),
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            IsVisible = false
        };
        Grid.SetRow(statusBar, 2);
        Children.Add(statusBar);

        if (colorGrade)
        {
            color = new ColorGradeControls(galleryTool: true);
            gpu = new NativeColorPreview(host.ColorEngine);
            PreviewSurface.Children.Add(gpu);
            InitializeSplitCompare();
            gpu.FrameChanged += () =>
            {
                image.IsVisible = !gpu.IsVisible || !gpu.HasFrame;
                if (image.IsVisible) color.SetHistogramSource(displayed?.Bitmap);
            };
            gpu.HistogramUpdated += data =>
            {
                if (!disposed && gpu.IsVisible && gpu.HasFrame) color.SetHistogramData(data);
            };
            gpu.CapabilityChanged += async capability => { if (Ready) await run(() => controller.SetColorPreviewCapabilityAsync(capability)); };
            gpu.PerformanceMeasured += async sample => { if (Ready) await run(() => controller.RecordColorPreviewPerformanceAsync(sample)); };
            undo = IconAction("撤销", "arrow-counter-clockwise", OperatingSystem.IsMacOS() ? "撤销 (⌘Z)" : "撤销 (Ctrl+Z)", () => MoveHistoryAsync(false));
            redo = IconAction("重做", "arrow-clockwise", OperatingSystem.IsMacOS() ? "重做 (⇧⌘Z)" : "重做 (Ctrl+Y)", () => MoveHistoryAsync(true));

            async Task ChooseReferenceAsync()
            {
                await using var picked = await pickReference();
                if (!disposed && picked?.Sources.FirstOrDefault() is { } source)
                    await controller.ImportColorReferenceDraftAsync(source, lifetime.Token);
            }
            async Task MutatePresetAsync(Func<Task> mutate)
            {
                presetMutationBusy = true;
                color.SetPresetMutationBusy(true);
                Present();
                try { await run(mutate); }
                finally
                {
                    presetMutationBusy = false;
                    color.SetPresetMutationBusy(false);
                    if (!disposed) Present();
                }
            }

            AutomationProperties.SetName(presets, "调色风格");
            async void SelectPreset(object? sender, EventArgs e)
            {
                if (!presenting && Ready && presets.SelectedItem is PresetOption item)
                    await run(() => item == ImportCubeOption ? ChooseCubeAsync() : controller.PreviewColorPresetAsync(item.Id, lifetime.Token));
            }
            presets.SelectionChanged += SelectPreset;
            presets.SelectionReselected += SelectPreset;

            var title = new TextBlock
            {
                Text = "照片调色",
                FontSize = 13.5,
                FontWeight = FontWeight.Bold,
                Foreground = StudioTheme.Brush("#182131"),
                VerticalAlignment = VerticalAlignment.Center
            };
            photoCountText = new TextBlock
            {
                Text = "0 张",
                FontSize = 10.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = StudioTheme.Brush("#2463D4"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var countPill = new Border
            {
                Child = photoCountText,
                Padding = new Thickness(6, 1.5),
                Background = StudioTheme.Brush("#162463D4"),
                BorderBrush = StudioTheme.Brush("#362463D4"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                VerticalAlignment = VerticalAlignment.Center
            };
            var titleGroup = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { title, countPill }
            };
            var historyGroup = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { undo, redo }
            };
            var titleRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
            titleRow.Children.Add(titleGroup);
            Grid.SetColumn(historyGroup, 1);
            titleRow.Children.Add(historyGroup);

            var refIcon = new PhosphorIcon("image") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(refIcon, StudioTheme.Accent);
            chooseRefButton = new Button
            {
                Height = 30,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(10, 0),
                CornerRadius = new CornerRadius(6),
                Background = StudioTheme.Brush("#F4F7FC"),
                BorderBrush = StudioTheme.Brush("#C7D7F4"),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        refIcon,
                        new TextBlock { Text = "选择参考图匹配风格", FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = StudioTheme.Brush("#2463D4"), VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };
            AutomationProperties.SetName(chooseRefButton, "选择参考图…");
            ToolTip.SetTip(chooseRefButton, "导入参考图自动匹配色彩风格");
            chooseRefButton.Click += async (_, _) => await run(ChooseReferenceAsync);

            deletePreset = IconAction("删除所选风格", "trash", "删除当前所选风格", () =>
            {
                if (controller.State.ColorGradeTool.SelectedPresetId is { } id)
                    return MutatePresetAsync(() => controller.DeleteColorPresetAsync(id, lifetime.Token));
                return Task.CompletedTask;
            }, size: 30, iconBrush: StudioTheme.Brush("#A84437"));
            presetRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, IsVisible = false };
            presetRow.Children.Add(presets);
            Grid.SetColumn(deletePreset, 1);
            presetRow.Children.Add(deletePreset);

            var styleSectionControls = new StackPanel { Spacing = 7, Children = { presetRow, lutSpace, chooseRefButton } };
            color.SetStyleSectionContent(styleSectionControls);
            InitializeCameraProfileSection(run);

            var headerBar = new Border
            {
                Child = titleRow,
                Padding = new Thickness(12, 8, 12, 8),
                Background = StudioTheme.CardSurface,
                BorderBrush = StudioTheme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            Children.Add(headerBar);

            Grid.SetRow(color, 1);
            Children.Add(color);

            var batchIcon = new PhosphorIcon("check-square") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(batchIcon, StudioTheme.Brush("#1D4ED8"));
            batchLabel = new TextBlock
            {
                Text = "应用到已选照片",
                FontSize = 12.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = StudioTheme.Brush("#1D4ED8"),
                VerticalAlignment = VerticalAlignment.Center
            };
            batch = new Button
            {
                Height = 34,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(12, 0),
                CornerRadius = new CornerRadius(8),
                Background = StudioTheme.AccentSoft,
                BorderBrush = StudioTheme.AccentBorder,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { batchIcon, batchLabel }
                }
            };
            AutomationProperties.SetName(batch, "应用到已选照片");
            batch.Click += async (_, _) => await run(() => ApplyColorAsync(WMApplyScope.Selected));
            color.SetBatchAction(batch);

            color.RecipeChanged += async recipe => await run(() => controller.UpdateColorDraftAsync(recipe, lifetime.Token));
            color.ApplyRequested += async () => await run(() => ApplyColorAsync(WMApplyScope.Current));
            color.ChooseReferenceRequested += async () => await run(ChooseReferenceAsync);
            color.ClearReferenceRequested += async () => await run(() => controller.ClearColorReferenceDraftAsync(lifetime.Token));
            color.PresetSelected += async id => await run(() => controller.PreviewColorPresetAsync(id, lifetime.Token));
            color.SavePresetRequested += async name => await MutatePresetAsync(() => controller.SaveColorPresetAsync(name, lifetime.Token));
            color.DeletePresetRequested += async id => await MutatePresetAsync(() => controller.DeleteColorPresetAsync(id, lifetime.Token));
            color.CancelRequested += async () => await run(() => controller.DiscardTransientEditsAsync(lifetime.Token));
            color.ExportRequested += async () => await run(export);
        }
        else
        {
            stack = new MultiFrameControls(starTrailOnly: true);
            Grid.SetRowSpan(stack, 2);
            Children.Add(stack);
            stack.DraftChanged += async draft => await run(() => controller.UpdateMultiFrameDraftAsync(draft, lifetime.Token));
            stack.PreviewRequested += async () => await run(() => controller.PreviewMultiFrameAsync(true, lifetime.Token));
            stack.CancelRequested += async () => await run(controller.CancelActiveJobAsync);
            stack.ExportRequested += async () => await run(export);
        }

        var leftBorder = new Border
        {
            Width = 1,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = StudioTheme.Border,
            IsHitTestVisible = false,
            ZIndex = 10
        };
        Grid.SetRowSpan(leftBorder, 3);
        Children.Add(leftBorder);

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

    public bool TryCloseDropDown()
    {
        foreach (var control in this.GetVisualDescendants().OfType<Control>())
        {
            if (control is NativeSelect select && select.TryHandleBack()) return true;
            if (control.ContextMenu is { IsOpen: true } menu) { menu.Close(); return true; }
        }
        return false;
    }

    private bool CanMoveHistory(WMWorkspaceState state, bool forward)
    {
        if (!IsColor || IsBusy) return false;
        if (state.HasTransientEdits) return !forward && state.TransientEditMode == WMWorkspaceMode.ColorGrade;
        return forward ? state.CanRedo : state.HistoryCursor > initialCursor;
    }

    private Task MoveHistoryCoreAsync(bool forward)
    {
        var state = controller.State;
        if (!CanMoveHistory(state, forward)) return Task.CompletedTask;
        if (state.HasTransientEdits) return controller.DiscardTransientEditsAsync(lifetime.Token);
        return forward ? controller.RedoAsync(lifetime.Token) : controller.UndoAsync(lifetime.Token);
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

    private async Task<bool> GenerateMasterAsync(CancellationToken cancellationToken)
    {
        if (!Ready || disposed || generating || controller.State.MultiFrameTool.IsBusy) return false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellationToken);
        linked.Token.ThrowIfCancellationRequested();
        generating = true;
        try
        {
            Present();
            controller.ClearExportResults();
            if (controller.State.HasTransientEdits) await controller.CommitMultiFrameDraftAsync(linked.Token);
            await Task.Run(() => controller.ExecuteMultiFrameAsync(useOriginalFrames: true, linked.Token), linked.Token);
            return controller.GetGalleryStarTrailMasterId() is not null;
        }
        finally { generating = false; if (!disposed) Present(); }
    }

    public IDesktopExportAdapter CreateExportAdapter(IWMExternalActionService external, Func<WMWorkspaceMedia, IImage?> thumbnail) => IsColor
        ? new ColorGradeDesktopExportAdapter(host, external, thumbnail, commitPendingGradeAsync: () => ApplyColorAsync(WMApplyScope.Current))
        : new StarTrailDesktopExportAdapter(host, external, GenerateMasterAsync, thumbnailProvider: thumbnail);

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
                    presetRow!.IsVisible = true;
                }
                presets.SelectedItem = presets.Items.OfType<PresetOption>().FirstOrDefault(p => p.Id == state.ColorGradeTool.SelectedPresetId);
                deletePreset!.IsEnabled = !IsBusy && !presetMutationBusy && state.ColorGradeTool.SelectedPresetId is not null && !WMFilmLooks.IsBuiltInPreset(state.ColorGradeTool.SelectedPresetId);
                photoCountText!.Text = $"{state.Media.Count} 张";
                lutSpace.Text = WMFilmLooks.InputSpaceNote(state.ColorGradeTool.Draft.FilmLookId);
                lutSpace.IsVisible = lutSpace.Text is not null;
                if (chooseRefButton is not null)
                    chooseRefButton.IsVisible = state.ColorGradeTool.Draft.ReferenceProfile is null;
                color.Present(state, host.ColorEngine.Capability.IsAvailable, reference?.Bitmap);
                PresentCameraProfiles(state);
                if (previous != reference) previous?.Dispose();
                gpu!.IsVisible = !state.IsComparingOriginal;
                if (gpu.IsVisible)
                    gpu.Present(state.PreviewPresentation, key =>
                    {
                        if (key == displayedUrl && displayed is not null) return NativeColorSource.Capture(key, displayed.Bitmap);
                        using var lease = pixels.Acquire(key, () => host.Surfaces.OpenRead(key));
                        return lease is null ? null : NativeColorSource.Capture(key, lease.Bitmap);
                    });
                image.IsVisible = !gpu.IsVisible || !gpu.HasFrame;
                PresentSplitComparison(state);
                if (image.IsVisible || !color.HasGpuHistogram)
                    color.SetHistogramSource(displayed?.Bitmap);
                color.IsEnabled = Ready && !applyingColor && host.ColorEngine.Capability.IsAvailable;
                var count = state.Media.Count(m => m.IsSelected);
                var batchText = $"应用到已选 {count} 张";
                color.SetBatchActionVisible(count > 1);
                batch!.IsEnabled = color.IsEnabled && !state.ColorGradeTool.IsBusy;
                batchLabel!.Text = batchText;
                AutomationProperties.SetName(batch, batchText);
                undo!.IsEnabled = CanMoveHistory(state, false);
                redo!.IsEnabled = CanMoveHistory(state, true);
            }
            else
            {
                stack!.IsEnabled = Ready && !generating;
                stack.Present(state, preparingMaster: generating);
            }
            Inputs.IsEnabled = CanOpenExport;
            PresentInputs(state);
            var errorMessage = state.ErrorMessage ?? (IsColor && !host.ColorEngine.Capability.IsAvailable ? host.ColorEngine.Capability.Error : null);
            var statusText = errorMessage ?? (!Ready ? "正在载入照片…" : state.Message);
            var hasError = !string.IsNullOrWhiteSpace(errorMessage);
            status.Text = statusText;
            status.IsVisible = !string.IsNullOrWhiteSpace(statusText);
            cancelJob.IsVisible = state.MultiFrameTool.IsBusy;
            statusBar.IsVisible = status.IsVisible || cancelJob.IsVisible;
            if (statusBar.IsVisible)
            {
                statusBar.Background = hasError ? StudioTheme.Brush("#FEF2F2") : StudioTheme.Brush("#F4F7FC");
                statusBar.BorderBrush = hasError ? StudioTheme.Brush("#FECACA") : StudioTheme.Border;
                var ink = hasError ? StudioTheme.Brush("#B91C1C") : StudioTheme.InkSecondary;
                status.Foreground = ink;
                statusInfoIcon.IsVisible = status.IsVisible && !hasError;
                statusErrorIcon.IsVisible = status.IsVisible && hasError;
            }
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
        DisposeSplitCompare();
        gpu?.Dispose();
        color?.Present(controller.State, false, null);
        reference?.Dispose();
        displayed?.Dispose();
        pixels.Dispose();
        await host.DisposeAsync();
        lifetime.Dispose();
        WMNativeWorkspaceHost.ReleaseStandaloneDatabases(directory);
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
