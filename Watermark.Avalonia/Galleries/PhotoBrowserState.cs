using System.Text.Json.Serialization;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed record PhotoBrowserState(PhotoListOptions Ordering, bool InfoOpen, bool Histogram, Dictionary<string, PhotoNotes> Notes, string[]? CollapsedSections = null, PhotoGridAppearance? Grid = null)
{
    public string[] TagLibrary { get; init; } = [];
    public static PhotoBrowserState Empty() => new(new(), false, false, new(PhotoGalleryCatalog.Paths));

    public PhotoBrowserState WithNote(string path, PhotoNotes? value)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        if (value is null) notes.Remove(path); else notes[path] = value;
        return this with { Notes = notes, TagLibrary = MergeTags(TagLibrary, value?.Tags ?? []) };
    }

    public PhotoBrowserState RemoveNotes(IEnumerable<string> paths)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        var changed = false;
        foreach (var path in paths) changed |= notes.Remove(path);
        return changed ? this with { Notes = notes } : this;
    }

    public PhotoBrowserState EditNotes(IReadOnlyDictionary<string, PhotoNotes> originals, Func<PhotoNotes, PhotoNotes> edit)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        foreach (var (path, original) in originals)
            notes[path] = edit(notes.GetValueOrDefault(path) ?? original);
        return this with { Notes = notes, TagLibrary = MergeTags(TagLibrary, originals.Keys.SelectMany(path => notes[path].Tags)) };
    }

    private static string[] MergeTags(IEnumerable<string> existing, IEnumerable<string> added) =>
        existing.Concat(added).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    public PhotoBrowserState Normalize()
    {
        var options = Ordering ?? new PhotoListOptions();
        return this with
        {
            Ordering = options with
            {
                Sort = Enum.IsDefined(options.Sort) ? options.Sort : PhotoSort.Added,
                Group = Enum.IsDefined(options.Group) ? options.Group : PhotoGroup.None
            },
            Grid = (Grid ?? new PhotoGridAppearance()).Normalize(),
            Notes = new(Notes ?? [], PhotoGalleryCatalog.Paths),
            TagLibrary = MergeTags(TagLibrary ?? [], (Notes ?? []).Values.SelectMany(n => n.Tags))
        };
    }
}

[JsonSerializable(typeof(PhotoBrowserState))]
internal partial class PhotoBrowserJson : JsonSerializerContext;
