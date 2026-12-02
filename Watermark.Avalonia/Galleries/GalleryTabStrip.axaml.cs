using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal enum GalleryTabKind { Gallery, Favorites, Tag }

internal sealed record GalleryTab(string Id, string Name, GalleryTabKind Kind, bool External = false, bool Offline = false)
{
    public static GalleryTab FromGallery(PhotoGallery gallery) => new(gallery.Id, gallery.Name, GalleryTabKind.Gallery, gallery.External is not null);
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

    private static readonly IBrush FavoriteIconBrush = StudioTheme.Brush("#D1344B");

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
            ToolTip.SetTip(label, tab.Offline ? $"{tab.Name}（离线）" : tab.Name);
            if (tab.Kind == GalleryTabKind.Gallery && !tab.External) return label;
            var isFav = tab.Kind == GalleryTabKind.Favorites;
            var icon = new PhosphorIcon(tab.External ? "hard-drive" : isFav ? "heart" : "tag")
                { Width = isFav ? 13 : 12.5, Height = isFav ? 13 : 12.5, VerticalAlignment = VerticalAlignment.Center };
            if (isFav) TextElement.SetForeground(icon, FavoriteIconBrush);
            else if (tab.External) TextElement.SetForeground(icon, tab.Offline ? StudioTheme.Warning : StudioTheme.Success);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { icon, label } };
            if (tab.Offline)
            {
                row.Children.Add(new Border
                {
                    Background = StudioTheme.WarningSoft,
                    CornerRadius = new global::Avalonia.CornerRadius(999),
                    Padding = new global::Avalonia.Thickness(5, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "离线",
                        FontSize = 10,
                        FontWeight = FontWeight.Medium,
                        Foreground = StudioTheme.Warning,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
            }
            return row;
        });
    }

    public void UpdateTabs(PhotoGallery[] galleries, string[] tags, GalleryTab? selected, Func<PhotoGallery, bool>? offline = null)
    {
        GalleryTab[] tabs = [.. galleries.Select(g => GalleryTab.FromGallery(g) with { Offline = offline?.Invoke(g) == true }), GalleryTab.Favorites, .. tags.Select(GalleryTab.FromTag)];
        if (!Items.OfType<GalleryTab>().SequenceEqual(tabs))
        {
            CloseMenus();
            ItemsSource = tabs;
        }
        SelectedItem = tabs.FirstOrDefault(t => t.Kind == selected?.Kind && t.Id == selected.Id);
    }

    public void CloseMenus() => openMenu?.Close();

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        if (container is not TabStripItem tabItem || item is not GalleryTab tab) return;
        tabItem.Classes.Set("photo-tag", tab.Kind == GalleryTabKind.Tag);
        tabItem.Classes.Set("favorites", tab.Kind == GalleryTabKind.Favorites);
        tabItem.Classes.Set("has-leading-divider", tab.Kind == GalleryTabKind.Favorites && index > 0);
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
