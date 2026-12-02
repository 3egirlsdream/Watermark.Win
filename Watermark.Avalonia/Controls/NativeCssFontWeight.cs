using Avalonia.Media;
using System.Collections.Concurrent;
using SkiaSharp;

namespace Watermark.Avalonia.Controls;

/// <summary>CSS weight matching for the embedded UI font and installed fallback faces.</summary>
public static class NativeCssFontWeight
{
    private readonly record struct SystemFace(FontWeight CssWeight, FontWeight NativeWeight);
    private static readonly ConcurrentDictionary<string, SystemFace[]> SystemFaces = new(StringComparer.OrdinalIgnoreCase);
    public static Typeface SystemTypeface(FontFamily families, FontWeight requested)
    {
        var manager = FontManager.Current;
        var hasEmbeddedUiFont = manager.DefaultFontFamily == WindowsUiFont.Family;
        foreach (var name in families.FamilyNames.Append(manager.DefaultFontFamily.Name))
        {
            if (hasEmbeddedUiFont && name is "MiSans" or "System Font" or FontFamily.DefaultFontFamilyName)
                return new Typeface(WindowsUiFont.Family, FontStyle.Normal, requested);

            var faces = SystemFaces.GetOrAdd(name, static family =>
            {
                using var styles = SKFontManager.Default.GetFontStyles(family); var values = new List<SystemFace>();
                for (var i = 0; i < styles.Count; i++)
                {
                    using var style = styles[i];
                    if (style.Slant != SKFontStyleSlant.Upright || style.Width != (int)SKFontStyleWidth.Normal) continue;
                    var nativeWeight = (FontWeight)style.Weight;
                    // Legacy system families can name a 330 face "Regular". Browsers
                    // select that face for normal text, while Avalonia's nearest-cache
                    // search can select an already cached Medium face instead.
                    var regular = string.Equals(styles.GetStyleName(i), "Regular", StringComparison.OrdinalIgnoreCase);
                    var cssWeight = regular && style.Weight is >= 300 and < 400 ? FontWeight.Normal : nativeWeight;
                    values.Add(new SystemFace(cssWeight, nativeWeight));
                }
                return values.Distinct().ToArray();
            });
            if (faces.Length > 0)
            {
                var matched = Match(faces.Select(face => face.CssWeight), requested);
                var chosen = faces.First(face => face.CssWeight == matched).NativeWeight;
                // A regular-only family still needs faux bold; do not embolden an existing bold face a second time.
                if ((int)chosen < 600 && (int)requested >= 600) chosen = FontWeight.Bold;
                return new Typeface(new FontFamily(name), FontStyle.Normal, chosen);
            }
        }
        return new Typeface(families, FontStyle.Normal, requested);
    }
    public static FontWeight Match(IEnumerable<FontWeight> available, FontWeight requested)
    {
        var weights = available.Distinct().OrderBy(x => (int)x).ToArray();
        if (weights.Length == 0) throw new ArgumentException("字体没有可用字重。", nameof(available));
        var target = (int)requested;
        IEnumerable<FontWeight> preference = target switch
        {
            < 400 => weights.Where(x => (int)x <= target).Reverse().Concat(weights.Where(x => (int)x > target)),
            <= 500 => weights.Where(x => (int)x >= target && (int)x <= 500)
                .Concat(weights.Where(x => (int)x < target).Reverse()).Concat(weights.Where(x => (int)x > 500)),
            _ => weights.Where(x => (int)x >= target).Concat(weights.Where(x => (int)x < target).Reverse())
        };
        return preference.First();
    }
}
