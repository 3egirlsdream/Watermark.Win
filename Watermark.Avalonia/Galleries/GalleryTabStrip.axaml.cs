using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal enum GalleryTabKind { Gallery, Favorites, Tag }

internal sealed record GalleryTab(string Id, string Name, GalleryTabKind Kind)
{
    public static GalleryTab FromGallery(PhotoGallery gallery) => new(gallery.Id, gallery.Name, GalleryTabKind.Gallery);
    public static GalleryTab Favorites { get; } = new("", "我的收藏", GalleryTabKind.Favorites);
    public static GalleryTab FromTag(string tag) => new(tag, tag, GalleryTabKind.Tag);

    public bool Matches(PhotoNotes notes) => Kind == GalleryTabKind.Favorites ? notes.Favorite
        : Kind == GalleryTabKind.Tag && notes.HasTag(Id);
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
        ItemTemplate = new FuncDataTemplate<GalleryTab>((tab, _) =>
        {
            if (tab is null) return null;
            var label = new TextBlock { Text = tab.Name, TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 168, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(label, tab.Name);
            if (tab.Kind == GalleryTabKind.Gallery) return label;
            var icon = new PhosphorIcon(tab.Kind == GalleryTabKind.Favorites ? "heart" : "tag")
                { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { icon, label } };
        });
    }

    public void UpdateTabs(PhotoGallery[] galleries, string[] tags, GalleryTab? selected)
    {
        GalleryTab[] tabs = [.. galleries.Select(GalleryTab.FromGallery), GalleryTab.Favorites, .. tags.Select(GalleryTab.FromTag)];
        if (!Items.OfType<GalleryTab>().SequenceEqual(tabs))
        {
            CloseMenus();
            ItemsSource = tabs;
        }
        SelectedItem = selected;
    }

    public void CloseMenus() => openMenu?.Close();

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        if (container is not TabStripItem tabItem || item is not GalleryTab tab) return;
        tabItem.Classes.Set("photo-tag", tab.Kind == GalleryTabKind.Tag);
        tabItem.Classes.Set("favorites", tab.Kind == GalleryTabKind.Favorites);
        if (tab.Kind != GalleryTabKind.Gallery || tabItem.ContextMenu is not null) return;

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
        if (container is TabStripItem { ContextMenu: { } menu } tabItem)
        {
            menu.Close();
            menu.ItemsSource = null;
            tabItem.ContextMenu = null;
        }
        base.ClearContainerForItemOverride(container);
    }
}
