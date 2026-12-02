using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTemplateSidebarTests
{
    [AvaloniaFact]
    public void SearchPlaceholderKeepsTheOriginalForegroundWhenFocused()
    {
        var sidebar = new TemplateLibraryControls(true);
        var window = new Window { Content = sidebar, Width = 260, Height = 600 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var input = sidebar.GetVisualDescendants().OfType<TextBox>().Single();
            var placeholder = input.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "PART_Watermark");
            var originalBounds = placeholder.Bounds;
            Assert.Equal("搜索模板", placeholder.Text);
            Assert.Equal("#ff757575", placeholder.Foreground?.ToString());
            Assert.Equal(1, placeholder.Opacity);
            Assert.True(input.Focus(NavigationMethod.Tab));
            window.UpdateLayout();
            Assert.True(placeholder.IsEffectivelyVisible);
            Assert.Equal("#ff757575", placeholder.Foreground?.ToString());
            Assert.Equal(1, placeholder.Opacity);
            Assert.Equal(originalBounds, placeholder.Bounds);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task TemplateSidebar_DispatchesCurrentRowsPreservesScrollAndPixels_AndRejectsStaleActions()
    {
        using var pixels=Pixels();var items=DesktopTemplateSidebarSamples.Create("many");var view=new TemplateLibraryControls(true);var events=new List<string>();WMTemplateList? applied=null,edited=null;
        view.CreateRequested+=()=>events.Add("create");view.OpenLibraryRequested+=()=>events.Add("library");view.OpenMarketRequested+=()=>events.Add("market");view.UndoDeleteRequested+=()=>events.Add("undo");view.ApplyRequested+=item=>applied=item;view.EditRequested+=item=>edited=item;
        view.Present(items,null,_=>pixels);var window=new Window{Width=300,Height=300,Content=view};window.Show();window.UpdateLayout();
        Button Named(string name)=>view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name);
        void Click(Button button){var point=button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);}
        try
        {
            foreach(var name in new[]{"新建模板","我的模板","模板市场"})Click(Named(name));Assert.Equal(new[]{"create","library","market"},events);
            var edit=Named("编辑模板 00 海报模板");Click(edit);Assert.Same(items[0],edited);Assert.Null(applied);
            var apply=Named("应用模板 00 海报模板");var image=view.GetVisualDescendants().OfType<Image>().First();var scroll=view.GetVisualDescendants().OfType<ScrollViewer>().Single(c=>AutomationProperties.GetAutomationId(c)=="template-sidebar-scroll");scroll.Offset=new Vector(0,70);window.UpdateLayout();
            view.Present(items,"template-1",_=>pixels);window.UpdateLayout();Assert.Equal(70,scroll.Offset.Y);Assert.Same(image,view.GetVisualDescendants().OfType<Image>().First());Assert.Same(pixels,image.Source);Assert.Equal(global::Avalonia.Media.Stretch.UniformToFill,image.Stretch);
            var current=new WMTemplateList{ID=items[0].ID,Canvas=new WMCanvas{ID=items[0].ID,Name="当前名称",CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed}},Src=items[0].Src};var replaced=items.ToArray();replaced[0]=current;view.Present(replaced,null,_=>pixels);apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Same(current,applied);
            view.Present(items.Skip(1).ToArray(),null,_=>pixels);applied=null;edited=null;apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Null(applied);Assert.Null(edited);
            var search=view.GetVisualDescendants().OfType<TextBox>().Single();search.Text="11 ";await Task.Delay(20);window.UpdateLayout();Assert.Single(view.GetVisualDescendants().OfType<Button>(),b=>AutomationProperties.GetName(b)?.StartsWith("应用模板 ")==true);
            view.Present(items,null,_=>pixels,true);view.SetMutationBusy(true);Assert.False(Named("撤销删除").IsEnabled);view.SetMutationBusy(false);Named("撤销删除").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal("undo",events[^1]);
            view.IsVisible=false;Named("新建模板").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal("undo",events[^1]);
        }
        finally{window.Close();}
        using var saved=new MemoryStream();pixels.Save(saved);Assert.True(saved.Length>0);
    }

    [AvaloniaFact]
    public void LargeLibraryRealizesOnlyTheViewportAndLoadsTheLastRowAfterScrolling()
    {
        using var bitmap = Pixels();
        var items = Enumerable.Range(0, 120).Select(index =>
        {
            var id = $"template-{index:D3}";
            return new WMTemplateList { ID = id, Canvas = new WMCanvas { ID = id, Name = id }, Src = id };
        }).ToArray();
        var requested = new HashSet<string>(StringComparer.Ordinal);
        var view = new TemplateLibraryControls(true);
        view.Present(items, null, url => { requested.Add(url); return bitmap; });
        var window = new Window { Width = 300, Height = 520, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            Assert.InRange(requested.Count, 2, 20);
            Assert.DoesNotContain(items[^1].Src, requested);
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(control =>
                AutomationProperties.GetAutomationId(control) == "template-sidebar-scroll");
            scroll.Offset = new Vector(0, scroll.Extent.Height - scroll.Viewport.Height);
            window.UpdateLayout();
            Assert.Contains(items[^1].Src, requested);
            Assert.InRange(requested.Count, 4, 40);
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), button =>
                AutomationProperties.GetName(button) == "应用模板 template-000");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void KeyboardFocus_MatchesTheOriginalOutlineAndIsIndependentOfTheSelectedPhoto()
    {
        using var pixels = Pixels();
        var items = DesktopTemplateSidebarSamples.Create("cards-260-600");
        var view = new TemplateLibraryControls(true);
        view.Present(items, null, _ => pixels);
        view.ApplyRequested += item => view.UpdateSidebarSelection(item.ID);
        var window = new Window { Width = 260, Height = 600, Content = view };
        window.Show();
        try
        {
            var search = view.GetVisualDescendants().OfType<TextBox>().Single();
            var apply = view.GetVisualDescendants().OfType<Button>().First(button =>
                AutomationProperties.GetAutomationId(button) == "template-sidebar-apply");
            var outline = apply.GetVisualDescendants().OfType<Border>().Single(control => control.Name == "KeyboardOutline");
            Assert.False(outline.IsVisible);
            Assert.True(search.Focus());
            Press(PhysicalKey.Tab);
            Assert.True(apply.IsFocused);
            Assert.True(outline.IsEffectivelyVisible);
            Assert.Equal("#ff2f81ff", outline.BorderBrush?.ToString());
            Assert.Equal(new Thickness(2), outline.BorderThickness);
            Assert.Equal(new Point(-4, -4), outline.TranslatePoint(default, apply));
            Assert.Equal(apply.Bounds.Width + 8, outline.Bounds.Width, 4);
            Assert.Equal(apply.Bounds.Height + 8, outline.Bounds.Height, 4);

            Press(PhysicalKey.Enter);
            var card = apply.GetVisualAncestors().OfType<Border>().First(control =>
                AutomationProperties.GetAutomationId(control) == "template-sidebar-card");
            Assert.Equal("#ff3b82f6", card.BorderBrush?.ToString());
            Assert.True(outline.IsVisible);
            view.UpdateSidebarSelection(null);
            Assert.Equal("#2964748b", card.BorderBrush?.ToString());
            Assert.True(outline.IsVisible);
            Assert.True(search.Focus());
            Assert.False(outline.IsVisible);
        }
        finally { window.Close(); }

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public void HoveringCard_KeepsApplySurfaceTransparentAndShowsCardHoverBackground()
    {
        using var pixels = Pixels();
        var items = DesktopTemplateSidebarSamples.Create("cards-260-600");
        var view = new TemplateLibraryControls(true);
        view.Present(items, null, _ => pixels);
        var window = new Window { Width = 260, Height = 600, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            var apply = view.GetVisualDescendants().OfType<Button>().First(button =>
                AutomationProperties.GetAutomationId(button) == "template-sidebar-apply");
            var card = apply.GetVisualAncestors().OfType<Border>().First(control =>
                AutomationProperties.GetAutomationId(control) == "template-sidebar-card");
            var edit = card.GetVisualDescendants().OfType<Button>().Single(button =>
                AutomationProperties.GetAutomationId(button) == "template-sidebar-edit");
            var capability = card.GetVisualDescendants().OfType<TextBlock>().Single(control =>
                AutomationProperties.GetAutomationId(control) == "template-sidebar-capability");
            var presenter = apply.GetVisualDescendants().OfType<global::Avalonia.Controls.Presenters.ContentPresenter>()
                .Single(control => control.Name == "PART_ContentPresenter");

            var hoverPoint = capability.TranslatePoint(new Point(capability.Bounds.Width - 2, capability.Bounds.Height / 2), window)!.Value;
            window.MouseMove(hoverPoint);
            window.UpdateLayout();

            Assert.True(apply.IsPointerOver);
            Assert.Equal("#fff0f5ff", card.Background?.ToString());
            Assert.Equal("#ff2f81ff", edit.Background?.ToString());
            Assert.Equal(0, Assert.IsAssignableFrom<global::Avalonia.Media.ISolidColorBrush>(presenter.Background).Color.A);

            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            using var rendered = window.CaptureRenderedFrame()!;
            using var bytes = new MemoryStream();
            rendered.Save(bytes);
            using var raster = SKBitmap.Decode(bytes.ToArray());
            var sample = raster.GetPixel((int)Math.Floor(hoverPoint.X), (int)Math.Floor(hoverPoint.Y));
            Assert.Equal(SKColor.Parse("#F0F5FF"), sample);

            window.MouseMove(new Point(1, 1));
            window.UpdateLayout();
            Assert.False(apply.IsPointerOver);
            Assert.Equal("White", card.Background?.ToString());
            Assert.Equal("#ffeef4ff", edit.Background?.ToString());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void EditChipText_IsNotClippedAndCentersWithIcon()
    {
        using var pixels = Pixels();
        var items = DesktopTemplateSidebarSamples.Create("cards-260-600");
        var view = new TemplateLibraryControls(true);
        view.Present(items, null, _ => pixels);
        var window = new Window { Width = 260, Height = 600, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            var card = view.GetVisualDescendants().OfType<Border>().First(control =>
                AutomationProperties.GetAutomationId(control) == "template-sidebar-card");
            var edit = card.GetVisualDescendants().OfType<Button>().Single(button =>
                AutomationProperties.GetAutomationId(button) == "template-sidebar-edit");
            var editIcon = card.GetVisualDescendants().OfType<PhosphorIcon>().Single(control =>
                AutomationProperties.GetAutomationId(control) == "template-sidebar-edit-icon");
            var editText = card.GetVisualDescendants().OfType<TextBlock>().Single(control =>
                AutomationProperties.GetAutomationId(control) == "template-sidebar-edit-text");

            // Hover card so edit chip becomes solid #2F81FF with white icon and white text.
            var editRect = new Rect(edit.TranslatePoint(default, window)!.Value, edit.Bounds.Size);
            window.MouseMove(editRect.Center);
            window.UpdateLayout();

            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            using var rendered = window.CaptureRenderedFrame()!;
            using var bytes = new MemoryStream();
            rendered.Save(bytes);
            using var raster = SKBitmap.Decode(bytes.ToArray());

            var iconRect = new Rect(editIcon.TranslatePoint(default, window)!.Value, editIcon.Bounds.Size);
            var textRect = new Rect(editText.TranslatePoint(default, window)!.Value, editText.Bounds.Size);
            var line = editText.TextLayout.TextLines[0];

            (int MinY, int MaxY) InkY(int x0, int x1, int y0, int y1)
            {
                int minY = int.MaxValue, maxY = int.MinValue;
                for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    var p = raster.GetPixel(x, y);
                    // Background is #2F81FF (R=47, G=129, B=255); white ink raises R significantly.
                    if (p.Red > 80) { if (y < minY) minY = y; if (y > maxY) maxY = y; }
                }
                return (minY, maxY);
            }

            var chipY0 = (int)Math.Floor(editRect.Top) + 1;
            var chipY1 = (int)Math.Ceiling(editRect.Bottom) - 1;
            var iconInk = InkY((int)Math.Floor(iconRect.Left), (int)Math.Ceiling(iconRect.Right), chipY0, chipY1);
            var textInk = InkY((int)Math.Floor(textRect.Left), (int)Math.Ceiling(textRect.Right), chipY0, chipY1);
            var info = $"edit={editRect}, icon={iconRect}, text={textRect}, line(H={line.Height:F2}, Baseline={line.Baseline:F2}, Extent={line.Extent:F2}, OverhangAfter={line.OverhangAfter:F2}), ClipToBounds={editText.ClipToBounds}, iconInk={iconInk}, textInk={textInk}";

            var referenceText = new NativeCssTextBlock
            {
                Text = editText.Text,
                FontFamily = editText.FontFamily,
                FontSize = editText.FontSize,
                FontWeight = editText.FontWeight,
                Foreground = global::Avalonia.Media.Brushes.White,
                HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                ClipToBounds = false
            };
            var referenceWindow = new Window
            {
                Width = 60, Height = 30,
                Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse("#2F81FF")),
                Content = referenceText
            };
            referenceWindow.Show();
            try
            {
                referenceWindow.UpdateLayout();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                using var refRendered = referenceWindow.CaptureRenderedFrame()!;
                using var refBytes = new MemoryStream();
                refRendered.Save(refBytes);
                using var refRaster = SKBitmap.Decode(refBytes.ToArray());
                int refMinY = int.MaxValue, refMaxY = int.MinValue;
                for (var y = 0; y < refRaster.Height; y++)
                for (var x = 0; x < refRaster.Width; x++)
                    if (refRaster.GetPixel(x, y).Red > 80) { if (y < refMinY) refMinY = y; if (y > refMaxY) refMaxY = y; }
                var expectedInkHeight = refMaxY - refMinY + 1;
                var actualInkHeight = textInk.MaxY - textInk.MinY + 1;
                Assert.True(actualInkHeight >= expectedInkHeight, $"{info}, expectedInkHeight={expectedInkHeight}, actualInkHeight={actualInkHeight}");
            }
            finally { referenceWindow.Close(); }

            var iconMid = (iconInk.MinY + iconInk.MaxY) / 2.0;
            var textMid = (textInk.MinY + textInk.MaxY) / 2.0;
            Assert.True(Math.Abs(textMid - iconMid) <= 1.0, info);
        }
        finally { window.Close(); }
    }

    private static Bitmap Pixels(){using var image=new SKBitmap(240,160);image.Erase(SKColors.Coral);using var bytes=image.Encode(SKEncodedImageFormat.Png,100);using var stream=new MemoryStream(bytes.ToArray());return new Bitmap(stream);}
}
