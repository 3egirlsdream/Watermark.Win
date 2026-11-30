using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class TemplateLayoutOverlayTests
{
    [AvaloniaFact]
    public void LayoutButtonOpensNonmodalPanelAndSelectionChangesOnlyItsComponentCards()
    {
        var editor = Editor();
        using var canvas = new TemplateCanvas { Editor = editor };
        using var overlay = new TemplateLayoutOverlay(canvas);
        using var inspector = new TemplateInspector();
        overlay.Display(editor);
        inspector.Display(editor);
        var stage = new Grid { Children = { canvas, overlay } };
        var window = new Window { Width = 920, Height = 720, Content = stage };
        window.Show();
        try
        {
            var trigger = Named<Button>(overlay, "布局");
            Assert.False(overlay.IsOpen);
            trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
            Assert.True(overlay.IsOpen);
            Assert.True(canvas.IsEffectivelyEnabled);
            Assert.Contains(overlay.GetVisualDescendants().OfType<TextBlock>(),
                field => field.Text == "点击画布中的组件即可调整其定位与锚定");

            var card = editor.Draft.Children.OfType<WMContainer>().Single();
            foreach (var node in editor.Draft.Children)
            {
                editor.Select(node.ID);
                Pump(window);
                Named<NativeSelect>(overlay, "水平参考对象");
                Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<Control>(),
                    field => AutomationProperties.GetName(field) is "水平参考对象" or "定位方式" or "统一间距" or "所属容器"
                        or "尺寸策略" or "层叠顺序");
                Assert.Equal(node == card, overlay.GetVisualDescendants().OfType<ToggleSwitch>()
                    .Any(field => AutomationProperties.GetName(field) == "自动包裹目标元素"));
            }

            editor.Select(card.ID);
            var added = WMControlTree.Add(editor.Draft, typeof(WMLine), null);
            Assert.Equal("0", added.PNode.PID);
            Assert.Empty(card.Controls);
            Assert.True(overlay.TryClose());
            Assert.False(overlay.IsOpen);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CanvasBorderAndAnchorSliderEachCommitOneHistoryEntry()
    {
        var editor = Editor();
        WMPosterAssetSlots.EnsurePrimary(editor.Draft);
        using var canvas = new TemplateCanvas { Editor = editor };
        using var overlay = new TemplateLayoutOverlay(canvas);
        var window = new Window { Width = 760, Height = 900, Content = new Grid { Children = { canvas, overlay } } };
        window.Show();
        try
        {
            overlay.Display(editor);
            overlay.Open();
            Pump(window);
            var border = Field(overlay, "上");
            ChangeNumber(border, 4, 6);
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(6, editor.Draft.BorderThickness.Top);

            var line = editor.Draft.Children.OfType<WMLine>().Single();
            editor.Select(line.ID);
            Pump(window);
            var offset = Field(overlay, "水平距离");
            ChangeNumber(offset, 24, 27);
            Assert.Equal(3, editor.HistoryCount);
            Assert.Equal(27, line.Style.Constraints!.Horizontal.Offset);
            Assert.True(editor.Undo());
            Pump(window);
            Assert.Equal(10, editor.Draft.Children.OfType<WMLine>().Single().Style.Constraints!.Horizontal.Offset);
            Assert.Equal(6, editor.Draft.BorderThickness.Top);
            Assert.True(editor.Undo());
            Assert.Equal(0, editor.Draft.BorderThickness.Top);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void LayoutManagesIndependentHorizontalAndVerticalChains()
    {
        var editor = Editor();
        using var canvas = new TemplateCanvas { Editor = editor };
        using var overlay = new TemplateLayoutOverlay(canvas);
        var window = new Window { Width = 800, Height = 850, Content = new Grid { Children = { canvas, overlay } } };
        window.Show();
        try
        {
            overlay.Display(editor);
            editor.Select(editor.Draft.Children.OfType<WMLine>().Single().ID);
            overlay.Open();
            Pump(window);

            Named<Button>(overlay, "新建横向居中链").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
            Assert.False(Named<NativeSelect>(overlay, "水平贴靠方式").IsEffectivelyEnabled);
            Assert.True(Named<NativeSelect>(overlay, "垂直贴靠方式").IsEffectivelyEnabled);
            Named<Button>(overlay, "新建纵向居中链").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);

            Assert.Equal(2, editor.Draft.LayoutChains.Count);
            Assert.False(Named<NativeSelect>(overlay, "垂直贴靠方式").IsEffectivelyEnabled);
            var axes = Named<InspectorOptionGroup<Watermark.Shared.Enums.Orientation>>(overlay, "编辑居中链");
            Named<RadioButton>(axes, "横向").IsChecked = true;
            Pump(window);
            Assert.Contains(overlay.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "横向居中链");
            Assert.Equal(3, editor.HistoryCount);
            Assert.True(editor.Undo());
            Assert.Single(editor.Draft.LayoutChains);
        }
        finally { window.Close(); }
    }

    private static WMTemplateEditorState Editor()
    {
        var draft = new WMCanvas
        {
            LayoutSchemaVersion = WMLayoutMigration.V3SchemaVersion,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 800, ReferenceHeight = 600 },
            ImageProperties = new WMImage { Show = false }
        };
        foreach (var type in new[] { typeof(WMContainer), typeof(WMText), typeof(WMLogo), typeof(WMLine) })
            WMControlTree.Add(draft, type, null);
        return WMTemplateEditorState.Create(draft);
    }

    private static InspectorNumericField Field(Control owner, string name) =>
        Assert.Single(owner.GetVisualDescendants().OfType<InspectorNumericField>(),
            field => AutomationProperties.GetName(field.Track) == name);

    private static T Named<T>(Control owner, string name) where T : Control =>
        Assert.Single(owner.GetVisualDescendants().OfType<T>(), field => AutomationProperties.GetName(field) == name);

    private static void ChangeNumber(InspectorNumericField field, decimal first, decimal last)
    {
        field.Number.Value = first;
        field.Number.Value = last;
        field.CloseEditor();
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
