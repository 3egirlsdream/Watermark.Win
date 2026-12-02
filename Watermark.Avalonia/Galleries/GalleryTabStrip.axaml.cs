using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml;

namespace Watermark.Avalonia.Galleries;

internal sealed record GalleryTab(string Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed partial class GalleryTabStrip : TabStrip
{
    public GalleryTabStrip()
    {
        // The overview stays open until the user enters a gallery.
        SelectionMode = SelectionMode.Single;
        AvaloniaXamlLoader.Load(this);
    }

    public void UpdateTabs(PhotoGallery[] galleries, string? selectedId)
    {
        // Folder scans can update the catalog without changing any visible tab.
        if (!Items.OfType<GalleryTab>().Select(t => (t.Id, t.Name)).SequenceEqual(galleries.Select(g => (g.Id, g.Name))))
            ItemsSource = galleries.Select(g => new GalleryTab(g.Id, g.Name)).ToArray();
        SelectedIndex = Array.FindIndex(galleries, g => g.Id == selectedId);
    }
}
