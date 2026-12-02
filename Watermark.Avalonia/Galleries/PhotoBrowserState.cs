using System.Text.Json.Serialization;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed record PhotoBrowserState(PhotoListOptions Ordering, bool InfoOpen, bool Histogram, Dictionary<string, PhotoNotes> Notes, string[]? CollapsedSections = null, PhotoGridAppearance? Grid = null)
{
    public static PhotoBrowserState Empty() => new(new(), false, false, new(PhotoGalleryCatalog.Paths));

    public PhotoBrowserState WithNote(string path, PhotoNotes? value)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        if (value is null) notes.Remove(path); else notes[path] = value;
        return this with { Notes = notes };
    }

    public PhotoBrowserState WithoutNotes(IEnumerable<string> paths)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        foreach (var path in paths) notes.Remove(path);
        return this with { Notes = notes };
    }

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
            Notes = new(Notes ?? [], PhotoGalleryCatalog.Paths)
        };
    }
}

[JsonSerializable(typeof(PhotoBrowserState))]
internal partial class PhotoBrowserJson : JsonSerializerContext;
