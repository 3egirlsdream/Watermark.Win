using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileDesignerTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-mobile-designer-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData(320)] [InlineData(393)]
    public async Task ChangingInspectorSections_StartsAtTheHeadingWithoutRenderingOrTemplateChanges(int width)
    {
        await using var fixture = await CreateAsync(width: width, configure: doc => doc.Children[0] = new WMContainer { ID = "CONTAINER", Style = doc.Children[0].Style });
        var page = fixture.Page; page.Editor.Select("CONTAINER"); Assert.True(await page.OpenToolAsync("container-image")); fixture.Window.UpdateLayout();
        var inspector = page.GetVisualDescendants().OfType<TemplateInspector>().Single(); var scroller = inspector.Children.OfType<ScrollViewer>().Single();
        scroller.Offset = new Vector(0, 80); fixture.Window.UpdateLayout(); Assert.True(scroller.Offset.Y > 0);
        var original = Global.CanvasSerialize(page.Editor.Draft); var metrics = page.Metrics; var history = page.Editor.HistoryCount;
        Assert.True(await page.OpenToolAsync("spacing")); fixture.Window.UpdateLayout();
        Assert.Equal(0, scroller.Offset.Y); Assert.True(Number(page, "上外边距").TranslatePoint(default, scroller)!.Value.Y >= 0);
        Assert.Equal(original, Global.CanvasSerialize(page.Editor.Draft)); Assert.Equal(history, page.Editor.HistoryCount); Assert.Equal(metrics, page.Metrics);
    }

    [AvaloniaTheory]
    [InlineData(320)] [InlineData(393)]
    public async Task ContainerEffectHints_AndPanelChangesKeepOneNumericTransactionAndExactUndo(int width)
    {
        await using var fixture = await CreateAsync(width: width, configure: doc => doc.Children[0] = new WMContainer { ID = "CONTAINER", Name = "信息条", Style = doc.Children[0].Style,
            ContainerProperties = new() { EnableRadius = false, EnableShadow = false, EnableGaussianBlur = false } });
        var page = fixture.Page; page.Editor.Select("CONTAINER"); Assert.True(await page.OpenToolAsync("container-image")); fixture.Window.UpdateLayout();
        Border[] Hints() => page.GetVisualDescendants().OfType<Border>().Where(border => border.IsEffectivelyVisible && border.Classes.Contains("inspector-operation-hint")).ToArray();
        Assert.Equal(3, Hints().Length); var original = Global.CanvasSerialize(page.Editor.Draft); var history = page.Editor.HistoryCount;
        var toggle = page.GetVisualDescendants().OfType<ToggleSwitch>().Single(field => field.IsEffectivelyVisible && AutomationProperties.GetName(field) == "圆角");
        toggle.IsChecked = true; global::Avalonia.Threading.Dispatcher.UIThread.RunJobs(); await page.WaitForRenderAsync(); global::Avalonia.Threading.Dispatcher.UIThread.RunJobs(); fixture.Window.UpdateLayout(); Assert.Equal(2, Hints().Length);
        var field = Number(page, "圆角半径"); var beforeRadius = Assert.IsType<WMContainer>(page.Editor.Draft.Children[0]).ContainerProperties.CornerRadius;
        var metrics = page.Metrics!; var feedback = fixture.Haptic.Calls; field.OpenPicker(); Assert.True(field.IsPickerOpen);
        field.Trigger.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up }); Assert.True(page.Editor.IsTransactionActive);
        field.Trigger.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Up }); Assert.False(page.Editor.IsTransactionActive);
        Assert.True(await page.OpenToolAsync("spacing")); await page.WaitForRenderAsync(); fixture.Window.UpdateLayout();
        Assert.False(field.IsPickerOpen); Assert.False(page.Editor.IsTransactionActive); Assert.Equal(history + 2, page.Editor.HistoryCount);
        Assert.Equal(beforeRadius + 1, Assert.IsType<WMContainer>(page.Editor.Draft.Children[0]).ContainerProperties.CornerRadius);
        Assert.Equal(new[] { "上外边距", "右外边距", "下外边距", "左外边距", "统一内边距" }, page.GetVisualDescendants().OfType<MobileNumericField>().Where(input => input.IsEffectivelyVisible).Select(input => input.Label));
        Assert.Equal(feedback + 2, fixture.Haptic.Calls); Assert.Equal(metrics.DecodeCount, page.Metrics!.DecodeCount); Assert.Equal(metrics.EncodeCount, page.Metrics.EncodeCount);
        var committed = Global.CanvasSerialize(page.Editor.Draft); var feedbackAfter = fixture.Haptic.Calls;
        field.Trigger.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up }); field.Trigger.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Up });
        Assert.Equal(committed, Global.CanvasSerialize(page.Editor.Draft)); Assert.Equal(feedbackAfter, fixture.Haptic.Calls);
        page.Undo(); page.Undo(); await page.WaitForRenderAsync(); Assert.Equal(original, Global.CanvasSerialize(page.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(320)] [InlineData(393)]
    public async Task SizeUnits_AreInlineWithoutRepeatedLabelsAndKeepTheNumericPickerAboveThePanel(int width)
    {
        await using var fixture = await CreateAsync(width: width); var page = fixture.Page; page.Editor.Select("LOGO"); Assert.True(await page.OpenToolAsync("size")); fixture.Window.UpdateLayout();
        foreach (var label in new[] { "宽度", "高度" })
        {
            var field = Number(page, label); Assert.False(field.ShowLabel); Assert.Equal("%", field.Unit); Assert.Equal(40, field.Bounds.Height); Assert.Equal(80, field.Trigger.Bounds.Width);
            var choices = page.GetVisualDescendants().OfType<InspectorOptionGroup<WMStyleUnit>>().Single(control => AutomationProperties.GetName(control) == label);
            var radio = choices.GetVisualDescendants().OfType<RadioButton>().First();
            var center = radio.TranslatePoint(new Point(0, radio.Bounds.Height / 2), fixture.Window)!.Value.Y;
            Assert.InRange(Math.Abs(center - field.Trigger.TranslatePoint(new Point(0, 20), fixture.Window)!.Value.Y), 0, .5);
            var right = field.Trigger.TranslatePoint(new Point(80, 0), fixture.Window)!.Value.X; Assert.InRange(right, width - 20, width - 10);
            field.OpenPicker(); Assert.True(field.IsPickerOpen); Assert.True(page.TryHandleBack()); Assert.False(field.IsPickerOpen);
        }
        Assert.False(page.Editor.IsTransactionActive);
    }

    [AvaloniaTheory]
    [InlineData(320)] [InlineData(393)]
    public async Task TypographyUnits_KeepOriginalLetterSpacingStepsAndOneHapticAndUndo(int width)
    {
        await using var fixture = await CreateAsync(width: width, configure: doc => doc.Children[0] = new WMText { ID = "TEXT", FontFamily = "Arial", FontSize = 2,
            Style = doc.Children[0].Style, Exifs = [new() { Prefix = "Watermark" }] });
        var page = fixture.Page; page.Editor.Select("TEXT"); Assert.True(await page.OpenToolAsync("text-typography")); fixture.Window.UpdateLayout();
        var field = Number(page, "字距"); Assert.Equal("% 短边", field.Unit); Assert.Equal(.05, field.Step); Assert.Equal(104, field.Trigger.Bounds.Width);
        var original = Global.CanvasSerialize(page.Editor.Draft); var history = page.Editor.HistoryCount; var feedback = fixture.Haptic.Calls; var before = page.Metrics!;
        field.Trigger.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up }); field.Trigger.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Up });
        await page.WaitForRenderAsync(); Assert.Equal(.05, Assert.IsType<WMText>(page.Editor.Draft.Children[0]).LetterSpacing); Assert.Equal(history + 1, page.Editor.HistoryCount);
        Assert.Equal(feedback + 1, fixture.Haptic.Calls); Assert.Equal(before.DecodeCount, page.Metrics!.DecodeCount); Assert.Equal(before.EncodeCount, page.Metrics.EncodeCount);
        page.Undo(); await page.WaitForRenderAsync(); Assert.Equal(original, Global.CanvasSerialize(page.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(320)] [InlineData(393)]
    public async Task InspectorHeaderClose_CommitsTheNameAndClosesOnlyThePropertyPanelWithoutRendering(int width)
    {
        await using var fixture = await CreateAsync(width: width); var page = fixture.Page; page.Editor.Select("LOGO"); Assert.True(await page.OpenToolAsync("logo")); fixture.Window.UpdateLayout();
        var inspector = page.GetVisualDescendants().OfType<TemplateInspector>().Single();
        var input = inspector.GetVisualDescendants().OfType<TextBox>().Single(control => AutomationProperties.GetName(control) == "名称");
        var close = inspector.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "关闭属性面板");
        Assert.True(close.IsEffectivelyVisible); var before = page.Metrics!; var history = page.Editor.HistoryCount; var original = Global.CanvasSerialize(page.Editor.Draft);
        input.Text = "  新图标名称  "; close.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent)); await page.WaitForRenderAsync();
        Assert.Equal(WMPosterMobilePanel.None, page.Panel); Assert.Equal("新图标名称", WMControlTree.Find(page.Editor.Draft, "LOGO")!.Name);
        Assert.Equal(history + 1, page.Editor.HistoryCount); Assert.False(page.Editor.IsTransactionActive); Assert.Equal(before, page.Metrics);
        Assert.True(await page.OpenToolAsync("layers")); var panel = page.Panel;
        close.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent)); Assert.Equal(panel, page.Panel);
        page.Undo(); await page.WaitForRenderAsync(); Assert.Equal(original, Global.CanvasSerialize(page.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(320)] [InlineData(393)]
    public async Task FixedInspectorOptions_UseOriginalSegmentsAndOneSharedRenderAtPhoneWidths(int width)
    {
        await using var fixture = await CreateAsync(width: width, configure: doc => doc.Children[0] = new WMContainer { ID = "GROUP", Style = doc.Children[0].Style });
        var page = fixture.Page; page.Editor.Select("GROUP"); var id = page.Editor.SelectedControlId!;
        Assert.True(await page.OpenToolAsync("flow")); fixture.Window.UpdateLayout(); global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var options = Assert.Single(page.GetVisualDescendants().OfType<InspectorOptionGroup<Watermark.Shared.Enums.Orientation>>(), control => AutomationProperties.GetName(control) == "排列方向");
        var radios = options.GetVisualDescendants().OfType<RadioButton>().ToArray(); Assert.Equal(new[] { "横向", "纵向" }, radios.Select(AutomationProperties.GetName));
        Assert.Equal(2, options.GetVisualDescendants().OfType<PhosphorIcon>().Count()); Assert.All(radios, radio => Assert.True(radio.Bounds.Width > 75));
        var before = page.Metrics!; var history = page.Editor.HistoryCount; var original = Global.CanvasSerialize(page.Editor.Draft); var haptics = fixture.Haptic.Calls;
        radios[1].IsChecked = true; await page.WaitForRenderAsync(); global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(Watermark.Shared.Enums.Orientation.Vertical, WMControlTree.Find(page.Editor.Draft, id)!.Style.FlexDirection);
        Assert.Equal(history + 1, page.Editor.HistoryCount); Assert.False(page.Editor.IsTransactionActive);
        Assert.Equal(before.DecodeCount, page.Metrics!.DecodeCount); Assert.Equal(before.EncodeCount, page.Metrics.EncodeCount);
        Assert.Equal(before.LayoutCount + 1, page.Metrics.LayoutCount); Assert.Equal(before.CompositeCount + 1, page.Metrics.CompositeCount);
        Assert.Equal(haptics, fixture.Haptic.Calls); Assert.Empty(fixture.Window.OwnedWindows);
        page.Undo(); await page.WaitForRenderAsync(); Assert.Equal(original, Global.CanvasSerialize(page.Editor.Draft));
        radios[0].IsChecked = true; radios[1].IsChecked = true; await page.WaitForRenderAsync(); Assert.Equal(original, Global.CanvasSerialize(page.Editor.Draft));
    }

    [AvaloniaFact]
    public async Task TouchSnapping_UsesTheSharedCanvasAndOneHapticWithoutRenderingAgainOnCommit()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page; page.Editor.Select("LOGO");
        var canvas = page.Canvas; var bounds = canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LOGO").Bounds;
        var start = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2).Transform(canvas.ViewTransform);
        var end = start + new Vector((bounds.ParentWidth / 2 - bounds.X - bounds.Width / 2) * canvas.ViewTransform.M11 + 3, 0);
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        void Send(Point point, RoutedEvent routed)
        {
            var position = canvas.TranslatePoint(point, fixture.Window)!.Value; var properties = new PointerPointProperties(RawInputModifiers.None,
                routed == InputElement.PointerPressedEvent ? PointerUpdateKind.LeftButtonPressed : routed == InputElement.PointerReleasedEvent ? PointerUpdateKind.LeftButtonReleased : PointerUpdateKind.Other);
            canvas.RaiseEvent(routed == InputElement.PointerPressedEvent ? new PointerPressedEventArgs(canvas, pointer, fixture.Window, position, 0, properties, KeyModifiers.None)
                : routed == InputElement.PointerReleasedEvent ? new PointerReleasedEventArgs(canvas, pointer, fixture.Window, position, 1, properties, KeyModifiers.None, MouseButton.Left)
                : new PointerEventArgs(routed, canvas, pointer, fixture.Window, position, 1, properties, KeyModifiers.None));
        }
        var before = page.Metrics!;
        Send(start, InputElement.PointerPressedEvent);
        Assert.True(page.Editor.IsTransactionActive);
        Send(end, InputElement.PointerMovedEvent);
        await page.WaitForRenderAsync();

        var transform = WMControlTree.Find(page.Editor.Draft, "LOGO")!.Style.Transform;
        Assert.Equal(bounds.ParentWidth / 2, CenterX(bounds, transform), 4);
        var visible = canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LOGO").Bounds;
        Assert.Equal(bounds.ParentWidth / 2, CenterX(visible, visible.Transform), 4);
        Assert.Equal(1, fixture.Haptic.Calls);
        var preview = page.Metrics!;
        Assert.Equal(before.DecodeCount, preview.DecodeCount);
        Assert.Equal(before.LayerRasterCount, preview.LayerRasterCount);
        Assert.Equal(before.CompositeCount + 1, preview.CompositeCount);
        Assert.Equal(before.EncodeCount, preview.EncodeCount);

        Send(end - new Vector(1, 0), InputElement.PointerMovedEvent);
        await page.WaitForRenderAsync();
        Assert.Equal(preview, page.Metrics);
        Send(end, InputElement.PointerReleasedEvent);
        await page.WaitForRenderAsync();

        var committed = canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LOGO").Bounds;
        Assert.Equal(bounds.ParentWidth / 2, CenterX(committed, committed.Transform), 4);
        Assert.Equal(1, fixture.Haptic.Calls);
        Assert.Equal(preview.CompositeCount, page.Metrics!.CompositeCount);
        Assert.Equal(preview.EncodeCount, page.Metrics.EncodeCount);
        Assert.Equal(2, page.Editor.HistoryCount);
        Assert.False(page.Editor.IsTransactionActive);

        static double CenterX(WMDesignBounds layer, WMTransform transform) =>
            layer.X + layer.Width / 2 + transform.OffsetXPercent * layer.ParentWidth / 100;
    }

    [AvaloniaFact]
    public async Task InspectorCopyAndDelete_WorkBeforeTheLayerPanelHasEverOpened()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page; page.Editor.Select("LOGO");
        Assert.True(await page.OpenToolAsync("logo")); var history = page.Editor.HistoryCount;
        var inspector = Assert.Single(page.GetVisualDescendants().OfType<TemplateInspector>());
        Click(inspector, "复制"); await page.WaitForRenderAsync();
        Assert.Equal(2, page.Editor.Draft.Children.Count); Assert.Equal(history + 1, page.Editor.HistoryCount);
        var copy = page.Editor.SelectedControlId!; Assert.NotEqual("LOGO", copy);
        Assert.True(await page.OpenToolAsync("logo")); global::Avalonia.Threading.Dispatcher.UIThread.RunJobs(); inspector = Assert.Single(page.GetVisualDescendants().OfType<TemplateInspector>());
        Click(inspector, "删除"); await page.WaitForRenderAsync();
        Assert.Null(WMControlTree.Find(page.Editor.Draft, copy)); Assert.Single(page.Editor.Draft.Children);
        page.Undo(); await page.WaitForRenderAsync(); Assert.NotNull(WMControlTree.Find(page.Editor.Draft, copy));
    }

    [AvaloniaFact]
    public async Task ExternalKeyboardMoveCopyAndSave_WorkWithoutOpeningTheLayerPanel()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page; page.Editor.Select("LOGO"); page.Canvas.Focus();
        var before = page.Metrics!; var history = page.Editor.HistoryCount;
        page.Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
        page.Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Right });
        await page.WaitForRenderAsync(); Assert.Equal(history + 1, page.Editor.HistoryCount); Assert.False(page.Editor.IsTransactionActive);
        Assert.Equal(before.DecodeCount, page.Metrics!.DecodeCount); Assert.Equal(before.LayerRasterCount, page.Metrics.LayerRasterCount);
        Assert.Equal(before.EncodeCount, page.Metrics.EncodeCount); Assert.Equal(before.CompositeCount + 1, page.Metrics.CompositeCount);
        page.Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.D, KeyModifiers = KeyModifiers.Control });
        await page.WaitForRenderAsync(); Assert.Equal(2, page.Editor.Draft.Children.Count);
        page.Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.S, KeyModifiers = KeyModifiers.Control });
        Assert.True(await page.PendingSave); Assert.False(page.IsDirty);
        var saved = await WMTemplateDocument.LoadAsync(fixture.Library.ConfigPath(page.Editor.Draft.ID)); Assert.Equal(2, saved.Children.Count);
    }

    [AvaloniaTheory]
    [InlineData(320, 700)]
    [InlineData(393, 870)]
    [InlineData(932, 430)]
    [InlineData(1000, 900)]
    public async Task OriginalToolbarContextRailAndPropertyPanels_KeepTheManipulationAreaAndSingleView(int width, int height)
    {
        await using var fixture = await CreateAsync(width, height); var page = fixture.Page;
        Assert.Equal(7, page.GetVisualDescendants().OfType<Button>().Count(button => AutomationProperties.GetName(button)?.EndsWith("工具") == true));
        Assert.All(page.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
        if (width >= 378) Assert.True(Button(page, "添加工具").TranslatePoint(new Point(Button(page, "添加工具").Bounds.Width, 0), fixture.Window)!.Value.X <= width);
        Assert.True(await page.OpenToolAsync("canvas-insets")); fixture.Window.UpdateLayout();
        Assert.True(page.Canvas.Bounds.Height >= Math.Min(136, height * .4), $"Canvas {page.Canvas.Bounds}, page {page.Bounds}, window {fixture.Window.ClientSize}");
        Assert.NotEmpty(page.GetVisualDescendants().OfType<MobileNumericField>());
        Assert.Empty(page.GetVisualDescendants().OfType<InspectorNumericField>());
        Assert.Empty(fixture.Window.OwnedWindows);
        Assert.True(page.TryHandleBack()); Assert.Equal(WMPosterMobilePanel.None, page.Panel);
        page.Editor.Select("LOGO"); Assert.True(await page.OpenToolAsync("logo")); fixture.Window.UpdateLayout();
        Assert.Contains(page.GetVisualDescendants().OfType<ToggleSwitch>(), field => field.IsEffectivelyVisible);
        Assert.Empty(page.GetVisualDescendants().OfType<InspectorNumericField>());
        Assert.True(await page.OpenToolAsync("layers")); fixture.Window.UpdateLayout();
        var row = page.GetVisualDescendants().OfType<Border>().Single(control => AutomationProperties.GetAutomationId(control) == "layer-row-LOGO");
        Assert.Equal(44, row.Bounds.Height); Assert.False(page.Canvas.IsEffectivelyVisible);
        Assert.True(page.TryHandleBack()); Assert.True(page.Canvas.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task RepeatedCanvasSections_FlushTheLastFocusedInputsAndReuseTheSettledScene()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page;
        for (var i = 0; i < 3; i++) { Assert.True(await page.OpenToolAsync("canvas")); page.ClosePanel(); Assert.True(await page.OpenToolAsync("canvas-size")); page.ClosePanel(); }
        await page.OpenToolAsync("canvas"); var name = Text(page, "模板名称"); name.Focus(); name.Text = "最后的模板名称";
        await page.OpenToolAsync("canvas-size"); var ratio = Text(page, "画布比例"); ratio.Focus(); ratio.Text = "3:2";
        var before = page.Metrics!;
        var notices = new List<string>(); page.Notice += (message, _) => notices.Add(message);
        Assert.True(await page.SaveAsync(), $"Busy={page.IsBusy}; Transaction={page.Editor.IsTransactionActive}; Pointer={page.Canvas.IsInteracting}; Notices={string.Join(';', notices)}"); Assert.False(page.IsDirty);
        var saved = await WMTemplateDocument.LoadAsync(fixture.Library.ConfigPath(page.Editor.Draft.ID));
        Assert.Equal("最后的模板名称", saved.Name); Assert.Equal(6000, saved.CanvasSizing.ReferenceWidth); Assert.Equal(4000, saved.CanvasSizing.ReferenceHeight);
        Assert.Equal(before.DecodeCount + 1, page.Metrics!.DecodeCount); Assert.Equal(0, page.Metrics.EncodeCount); // One necessary render at the new aspect/target size.
        var settled = page.Metrics;
        Assert.True(await page.SaveAsync(), $"Repeated save: Busy={page.IsBusy}; Transaction={page.Editor.IsTransactionActive}; Pointer={page.Canvas.IsInteracting}; Notices={string.Join(';', notices)}");
        Assert.Equal(settled, page.Metrics);
    }

    [AvaloniaFact]
    public async Task AddContextAndUndo_UseCanonicalRootNodesAndTheSharedEditorHistory()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page; var original = Global.CanvasSerialize(page.Editor.Draft);
        await page.OpenToolAsync("add"); await page.AddAsync(typeof(WMText), null); await page.WaitForRenderAsync();
        var text = Assert.IsType<WMText>(WMControlTree.Find(page.Editor.Draft, page.Editor.SelectedControlId!));
        Assert.Equal("Arial", text.FontFamily); Assert.Equal(WMPosition.Absolute, text.Style.Position); Assert.Equal("0", text.PNode.PID); Assert.NotEmpty(text.Exifs);
        Assert.Equal(WMPosterMobilePanel.None, page.Panel); Assert.NotNull(Button(page, "内容工具"));
        page.Undo(); await page.WaitForRenderAsync(); Assert.Equal(original, Global.CanvasSerialize(page.Editor.Draft));
        page.Redo(); await page.WaitForRenderAsync(); Assert.Contains(WMControlTree.Flatten(page.Editor.Draft), node => node.ID == text.ID);
    }

    [AvaloniaFact]
    public async Task ContextNumericFields_UseMobileWheelAndOneUndoTransactionWithSilentExternalRefill()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page; page.Editor.Select("LOGO"); await page.OpenToolAsync("size"); fixture.Window.UpdateLayout();
        var field = Number(page, "宽度"); var history = page.Editor.HistoryCount; var feedback = fixture.Haptic.Calls;
        field.Trigger.Focus(); SendKey(field, Key.Up); SendKey(field, Key.Up); SendKey(field, Key.Up);
        field.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Up });
        Assert.Equal(40.3, WMControlTree.Find(page.Editor.Draft, "LOGO")!.Style.Width.Value, 8);
        Assert.Equal(history + 1, page.Editor.HistoryCount); Assert.Equal(feedback + 3, fixture.Haptic.Calls);
        page.Undo(); await page.WaitForRenderAsync(); await Task.Delay(20); fixture.Window.UpdateLayout();
        Assert.Equal(40, WMControlTree.Find(page.Editor.Draft, "LOGO")!.Style.Width.Value, 8);
        Assert.Equal(feedback + 4, fixture.Haptic.Calls); Assert.Empty(page.GetVisualDescendants().OfType<InspectorNumericField>());
        field = Number(page, "宽度"); field.OpenPicker(); Assert.True(page.TryHandleBack()); Assert.False(field.IsPickerOpen); Assert.False(page.Editor.IsTransactionActive);
    }

    [AvaloniaFact]
    public async Task PhotoSourceDropdown_UsesCanonicalSlotsAndBackClosesItBeforeTextPanel()
    {
        await using var fixture=await CreateAsync(configure:doc=>
        {
            var first=(WMLogo)doc.Children[0];first.Name="照片 A";WMPosterAssetSlots.Ensure(doc,first).Purpose=WMPosterAssetPurpose.Photo;
            var second=new WMLogo{ID="PHOTO-B",Name="照片 B",Path=first.Path,Style=new(){Position=WMPosition.Absolute,Width=WMStyleLength.Percent(20),Height=WMStyleLength.Percent(20)}};doc.Children.Add(second);WMPosterAssetSlots.Ensure(doc,second).Purpose=WMPosterAssetPurpose.Photo;
            var graphic=new WMLogo{ID="GRAPHIC",Name="装饰图形",Path=first.Path,Style=new(){Position=WMPosition.Absolute,Width=WMStyleLength.Percent(20),Height=WMStyleLength.Percent(20)}};doc.Children.Add(graphic);WMPosterAssetSlots.Ensure(doc,graphic).Purpose=WMPosterAssetPurpose.Graphic;
            doc.Children.Add(new WMContainer{ID="DECOR",Name="装饰容器",Style=new(){Position=WMPosition.Absolute}});
        });
        var page=fixture.Page;await page.AddAsync(typeof(WMText),null);await page.WaitForRenderAsync();var id=page.Editor.SelectedControlId!;var history=page.Editor.HistoryCount;var metrics=page.Metrics!;
        Assert.True(await page.OpenToolAsync("text-content"));fixture.Window.UpdateLayout();var content=page.GetVisualDescendants().OfType<TextContentEditor>().Single();var choice=content.GetVisualDescendants().OfType<NativeSelect>().Single(c=>AutomationProperties.GetName(c)=="照片来源");
        Assert.Equal(new[]{"照片 A","照片 B"},choice.Items.Cast<object>().Select(item=>item.ToString()));
        var trigger=choice.GetVisualDescendants().OfType<Button>().Single();trigger.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));Assert.True(choice.IsDropDownOpen);Assert.True(page.TryHandleBack());Assert.False(choice.IsDropDownOpen);Assert.Equal(WMPosterMobilePanel.TextContent,page.Panel);
        choice.SelectedIndex=1;Assert.Equal("PHOTO-B",content.BoundContainerId);Assert.Equal(history,page.Editor.HistoryCount);Assert.Equal(metrics,page.Metrics);
        Click(content,"完成");await page.WaitForRenderAsync();Assert.Equal(history+1,page.Editor.HistoryCount);Assert.Equal("PHOTO-B",((WMText)WMControlTree.Find(page.Editor.Draft,id)!).BindedContainerId);
        Assert.Equal(metrics.DecodeCount,page.Metrics!.DecodeCount);Assert.Equal(metrics.EncodeCount,page.Metrics.EncodeCount);Assert.Equal(metrics.CompositeCount+1,page.Metrics.CompositeCount);
    }

    [AvaloniaFact]
    public async Task DetachedTextContent_UsesTheOriginalFieldResolverAndCommitsOnceOrCancels()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page; await page.AddAsync(typeof(WMText), null); await page.WaitForRenderAsync();
        var id = page.Editor.SelectedControlId!; var history = page.Editor.HistoryCount; var metrics = page.Metrics;
        Assert.True(await page.OpenToolAsync("text-content")); var content = page.GetVisualDescendants().OfType<TextContentEditor>().Single();
        var literal = Text(content, "自定义文字"); literal.Text = "移动内容";
        Assert.Equal(history, page.Editor.HistoryCount); Assert.Equal(metrics, page.Metrics); Assert.True(page.TryHandleBack());
        Assert.Equal("文字", Assert.IsType<WMText>(WMControlTree.Find(page.Editor.Draft, id)).Exifs[0].Prefix);
        await page.OpenToolAsync("text-content"); content = page.GetVisualDescendants().OfType<TextContentEditor>().Single(); Text(content, "自定义文字").Text = "移动内容";
        Click(content, "完成"); await page.WaitForRenderAsync(); Assert.Equal(history + 1, page.Editor.HistoryCount);
        Assert.Equal("移动内容", WMTextContentPreview.Resolve(Assert.IsType<WMText>(WMControlTree.Find(page.Editor.Draft, id)).Exifs));
        Assert.Equal(WMPosterMobilePanel.None, page.Panel);
    }

    [AvaloniaFact]
    public async Task SwitchingDockedConfigTabs_KeepsStageAndPanelHeightStable()
    {
        await using var fixture = await CreateAsync(width: 393, height: 844);
        var page = fixture.Page;
        Assert.True(await page.OpenToolAsync("canvas"));
        fixture.Window.UpdateLayout();
        var canvasHeight = page.Canvas.Bounds.Height;
        Assert.True(canvasHeight > 150);

        foreach (var tool in new[] { "canvas-size", "canvas-insets", "canvas-frame", "canvas-image", "add", "canvas" })
        {
            Assert.True(await page.OpenToolAsync(tool));
            fixture.Window.UpdateLayout();
            Assert.Equal(canvasHeight, page.Canvas.Bounds.Height, 1);
        }
    }

    [AvaloniaFact]
    public async Task AssetLibraryCropAndBack_ReusePreviewDecode_AndConfirmOnlyOneHistoryItem()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page; page.Editor.Select("LOGO"); var history = page.Editor.HistoryCount;
        await page.OpenToolAsync("replace"); var browser = page.GetVisualDescendants().OfType<MobileDesignerAssets>().Single(); await browser.PendingLoad;
        browser.Select(fixture.Assets.Item); Assert.True(page.Editor.IsTransactionActive); Assert.Equal(history, page.Editor.HistoryCount);
        Click(browser, "下一步"); fixture.Window.UpdateLayout(); Assert.Equal(WMPosterMobilePanel.AssetCrop, page.Panel); Assert.Equal(1, page.AssetCrop.SourceDecodeCount);
        Assert.True(page.TryHandleBack()); Assert.Equal(WMPosterMobilePanel.AssetLibrary, page.Panel);
        Click(browser, "下一步"); Assert.Equal(1, page.AssetCrop.SourceDecodeCount);
        Assert.True(await page.ConfirmAssetAsync()); await page.WaitForRenderAsync(); Assert.False(page.Editor.IsTransactionActive); Assert.Equal(history + 1, page.Editor.HistoryCount);
        Assert.Equal(fixture.Assets.Item.ResourcePath, Assert.IsType<WMLogo>(WMControlTree.Find(page.Editor.Draft, "LOGO")).Path);
        Assert.Equal(1, fixture.Assets.Remembered); Assert.NotNull(WMPosterAssetSlots.Find(page.Editor.Draft, WMControlTree.Find(page.Editor.Draft, "LOGO")!)!.Crop.Settings);
        page.Undo(); await page.WaitForRenderAsync(); Assert.Equal(fixture.OriginalLogo, Assert.IsType<WMLogo>(WMControlTree.Find(page.Editor.Draft, "LOGO")).Path);
    }

    [AvaloniaFact]
    public async Task LeavePrompt_ProtectsChangesAndSaveAndExitUsesTheSameStore()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page;
        page.Editor.Mutate("更改背景", () => page.Editor.Draft.BackgroundColor = "#E0E0E0FF");
        var leaving = fixture.Shell.BackAsync(); Assert.Equal(1, fixture.Shell.Dialogs.Count); Click(fixture.Shell.Dialogs, "继续编辑"); Assert.False(await leaving); Assert.Same(page, fixture.Shell.CurrentPage);
        leaving = fixture.Shell.BackAsync(); Click(fixture.Shell.Dialogs, "保存并退出"); Assert.True(await leaving); await page.PendingDisposal;
        Assert.Equal(0, fixture.Shell.NavigationDepth); Assert.True(File.Exists(fixture.Library.ConfigPath(page.Editor.Draft.ID)));
    }

    [AvaloniaFact]
    public async Task LateResourcePickerResult_AfterPageDisposalCannotMutateTheDocument()
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await CreateAsync(resourcePicker: (_, _) => pending.Task); var page = fixture.Page;
        await page.OpenToolAsync("canvas"); page.UpdateLayout();
        var toggle = Assert.Single(page.GetVisualDescendants().OfType<ToggleSwitch>(), field => AutomationProperties.GetName(field) == "启用主图");
        toggle.IsChecked = true; Click(page, "选择默认主图");
        Assert.True(page.IsBusy); var snapshot = Global.CanvasSerialize(page.Editor.Draft); var primary = page.Editor.Draft.Path; page.Dispose();
        pending.SetResult(fixture.Assets.Item.ResourcePath); await page.PendingDisposal;
        Assert.Equal(snapshot, Global.CanvasSerialize(page.Editor.Draft)); Assert.Equal(primary, page.Editor.Draft.Path);
    }

    [AvaloniaTheory]
    [InlineData("canvas-size", "画布比例", "400:300")]
    [InlineData("canvas", "背景颜色", "#FFFFFFFF")]
    public async Task InvalidFocusedInput_PreventsSavingAndCanBeCorrectedToOriginalWithoutToast(string tool, string label, string original)
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page; var notices = new List<string>(); page.Notice += (message, _) => notices.Add(message);
        await page.OpenToolAsync(tool); var input = Text(page, label); input.Focus(); input.Text = "not-a-value";
        Assert.False(await page.SaveAsync()); Assert.False(File.Exists(fixture.Library.ConfigPath(page.Editor.Draft.ID)));
        Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && (text.Text?.Contains("正数") == true || text.Text?.Contains("十六进制") == true));
        Assert.Empty(notices); input.Text = original; Assert.True(await page.SaveAsync()); Assert.False(page.IsDirty);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstanceCompletion_AppliesAnIsolatedDocumentAndReturnsWithoutWritingLibrary(bool leavePrompt)
    {
        WMCanvas? applied = null;
        await using var fixture = await CreateAsync(applyInstance: (document, _) => { applied = document; return Task.CompletedTask; }); var page = fixture.Page;
        page.Editor.Mutate("背景", () => page.Editor.Draft.BackgroundColor = "#102030FF");
        if (leavePrompt) { var leaving = fixture.Shell.BackAsync(); Click(fixture.Shell.Dialogs, "保存并退出"); Assert.True(await leaving); }
        else { await page.OpenToolAsync("canvas"); Assert.True(await page.SaveAsync()); }
        await page.PendingDisposal; Assert.NotNull(applied); Assert.NotSame(page.Editor.Draft, applied); Assert.Equal("#102030FF", applied.BackgroundColor);
        Assert.Equal(0, fixture.Shell.NavigationDepth); Assert.False(File.Exists(fixture.Library.ConfigPath(page.Editor.Draft.ID)));
    }

    [AvaloniaFact]
    public async Task PendingNewTextFont_AfterDisposalCannotAddOrRenderALayer()
    {
        var font = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await CreateAsync(fontForNewText: _ => font.Task); var page = fixture.Page; var snapshot = Global.CanvasSerialize(page.Editor.Draft); var metrics = page.Metrics;
        var adding = page.AddAsync(typeof(WMText), null); Assert.True(page.IsBusy); page.Dispose(); font.SetResult("Arial"); await adding; await page.PendingDisposal;
        Assert.Equal(snapshot, Global.CanvasSerialize(page.Editor.Draft));
        Assert.Equal(metrics!.DecodeCount, page.Metrics!.DecodeCount); Assert.Equal(metrics.LayoutCount, page.Metrics.LayoutCount);
        Assert.Equal(metrics.CompositeCount, page.Metrics.CompositeCount); Assert.Equal(metrics.EncodeCount, page.Metrics.EncodeCount);
        Assert.Equal(0, page.Metrics.SurfaceCacheBytes); Assert.Equal(0, page.Metrics.ResourceCacheBytes);
    }

    [AvaloniaFact]
    public async Task ClosedInspectorControls_CannotMutateTheCurrentObjectEvenAfterReselectingIt()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page; await page.AddAsync(typeof(WMText), null); await page.WaitForRenderAsync(); var id = page.Editor.SelectedControlId!;
        await page.OpenToolAsync("text-format"); fixture.Window.UpdateLayout();
        var bold = Assert.Single(page.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.ToggleButton>(), field => AutomationProperties.GetName(field) == "粗体");
        page.Editor.Select("LOGO"); await page.OpenToolAsync("logo"); page.Editor.Select(id); await page.OpenToolAsync("text-format"); fixture.Window.UpdateLayout();
        var snapshot = Global.CanvasSerialize(page.Editor.Draft); var history = page.Editor.HistoryCount; bold.IsChecked = true;
        Assert.Equal(snapshot, Global.CanvasSerialize(page.Editor.Draft)); Assert.Equal(history, page.Editor.HistoryCount);
    }

    [AvaloniaFact]
    public async Task FragmentStyles_UseTheMobileWheelAndInlineColorValidationBeforeCompletion()
    {
        await using var fixture = await CreateAsync(); var page = fixture.Page; await page.AddAsync(typeof(WMText), null); await page.WaitForRenderAsync();
        var id = page.Editor.SelectedControlId!;
        page.Editor.Mutate("照片字段", () => Assert.IsType<WMText>(WMControlTree.Find(page.Editor.Draft,id)).Exifs = [new() { Key = "Model", ValueStyle = new() { Enabled = true, FontColor = "#FFFFFFFF", FontSize = 3 } }]);
        await page.OpenToolAsync("text-content"); var content = page.GetVisualDescendants().OfType<TextContentEditor>().Single(); Click(content,"片段样式覆盖"); fixture.Window.UpdateLayout();
        Assert.NotNull(Number(content,"字段值字号")); Assert.Empty(content.GetVisualDescendants().OfType<InspectorNumericField>());
        var color = Text(content,"字段值颜色"); Assert.Equal(40,color.MinHeight); color.Focus(); color.Text = "invalid"; var history = page.Editor.HistoryCount;
        Click(content,"插入照片信息"); Assert.True(content.IsFieldLibraryOpen);
        Click(content,"完成"); Assert.False(content.IsFieldLibraryOpen); Assert.Equal(WMPosterMobilePanel.TextContent,page.Panel); Assert.Equal(history,page.Editor.HistoryCount);
        Assert.Contains(content.GetVisualDescendants().OfType<TextBlock>(), text => text.IsVisible && text.Text?.Contains("十六进制") == true);
        color.Text = "#102030FF"; Click(content,"完成"); Assert.Equal(WMPosterMobilePanel.None,page.Panel); Assert.Equal(history+1,page.Editor.HistoryCount);
        Assert.Equal("#102030FF",Assert.IsType<WMText>(WMControlTree.Find(page.Editor.Draft,id)).Exifs[0].ValueStyle.FontColor);
    }

    private async Task<Fixture> CreateAsync(int width = 393, int height = 870,
        Func<InspectorResourceKind, CancellationToken, Task<string?>>? resourcePicker = null,
        Func<WMCanvas,CancellationToken,Task>? applyInstance = null,
        Func<CancellationToken,Task<string>>? fontForNewText = null, Action<WMCanvas>? configure = null)
    {
        Directory.CreateDirectory(root); var original = Photo("original.png", SKColors.Red); var replacement = Photo("replacement.png", SKColors.Blue);
        var document = new WMCanvas { ID = Guid.NewGuid().ToString("N").ToUpperInvariant(), Name = "移动设计", LayoutSchemaVersion = 2,
            ImageProperties = new() { Show = false }, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, BackgroundColor = "#FFFFFFFF",
            Children = [new WMLogo { ID = "LOGO", Path = original, Percent = 20, Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(20), Width = WMStyleLength.Percent(40), Height = WMStyleLength.Percent(35) } }] };
        configure?.Invoke(document);
        var library = new WMNativeTemplateLibraryHost(Path.Combine(root, "library")); var assets = new Assets(new("blue", WMPosterAssetSource.Device, "image/png", "蓝色图片", replacement, "asset://blue", 1) { PixelWidth = 120, PixelHeight = 80 });
        var shell = new MobilePageNavigator(new Border()); var haptic = new Haptic();
        var page = new MobileTemplateDesignerPage(document, library, assets, _ => File.OpenRead(replacement), shell, haptic,
            fontForNewText: fontForNewText ?? (_ => Task.FromResult("Arial")), resourcePicker: resourcePicker, applyInstance: applyInstance);
        shell.Push(page, handlesBottomSafeArea: true); var window = new Window { Width = width, Height = height, Content = shell }; window.Show(); shell.ApplySafeArea(new Thickness(0, 24, 0, 20)); window.UpdateLayout(); await page.WaitForRenderAsync(); window.UpdateLayout();
        return new(window, shell, page, library, assets, haptic, original);
    }
    private string Photo(string name, SKColor color) { var path = Path.Combine(root, name); using var bitmap = new SKBitmap(120, 80); bitmap.Erase(color); using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray()); return path; }
    private static Button Button(Control root, string name) { root.UpdateLayout(); return Assert.Single(root.GetVisualDescendants().OfType<Button>(), control => AutomationProperties.GetName(control) == name); }
    private static TextBox Text(Control root, string name) { root.UpdateLayout(); return Assert.Single(root.GetVisualDescendants().OfType<TextBox>(), control => AutomationProperties.GetName(control) == name); }
    private static MobileNumericField Number(Control root, string label) => Assert.Single(root.GetVisualDescendants().OfType<MobileNumericField>(), control => control.Label == label && control.IsEffectivelyVisible);
    private static void Click(Control root, string name) => Button(root, name).RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static void SendKey(Control control, Key key) => control.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
    private sealed class Haptic : IWMHapticFeedback { public int Calls; public void Perform() => Calls++; }
    private sealed class Assets(WMPosterAssetReference item) : IWMPosterAssetLibrary
    { public WMPosterAssetReference Item => item; public int Remembered; public Task<IReadOnlyList<WMPosterAssetReference>> ListAsync(WMPosterAssetSource source, string templateId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<WMPosterAssetReference>>([item]); public Task<IReadOnlyList<WMPosterAssetReference>> ImportFromDeviceAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<WMPosterAssetReference>>([item]); public Task RememberUseAsync(WMPosterAssetReference asset, CancellationToken cancellationToken = default) { Remembered++; return Task.CompletedTask; } }
    private sealed record Fixture(Window Window, MobilePageNavigator Shell, MobileTemplateDesignerPage Page, WMNativeTemplateLibraryHost Library, Assets Assets, Haptic Haptic, string OriginalLogo) : IAsyncDisposable
    { public async ValueTask DisposeAsync() { Window.Close(); Shell.Dispose(); await Page.PendingDisposal; await Library.DisposeAsync(); } }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
