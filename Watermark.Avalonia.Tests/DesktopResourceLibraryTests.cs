using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopResourceLibraryTests
{
    [AvaloniaTheory]
    [InlineData("compact", false)]
    [InlineData("standard", false)]
    [InlineData("wide", false)]
    [InlineData("empty", true)]
    public async Task ResourcePage_MatchesWebViewHeaderControlsAndGrid(string variant, bool empty)
    {
        using var fixture = JsonDocument.Parse(typeof(DesktopResourceLibraryTests).Assembly
            .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopResourceLibraryBrowserBaseline.json")!);
        var measured = fixture.RootElement.GetProperty("cases").GetProperty(variant);
        var logos = measured.GetProperty("states").GetProperty("logos");
        await using var page = new ResourceLibraryControls(new Assets(empty), (_, _) => Task.FromResult(false));
        page.SetDesktopViewportWidth(measured.GetProperty("viewportWidth").GetInt32());
        var window = new Window { Content = page, Width = logos.GetProperty("width").GetDouble(), Height = 760 };
        window.Show();
        try
        {
            await page.ActivateAsync();
            Match(logos, WMResourceKind.Logo, empty);
            if (!empty)
            {
                await page.SelectKindAsync(WMResourceKind.Font);
                Match(measured.GetProperty("states").GetProperty("fonts"), WMResourceKind.Font, false);
            }
        }
        finally { window.Close(); }

        void Match(JsonElement state, WMResourceKind kind, bool noItems)
        {
            window.UpdateLayout();
            var views = page.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible).ToArray();
            Control Id(string value) => views.Single(view => AutomationProperties.GetAutomationId(view) == value);
            TextBlock Text(string value) => views.OfType<TextBlock>().Single(text => text.Text == value);
            Button Named(string name) => views.OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);
            var isFont = kind == WMResourceKind.Font;
            var import = Named(isFont ? "导入字体" : "导入图标");
            var logoTab = Named("个人图标"); var fontTab = Named("字体库");
            Assert.Equal(isFont, fontTab.Classes.Contains("selected"));
            Assert.Equal(!isFont, logoTab.Classes.Contains("selected"));
            var expected = state.GetProperty("parts");
            var actual = new Dictionary<string, Control>
            {
                ["heading"] = Id("resource-library-heading"), ["toolbar"] = Id("resource-library-toolbar"), ["tabs"] = Id("resource-library-tabs"),
                ["title"] = Text("图标与字体"), ["subtitle"] = Text("统一管理模板设计器可用的本地图标和字体资源。"),
                ["summary"] = Text(isFont ? "本地 1 款 · 云端 2 款" : $"本地 {(noItems ? 0 : 7)} 个图标 · 支持 PNG、JPEG"),
                ["import"] = import, ["logos"] = logoTab, ["fonts"] = fontTab, ["refresh"] = Named("刷新资源")
            };
            AddContent("import", import); AddContent("logo", logoTab); AddContent("font", fontTab); AddContent("refresh", Named("刷新资源"));
            var previews = views.OfType<Border>().Where(control => AutomationProperties.GetAutomationId(control) == "resource-library-preview").ToArray();
            Assert.Equal(state.GetProperty("cards").GetArrayLength(), previews.Length);
            if (!noItems)
            {
                actual["preview"] = previews[0];
                var remove = Named(isFont ? "删除资源 字体 1.otf" : "删除资源 图标 1.png");
                actual["remove"] = remove; AddContent("remove", remove);
                if (isFont) actual["download"] = Named("下载字体 字体 2.otf");
            }
            else
            {
                var title = Text("还没有个人图标");
                actual["emptyTitle"] = title;
                actual["emptyText"] = Text("使用右上角导入按钮添加本地资源。");
                actual["emptyIcon"] = Assert.IsType<StackPanel>(title.Parent).Children.OfType<PhosphorIcon>().Single();
            }
            var differences = new List<string>();
            foreach (var (part, view) in actual) Compare(part, view, expected.GetProperty(part));
            for (var i = 0; i < previews.Length; i++)
                Compare($"item {i + 1}", Assert.IsType<Border>(previews[i].Parent!.Parent), state.GetProperty("cards")[i]);
            Assert.True(differences.Count == 0, $"{variant}/{kind}: {string.Join(Environment.NewLine, differences)}");

            void AddContent(string prefix, Button button)
            {
                actual[prefix + "Icon"] = button.GetVisualDescendants().OfType<PhosphorIcon>().Single();
                if (button.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault() is { } text)
                    actual[prefix + "Text"] = text;
            }
            void Compare(string label, Control control, JsonElement rect)
            {
                var bounds = new Rect(control.TranslatePoint(default, page)!.Value, control.Bounds.Size);
                Coord("x", bounds.X); Coord("y", bounds.Y); Coord("width", bounds.Width); Coord("height", bounds.Height);
                void Coord(string name, double value)
                {
                    var expectedValue = rect.GetProperty(name).GetDouble();
                    if (Math.Abs(expectedValue - value) > .05) differences.Add($"{label}.{name}: {value} vs {expectedValue}");
                }
            }
        }
    }

    [AvaloniaTheory]
    [InlineData(900)]
    [InlineData(1087)]
    [InlineData(1280)]
    public async Task ResourceCommands_CenterTheDownloadCaptionAndPaintTheWebViewKeyboardOutline(int viewportWidth)
    {
        await using var page = new ResourceLibraryControls(new Assets(false), (_, _) => Task.FromResult(false));
        page.SetDesktopViewportWidth(viewportWidth);
        var window = new Window { Content = page, Width = viewportWidth - (viewportWidth <= 960 ? 154 : 184), Height = 644 };
        window.Show();
        try
        {
            await page.ActivateAsync();
            CheckOutline(Named("个人图标"));
            CheckOutline(Named("字体库"));
            CheckOutline(Named("刷新资源"));
            CheckOutline(Named("删除资源 图标 1.png"));
            await page.SelectKindAsync(WMResourceKind.Font);
            var download = Named("下载字体 字体 2.otf");
            CheckOutline(download);

            var caption = Assert.Single(download.GetVisualDescendants().OfType<TextBlock>());
            var center = caption.TranslatePoint(new Point(caption.Bounds.Width / 2, caption.Bounds.Height / 2), download)!.Value;
            Assert.Equal(download.Bounds.Width / 2, center.X, 6);
            Assert.Equal(download.Bounds.Height / 2 - .75, center.Y, 6);
        }
        finally { window.Close(); }

        Button Named(string name) => Assert.Single(page.GetVisualDescendants().OfType<Button>(),
            button => AutomationProperties.GetName(button) == name);

        void CheckOutline(Button button)
        {
            window.UpdateLayout();
            var outline = Assert.Single(button.GetVisualDescendants().OfType<DesktopAccountFocusOutline>());
            Assert.False(outline.IsVisible);
            var size = button.Bounds.Size;
            Assert.True(button.Focus(NavigationMethod.Tab));
            window.UpdateLayout();
            Assert.True(outline.IsVisible);
            Assert.Equal(size, button.Bounds.Size);

            var scale = window.RenderScaling;
            using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(page.Bounds.Size, scale), new Vector(96 * scale, 96 * scale));
            bitmap.Render(page);
            using var stream = new MemoryStream();
            bitmap.Save(stream);
            stream.Position = 0;
            using var pixels = SKBitmap.Decode(stream);
            var top = button.TranslatePoint(new Point(button.Bounds.Width / 2, 0), page)!.Value;
            var x = (int)Math.Round(top.X * scale);
            var y = (int)Math.Round((top.Y - 1) * scale);
            var dark = new SKColor(16, 16, 16);
            Assert.All(Enumerable.Range(y, (int)Math.Round(2 * scale)), row => Assert.Equal(dark, pixels.GetPixel(x, row)));
            Assert.NotEqual(dark, pixels.GetPixel(x, y - 1));
            Assert.NotEqual(dark, pixels.GetPixel(x, y + (int)Math.Round(2 * scale)));
        }
    }

    private sealed class Assets(bool empty) : IWMResourceLibraryService
    {
        public Task<IReadOnlyList<WMResourceItem>> ListAsync(WMResourceKind kind, CancellationToken token = default)
        {
            var count = empty ? 0 : kind == WMResourceKind.Logo ? 7 : 3;
            return Task.FromResult<IReadOnlyList<WMResourceItem>>(Enumerable.Range(0, count).Select(index =>
            {
                var name = kind == WMResourceKind.Logo ? $"图标 {index + 1}.png" : $"字体 {index + 1}.otf";
                return new WMResourceItem(name, name, kind, kind == WMResourceKind.Logo || index == 0);
            }).ToArray());
        }

        public Task<WMResourceResult> ImportAsync(WMResourceKind kind, string fileName, Stream content, CancellationToken token = default) => throw new InvalidOperationException();
        public Task<WMResourceResult> DownloadFontAsync(string fontName, CancellationToken token = default) => throw new InvalidOperationException();
        public Task<WMResourceResult> DeleteAsync(WMResourceKind kind, string id, CancellationToken token = default) => throw new InvalidOperationException();
    }
}
