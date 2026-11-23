using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

// A fresh FontManager per process makes cache-order regressions observable.
AppBuilder.Configure<ProbeApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseSkia().SetupWithoutStarting();
var family = new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
var firstWeight = args.Length == 0 ? 400 : int.Parse(args[0]);
var warm = new TextBlock { Text = "字体缓存 Abc123", FontFamily = family, FontWeight = (FontWeight)firstWeight };
warm.Measure(Size.Infinity);
var media = Enumerable.Range(0, 4).Select(i => new WMWorkspaceMedia { Id = i.ToString(), DisplayName = "fixture.jpg", OriginalReference = "never-read.jpg", Artifact = new WMImageArtifact { Id = i.ToString(), FilePath = "never-read.jpg" }, IsSelected = i % 2 == 0 }).ToArray();
var strip = new DesktopMediaStrip(); strip.Present(media, "0", new HashSet<string>(), _ => null);
var window = new Window { Width = 274, Height = 220, Content = strip }; window.Show(); window.UpdateLayout();
try
{
    var text = strip.GetVisualDescendants().OfType<TextBlock>().Single(control => AutomationProperties.GetAutomationId(control) == "desktop-media-count");
    var runs = text.TextLayout.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>().Select(run => new { family = run.GlyphRun.GlyphTypeface.FamilyName, weight = (int)run.GlyphRun.GlyphTypeface.Weight, width = run.Size.Width }).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(new { firstWeight, text = text.Text, declaredWeight = (int)text.FontWeight, width = text.TextLayout.WidthIncludingTrailingWhitespace, height = text.TextLayout.Height, runs }));
}
finally { window.Close(); }

public sealed class ProbeApp : Application
{
    public override void Initialize() => Styles.Add(new StyleInclude(new Uri("avares://Watermark.Avalonia/")) { Source = new Uri("avares://Watermark.NativeUI/NativeTheme.axaml") });
}
