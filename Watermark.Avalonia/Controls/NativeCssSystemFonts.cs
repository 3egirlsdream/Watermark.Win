using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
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
                collection=new Collection();manager.AddFontCollection(collection);Collections.Add(manager,collection);
            }
            return collection.Register(family);
        }
    }

    // A separate collection uses the public platform lookup, preserving requested
    // bold/italic simulation. It never warms or changes the system collection.
    private sealed class Collection : IFontCollection
    {
        private readonly object gate=new();
        private readonly Dictionary<string,FontFamily> aliases=new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(string Family,FontStyle Style,FontWeight Weight,FontStretch Stretch),IGlyphTypeface> faces=new();
        private readonly Dictionary<(FontStyle Style,FontWeight Weight,FontStretch Stretch),FontManager> styleManagers=new();
        private IFontManagerImpl? platform;
        private bool disposed;
        public Uri Key{get;}=new("fonts:watermark-css-system-style");
        public int Count{get{lock(gate)return aliases.Count;}}
        public FontFamily this[int index]{get{lock(gate)return aliases.Values.ElementAt(index);}}
        public void Initialize(IFontManagerImpl fontManager)=>platform=fontManager;
        public FontFamily Register(string family)
        {
            lock(gate)
            {
                if(!aliases.TryGetValue(family,out var alias)){alias=new FontFamily($"{Key}#{family}");aliases.Add(family,alias);}
                return alias;
            }
        }
        public bool TryGetGlyphTypeface(string familyName,FontStyle style,FontWeight weight,FontStretch stretch,[NotNullWhen(true)] out IGlyphTypeface? glyphTypeface)
        {
            lock(gate)
            {
                glyphTypeface=null;if(disposed||platform is null)return false;
                var key=(familyName,style,weight,stretch);
                if(faces.TryGetValue(key,out glyphTypeface))return true;
                var styleKey=(style,weight,stretch);
                // Each requested style has an isolated, reused system cache. A
                // previously matched Medium face cannot stand in for Bold.
                if(!styleManagers.TryGetValue(styleKey,out var manager)){manager=new FontManager(platform);styleManagers.Add(styleKey,manager);}
                if(!manager.TryGetGlyphTypeface(new Typeface(familyName,style,weight,stretch),out glyphTypeface))return false;
                faces.Add(key,glyphTypeface);return true;
            }
        }
        public bool TryMatchCharacter(int codepoint,FontStyle fontStyle,FontWeight fontWeight,FontStretch fontStretch,string? familyName,CultureInfo? culture,out Typeface typeface)
        {
            typeface=default;
            if(familyName is null||!TryGetGlyphTypeface(familyName,fontStyle,fontWeight,fontStretch,out var face)||!face.TryGetGlyph((uint)codepoint,out _))return false;
            typeface=new Typeface(Register(familyName),fontStyle,fontWeight,fontStretch);return true;
        }
        public IEnumerator<FontFamily> GetEnumerator(){lock(gate)return aliases.Values.ToList().GetEnumerator();}
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()=>GetEnumerator();
        public void Dispose()
        {
            lock(gate){if(disposed)return;disposed=true;foreach(var manager in styleManagers.Values)((IDisposable)manager).Dispose();styleManagers.Clear();faces.Clear();aliases.Clear();}
        }
    }
}
