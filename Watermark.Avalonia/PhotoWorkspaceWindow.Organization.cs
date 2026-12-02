using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private IReadOnlyList<Control> OrganizationCommands((GalleryFile File, WMWorkspaceMedia? Media)[] targets, Func<bool> current,
        string detailsId)
    {
        var known = new Dictionary<string, PhotoNotes>(PhotoGalleryCatalog.Paths);
        var missing = new List<(GalleryFile File, WMWorkspaceMedia? Media)>();
        foreach (var (file, media) in targets)
        {
            var value = browser.Notes.GetValueOrDefault(file.Path);
            if (value is null && media is null) value = photoMetadata.Cached(file)?.EmbeddedNotes;
            if (value is null && media is not null && (media.Artifact.Metadata is not null || file.Length < 0))
                value = WorkspaceMetadata(media).EmbeddedNotes;
            if (value is null) missing.Add((file, media));
            known[file.Path] = value ?? new PhotoNotes();
        }
        Task<Dictionary<string, PhotoNotes>>? loading = null;
        Task<Dictionary<string, PhotoNotes>> Originals() => loading ??= missing.Count == 0 ? Task.FromResult(known) : Task.Run(() =>
        {
            var originals = new Dictionary<string, PhotoNotes>(known, PhotoGalleryCatalog.Paths);
            foreach (var (file, media) in missing)
                originals[file.Path] = ReadPhotoMetadata(file, media, default, includeTags: false).EmbeddedNotes;
            return originals;
        });

        async Task Edit(Func<PhotoNotes, PhotoNotes> change)
        {
            if (!current()) return;
            var originals = await Originals();
            if (!current()) return;
            EditPhotoNotes(originals, change);
        }

        var allFavorite = known.Values.All(n => n.Favorite);
        var favorite = MoreCommand(allFavorite ? "取消收藏" : "收藏", "heart", () => Edit(n => n with { Favorite = !allFavorite }));
        var rating = MoreCommand("评分", "star");
        foreach (var stars in new[] { 0, 5, 4, 3, 2, 1 })
        {
            var item = MoreCommand(stars == 0 ? "清除评分" : $"{stars} 星", "star", () => Edit(n => n with { Rating = stars }));
            item.ToggleType = MenuItemToggleType.Radio;
            item.IsChecked = missing.Count == 0 && known.Values.All(n => n.Rating == stars);
            item.Tag = stars;
            rating.Items.Add(item);
        }
        if (missing.Count > 0)
            rating.SubmenuOpened += async (_, _) => await RunAsync(async () =>
            {
                var originals = await Originals();
                if (!current()) return;
                foreach (var item in rating.Items.OfType<MenuItem>())
                    item.IsChecked = originals.Values.All(n => n.Rating == (int)item.Tag!);
            });

        var pick = MoreCommand("选片", "flag");
        foreach (var (value, label) in PhotoPickOptions.Choices)
        {
            var item = MoreCommand(label, "flag", () => Edit(n => n with { Pick = value }));
            item.Icon = PhotoPickOptions.Icon(value);
            item.ToggleType = MenuItemToggleType.Radio;
            item.IsChecked = known.Values.All(n => n.Pick == value);
            pick.Items.Add(item);
        }
        var tags = MoreCommand("标签", "tag");
        foreach (var tag in browser.TagLibrary)
        {
            var assigned = known.Values.All(n => n.HasTag(tag));
            var item = MoreCommand(tag, "tag", () => Edit(n => n.SetTag(tag, !assigned)));
            item.ToggleType = MenuItemToggleType.CheckBox;
            item.IsChecked = assigned;
            tags.Items.Add(item);
        }
        if (tags.Items.Count > 0) tags.Items.Add(new Separator());
        tags.Items.Add(MoreCommand("添加标签…", "plus", () =>
        {
            if (current())
            {
                _ = ShowFileMetadataAsync(detailsId);
                details.FocusTagEditorWhenReady();
            }
            return Task.CompletedTask;
        }));
        return [favorite, rating, pick, tags];
    }

    private void EditPhotoNotes(IReadOnlyDictionary<string, PhotoNotes> originals, Func<PhotoNotes, PhotoNotes> change)
    {
        details.CommitNotes();
        UpdateBrowser(state => state.EditNotes(originals, change));
        foreach (var path in originals.Keys) details.SyncMarks(path, browser.Notes[path]);
        RefreshPhotoOrganization();
    }

    private string[] MarkedPaths(GalleryTab tab) =>
        browser.Notes.Where(pair => tab.Matches(pair.Value)).Select(pair => pair.Key).ToArray();

    private void RefreshPhotoOrganization()
    {
        details.SetKnownTags(browser.TagLibrary);
        SyncGalleryTabs();
        presentedFiles = null;
        if (activeTab is { Kind: not GalleryTabKind.Gallery } tab)
        {
            var paths = MarkedPaths(tab);
            if (!markedPaths.SequenceEqual(paths, PhotoGalleryCatalog.Paths))
            {
                _ = RunAsync(() => ReloadGalleryAsync(paths));
                return;
            }
        }
        if (ShowingGalleryFiles) PresentGalleryFiles();
        else { mediaSignature = null; if (!closing && !closed) Refresh(); }
    }
}
