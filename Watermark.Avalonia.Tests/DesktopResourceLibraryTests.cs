using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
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
