using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

internal sealed class WindowsUiFonts() : EmbeddedFontCollection(
    WindowsUiFont.Family.Key!.Source,
    new Uri($"avares://{typeof(App).Assembly.GetName().Name}/Assets/WindowsFonts"))
{
    internal static AppBuilder Configure(AppBuilder builder) => builder
        .With(new FontManagerOptions
        {
            DefaultFamilyName = WindowsUiFont.Name,
            FontFamilyMappings = new Dictionary<string, FontFamily>(StringComparer.OrdinalIgnoreCase)
            {
                ["MiSans"] = WindowsUiFont.Family,
                ["System Font"] = WindowsUiFont.Family
            }
        })
        .ConfigureFonts(manager => manager.AddFontCollection(new WindowsUiFonts()));

    public override bool TryGetGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch,
        [NotNullWhen(true)] out IGlyphTypeface? glyphTypeface)
    {
        // Match the bundled faces before Avalonia tries to reopen the entire
        // font stream to synthesize an intermediate or heavier weight.
        var bundledWeight = weight switch
        {
            <= FontWeight.Normal => FontWeight.Normal,
            <= FontWeight.Medium => FontWeight.Medium,
            <= FontWeight.SemiBold => FontWeight.SemiBold,
            _ => FontWeight.Bold
        };
        return base.TryGetGlyphTypeface(familyName, style, bundledWeight, stretch, out glyphTypeface);
    }
}
