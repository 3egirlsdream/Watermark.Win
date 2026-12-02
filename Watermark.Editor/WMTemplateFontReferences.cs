using Watermark.Shared.Models;

namespace Watermark.Editor;

/// <summary>Every font resource in a template, including EXIF fragment overrides.</summary>
public sealed record WMTemplateFontReference(Func<string?> Read, Action<string> Write);

public static class WMTemplateFontReferences
{
    public static IEnumerable<WMTemplateFontReference> Enumerate(WMCanvas canvas)
    {
        foreach (var text in Global.EnumerateControls(canvas).OfType<WMText>())
        {
            yield return new(() => text.FontFamily, value => text.FontFamily = value);
            foreach (var fragment in text.Exifs)
                foreach (var style in new[] { fragment.PrefixStyle, fragment.ValueStyle, fragment.SuffixStyle })
                    yield return new(() => style.FontFamily, value => style.FontFamily = value);
        }
    }
}
