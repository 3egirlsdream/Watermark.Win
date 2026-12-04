using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

internal sealed class CollagePhotoControls(
    Func<WMTemplateEditorState?> getEditor, Func<bool> canEdit, Func<string, bool, IWMPhotoPicker> picker,
    Action<bool> setBusy, Action<string, bool> notice) : Grid
{
    private WMTemplateEditorState editor => getEditor()!;
    private string? pickedPhotoDirectory;
    private static readonly DataFormat<string> FrameDragFormat =
        DataFormat.CreateStringApplicationFormat("com.3egirlsdream.watermark.collage-frame");
    private bool CanEditCollage => canEdit() && getEditor() is { IsTransactionActive: false } current
        && current.Draft.PosterManifest.Kind == WMTemplateKind.Collage;

    private readonly ScrollViewer list = new();
    private Button? batch;
    private WMTemplateEditorState? displayed;

    public void Refresh()
    {
        var current = getEditor();
        IsVisible = current?.Draft.PosterManifest.Kind == WMTemplateKind.Collage;
        if (!ReferenceEquals(displayed, current)) list.Offset = default;
        displayed = current;
        if (!IsVisible) { list.Content = null; return; }
        if (batch is null) BuildPane();
        var frames = WMCollageTemplate.Frames(editor.Draft);
        batch!.IsEnabled = frames.Any(f => !f.IsLocked && string.IsNullOrEmpty(f.Path));
        var rows = new StackPanel { Spacing = 2 };
        for (var i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            var row = new Grid { ColumnDefinitions = new("22,*,Auto"), Height = 32, Background = Brushes.Transparent };
            var grip = new Border { Child = new PhosphorIcon("dots-six") { Width = 16, Height = 16, RenderTransform = new RotateTransform(90) },
                Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
            AutomationProperties.SetName(grip, $"拖动第 {i + 1} 张照片");
            Point? start = null;
            grip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed || !CanEditCollage
                    || frame.IsLocked || string.IsNullOrEmpty(frame.Path)) return;
                start = e.GetPosition(grip);
                e.Pointer.Capture(grip);
                e.Handled = true;
            };
            grip.PointerMoved += async (_, e) =>
            {
                if (start is not { } at || ((Vector)(e.GetPosition(grip) - at)).Length < 4 || !e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed
                    || !CanEditCollage || frame.IsLocked || string.IsNullOrEmpty(frame.Path)) return;
                start = null;
                e.Pointer.Capture(null);
                using var data = new DataTransfer();
                data.Add(DataTransferItem.Create(FrameDragFormat, frame.ID));
                await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move);
            };
            grip.PointerReleased += (_, e) => { if (e.Pointer.Captured == grip) e.Pointer.Capture(null); };
            grip.PointerCaptureLost += (_, _) => start = null;
            row.Children.Add(grip);
            var fileName = string.IsNullOrEmpty(frame.Path) ? "空框" : Path.GetFileName(frame.Path);
            var select = ActionButton($"{i + 1} · {fileName}", () => editor.Select(frame.ID));
            select.HorizontalContentAlignment = HorizontalAlignment.Left;
            ToolTip.SetTip(select, $"{frame.Name} · {fileName}");
            if (frame.ID == editor.SelectedControlId) select.Background = StudioTheme.SubtleSurface;
            Grid.SetColumn(select, 1); row.Children.Add(select);
            var choose = ActionButton("选图", () => _ = PickAsync(frame.ID));
            choose.IsEnabled = !frame.IsLocked;
            Grid.SetColumn(choose, 2); row.Children.Add(choose);
            DragDrop.SetAllowDrop(row, true);
            row.AddHandler(DragDrop.DragOverEvent, (_, e) =>
            {
                e.DragEffects = CanEditCollage && !frame.IsLocked && e.DataTransfer.Contains(FrameDragFormat)
                    ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            });
            row.AddHandler(DragDrop.DropEvent, (_, e) =>
            {
                if (CanEditCollage && e.DataTransfer.TryGetValue(FrameDragFormat) is string from)
                {
                    MoveCollagePhoto(from, frame.ID);
                    e.DragEffects = DragDropEffects.Move;
                }
                else e.DragEffects = DragDropEffects.None;
                e.Handled = true;
            });
            rows.Children.Add(row);
        }
        list.Content = rows;
    }

    private void BuildPane()
    {
        RowDefinitions = new RowDefinitions("Auto,Auto,*");
        RowSpacing = 9;
        Margin = new Thickness(12);
        Children.Add(new TextBlock { Text = "拼图照片", FontWeight = FontWeight.SemiBold, FontSize = 15,
            Foreground = StudioTheme.InkPrimary });
        var actions = new WrapPanel { ItemSpacing = 5, LineSpacing = 4 };
        var addFrame = ActionButton("添加占位框", () =>
        {
            if (!CanEditCollage) return;
            WMContainer? frame = null;
            editor.Mutate("添加图片占位框", () => frame = WMCollageTemplate.AddFrame(editor.Draft));
            editor.Select(frame!.ID);
        });
        addFrame.Background = StudioTheme.AccentSoft;
        addFrame.Foreground = StudioTheme.Accent;
        actions.Children.Add(addFrame);
        batch = ActionButton("批量选图", () => _ = PickAsync());
        actions.Children.Add(batch);
        Grid.SetRow(actions, 1);
        Children.Add(actions);
        AutomationProperties.SetName(list, "照片顺序");
        Grid.SetRow(list, 2);
        Children.Add(list);
    }

    private static Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, Padding = new Thickness(6, 3), MinHeight = 26,
            HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "color-action" } };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private void MoveCollagePhoto(string sourceId, string destinationId)
    {
        editor.Mutate("调整照片顺序", () => WMCollageTemplate.MovePhoto(editor.Draft, sourceId, destinationId),
            WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint);
    }

    public void ReleaseFiles()
    {
        if (pickedPhotoDirectory is not null) WMTemplateStore.TryDeleteDirectory(pickedPhotoDirectory);
        pickedPhotoDirectory = null;
    }

    public void StageLegacyPhotos(WMTemplateEditorState loaded, string? templateDirectory)
    {
        // A legacy package may still contain source photos. Saving replaces that folder with
        // the portable template, so keep session-owned copies for preview, undo and generation.
        if (loaded.Draft.PosterManifest.Kind == WMTemplateKind.Collage && templateDirectory is not null)
        {
            var copies = new Dictionary<string, string>(OperatingSystem.IsWindows()
                ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var frame in WMCollageTemplate.Frames(loaded.Draft))
            {
                if (string.IsNullOrWhiteSpace(frame.Path) || copies.ContainsKey(frame.Path) || !File.Exists(frame.Path)) continue;
                var relative = Path.GetRelativePath(templateDirectory, frame.Path);
                if (Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                pickedPhotoDirectory ??= Directory.CreateTempSubdirectory("Litograph-Collage-").FullName;
                var copy = Path.Combine(pickedPhotoDirectory, Guid.NewGuid().ToString("N"), Path.GetFileName(relative));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(frame.Path, copy);
                copies.Add(frame.Path, copy);
            }
            if (copies.Count > 0) loaded.MarkSavedWithResources(copies);
        }
    }

    public async Task PickAsync(string? target = null)
    {
        if (!CanEditCollage) return;
        var current = editor;
        var frames = WMCollageTemplate.Frames(editor.Draft).Where(f => !f.IsLocked
            && (target is null ? string.IsNullOrEmpty(f.Path) : f.ID == target)).ToArray();
        if (frames.Length == 0) { notice("请先添加空占位框，或点击某一框的「选图」替换照片。", false); return; }
        setBusy(true);
        try
        {
            await using var selection = new WMNativePhotoSelection(await picker("选择拼图照片", target is null).PickMultipleAsync());
            if (selection.Sources.Count == 0) return;
            if (selection.Sources.Count > frames.Length) { notice($"本次最多可填入 {frames.Length} 张照片。", true); return; }
            var paths = new List<string>();
            foreach (var source in selection.Sources)
            {
                pickedPhotoDirectory ??= Directory.CreateTempSubdirectory("Litograph-Collage-").FullName;
                var directory = Directory.CreateDirectory(Path.Combine(pickedPhotoDirectory, Guid.NewGuid().ToString("N"))).FullName;
                var path = Path.Combine(directory, Path.GetFileName(source.DisplayName));
                await using (var input = await source.OpenReadAsync(default))
                await using (var output = File.Create(path))
                    await input.CopyToAsync(output);
                using var codec = WMImageBitmap.OpenCodec(path) ?? throw new InvalidDataException($"无法读取拼图照片：{source.DisplayName}");
                paths.Add(path);
            }
            if (!ReferenceEquals(current, getEditor())) return;
            editor.Mutate("填入拼图照片", () =>
            {
                for (var i = 0; i < paths.Count; i++) WMCollageTemplate.Assign(editor.Draft, frames[i], paths[i]);
            }, WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint, frames.Take(paths.Count).Select(f => f.ID).ToArray());
        }
        catch (Exception ex) { notice(ex.Message, true); }
        finally { setBusy(false); }
    }
}
