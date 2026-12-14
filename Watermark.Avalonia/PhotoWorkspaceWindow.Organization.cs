using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private static readonly IBrush MenuStarActiveBrush = StudioTheme.Brush("#E09100");
    private static readonly IBrush MenuStarHoverBrush = StudioTheme.Brush("#C77600");
    private static readonly IBrush MenuStarHoverSurface = StudioTheme.Brush("#1AE09100");
    private static readonly IBrush MenuFavoriteActiveBrush = StudioTheme.Brush("#D1344B");
    private static readonly IBrush MenuFavoriteActiveSurface = StudioTheme.Brush("#16E5485A");
    private static readonly IBrush MenuFavoriteActiveHoverSurface = StudioTheme.Brush("#24E5485A");
    private static readonly IBrush MenuPickAcceptSurface = StudioTheme.Brush("#1623784D");
    private static readonly IBrush MenuPickRejectSurface = StudioTheme.Brush("#16D1344B");

    private static readonly ControlTheme MenuInlineToggleTheme = new(typeof(ToggleButton))
    {
        Setters =
        {
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ToggleButton>((button, _) =>
            {
                var presenter = new ContentPresenter
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                presenter[!ContentPresenter.ContentProperty] = button[!ContentControl.ContentProperty];
                var chrome = new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Child = presenter
                };
                chrome[!Border.BackgroundProperty] = button[!TemplatedControl.BackgroundProperty];
                chrome[!Border.BorderBrushProperty] = button[!TemplatedControl.BorderBrushProperty];
                chrome[!Border.BorderThicknessProperty] = button[!TemplatedControl.BorderThicknessProperty];
                chrome[!Border.CornerRadiusProperty] = button[!TemplatedControl.CornerRadiusProperty];
                chrome[!Border.PaddingProperty] = button[!TemplatedControl.PaddingProperty];
                return chrome;
            }))
        }
    };

    private IReadOnlyList<Control> OrganizationCommands((GalleryFile File, WMWorkspaceMedia? Media)[] targets, Func<bool> current,
        string detailsId)
    {
        var known = new Dictionary<string, PhotoNotes>(PhotoGalleryCatalog.Paths);
        var missing = new List<(GalleryFile File, WMWorkspaceMedia? Media)>();
        foreach (var (file, media) in targets)
        {
            var value = browser.Notes.GetValueOrDefault(NoteKey(file.Path));
            if (value is null && media is null) value = photoMetadata.Cached(file)?.EmbeddedNotes;
            if (value is null && media is not null && (media.Artifact.Metadata is not null || file.Length < 0))
                value = WorkspaceMetadata(media).EmbeddedNotes;
            if (value is null) missing.Add((file, media));
            known[file.Path] = value ?? new PhotoNotes();
        }
        Task<Dictionary<string, PhotoNotes>>? loading = null;
        Task<Dictionary<string, PhotoNotes>> Originals() => loading ??= ReadOriginalNotesAsync(known, missing);

        async Task Edit(Func<PhotoNotes, PhotoNotes> change)
        {
            if (!current()) return;
            var originals = await Originals();
            if (!current()) return;
            EditPhotoNotes(originals, change);
        }

        var currentFavorite = known.Values.All(n => n.Favorite);
        var currentRating = missing.Count == 0 && known.Values.Select(n => n.Rating).Distinct().Count() == 1
            ? known.Values.First().Rating : 0;
        var currentPick = known.Values.Select(n => n.Pick).Distinct().Count() == 1
            ? known.Values.First().Pick : PhotoPick.None;
        var currentColor = missing.Count == 0 && known.Values.Select(n => n.ColorLabel).Distinct().Count() == 1
            ? known.Values.First().ColorLabel : WMPhotoColorLabel.None;
        var hoverRating = 0;
        var userEdited = false;

        var favoriteButton = CreateMarkToggle("收藏", new PhosphorIcon("heart") { Width = 14, Height = 14 }, "menu-mark-fav");
        var acceptButton = CreateMarkToggle("已选", PhotoPickOptions.Icon(PhotoPick.Accepted, 14), "menu-mark-pick", "pick-accept");
        var rejectButton = CreateMarkToggle("已排除", PhotoPickOptions.Icon(PhotoPick.Rejected, 14), "menu-mark-pick", "pick-reject");
        var starButtons = new ToggleButton[5];
        var colorButtons = new (ToggleButton Button, WMPhotoColorLabel Value, string Label, string? Shortcut)[PhotoColorLabelOptions.Choices.Length];
        var starsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 1; i <= 5; i++)
        {
            var stars = i;
            var starButton = CreateMarkToggle($"{stars} 星", new PhosphorIcon("star") { Width = 14, Height = 14 }, "menu-mark-star");
            starButton.PointerEntered += (_, _) => { hoverRating = stars; SyncMarks(); };
            starButton.PointerExited += (_, _) => { if (hoverRating == stars) { hoverRating = 0; SyncMarks(); } };
            starButton.Click += async (_, e) =>
            {
                e.Handled = true;
                userEdited = true;
                var next = currentRating == stars ? 0 : stars;
                currentRating = next;
                hoverRating = 0;
                SyncMarks();
                await RunAsync(() => Edit(n => n with { Rating = next }));
            };
            starButtons[i - 1] = starButton;
            starsRow.Children.Add(starButton);
        }

        favoriteButton.Click += async (_, e) =>
        {
            e.Handled = true;
            userEdited = true;
            var next = !currentFavorite;
            currentFavorite = next;
            SyncMarks();
            await RunAsync(() => Edit(n => n with { Favorite = next }));
        };

        acceptButton.Click += async (_, e) =>
        {
            e.Handled = true;
            userEdited = true;
            var next = currentPick == PhotoPick.Accepted ? PhotoPick.None : PhotoPick.Accepted;
            currentPick = next;
            SyncMarks();
            await RunAsync(() => Edit(n => n with { Pick = next }));
        };

        rejectButton.Click += async (_, e) =>
        {
            e.Handled = true;
            userEdited = true;
            var next = currentPick == PhotoPick.Rejected ? PhotoPick.None : PhotoPick.Rejected;
            currentPick = next;
            SyncMarks();
            await RunAsync(() => Edit(n => n with { Pick = next }));
        };

        var pickRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { acceptButton, rejectButton }
        };

        var marksGrid = new Grid
        {
            ColumnDefinitions = new("Auto,Auto,*,Auto,Auto"),
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 228
        };
        marksGrid.Children.Add(favoriteButton);
        var div1 = MarkDivider();
        Grid.SetColumn(div1, 1);
        marksGrid.Children.Add(div1);
        starsRow.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(starsRow, 2);
        marksGrid.Children.Add(starsRow);
        var div2 = MarkDivider();
        Grid.SetColumn(div2, 3);
        marksGrid.Children.Add(div2);
        Grid.SetColumn(pickRow, 4);
        marksGrid.Children.Add(pickRow);

        var colorsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        colorsRow.Children.Add(new TextBlock
        {
            Text = "颜色",
            FontSize = 11,
            Foreground = StudioTheme.InkMuted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0)
        });
        for (var i = 0; i < PhotoColorLabelOptions.Choices.Length; i++)
        {
            var (colorVal, colorName, _, shortcut) = PhotoColorLabelOptions.Choices[i];
            var dot = new Border
            {
                Width = 11,
                Height = 11,
                CornerRadius = new CornerRadius(5.5),
                Background = PhotoColorLabelOptions.Brush(colorVal),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var colorButton = CreateMarkToggle($"颜色：{colorName}", dot, "menu-mark-color");
            colorButton.Click += async (_, e) =>
            {
                e.Handled = true;
                userEdited = true;
                var next = currentColor == colorVal ? WMPhotoColorLabel.None : colorVal;
                currentColor = next;
                SyncMarks();
                await RunAsync(() => Edit(n => n with { ColorLabel = next }));
            };
            colorButtons[i] = (colorButton, colorVal, colorName, shortcut);
            colorsRow.Children.Add(colorButton);
        }

        var marksContainer = new StackPanel
        {
            Spacing = 3,
            Children =
            {
                marksGrid,
                new Border { Height = 1, Background = StudioTheme.Border, Margin = new Thickness(4, 1) },
                colorsRow
            }
        };

        AttachMenuMarkStyles(marksContainer);
        SyncMarks();

        var marksItem = new MenuItem
        {
            Focusable = false,
            StaysOpenOnClick = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Template = new FuncControlTemplate<MenuItem>((_, _) => new Border { Padding = new Thickness(6, 3, 6, 3), Child = marksContainer })
        };
        AutomationProperties.SetAutomationId(marksItem, "desktop-media-quick-marks");
        AutomationProperties.SetName(marksItem, "快速标记");
        if (missing.Count > 0)
            marksItem.Loaded += async (_, _) => await RunAsync(async () =>
            {
                var originals = await Originals();
                if (!current() || userEdited) return;
                currentFavorite = originals.Values.All(n => n.Favorite);
                currentRating = originals.Values.Select(n => n.Rating).Distinct().Count() == 1
                    ? originals.Values.First().Rating : 0;
                currentPick = originals.Values.Select(n => n.Pick).Distinct().Count() == 1
                    ? originals.Values.First().Pick : PhotoPick.None;
                currentColor = originals.Values.Select(n => n.ColorLabel).Distinct().Count() == 1
                    ? originals.Values.First().ColorLabel : WMPhotoColorLabel.None;
                SyncMarks();
            });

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
        return [marksItem, tags];

        void SyncMarks()
        {
            favoriteButton.IsChecked = currentFavorite;
            favoriteButton.Classes.Set("active", currentFavorite);
            ToolTip.SetTip(favoriteButton, currentFavorite ? "取消收藏" : "收藏");
            var displayRating = hoverRating > 0 ? hoverRating : currentRating;
            for (var i = 0; i < starButtons.Length; i++)
            {
                var stars = i + 1;
                var active = stars <= displayRating;
                starButtons[i].IsChecked = stars <= currentRating;
                starButtons[i].Classes.Set("active", active);
                starButtons[i].Classes.Set("preview", hoverRating > 0 && stars <= hoverRating);
                ToolTip.SetTip(starButtons[i], currentRating == stars ? "清除评分" : $"{stars} 星");
            }
            var accepted = currentPick == PhotoPick.Accepted;
            acceptButton.IsChecked = accepted;
            acceptButton.Classes.Set("active", accepted);
            ToolTip.SetTip(acceptButton, accepted ? "取消已选（待筛选）" : "标记为已选");

            var rejected = currentPick == PhotoPick.Rejected;
            rejectButton.IsChecked = rejected;
            rejectButton.Classes.Set("active", rejected);
            ToolTip.SetTip(rejectButton, rejected ? "取消排除（待筛选）" : "标记为已排除");

            foreach (var (button, value, label, shortcut) in colorButtons)
            {
                var active = currentColor == value;
                button.IsChecked = active;
                button.Classes.Set("active", active);
                var suffix = shortcut is not null ? $" ({shortcut})" : "";
                ToolTip.SetTip(button, active ? $"清除{label}标签{suffix}" : $"{label}标签{suffix}");
            }
        }

        static ToggleButton CreateMarkToggle(string name, Control icon, params string[] classes)
        {
            var button = new ToggleButton
            {
                Theme = MenuInlineToggleTheme,
                Content = icon,
                Focusable = false
            };
            foreach (var cls in classes) button.Classes.Add(cls);
            AutomationProperties.SetName(button, name);
            return button;
        }

        static Border MarkDivider() => new()
        {
            Width = 1,
            Height = 14,
            Margin = new Thickness(5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = StudioTheme.Border
        };

        static void AttachMenuMarkStyles(Control host)
        {
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-star"))
            {
                Setters =
                {
                    new Setter(WidthProperty, 23d),
                    new Setter(HeightProperty, 26d),
                    new Setter(CornerRadiusProperty, new CornerRadius(6)),
                    new Setter(BackgroundProperty, Brushes.Transparent),
                    new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSubtle)
                }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-star").Class(":pointerover"))
            {
                Setters =
                {
                    new Setter(BackgroundProperty, MenuStarHoverSurface),
                    new Setter(TemplatedControl.ForegroundProperty, MenuStarHoverBrush)
                }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-star").Class("active"))
            {
                Setters = { new Setter(TemplatedControl.ForegroundProperty, MenuStarActiveBrush) }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-star").Class("preview"))
            {
                Setters = { new Setter(TemplatedControl.ForegroundProperty, MenuStarHoverBrush) }
            });

            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-fav"))
            {
                Setters =
                {
                    new Setter(WidthProperty, 26d),
                    new Setter(HeightProperty, 26d),
                    new Setter(CornerRadiusProperty, new CornerRadius(6)),
                    new Setter(BackgroundProperty, Brushes.Transparent),
                    new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSecondary)
                }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-fav").Class(":pointerover"))
            {
                Setters =
                {
                    new Setter(BackgroundProperty, StudioTheme.HoverSurface),
                    new Setter(TemplatedControl.ForegroundProperty, MenuFavoriteActiveBrush)
                }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-fav").Class("active"))
            {
                Setters =
                {
                    new Setter(BackgroundProperty, MenuFavoriteActiveSurface),
                    new Setter(TemplatedControl.ForegroundProperty, MenuFavoriteActiveBrush)
                }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-fav").Class("active").Class(":pointerover"))
            {
                Setters =
                {
                    new Setter(BackgroundProperty, MenuFavoriteActiveHoverSurface),
                    new Setter(TemplatedControl.ForegroundProperty, MenuFavoriteActiveBrush)
                }
            });

            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-pick"))
            {
                Setters =
                {
                    new Setter(WidthProperty, 26d),
                    new Setter(HeightProperty, 26d),
                    new Setter(CornerRadiusProperty, new CornerRadius(6)),
                    new Setter(BackgroundProperty, Brushes.Transparent),
                    new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSecondary)
                }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-pick").Class(":pointerover"))
            {
                Setters =
                {
                    new Setter(BackgroundProperty, StudioTheme.HoverSurface),
                    new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary)
                }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-pick").Class("pick-accept").Class("active"))
            {
                Setters =
                {
                    new Setter(BackgroundProperty, MenuPickAcceptSurface),
                    new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Success)
                }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-pick").Class("pick-reject").Class("active"))
            {
                Setters =
                {
                    new Setter(BackgroundProperty, MenuPickRejectSurface),
                    new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Danger)
                }
            });

            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-color"))
            {
                Setters =
                {
                    new Setter(WidthProperty, 22d),
                    new Setter(HeightProperty, 22d),
                    new Setter(CornerRadiusProperty, new CornerRadius(11)),
                    new Setter(BorderThicknessProperty, new Thickness(1.5)),
                    new Setter(BorderBrushProperty, Brushes.Transparent),
                    new Setter(BackgroundProperty, Brushes.Transparent)
                }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-color").Class(":pointerover"))
            {
                Setters = { new Setter(BackgroundProperty, StudioTheme.HoverSurface) }
            });
            host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("menu-mark-color").Class("active"))
            {
                Setters =
                {
                    new Setter(BackgroundProperty, StudioTheme.CardSurface),
                    new Setter(BorderBrushProperty, StudioTheme.InkPrimary)
                }
            });
        }
    }

    private Task<Dictionary<string, PhotoNotes>> ReadOriginalNotesAsync(Dictionary<string, PhotoNotes> known,
        List<(GalleryFile File, WMWorkspaceMedia? Media)> missing) => missing.Count == 0 ? Task.FromResult(known) : Task.Run(() =>
    {
        var originals = new Dictionary<string, PhotoNotes>(known, PhotoGalleryCatalog.Paths);
        foreach (var (file, media) in missing)
            originals[file.Path] = ReadPhotoMetadata(file, media, default, includeTags: false).EmbeddedNotes;
        return originals;
    });

    private void EditPhotoNotes(IReadOnlyDictionary<string, PhotoNotes> originals, Func<PhotoNotes, PhotoNotes> change)
    {
        details.CommitNotes();
        var previousNotes = new Dictionary<string, PhotoNotes>(PhotoGalleryCatalog.Paths);
        foreach (var (path, original) in originals)
            previousNotes[path] = browser.Notes.GetValueOrDefault(NoteKey(path)) ?? original;
        var keyed = originals.ToDictionary(pair => NoteKey(pair.Key), pair => pair.Value, PhotoGalleryCatalog.Paths);
        UpdateBrowser(state => state.EditNotes(keyed, change));
        foreach (var path in originals.Keys)
        {
            var updated = browser.Notes[NoteKey(path)];
            details.SyncMarks(path, updated);
            EnqueuePhotoXmpSync(path, previousNotes[path], updated);
        }
        RefreshPhotoOrganization();
    }

    private string[] MarkedPaths(GalleryTab tab) =>
        browser.Notes.Where(pair => tab.Matches(pair.Value)).Select(pair => PathForNote(pair.Key)).OfType<string>().Distinct(PhotoGalleryCatalog.Paths).ToArray();

    private void RefreshPhotoOrganization()
    {
        details.SetKnownTags(browser.TagLibrary);
        if (activeTab is { Kind: GalleryTabKind.Tag } tagTab
            && !browser.TagLibrary.Contains(tagTab.Id, StringComparer.OrdinalIgnoreCase))
        {
            SetGalleryOptions(galleries, null);
            if (!ShowingGalleryFiles) { mediaSignature = null; if (!closing && !closed) Refresh(); }
            return;
        }
        SyncGalleryTabs();
        if (galleryOverview.IsVisible) BuildGalleryCards();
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
