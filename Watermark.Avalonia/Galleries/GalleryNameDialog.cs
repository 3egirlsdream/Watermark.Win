using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed class GalleryNameDialog : DesktopModalDialog<string>
{
    public GalleryNameDialog(Window owner, Control background, string title, string initial, Control? folders = null,
        ExternalStorageVolume[]? volumes = null, Func<string, Task<string[]>>? pick = null, Action<ExternalGallery?>? use = null)
        : this(owner, background, title, new Grid { RowDefinitions = new("*,Auto") }, initial, folders, volumes, pick, use) { }

    private GalleryNameDialog(Window owner, Control background, string title, Grid shell, string initial, Control? folders,
        ExternalStorageVolume[]? volumes, Func<string, Task<string[]>>? pick, Action<ExternalGallery?>? use)
        : base(owner, background, shell, folders is null ? 400 : 520, "gallery-name", title, false, () => { }, () => Task.CompletedTask)
    {
        var form = new StackPanel { Margin = new Thickness(18, 16), Spacing = 14 };
        var nameLabel = new TextBlock
        {
            Text = "图库名称",
            FontSize = 12,
            FontWeight = FontWeight.Medium,
            Foreground = StudioTheme.InkSecondary
        };
        var name = new TextBox { Text = initial, Watermark = "输入图库名称…" };
        AutomationProperties.SetName(name, "名称");
        var validSource = true;
        var save = FKDialogChrome.CreateActionButton("确定", "primary", Save, isDefault: true);

        if (volumes is { Length: > 0 } && folders is not null && use is not null && pick is not null)
        {
            var sourceLabel = new TextBlock
            {
                Text = "图库来源",
                FontSize = 12,
                FontWeight = FontWeight.Medium,
                Foreground = StudioTheme.InkSecondary
            };
            var source = new NativeSelect
            {
                ItemsSource = new[] { "本地图库（电脑文件夹）" }.Concat(volumes.Select(v => $"外置存储 · {v.Name}")).ToArray(),
                SelectedIndex = 0
            };
            AutomationProperties.SetName(source, "图库来源");
            form.Children.Add(new StackPanel { Spacing = 6, Children = { sourceLabel, source } });
            form.Children.Add(new StackPanel { Spacing = 6, Children = { nameLabel, name } });

            var selectedFolders = new List<string>();
            string? lastAutoName = null;

            var scopePillText = new TextBlock
            {
                Text = "默认整盘",
                FontSize = 10.5,
                FontWeight = FontWeight.Medium,
                Foreground = StudioTheme.Accent
            };
            var scopePill = new Border
            {
                Background = StudioTheme.AccentSoft,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 1.5),
                VerticalAlignment = VerticalAlignment.Center,
                Child = scopePillText
            };
            var scopeHint = new TextBlock
            {
                Text = "零拷贝只读浏览整个外置盘，也可点右侧指定文件夹",
                FontSize = 11,
                Foreground = StudioTheme.InkMuted,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var headerLeft = new StackPanel
            {
                Spacing = 3,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 6,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = "扫描范围",
                                FontSize = 12.5,
                                FontWeight = FontWeight.SemiBold,
                                Foreground = StudioTheme.InkPrimary,
                                VerticalAlignment = VerticalAlignment.Center
                            },
                            scopePill
                        }
                    },
                    scopeHint
                }
            };

            var resetWhole = new Button
            {
                Content = "恢复整盘",
                Classes = { "ghost", "small" },
                Height = 26,
                MinHeight = 26,
                Padding = new Thickness(8, 0),
                CornerRadius = StudioTheme.RadiusMd,
                FontSize = 12,
                Foreground = StudioTheme.InkSecondary,
                IsVisible = false
            };
            AutomationProperties.SetName(resetWhole, "恢复整盘");

            var selectIcon = new PhosphorIcon("folder-open") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(selectIcon, StudioTheme.InkSecondary);
            var selectLabel = new TextBlock { Text = "选择文件夹…", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            var select = new Button
            {
                Classes = { "secondary", "small" },
                Height = 26,
                MinHeight = 26,
                Padding = new Thickness(9, 0),
                CornerRadius = StudioTheme.RadiusMd,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { selectIcon, selectLabel }
                }
            };
            AutomationProperties.SetName(select, "选择盘内文件夹…");
            ToolTip.SetTip(select, "选择外置盘内的一个或多个文件夹（支持多次追加）");

            var headerActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { resetWhole, select }
            };
            var locationHeader = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
            locationHeader.Children.Add(headerLeft);
            Grid.SetColumn(headerActions, 1);
            locationHeader.Children.Add(headerActions);

            var folderRows = new StackPanel { Spacing = 0 };
            var folderListFrame = new Border
            {
                Background = StudioTheme.CardSurface,
                BorderBrush = StudioTheme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = StudioTheme.RadiusMd,
                ClipToBounds = true,
                Child = new ScrollViewer
                {
                    MaxHeight = 148,
                    HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                    Content = folderRows
                }
            };

            var errorText = new TextBlock
            {
                FontSize = 11.5,
                Foreground = StudioTheme.Danger,
                TextWrapping = TextWrapping.Wrap,
                IsVisible = false
            };

            var location = new Border
            {
                Classes = { "settings-group" },
                Padding = new Thickness(12, 11),
                IsVisible = false,
                Child = new StackPanel { Spacing = 10, Children = { locationHeader, folderListFrame, errorText } }
            };

            ExternalStorageVolume CurrentVolume() => volumes[source.SelectedIndex - 1];

            void ApplyExternalSelection(ExternalStorageVolume volume, IReadOnlyList<string> candidateFolders, bool forceRename = false)
            {
                var created = ExternalGallery.Create(volume, candidateFolders);
                selectedFolders.Clear();
                selectedFolders.AddRange(created.Roots);
                use(created);
                validSource = true;
                errorText.Text = "";
                errorText.IsVisible = false;

                var isWhole = created.EffectiveSubfolders.Length == 1 && created.Subfolder == ".";
                resetWhole.IsVisible = !isWhole;
                scopePillText.Text = isWhole ? "默认整盘" : $"已选 {selectedFolders.Count} 个文件夹";
                scopeHint.Text = isWhole
                    ? "零拷贝只读浏览整个外置盘，也可点右侧指定文件夹"
                    : "零拷贝只读浏览以下目录，支持多选或继续追加";
                selectLabel.Text = isWhole ? "选择文件夹…" : "追加文件夹…";
                RebuildFolderRows(volume, isWhole);

                var suggested = isWhole ? volume.Name
                    : selectedFolders.Count == 1 ? Path.GetFileName(Path.TrimEndingDirectorySeparator(selectedFolders[0]))
                    : $"{Path.GetFileName(Path.TrimEndingDirectorySeparator(selectedFolders[0]))} 等 {selectedFolders.Count} 个文件夹";
                if (forceRename || string.IsNullOrWhiteSpace(name.Text) || string.Equals(name.Text, lastAutoName, StringComparison.Ordinal))
                {
                    name.Text = suggested;
                    lastAutoName = suggested;
                }
                Validate();
            }

            void RebuildFolderRows(ExternalStorageVolume volume, bool isWhole)
            {
                folderRows.Children.Clear();
                for (var i = 0; i < selectedFolders.Count; i++)
                {
                    var folderPath = selectedFolders[i];
                    var displayName = isWhole ? $"{volume.Name}（整个磁盘）" : Path.GetFileName(Path.TrimEndingDirectorySeparator(folderPath));
                    if (string.IsNullOrWhiteSpace(displayName)) displayName = folderPath;

                    var icon = new PhosphorIcon(isWhole ? "hard-drive" : "folder")
                    {
                        Width = 14,
                        Height = 14,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    TextElement.SetForeground(icon, isWhole ? StudioTheme.Success : StudioTheme.Accent);

                    var primary = new TextBlock
                    {
                        Text = displayName,
                        FontSize = 12.5,
                        FontWeight = FontWeight.Medium,
                        Foreground = StudioTheme.InkPrimary,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    var secondary = new TextBlock
                    {
                        Text = folderPath,
                        FontSize = 11,
                        Foreground = StudioTheme.InkMuted,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    var textStack = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { primary, secondary } };

                    var rowGrid = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 8 };
                    rowGrid.Children.Add(icon);
                    Grid.SetColumn(textStack, 1);
                    rowGrid.Children.Add(textStack);

                    if (!isWhole)
                    {
                        var removeIcon = new PhosphorIcon("x") { Width = 12, Height = 12 };
                        TextElement.SetForeground(removeIcon, StudioTheme.InkMuted);
                        var remove = new Button
                        {
                            Content = removeIcon,
                            Classes = { "icon-action" },
                            Width = 24,
                            Height = 24,
                            MinWidth = 24,
                            MinHeight = 24,
                            Padding = default,
                            CornerRadius = new CornerRadius(12),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        AutomationProperties.SetName(remove, $"移除 {displayName}");
                        ToolTip.SetTip(remove, $"移除 {displayName}");
                        var capturedPath = folderPath;
                        remove.Click += (_, _) =>
                        {
                            var remaining = selectedFolders.Where(p => !PhotoGalleryCatalog.Paths.Equals(p, capturedPath)).ToArray();
                            ApplyExternalSelection(volume, remaining.Length > 0 ? remaining : [volume.Root]);
                        };
                        Grid.SetColumn(remove, 2);
                        rowGrid.Children.Add(remove);
                    }

                    var rowBorder = new Border
                    {
                        Padding = new Thickness(10, 7),
                        BorderBrush = StudioTheme.DialogDivider,
                        BorderThickness = i > 0 ? new Thickness(0, 1, 0, 0) : default,
                        Child = rowGrid
                    };
                    ToolTip.SetTip(rowBorder, folderPath);
                    folderRows.Children.Add(rowBorder);
                }
            }

            source.SelectionChanged += (_, _) =>
            {
                validSource = true;
                errorText.Text = "";
                errorText.IsVisible = false;
                var external = source.SelectedIndex > 0;
                location.IsVisible = external;
                folders.IsVisible = !external;
                if (!external)
                {
                    selectedFolders.Clear();
                    use(null);
                    Validate();
                    return;
                }
                ApplyExternalSelection(CurrentVolume(), [CurrentVolume().Root], forceRename: true);
            };

            resetWhole.Click += (_, _) =>
            {
                if (source.SelectedIndex <= 0) return;
                ApplyExternalSelection(CurrentVolume(), [CurrentVolume().Root]);
            };

            select.Click += async (_, _) =>
            {
                var volume = CurrentVolume();
                try
                {
                    var chosen = await pick(volume.Root);
                    if (chosen.Length == 0 || !IsOpen) return;
                    var isCurrentlyWhole = selectedFolders.Count == 1 && PhotoGalleryCatalog.Paths.Equals(selectedFolders[0], volume.Root);
                    var combined = isCurrentlyWhole ? chosen : selectedFolders.Concat(chosen).ToArray();
                    ApplyExternalSelection(volume, combined);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    validSource = false;
                    errorText.Text = error.Message;
                    errorText.IsVisible = true;
                    Validate();
                }
            };
            form.Children.Add(location);
        }
        else
        {
            if (folders is null) nameLabel.Text = "名称";
            form.Children.Add(new StackPanel { Spacing = 6, Children = { nameLabel, name } });
        }

        if (folders is not null) form.Children.Add(folders);
        shell.Children.Add(form);

        var footer = FKDialogChrome.CreateFooter(leading: null, save);
        Grid.SetRow(footer, 1);
        shell.Children.Add(footer);

        name.TextChanged += (_, _) => Validate();
        Validate();
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter && save.IsEnabled) { e.Handled = true; Save(); } };
        name.AttachedToVisualTree += (_, _) => global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        { if (IsOpen) { name.Focus(); name.SelectAll(); } });
        if (folders is null) CycleFocus(() => [name, save]);
        void Validate() => save.IsEnabled = validSource && !string.IsNullOrWhiteSpace(name.Text);
        void Save() { if (validSource && !string.IsNullOrWhiteSpace(name.Text)) Complete(name.Text.Trim()); }
    }
}
