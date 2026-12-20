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
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class InspectorVisualCardGroupTests
{
    [AvaloniaFact]
    public void LogoGeneratedGraphicAndOrnament_RenderAsVisualCardPickersAndCommitChanges()
    {
        var logo = new WMLogo { ID = "LOGO", Name = "图形" };
        var canvas = NewCanvas(logo);
        var editor = WMTemplateEditorState.Create(canvas);
        editor.Select(logo.ID);
        using var inspector = new TemplateInspector();
        var window = Show(inspector);
        try
        {
            inspector.Display(editor);
            Pump(window);

            var graphicGroup = Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMGeneratedGraphicKind>>());
            Assert.Equal("图形类型", AutomationProperties.GetName(graphicGroup));
            Assert.Equal(10, graphicGroup.GetVisualDescendants().OfType<RadioButton>().Count());
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<NativeSelect>(), s => AutomationProperties.GetName(s) == "图形类型");

            Click(Card(graphicGroup, "弧字邮戳"));
            Pump(window);
            var currentLogo = Assert.IsType<WMLogo>(WMControlTree.Find(editor.Draft, logo.ID));
            Assert.Equal(WMGeneratedGraphicKind.PostmarkStamp, currentLogo.GeneratedGraphic?.Kind);
            Assert.Equal(new Thickness(1.5), Card(Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMGeneratedGraphicKind>>()), "弧字邮戳").BorderThickness);

            graphicGroup = Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMGeneratedGraphicKind>>());
            Click(Card(graphicGroup, "手绘装饰"));
            Pump(window);
            currentLogo = Assert.IsType<WMLogo>(WMControlTree.Find(editor.Draft, logo.ID));
            Assert.Equal(WMGeneratedGraphicKind.Ornament, currentLogo.GeneratedGraphic?.Kind);

            var ornamentGroup = Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMOrnamentStyle>>());
            Assert.Equal(5, ornamentGroup.GetVisualDescendants().OfType<RadioButton>().Count());
            Click(Card(ornamentGroup, "印章中线"));
            Pump(window);
            currentLogo = Assert.IsType<WMLogo>(WMControlTree.Find(editor.Draft, logo.ID));
            Assert.Equal(WMOrnamentStyle.SealDivider, currentLogo.GeneratedGraphic?.OrnamentStyle);

            graphicGroup = Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMGeneratedGraphicKind>>());
            Click(Card(graphicGroup, "无"));
            Pump(window);
            currentLogo = Assert.IsType<WMLogo>(WMControlTree.Find(editor.Draft, logo.ID));
            Assert.Null(currentLogo.GeneratedGraphic);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void LineAndContainerAndTextAndCanvasStyles_RenderAsVisualCardPickers()
    {
        var line = new WMLine { ID = "LINE", Name = "分割线", DashStyle = WMLineDashStyle.Dashed };
        var text = new WMText { ID = "TEXT", Name = "文字", EnableBorder = true, BorderStyle = WMBorderStyle.Dashed };
        var container = new WMContainer
        {
            ID = "BOX",
            Name = "容器",
            Border = new WMContainerBorder { Width = 0.3, Style = WMBorderStyle.Dotted },
            BackgroundGradient = new WMGradientFill { Type = WMGradientType.Linear },
            BlurMask = new WMBlurMask(),
            ContainerProperties = new WMImage { EnableGaussianBlur = true, GaussianDeep = 4 }
        };
        var canvas = NewCanvas(line, text, container);
        canvas.SheetPresentation = new WMSheetPresentation { EdgeStyle = WMBorderStyle.DashDot };
        var editor = WMTemplateEditorState.Create(canvas);
        using var inspector = new TemplateInspector();
        var window = Show(inspector);
        try
        {
            inspector.Display(editor);
            Pump(window);
            Assert.Equal(2, Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMBorderStyle>>()).ColumnCount);

            editor.Select(line.ID);
            Pump(window);
            Assert.Equal(6, Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMLineDashStyle>>()).GetVisualDescendants().OfType<RadioButton>().Count());
            Assert.Equal(2, inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMLineArrowStyle>>().Count());
            Assert.Equal(3, Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMLineCap>>()).GetVisualDescendants().OfType<RadioButton>().Count());
            Assert.Equal(6, Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMBlendMode>>()).GetVisualDescendants().OfType<RadioButton>().Count());

            editor.Select(text.ID);
            Pump(window);
            Assert.Equal(2, Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMBorderStyle>>()).ColumnCount);
            Assert.Equal(3, Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMLineCap>>()).GetVisualDescendants().OfType<RadioButton>().Count());

            editor.Select(container.ID);
            Pump(window);
            Assert.Equal(2, Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMBorderStyle>>()).ColumnCount);
            Assert.Equal(2, inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMGradientType>>().Count());
            Assert.Equal(6, Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMBlendMode>>()).GetVisualDescendants().OfType<RadioButton>().Count());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void VisualCardGroup_SupportsKeyboardNavigationAndNarrowWrapping()
    {
        var selected = WMLineDashStyle.Solid;
        var group = new InspectorVisualCardGroup<WMLineDashStyle>(
            "线型",
            selected,
            [
                (WMLineDashStyle.Solid, "实线"),
                (WMLineDashStyle.Dashed, "虚线"),
                (WMLineDashStyle.Dotted, "点线"),
                (WMLineDashStyle.DashDot, "点划线"),
                (WMLineDashStyle.Wavy, "波浪线"),
                (WMLineDashStyle.Double, "双线")
            ],
            InspectorVisualPreviews.LineDash,
            next => selected = next,
            desktopTypography: true);
        var window = new Window { Width = 260, Height = 300, Content = group };
        window.Show();
        Pump(window);
        try
        {
            Assert.Equal(3, group.ColumnCount);
            Card(group, "实线").Focus(NavigationMethod.Tab);
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Pump(window);
            Assert.Equal(WMLineDashStyle.Dashed, selected);

            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            Pump(window);
            Assert.Equal(WMLineDashStyle.Wavy, selected);

            window.Width = 180;
            Pump(window);
            Assert.Equal(2, group.ColumnCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void MobileInspectorSectionsAndCanvasControls_ExposeVisualCardPickers()
    {
        var logo = new WMLogo { ID = "LOGO", Name = "图形" };
        var line = new WMLine { ID = "LINE", Name = "分割线" };
        var text = new WMText { ID = "TEXT", Name = "文字", EnableBorder = true, BorderStyle = WMBorderStyle.Dashed };
        var container = new WMContainer
        {
            ID = "BOX",
            Name = "容器",
            Border = new WMContainerBorder { Width = 0.3, Style = WMBorderStyle.Dotted },
            BackgroundGradient = new WMGradientFill { Type = WMGradientType.Linear },
            ContainerProperties = new WMImage { EnableGaussianBlur = true, GaussianDeep = 4 }
        };
        var canvas = NewCanvas(logo, line, text, container);
        canvas.SheetPresentation = new WMSheetPresentation { EdgeStyle = WMBorderStyle.Dashed };
        var editor = WMTemplateEditorState.Create(canvas);
        using var inspector = new TemplateInspector { MobileStyle = true };
        var window = Show(inspector);
        try
        {
            editor.Select(logo.ID);
            inspector.SectionFilter = WMTemplateMobileInspectorSection.GeneratedGraphic;
            inspector.Display(editor);
            Pump(window);
            Assert.True(Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMGeneratedGraphicKind>>()).IsEffectivelyVisible);

            inspector.SectionFilter = WMTemplateMobileInspectorSection.LayerBlend;
            Pump(window);
            Assert.True(Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMBlendMode>>()).IsEffectivelyVisible);

            editor.Select(text.ID);
            inspector.SectionFilter = WMTemplateMobileInspectorSection.TextFormat;
            Pump(window);
            Assert.True(Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMBlendMode>>()).IsEffectivelyVisible);

            inspector.SectionFilter = WMTemplateMobileInspectorSection.TextBorder;
            Pump(window);
            Assert.True(Assert.Single(inspector.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMBorderStyle>>()).IsEffectivelyVisible);

            using var mobileCanvas = new MobileCanvasControls(() => editor, () => true);
            mobileCanvas.Present();
            var view = mobileCanvas.Views[WMMobileEditorTool.TemplateCanvas];
            window.Content = view;
            Pump(window);
            var edgeGroup = Assert.Single(view.GetVisualDescendants().OfType<InspectorVisualCardGroup<WMBorderStyle>>());
            Assert.True(edgeGroup.IsEffectivelyVisible);
            Click(Card(edgeGroup, "点划线"));
            Pump(window);
            Assert.Equal(WMBorderStyle.DashDot, editor.Draft.SheetPresentation?.EdgeStyle);
        }
        finally { window.Close(); }
    }

    private static WMCanvas NewCanvas(params IWMControl[] children)
    {
        var canvas = new WMCanvas
        {
            ID = "CANVAS",
            Name = "测试模板",
            LayoutSchemaVersion = 2,
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 800, ReferenceHeight = 600 }
        };
        foreach (var child in children)
        {
            child.Style.Position = WMPosition.Absolute;
            canvas.Children.Add(child);
        }
        return canvas;
    }

    private static Window Show(Control control)
    {
        var window = new Window { Width = 270, Height = 900, Content = control, UseLayoutRounding = false };
        window.Show();
        Pump(window);
        return window;
    }

    private static RadioButton Card(Control group, string name) =>
        group.GetVisualDescendants().OfType<RadioButton>().Single(b => AutomationProperties.GetName(b) == name);

    private static void Click(RadioButton button) =>
        button.IsChecked = true;

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
