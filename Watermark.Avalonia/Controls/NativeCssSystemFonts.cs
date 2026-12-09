using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform;

namespace Watermark.Avalonia.Controls;

/// <summary>Exact platform style lookup for CSS text that must avoid partial system-face cache matches.</summary>
internal static class NativeCssSystemFonts
{
    private static readonly object Gate=new();
    private static readonly ConditionalWeakTable<FontManager,Collection> Collections=new();

    public static FontFamily Resolve(FontFamily families,FontWeight weight)
    {
        var manager=FontManager.Current;
        var matchedFamily=NativeCssFontWeight.SystemTypeface(families,weight).FontFamily;
        if (matchedFamily == WindowsUiFont.Family) return matchedFamily;
        var family=matchedFamily.Name;
        lock(Gate)
        {
            if(!Collections.TryGetValue(manager,out var collection))
            {
                collection=new Collection(manager.SystemFonts);manager.AddFontCollection(collection);Collections.Add(manager,collection);
            }
            return collection.Register(family);
        }
    }

    // A separate collection uses the public platform lookup, preserving requested
    // bold/italic simulation. It never warms or changes the system collection.
    private sealed class Collection(IFontCollection systemFonts) : IFontCollection
    {
        private readonly object gate=new();
        private readonly Dictionary<string,FontFamily> aliases=new(StringComparer.OrdinalIgnoreCase);
        private bool disposed;
        public Uri Key{get;}=new("fonts:watermark-css-system-style");
        public int Count{get{lock(gate)return aliases.Count;}}
        public FontFamily this[int index]{get{lock(gate)return aliases.Values.ElementAt(index);}}
        public FontFamily Register(string family)
        {
            lock(gate)
            {
                if(!aliases.TryGetValue(family,out var alias)){alias=new FontFamily($"{Key}#{family}");aliases.Add(family,alias);}
                return alias;
            }
        }
        public bool TryGetGlyphTypeface(string familyName,FontStyle style,FontWeight weight,FontStretch stretch,[NotNullWhen(true)] out GlyphTypeface? glyphTypeface)
        {
            glyphTypeface=null;
            return !disposed && systemFonts.TryGetGlyphTypeface(familyName,style,weight,stretch,out glyphTypeface);
        }
        public bool TryGetNearestMatch(string familyName,FontStyle style,FontWeight weight,FontStretch stretch,[NotNullWhen(true)] out GlyphTypeface? glyphTypeface)
        {
            glyphTypeface=null;
            return !disposed && systemFonts.TryGetNearestMatch(familyName,style,weight,stretch,out glyphTypeface);
        }
        public bool TryCreateSyntheticGlyphTypeface(GlyphTypeface glyphTypeface,FontStyle style,FontWeight weight,FontStretch stretch,[NotNullWhen(true)] out GlyphTypeface? syntheticGlyphTypeface)
        {
            syntheticGlyphTypeface=null;
            return !disposed && systemFonts.TryCreateSyntheticGlyphTypeface(glyphTypeface,style,weight,stretch,out syntheticGlyphTypeface);
        }
        public bool TryGetFamilyTypefaces(string familyName,[NotNullWhen(true)] out IReadOnlyList<Typeface>? familyTypefaces)
        {
            familyTypefaces=null;
            return !disposed && systemFonts.TryGetFamilyTypefaces(familyName,out familyTypefaces);
        }
        public bool TryMatchCharacter(int codepoint,FontStyle fontStyle,FontWeight fontWeight,FontStretch fontStretch,string? familyName,CultureInfo? culture,out Typeface typeface)
        {
            typeface=default;
            if(disposed||familyName is null)return false;
            if((!TryGetGlyphTypeface(familyName,fontStyle,fontWeight,fontStretch,out var face)&&!TryGetNearestMatch(familyName,fontStyle,fontWeight,fontStretch,out face))||!face.CharacterToGlyphMap.TryGetGlyph(codepoint,out _))return false;
            typeface=new Typeface(Register(familyName),fontStyle,fontWeight,fontStretch);return true;
        }
        public IEnumerator<FontFamily> GetEnumerator(){lock(gate)return aliases.Values.ToList().GetEnumerator();}
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()=>GetEnumerator();
        public void Dispose()
        {
            lock(gate){if(disposed)return;disposed=true;aliases.Clear();}
        }
    }
}
