using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

// A fresh FontManager per process makes cache-order regressions observable.
if (args is [_, "embedded-windows" or "layer-tabs" or "multi-hint", ..])
{
    WindowsUiProbe.Run(args[1], args[2..]);
    return;
}

var cropMode = args.Skip(1).Contains("crop");
var builder = AppBuilder.Configure<ProbeApp>()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .UseSkia();
if (cropMode && OperatingSystem.IsWindows())
    Watermark.Avalonia.WindowsUiFonts.Configure(builder);
builder.SetupWithoutStarting();
var family = args.Length <= 1 ? StudioTheme.UiFont : new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
var firstWeight = args.Length == 0 ? 400 : int.Parse(args[0]);
var warm = new TextBlock { Text = "字体缓存 Abc123", FontFamily = family, FontWeight = (FontWeight)firstWeight };
warm.Measure(Size.Infinity);
if (args.Skip(1).Contains("toolbar-raster"))
{
    var heading = new StackPanel { Spacing = 1 };
    heading.Children.Add(new NativeCssTextBlock
    {
        Text = "模板预设", FontFamily = family, FontWeight = (FontWeight)760, FontSize = 13,
        Height = 14.296875, LineHeight = 14.296875, Foreground = Brush.Parse("#1F2937")
    });
    var subtitle = new NativeCssTextBlock
    {
        Text = "统一海报模板", FontFamily = family, FontSize = 11,
        Height = 12.09375, LineHeight = 12.09375, Foreground = Brush.Parse("#7B8492")
    };
    heading.Children.Add(subtitle);
    var bounds = new Rect(0, 0, 120, 44);
    heading.Measure(bounds.Size);
    heading.Arrange(bounds);
    using var bitmap = new RenderTargetBitmap(new PixelSize(240, 88), new Vector(192, 192));
    bitmap.Render(subtitle);
    using var output = new MemoryStream();
    bitmap.Save(output);
    var run = subtitle.TextLayout.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>().First();
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        renderedFamily = run.GlyphRun.GlyphTypeface.FamilyName,
        declaredWeight = (int)subtitle.FontWeight,
        advance = subtitle.TextLayout.WidthIncludingTrailingWhitespace,
        rasterHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(output.ToArray()))
    }));
    return;
}
if (cropMode)
    System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
var globalBold = cropMode ? new Typeface(family, FontStyle.Normal, FontWeight.Bold).GlyphTypeface : null;
var media = Enumerable.Range(0, 4).Select(i => new WMWorkspaceMedia { Id = i.ToString(), DisplayName = "fixture.jpg", OriginalReference = "never-read.jpg", Artifact = new WMImageArtifact { Id = i.ToString(), FilePath = "never-read.jpg" }, IsSelected = i % 2 == 0 }).ToArray();
var strip = new DesktopMediaStrip(); strip.Present(media, "0", _ => null);
var crop = cropMode ? new CropControls() : null;
crop?.Present(new WMCropSettings { StraightenDegrees = 17.2 },600,400);
var window = new Window { Width = cropMode ? 340 : 274, Height = cropMode ? 820 : 220, Content = cropMode ? crop : strip }; window.Show(); window.UpdateLayout();
try
{
    var text = (cropMode ? crop!.GetVisualDescendants() : strip.GetVisualDescendants()).OfType<TextBlock>().Single(control => AutomationProperties.GetAutomationId(control) == (cropMode ? "crop-angle-output" : "desktop-media-count"));
    var runs = text.TextLayout.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>().Select(run => new { family = run.GlyphRun.GlyphTypeface.FamilyName, weight = (int)run.GlyphRun.GlyphTypeface.Weight, width = run.Size.Width }).ToArray();
    if (!cropMode) Console.WriteLine(JsonSerializer.Serialize(new { firstWeight, text = text.Text, declaredWeight = (int)text.FontWeight, width = text.TextLayout.WidthIncludingTrailingWhitespace, height = text.TextLayout.Height, runs }));
    else
    {
        var width = text.TextLayout.WidthIncludingTrailingWhitespace;var height = text.TextLayout.Height;
        var same = ReferenceEquals(globalBold,new Typeface(family,FontStyle.Normal,FontWeight.Bold).GlyphTypeface);
        window.Content = null; FontManager.Current.RemoveFontCollection(new Uri("fonts:watermark-css-system-style"));
        var original = new TextBlock { Text="17.2°",FontFamily=family,FontWeight=FontWeight.Bold,FontSize=9 };
        original.Measure(new Size(100,50));original.Arrange(new Rect(0,0,100,50));using var raster = new global::Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(100,50));raster.Render(original);
        Console.WriteLine(JsonSerializer.Serialize(new { firstWeight,text=text.Text,declaredWeight=(int)text.FontWeight,width,height,runs,globalFaceUnchanged=same,globalFaceUsableAfterRemoval=ReferenceEquals(globalBold,new Typeface(family,FontStyle.Normal,FontWeight.Bold).GlyphTypeface) }));
    }
}
finally { window.Close(); }

public sealed class ProbeApp : Application
{
    public override void Initialize() => Styles.Add(new StyleInclude(new Uri("avares://Watermark.Avalonia/")) { Source = new Uri("avares://Watermark.NativeUI/NativeTheme.axaml") });
}
