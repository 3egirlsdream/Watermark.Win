using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia;

/// <summary>A native presentation of the canonical workspace controller.</summary>
public sealed class PhotoWorkspaceWindow : Window
{
    private readonly WMNativeWorkspaceHost host;
    private readonly Func<WMCanvas> getTemplate;
    private readonly StackPanel mediaList = new() { Spacing = 5, Margin = new Thickness(8) };
    private readonly Image preview = new() { Stretch = Stretch.Uniform, Margin = new Thickness(32) };
    private readonly TextBlock caption = new() { Text = "导入照片开始处理", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.SlateGray };
    private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0) };
    private readonly TextBlock toastText = new() { Foreground = Brushes.White };
    private readonly Border toast;
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly ComboBox format = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox scope = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown quality = new() { Minimum = 60, Maximum = 100, Increment = 1, Value = 92, ShowButtonSpinner = false };
    private readonly NumericUpDown maximumEdge = new() { Minimum = 0, Maximum = 16384, Increment = 100, Value = 0, ShowButtonSpinner = false };
    private readonly Button undo;
    private readonly Button redo;
    private readonly Button cancel;
    private readonly ToggleButton compare;
    private readonly CropCanvas cropCanvas = new() { IsVisible = false };
    private readonly CropControls cropControls = new();
    private readonly ScrollViewer cropSettings;
    private readonly ScrollViewer normalSettings;
    private readonly ScrollViewer mediaScroll;
    private readonly Button crop;
    private readonly ColorGradeControls colorControls = new();
    private readonly MultiFrameControls multiFrameControls = new();
    private readonly ComboBox modeSwitcher = new() { Width = 100, VerticalAlignment = VerticalAlignment.Center };
    private bool syncingMode;
    private string? referenceUrl;
    private Bitmap? referenceBitmap;
    private readonly List<Control> blockedWhileCropping = [];
    private string? cropSourceUrl;
    private bool wasCropping;
    private readonly Dictionary<string, (string Url, Bitmap Bitmap)> thumbnails = new(StringComparer.Ordinal);
    private Bitmap? displayed;
    private string? displayedUrl;
    private string? mediaSignature;
    private string? lastError;
    private int refreshQueued;
    private bool initialized;
    private bool closing;
    private bool closed;
    private bool updatingCompare;

    private sealed record Option<T>(T Value, string Label) { public override string ToString() => Label; }

    public PhotoWorkspaceWindow(Func<WMCanvas> getTemplate, string? workingRoot = null)
    {
        this.getTemplate = getTemplate;
        host = new WMNativeWorkspaceHost(workingRoot ?? Path.Combine(NativeApplicationPaths.DataRoot, "workspaces"));
        Title = "轻影 / 图片工作台"; Width = 1360; Height = 860; MinWidth = 1000; MinHeight = 640;
        var root = new Grid { RowDefinitions = new RowDefinitions("44,*,30") };
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(10, 6) };
        toolbar.Children.Add(Command("plus-square", "新建工作台", async () => { await host.CreateAsync(); }));
        toolbar.Children.Add(Command("clock-counter-clockwise", "最近工作台", OpenRecentAsync));
        toolbar.Children.Add(Command("images", "导入图片", ImportAsync));
        undo = Command("arrow-counter-clockwise", "撤销", () => host.Controller.UndoAsync()); toolbar.Children.Add(undo);
        redo = Command("arrow-clockwise", "重做", () => host.Controller.RedoAsync()); toolbar.Children.Add(redo);
        compare = new ToggleButton { Content = "对比原图", MinHeight = 30, FontSize = 12,
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            Classes = { "compare" } };
        compare.IsCheckedChanged += async (_, _) =>
        { if (!updatingCompare) await RunAsync(() => host.Controller.SetCompareOriginalAsync(compare.IsChecked == true)); };
        toolbar.Children.Add(compare);
        cancel = Command("stop-circle", "取消任务", () => host.Controller.CancelActiveJobAsync()); toolbar.Children.Add(cancel);
        toolbar.Children.Add(Command("trash", "移除选中图片", () => host.Controller.RemoveMediaAsync(
            host.Controller.State.Media.Where(media => media.IsSelected).Select(media => media.Id).ToArray())));
        modeSwitcher.ItemsSource = new[] { new Option<WMWorkspaceMode>(WMWorkspaceMode.Template, "模板"), new Option<WMWorkspaceMode>(WMWorkspaceMode.ColorGrade, "调色"), new Option<WMWorkspaceMode>(WMWorkspaceMode.MultiFrame, "多帧") };
        modeSwitcher.SelectedIndex = 0; AutomationProperties.SetName(modeSwitcher, "图片工作区");
        modeSwitcher.SelectionChanged += async (_, _) =>
        {
            if (syncingMode || !initialized || modeSwitcher.SelectedItem is not Option<WMWorkspaceMode> option) return;
            await RunAsync(async () =>
            {
                if (host.Controller.State.TransientEditMode == WMWorkspaceMode.MultiFrame)
                    await host.Controller.CommitMultiFrameDraftAsync();
                await host.Controller.SetModeAsync(option.Value);
                if (option.Value == WMWorkspaceMode.ColorGrade) host.Controller.SetApplyScope(WMApplyScope.Current);
            });
        };
        toolbar.Children.Add(modeSwitcher);
        crop = Command("crop", "裁切", async () =>
        {
            if (host.Controller.State.HasTransientEdits)
            { ShowToast("请先应用、保存或取消当前调整"); return; }
            await host.Controller.BeginCropEditAsync(); cropCanvas.Focus();
        });
        toolbar.Children.Add(crop);
        blockedWhileCropping.AddRange(toolbar.Children.Where(control => control != cancel && control != crop));
        root.Children.Add(new Border { Background = Brushes.White, Child = toolbar });
        var work = new Grid { ColumnDefinitions = new ColumnDefinitions("216,*,300") };
        mediaScroll = new ScrollViewer { Content = mediaList, Background = Brushes.White };
        work.Children.Add(mediaScroll);
        var stage = new Grid { Background = Brush("#ECEEF2") }; stage.Children.Add(preview); stage.Children.Add(caption); stage.Children.Add(cropCanvas);
        work.Children.Add(At(stage, 1));
        var settings = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
        settings.Children.Add(new TextBlock { Text = "模板", FontWeight = FontWeight.SemiBold });
        scope.ItemsSource = new[] { new Option<WMApplyScope>(WMApplyScope.Selected, "选中图片"), new Option<WMApplyScope>(WMApplyScope.Current, "当前图片") };
        scope.SelectedIndex = 0; AutomationProperties.SetName(scope, "应用范围"); settings.Children.Add(scope);
        settings.Children.Add(Command("frame-corners", "应用编辑器当前模板", ApplyTemplateAsync));
        settings.Children.Add(Command("x", "移除模板", () => host.Controller.CommitTemplateAsync(new(null, null), ApplyScope)));
        settings.Children.Add(new Separator());
        settings.Children.Add(new TextBlock { Text = "导出", FontWeight = FontWeight.SemiBold });
        var formats = new List<Option<WMExportFormat>> { new(WMExportFormat.Jpeg8, "JPEG 8-bit") };
        if (host.Capabilities.Probe(WMImagingFeature.Png16).IsAvailable) formats.Add(new(WMExportFormat.Png16, "PNG 16-bit"));
        if (host.Capabilities.Probe(WMImagingFeature.Tiff16).IsAvailable) formats.Add(new(WMExportFormat.Tiff16, "TIFF 16-bit"));
        format.ItemsSource = formats; format.SelectedIndex = 0; AutomationProperties.SetName(format, "导出格式");
        settings.Children.Add(format);
        settings.Children.Add(new TextBlock { Text = "JPEG 质量" }); settings.Children.Add(quality);
        settings.Children.Add(new TextBlock { Text = "最长边（0 为原始分辨率）" }); settings.Children.Add(maximumEdge);
        settings.Children.Add(Command("export", "导出选中图片", ExportAsync));
        normalSettings = new ScrollViewer { Content = settings, Background = Brush("#FBFBFC") };
        cropSettings = new ScrollViewer { Content = cropControls, Background = Brush("#FBFBFC"), IsVisible = false };
        work.Children.Add(At(normalSettings, 2)); work.Children.Add(At(cropSettings, 2));
        work.Children.Add(At(colorControls, 2)); colorControls.IsVisible = false;
        work.Children.Add(At(multiFrameControls, 2)); multiFrameControls.IsVisible = false;
        multiFrameControls.DraftChanged += async draft => await RunAsync(() => host.Controller.UpdateMultiFrameDraftAsync(draft));
        multiFrameControls.PreviewRequested += async () => await RunAsync(() => host.Controller.PreviewMultiFrameAsync());
        multiFrameControls.ApplyRequested += async () => await RunAsync(async () =>
        {
            await host.Controller.CommitMultiFrameDraftAsync();
            await host.Controller.ExecuteMultiFrameAsync(); ThrowWorkspaceError(); ShowToast("多帧合成已应用");
        });
        multiFrameControls.SaveRequested += async () => await RunAsync(async () =>
        { await host.Controller.CommitMultiFrameDraftAsync(); ThrowWorkspaceError(); ShowToast("多帧配置已保存"); });
        multiFrameControls.DiscardRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        multiFrameControls.CancelRequested += async () => await RunAsync(() => host.Controller.CancelActiveJobAsync());
        multiFrameControls.ExportRequested += async () => await RunAsync(ExportAsync);
        colorControls.RecipeChanged += async recipe => await RunAsync(() => host.Controller.UpdateColorDraftAsync(recipe));
        colorControls.ScopeChanged += value => host.Controller.SetApplyScope(value);
        colorControls.ApplyRequested += async () => await RunAsync(async () =>
        { await host.Controller.CommitColorDraftAsync(host.Controller.State.ApplyScope); ThrowWorkspaceError(); ShowToast("调色已应用"); });
        colorControls.CancelRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        colorControls.ChooseReferenceRequested += async () => await RunAsync(ChooseColorReferenceAsync);
        colorControls.ClearReferenceRequested += async () => await RunAsync(() => host.Controller.ClearColorReferenceAsync());
        colorControls.SavePresetRequested += async name => await RunAsync(async () =>
        { await host.Controller.SaveColorPresetAsync(name); ShowToast("调色风格已保存"); });
        colorControls.PresetSelected += async id => await RunAsync(() => host.Controller.ApplyColorPresetAsync(id));
        colorControls.DeletePresetRequested += async id => await RunAsync(() => DeleteColorPresetAsync(id));
        colorControls.ExportRequested += async () => await RunAsync(ExportAsync);
        cropCanvas.SettingsChanged += async value => await RunAsync(() => host.Controller.UpdateCropDraftAsync(value));
        cropControls.SettingsChanged += async value => await RunAsync(() => host.Controller.UpdateCropDraftAsync(value));
        cropCanvas.ApplyRequested += async () => await RunAsync(ApplyCropAsync);
        cropControls.ApplyRequested += async () => await RunAsync(ApplyCropAsync);
        cropCanvas.CancelRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        cropControls.CancelRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        cropControls.ViewResetRequested += () => cropCanvas.FitView();
        Grid.SetRow(work, 1); root.Children.Add(work); Grid.SetRow(status, 2); root.Children.Add(status);
        var overlay = new Grid(); overlay.Children.Add(root);
        toast = new Border { Child = toastText, Background = Brush("#292B31"), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 10), Margin = new Thickness(20, 20, 20, 50), IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
        overlay.Children.Add(toast); Content = overlay;
        toastTimer.Tick += (_, _) => { toast.IsVisible = false; toastTimer.Stop(); };
        host.Controller.Changed += OnStateChanged;
        Opened += async (_, _) => await RunAsync(async () => { await host.CreateAsync(); initialized = true; Refresh(); });
        Closing += async (_, e) =>
        {
            if (closed) return;
            e.Cancel = true;
            if (closing) return;
            closing = true;
            host.Controller.CancelCurrentOperation();
            try
            {
                await host.DisposeAsync();
                host.Controller.Changed -= OnStateChanged;
                displayed?.Dispose(); displayed = null;
                foreach (var thumbnail in thumbnails.Values) thumbnail.Bitmap.Dispose();
                thumbnails.Clear();
                cropCanvas.Dispose();
                referenceBitmap?.Dispose(); referenceBitmap = null;
                toastTimer.Stop(); closed = true; Close();
            }
            finally { closing = false; }
        };
        DragDrop.SetAllowDrop(stage, true);
        stage.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = !wasCropping && !host.Controller.State.MultiFrameTool.IsBusy && e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None);
        stage.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var files = e.Data.GetFiles()?.OfType<IStorageFile>().ToArray();
            if (wasCropping || host.Controller.State.MultiFrameTool.IsBusy || files is not { Length: > 0 }) return;
            await RunAsync(() => ImportFilesAsync(files));
        });
    }

    private WMApplyScope ApplyScope => scope.SelectedItem is Option<WMApplyScope> option ? option.Value : WMApplyScope.Selected;
    private static T At<T>(T control, int column) where T : Control { Grid.SetColumn(control, column); return control; }
    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    private Button Command(string icon, string label, Func<Task> command)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new PhosphorIcon(icon)); content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, Classes = { "tool" } };
        AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => await RunAsync(command); return button;
    }

    private async Task RunAsync(Func<Task> command)
    {
        if (closed || closing) return;
        try { await command(); }
        catch (OperationCanceledException) { ShowToast("已取消"); }
        catch (Exception ex) { ShowToast(ex.Message, true); }
    }

    private void OnStateChanged(WMWorkspaceState state)
    {
        if (Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref refreshQueued, 0); if (!closed) Refresh(); });
    }

    private void Refresh()
    {
        var state = host.Controller.State;
        if (state.ErrorMessage is { Length: > 0 } error && error != lastError) ShowToast(error, true);
        lastError = state.ErrorMessage;
        var cropping = state.TransientEditMode == WMWorkspaceMode.Crop;
        var coloring = !cropping && state.Mode == WMWorkspaceMode.ColorGrade;
        var stacking = !cropping && state.Mode == WMWorkspaceMode.MultiFrame;
        normalSettings.IsVisible = !cropping && !coloring && !stacking; cropSettings.IsVisible = cropping; colorControls.IsVisible = coloring; multiFrameControls.IsVisible = stacking;
        syncingMode = true;
        try { modeSwitcher.SelectedIndex = state.Mode == WMWorkspaceMode.MultiFrame ? 2 : state.Mode == WMWorkspaceMode.ColorGrade ? 1 : 0; }
        finally { syncingMode = false; }
        if (state.ColorGradeTool.Reference.PreviewUrl != referenceUrl)
        {
            using var stream = state.ColorGradeTool.Reference.PreviewUrl is { } url ? host.Surfaces.OpenRead(url) : null;
            var bitmap = stream is null ? null : Bitmap.DecodeToWidth(stream, 256);
            referenceBitmap?.Dispose(); referenceBitmap = bitmap; referenceUrl = state.ColorGradeTool.Reference.PreviewUrl;
        }
        colorControls.Present(state, host.ColorEngine.Capability.IsAvailable, referenceBitmap);
        multiFrameControls.Present(state);
        preview.IsVisible = !cropping; cropCanvas.IsVisible = cropping; mediaScroll.IsEnabled = !cropping;
        foreach (var control in blockedWhileCropping) control.IsEnabled = !cropping;
        crop.IsEnabled = !cropping && state.CurrentMediaId is not null && !state.CanCancel;
        if (cropping && state.CurrentMedia is { } cropMedia)
        {
            var sourceUrl = host.Controller.GetMediaPreviewUrl(cropMedia.Id);
            if (sourceUrl != cropSourceUrl)
            {
                using var content = sourceUrl is null ? null : host.Surfaces.OpenRead(sourceUrl);
                cropCanvas.SetSource(sourceUrl, content, cropMedia.Artifact.Width, cropMedia.Artifact.Height);
                cropSourceUrl = sourceUrl;
            }
            if (!wasCropping) { cropCanvas.FitView(); cropCanvas.Focus(); }
            cropCanvas.SetSettings(state.CropTool.Draft);
            cropControls.Present(state.CropTool.Draft, cropMedia.Artifact.Width, cropMedia.Artifact.Height);
        }
        wasCropping = cropping;
        updatingCompare = true;
        try { compare.IsChecked = state.IsComparingOriginal; }
        finally { updatingCompare = false; }
        undo.IsEnabled = !cropping && state.CanUndo; redo.IsEnabled = !cropping && state.CanRedo; cancel.IsEnabled = state.CanCancel;
        if (state.MultiFrameTool.IsBusy)
        {
            foreach (var control in blockedWhileCropping) control.IsEnabled = false;
            crop.IsEnabled = false; undo.IsEnabled = redo.IsEnabled = false; compare.IsEnabled = false; mediaScroll.IsEnabled = false;
        }
        cancel.IsEnabled |= state.MultiFrameTool.IsBusy;
        status.Text = state.CanCancel ? state.Message + $"  {state.Progress:0}%" : $"{state.Media.Count} 张图片 · 已选 {state.Media.Count(media => media.IsSelected)} 张";
        caption.IsVisible = !cropping && state.PreviewUrl is null;
        if (!string.Equals(displayedUrl, state.PreviewUrl, StringComparison.Ordinal))
        {
            using var stream = state.PreviewUrl is { } url ? host.Surfaces.OpenRead(url) : null;
            var next = stream is null ? null : new Bitmap(stream);
            preview.Source = next; displayed?.Dispose(); displayed = next; displayedUrl = state.PreviewUrl;
        }
        var signature = state.SessionId + string.Join('|', state.Media.Select(media =>
            $"{media.Id}:{media.IsSelected}:{host.Controller.GetMediaPreviewUrl(media.Id)}")) + state.CurrentMediaId;
        if (signature == mediaSignature) return;
        mediaSignature = signature; mediaList.Children.Clear();
        var activeIds = state.Media.Select(media => media.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var removed in thumbnails.Keys.Where(id => !activeIds.Contains(id)).ToArray())
        { thumbnails[removed].Bitmap.Dispose(); thumbnails.Remove(removed); }
        foreach (var media in state.Media)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 2) };
            var selected = new CheckBox { IsChecked = media.IsSelected, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(selected, "选择 " + media.DisplayName);
            selected.IsCheckedChanged += async (_, _) => await RunAsync(() => host.Controller.ToggleMediaSelectionAsync(media.Id));
            var content = new StackPanel { Spacing = 5 };
            var url = host.Controller.GetMediaPreviewUrl(media.Id);
            thumbnails.TryGetValue(media.Id, out var cached);
            if (url != cached.Url)
            {
                using var stream = url is null ? null : host.Surfaces.OpenRead(url);
                var next = stream is null ? null : Bitmap.DecodeToWidth(stream, 160);
                cached.Bitmap?.Dispose(); thumbnails.Remove(media.Id);
                if (next is not null && url is not null) thumbnails[media.Id] = (url, next);
            }
            if (thumbnails.TryGetValue(media.Id, out var thumbnail))
                content.Children.Add(new Image { Source = thumbnail.Bitmap, Height = 90, Stretch = Stretch.Uniform });
            content.Children.Add(new TextBlock { Text = media.DisplayName, TextTrimming = TextTrimming.CharacterEllipsis });
            var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left, Background = state.CurrentMediaId == media.Id ? Brush("#E8EDF8") : Brushes.Transparent };
            AutomationProperties.SetName(button, media.DisplayName);
            ToolTip.SetTip(button, media.DisplayName);
            button.Click += async (_, _) => await RunAsync(() => host.Controller.SelectMediaAsync(media.Id));
            row.Children.Add(selected); row.Children.Add(At(button, 1)); mediaList.Children.Add(row);
        }
    }

    private async Task ApplyCropAsync()
    {
        await host.Controller.CommitCropDraftAsync();
        if (host.Controller.State.ErrorMessage is { Length: > 0 } error) throw new InvalidOperationException(error);
        ShowToast("裁切已应用");
    }

    private void ThrowWorkspaceError()
    { if (host.Controller.State.ErrorMessage is { Length: > 0 } error) throw new InvalidOperationException(error); }

    private async Task ChooseColorReferenceAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        { Title = "选择调色参考图", AllowMultiple = false, FileTypeFilter = [FilePickerFileTypes.ImageAll] });
        if (files.FirstOrDefault() is not { } file) return;
        await using var source = new WMPhotoImportSource(file.Name, async token =>
        { token.ThrowIfCancellationRequested(); return await file.OpenReadAsync(); });
        await host.Controller.ImportColorReferenceAsync(source); ThrowWorkspaceError(); ShowToast("参考风格已匹配");
    }

    private async Task DeleteColorPresetAsync(string id)
    {
        var preset = host.Controller.State.ColorGradeTool.Presets.FirstOrDefault(item => item.Id == id);
        if (preset is null) return;
        var dialog = new Window { Title = "删除调色风格", Width = 400, Height = 180, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var content = new StackPanel { Margin = new Thickness(20), Spacing = 20 };
        content.Children.Add(new TextBlock { Text = $"删除“{preset.Name}”？", TextWrapping = TextWrapping.Wrap });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        var no = new Button { Content = "取消" }; no.Click += (_, _) => dialog.Close(false);
        var yes = new Button { Content = "删除" }; yes.Click += (_, _) => dialog.Close(true);
        actions.Children.Add(no); actions.Children.Add(yes); content.Children.Add(actions); dialog.Content = content;
        if (await dialog.ShowDialog<bool>(this)) { await host.Controller.DeleteColorPresetAsync(id); ShowToast("调色风格已删除"); }
    }

    private async Task OpenRecentAsync()
    {
        if (!initialized) return;
        var sessions = await host.Sessions.ListRecentAsync(20);
        var selection = await new WorkspaceSessionsWindow(sessions, host.Controller.State.SessionId).ShowDialog<string?>(this);
        if (selection is null || closing || closed) return;
        if (!await host.OpenAsync(selection))
            ShowToast(host.Controller.State.ErrorMessage ?? "无法打开工作台", true);
    }

    private async Task ImportAsync()
    {
        if (!initialized) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "导入图片", AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("照片与 RAW") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.tif", "*.tiff", "*.dng", "*.cr2", "*.cr3", "*.nef", "*.arw", "*.raf", "*.orf", "*.rw2"] }]
        });
        await ImportFilesAsync(files);
    }

    private Task ImportFilesAsync(IReadOnlyList<IStorageFile> files) =>
        host.Controller.ImportMediaAsync(files.Select(file => (IWMPhotoImportSource)new WMPhotoImportSource(file.Name,
            async token => { token.ThrowIfCancellationRequested(); return await file.OpenReadAsync(); })).ToArray());

    private async Task ApplyTemplateAsync()
    {
        if (!initialized) return;
        var template = getTemplate();
        var edit = new WMWorkspaceTemplateEdit(template.ID, Global.CanvasSerialize(template));
        if (WMPosterAssetSlots.OrderedPhotoSlots(template).Count > 1 || !template.HasPrimaryImage)
        {
            var sources = host.Controller.State.Media.Where(media => ApplyScope switch
            {
                WMApplyScope.Current => media.Id == host.Controller.State.CurrentMediaId,
                _ => media.IsSelected
            }).Select(media => (IWMPhotoImportSource)new WMPhotoImportSource(media.DisplayName,
                _ => Task.FromResult<Stream>(File.OpenRead(media.Artifact.FilePath)))).ToArray();
            await host.Controller.ApplyPosterAsync(edit, sources, imagesFirst: false);
        }
        else
        {
            if (!host.Controller.State.Media.Any(media => ApplyScope == WMApplyScope.Current
                    ? media.Id == host.Controller.State.CurrentMediaId : media.IsSelected))
            { ShowToast("请先导入并选择图片"); return; }
            await host.Controller.CommitTemplateAsync(edit, ApplyScope);
        }
        if (host.Controller.State.ErrorMessage is { Length: > 0 } error) throw new InvalidOperationException(error);
        ShowToast("模板已应用");
    }

    private async Task ExportAsync()
    {
        if (!initialized) return;
        if (host.Controller.State.HasTransientEdits) { ShowToast("请先应用或取消当前调整再导出"); return; }
        var selected = host.Controller.State.Media.Where(media => media.IsSelected).Select(media => media.Id).ToArray();
        if (selected.Length == 0) { ShowToast("请先选择要导出的图片"); return; }
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "选择导出文件夹" });
        var directory = folders.FirstOrDefault()?.TryGetLocalPath();
        if (directory is null) return;
        var outputFormat = format.SelectedItem is Option<WMExportFormat> option ? option.Value : WMExportFormat.Jpeg8;
        var edge = maximumEdge.Value is > 0 ? (int?)maximumEdge.Value : null;
        var result = await host.Controller.ExportAsync(new WMExportRequest(selected, outputFormat, edge,
            (int)(quality.Value ?? 92), WMExportDestinationKind.SystemPicker) { DestinationDirectory = directory });
        var completed = result.Items.Count(item => item.Status == WMExportItemStatus.Succeeded);
        ShowToast($"已导出 {completed}/{result.Items.Count} 张图片", !result.IsSuccess);
    }

    private void ShowToast(string text, bool error = false)
    {
        if (closing || closed) return;
        toastText.Text = text; toast.Background = Brush(error ? "#A82D36" : "#292B31");
        toast.IsVisible = true; toastTimer.Stop(); toastTimer.Start();
    }
}
