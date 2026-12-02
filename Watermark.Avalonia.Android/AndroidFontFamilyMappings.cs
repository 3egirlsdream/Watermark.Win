using Avalonia.Media;
using SkiaSharp;

namespace Watermark.Avalonia.Android;

/// <summary>Keep Android's registered fallback aliases when a font's internal family name is not registered.</summary>
internal static class AndroidFontFamilyMappings
{
    private static readonly Dictionary<string, FontFamily> mappings = new(StringComparer.OrdinalIgnoreCase);
    public static FontManagerOptions Options { get; } = new() { FontFamilyMappings = mappings };

    public static void Initialize()
    {
        var manager = FontManager.Current;
        var aliases = SKFontManager.Default.GetFontFamilies().Where(name => name.Contains("##fallback", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        // Unnamed Android fallback families are not enumerated. Ask the platform for its CJK faces;
        // their internal Noto names otherwise fail when Avalonia later requests a different weight.
        foreach (var (codepoint, language) in new[] { ('你', "zh-CN"), ('語', "zh-TW"), ('あ', "ja"), ('한', "ko") })
        {
            using var face = SKFontManager.Default.MatchCharacter(null, SKFontStyle.Normal, [language], codepoint);
            if (face is not null) aliases.Add(face.FamilyName);
        }
        foreach (var alias in aliases)
        {
            if (!manager.TryGetGlyphTypeface(new Typeface(alias), out var glyphs) || mappings.ContainsKey(glyphs.FamilyName)) continue;
            using var namedStyles = SKFontManager.Default.GetFontStyles(glyphs.FamilyName);
            if (namedStyles.Count == 0) mappings.TryAdd(glyphs.FamilyName, new FontFamily(alias));
        }
    }
}
