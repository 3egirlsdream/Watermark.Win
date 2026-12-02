using Avalonia.Automation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class TemplateInspectorTests
{
    [AvaloniaFact]
    public void FrameCornerRadius_AcceptsOriginalUpperRangeAndRestoresSavedValue()
    {
        var canvas = Canvas(); canvas.FrameProperties.Enabled = canvas.FrameProperties.EnableRadius = true;
        canvas.FrameProperties.CornerRadius = 150;
        var editor = WMTemplateEditorState.Create(canvas);
        using var inspector = new TemplateInspector(); var window = Show(inspector, editor);
        try
        {
            Assert.Equal(150m, Number(inspector, "圆角半径").Number.Value);
            SetNumber(inspector, "圆角半径", 200);
            Assert.Equal(200, editor.Draft.FrameProperties.CornerRadius);
            Assert.Equal(200, Global.ReadConfig(Global.CanvasSerialize(editor.Draft)).FrameProperties.CornerRadius);
            Assert.True(editor.Undo()); Pump();
            Assert.Equal(150, editor.Draft.FrameProperties.CornerRadius);
            Assert.Equal(150m, Number(inspector, "圆角半径").Number.Value);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("上")]
    [InlineData("下")]
    [InlineData("左")]
    [InlineData("右")]
    public void EqualBorderSide_RoundTripsIndependentlyAndUndoInvalidatesOldInputs(string side)
    {
        var canvas = Canvas(); WMPosterAssetSlots.EnsurePrimary(canvas);
        var editor = WMTemplateEditorState.Create(canvas);
        using var inspector = new TemplateLayoutPanel();
        var window = ShowLayout(inspector, editor);
        try
        {
            var field = Assert.Single(inspector.GetVisualDescendants().OfType<CanvasBorderWidthField>());
            var inputs = field.GetVisualDescendants().OfType<CheckBox>().ToArray();
            Assert.Equal(new[] { "上", "下", "左", "右" }, inputs.Select(input => input.Content));
            Assert.All(inputs, input => Assert.Equal(global::Avalonia.Layout.VerticalAlignment.Center, input.VerticalContentAlignment));
            var input = Assert.Single(inputs, input => Equals(input.Content, side));
            var before = editor.HistoryCount;
            input.IsChecked = true; Pump();
            Assert.Equal(before + 1, editor.HistoryCount);
            Assert.False(editor.IsTransactionActive);
            var restored = Global.ReadConfig(Global.CanvasSerialize(editor.Draft)).BorderSameWidth;
            Assert.Equal(1, restored.TrueCount);
            Assert.True(side switch { "上" => restored.Top, "下" => restored.Bottom, "左" => restored.Left, _ => restored.Right });
            Assert.True(editor.Undo()); Pump();
            Assert.False(editor.Draft.BorderSameWidth.AnyTrue);
            input.IsChecked = false; input.IsChecked = true; Pump();
            Assert.False(editor.Draft.BorderSameWidth.AnyTrue);
            Assert.True(editor.Redo()); Pump();
            Assert.Equal(1, editor.Draft.BorderSameWidth.TrueCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void EqualBorders_AreAbsentWithoutPrimaryImage()
    {
        var editor = WMTemplateEditorState.Create(Canvas());
        using var inspector = new TemplateLayoutPanel();
        var window = ShowLayout(inspector, editor);
        try { Assert.Empty(inspector.GetVisualDescendants().OfType<CanvasBorderWidthField>()); }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ColorPopup_UsesPhosphorActionsAndDoesNotDirtyTemplateOnOpenClose()
    {
        var editor = WMTemplateEditorState.Create(Canvas());
        using var inspector = new TemplateInspector();
        var window = Show(inspector, editor);
        var field = Assert.Single(inspector.GetVisualDescendants().OfType<InspectorColorField>(),
            field => AutomationProperties.GetName(field.Hex) == "背景颜色");
        field.Swatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Assert.True(field.IsPaletteOpen);
        inspector.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "选择背景颜色").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var actions = field.Palette.GetVisualDescendants().OfType<Button>().Where(button =>
            AutomationProperties.GetAutomationId(button) is "desktop-rgb-eyedropper" or "desktop-rgb-format").ToArray();
        Assert.Equal(2, actions.Length);
        Assert.All(actions, action => Assert.IsType<PhosphorIcon>(action.Content));
        field.Palette.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Pump();
        Assert.False(editor.IsTransactionActive);
        Assert.False(editor.IsDirty);
        Assert.True(field.IsPaletteOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void SliderPointerGesture_AlignsThumbAndNumber_AndCommitsOnce()
    {
        var canvas = Canvas();
        canvas.FrameProperties.Enabled = true;
        var editor = WMTemplateEditorState.Create(canvas);
        using var inspector = new TemplateLayoutPanel();
        var window = ShowLayout(inspector, editor);
        var field = Number(inspector, "外框留白");
        var thumb = Assert.Single(field.Track.GetVisualDescendants().OfType<Thumb>());
        var center = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
        var numberCenter = field.Number.TranslatePoint(new Point(0, field.Number.Bounds.Height / 2), window)!.Value;
        Assert.Equal(numberCenter.Y, center.Y, 4);
        Assert.Equal(15, thumb.Bounds.Height);
        var before = editor.HistoryCount;
        window.MouseDown(center, MouseButton.Left);
        window.MouseMove(center + new Vector(15, 0));
        window.MouseMove(center + new Vector(30, 0));
        window.MouseUp(center + new Vector(30, 0), MouseButton.Left);
        Assert.True(editor.Draft.FrameProperties.BorderPadding > 0);
        Assert.Equal(before + 1, editor.HistoryCount);
        Assert.False(editor.IsTransactionActive);
        Assert.True(editor.Undo()); Pump();
        Assert.Equal(0, editor.Draft.FrameProperties.BorderPadding);
        window.Close();
    }

    [AvaloniaFact]
    public void TransformRatio_UpdatesBothAxesAndDoesNotCreateHistoryForThePreference()
    {
        var canvas = Canvas();
        canvas.Children.Add(new WMLogo { ID = "LOGO", Style = new WMStyle { Position = WMPosition.Absolute } });
        var editor = WMTemplateEditorState.Create(canvas, trackDefaultPrimary: false);
        editor.Select("LOGO");
        using var inspector = new TemplateLayoutPanel();
        var window = ShowLayout(inspector, editor);
        SetNumber(inspector, "水平缩放", 2);
        Assert.Equal(2, editor.Draft.Children[0].Style.Transform.ScaleY);
        Assert.Equal(2m, Number(inspector, "垂直缩放").Number.Value);
        var history = editor.HistoryCount;
        Toggle(inspector, "保持宽高比例").IsChecked = false; Pump();
        Assert.Equal(history, editor.HistoryCount);
        SetNumber(inspector, "水平缩放", 3);
        Assert.Equal(2, editor.Draft.Children[0].Style.Transform.ScaleY);
        Assert.True(editor.Undo()); Pump();
        Assert.Equal(2, editor.Draft.Children[0].Style.Transform.ScaleX);
        window.Close();
    }

    [AvaloniaFact]
    public void ColorEntry_PreservesRgbaAlphaAndUndo()
    {
        var editor = WMTemplateEditorState.Create(Canvas());
        using var inspector = new TemplateInspector();
        var window = Show(inspector, editor);
        var field = Assert.Single(inspector.GetVisualDescendants().OfType<InspectorColorField>(),
            field => AutomationProperties.GetName(field.Hex) == "背景颜色");
        field.Hex.Text = "#12345680";
        field.Hex.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Equal("#12345680", editor.Draft.BackgroundColor);
        Assert.Equal(0x80, field.Palette.Color.A);
        Assert.Equal(0x12, field.Palette.Color.R);
        Assert.Equal(0x56, field.Palette.Color.B);
        Assert.True(editor.Undo()); Pump();
        Assert.Equal("#FFFFFFFF", editor.Draft.BackgroundColor);
        window.Close();
    }

    [AvaloniaFact]
    public void CanvasPolicy_PrimaryCannotBeDisabledInFollowMode_AndUndoRestoresManifest()
    {
        var editor = WMTemplateEditorState.Create(Canvas());
        using var inspector = new TemplateInspector();
        using var panel = new TemplateLayoutPanel();
        panel.Display(editor);
        inspector.Display(editor);
        var grid = new Grid { ColumnDefinitions = new("*,*"), Children = { panel, inspector } };
        Grid.SetColumn(inspector, 1);
        var window = new Window { Width = 700, Height = 900, Content = grid };
        window.Show();
        Pump();
        Choose(panel, "尺寸策略", "跟随主图");
        Assert.Equal(WMCanvasSizingMode.FollowPrimary, editor.Draft.CanvasSizing.Mode);
        Assert.True(editor.Draft.HasPrimaryImage);
        Assert.False(Toggle(inspector, "启用主图").IsEnabled);
        Assert.Equal(editor.Draft.PosterManifest.PrimaryAssetSlotId, editor.Draft.PosterManifest.AssetSlots[0].Id);
        Choose(panel, "尺寸策略", "固定画布");
        Toggle(inspector, "启用主图").IsChecked = false;
        Pump();
        Assert.False(editor.Draft.HasPrimaryImage);
        Assert.True(editor.Undo());
        Pump();
        Assert.True(editor.Draft.HasPrimaryImage);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(WMCanvasSizingMode.FollowPrimary)]
    [InlineData(WMCanvasSizingMode.Fixed)]
    public async Task PrimaryVisibility_RepaintsThroughTheInspectorAndSurvivesUndoAndReload(WMCanvasSizingMode sizing)
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"wm-primary-{Guid.NewGuid():N}.png");
        using var source = new SKBitmap(320, 240);
        source.Erase(SKColors.CornflowerBlue);
        using (var data = source.Encode(SKEncodedImageFormat.Png, 100))
        using (var file = File.Create(sourcePath))
            data.SaveTo(file);

        var document = Canvas();
        document.CanvasSizing.Mode = sizing;
        document.Path = sourcePath;
        document.Exif[document.ID] = new() { ["Model"] = "Camera fixture" };
        var primaryId = WMPosterAssetSlots.EnsurePrimary(document).Id;
        var editor = WMTemplateEditorState.Create(document);
        using var inspector = new TemplateInspector();
        inspector.Display(editor);
        using var canvas = new TemplateCanvas { Editor = editor };
        var content = new Grid { ColumnDefinitions = new("*,350"), Children = { canvas, inspector } };
        Grid.SetColumn(inspector, 1);
        var window = new Window { Width = 800, Height = 850, Content = content };
        using var design = new ComponentDesignHost();
        try
        {
            window.Show();
            design.Attach(editor, canvas);
            await design.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Pump();
            using var visible = design.Engine.CompositeToBitmap();
            Assert.Equal(SKColors.CornflowerBlue, visible.GetPixel(visible.Width / 2, visible.Height / 2));
            design.Engine.ResetMetrics();

            var toggle = Toggle(inspector, "显示图片");
            toggle.BringIntoView();
            Pump();
            var center = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            await design.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Pump();

            using var hidden = design.Engine.CompositeToBitmap();
            Assert.Equal((visible.Width, visible.Height), (hidden.Width, hidden.Height));
            Assert.Equal(SKColors.White, hidden.GetPixel(hidden.Width / 2, hidden.Height / 2));
            Assert.Equal(1, design.Engine.GetMetrics().BaseBuildCount);
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(sourcePath, editor.Draft.Path);
            Assert.Equal("Camera fixture", editor.Draft.Exif[editor.Draft.ID]["Model"]);
            var reloaded = Global.ReadConfig(Global.CanvasSerializeTemplateFile(editor.Draft));
            Assert.Equal(primaryId, reloaded.PosterManifest.PrimaryAssetSlotId);
            Assert.False(reloaded.ImageProperties.Show);
            using var applied = new WMTemplateRenderer(new WatermarkHelper()).RenderBitmap(reloaded, source);
            Assert.Equal(SKColors.White, applied.GetPixel(applied.Width / 2, applied.Height / 2));

            Assert.True(editor.Undo());
            Assert.True(editor.Draft.ImageProperties.Show);
            Assert.True(editor.Redo());
            Assert.False(editor.Draft.ImageProperties.Show);
            await design.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            design.Detach(clearCanvas: true);
            window.Close();
            File.Delete(sourcePath);
        }
    }

    [AvaloniaFact]
    public void NumericParameter_StreamsPreviewChanges_ButCommitsOnlyOneUndoEntry()
    {
        var canvas = Canvas();
        canvas.Children.Add(new WMText { ID = "TEXT", Style = new WMStyle { Position = WMPosition.Absolute }, FontSize = 2, Exifs = [new WMExifConfigInfo { Prefix = "Hello" }] });
        var editor = WMTemplateEditorState.Create(canvas);
        editor.Select("TEXT");
        using var inspector = new TemplateInspector();
        var window = Show(inspector, editor);
        var field = Number(inspector, "字号");
        Assert.Equal(30, field.Number.Bounds.Height);
        Assert.Equal(30, field.Track.Bounds.Height);
        var changes = new List<WMTemplateChangeSet>();
        editor.DetailedChanged += changes.Add;
        var before = editor.HistoryCount;
        field.Track.Value = 3;
        field.Track.Value = 4;
        Assert.Equal(4, Assert.IsType<WMText>(editor.Draft.Children[0]).FontSize);
        Assert.Equal(before, editor.HistoryCount);
        Assert.True(editor.IsTransactionActive);
        field.Number.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Equal(before + 1, editor.HistoryCount);
        Assert.False(editor.IsTransactionActive);
        Assert.Equal(2, changes.Count(change => change.Phase == WMTemplateChangePhase.Update));
        Assert.True(editor.Undo()); Pump();
        Assert.Equal(2, Assert.IsType<WMText>(editor.Draft.Children[0]).FontSize);
        window.Close();
    }

    [AvaloniaFact]
    public void EscapeDuringNumericEdit_RestoresSnapshotWithoutAddingHistory()
    {
        var editor = WMTemplateEditorState.Create(Canvas());
        using var inspector = new TemplateLayoutPanel();
        var window = ShowLayout(inspector, editor);
        var before = Global.CanvasSerialize(editor.Draft);
        var input = Input(inspector, "宽度（像素）");
        input.Text = "1800";
        input.Text = "2100";
        input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Pump();
        Assert.Equal(before, Global.CanvasSerialize(editor.Draft));
        Assert.False(editor.CanUndo);
        Assert.False(editor.IsTransactionActive);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(265)]
    [InlineData(300)]
    public void DesktopCanvasDimensions_MatchTheMeasuredFieldGeometry(double panelWidth)
    {
        var editor = WMTemplateEditorState.Create(Canvas());
        // The reference was captured at 2×, which preserves half-DIP positions.
        using var inspector = new TemplateLayoutPanel { UseLayoutRounding = false };
        var window = new Window { Width = panelWidth, Height = 850, Content = inspector };
        inspector.Display(editor);
        window.Show();
        try
        {
            Pump();
            window.UpdateLayout();
            var widthRect = MatchField("宽度（像素）");
            var heightRect = MatchField("高度（像素）");
            var ratioRect = MatchField("画布比例");
            Assert.Equal(widthRect.Width, heightRect.Width, 3);
            Assert.Equal(widthRect.Top, heightRect.Top, 3);
            Assert.Equal(widthRect.Right + 8, heightRect.Left, 3);
            Assert.Equal(widthRect.Left, ratioRect.Left, 3);
            Assert.Equal(heightRect.Right, ratioRect.Right, 3);
            var width = Input(inspector, "宽度（像素）");
            var border = Assert.IsType<Border>(width.Parent);
            Assert.True(width.Focus());
            Pump();
            Assert.Equal("#ff4d80c8", border.BorderBrush?.ToString());
            Assert.Equal(2, border.BoxShadow[0].Spread);
            Assert.Equal("例如 3:2", Input(inspector, "画布比例").Watermark);
        }
        finally { window.Close(); }

        Rect MatchField(string name)
        {
            var input = Input(inspector, name);
            var surface = Assert.IsType<Border>(input.Parent);
            var label = Assert.IsType<StackPanel>(surface.Parent).Children.OfType<TextBlock>().First();
            var origin = surface.TranslatePoint(default, inspector)!.Value;
            Assert.Equal(30, surface.Bounds.Height);
            Assert.Equal(origin - new Vector(0, 20), label.TranslatePoint(default, inspector));
            Assert.Equal(15, label.Bounds.Height);
            Assert.Equal(new Thickness(7, 0), input.Padding);
            Assert.Equal(global::Avalonia.Layout.VerticalAlignment.Center, input.VerticalContentAlignment);
            return new Rect(origin, surface.Bounds.Size);
        }
    }

    [AvaloniaFact]
    public void DesktopCanvasDimensions_KeepTypingInOneEditAndUpdateTheRatioInPlace()
    {
        var editor = WMTemplateEditorState.Create(Canvas());
        using var inspector = new TemplateLayoutPanel();
        var window = ShowLayout(inspector, editor);
        try
        {
            var width = Input(inspector, "宽度（像素）"); var height = Input(inspector, "高度（像素）");
            var ratio = Input(inspector, "画布比例");
            var original = Global.CanvasSerialize(editor.Draft); var history = editor.HistoryCount;
            Assert.True(width.Focus());
            width.Text = "";
            Assert.Equal(1600, editor.Draft.CanvasSizing.ReferenceWidth);
            Assert.False(editor.IsTransactionActive);
            width.Text = "1800";
            width.Text = "2100";
            window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            Assert.Equal(2101, editor.Draft.CanvasSizing.ReferenceWidth);
            Assert.Equal("2101:1200", ratio.Text);
            Assert.True(editor.IsTransactionActive);
            Assert.True(height.Focus());
            Assert.Equal(history + 1, editor.HistoryCount);
            Assert.False(editor.IsTransactionActive);
            ratio.Text = "3:2";
            Assert.True(inspector.CommitPendingInputs());
            Pump();
            Assert.Same(width, Input(inspector, "宽度（像素）"));
            Assert.Equal("6000", width.Text);
            Assert.Equal("4000", height.Text);
            Assert.Equal("6000:4000", ratio.Text);
            Assert.Equal(history + 2, editor.HistoryCount);
            Assert.True(editor.Undo());
            Assert.Equal(2101, editor.Draft.CanvasSizing.ReferenceWidth);
            Assert.True(editor.Undo());
            Pump();
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Anchors_AreIndependent_AndSurviveSerializationWithFlexSettings()
    {
        var canvas = Canvas();
        canvas.Children.Add(new WMContainer { ID = "GROUP", Name = "内容组", Style = new WMStyle
        { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(80), Height = WMStyleLength.Percent(25) } });
        var editor = WMTemplateEditorState.Create(canvas, trackDefaultPrimary: false);
        editor.Select("GROUP");
        using var inspector = new TemplateInspector { MobileStyle = true };
        var window = Show(inspector, editor);
        Toggle(inspector, "右锚定").IsChecked = true; Pump();
        Toggle(inspector, "下锚定").IsChecked = true; Pump();
        SetNumber(inspector, "右", 7);
        SetNumber(inspector, "下", 9);
        Choose(inspector, "排列方向", "纵向");
        Choose(inspector, "主轴对齐", "居中");
        SetNumber(inspector, "统一间距", 2);
        var persisted = Global.ReadConfig(Global.CanvasSerialize(editor.Draft)).Children[0];
        Assert.Equal(7, persisted.Style.Right!.Value);
        Assert.Equal(9, persisted.Style.Bottom!.Value);
        Assert.Equal(Watermark.Shared.Enums.Orientation.Vertical, persisted.Style.FlexDirection);
        Assert.Equal(WMJustifyContent.Center, persisted.Style.JustifyContent);
        Assert.Equal(2, persisted.Style.Gap);
        window.Close();
    }

    [AvaloniaFact]
    public void LineDirection_UsesOnlyOneLengthAxisAndKeepsThickness()
    {
        var canvas = Canvas();
        canvas.Children.Add(new WMLine { ID = "LINE", Style = new WMStyle { Position = WMPosition.Absolute }, Thickness = 4, LengthPercent = 35 });
        var editor = WMTemplateEditorState.Create(canvas);
        editor.Select("LINE");
        using var inspector = new TemplateInspector();
        var window = Show(inspector, editor);
        Choose(inspector, "方向", "纵向");
        SetNumber(inspector, "长度", 48);
        var line = Assert.IsType<WMLine>(Global.ReadConfig(Global.CanvasSerialize(editor.Draft)).Children[0]);
        Assert.True(line.Style.Width.IsAuto);
        Assert.Equal(48, line.Style.Height.Value);
        Assert.Equal(4, line.Thickness);
        Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<ComboBox>(), box => AutomationProperties.GetName(box) == "宽度");
        window.Close();
    }

    [AvaloniaFact]
    public void AssetSlot_GraphicsAreExcludedFromPhotoAutofill_AndLockPreventsEditing()
    {
        var canvas = Canvas();
        canvas.Children.Add(new WMLogo { ID = "LOGO", Style = new WMStyle { Position = WMPosition.Absolute }, Name = "贴图" });
        var editor = WMTemplateEditorState.Create(canvas);
        editor.Select("LOGO");
        using var inspector = new TemplateInspector();
        var window = Show(inspector, editor);
        Toggle(inspector, "可替换图片槽").IsChecked = true; Pump();
        Choose(inspector, "素材用途", "照片");
        Assert.Single(WMPosterAssetSlots.OrderedPhotoSlots(editor.Draft));
        Choose(inspector, "素材用途", "图形");
        Assert.Empty(WMPosterAssetSlots.OrderedPhotoSlots(editor.Draft));
        var json = Global.CanvasSerialize(editor.Draft);
        var loaded = Global.ReadConfig(json);
        Assert.Equal(WMPosterAssetPurpose.Graphic, WMPosterAssetSlots.Find(loaded, loaded.Children[0])!.Purpose);
        editor.Mutate("锁定", () => editor.Draft.Children[0].IsLocked = true, WMTemplateChangeKind.Selection);
        Pump();
        var before = Global.CanvasSerialize(editor.Draft);
        Toggle(inspector, "白色转透明").IsChecked = true;
        Pump();
        Assert.Equal(before, Global.CanvasSerialize(editor.Draft));
        window.Close();
    }

    private static WMCanvas Canvas() => new()
    {
        Name = "属性测试", LayoutSchemaVersion = 2,
        CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
        ImageProperties = new WMImage { Show = false }
    };

    private static Window ShowLayout(TemplateLayoutPanel panel, WMTemplateEditorState editor)
    {
        panel.Display(editor);
        if (panel.Children.OfType<Border>().Select(card => card.Child).OfType<Expander>().SingleOrDefault() is { } advanced)
            advanced.IsExpanded = true;
        var window = new Window { Width = 350, Height = 900, Content = panel };
        window.Show(); Pump(); return window;
    }

    private static Window Show(TemplateInspector inspector, WMTemplateEditorState editor)
    {
        inspector.Display(editor);
        var window = new Window { Width = 350, Height = 900, Content = inspector };
        window.Show(); Pump(); return window;
    }

    private static ToggleSwitch Toggle(Control inspector, string label) =>
        Assert.Single(inspector.GetVisualDescendants().OfType<ToggleSwitch>(), control => AutomationProperties.GetName(control) == label);

    private static InspectorNumericField Number(Control inspector, string label) =>
        Assert.Single(inspector.GetVisualDescendants().OfType<InspectorNumericField>(), field => AutomationProperties.GetName(field.Number) == label);

    private static TextBox Input(Control inspector, string label) =>
        Assert.Single(inspector.GetVisualDescendants().OfType<TextBox>(), input => AutomationProperties.GetName(input) == label);

    private static void SetNumber(Control inspector, string label, decimal value)
    {
        var field = Number(inspector, label);
        field.Number.Value = value;
        field.Number.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Pump();
    }

    private static void Choose(Control inspector, string label, string value)
    {
        var segments = inspector.GetVisualDescendants().OfType<Control>().SingleOrDefault(control => AutomationProperties.GetName(control) == label
            && control.GetVisualDescendants().OfType<RadioButton>().Any());
        if (segments is not null)
        {
            Assert.Single(segments.GetVisualDescendants().OfType<RadioButton>(), button => AutomationProperties.GetName(button) == value).IsChecked = true;
            Pump(); return;
        }
        var input = Assert.Single(inspector.GetVisualDescendants().OfType<ComboBox>(), control => AutomationProperties.GetName(control) == label);
        input.SelectedItem = Assert.Single(input.Items, item => item?.ToString() == value);
        Pump();
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();
}
