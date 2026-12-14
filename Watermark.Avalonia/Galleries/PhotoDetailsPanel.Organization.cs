using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Galleries;

internal sealed partial class PhotoDetailsPanel
{
    private static readonly IBrush StarActiveBrush = StudioTheme.Brush("#E09100");
    private static readonly IBrush StarHoverBrush = StudioTheme.Brush("#C77600");
    private static readonly IBrush StarMutedBrush = StudioTheme.Brush("#B2B8C3");
    private static readonly IBrush StarHoverSurface = StudioTheme.Brush("#1AE09100");
    private static readonly IBrush StarActiveHoverSurface = StudioTheme.Brush("#26E09100");
    private static readonly IBrush FavoriteActiveBrush = StudioTheme.Brush("#D1344B");
    private static readonly IBrush FavoriteActiveSurface = StudioTheme.Brush("#16E5485A");
    private static readonly IBrush FavoriteActiveHoverSurface = StudioTheme.Brush("#24E5485A");
    private static readonly IBrush FavoriteActiveBorder = StudioTheme.Brush("#4CE5485A");
    private static readonly IBrush TrackSurface = StudioTheme.Brush("#ECEEF1");
    private static readonly IBrush PickHoverSurface = StudioTheme.Brush("#0D0F172A");
    private static readonly IBrush PickAcceptBorder = StudioTheme.Brush("#B9E0C8");
    private static readonly IBrush PickRejectBorder = StudioTheme.Brush("#ECC1C7");
    private static readonly IBrush TagChipBorder = StudioTheme.Brush("#C8DCFA");

