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

public sealed partial class DesktopTemplateDesigner
{
    private readonly StackPanel collagePanel = new() { Spacing = 6, Margin = new Thickness(8), IsVisible = false };
    private readonly Func<string, bool, IWMPhotoPicker>? collagePhotoPicker;
    private string? pickedPhotoDirectory;
    private static readonly DataFormat<string> FrameDragFormat =
        DataFormat.CreateStringApplicationFormat("com.3egirlsdream.watermark.collage-frame");
    private bool CanEditCollage => !disposing && !closing && !saving && !pickingResource && assetEditor is null
        && !editor.IsTransactionActive && !canvas.IsInteracting && editor.Draft.PosterManifest.Kind == WMTemplateKind.Collage;

    private void RefreshCollagePanel()
    {
        collagePanel.Children.Clear();
        collagePanel.IsVisible = editor.Draft.PosterManifest.Kind == WMTemplateKind.Collage;
        if (!collagePanel.IsVisible) return;
        var actions = new WrapPanel();
        actions.Children.Add(ActionButton("添加占位框", () =>
        {
            if (!CanEditCollage) return;
            WMContainer? frame = null;
            editor.Mutate("添加图片占位框", () => frame = WMCollageTemplate.AddFrame(editor.Draft));
            editor.Select(frame!.ID);
        }));
        actions.Children.Add(ActionButton("批量选图", () => _ = RunCommandAsync(() => PickCollagePhotosAsync())));
        collagePanel.Children.Add(actions);
        var frames = WMCollageTemplate.Frames(editor.Draft);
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
            var choose = ActionButton("选图", () => _ = RunCommandAsync(() => PickCollagePhotosAsync(frame.ID)));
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
        collagePanel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 190 });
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

    internal Task PickInitialCollagePhotosAsync() => RunCommandAsync(() => PickCollagePhotosAsync());

    private async Task PickCollagePhotosAsync(string? target = null)
    {
        if (!CanEditCollage) return;
        var current = editor;
        var frames = WMCollageTemplate.Frames(editor.Draft).Where(f => !f.IsLocked
            && (target is null ? string.IsNullOrEmpty(f.Path) : f.ID == target)).ToArray();
        if (frames.Length == 0) { ShowToast("请先添加空占位框，或点击某一框的「选图」替换照片。"); return; }
        pickingResource = true;
        RefreshToolbar();
        try
        {
            await using var selection = new WMNativePhotoSelection(await (collagePhotoPicker?.Invoke("选择拼图照片", target is null) ?? NativePhotoPicker.ForWindow(HostWindow, "选择拼图照片", target is null)).PickMultipleAsync());
            if (selection.Sources.Count == 0) return;
            if (selection.Sources.Count > frames.Length) { ShowToast($"本次最多可填入 {frames.Length} 张照片。", true); return; }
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
            if (disposing || !ReferenceEquals(current, editor)) return;
            editor.Mutate("填入拼图照片", () =>
            {
                for (var i = 0; i < paths.Count; i++) WMCollageTemplate.Assign(editor.Draft, frames[i], paths[i]);
            }, WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint, frames.Take(paths.Count).Select(f => f.ID).ToArray());
        }
        finally { pickingResource = false; RefreshToolbar(); }
    }
}
