using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Components.Compatibility;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class NativeTemplateLibraryPageTests
{
    [AvaloniaTheory]
    [InlineData(1500, 800, 5, false)]
    [InlineData(1241, 800, 5, false)]
    [InlineData(1240, 800, 4, false)]
    [InlineData(981, 800, 4, false)]
    [InlineData(980, 800, 3, true)]
    [InlineData(760, 800, 3, true)]
    [InlineData(760, 500, 3, true)]
    public void Page_MatchesOriginalBreakpointsWithoutClippedCommandsOrChangedCardAspectRatio(int width, int height, int columns, bool stacked)
    {
        var page = new TemplateLibraryControls(); page.Present(Templates(), null, _ => null);
        var window = new Window { Width = width, Height = height, Content = page }; window.Show();
        try
        {
            window.UpdateLayout();
            var title = page.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "我的模板");
            var search = page.GetVisualDescendants().OfType<TextBox>().Single();
            var refresh = Button(page, "刷新"); var create = Button(page, "新建模板");
            var titleRect = RectIn(title, page); var searchRect = RectIn(search, page);
            Assert.Equal(stacked, searchRect.Top > titleRect.Bottom);
            Assert.InRange(RectIn(create, page).Right, page.Bounds.Width - 27, page.Bounds.Width - 25);
            Assert.True(searchRect.Right < RectIn(refresh, page).Left);
            Assert.True(RectIn(refresh, page).Right < RectIn(create, page).Left);
            Assert.All(new[] { refresh, create }, button => { Assert.Equal(34, button.Bounds.Height); Assert.Equal(7, button.CornerRadius.TopLeft); Centered(button); });
            Assert.Equal(VerticalAlignment.Center, search.VerticalContentAlignment);
            var cards = page.GetVisualDescendants().OfType<Grid>().Where(preview => AutomationProperties.GetAutomationId(preview) == "template-library-preview").ToArray();
            Assert.Equal(6, cards.Length);
            var first = RectIn(cards[0], page);
            Assert.Equal(columns, cards.Count(button => Math.Abs(RectIn(button, page).Top - first.Top) < .5));
            foreach (var preview in cards)
            {
                var rect = RectIn(preview, page);
                Assert.True(Math.Abs(rect.Width / rect.Height - 4d / 3) <= .005, $"Preview {rect}, requested height {preview.Height}, desired {preview.DesiredSize}");
                Assert.InRange(rect.Left, 24, width - 24); Assert.True(rect.Right <= width - 24 + .5);
            }
            for (var i = 1; i < columns; i++) Assert.InRange(RectIn(cards[i], page).Left - RectIn(cards[i - 1], page).Right, 15.5, 16.5); // 14px grid gap plus two card borders.
            Assert.DoesNotContain(page.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "导入模板");
            Assert.DoesNotContain(page.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.StartsWith("海报模板 ·") == true);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Card_UsesOriginalBadgeDescriptionAndUploadEditDeleteActionsWithCenteredRegularIcons()
    {
        var page = new TemplateLibraryControls(); var template = Templates()[0]; page.Present([template], null, _ => null);
        var window = new Window { Width = 1100, Height = 700, Content = page }; window.Show();
        try
        {
            window.UpdateLayout();
            var badgeText = page.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "固定画布");
            var badge = Assert.IsType<Border>(badgeText.Parent); var preview = Assert.IsType<Grid>(badge.Parent);
            Assert.Equal(HorizontalAlignment.Left, badge.HorizontalAlignment); Assert.Equal(VerticalAlignment.Bottom, badge.VerticalAlignment);
            Assert.Equal(new Thickness(7), badge.Margin); Assert.Equal(new Thickness(6, 3), badge.Padding);
            Assert.InRange(RectIn(badge, preview).Bottom, preview.Bounds.Height - 7.5, preview.Bounds.Height - 6.5);
            Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "纯文字 / 图形海报");
            var upload = Button(page, "上传模板 海报 0"); var edit = Button(page, "编辑模板 海报 0"); var delete = Button(page, "删除模板 海报 0");
            Assert.InRange(Math.Abs(RectIn(upload, page).Width - RectIn(edit, page).Width), 0, 1); Assert.Equal(34, delete.Bounds.Width);
            Assert.True(RectIn(upload, page).Left < RectIn(edit, page).Left); Assert.True(RectIn(edit, page).Left < RectIn(delete, page).Left);
            Assert.Contains(upload.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "上传");
            var icons = new[] { (upload, "cloud-arrow-up"), (edit, "pencil"), (delete, "trash") };
            foreach (var (button, expected) in icons)
            {
                Assert.Equal(28, button.Bounds.Height); Assert.Equal(10, button.FontSize); Assert.Equal(5, button.CornerRadius.TopLeft); Centered(button);
                var icon = button.GetVisualDescendants().OfType<PhosphorIcon>().Single(); Assert.Equal(new Size(16, 16), icon.Bounds.Size);
                var geometry = (Geometry)typeof(PhosphorIcon).GetField("geometry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(icon)!;
                Assert.Equal(Geometry.Parse(WmPhosphorIconPaths.Get(expected, "regular")).ToString(), geometry.ToString());
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("wide")]
    [InlineData("compact")]
    public void Page_MatchesMeasuredBrowserHeaderSearchAndCardGeometry(string variant)
    {
        using var fixture = BrowserFixture();
        var match = fixture.RootElement.GetProperty("cases").GetProperty(variant);
        var page = new TemplateLibraryControls(); page.Present(Templates()[..2], null, _ => null);
        var window = new Window { Width = match.GetProperty("width").GetDouble(), Height = 740, Content = page }; window.Show();
        try
        {
            window.UpdateLayout();
            var visuals = page.GetVisualDescendants().ToArray();
            TextBlock Text(string value) => visuals.OfType<TextBlock>().First(t => t.Text == value);
            var input = visuals.OfType<TextBox>().Single();
            var field = Assert.IsType<Border>(input.Parent!.Parent);
            var title = Text("我的模板");
            var heading = Assert.IsType<Border>(title.FindAncestorOfType<Grid>()!.Parent);
            var preview = visuals.OfType<Grid>().First(g => AutomationProperties.GetAutomationId(g) == "template-library-preview");
            var layout = Assert.IsType<Grid>(preview.Parent);
            var card = Assert.IsType<Border>(layout.Parent);
            var upload = Button(page, "上传模板 海报 0");
            var elements = new Dictionary<string, Control>
            {
                ["heading"] = heading, ["title"] = title, ["subtitle"] = Text("管理本机模板，编辑后会立即同步到桌面工作台。"),
                ["search"] = field, ["input"] = input, ["searchIcon"] = field.GetVisualDescendants().OfType<PhosphorIcon>().Single(),
                ["card"] = card, ["preview"] = preview, ["badge"] = Assert.IsType<Border>(Text("固定画布").Parent),
                ["name"] = Text("海报 0"), ["description"] = Text("纯文字 / 图形海报"),
                ["actions"] = Assert.IsType<Border>(upload.Parent!.Parent), ["upload"] = upload,
                ["refresh"] = Button(page, "刷新"), ["create"] = Button(page, "新建模板"),
                ["edit"] = Button(page, "编辑模板 海报 0"), ["delete"] = Button(page, "删除模板 海报 0")
            };
            foreach (var (name, button) in elements.Where(pair => pair.Value is Button).ToArray())
            {
                elements[name + "-icon"] = button.GetVisualDescendants().OfType<PhosphorIcon>().Single();
                if (button.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault() is { } label)
                    elements[name + "-label"] = label;
            }
            var rects = match.GetProperty("rects");
            var mismatches = new List<string>();
            foreach (var (name, control) in elements)
            {
                var rect = RectIn(control, page);
                var expected = rects.GetProperty(name);
                Check(rect.X, "x"); Check(rect.Y, "y"); Check(rect.Width, "width"); Check(rect.Height, "height");
                void Check(double actual, string field)
                {
                    var measured = expected.GetProperty(field).GetDouble();
                    if (Math.Abs(actual - measured) > .05) mismatches.Add($"{name}.{field}: expected {measured}, got {actual}");
                }
            }
            Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void KeyboardOutline_MatchesWebViewAndDoesNotMoveButtonContent()
    {
        using var fixture = BrowserFixture();
        var outline = fixture.RootElement.GetProperty("outline");
        var page = new TemplateLibraryControls(); page.Present([Templates()[0]], null, _ => null);
        var window = new Window { Width = 1087, Height = 740, Content = page }; window.Show();
        try
        {
            window.UpdateLayout();
            var refresh = Button(page, "刷新");
            var upload = Button(page, "上传模板 海报 0");
            var icon = upload.GetVisualDescendants().OfType<PhosphorIcon>().Single();
            var iconBefore = RectIn(icon, upload);
            window.MouseDown(RectIn(refresh, window).Center, MouseButton.Left); window.MouseUp(RectIn(refresh, window).Center, MouseButton.Left);
            window.UpdateLayout();
            Assert.True(refresh.IsFocused);
            Assert.Empty(SelectionOutlines());
            for (var step = 0; step < 2; step++)
            {
                window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            }
            window.UpdateLayout();
            Assert.True(upload.IsFocused);
            var border = Assert.Single(SelectionOutlines());
            var thickness = outline.GetProperty("width").GetDouble();
            Assert.Equal(new Thickness(thickness), border.BorderThickness);
            Assert.Equal(Color.Parse(outline.GetProperty("color").GetString()!), Assert.IsAssignableFrom<ISolidColorBrush>(border.BorderBrush).Color);
            Assert.Equal(new Thickness(-thickness - outline.GetProperty("offset").GetDouble()), border.Margin);
            Assert.Equal(RectIn(upload, window).Inflate(thickness), RectIn(border, window));
            Assert.Equal(iconBefore, RectIn(icon, upload));
            var presenter = upload.GetVisualDescendants().OfType<global::Avalonia.Controls.Presenters.ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
            Assert.Equal(new Thickness(0), presenter.BorderThickness);

            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
            using var rendered = window.CaptureRenderedFrame()!;
            using var bytes = new MemoryStream(); rendered.Save(bytes);
            using var raster = SKBitmap.Decode(bytes.ToArray());
            var bounds = RectIn(border, window);
            var row = (int)Math.Floor(bounds.Center.Y);
            var stroke = raster.GetPixel((int)Math.Floor(bounds.Left + thickness / 2), row);
            Assert.Equal(SKColor.Parse(outline.GetProperty("color").GetString()!), stroke);
            var sharedEdge = raster.GetPixel((int)Math.Floor(bounds.Right - thickness / 2), row);
            Assert.True(Math.Max(sharedEdge.Red, Math.Max(sharedEdge.Green, sharedEdge.Blue)) <= 120,
                $"The adjacent button obscured the focus stroke: {sharedEdge}");
        }
        finally { window.Close(); }

        IEnumerable<Border> SelectionOutlines() => window.GetVisualDescendants().OfType<Border>()
            .Where(border => border.Name == "KeyboardOutline" && border.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task SearchAndCommands_DispatchTheCurrentOriginalTemplateAndKeepUndoAvailable()
    {
        var page = new TemplateLibraryControls(); var items = Templates(); var seen = new List<(string, WMTemplateList)>(); var commands = new List<string>();
        page.EditRequested += item => seen.Add(("edit", item));
        page.UploadRequested += item => seen.Add(("upload", item)); page.DeleteRequested += item => seen.Add(("delete", item));
        page.RefreshRequested += () => commands.Add("refresh"); page.CreateRequested += () => commands.Add("create"); page.UndoDeleteRequested += () => commands.Add("undo");
        page.Present(items, null, _ => null, true);
        var window = new Window { Width = 900, Height = 700, Content = page }; window.Show();
        try
        {
            var search = page.GetVisualDescendants().OfType<TextBox>().Single(); search.Text = "  海报 2  "; await Task.Delay(20); window.UpdateLayout();
            foreach (var prefix in new[] { "编辑模板", "上传模板", "删除模板" }) Click(Button(page, prefix + " 海报 2"));
            Assert.Equal(new[] { "edit", "upload", "delete" }, seen.Select(entry => entry.Item1)); Assert.All(seen, entry => Assert.Same(items[2], entry.Item2));
            foreach (var label in new[] { "刷新", "新建模板", "撤销删除" }) Click(Button(page, label)); Assert.Equal(new[] { "refresh", "create", "undo" }, commands);
            search.Text = "不存在"; await Task.Delay(20); window.UpdateLayout();
            Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == "没有匹配的模板");
            Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == "创建模板后，可在工作台中直接应用到照片。");
            Assert.DoesNotContain(page.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button)?.StartsWith("编辑模板 ") == true);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Search_UsesOneEnclosingBorderAndNoFluentInnerOutlineWhenFocused()
    {
        var page = new TemplateLibraryControls(); page.Present(Templates(), null, _ => null);
        var window = new Window { Width = 900, Height = 700, Content = page }; window.Show();
        try
        {
            var search = page.GetVisualDescendants().OfType<TextBox>().Single(); Assert.True(search.Focus()); window.UpdateLayout();
            var border = search.GetVisualDescendants().OfType<Border>().Single(control => control.Name == "PART_BorderElement");
            Assert.Equal(new Thickness(0), border.BorderThickness); Assert.Equal(0, Assert.IsAssignableFrom<ISolidColorBrush>(border.Background).Color.A);
            Assert.Null(search.FocusAdorner); Assert.Equal(new Thickness(1), Assert.IsType<Border>(search.Parent!.Parent).BorderThickness);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void LibraryPreview_IsPassiveAndDoesNotEnterTheTabOrder()
    {
        var page = new TemplateLibraryControls(); var template = Templates()[0];
        var applied = false;
        page.ApplyRequested += _ => applied = true;
        page.Present([template], null, _ => null);
        var window = new Window { Width = 1100, Height = 700, Content = page }; window.Show();
        try
        {
            window.UpdateLayout();
            var preview = Assert.IsType<Grid>(page.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "固定画布").Parent!.Parent);
            var point = RectIn(preview, window).Center;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            Assert.False(applied);
            Assert.True(Button(page, "新建模板").Focus());
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None); window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.True(Button(page, "上传模板 海报 0").IsFocused);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void LibraryRefresh_KeepsFocusedCommandAndUsesLatestTemplateAsPreviewsArrive()
    {
        var page = new TemplateLibraryControls(); var items = Templates();
        WMTemplateList? edited = null;
        page.EditRequested += item => edited = item;
        using var bitmap = new WriteableBitmap(new PixelSize(40, 30), new Vector(96, 96));
        page.Present(items, null, _ => null);
        var window = new Window { Width = 1100, Height = 700, Content = page }; window.Show();
        try
        {
            window.UpdateLayout();
            var edit = Button(page, "编辑模板 海报 1");
            Assert.True(edit.Focus());
            items[0] = new WMTemplateList { ID = items[0].ID, Canvas = items[0].Canvas, Src = "preview-ready" };
            items[1] = new WMTemplateList { ID = items[1].ID, Canvas = items[1].Canvas, Path = items[1].Path };
            page.Present(items, null, url => url == "preview-ready" ? bitmap : null);
            window.UpdateLayout();
            Assert.Same(bitmap, page.GetVisualDescendants().OfType<Image>().Single(image => image.IsEffectivelyVisible).Source);
            Assert.Same(edit, Button(page, "编辑模板 海报 1"));
            Assert.True(edit.IsFocused);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Same(items[1], edited);

            items[1] = new WMTemplateList { ID = items[1].ID, Canvas = items[1].Canvas, Path = items[1].Path };
            edited = null;
            page.Present([items[1], items[0], ..items.Skip(2)], null, url => url == "preview-ready" ? bitmap : null);
            window.UpdateLayout();
            Assert.True(edit.IsFocused);
            Assert.True(RectIn(edit, page).X < RectIn(Button(page, "编辑模板 海报 0"), page).X);
            Click(edit);
            Assert.Same(items[1], edited);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Sidebar_RetainsTwoColumnsMarketAndApplyInsteadOfUsingTheFullLibraryPageLayout()
    {
        var page = new TemplateLibraryControls(true); var items = Templates(); page.Present(items, null, _ => null);
        WMTemplateList? applied = null;
        page.ApplyRequested += item => applied = item;
        var window = new Window { Width = 320, Height = 700, Content = page }; window.Show();
        try
        {
            window.UpdateLayout(); Assert.NotNull(Button(page, "模板市场"));
            Assert.DoesNotContain(page.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button)?.StartsWith("上传模板 ") == true);
            var cards = page.GetVisualDescendants().OfType<Button>().Where(button => AutomationProperties.GetName(button)?.StartsWith("应用模板 ") == true).ToArray();
            var top = RectIn(cards[0], page).Top; Assert.Equal(2, cards.Count(button => Math.Abs(RectIn(button, page).Top - top) < .5));
            Click(Button(page, "应用模板 海报 2")); Assert.Same(items[2], applied);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void HoveringCommands_PreservesCustomCommandBackgroundsInsteadOfFluentGray()
    {
        var page = new TemplateLibraryControls(); page.Present([Templates()[0]], null, _ => null);
        var window = new Window { Width = 1100, Height = 700, Content = page }; window.Show();
        try
        {
            window.UpdateLayout();
            foreach (var (name, expectedHex) in new[]
            {
                ("新建模板", "#1769D2"),
                ("上传模板 海报 0", "#EEF6F9"),
                ("编辑模板 海报 0", "#EDF4FD"),
                ("删除模板 海报 0", "#FFF0EE")
            })
            {
                var button = Button(page, name);
                window.MouseMove(RectIn(button, window).Center);
                window.UpdateLayout();
                Assert.True(button.IsPointerOver);
                var presenter = button.GetVisualDescendants().OfType<global::Avalonia.Controls.Presenters.ContentPresenter>()
                    .Single(p => p.Name == "PART_ContentPresenter");
                Assert.Equal(Color.Parse(expectedHex), Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color);
            }
        }
        finally { window.Close(); }
    }

    private static WMTemplateList[] Templates() => Enumerable.Range(0, 6).Select(index => new WMTemplateList { ID = "PAGE-" + index, Canvas = new WMCanvas { ID = "PAGE-" + index, Name = "海报 " + index, LayoutSchemaVersion = 2, CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 } } }).ToArray();
    private static Button Button(Control page, string name) => page.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static Rect RectIn(Visual control, Visual root) => new(control.TranslatePoint(default, root)!.Value, control.Bounds.Size);
    private static JsonDocument BrowserFixture() => JsonDocument.Parse(typeof(NativeTemplateLibraryPageTests).Assembly
        .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopTemplateLibraryBrowserBaseline.json")!);
    private static void Centered(Button button)
    {
        Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment); Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment);
        var content = Assert.IsType<StackPanel>(button.Content); var rect = RectIn(content, button);
        Assert.InRange(Math.Abs(rect.Center.X - button.Bounds.Width / 2), 0, .5); Assert.InRange(Math.Abs(rect.Center.Y - button.Bounds.Height / 2), 0, .5);
        foreach (var child in content.Children) Assert.InRange(Math.Abs(RectIn(child, button).Center.Y - button.Bounds.Height / 2), 0, .5);
    }
}
