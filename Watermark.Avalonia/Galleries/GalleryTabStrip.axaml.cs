using Avalonia.Automation;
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
    private ContextMenu? openMenu;

    public Func<GalleryTab, IReadOnlyList<Control>>? CreateTabCommands { get; set; }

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
        {
            CloseMenus();
            ItemsSource = galleries.Select(g => new GalleryTab(g.Id, g.Name)).ToArray();
        }
        SelectedIndex = Array.FindIndex(galleries, g => g.Id == selectedId);
    }

    public void CloseMenus() => openMenu?.Close();

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        if (container is not TabStripItem tabItem || tabItem.ContextMenu is not null) return;

        var menu = new ContextMenu();
        AutomationProperties.SetAutomationId(menu, "gallery-tab-context-menu");
        menu.Opening += (_, args) =>
        {
            var tab = ItemFromContainer(tabItem) as GalleryTab ?? tabItem.DataContext as GalleryTab;
            var commands = tab is null ? null : CreateTabCommands?.Invoke(tab);
            args.Cancel = commands is null || commands.Count == 0;
            if (!args.Cancel)
            {
                openMenu = menu;
                menu.ItemsSource = commands;
            }
        };
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(openMenu, menu)) openMenu = null;
            menu.ItemsSource = null;
        };
        tabItem.ContextMenu = menu;
    }

    protected override void ClearContainerForItemOverride(Control container)
    {
        if (container is TabStripItem { ContextMenu: { } menu })
        {
            menu.Close();
            menu.ItemsSource = null;
        }
        base.ClearContainerForItemOverride(container);
    }
}
