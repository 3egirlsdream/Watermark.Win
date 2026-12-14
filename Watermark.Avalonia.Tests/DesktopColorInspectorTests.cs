using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;
public sealed class DesktopColorInspectorTests
{
    [AvaloniaFact]
    public void WorkspaceDefaultNameAndBusyPresetCommandsSurvivePresentation()
    {
        var state = DesktopColorInspectorSamples.Create("basic");
        state.ColorGradeTool.Draft.Name = "工作台调整";
        var view = new ColorGradeControls(galleryTool: true);
        var names = new List<string>();
        view.SavePresetRequested += names.Add;
        var window = new Window { Content = view };
        window.Show();
        try
        {
            view.Present(state, true, null);
            var save = view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "保存调色风格");
            view.SetPresetMutationBusy(true);
            view.Present(state, true, null);
            Assert.False(save.IsEnabled);
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(names);
            view.SetPresetMutationBusy(false);
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.StartsWith("调色预设 ", Assert.Single(names));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ColorInspector_NumericEscapeRestoresRecipeAndFixedActionsRemainExplicit()
    {
        var view=new ColorGradeControls();var state=DesktopColorInspectorSamples.Create("basic");view.Present(state,true,null);var changes=new List<WMColorRecipe>();view.RecipeChanged+=changes.Add;var applied=0;var names=new List<string>();view.ApplyRequested+=()=>applied++;view.SavePresetRequested+=names.Add;
        var window=new Window{Content=view,Width=310,Height=400};window.Show();window.UpdateLayout();
        try
        {
            var exposure=view.GetVisualDescendants().OfType<NumericUpDown>().Single(n=>AutomationProperties.GetName(n)=="曝光");exposure.Value=1.25m;Assert.Equal(1.25f,changes[^1].Grade.Exposure);Assert.Equal(0,state.ColorGradeTool.Draft.Grade.Exposure);
            exposure.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});Assert.Equal(0,changes[^1].Grade.Exposure);Assert.Equal(2,changes.Count);
            var scroll=view.GetVisualDescendants().OfType<ScrollViewer>().Single(s=>AutomationProperties.GetAutomationId(s)=="color-scroll");scroll.ScrollToEnd();window.UpdateLayout();
            var footer=view.GetVisualDescendants().OfType<Border>().Single(c=>AutomationProperties.GetAutomationId(c)=="color-footer");Assert.True(footer.Bounds.Height > 0);Assert.Equal(view.Bounds.Height,footer.TranslatePoint(default,view)!.Value.Y + footer.Bounds.Height,3);
            Button Button(string name)=>view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name);
            void Click(Button b){var p=b.TranslatePoint(new Point(b.Bounds.Width/2,b.Bounds.Height/2),window)!.Value;window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);}
            var apply=Button("应用到当前照片");Click(apply);Click(Button("保存调色风格"));Assert.Equal(1,applied);Assert.StartsWith("调色预设 ",Assert.Single(names));Assert.Equal(2,changes.Count);
            Click(Button("重置人工调整"));Assert.Equal(3,changes.Count);Assert.Null(changes[^1].ReferenceProfile);
            view.IsVisible=false;apply.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));Assert.Equal(1,applied);
        }
        finally{window.Close();}
    }
    [AvaloniaFact]
    public void ColorInspector_ExposureTrackUsesPointerPosition()
    {
        var view = new ColorGradeControls();
        view.Present(DesktopColorInspectorSamples.Create("basic"), true, null);
        var changes = new List<WMColorRecipe>();
        view.RecipeChanged += changes.Add;
        var window = new Window { Content = view, Width = 340, Height = 820 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var exposure = view.GetVisualDescendants().OfType<Slider>().Single(slider => AutomationProperties.GetName(slider) == "曝光");
            Point At(double fraction) => exposure.TranslatePoint(new Point(exposure.Bounds.Width * fraction, exposure.Bounds.Height / 2), window)!.Value;

            window.MouseDown(At(.75), MouseButton.Left);
            Assert.InRange(Assert.Single(changes).Grade.Exposure, 2.5f, 2.7f);
            window.MouseMove(At(.25), RawInputModifiers.LeftMouseButton);
            window.MouseUp(At(.25), MouseButton.Left);
            Assert.InRange(changes[^1].Grade.Exposure, -2.7f, -2.5f);
            var count = changes.Count;
            window.MouseMove(At(.9));
            Assert.Equal(count, changes.Count);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ColorInspector_BorrowedReferenceAndCurrentPresetCommandsSurviveRefresh()
    {
        using var bitmap=Picture();var state=DesktopColorInspectorSamples.Create("auto");var view=new ColorGradeControls();view.Present(state,true,bitmap);var window=new Window{Content=view,Width=340,Height=820};window.Show();window.UpdateLayout();var changes=new List<WMColorRecipe>();view.RecipeChanged+=changes.Add;var selected=new List<string>();view.PresetSelected+=selected.Add;
        try
        {
            var image=Assert.Single(view.GetVisualDescendants().OfType<Image>());var scroll=view.GetVisualDescendants().OfType<ScrollViewer>().Single(s=>AutomationProperties.GetAutomationId(s)=="color-scroll");scroll.Offset=new Vector(0,100);window.UpdateLayout();var offset=scroll.Offset;
            view.Present(state,true,bitmap);window.UpdateLayout();Assert.Equal(offset,scroll.Offset);Assert.Same(bitmap,image.Source);Assert.Empty(changes);
            MenuItem Menu(string label)=>view.ContextMenu!.Items.OfType<MenuItem>().Single(m=>AutomationProperties.GetName(m)==label||m.Header?.ToString()==label);
            var presets=Menu("调色风格");var old=Assert.IsType<MenuItem>(presets.Items[0]);view.Present(state with{ColorGradeTool=state.ColorGradeTool with{Presets=[new WMColorRecipe{Id="new",Name="new"}]}},true,bitmap);old.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Empty(selected);
            Assert.IsType<MenuItem>(Assert.Single(presets.Items)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Equal("new",Assert.Single(selected));
            var scopes=new List<WMApplyScope>();view.ScopeChanged+=scopes.Add;Menu("调色应用范围").Items.OfType<MenuItem>().Single(m=>Equals(m.Tag,WMApplyScope.Selected)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Equal(WMApplyScope.Selected,Assert.Single(scopes));
            view.Present(state with{ApplyScope=WMApplyScope.Selected},true,bitmap);Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="应用到选中照片");
            var cleared=0;view.ClearReferenceRequested+=()=>cleared++;view.Present(DesktopColorInspectorSamples.Create("noimage"),true,null);Assert.Null(image.Source);Menu("清除参考风格").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Equal(1,cleared);
            view.Present(DesktopColorInspectorSamples.Create("basic"),true,null);Menu("清除参考风格").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Equal(1,cleared);Assert.Null(image.Source);Assert.Equal(240,bitmap.PixelSize.Width);Assert.Empty(changes);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void ColorInspector_DedicatedTabsPerSectionResetAndPinnedHistogramWorkTogether()
    {
        using var bitmap = Picture();
        var view = new ColorGradeControls(galleryTool: true);
        var state = DesktopColorInspectorSamples.Create("basic");
        view.Present(state, true, null);
        var changes = new List<WMColorRecipe>();
        view.RecipeChanged += changes.Add;
        var window = new Window { Content = view, Width = 330, Height = 820 };
        window.Show();
        window.UpdateLayout();
        try
        {
            Button ByName(string name) => view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
            Button ById(string id) => view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == id);
            NumericUpDown Num(string name) => view.GetVisualDescendants().OfType<NumericUpDown>().Single(n => AutomationProperties.GetName(n) == name);

            // Default tab is Tone: Exposure + HDR visible, Color/Curves/Style hidden
            Assert.True(Num("曝光").IsEffectivelyVisible);
            Assert.True(Num("高光").IsEffectivelyVisible);
            Assert.False(Num("色温").IsEffectivelyVisible);
            Assert.False(view.GetVisualDescendants().OfType<ColorCurveEditor>().Single().IsEffectivelyVisible);

            // Edit Exposure on Tone tab
            Num("曝光").Value = 1.5m;
            Assert.Equal(1.5f, changes[^1].Grade.Exposure);

            // Switch to Color tab: White Balance + Vibrance + HSL all open and visible
            ById("color-tab-color").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.False(Num("曝光").IsEffectivelyVisible);
            Assert.True(Num("色温").IsEffectivelyVisible);
            Assert.True(Num("自然饱和度").IsEffectivelyVisible);
            Assert.True(Num("HSL 色相").IsEffectivelyVisible);

            // Per-section reset: resetting White Balance clears Temp/Tint without affecting Exposure
            Num("色温").Value = 30m;
            Num("色调").Value = -12m;
            Assert.Equal(30f, changes[^1].Grade.Temperature);
            ByName("重置白平衡").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(0f, changes[^1].Grade.Temperature);
            Assert.Equal(0f, changes[^1].Grade.Tint);
            Assert.Equal(1.5f, changes[^1].Grade.Exposure);

            // Switch to Curves tab: Curve editor immediately visible
            ById("color-tab-curves").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.True(view.GetVisualDescendants().OfType<ColorCurveEditor>().Single().IsEffectivelyVisible);
            Assert.False(Num("色温").IsEffectivelyVisible);

            // Pinned Histogram stays visible across all tabs once data is available
            var histogram = Assert.Single(view.GetVisualDescendants().OfType<PhotoHistogram>());
            Assert.False(histogram.Available);
            view.SetHistogramSource(bitmap);
            window.UpdateLayout();
            Assert.True(histogram.Available);
            Assert.True(histogram.IsEffectivelyVisible);
            Assert.Equal(SKColors.Coral.Red, histogram.Data!.MeanR);

            ById("color-tab-style").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.True(histogram.IsEffectivelyVisible);

            var rgba = new byte[16 * 16 * 4];
            for (var i = 0; i < rgba.Length; i += 4) { rgba[i] = 40; rgba[i + 1] = 120; rgba[i + 2] = 200; rgba[i + 3] = 255; }
            view.SetHistogramData(PhotoHistogramData.FromRgba(rgba));
            Assert.True(view.HasGpuHistogram);
            Assert.Equal(40, histogram.Data!.MeanR);
            Assert.Equal(120, histogram.Data!.MeanG);
            Assert.Equal(200, histogram.Data!.MeanB);
        }
        finally { window.Close(); }
    }

    private static Bitmap Picture(){using var pixels=new SKBitmap(240,160);pixels.Erase(SKColors.Coral);using var png=pixels.Encode(SKEncodedImageFormat.Png,100);return new Bitmap(new MemoryStream(png.ToArray()));}
}