    private readonly List<(ToggleButton Button, Func<PhotoNotes, bool> Active)> markButtons = [];
    private readonly TextBlock ratingCaption = new() { Text = "未评分", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock favoriteCaption = new() { Text = "收藏", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock colorCaption = new() { Text = "无颜色", FontSize = 11, Foreground = StudioTheme.InkSubtle, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock tagCountText = new() { FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Accent };
    private readonly Border tagCountBadge = new()
    {
        Background = StudioTheme.AccentSoft,
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(6, 1),
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false
    };
    private readonly TextBlock emptyTagsHint = new()
    {
        Text = "暂无标签，输入后按回车或点 + 添加",
        FontSize = 11,
        Foreground = StudioTheme.InkSubtle
    };
    private readonly TextBox tagInput = new()
    {
        Watermark = "输入新标签，按回车添加…",
        MinHeight = 28,
        Height = 28,
        FontSize = 12,
        Padding = new Thickness(9, 0),
        CornerRadius = new CornerRadius(6),
        Background = StudioTheme.CardSurface,
        BorderBrush = StudioTheme.Border
    };
    private readonly NativeSelect existingTags = new() { PlaceholderText = "已有标签", Height = 26, MinHeight = 26, MinWidth = 96, Width = 102 };
    private readonly WrapPanel tagChips = new() { IsVisible = false };
    private readonly Button addTagButton = new()
    {
        Width = 28,
        Height = 28,
        MinWidth = 28,
        MinHeight = 28,
        Padding = default,
        CornerRadius = new CornerRadius(6),
        BorderThickness = new Thickness(1),
        IsEnabled = false,
        Content = new PhosphorIcon("plus") { Width = 13, Height = 13 }
    };
    private IReadOnlyList<string> knownTags = [];
    private bool focusTagWhenReady;

    internal void FocusTagEditorWhenReady()
    {
        sectionToggles["整理"].IsChecked = true;
        focusTagWhenReady = path is null;
        if (path is { } target)
            Dispatcher.UIThread.Post(() =>
            {
                if (path == target && IsEffectivelyVisible) { tagInput.BringIntoView(); tagInput.Focus(); }
            }, DispatcherPriority.Loaded);
    }

    private Control CreateOrganizationBody()
    {
        var root = new StackPanel
        {
            Spacing = 8,
            Children = { CreateMarksCard(), CreateTagsCard(), CreateNotesCard() }
        };
        AttachOrganizationStyles(root);
        return root;
    }

    private Border CreateMarksCard()
    {
        var starsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 1; i <= 5; i++)
        {
            var stars = i;
            var starButton = CreateToggle($"{stars} 星", new PhosphorIcon("star") { Width = 15, Height = 15 },
                n => n.Rating >= stars, n => n with { Rating = n.Rating == stars ? 0 : stars }, "org-star");
            starsRow.Children.Add(starButton);
        }
        ratingCaption.Margin = new Thickness(6, 0, 0, 0);
        ratingCaption.Foreground = StudioTheme.InkSubtle;

        var ratingCluster = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { starsRow, ratingCaption }
        };

        var favContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new PhosphorIcon("heart") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center }, favoriteCaption }
        };
        var favoriteButton = CreateToggle("收藏", favContent, n => n.Favorite, n => n with { Favorite = !n.Favorite }, "org-fav");

        var topRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { ratingCluster, favoriteButton } };
        Grid.SetColumn(favoriteButton, 1);

        var pickTrackGrid = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 2 };
        for (var i = 0; i < PhotoPickOptions.Choices.Length; i++)
        {
            var (value, label) = PhotoPickOptions.Choices[i];
            var toneClass = value switch
            {
                PhotoPick.Accepted => "pick-accept",
                PhotoPick.Rejected => "pick-reject",
                _ => "pick-none"
            };
            var pickContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    PhotoPickOptions.Icon(value, 12),
                    new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }
                }
            };
            var pickButton = CreateToggle(label, pickContent, n => n.Pick == value, n => n with { Pick = value }, "org-pick", toneClass);
            pickButton.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(pickButton, i);
            pickTrackGrid.Children.Add(pickButton);
        }
        var pickTrack = new Border
        {
            Background = TrackSurface,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(2),
            Height = 30,
            Child = pickTrackGrid
        };

        var pickRow = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8 };
        pickRow.Children.Add(new TextBlock
        {
            Text = "选片",
            FontSize = 11.5,
            FontWeight = FontWeight.Medium,
            Foreground = StudioTheme.InkMuted,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(pickTrack, 1);
        pickRow.Children.Add(pickTrack);

        var colorDotsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (value, label, _, shortcut) in PhotoColorLabelOptions.Choices)
        {
            var colorValue = value;
            var dot = new Border
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(6),
                Background = PhotoColorLabelOptions.Brush(colorValue),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var tip = shortcut is not null ? $"{label}标签 ({shortcut})" : $"{label}标签";
            var colorButton = CreateToggle($"颜色：{label}", dot,
                n => n.ColorLabel == colorValue,
                n => n with { ColorLabel = n.ColorLabel == colorValue ? WMPhotoColorLabel.None : colorValue },
                "org-color");
            ToolTip.SetTip(colorButton, tip);
            colorDotsRow.Children.Add(colorButton);
        }

        var colorRow = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 8 };
        colorRow.Children.Add(new TextBlock
        {
            Text = "颜色",
            FontSize = 11.5,
            FontWeight = FontWeight.Medium,
            Foreground = StudioTheme.InkMuted,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(colorDotsRow, 1);
        colorRow.Children.Add(colorDotsRow);
        Grid.SetColumn(colorCaption, 2);
        colorRow.Children.Add(colorCaption);

        return OrganizationCard(
            CardRow(topRow, new Thickness(10, 8), bottomDivider: true),
            CardRow(pickRow, new Thickness(10, 8), bottomDivider: true),
            CardRow(colorRow, new Thickness(10, 8), bottomDivider: false));
    }

    private Border CreateTagsCard()
    {
        AutomationProperties.SetName(tagInput, "添加标签");
        AutomationProperties.SetName(existingTags, "选择已有标签");
        AutomationProperties.SetName(addTagButton, "确认添加标签");
        ToolTip.SetTip(addTagButton, "添加标签");
        addTagButton.Classes.Add("org-tag-add");
        addTagButton.Theme = PlainButtonTheme;

        tagCountBadge.Child = tagCountText;

        void CommitTagInput()
        {
            var value = tagInput.Text?.Trim();
            if (string.IsNullOrEmpty(value)) return;
            var tag = knownTags.FirstOrDefault(t => StringComparer.OrdinalIgnoreCase.Equals(t, value)) ?? value;
            tagInput.Text = "";
            addTagButton.IsEnabled = false;
            CommitNotes(notes.SetTag(tag, true));
        }

        tagInput.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) addTagButton.IsEnabled = !string.IsNullOrWhiteSpace(tagInput.Text);
        };
        tagInput.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            CommitTagInput();
        };
        addTagButton.Click += (_, _) => CommitTagInput();
        existingTags.SelectionChanged += (_, _) =>
        {
            if (existingTags.SelectedItem is string tag) CommitNotes(notes.SetTag(tag, true));
        };

        var headingLeft = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new PhosphorIcon("tag") { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = "标签", FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = StudioTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center },
                tagCountBadge
            }
        };
        if (headingLeft.Children[0] is PhosphorIcon tagIcon)
            TextElement.SetForeground(tagIcon, StudioTheme.InkMuted);

        var headerRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { headingLeft, existingTags } };
        Grid.SetColumn(existingTags, 1);

        var inputRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 5, Children = { tagInput, addTagButton } };
        Grid.SetColumn(addTagButton, 1);

        var body = new StackPanel { Spacing = 7, Children = { tagChips, emptyTagsHint, inputRow } };
        return OrganizationCard(
            CardRow(headerRow, new Thickness(10, 6, 8, 6), bottomDivider: true),
            CardRow(body, new Thickness(10, 8), bottomDivider: false));
    }

    private Border CreateNotesCard()
    {
        var titleBlock = new StackPanel
        {
            Spacing = 5,
            Children =
            {
                new TextBlock { Text = "标题", FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = StudioTheme.InkMuted },
                title
            }
        };
        var descBlock = new StackPanel
        {
            Spacing = 5,
            Children =
            {
                new TextBlock { Text = "描述", FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = StudioTheme.InkMuted },
                description
            }
        };
        return OrganizationCard(
            CardRow(titleBlock, new Thickness(10, 8), bottomDivider: true),
            CardRow(descBlock, new Thickness(10, 8), bottomDivider: false));
    }

    private ToggleButton CreateToggle(string label, Control content, Func<PhotoNotes, bool> active, Func<PhotoNotes, PhotoNotes> change, params string[] classes)
    {
        var button = new ToggleButton
        {
            Content = content,
            MinWidth = 0,
            MinHeight = 0,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Transitions = null,
            Theme = PlainToggleTheme
        };
        foreach (var cls in classes) button.Classes.Add(cls);
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        button.Click += (_, _) =>
        {
            CommitNotes(change(notes));
            var selected = active(notes);
            button.IsChecked = selected;
            button.Classes.Set("active", selected);
        };
        markButtons.Add((button, active));
        return button;
    }

    internal void SetKnownTags(IReadOnlyList<string> choices)
    {
        if (knownTags.SequenceEqual(choices, StringComparer.Ordinal)) return;
        knownTags = choices;
        UpdateTagChoices();
    }

    internal void SyncMarks(string filePath, PhotoNotes value)
    {
        if (PhotoGalleryCatalog.Paths.Equals(path, filePath)) SetMarks(value);
    }

    private void SetMarks(PhotoNotes value)
    {
        var tagsChanged = !notes.Tags.SequenceEqual(value.Tags, StringComparer.Ordinal);
        notes = value;
        foreach (var (button, active) in markButtons)
        {
            var selected = active(notes);
            button.IsChecked = selected;
            button.Classes.Set("active", selected);
        }
        ratingCaption.Text = notes.Rating > 0 ? $"{notes.Rating} 星" : "未评分";
        ratingCaption.Foreground = notes.Rating > 0 ? StarHoverBrush : StudioTheme.InkSubtle;
        ratingCaption.FontWeight = notes.Rating > 0 ? FontWeight.SemiBold : FontWeight.Normal;
        favoriteCaption.Text = notes.Favorite ? "已收藏" : "收藏";
        colorCaption.Text = PhotoColorLabelOptions.Label(notes.ColorLabel);
        colorCaption.Foreground = PhotoColorLabelOptions.Brush(notes.ColorLabel) ?? StudioTheme.InkSubtle;
        colorCaption.FontWeight = notes.ColorLabel != WMPhotoColorLabel.None ? FontWeight.SemiBold : FontWeight.Normal;

        if (!tagsChanged) return;
        tagChips.Children.Clear();
        foreach (var tag in value.Tags)
        {
            var chip = new Button
            {
                Classes = { "org-tag-chip" },
                Theme = PlainButtonTheme,
                Margin = new Thickness(0, 0, 5, 4),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = tag, FontSize = 11.5, MaxWidth = 195, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center },
                        new PhosphorIcon("x") { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };
            AutomationProperties.SetName(chip, $"移除标签「{tag}」");
            ToolTip.SetTip(chip, $"移除标签「{tag}」");
            chip.Click += (_, _) => CommitNotes(notes.SetTag(tag, false));
            tagChips.Children.Add(chip);
        }
        var hasTags = value.Tags.Length > 0;
        tagChips.IsVisible = hasTags;
        emptyTagsHint.IsVisible = !hasTags;
        tagCountBadge.IsVisible = hasTags;
        tagCountText.Text = value.Tags.Length.ToString();
        UpdateTagChoices();
    }

    private void UpdateTagChoices()
    {
        var available = knownTags.Where(tag => !notes.HasTag(tag)).ToArray();
        existingTags.ItemsSource = available;
        existingTags.SelectedIndex = -1;
        existingTags.IsEnabled = available.Length > 0;
    }

    private static Border OrganizationCard(params Control[] rows)
    {
        var stack = new StackPanel();
        foreach (var row in rows) stack.Children.Add(row);
        return new Border
        {
            Background = StudioTheme.DialogGroupSurface,
            BorderBrush = StudioTheme.DialogDivider,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusMd,
            ClipToBounds = true,
            Child = stack
        };
    }

    private static Border CardRow(Control child, Thickness padding, bool bottomDivider) => new()
    {
        Padding = padding,
        BorderBrush = StudioTheme.DialogDivider,
        BorderThickness = new Thickness(0, 0, 0, bottomDivider ? 1 : 0),
        Child = child
    };

    private static readonly ControlTheme PlainButtonTheme = CreatePlainTheme(typeof(Button));
    private static readonly ControlTheme PlainToggleTheme = CreatePlainTheme(typeof(ToggleButton));

    private static ControlTheme CreatePlainTheme(Type targetType) => new(targetType)
    {
        Setters =
        {
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Button>((parent, scope) =>
            {
                var presenter = new ContentPresenter
                {
                    Name = "PART_ContentPresenter",
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                scope.Register("PART_ContentPresenter", presenter);
                presenter.Bind(ContentPresenter.ContentProperty, parent.GetObservable(ContentControl.ContentProperty));
                presenter.Bind(ContentPresenter.BackgroundProperty, parent.GetObservable(TemplatedControl.BackgroundProperty));
                presenter.Bind(ContentPresenter.BorderBrushProperty, parent.GetObservable(TemplatedControl.BorderBrushProperty));
                presenter.Bind(ContentPresenter.BorderThicknessProperty, parent.GetObservable(TemplatedControl.BorderThicknessProperty));
                presenter.Bind(ContentPresenter.CornerRadiusProperty, parent.GetObservable(TemplatedControl.CornerRadiusProperty));
                presenter.Bind(ContentPresenter.PaddingProperty, parent.GetObservable(TemplatedControl.PaddingProperty));
                presenter.Bind(ContentPresenter.HorizontalContentAlignmentProperty, parent.GetObservable(ContentControl.HorizontalContentAlignmentProperty));
                presenter.Bind(ContentPresenter.VerticalContentAlignmentProperty, parent.GetObservable(ContentControl.VerticalContentAlignmentProperty));
                return presenter;
            }))
        }
    };

    private static void AttachOrganizationStyles(Control host)
    {
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-star"))
        {
            Setters =
            {
                new Setter(WidthProperty, 24d),
                new Setter(HeightProperty, 26d),
                new Setter(PaddingProperty, new Thickness(0)),
                new Setter(CornerRadiusProperty, new CornerRadius(6)),
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.ForegroundProperty, StarMutedBrush)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-star").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StarHoverSurface),
                new Setter(TemplatedControl.ForegroundProperty, StarActiveBrush)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-star").Class("active"))
        {
            Setters =
            {
                new Setter(TemplatedControl.ForegroundProperty, StarActiveBrush)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-star").Class("active").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StarActiveHoverSurface),
                new Setter(TemplatedControl.ForegroundProperty, StarHoverBrush)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-fav"))
        {
            Setters =
            {
                new Setter(HeightProperty, 26d),
                new Setter(PaddingProperty, new Thickness(8, 0)),
                new Setter(CornerRadiusProperty, new CornerRadius(6)),
                new Setter(BorderThicknessProperty, new Thickness(1)),
                new Setter(BackgroundProperty, StudioTheme.CardSurface),
                new Setter(BorderBrushProperty, StudioTheme.Border),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSecondary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-fav").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.HoverSurface),
                new Setter(TemplatedControl.ForegroundProperty, FavoriteActiveBrush)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-fav").Class("active"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, FavoriteActiveSurface),
                new Setter(BorderBrushProperty, FavoriteActiveBorder),
                new Setter(TemplatedControl.ForegroundProperty, FavoriteActiveBrush),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-fav").Class("active").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, FavoriteActiveHoverSurface),
                new Setter(BorderBrushProperty, FavoriteActiveBorder),
                new Setter(TemplatedControl.ForegroundProperty, FavoriteActiveBrush)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-pick"))
        {
            Setters =
            {
                new Setter(HeightProperty, 26d),
                new Setter(PaddingProperty, new Thickness(4, 0)),
                new Setter(CornerRadiusProperty, new CornerRadius(5.5)),
                new Setter(BorderThicknessProperty, new Thickness(1)),
                new Setter(BorderBrushProperty, Brushes.Transparent),
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSecondary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-pick").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, PickHoverSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-pick").Class("active"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.CardSurface),
                new Setter(BorderBrushProperty, StudioTheme.Border),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-pick").Class("pick-accept").Class("active"))
        {
            Setters =
            {
                new Setter(BorderBrushProperty, PickAcceptBorder),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Success)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-pick").Class("pick-reject").Class("active"))
        {
            Setters =
            {
                new Setter(BorderBrushProperty, PickRejectBorder),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Danger)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-color"))
        {
            Setters =
            {
                new Setter(WidthProperty, 24d),
                new Setter(HeightProperty, 24d),
                new Setter(PaddingProperty, new Thickness(0)),
                new Setter(CornerRadiusProperty, new CornerRadius(12)),
                new Setter(BorderThicknessProperty, new Thickness(1.5)),
                new Setter(BorderBrushProperty, Brushes.Transparent),
                new Setter(BackgroundProperty, Brushes.Transparent)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-color").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.HoverSurface)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("org-color").Class("active"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.CardSurface),
                new Setter(BorderBrushProperty, StudioTheme.InkPrimary)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<Button>().Class("org-tag-chip"))
        {
            Setters =
            {
                new Setter(HeightProperty, 23d),
                new Setter(MinHeightProperty, 23d),
                new Setter(PaddingProperty, new Thickness(9, 0, 6, 0)),
                new Setter(CornerRadiusProperty, new CornerRadius(999)),
                new Setter(BorderThicknessProperty, new Thickness(1)),
                new Setter(BackgroundProperty, StudioTheme.AccentSoft),
                new Setter(BorderBrushProperty, TagChipBorder),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Accent)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("org-tag-chip").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.AccentSoftHover),
                new Setter(BorderBrushProperty, StudioTheme.AccentBorder),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.AccentHover)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<Button>().Class("org-tag-add"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.CardSurface),
                new Setter(BorderBrushProperty, StudioTheme.Border),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSecondary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("org-tag-add").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.AccentSoft),
                new Setter(BorderBrushProperty, StudioTheme.AccentBorder),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Accent)
            }
        });
    }
}
