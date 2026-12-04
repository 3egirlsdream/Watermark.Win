using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileMilestone4WatermarkAndCollageTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WatermarkLayersFollowTemplateEditsHistoryAndPhoto(bool v2)
    {
        const string name = "图层回归模板";
        var photos = Photos(2);
        var package = Path.Combine(root, "library", "Templates", "layers");
        Directory.CreateDirectory(package);
        var config = v2 ? """
            "LayoutSchemaVersion": 2,
            "CanvasSizing": { "Mode": 0 },
            """ : """
            "CanvasType": 0,
            """;
        var style = v2 ? """, "Style": { "Position": 1 }""" : "";
        await File.WriteAllTextAsync(Path.Combine(package, "config.json"), $$"""
            {
              "ID": "layers", "Name": "{{name}}",
              {{config}}
              "ImageProperties": { "Show": true },
              "Containers": [{ "ID": "group", "Name": "容器", "PNode": { "PID": "0", "SEQ": 0 }{{style}} }],
              "Lines": [{ "ID": "line", "Name": "分割线", "PNode": { "PID": "group", "SEQ": 0 } }]
            }
            """);

        await using var fixture = await OpenGalleryAsync(photos, new Sink(root));
        await SelectAsync(fixture, photos);
        Click(fixture.Shell, "加水印");
        var window = fixture.Window;
        await UntilAsync(window, () => fixture.Shell.CurrentPage is MobileWatermarkStudioPage);
        var page = Assert.IsType<MobileWatermarkStudioPage>(fixture.Shell.CurrentPage);
        await page.Initialization;
        var editor = Assert.IsType<WMTemplateEditorState>(page.Editor);
        var firstPhoto = page.CurrentMediaId;

        Click(page, "图层");
        Pump(window);
        var tree = Assert.Single(page.GetVisualDescendants().OfType<DesignerLayerTree>());
        CheckRows();
        Click(page, "模板");
        Pump(window);
        Click(page, name);
        await UntilAsync(window, () => !page.IsBusy && editor.Draft.ID == "layers");
        Assert.Equal(new[] { "group", "line" }, WMControlTree.Flatten(editor.Draft).Select(node => node.ID));
        Click(page, "图层");
        CheckRows("group", "line");
        Assert.Equal(2, editor.Draft.LayoutSchemaVersion);
        Assert.Equal(2, editor.HistoryCount);

        Click(page, "添加");
        Pump(window);
        Click(page, "文字");
        await UntilAsync(window, () => editor.SelectedControlId is not null);
        var textId = Assert.IsType<string>(editor.SelectedControlId);
        Assert.IsType<WMText>(WMControlTree.Find(editor.Draft, textId));
        Click(page, "图层");
        CheckRows("group", "line", textId);
        Click(page, "撤销");
        CheckRows("group", "line");
        Click(page, "重做");
        CheckRows("group", "line", textId);

        await page.WaitForCanvasAsync();
        var frame = Assert.IsType<WMDesignSceneFrame>(page.Canvas.CurrentFrame);
        Assert.Contains(frame.Layers, layer => layer.NodeId == textId && layer.HasSurface);
        var row = RowById(textId);
        var history = (Count: editor.HistoryCount, Cursor: editor.HistoryCursor);
        var revision = editor.CurrentRevision;
        Click(page, "画布");
        Pump(window);
        Click(page, "图层");
        CheckRows("group", "line", textId);
        Assert.Same(row, RowById(textId));
        Assert.Equal(revision, editor.CurrentRevision);

        Press(RowById("line"), Key.Enter);
        Press(row, Key.Enter);
        Pump(window);
        Assert.Same(row, RowById(textId));
        Assert.Equal(textId, editor.SelectedControlId);
        Assert.Equal(Color.Parse("#DFEAFA"), Assert.IsAssignableFrom<ISolidColorBrush>(row.Background).Color);
        Assert.Equal(history, (editor.HistoryCount, editor.HistoryCursor));
        Assert.Same(frame, page.Canvas.CurrentFrame);

        Assert.True(tree.MoveLayer(textId, null, 0));
        CheckRows(textId, "group", "line");
        Assert.Equal(history.Cursor + 1, editor.HistoryCursor);
        Click(page, "撤销");
        CheckRows("group", "line", textId);

        Click(page, "删除");
        await UntilAsync(window, () => WMControlTree.Find(editor.Draft, textId) is null);
        CheckRows("group", "line");
        Click(page, "撤销");
        CheckRows("group", "line", textId);
        Assert.Equal(history.Cursor, editor.HistoryCursor);

        Press(RowById(textId), Key.F2);
        Pump(window);
        var input = ById<TextBox>("rename-" + textId);
        input.Text = "相机标签";
        var text = Assert.IsType<WMText>(WMControlTree.Find(editor.Draft, textId));
        editor.BeginTransaction("移动文字", WMTemplateChangeKind.Geometry, [textId]);
        editor.Mutate("移动文字", () => text.Style.Left = WMStyleLength.Percent(35), WMTemplateChangeKind.Geometry, [textId]);
        Pump(window);
        editor.CancelTransaction();
        Pump(window);
        Assert.Equal(history.Cursor, editor.HistoryCursor);
        Assert.Same(input, ById<TextBox>("rename-" + textId));
        Assert.Equal("相机标签", input.Text);
        Press(input, Key.Enter);
        CheckRows("group", "line", textId);
        Assert.Equal("相机标签", AutomationProperties.GetName(RowById(textId)));
        Assert.Equal(history.Cursor + 1, editor.HistoryCursor);

        ById<Button>("visible-" + textId).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        CheckRows("group", "line", textId);
        Assert.Contains(RowById(textId).GetVisualDescendants().OfType<TextBlock>(),
            caption => caption.Text == "相机标签" && caption.Opacity == .48);
        Click(page, "撤销");
        CheckRows("group", "line", textId);
        Assert.Contains(RowById(textId).GetVisualDescendants().OfType<TextBlock>(),
            caption => caption.Text == "相机标签" && caption.Opacity == 1);

        Click(page, "锁定");
        CheckRows("group", "line", textId);
        Assert.Equal("图层已锁定", AutomationProperties.GetName(ById<Border>("drag-" + textId)));
        Click(page, "撤销");
        CheckRows("group", "line", textId);
        Assert.Equal("拖动图层", AutomationProperties.GetName(ById<Border>("drag-" + textId)));
        Pump(window);
        Assert.Equal(textId, editor.SelectedControlId);

        Click(page, photos[1].DisplayName);
        await UntilAsync(window, () => !page.IsBusy && page.CurrentMediaId != firstPhoto);
        CheckRows();
        Assert.Null(page.Editor!.SelectedControlId);
        Click(page, photos[0].DisplayName);
        await UntilAsync(window, () => !page.IsBusy && page.CurrentMediaId == firstPhoto);
        CheckRows("group", "line", textId);
        Assert.Same(editor, page.Editor);
        Assert.Equal(textId, editor.SelectedControlId);

        void CheckRows(params string[] ids)
        {
            Pump(window);
            Assert.Same(tree, Assert.Single(page.GetVisualDescendants().OfType<DesignerLayerTree>()));
            var children = tree.GetVisualDescendants().ToArray();
            Assert.Contains(children.OfType<TextBlock>(), block => block.Text == ids.Length.ToString());
            Assert.Equal(ids.Select(id => "layer-row-" + id),
                children.OfType<Border>().Select(AutomationProperties.GetAutomationId)
                    .Where(id => id?.StartsWith("layer-row-", StringComparison.Ordinal) == true));
        }

        Border RowById(string id) => ById<Border>("layer-row-" + id);

        T ById<T>(string id) where T : Control => Assert.Single(tree.GetVisualDescendants().OfType<T>(),
            control => AutomationProperties.GetAutomationId(control) == id);

        static void Press(Control control, Key key) =>
            control.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
    }
}
