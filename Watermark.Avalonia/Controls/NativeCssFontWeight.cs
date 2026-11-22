using Avalonia.Media;
using System.Collections.Concurrent;
using SkiaSharp;

namespace Watermark.Avalonia.Controls;

/// <summary>CSS weight matching against installed faces, without synthesizing a second bold version of an already bold face.</summary>
public static class NativeCssFontWeight
{
    private static readonly ConcurrentDictionary<string, FontWeight[]> SystemWeights = new(StringComparer.OrdinalIgnoreCase);
    public static Typeface SystemTypeface(FontFamily families, FontWeight requested)
    {
        var manager = FontManager.Current;
        foreach (var name in families.FamilyNames.Append(manager.DefaultFontFamily.Name))
        {
            var weights = SystemWeights.GetOrAdd(name, static family =>
            {
                using var styles = SKFontManager.Default.GetFontStyles(family); var values = new List<FontWeight>();
                for (var i = 0; i < styles.Count; i++)
                {
                    using var style = styles[i];
                    if (style.Slant == SKFontStyleSlant.Upright && style.Width == (int)SKFontStyleWidth.Normal) values.Add((FontWeight)style.Weight);
                }
                return values.Distinct().ToArray();
            });
            if (weights.Length > 0)
            {
                var chosen = Match(weights, requested);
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
