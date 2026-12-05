using System.Text.Json.Serialization;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed record GalleryColorEdit(long Length, long Modified, string RecipeJson);

internal sealed record PhotoBrowserState(PhotoListOptions Ordering, bool InfoOpen, bool Histogram, Dictionary<string, PhotoNotes> Notes, string[]? CollapsedSections = null, PhotoGridAppearance? Grid = null)
{
    public Dictionary<string, string[]> ExternalChecks { get; init; } = [];
    public string? LastSaveDirectory { get; init; }
    public bool HasSeenStartupTour { get; init; }

    public Dictionary<string, GalleryColorEdit> ColorEdits { get; init; } = new(PhotoGalleryCatalog.Paths);

    public PhotoBrowserState WithColorEdits(IReadOnlyDictionary<string, GalleryColorEdit?> changes)
    {
        var edits = new Dictionary<string, GalleryColorEdit>(ColorEdits, PhotoGalleryCatalog.Paths);
        foreach (var (key, edit) in changes)
        {
            if (edit is null) edits.Remove(key);
            else edits[key] = edit;
        }
        return this with { ColorEdits = edits };
    }

    public PhotoBrowserState SetChecks(string id, string[]? paths)
    {
        var checks = new Dictionary<string, string[]>(ExternalChecks);
        if (paths is null) checks.Remove(id); else checks[id] = paths;
        return this with { ExternalChecks = checks };
    }

    public PhotoListColumnPreferences FileList { get; init; } = new();
    public Dictionary<string, PhotoListColumnPreferences> GalleryLists { get; init; } = [];

    public PhotoListColumnPreferences ListPreferences(string? scope) =>
        scope is null ? FileList : GalleryLists.GetValueOrDefault(scope) ?? new();

    public PhotoBrowserState WithListPreferences(string? scope, Func<PhotoListColumnPreferences, PhotoListColumnPreferences> change)
    {
        if (scope is null) return this with { FileList = change(FileList) };
        var lists = new Dictionary<string, PhotoListColumnPreferences>(GalleryLists)
        {
            [scope] = change(ListPreferences(scope))
        };
        return this with { GalleryLists = lists };
    }

    public string[] TagLibrary { get; init; } = [];
    public static PhotoBrowserState Empty() => new(new(), false, false, new(PhotoGalleryCatalog.Paths));

    public PhotoBrowserState WithNote(string path, PhotoNotes? value)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        if (value is null) notes.Remove(path); else notes[path] = value;
        return this with { Notes = notes, TagLibrary = CollectTags(notes) };
    }

    public PhotoBrowserState RemoveNotes(IEnumerable<string> paths)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        var changed = false;
        var edits = new Dictionary<string, GalleryColorEdit>(ColorEdits, PhotoGalleryCatalog.Paths);
        foreach (var path in paths)
        {
            changed |= notes.Remove(path);
            changed |= edits.Remove(path);
        }
        return changed ? this with { Notes = notes, ColorEdits = edits, TagLibrary = CollectTags(notes) } : this;
    }

    public PhotoBrowserState RemapPhotos(IEnumerable<(string From, string To)> moves, IEnumerable<string> removed, bool keepExisting = false)
    {
        var notes = new Dictionary<string, PhotoNotes>(PhotoGalleryCatalog.Paths);
        var grades = new Dictionary<string, GalleryColorEdit?>(PhotoGalleryCatalog.Paths);
        foreach (var (from, to) in moves)
        {
            if ((!keepExisting || !Notes.ContainsKey(to)) && Notes.TryGetValue(from, out var note)) notes[to] = note;
            if ((!keepExisting || !ColorEdits.ContainsKey(to)) && ColorEdits.TryGetValue(from, out var grade)) grades[to] = grade;
        }
        var result = RemoveNotes(removed);
        if (notes.Count > 0) result = result.CopyNotes(notes);
        if (grades.Count > 0) result = result.WithColorEdits(grades);
        return result;
    }

    public PhotoBrowserState CopyNotes(IReadOnlyDictionary<string, PhotoNotes> additions)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        foreach (var (path, note) in additions) notes[path] = note;
        return this with { Notes = notes, TagLibrary = CollectTags(notes) };
    }

    public PhotoBrowserState EditNotes(IReadOnlyDictionary<string, PhotoNotes> originals, Func<PhotoNotes, PhotoNotes> edit)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        foreach (var (path, original) in originals)
            notes[path] = edit(notes.GetValueOrDefault(path) ?? original);
        return this with { Notes = notes, TagLibrary = CollectTags(notes) };
    }

    private static string[] CollectTags(IReadOnlyDictionary<string, PhotoNotes> notes) =>
        notes.Values.SelectMany(n => n.Tags).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    public PhotoBrowserState Normalize()
    {
        var options = Ordering ?? new PhotoListOptions();
        var notes = new Dictionary<string, PhotoNotes>(Notes ?? [], PhotoGalleryCatalog.Paths);
        return this with
        {
            Ordering = options with
            {
                Sort = Enum.IsDefined(options.Sort) ? options.Sort : PhotoSort.Added,
                Group = Enum.IsDefined(options.Group) ? options.Group : PhotoGroup.None
            },
            Grid = (Grid ?? new PhotoGridAppearance()).Normalize(),
            FileList = FileList ?? new(),
            GalleryLists = GalleryLists ?? [],
            ExternalChecks = ExternalChecks ?? [],
            ColorEdits = new(ColorEdits ?? [], PhotoGalleryCatalog.Paths),
            Notes = notes,
            TagLibrary = CollectTags(notes)
        };
    }
}

[JsonSerializable(typeof(PhotoBrowserState))]
[JsonSerializable(typeof(Dictionary<string, GalleryPhotoMetadata>), TypeInfoPropertyName = "GalleryMetadataEntries")]
internal partial class PhotoBrowserJson : JsonSerializerContext;
