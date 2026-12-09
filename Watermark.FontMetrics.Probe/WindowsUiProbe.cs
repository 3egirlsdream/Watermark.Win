using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

internal static class WindowsUiProbe
{
    public static void Run(string scenario, string[] arguments)
    {
        var builder = AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
        WindowsUiFonts.Configure(builder).SetupWithoutStarting();

        object result = scenario switch
        {
            "embedded-windows" => MeasureEmbeddedFaces(),
            "layer-tabs" => arguments.Select(MeasureLayerTabStops).ToArray(),
            "multi-hint" => MeasureHintWrapping(arguments.Select(width => int.Parse(width, CultureInfo.InvariantCulture)).ToArray()),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        Console.WriteLine(JsonSerializer.Serialize(result));
    }

    private static object MeasureEmbeddedFaces()
    {
        var source = new Uri($"avares://{typeof(App).Assembly.GetName().Name}/Assets/WindowsFonts");
        var manager = FontManager.Current;
        var weights = new[] { FontWeight.Normal, FontWeight.Medium, FontWeight.SemiBold, FontWeight.Bold };
        var faces = weights.Select(weight => Resolve(FontFamily.Default, weight)).ToArray();
        var legacy = new FontFamily("MiSans, OPPO Sans, Segoe UI");
        bool reusesFaces = true;
        for (var index = 0; index < 128; index++)
        {
            var weighted = NativeCssFontWeight.SystemTypeface(legacy, (FontWeight)(650 + index));
            reusesFaces &= ReferenceEquals(faces[0], Resolve(StudioTheme.UiFont, FontWeight.Normal))
                && ReferenceEquals(faces[1], Resolve(legacy, FontWeight.Medium))
                && ReferenceEquals(faces[2], Resolve(StudioTheme.UiFont, (FontWeight)550))
                && weighted.FontFamily == WindowsUiFont.Family
                && ReferenceEquals(faces[3], Resolve(weighted.FontFamily, weighted.Weight));
        }

        return new
        {
            defaultFamily = manager.DefaultFontFamily.ToString(),
            files = AssetLoader.GetAssets(source, null).Select(uri => Path.GetFileName(uri.AbsolutePath)).Order().ToArray(),
            faces = faces.Select(face => new { family = face.FamilyName, weight = (int)face.Weight, hasCjkGlyph = face.CharacterToGlyphMap.TryGetGlyph('影', out _) }).ToArray(),
            reusesFaces
        };

        GlyphTypeface Resolve(FontFamily family, FontWeight weight) => manager.TryGetGlyphTypeface(new Typeface(family, weight: weight), out var face)
            ? face
            : throw new InvalidOperationException($"Cannot resolve {family} at weight {weight}.");
    }

    private static object MeasureLayerTabStops(string name)
    {
        const string id = "PROBE-LAYER";
        var canvas = new WMCanvas
        {
            LayoutSchemaVersion = 2,
            Children = [new WMLine { ID = id, Name = name, PNode = new(0, "0"), Style = new() { Position = WMPosition.Absolute } }]
        };
        using var tree = new DesignerLayerTree();
        tree.Present(WMTemplateEditorState.Create(canvas));
        var window = new Window { Content = tree, Width = 320, Height = 300 };
        window.Show();
        try
        {
            tree.BeginRename(id);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var presenter = tree.GetVisualDescendants().OfType<LayerRenameTextPresenter>().Single();
            return new
            {
                name = presenter.Text,
                firstTabStop = presenter.TextLayout.HitTestTextPosition(name.IndexOf('\t') + 1).X,
                width = presenter.TextLayout.WidthIncludingTrailingWhitespace
            };
        }
        finally { window.Close(); }
    }

    private static int[][] MeasureHintWrapping(int[] widths)
    {
        var view = new MultiFrameControls();
        view.Present(new WMWorkspaceState());
        var window = new Window { Content = view, Width = widths[0], Height = 480 };
        window.Show();
        try
        {
            var hint = view.GetVisualDescendants().OfType<TextBlock>()
                .Single(item => AutomationProperties.GetAutomationId(item) == "multi-hint");
            return widths.Select(width =>
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var end = 0;
                return hint.TextLayout.TextLines.Select(line =>
                {
                    var text = string.Concat(line.TextRuns.Select(run => run.Text.ToString())).TrimEnd('\n', '\r');
                    end += text.Length;
                    return end;
                }).ToArray();
            }).ToArray();
        }
        finally { window.Close(); }
    }
}
