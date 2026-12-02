using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private GalleryManagerDialog? galleryManager;

    private async Task ManageGalleriesAsync(GalleryFile? source = null, string? selectedGalleryId = null)
    {
        if (!initialized || !galleryMode || galleryManager is not null || openingGalleryPhotos) return;
        HideAssetHover();
        galleryTabs.CloseMenus();
        string? open;
        try
        {
            open = await NativeDialogs.ShowInHostAsync<string>(this, ModalOverlayHost, applicationContent,
                (_, background) => galleryManager = new GalleryManagerDialog(this, background, source, selectedGalleryId));
        }
        finally { galleryManager = null; }
        if (open is not null && galleries.FirstOrDefault(g => g.Id == open) is { } gallery)
            await OpenGalleryAsync(gallery);
    }

    private sealed class GalleryManagerDialog : DesktopModalDialog<string>
    {
        private readonly PhotoWorkspaceWindow owner;
        private readonly ListBox galleryList = new();
        private readonly Grid details = new() { RowDefinitions = new("Auto,*,*"), RowSpacing = 12 };
        private readonly TextBlock title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock empty = EmptyMessage("新建图库后，可以添加文件夹或导入图片。");
        private readonly Button open;
        private readonly SourceSection folders;
        private readonly SourceSection imports;
        private readonly Border externalSummary;
        private readonly Border externalStatusPill = new() { CornerRadius = new CornerRadius(999), Padding = new Thickness(8, 2), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock externalStatusText = new() { FontSize = 11, FontWeight = FontWeight.Medium };
        private readonly TextBlock externalVolumeValue = new() { FontSize = 13, Foreground = StudioTheme.InkPrimary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock externalPathValue = new() { FontSize = 12.5, Foreground = StudioTheme.InkSecondary, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock externalCountValue = new() { FontSize = 13, Foreground = StudioTheme.InkPrimary, VerticalAlignment = VerticalAlignment.Center };
        internal PhotoGallery? SelectedGallery => galleryList.SelectedItem as PhotoGallery;

        public GalleryManagerDialog(PhotoWorkspaceWindow owner, Control background, GalleryFile? source, string? selectedGalleryId = null)
            : this(owner, background, source, selectedGalleryId, new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 12, Margin = new Thickness(16) }) { }

        private GalleryManagerDialog(PhotoWorkspaceWindow owner, Control background, GalleryFile? source, string? selectedGalleryId, Grid form)
            : base(owner, background, form, 820, "gallery-manager", "管理图库", false, () => { }, () => Task.CompletedTask)
        {
            this.owner = owner;
            var add = owner.ToolbarCommand("plus", "新建图库", owner.CreateGalleryAsync);
            var sidebar = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 8 };
            var galleryHeading = new Grid { ColumnDefinitions = new("*,Auto"), Children = { Heading("图库"), At(add, 1) } };
            sidebar.Children.Add(galleryHeading);
            ConfigureList(galleryList, "图库列表");
            galleryList.ItemTemplate = new FuncDataTemplate<PhotoGallery>((g, _) =>
            {
                if (g is null) return null;
                var isExternal = g.External is not null;
                var isOffline = owner.Offline(g);
                var icon = new PhosphorIcon(isExternal ? "hard-drive" : "images") { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
                TextElement.SetForeground(icon, !isExternal ? StudioTheme.Accent : isOffline ? StudioTheme.Warning : StudioTheme.Success);
                var name = ItemText(g.Name);
                name.FontWeight = FontWeight.Medium;
                var stats = new TextBlock
                {
                    Text = g.External is { } ext
                        ? (isOffline ? $"外置存储 · 离线 · {ext.Inventory.Length} 张" : $"外置存储 · {ext.Inventory.Length} 张")
                        : $"{g.Folders.Length} 文件夹 · {g.Files.Length} 导入",
                    FontSize = 11,
                    Foreground = isOffline ? StudioTheme.Warning : StudioTheme.InkMuted,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                var info = new StackPanel { Spacing = 2, Children = { name, stats } };
                return new Grid
                {
                    ColumnDefinitions = new("Auto,*"),
                    ColumnSpacing = 9,
                    Margin = new Thickness(2, 2),
                    Children = { icon, At(info, 1) }
                };
            });
            var galleryListGroup = new Border
            {
                Classes = { "settings-group" },
                Padding = new Thickness(4),
                Child = galleryList
            };
            Grid.SetRow(galleryListGroup, 1);
            sidebar.Children.Add(galleryListGroup);

            Task ForSelected(Func<PhotoGallery, Task> action) =>
                SelectedGallery is { } gallery ? action(gallery) : Task.CompletedTask;
            var rename = owner.ToolbarCommand("pencil", "重命名", () => ForSelected(owner.RenameGalleryAsync));
            var delete = owner.ToolbarCommand("trash", "删除图库", () => ForSelected(owner.DeleteGalleryAsync));
            var detailsHeader = new Border
            {
                Padding = new Thickness(0, 0, 0, 10),
                BorderBrush = StudioTheme.DialogDivider,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = new Grid
                {
                    ColumnDefinitions = new("*,Auto,Auto"),
                    ColumnSpacing = 4,
                    Children = { title, At(rename, 1), At(delete, 2) }
                }
            };
            details.Children.Add(detailsHeader);

            folders = owner.CreateFolderSection(_ => ForSelected(owner.AddGalleryFoldersAsync),
                (_, paths) => ForSelected(g => owner.ChangeGalleryAsync(g.Id, current => current with
                { Folders = current.Folders.Except(paths, PhotoGalleryCatalog.Paths).ToArray() })));
            imports = new SourceSection(owner, "单独导入的图片", "还没有单独导入的图片", "image-square",
                "导入图片", "file-arrow-down", _ => ForSelected(async gallery =>
                {
                    await using var selection = await owner.PickWorkspacePhotosAsync($"导入图片到「{gallery.Name}」", true);
                    if (selection?.Sources.Count > 0) await owner.ImportIntoGalleryAsync(gallery, selection.Sources, openFromOverview: false);
                }),
                "移除导入记录", (_, paths) => ForSelected(g => owner.ChangeGalleryAsync(g.Id, current => current with
                { Files = current.Files.Except(paths, PhotoGalleryCatalog.Paths).ToArray() })));
            externalStatusPill.Child = externalStatusText;
            var shield = new PhosphorIcon("shield-check") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(shield, StudioTheme.Success);
            var externalNote = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Margin = new Thickness(4, 10, 0, 0),
                Children =
                {
                    shield,
                    new TextBlock
                    {
                        Text = "外置存储图库采用只读零拷贝模式，删除图库仅清理本地选片记录与缓存，保留外置盘原图。",
                        FontSize = 11.5,
                        Foreground = StudioTheme.InkMuted,
                        TextWrapping = TextWrapping.Wrap,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            };
            var externalGroup = FKDialogChrome.CreateGroup(
                FKDialogChrome.CreateRow("连接状态", new StackPanel { Orientation = Orientation.Horizontal, Children = { externalStatusPill } }, divider: true, labelWidth: 82, compact: false),
                FKDialogChrome.CreateRow("外置设备", externalVolumeValue, divider: true, labelWidth: 82, compact: false),
                FKDialogChrome.CreateRow("扫描路径", externalPathValue, divider: true, labelWidth: 82, compact: false),
                FKDialogChrome.CreateRow("已记录照片", externalCountValue, divider: false, labelWidth: 82, compact: false));
            externalSummary = new Border
            {
                IsVisible = false,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new StackPanel { Spacing = 8, Children = { Heading("外置存储来源"), externalGroup, externalNote } }
            };
            Grid.SetRow(externalSummary, 1);
            Grid.SetRowSpan(externalSummary, 2);
            Grid.SetRow(folders, 1);
            Grid.SetRow(imports, 2);
            details.Children.Add(folders);
            details.Children.Add(imports);
            details.Children.Add(externalSummary);

            var content = new Grid { ColumnDefinitions = new("212,1,*"), ColumnSpacing = 14 };
            content.Children.Add(sidebar);
            content.Children.Add(At(new Border { Background = StudioTheme.DialogDivider }, 1));
            content.Children.Add(At(details, 2));
            content.Children.Add(At(empty, 2));
            form.Children.Add(content);
            var close = FKDialogChrome.CreateActionButton("完成", "secondary", RequestClose);
            open = FKDialogChrome.CreateActionButton("打开图库", "primary", () => Complete(SelectedGallery?.Id));
            var footer = new Border
            {
                BorderBrush = StudioTheme.DialogDivider,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(0, 12, 0, 0),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { close, open }
                }
            };
            Grid.SetRow(footer, 1);
            form.Children.Add(footer);

            galleryList.SelectionChanged += (_, _) => ShowSources();
            SetGalleries(owner.galleries, selectedGalleryId ?? owner.activeGallery?.Id);
            if (source?.SourceFolder is { } folder) folders.SelectPath(folder);
            if (source is { Imported: true }) imports.SelectPath(source.Path);
        }

        protected override Size? FrameSizeForViewport(Size viewport) => new Size(
            Math.Min(820, Math.Max(0, viewport.Width - 48)), Math.Min(580, Math.Max(0, viewport.Height - 64)));

        internal void SetGalleries(PhotoGallery[] options, string? selectedId)
        {
            galleryList.ItemsSource = options;
            SelectGallery(selectedId);
            ShowSources();
        }

        internal void SelectGallery(string? id) => galleryList.SelectedItem =
            galleryList.Items.OfType<PhotoGallery>().FirstOrDefault(g => g.Id == id) ?? galleryList.Items.OfType<PhotoGallery>().FirstOrDefault();

        private void ShowSources()
        {
            var gallery = SelectedGallery;
            open.IsEnabled = details.IsVisible = gallery is not null;
            empty.IsVisible = gallery is null;
            title.Text = gallery?.Name;
            var isExternal = gallery?.External is not null;
            folders.IsVisible = imports.IsVisible = !isExternal;
            externalSummary.IsVisible = isExternal;
            if (gallery?.External is { } ext)
            {
                var isOffline = owner.Offline(gallery);
                externalStatusPill.Background = isOffline ? StudioTheme.WarningSoft : StudioTheme.SuccessSoft;
                externalStatusText.Foreground = isOffline ? StudioTheme.Warning : StudioTheme.Success;
                externalStatusText.Text = isOffline ? "未连接（离线）" : "已连接";
                externalVolumeValue.Text = ext.Volume.Name;
                externalPathValue.Text = string.Join(Environment.NewLine, ext.Roots);
                externalCountValue.Text = $"{ext.Inventory.Length} 张";
            }
            else
            {
                folders.IsEnabled = imports.IsEnabled = true;
                folders.Show(gallery?.Folders ?? []);
                imports.Show(gallery?.Files ?? []);
            }
        }
    }

    private SourceSection CreateFolderSection(Func<SourceSection, Task> add, Func<SourceSection, string[], Task> remove) =>
        new(this, "来源文件夹", "还没有来源文件夹", "folder", "添加文件夹", "folder-open", add, "移除文件夹", remove);

    private sealed class SourceSection : Grid
    {
        private readonly string label;
        private readonly TextBlock heading;
        private readonly TextBlock hint;
        private readonly ListBox list = new() { SelectionMode = SelectionMode.Multiple };
        private readonly Button remove;

        public SourceSection(PhotoWorkspaceWindow owner, string label, string emptyText, string itemIcon, string addLabel, string addIcon,
            Func<SourceSection, Task> addPaths, string removeLabel, Func<SourceSection, string[], Task> removePaths)
        {
            this.label = label;
            RowDefinitions = new("Auto,*");
            RowSpacing = 6;
            heading = Heading(label);
            var add = owner.ToolbarCommand(addIcon, addLabel, () => addPaths(this));
            remove = owner.ToolbarCommand("minus-square", removeLabel, () =>
                list.SelectedItems is { Count: > 0 } selected ? removePaths(this, selected.OfType<string>().ToArray()) : Task.CompletedTask);
            remove.IsEnabled = false;
            Children.Add(new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 4,
                Children = { heading, At(add, 1), At(remove, 2) } });
            ConfigureList(list, label);
            list.ItemTemplate = new FuncDataTemplate<string>((path, _) =>
            {
                if (path is null) return null;
                var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
                var glyph = new PhosphorIcon(itemIcon) { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
                TextElement.SetForeground(glyph, StudioTheme.InkMuted);
                var fullPath = ItemText(path);
                fullPath.FontSize = 11;
                fullPath.Foreground = StudioTheme.InkMuted;
                var titleText = ItemText(name.Length == 0 ? path : name);
                titleText.FontWeight = FontWeight.Medium;
                var textStack = new StackPanel { Spacing = 1, Children = { titleText, fullPath } };
                var row = new Grid
                {
                    ColumnDefinitions = new("Auto,*"),
                    ColumnSpacing = 9,
                    Margin = new Thickness(2, 2),
                    Children = { glyph, At(textStack, 1) }
                };
                ToolTip.SetTip(row, path);
                return row;
            });
            list.SelectionChanged += (_, _) => remove.IsEnabled = list.SelectedItems?.Count > 0;
            hint = EmptyMessage(emptyText);
            var group = new Border { Classes = { "settings-group" }, Padding = new Thickness(4), Child = new Grid { Children = { list, hint } } };
            Grid.SetRow(group, 1);
            Children.Add(group);
        }

        internal void SelectPath(string path)
        {
            var match = list.Items.OfType<string>().FirstOrDefault(item => PhotoGalleryCatalog.Paths.Equals(item, path));
            if (match is null) return;
            list.SelectedItem = match;
            list.ScrollIntoView(match);
        }

        internal string[] Paths { get; private set; } = [];

        internal void Show(string[] paths)
        {
            heading.Text = $"{label}（{paths.Length}）";
            Paths = paths;
            list.ItemsSource = paths;
            hint.IsVisible = paths.Length == 0;
        }
    }

    private static TextBlock ItemText(string text) => new() { Text = text, FontSize = 13,
        Foreground = StudioTheme.InkPrimary, TextTrimming = TextTrimming.CharacterEllipsis };

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold,
        FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    private static TextBlock EmptyMessage(string text) => new() { Text = text, Foreground = StudioTheme.InkMuted,
        FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false };

    private static void ConfigureList(ListBox list, string label)
    {
        AutomationProperties.SetName(list, label);
        list.Background = Brushes.Transparent;
        list.BorderThickness = default;
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
    }
}
