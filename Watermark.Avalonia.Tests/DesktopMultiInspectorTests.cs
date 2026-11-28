using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;
public sealed class DesktopMultiInspectorTests
{
    [AvaloniaTheory]
    [InlineData("default-310-740")][InlineData("default-340-820")][InlineData("default-420-1000")][InlineData("empty-310-600")][InlineData("empty-340-820")][InlineData("sky-340-820")]
    [InlineData("unavailable-340-820")][InlineData("busy-340-820")][InlineData("many-310-600")][InlineData("advanced-340-820")][InlineData("advanced-310-1000")][InlineData("scrolled-310-400")]
    public void MultiInspector_MatchesOriginalBrowserGeometry(string name)
    {
        using var json=JsonDocument.Parse(typeof(DesktopMultiInspectorTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopMultiInspectorBrowserBaseline.json")!);
        var sample=json.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name);var parts=name.Split('-');
        var view=new MultiFrameControls();view.Present(State(name));var window=new Window{Content=view,Width=int.Parse(parts[^2]),Height=int.Parse(parts[^1])};window.Show();window.UpdateLayout();
        try
        {
            if(name.StartsWith("advanced")||name.StartsWith("scrolled")){view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="高级设置").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.UpdateLayout();}
            if(name.StartsWith("scrolled")){view.GetVisualDescendants().OfType<ScrollViewer>().Single(c=>AutomationProperties.GetAutomationId(c)=="multi-scroll").ScrollToEnd();window.UpdateLayout();}
            IEnumerable<Control> Id(string id)=>view.GetVisualDescendants().OfType<Control>().Prepend(view).Where(c=>c.IsEffectivelyVisible&&AutomationProperties.GetAutomationId(c)==id);
            var measured=new Dictionary<string,object[]>();var failures=new List<string>();
            foreach(var(selector,id)in new[]{(".mac-mode-inspector","multi-inspector"),(".inspector-scroll","multi-scroll"),(".inspector-block","multi-block"),(".block-heading","multi-heading"),(".block-heading small","multi-kicker"),(".block-heading h3","multi-title"),(".count-pill","multi-count"),(".control-card","multi-hint-card"),(".hint-line","multi-hint"),(".multi-frame-workspace","multi-workspace"),(".capability-note","multi-capability"),(".capability-note strong","multi-capability-title"),(".capability-note span","multi-capability-message"),(".mode-grid","multi-modes"),(".mode-card","multi-mode-card"),(".mode-card strong","multi-mode-title"),(".mode-card span","multi-mode-detail"),(".stack-summary","multi-summary"),(".stack-summary > span","multi-summary-item"),(".frame-list","multi-frames"),(".frame-row","multi-frame-row"),(".frame-main strong","multi-frame-name"),(".role-toggle","multi-role-toggle"),(".role-toggle button","multi-role-button"),(".reference-button","multi-reference-button"),(".advanced","multi-advanced"),(".advanced summary","multi-advanced-toggle"),(".advanced-grid","multi-advanced-grid"),(".wm-select","multi-choice-field"),(".wm-select__label","multi-choice-label"),(".wm-select__trigger","multi-choice"),(".advanced-grid input[type=\"number\"]","multi-number"),(".advanced-grid .check","multi-check"),(".progress-panel","multi-progress"),(".m-progress-linear","multi-progress-bar"),(".multi-frame-workspace footer","multi-footer"),(".secondary-button","multi-preview"),(".primary-button","multi-apply")})
            {
                var actual=Id(id).Select(c=>new Rect(c.TranslatePoint(default,view)!.Value,c.Bounds.Size)).ToArray();measured[selector]=actual.Select(r=>(object)new{r.X,r.Y,r.Width,r.Height}).ToArray();var expected=sample.GetProperty("rects").GetProperty(selector).EnumerateArray().ToArray();
                if(actual.Length!=expected.Length){failures.Add($"{selector}: count {actual.Length}/{expected.Length}");continue;}
                for(var i=0;i<actual.Length;i++)foreach(var(axis,value)in new[]{("x",actual[i].X),("y",actual[i].Y),("width",actual[i].Width),("height",actual[i].Height)})if(!double.IsFinite(value)||Math.Abs(value-expected[i].GetProperty(axis).GetDouble())>.6)failures.Add($"{selector}[{i}].{axis}: {value:F4} / {expected[i].GetProperty(axis)}");
            }
            File.WriteAllText(Path.Combine(Root(),$"artifacts/test-results/native-multi-inspector-geometry-{name}.json"),JsonSerializer.Serialize(new{name,measured,failures}));Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));
        }
        finally{window.Close();}
    }
    internal static WMWorkspaceState State(string name)
    {
        var empty=name.StartsWith("empty");var sky=name.StartsWith("sky")||name.StartsWith("advanced-310");var many=name.StartsWith("many")||name.StartsWith("scrolled");
        var media=empty?Array.Empty<WMWorkspaceMedia>():Enumerable.Range(0,many?14:4).Select(i=>new WMWorkspaceMedia{Id=$"media-{i}",DisplayName=i==3?"长文件名-camera-photo-image-1234.jpg":$"camera-{i}.jpg",OriginalReference="never-read.jpg",Artifact=new WMImageArtifact{Id=$"media-{i}",FilePath="never-read.jpg"}}).ToArray();
        var mode=sky?WMStackMode.StaticSky:WMStackMode.StarTrail;var draft=new WMMultiFrameDraft(mode,media.ToDictionary(m=>m.Id,m=>(WMFrameRole?)(m.Id=="media-3"?WMFrameRole.Dark:WMFrameRole.Light)),sky,true,sky){Advanced=WMMultiFrameAdvancedDraft.CreateDefault(mode) with{ReferenceMediaId=empty?null:"media-1"}};
        return new WMWorkspaceState{Media=media,Message="正在处理合成帧",MultiFrameTool=new(draft,new(WMImagingFeature.StarTrail,true,true,!name.StartsWith("unavailable"),long.MaxValue,long.MaxValue,name.StartsWith("unavailable")?"此设备暂不支持星点配准":null),name.StartsWith("busy"))};
    }

    [AvaloniaFact]
    public void MultiInspector_HintKeepsQuotesWithTheirTextAndAllLinesVisibleDuringResize()
    {
        const string original = "可直接应用，或先用 1600px 代理预览；“应用合成”始终重新生成全分辨率 16-bit 母版。";
        var cases = new (int Width, int[] LineEnds)[]
        {
            (340, [28, 49]), (335, [26, 49]), (336, [28, 49]), (290, [22, 46, 49]),
            (260, [20, 37, 49]), (310, [25, 49]), (350, [29, 49]), (540, [49]), (340, [28, 49])
        };
        var view = new MultiFrameControls();
        view.Present(State("many"));
        var window = new Window { Content = view, Width = cases[0].Width, Height = 480 };
        window.Show();
        try
        {
            foreach (var (width, lineEnds) in cases)
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var hint = view.GetVisualDescendants().OfType<TextBlock>()
                    .Single(item => AutomationProperties.GetAutomationId(item) == "multi-hint");
                Assert.Equal(width - 63, hint.Bounds.Width, 3);
                Assert.Equal(original, hint.Text);
                Assert.Equal(12, hint.FontSize);
                Assert.Equal(17.4, hint.LineHeight);
                var lines = hint.TextLayout.TextLines;
                Assert.Equal(lineEnds.Length, lines.Count);
                var start = 0;
                for (var index = 0; index < lines.Count; index++)
                {
                    var text = string.Concat(lines[index].TextRuns.Select(run => run.Text.ToString())).TrimEnd('\n', '\r');
                    Assert.Equal(original[start..lineEnds[index]], text);
                    Assert.Equal(17.4, lines[index].Height, 3);
                    start = lineEnds[index];
                }
                Assert.Equal(lines.Count * hint.LineHeight, hint.Bounds.Height, 3);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MultiInspector_ProgressRunsOnlyWhileTheVisibleStackIsBusy()
    {
        var ready = State("default");
        var busy = ready with { MultiFrameTool = ready.MultiFrameTool with { IsBusy = true } };
        var view = new MultiFrameControls();
        var window = new Window { Content = view, Width = 340, Height = 480 };
        view.Present(ready);
        window.Show();
        try
        {
            var progress = Assert.Single(view.GetVisualDescendants().OfType<MultiFrameProgressBar>());
            Assert.False(progress.IsEffectivelyVisible);

            view.Present(busy);
            Tick();
            Assert.True(progress.IsEffectivelyVisible && progress.IsIndeterminate);
            Assert.Equal(6, progress.Bounds.Height);
            Assert.Equal(new CornerRadius(4), progress.CornerRadius);
            Assert.Equal(Color.Parse("#C0B4FC"), Assert.IsAssignableFrom<ISolidColorBrush>(progress.Background).Color);
            Assert.Equal(Color.Parse("#4318FF"), Assert.IsAssignableFrom<ISolidColorBrush>(progress.Foreground).Color);
            await Task.Delay(40);
            Tick();
            var position = progress.CyclePosition;
            Assert.InRange(position, double.Epsilon, 1);
            view.Present(busy with { Message = "正在写入母版" });
            Assert.Equal(position, progress.CyclePosition);

            view.IsVisible = false;
            Assert.False(progress.IsIndeterminate);
            view.Present(busy);
            await Task.Delay(40);
            Tick();
            Assert.Equal(0, progress.CyclePosition);
            view.IsVisible = true;
            Tick();
            Assert.True(progress.IsEffectivelyVisible && progress.IsIndeterminate);
            await Task.Delay(40);
            Tick();
            Assert.InRange(progress.CyclePosition, double.Epsilon, 1);

            view.Present(ready with { CanCancel = true });
            Tick();
            Assert.False(progress.IsEffectivelyVisible);
            Assert.False(progress.IsIndeterminate);
            Assert.Equal(0, progress.CyclePosition);
        }
        finally { window.Close(); }

        void Tick()
        {
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void MultiInspector_RawInputKeepsCurrentRowsAndRejectsStaleAndBusyCommands()
    {
        var state=State("default");var view=new MultiFrameControls();view.Present(state);var window=new Window{Content=view,Width=340,Height=820};window.Show();window.UpdateLayout();
        var changes=new List<WMMultiFrameDraft>();view.DraftChanged+=value=>{changes.Add(value);state=state with{MultiFrameTool=state.MultiFrameTool with{Draft=value}};view.Present(state);window.UpdateLayout();};
        Button Button(string name)=>view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name);
        void Click(Button button){var p=button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);}
        try
        {
            Assert.Empty(changes);var original=state.MultiFrameTool.Draft;
            var stale=Button("camera-0.jpg Dark");Click(stale);Assert.Equal(WMFrameRole.Dark,changes[^1].Roles["media-0"]);Assert.Equal(WMFrameRole.Light,original.Roles["media-0"]);
            var retained=Button("camera-1.jpg 参考");Click(retained);Assert.Null(changes[^1].Advanced!.ReferenceMediaId);Click(retained);Assert.Equal("media-1",changes[^1].Advanced!.ReferenceMediaId);
            var scroll=view.GetVisualDescendants().OfType<ScrollViewer>().Single(c=>AutomationProperties.GetAutomationId(c)=="multi-scroll");
            Click(Button("高级设置"));window.UpdateLayout();scroll.Offset=new Vector(0,100);window.UpdateLayout();var offset=scroll.Offset;
            view.Present(state with{Media=state.Media.Select(m=>m.Id=="media-1"?m with{DisplayName="renamed.jpg"}:m).ToArray()});window.UpdateLayout();Assert.Same(retained,Button("renamed.jpg 参考"));Assert.Equal(offset,scroll.Offset);
            state=state with{Media=state.Media.Where(m=>m.Id!="media-0").ToArray()};view.Present(state);var count=changes.Count;stale.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));Assert.Equal(count,changes.Count);
            state=state with{MultiFrameTool=state.MultiFrameTool with{IsBusy=true}};view.Present(state);Button("银河堆栈").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));Assert.Equal(count,changes.Count);
            Assert.False(Button("应用合成").IsEnabled);Assert.False(Button("预览合成").IsEnabled);
            var menus=view.ContextMenu!.Items.OfType<MenuItem>().ToArray();var cancelled=0;view.CancelRequested+=()=>cancelled++;menus.Single(m=>AutomationProperties.GetName(m)=="取消合成").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Equal(1,cancelled);
            view.IsVisible=false;menus.Single(m=>AutomationProperties.GetName(m)=="取消合成").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Equal(1,cancelled);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void MultiInspector_RoleButtonsShareTheFrameClipAndKeepCenteredLabelsDuringInput()
    {
        var state = State("many");
        var view = new MultiFrameControls();
        var window = new Window { Content = view, Width = 340, Height = 480 };
        var changes = new List<WMMultiFrameDraft>();
        view.DraftChanged += value =>
        {
            changes.Add(value);
            state = state with { MultiFrameTool = state.MultiFrameTool with { Draft = value } };
            view.Present(state);
        };
        view.Present(state);
        window.Show();
        try
        {
            Update();
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => AutomationProperties.GetAutomationId(s) == "multi-scroll");
            scroll.Offset = new Vector(0, 300);
            Update();
            var light = Button("camera-0.jpg Light");
            var dark = Button("camera-0.jpg Dark");
            var reference = Button("camera-0.jpg 参考");
            var segments = Assert.IsType<StackPanel>(light.GetVisualParent());
            Assert.Same(segments, dark.GetVisualParent());
            var clip = Assert.IsType<RectangleGeometry>(segments.Clip);
            Assert.Equal(6, clip.RadiusX);
            Assert.Equal(6, clip.RadiusY);
            Assert.Equal(new Rect(segments.Bounds.Size), clip.Rect);
            Assert.Equal(default(CornerRadius), light.CornerRadius);
            Assert.Equal(default(CornerRadius), dark.CornerRadius);
            Assert.Equal(new CornerRadius(7), reference.CornerRadius);
            Assert.Equal(light.Bounds.Right, dark.Bounds.Left, 6);

            foreach (var button in new[] { light, dark, reference })
            {
                var label = Assert.IsType<NativeCssTextBlock>(button.Content);
                Assert.Equal(14.5, label.Bounds.Height);
                var offset = label.TranslatePoint(default, button)!.Value;
                Assert.Equal(5, offset.Y, 6);
                Assert.Equal(button.Bounds.Width, 2 * offset.X + label.Bounds.Width, 6);
            }

            light.Focus(NavigationMethod.Tab);
            Update();
            Assert.True(Outline(light).IsVisible);
            Key(PhysicalKey.Tab);
            Assert.True(dark.IsFocused && Outline(dark).IsVisible);
            Assert.False(Outline(light).IsVisible);
            Assert.Empty(changes);
            Key(PhysicalKey.Space);
            Assert.Equal(WMFrameRole.Dark, Assert.Single(changes).Roles["media-0"]);
            Key(PhysicalKey.Tab);
            Assert.True(reference.IsFocused && Outline(reference).IsVisible);
            Key(PhysicalKey.Space);
            Assert.Equal("media-0", changes[^1].Advanced!.ReferenceMediaId);

            var point = light.TranslatePoint(new Point(light.Bounds.Width / 2, light.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            Update();
            Assert.Equal(1, light.Opacity);
            Assert.Equal(2, changes.Count);
            window.MouseUp(point, MouseButton.Left);
            Update();
            Assert.Equal(3, changes.Count);
            Assert.Equal(WMFrameRole.Light, changes[^1].Roles["media-0"]);
            Assert.Equal(300, scroll.Offset.Y);
        }
        finally { window.Close(); }

        Button Button(string name) => view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
        static DesktopAccountFocusOutline Outline(Button button) => button.GetVisualDescendants().OfType<DesktopAccountFocusOutline>().Single();
        void Key(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Update();
        }
        void Update()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void MultiInspector_AdvancedValuesAndConfigurationCommandsRemainExplicit()
    {
        var state=State("sky") with{TransientEditMode=WMWorkspaceMode.MultiFrame};var view=new MultiFrameControls();view.Present(state);var window=new Window{Content=view,Width=340,Height=820};window.Show();window.UpdateLayout();
        var changes=new List<WMMultiFrameDraft>();view.DraftChanged+=changes.Add;
        var saved=0;var discarded=0;var exported=0;view.SaveRequested+=()=>saved++;view.DiscardRequested+=()=>discarded++;view.ExportRequested+=()=>exported++;
        try
        {
            var toggle=view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="高级设置");toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.UpdateLayout();
            var number=view.GetVisualDescendants().OfType<NumericUpDown>().Single(n=>AutomationProperties.GetName(n)=="Sigma Low");number.Value=2.4m;Assert.Equal(2.4,changes[^1].Advanced!.SigmaLow);
            var reduction=view.GetVisualDescendants().OfType<ComboBox>().Single(c=>AutomationProperties.GetName(c)=="多帧合成算法");Assert.True(reduction.IsEffectivelyEnabled);reduction.SelectedIndex=(int)WMReductionMode.Lighten;Assert.Equal(WMReductionMode.Lighten,changes[^1].Advanced!.Reduction);Assert.False(changes[^1].Advanced!.AutomaticReduction);
            var repair=view.GetVisualDescendants().OfType<CheckBox>().Single(c=>AutomationProperties.GetName(c)=="坏点修复");repair.IsChecked=false;Assert.False(changes[^1].RepairHotPixels);
            Assert.Equal((0,0,0),(saved,discarded,exported));
            foreach(var label in new[]{"保存素材角色与参数","取消未保存配置","导出成片"})view.ContextMenu!.Items.OfType<MenuItem>().Single(m=>AutomationProperties.GetName(m)==label).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal((1,1,1),(saved,discarded,exported));
            view.Present(state);Assert.Equal(3,changes.Count); // State refresh must not emit another transaction.
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void MultiInspector_AdvancedChecksUseTheFullRowAndFocusTheMark()
    {
        var state = State("many");
        var view = new MultiFrameControls();
        var window = new Window { Content = view, Width = 340, Height = 480 };
        var changes = new List<WMMultiFrameDraft>();
        view.DraftChanged += value =>
        {
            changes.Add(value);
            state = state with { MultiFrameTool = state.MultiFrameTool with { Draft = value } };
            view.Present(state);
        };
        view.Present(state);
        window.Show();
        try
        {
            Update();
            view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "高级设置")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Update();
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(s => AutomationProperties.GetAutomationId(s) == "multi-scroll");
            scroll.Offset = new Vector(0, 760);
            Update();
            var checks = view.GetVisualDescendants().OfType<CheckBox>().ToArray();
            var normalize = checks[0];
            var repair = checks[1];
            var outline = Outline(normalize);
            var mark = normalize.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Box");
            var label = Assert.IsType<NativeCssTextBlock>(normalize.Content);
            Assert.Equal(new Size(13, 13), mark.Bounds.Size);
            Assert.Equal(2.5, mark.TranslatePoint(default, normalize)!.Value.Y);
            Assert.Equal(new Point(18, 0), label.TranslatePoint(default, normalize)!.Value);
            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(TextRenderingMode.Antialias, RenderOptions.GetTextRenderingMode(label));
                var frameName = view.GetVisualDescendants().OfType<TextBlock>()
                    .First(text => AutomationProperties.GetAutomationId(text) == "multi-frame-name");
                Assert.Equal(TextRenderingMode.SubpixelAntialias, RenderOptions.GetTextRenderingMode(frameName));
            }

            var iterations = view.GetVisualDescendants().OfType<NumericUpDown>().Last()
                .GetVisualDescendants().OfType<TextBox>().Single();
            iterations.Focus(NavigationMethod.Tab);
            Key(PhysicalKey.Tab);
            Assert.True(normalize.IsFocused);
            Assert.True(outline.IsVisible);
            Assert.Null(normalize.FocusAdorner);
            Assert.Empty(changes);
            Key(PhysicalKey.Space);
            Assert.True(Assert.Single(changes).NormalizeExposure);
            Key(PhysicalKey.Tab);
            Assert.False(outline.IsVisible);
            Assert.True(repair.IsFocused && Outline(repair).IsVisible);
            Key(PhysicalKey.Space);
            Assert.False(changes[^1].RepairHotPixels);

            var point = normalize.TranslatePoint(new Point(normalize.Bounds.Width - 4, normalize.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            Update();
            Assert.Equal(Color.Parse("#0061F6"), Assert.IsAssignableFrom<ISolidColorBrush>(mark.Background).Color);
            window.MouseDown(point, MouseButton.Left);
            Update();
            Assert.Equal(Color.Parse("#67A3FF"), Assert.IsAssignableFrom<ISolidColorBrush>(mark.Background).Color);
            Assert.Null(window.FocusManager!.GetFocusedElement());
            Assert.Equal(2, changes.Count);
            window.MouseUp(point, MouseButton.Left);
            Update();
            Assert.True(normalize.IsFocused);
            Assert.False(outline.IsVisible);
            Assert.Equal(3, changes.Count);
            Assert.False(changes[^1].NormalizeExposure);
            Assert.Equal(Color.Parse("#4F4F4F"), Assert.IsAssignableFrom<ISolidColorBrush>(mark.BorderBrush).Color);

            window.MouseDown(point, MouseButton.Left);
            Update();
            Assert.Null(window.FocusManager.GetFocusedElement());
            Assert.True(normalize.IsPressed);
            var outside = point - new Vector(0, 24);
            window.MouseMove(outside);
            window.MouseUp(outside, MouseButton.Left);
            Update();
            Assert.Null(window.FocusManager.GetFocusedElement());
            Assert.False(normalize.IsPressed);
            Assert.Equal(3, changes.Count);

            var markPoint = mark.TranslatePoint(new Point(6.5, 6.5), window)!.Value;
            window.MouseDown(markPoint, MouseButton.Left);
            Update();
            Assert.True(normalize.IsFocused);
            Assert.False(outline.IsVisible);
            Assert.Equal(3, changes.Count);
            window.MouseUp(markPoint, MouseButton.Left);
            Update();
            Assert.Equal(4, changes.Count);
            Assert.True(changes[^1].NormalizeExposure);

            var textPoint = label.TranslatePoint(new Point(label.Bounds.Width / 2, label.Bounds.Height / 2), window)!.Value;
            window.MouseDown(textPoint, MouseButton.Left);
            Update();
            Assert.Null(window.FocusManager.GetFocusedElement());
            Assert.Equal(4, changes.Count);
            window.MouseUp(textPoint, MouseButton.Left);
            Update();
            Assert.True(normalize.IsFocused);
            Assert.Equal(5, changes.Count);
            Assert.False(changes[^1].NormalizeExposure);
            Key(PhysicalKey.Enter);
            Assert.True(normalize.IsFocused);
            Assert.True(outline.IsVisible);
            Assert.Equal(5, changes.Count);
            window.MouseDown(markPoint, MouseButton.Left);
            Update();
            Assert.True(normalize.IsFocused && outline.IsVisible);
            window.MouseUp(markPoint, MouseButton.Left);
            Update();
            Assert.True(normalize.IsFocused && outline.IsVisible);
            Assert.Equal(6, changes.Count);
            Assert.True(changes[^1].NormalizeExposure);
            Key(PhysicalKey.Tab);
            Assert.False(outline.IsVisible);
            Assert.True(repair.IsFocused && Outline(repair).IsVisible);
        }
        finally { window.Close(); }

        static DesktopAccountFocusOutline Outline(CheckBox check) => check.GetVisualDescendants().OfType<DesktopAccountFocusOutline>().Single();
        void Key(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Update();
        }
        void Update()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void MultiInspector_ScrollbarReservesWholeDevicePixelsAtFractionalDpi()
    {
        var state = State("many") with { Mode = WMWorkspaceMode.MultiFrame };
        var view = new MultiFrameControls();
        view.Present(state);
        var window = new Window { Content = view, Width = 340, Height = 480 };
        window.Show();
        try
        {
            UpdateLayout();
            var pane = view.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(scroll => AutomationProperties.GetAutomationId(scroll) == "multi-scroll");
            var frameList = view.GetVisualDescendants().OfType<Border>()
                .Single(border => AutomationProperties.GetAutomationId(border) == "multi-frames");
            var frames = frameList.GetVisualDescendants().OfType<ScrollViewer>().Single();
            var preview = view.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetAutomationId(button) == "multi-preview");
            var bar = VerticalBar(pane);
            var frameBar = VerticalBar(frames);
            var thumb = frameBar.GetVisualDescendants().OfType<Thumb>().Single();
            var startingX = preview.TranslatePoint(default, view)!.Value.X;
            var platform = window.PlatformImpl!;
            var notifyDpiChange = Assert.IsType<Action<double>>(
                platform.GetType().GetProperty(nameof(TopLevel.ScalingChanged))?.GetValue(platform));
            pane.Offset = new Vector(0, 150);
            frames.Offset = new Vector(0, 40);
            UpdateLayout();

            foreach (var (scale, widthInPixels, frameWidthInPixels, borderInPixels) in new[]
                     { (1.25, 13, 13, 1), (1.75, 18, 19, 1), (2.0, 20, 22, 2), (1.5, 15, 16, 1), (1.0, 10, 11, 1) })
            {
                notifyDpiChange(scale);
                UpdateLayout();
                Assert.Equal(scale, window.RenderScaling);
                Assert.Equal(widthInPixels, bar.Bounds.Width * scale, 6);
                Assert.Equal(startingX + 10 - widthInPixels / scale, preview.TranslatePoint(default, view)!.Value.X, 6);
                Assert.Equal(150, pane.Offset.Y);
                Assert.Equal(40, frames.Offset.Y);
                Assert.Equal(frameWidthInPixels, frameBar.Bounds.Width * scale, 6);
                Assert.Equal(frameWidthInPixels, thumb.Bounds.Width * scale, 6);
                Assert.Equal(borderInPixels, frameList.BorderThickness.Left * scale, 6);
                CheckFrameRows(borderInPixels / scale, state.Media.Count);
            }

            notifyDpiChange(1.25);
            view.Present(state with { Media = state.Media.Take(4).ToArray() });
            UpdateLayout();
            Assert.False(frameBar.IsEffectivelyVisible);
            CheckFrameRows(.8, 4);
            view.Present(state);
            UpdateLayout();
            Assert.True(frameBar.IsEffectivelyVisible);
            CheckFrameRows(.8, state.Media.Count);
            window.Height = 1100;
            UpdateLayout();
            Assert.False(bar.IsEffectivelyVisible);
            Assert.Equal(0, pane.Offset.Y);
            Assert.Equal(startingX + 10, preview.TranslatePoint(default, view)!.Value.X, 6);

            void CheckFrameRows(double border, int count)
            {
                var rows = frames.GetVisualDescendants().OfType<Border>()
                    .Where(row => AutomationProperties.GetAutomationId(row) == "multi-frame-row").ToArray();
                Assert.Equal(count, rows.Length);
                Assert.Equal(37 + 3 * border, rows[0].Bounds.Height, 6);
                Assert.Equal(37 + 2 * border, rows[^1].Bounds.Height, 6);
                var role = rows[^1].GetVisualDescendants().OfType<Border>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == "multi-role-toggle");
                var reference = rows[^1].GetVisualDescendants().OfType<Button>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == "multi-reference-button");
                Assert.Equal(25 + 2 * border, role.Bounds.Height, 6);
                Assert.Equal(25, reference.Bounds.Height, 6);
                Assert.Equal(role.TranslatePoint(new Point(0, role.Bounds.Height / 2), rows[^1])!.Value.Y,
                    reference.TranslatePoint(new Point(0, reference.Bounds.Height / 2), rows[^1])!.Value.Y, 6);
            }
        }
        finally { window.Close(); }

        static ScrollBar VerticalBar(ScrollViewer scroll) => scroll.GetVisualDescendants().OfType<ScrollBar>()
            .Single(bar => bar.TemplatedParent == scroll && bar.Orientation == global::Avalonia.Layout.Orientation.Vertical);

        void UpdateLayout()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void MultiInspector_FooterPaintsGlyphsAtTheFractionalBrowserInset()
    {
        var view = new MultiFrameControls();
        view.Present(State("many") with { Mode = WMWorkspaceMode.MultiFrame });
        var window = new Window { Content = view, Width = 340, Height = 480 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var buttons = view.GetVisualDescendants().OfType<Button>()
                .Where(button => AutomationProperties.GetAutomationId(button) is "multi-preview" or "multi-apply").ToArray();
            Assert.Equal(2, buttons.Length);
            foreach (var button in buttons)
            {
                var label = Assert.IsType<NativeCssTextBlock>(button.Content);
                var recording = new DrawingGroup();
                using (var context = recording.Open())
                    label.Render(context);

                var run = Assert.IsType<DrawingGroup>(Assert.Single(recording.Children));
                Assert.IsType<GlyphRunDrawing>(Assert.Single(run.Children));
                Assert.Equal(1.25, run.Transform!.Value.M31, 6);
                Assert.Equal(57.25, label.Bounds.Width, 6);
                Assert.Equal(89.25, button.Bounds.Width, 6);
                Assert.Equal(16, label.TranslatePoint(default, button)!.Value.X, 6);
                Assert.Equal(18, label.TranslatePoint(new Point(0, label.Bounds.Height / 2), button)!.Value.Y, 6);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void MultiInspector_FooterRetainsKeyboardFocusAndReleasesPointerFocusOnlyOnClick()
    {
        var state = State("many") with { Mode = WMWorkspaceMode.MultiFrame };
        var view = new MultiFrameControls();
        var window = new Window { Content = view, Width = 340, Height = 480 };
        var previews = 0;
        var applies = 0;
        view.PreviewRequested += () => previews++;
        view.ApplyRequested += () => applies++;
        view.Present(state);
        window.Show();
        try
        {
            Update();
            var preview = Find("multi-preview");
            var apply = Find("multi-apply");
            var previewTint = Part(preview, "PART_InteractionTint");
            var applyTint = Part(apply, "PART_InteractionTint");
            var surface = Part(apply, "PART_WorkspaceButtonFrame");
            previewTint.Transitions = null;
            applyTint.Transitions = null;
            surface.Transitions = null;
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(s => AutomationProperties.GetAutomationId(s) == "multi-scroll");
            Find("multi-advanced-toggle").Focus(NavigationMethod.Tab);
            scroll.ScrollToEnd();
            Update();

            Key(PhysicalKey.Tab);
            Assert.True(preview.IsFocused);
            Assert.Equal(.12, previewTint.Opacity);
            Key(PhysicalKey.Space);
            Assert.True(preview.IsFocused);
            Assert.Equal(1, previews);
            Key(PhysicalKey.Tab);
            Assert.True(apply.IsFocused);
            Assert.Equal(.12, applyTint.Opacity);
            Key(PhysicalKey.Enter);
            Assert.True(apply.IsFocused);
            Assert.Equal(1, applies);

            var point = Edge(apply);
            window.MouseMove(point);
            Update();
            Assert.Equal(.04, applyTint.Opacity);
            window.MouseDown(point, MouseButton.Left);
            Update();
            Assert.True(apply.IsPressed);
            Assert.Equal(1, apply.Opacity);
            Assert.Equal(5, surface.BoxShadow[0].OffsetY);
            Assert.Equal(1, applies);
            window.MouseUp(point, MouseButton.Left);
            Update();
            Assert.False(apply.IsFocused);
            Assert.Equal(2, applies);
            Assert.Equal(3, surface.BoxShadow[0].OffsetY);

            var previewPoint = Edge(preview);
            var outside = new Point(previewPoint.X, previewPoint.Y - 55);
            window.MouseDown(previewPoint, MouseButton.Left);
            window.MouseMove(outside);
            window.MouseUp(outside, MouseButton.Left);
            Update();
            Assert.True(preview.IsFocused);
            Assert.Equal(1, previews);

            view.Present(state with { MultiFrameTool = state.MultiFrameTool with { IsBusy = true } });
            Update();
            Assert.False(preview.IsEffectivelyEnabled || apply.IsEffectivelyEnabled);
            Assert.Equal(.38, preview.Opacity);
            Assert.Equal(.38, apply.Opacity);
            Assert.True(RenderOptions.GetRequiresFullOpacityHandling(apply) is true);
            Assert.Equal(default, surface.BoxShadow);
            Key(PhysicalKey.Space);
            Key(PhysicalKey.Enter);
            window.MouseDown(Edge(apply), MouseButton.Left);
            window.MouseUp(Edge(apply), MouseButton.Left);
            Update();
            Assert.Equal((1, 2), (previews, applies));
        }
        finally { window.Close(); }

        Button Find(string id) => view.GetVisualDescendants().OfType<Button>()
            .Single(b => AutomationProperties.GetAutomationId(b) == id);
        static Border Part(Button button, string name) => button.GetVisualDescendants().OfType<Border>()
            .Single(b => b.Name == name);
        Point Edge(Button button) => button.TranslatePoint(
            new Point(button.Bounds.Width - 7, button.Bounds.Height / 2), window)!.Value;
        void Key(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Update();
        }
        void Update()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void MultiInspector_ModeCardsKeepTheirPointerAndKeyboardStatesWhenDraftChanges()
    {
        var state = State("default") with { Mode = WMWorkspaceMode.MultiFrame };
        var originalRoles = state.MultiFrameTool.Draft.Roles;
        var view = new MultiFrameControls();
        var window = new Window { Content = view, Width = 340, Height = 480 };
        var changes = new List<WMMultiFrameDraft>();
        view.DraftChanged += value =>
        {
            changes.Add(value);
            state = state with { MultiFrameTool = state.MultiFrameTool with { Draft = value } };
            view.Present(state);
        };
        view.Present(state);
        window.Show();
        try
        {
            Update();
            var cards = view.GetVisualDescendants().OfType<Button>()
                .Where(b => AutomationProperties.GetAutomationId(b) == "multi-mode-card").ToArray();
            var (star, galaxy) = (cards[0], cards[1]);
            var starOutline = Outline(star);
            Assert.Equal(true, star.Tag);
            Assert.Equal(Color.Parse("#EDF5FF"), Ink(star.Background));
            Assert.Equal(Color.Parse("#FFFFFF"), Ink(galaxy.Background));
            var unselectedSurface = galaxy.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ModeSurface");
            Assert.Equal(BackgroundSizing.OuterBorderEdge, unselectedSurface.BackgroundSizing);
            var starDetail = Assert.IsType<StackPanel>(star.Content).Children.OfType<TextBlock>().Last();
            Assert.Equal(Color.Parse("#7B8492"), Ink(starDetail.Foreground));
            Assert.False(starOutline.IsVisible);

            star.Focus(NavigationMethod.Tab);
            Update();
            Assert.True(starOutline.IsVisible);
            Assert.Empty(changes);
            Key(PhysicalKey.Space);
            Assert.True(starOutline.IsVisible);
            Assert.Null(Assert.Single(changes).Advanced!.ReferenceMediaId);
            Key(PhysicalKey.Tab);
            Assert.False(starOutline.IsVisible);
            Assert.True(galaxy.IsFocused && Outline(galaxy).IsVisible);
            Key(PhysicalKey.Enter);
            Assert.Equal(2, changes.Count);
            Assert.Equal(WMStackMode.StaticSky, changes[^1].Mode);
            Assert.Equal(WMMultiFrameAdvancedDraft.CreateDefault(WMStackMode.StaticSky), changes[^1].Advanced);
            Assert.Equal(Color.Parse("#EDF5FF"), Ink(galaxy.Background));

            var point = star.TranslatePoint(new Point(star.Bounds.Width - 8, star.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            Update();
            Assert.Equal(Color.Parse("#F8FBFF"), Ink(star.Background));
            window.MouseDown(point, MouseButton.Left);
            Update();
            Assert.Equal(1, star.Opacity);
            Assert.Equal(2, changes.Count);
            window.MouseUp(point, MouseButton.Left);
            Update();
            Assert.Equal(3, changes.Count);
            Assert.Equal(WMMultiFrameAdvancedDraft.CreateDefault(WMStackMode.StarTrail), changes[^1].Advanced);
            Assert.Equal(originalRoles.OrderBy(p => p.Key), changes[^1].Roles.OrderBy(p => p.Key));
            Assert.Equal(true, star.Tag);
            Assert.Equal(Color.Parse("#F8FBFF"), Ink(star.Background));
            Assert.Equal(Color.Parse("#9FC3F5"), Ink(star.BorderBrush));
            Assert.False(starOutline.IsVisible);

            window.MouseMove(new Point(16, 22));
            Update();
            Assert.Equal(Color.Parse("#EDF5FF"), Ink(star.Background));
            Assert.Equal(Color.Parse("#2F81FF"), Ink(star.BorderBrush));
            view.Present(state with { MultiFrameTool = state.MultiFrameTool with { IsBusy = true } });
            Update();
            Assert.Equal(.72, star.Opacity);
            Assert.Equal(Color.Parse("#A3AAB5"), Ink(starDetail.Foreground));
        }
        finally { window.Close(); }

        static DesktopAccountFocusOutline Outline(Button button) =>
            button.GetVisualDescendants().OfType<DesktopAccountFocusOutline>().Single();
        static Color Ink(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
        void Key(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Update();
        }
        void Update()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void MultiInspector_DisclosureKeepsVisiblePositionAndResetsWhenInspectorLeaves()
    {
        var state = State("many") with { Mode = WMWorkspaceMode.MultiFrame };
        var view = new MultiFrameControls();
        var window = new Window { Content = view, Width = 340, Height = 480 };
        var changes = new List<WMMultiFrameDraft>();
        view.DraftChanged += changes.Add;
        view.Present(state);
        window.Show();
        try
        {
            Update();
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(s => AutomationProperties.GetAutomationId(s) == "multi-scroll");
            var toggle = Find<Button>("multi-advanced-toggle");
            var grid = Find<Border>("multi-advanced-grid");
            var alignment = grid.GetVisualDescendants().OfType<NativeSelect>().First();
            var marker = toggle.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>()
                .Single(p => p.Name == "DisclosureMarker");
            var closedMarker = marker.Data;
            var outline = toggle.GetVisualDescendants().OfType<DesktopAccountFocusOutline>().Single();
            toggle.Focus(NavigationMethod.Tab);
            scroll.ScrollToEnd();
            Update();
            var position = scroll.Offset;
            Assert.True(outline.IsVisible);
            Assert.False(grid.IsVisible);

            Key(PhysicalKey.Space);
            Assert.True(toggle.IsFocused && grid.IsVisible && outline.IsVisible);
            Assert.NotSame(closedMarker, marker.Data);
            Assert.Equal(position, scroll.Offset);
            Key(PhysicalKey.Tab);
            Assert.True(alignment.IsKeyboardFocusWithin);
            Assert.Equal(position, scroll.Offset);
            Key(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(toggle.IsFocused);
            Key(PhysicalKey.Enter);
            Assert.False(grid.IsVisible);
            Assert.Same(closedMarker, marker.Data);
            Assert.Equal(position, scroll.Offset);
            Key(PhysicalKey.Tab);
            Assert.True(Find<Button>("multi-preview").IsFocused);

            var point = toggle.TranslatePoint(new Point(toggle.Bounds.Width - 3, toggle.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            Update();
            Assert.False(grid.IsVisible);
            Assert.Equal(1, toggle.Opacity);
            window.MouseUp(point, MouseButton.Left);
            Update();
            Assert.True(grid.IsVisible && toggle.IsFocused);
            Assert.False(outline.IsVisible);
            alignment.IsDropDownOpen = true;
            Update();
            Assert.True(alignment.IsDropDownOpen);
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Update();
            Assert.False(alignment.IsDropDownOpen || grid.IsVisible);

            view.Present(state with { MultiFrameTool = state.MultiFrameTool with { IsBusy = true } });
            Update();
            Assert.True(toggle.IsEffectivelyEnabled);
            toggle.Focus(NavigationMethod.Tab);
            Key(PhysicalKey.Space);
            Assert.True(grid.IsVisible);
            Assert.False(alignment.IsEffectivelyEnabled);
            view.IsVisible = false;
            view.IsVisible = true;
            Update();
            Assert.False(grid.IsVisible);
            Assert.Equal(default(Vector), scroll.Offset);
            Assert.Empty(changes);
        }
        finally { window.Close(); }

        T Find<T>(string id) where T : Control => view.GetVisualDescendants().OfType<T>()
            .Single(c => AutomationProperties.GetAutomationId(c) == id);
        void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
            Update();
        }
        void Update()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void MultiInspector_NumberEditingDefersTextAndWheelChangesAndClampsOnBlur()
    {
        var state = State("many") with { Mode = WMWorkspaceMode.MultiFrame };
        var view = new MultiFrameControls();
        var window = new Window { Content = view, Width = 340, Height = 480 };
        var changes = new List<WMMultiFrameDraft>();
        view.DraftChanged += value =>
        {
            changes.Add(value);
            state = state with { MultiFrameTool = state.MultiFrameTool with { Draft = value }, HasTransientEdits = true };
            view.Present(state);
        };
        view.Present(state);
        window.Show();
        try
        {
            Update();
            view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "高级设置")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Update();
            var fields = view.GetVisualDescendants().OfType<NumericUpDown>().ToArray();
            var low = TextBox(fields[0]);
            var high = TextBox(fields[1]);
            var iterations = TextBox(fields[2]);

            low.Focus(NavigationMethod.Tab);
            Update();
            var outline = fields[0].GetVisualParent()!.GetVisualDescendants().OfType<DesktopAccountFocusOutline>().Single();
            Assert.True(outline.IsVisible);
            Assert.Equal(low.SelectionStart, low.SelectionEnd);
            Key(PhysicalKey.ArrowUp);
            Assert.Equal(3.1, Assert.Single(changes).Advanced!.SigmaLow);
            Replace(low, "2.4");
            Assert.Equal("2.4", low.Text);
            Assert.Equal(3.1m, fields[0].Value);
            Key(PhysicalKey.Enter);
            Assert.Single(changes);
            view.Present(state with { Message = "状态刷新" });
            Assert.Equal("2.4", low.Text);
            Key(PhysicalKey.Tab);
            Assert.True(high.IsFocused);
            Assert.False(outline.IsVisible);
            Assert.Equal(2.4, changes[^1].Advanced!.SigmaLow);

            Replace(high, "9.2");
            Assert.Equal("9.2", high.Text);
            Assert.Equal(2, changes.Count);
            Key(PhysicalKey.Tab);
            Assert.True(iterations.IsFocused);
            Assert.Equal("8", high.Text);
            Assert.Equal(8, changes[^1].Advanced!.SigmaHigh);
            Replace(iterations, "2.5");
            Key(PhysicalKey.Tab);
            Assert.Equal("2.5", iterations.Text);
            Assert.Equal(2m, fields[2].Value);
            Assert.Equal(3, changes.Count);

            low.Focus(NavigationMethod.Tab);
            Update();
            Replace(low, "2.37");
            Key(PhysicalKey.ArrowUp);
            Assert.Equal("2.4", low.Text);
            Assert.Equal(3, changes.Count);
            var point = low.TranslatePoint(new Point(25, 10), window)!.Value;
            window.MouseWheel(point, new Vector(0, 1));
            Update();
            Assert.Equal("2.5", low.Text);
            Assert.Equal(3, changes.Count);
            Key(PhysicalKey.Tab);
            Assert.Equal(2.5, changes[^1].Advanced!.SigmaLow);
            Assert.Equal(4, changes.Count);

            view.Present(state with { SessionGeneration = 1 });
            Assert.Equal("2", iterations.Text);
            Assert.Equal(4, changes.Count);
        }
        finally { window.Close(); }

        static TextBox TextBox(NumericUpDown field) => field.GetVisualDescendants().OfType<TextBox>().Single();
        void Replace(TextBox field, string text)
        {
            field.SelectAll();
            window.KeyTextInput(text);
            Update();
        }
        void Key(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Update();
        }
        void Update()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaTheory]
    [InlineData(340, 480)]
    [InlineData(310, 400)]
    public void MultiInspector_AdvancedOptionsFollowTheTriggerAndReceiveKeyboardFocus(int width, int height)
    {
        var state = State("many") with { TransientEditMode = WMWorkspaceMode.MultiFrame };
        var view = new MultiFrameControls();
        var window = new Window { Content = view, Width = width, Height = height };
        var changes = new List<WMMultiFrameDraft>();
        view.DraftChanged += value =>
        {
            changes.Add(value);
            state = state with { MultiFrameTool = state.MultiFrameTool with { Draft = value } };
            view.Present(state);
        };
        view.Present(state);
        window.Show();
        try
        {
            view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "高级设置")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            var choices = view.GetVisualDescendants().OfType<NativeSelect>().ToArray();
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => AutomationProperties.GetAutomationId(s) == "multi-scroll");
            var alignment = Trigger(choices[0]);
            var reduction = Trigger(choices[1]);
            var sigma = view.GetVisualDescendants().OfType<NumericUpDown>().First().GetVisualDescendants().OfType<TextBox>().Single();
            scroll.Offset = new Vector(0, reduction.TranslatePoint(default, window)!.Value.Y - (height - 138));
            Pump();
            alignment.Focus(NavigationMethod.Tab);
            Key(PhysicalKey.Space);
            Key(PhysicalKey.Tab);
            Assert.True(Option(choices[0], "不对齐").IsFocused);
            Key(PhysicalKey.Tab);
            Assert.True(Option(choices[0], "星点配准").IsFocused);
            Key(PhysicalKey.Tab);
            Assert.True(reduction.IsFocused);
            Key(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(Option(choices[0], "星点配准").IsFocused);
            Key(PhysicalKey.Escape);
            Assert.False(choices[0].IsDropDownOpen);
            Assert.Empty(changes);

            Key(PhysicalKey.Tab);
            Key(PhysicalKey.Space);
            var popup = choices[1].GetVisualDescendants().OfType<Popup>().Single();
            var surface = Assert.IsType<Border>(popup.Child);
            var optionScroll = surface.GetVisualDescendants().OfType<ScrollViewer>().Single();
            Assert.Equal(5, surface.TranslatePoint(default, window)!.Value.Y - reduction.TranslatePoint(default, window)!.Value.Y - reduction.Bounds.Height, 3);
            Assert.Equal(146, surface.Bounds.Height, 3);
            Assert.IsType<RectangleGeometry>(surface.Clip);
            var beforeScrolling = scroll.Offset.Y;
            foreach (var name in new[] { "最大值 Maximum", "变亮 Lighten", "Winsorized Mean", "Sigma-Clipped Mean" })
            {
                Key(PhysicalKey.Tab);
                Assert.True(Option(choices[1], name).IsFocused, name);
                Assert.Equal(0, optionScroll.Offset.X);
            }
            Assert.True(scroll.Offset.Y > beforeScrolling);
            optionScroll.Offset = new Vector(6, 0);
            Pump();
            Key(PhysicalKey.Tab);
            Assert.True(sigma.IsFocused);
            Key(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(Option(choices[1], "Sigma-Clipped Mean").IsFocused);
            Assert.Equal(6, optionScroll.Offset.X);
            Key(PhysicalKey.Escape);
            Assert.True(reduction.IsFocused);
            Assert.Empty(changes);

            Key(PhysicalKey.Space);
            Assert.Equal(0, optionScroll.Offset.X);
            Key(PhysicalKey.Tab);
            Key(PhysicalKey.Space);
            Assert.False(choices[1].IsDropDownOpen);
            Assert.False(Assert.Single(changes).Advanced!.AutomaticReduction);
            Key(PhysicalKey.Space);
            Key(PhysicalKey.Tab);
            Key(PhysicalKey.Tab);
            Key(PhysicalKey.Enter);
            Assert.False(choices[1].IsDropDownOpen);
            Assert.Equal(2, changes.Count);
            Assert.Equal(WMReductionMode.Lighten, changes[^1].Advanced!.Reduction);
            Assert.Equal("media-1", changes[^1].Advanced!.ReferenceMediaId);

            Key(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(alignment.IsFocused);
            Key(PhysicalKey.Space);
            Key(PhysicalKey.Tab);
            Key(PhysicalKey.Tab);
            Key(PhysicalKey.Space);
            Assert.False(choices[0].IsDropDownOpen);
            Assert.Equal(3, changes.Count);
            Assert.Equal(WMAlignmentMode.Stars, changes[^1].Advanced!.Alignment);
            Assert.Equal(WMReductionMode.Lighten, changes[^1].Advanced!.Reduction);
        }
        finally { window.Close(); }

        static Button Trigger(NativeSelect choice) => choice.GetVisualDescendants().OfType<Button>()
            .Single(b => AutomationProperties.GetAutomationId(b) == "native-select-trigger");
        static Button Option(NativeSelect choice, string name) => choice.GetVisualDescendants().OfType<Popup>().Single().Child!
            .GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
        void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
            Pump();
        }
        void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void MultiInspector_ThinScrollbarsPreserveArrowDragAndNestedWheelInput()
    {
        var view = new MultiFrameControls();
        var window = new Window { Content = view, Width = 340, Height = 480 };
        var changes = new List<WMMultiFrameDraft>();
        view.DraftChanged += changes.Add;
        view.Present(State("many"));
        window.Show();
        try
        {
            Pump();
            view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "高级设置")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            var pane = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => AutomationProperties.GetAutomationId(s) == "multi-scroll");
            var frameList = view.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "multi-frames");
            var frames = frameList.GetVisualDescendants().OfType<ScrollViewer>().Single();
            var paneBar = Bar(pane);
            var frameBar = Bar(frames);
            Assert.Equal(10, paneBar.Bounds.Width);
            Assert.Equal(11, frameBar.Bounds.Width);
            Assert.Equal(6, Fill(paneBar).Bounds.Width);
            Assert.Equal(7, Fill(frameBar).Bounds.Width);
            Assert.False(Arrow(frameBar, "PART_LineDownButton").IsEffectivelyVisible);

            pane.Offset = new Vector(0, 300);
            Pump();
            var wheelPoint = frameList.TranslatePoint(new Point(80, 60), window)!.Value;
            window.MouseWheel(wheelPoint, new Vector(0, -1));
            Pump();
            Assert.True(frames.Offset.Y > 0);
            Assert.Equal(300, pane.Offset.Y);
            var frameOffset = frames.Offset.Y;
            var down = Center(Arrow(paneBar, "PART_LineDownButton"));
            window.MouseDown(down, MouseButton.Left);
            Assert.Equal(340, pane.Offset.Y);
            window.MouseUp(down, MouseButton.Left);
            Drag(Thumb(paneBar), new Vector(0, 35));
            Assert.True(pane.Offset.Y > 340);
            Assert.Equal(frameOffset, frames.Offset.Y);

            var choice = view.GetVisualDescendants().OfType<NativeSelect>().Single(c => AutomationProperties.GetName(c) == "多帧合成算法");
            pane.Offset = new Vector(0, 730);
            Pump();
            choice.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "native-select-trigger")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            var popup = choice.GetVisualDescendants().OfType<Popup>().Single();
            var list = popup.Child!.GetVisualDescendants().OfType<ScrollViewer>().Single();
            var horizontal = list.GetVisualDescendants().OfType<ScrollBar>().Single(b => b.Orientation == global::Avalonia.Layout.Orientation.Horizontal);
            Assert.Equal(10, horizontal.Bounds.Height);
            Assert.Equal(6, Fill(horizontal).Bounds.Height);
            Assert.Equal(new CornerRadius(3), Fill(horizontal).CornerRadius);
            Assert.Equal(global::Avalonia.Media.Color.Parse("#FCFCFC"), Assert.IsAssignableFrom<ISolidColorBrush>(horizontal.Background).Color);
            var right = Center(Arrow(horizontal, "PART_LineDownButton"));
            window.MouseDown(right, MouseButton.Left);
            Assert.Equal(12, list.Offset.X);
            window.MouseUp(right, MouseButton.Left);
            Drag(Thumb(horizontal), new Vector(-20, 0));
            Assert.Equal(0, list.Offset.X);
            Assert.Equal(730, pane.Offset.Y);
            Assert.True(choice.IsDropDownOpen);
            Assert.Empty(changes);
        }
        finally { window.Close(); }

        static ScrollBar Bar(ScrollViewer scroll) => scroll.GetVisualDescendants().OfType<ScrollBar>()
            .Single(b => b.TemplatedParent == scroll && b.Orientation == global::Avalonia.Layout.Orientation.Vertical);
        static Thumb Thumb(ScrollBar bar) => bar.GetVisualDescendants().OfType<Thumb>().Single();
        static Border Fill(ScrollBar bar) => bar.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ThumbFill");
        static RepeatButton Arrow(ScrollBar bar, string name) => bar.GetVisualDescendants().OfType<RepeatButton>().Single(b => b.Name == name);
        Point Center(Control control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        void Drag(Control control, Vector delta)
        {
            var start = Center(control);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + delta, RawInputModifiers.LeftMouseButton);
            window.MouseUp(start + delta, MouseButton.Left);
            Pump();
        }
        void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    private static string Root()=>Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../.."));
}
