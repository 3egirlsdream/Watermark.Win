using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;

namespace Watermark.MobileUI.Gallery;

public sealed class MobilePhotoBrowserStateStore(string rootDir)
{
    private static readonly MobilePhotoNoteRecord EmptyNote = new(false, 0, []);
    private readonly MobileAtomicJsonStore<MobilePhotoBrowserStateRecord> store = new(
        Path.Combine(rootDir, "mobile-browser-state.json"), MobileJsonContext.Default.MobilePhotoBrowserStateRecord,
        () => new(null, 3, nameof(PhotoSort.Added), false, nameof(PhotoGroup.None), [], []));

    public Task<MobilePhotoBrowserStateRecord> ReadAsync(CancellationToken ct = default) => store.ReadAsync(ct);
    public static string GetNoteKey(MobilePhotoEntry entry) =>
        entry.IsExternal && entry.VolumeId is { } volume ? MobileGalleryCatalog.ExternalEntryId(volume, entry.RelativePath) : entry.EntryId;

    public static MobilePhotoNoteRecord GetNote(MobilePhotoBrowserStateRecord state, MobilePhotoEntry entry) =>
        state.Notes.GetValueOrDefault(GetNoteKey(entry)) ?? EmptyNote;

    public Task<MobilePhotoBrowserStateRecord> ToggleFavoriteAsync(MobilePhotoEntry entry, CancellationToken ct = default) =>
        UpdateNoteAsync(entry, note => note with { Favorite = !note.Favorite }, ct);

    public Task<MobilePhotoBrowserStateRecord> SetRatingAsync(MobilePhotoEntry entry, int rating, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rating, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rating, 5);
        return UpdateNoteAsync(entry, note => note with { Rating = rating }, ct);
    }

    public Task<MobilePhotoBrowserStateRecord> ToggleTagAsync(MobilePhotoEntry entry, string tag, CancellationToken ct = default)
    {
        tag = tag.Trim();
        if (tag.Length == 0) throw new ArgumentException("请输入标签名称。", nameof(tag));
        return UpdateNoteAsync(entry, note => note with
        {
            Tags = note.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)
                ? note.Tags.Where(value => !StringComparer.OrdinalIgnoreCase.Equals(value, tag)).ToArray() : [.. note.Tags, tag]
        }, ct);
    }

    public Task<MobilePhotoBrowserStateRecord> SaveColorRecipeAsync(MobilePhotoEntry entry, string? json, CancellationToken ct = default) =>
        UpdateNoteAsync(entry, note => note with { ColorRecipeJson = json }, ct);

    public async Task<string?> GetColorRecipe(MobilePhotoEntry entry, CancellationToken ct = default) =>
        GetNote(await ReadAsync(ct).ConfigureAwait(false), entry).ColorRecipeJson;

    public Task<MobilePhotoBrowserStateRecord> SetActiveGalleryAsync(string galleryId, CancellationToken ct = default) =>
        store.UpdateAsync(state => state with { ActiveGalleryId = galleryId }, ct);

    public Task<MobilePhotoBrowserStateRecord> SetViewOptionsAsync(int gridColumns, PhotoListOptions options, CancellationToken ct = default)
    {
        if (gridColumns is not (0 or 3 or 4)) throw new ArgumentOutOfRangeException(nameof(gridColumns));
        return store.UpdateAsync(state => state with
        {
            GridColumns = gridColumns, SortField = options.Sort.ToString(),
            SortDescending = options.Descending, GroupField = options.Group.ToString()
        }, ct);
    }

    public Task<MobilePhotoBrowserStateRecord> SetExternalCheckedAsync(MobilePhotoEntry entry, bool checkedValue, CancellationToken ct = default)
    {
        if (!entry.IsExternal || entry.VolumeId is not { } volume) throw new ArgumentException("请选择外置照片。", nameof(entry));
        var path = MobileGalleryCatalog.NormalizeRelative(entry.RelativePath);
        return store.UpdateAsync(state =>
        {
            var selected = state.ExternalCheckedByVolume.GetValueOrDefault(volume) ?? [];
            state.ExternalCheckedByVolume[volume] = checkedValue
                ? selected.Append(path).Distinct(StringComparer.Ordinal).ToArray()
                : selected.Where(value => value != path).ToArray();
            return state;
        }, ct);
    }

    internal Task<MobilePhotoBrowserStateRecord> SetExternalCheckedAsync(string volume, IEnumerable<string> paths, CancellationToken ct) =>
        store.UpdateAsync(state =>
        {
            state.ExternalCheckedByVolume[volume] = paths.Select(MobileGalleryCatalog.NormalizeRelative).Distinct(StringComparer.Ordinal).ToArray();
            return state;
        }, ct);

    public async Task<string[]> GetAllTags(CancellationToken ct = default) => GetAllTags(await ReadAsync(ct).ConfigureAwait(false));
    public static string[] GetAllTags(MobilePhotoBrowserStateRecord state) => state.Notes.Values.SelectMany(note => note.Tags)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    private Task<MobilePhotoBrowserStateRecord> UpdateNoteAsync(MobilePhotoEntry entry,
        Func<MobilePhotoNoteRecord, MobilePhotoNoteRecord> update, CancellationToken ct) =>
        UpdateNotesAsync([entry], update, ct);

    internal Task<MobilePhotoBrowserStateRecord> UpdateNotesAsync(IReadOnlyList<MobilePhotoEntry> entries,
        Func<MobilePhotoNoteRecord, MobilePhotoNoteRecord> update, CancellationToken ct) => store.UpdateAsync(state =>
    {
        foreach (var key in entries.Select(GetNoteKey).Distinct(StringComparer.Ordinal))
            state.Notes[key] = update(state.Notes.GetValueOrDefault(key) ?? EmptyNote);
        return state;
    }, ct);
}
