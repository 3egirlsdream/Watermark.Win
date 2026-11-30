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
using Watermark.Editor;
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

    [AvaloniaFact]
    public async Task NewDesktopTemplateSupportsNestedFlexThroughLayoutAndSavesV2()
    {
        var folder = Path.Combine(Path.GetTempPath(), "wm-v2-layout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var window = new MainWindow(defaultTemplatesRoot: folder) { Width = 1280, Height = 900 };
        window.Show();
        var saved = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.TemplateSaved += id => saved.TrySetResult(id);
        try
        {
            Pump(window);
            var surface = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            var overlay = window.GetVisualDescendants().OfType<TemplateLayoutOverlay>().Single();
            var inspector = window.GetVisualDescendants().OfType<TemplateInspector>().Single();
            var toolbar = window.GetVisualDescendants().OfType<DesignerToolbar>().Single();
            var tree = window.GetVisualDescendants().OfType<DesignerLayerTree>().Single();
            var editor = surface.Editor!;
            Assert.Equal(WMLayoutMigration.V2SchemaVersion, editor.Draft.LayoutSchemaVersion);

            Named<Button>(toolbar, "添加容器").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
            var root = Assert.IsType<WMContainer>(Assert.Single(editor.Draft.Children));
            Assert.Equal(root.ID, editor.SelectedControlId);
            Assert.Empty(root.Controls);

            Named<Button>(overlay, "布局").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
            var direction = Named<InspectorOptionGroup<Watermark.Shared.Enums.Orientation>>(overlay, "排列方向");
            Named<RadioButton>(direction, "纵向").IsChecked = true;
            Pump(window);
            var history = editor.HistoryCount;
            ChangeNumber(Field(overlay, "统一间距"), 2, 4);
            Assert.Equal(history + 1, editor.HistoryCount);
            Assert.Equal(4, root.Style.Gap);
            Assert.Equal(Watermark.Shared.Enums.Orientation.Vertical, root.Style.FlexDirection);
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<Control>(), field =>
                AutomationProperties.GetName(field) is "排列方向" or "统一间距" or "定位方式");

            Named<Button>(toolbar, "添加容器").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
            var nested = Assert.IsType<WMContainer>(Assert.Single(root.Controls));
            Assert.Equal(root.ID, nested.PNode.PID);
            Assert.Equal(WMPosition.Static, nested.Style.Position);
            Named<Button>(toolbar, "添加分割线").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
            var divider = Assert.IsType<WMLine>(Assert.Single(nested.Controls));
            Assert.Equal(nested.ID, divider.PNode.PID);
            Assert.Contains(tree.GetVisualDescendants().OfType<Border>(), row =>
                AutomationProperties.GetAutomationId(row) == "layer-row-" + divider.ID);

            Named<Button>(toolbar, "保存").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var id = await saved.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var document = await WMTemplateDocument.LoadAsync(Path.Combine(folder, id, "config.json"));
            Assert.Equal(WMLayoutMigration.V2SchemaVersion, document.LayoutSchemaVersion);
            var reopened = Assert.IsType<WMContainer>(Assert.Single(document.Children));
            Assert.Equal(4, reopened.Style.Gap);
            Assert.Equal(Watermark.Shared.Enums.Orientation.Vertical, reopened.Style.FlexDirection);
            Assert.Equal(divider.ID, Assert.Single(Assert.IsType<WMContainer>(Assert.Single(reopened.Controls)).Controls).ID);
        }
        finally
        {
            await window.Designer.DisposeAsync();
            window.Close();
            Directory.Delete(folder, recursive: true);
        }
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
