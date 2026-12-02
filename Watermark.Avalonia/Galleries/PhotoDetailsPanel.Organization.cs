using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed partial class PhotoDetailsPanel
{
    private readonly List<(ToggleButton Button, Func<PhotoNotes, bool> Active)> markButtons = [];
    private readonly TextBox tagInput = new() { Watermark = "输入标签，按回车添加" };
    private readonly NativeSelect existingTags = new() { PlaceholderText = "已有标签", Height = 28 };
    private readonly WrapPanel tagChips = new();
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

    private Control CreateMarksBar()
    {
        var bar = new Grid();
        Add("收藏", new PhosphorIcon("heart"), n => n.Favorite, n => n with { Favorite = !n.Favorite });
        Divider();
        for (var i = 1; i <= 5; i++)
        {
            var stars = i;
            Add($"{stars} 星", new PhosphorIcon("star"), n => n.Rating >= stars,
                n => n with { Rating = n.Rating == stars ? 0 : stars });
        }
        Divider();
        foreach (var (value, label) in PhotoPickOptions.Choices)
            Add(label, PhotoPickOptions.Icon(value), n => n.Pick == value, n => n with { Pick = value });
        return bar;

        void Add(string label, Control icon, Func<PhotoNotes, bool> active, Func<PhotoNotes, PhotoNotes> change)
        {
            icon.Width = icon.Height = 15;
            var button = new ToggleButton
            {
                Content = icon, MinWidth = 0, Height = 28, MinHeight = 0, Padding = default,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                CornerRadius = new CornerRadius(5), BorderThickness = default,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            button.Resources["ToggleButtonBackgroundChecked"] = Brushes.Transparent;
            button.Resources["ToggleButtonBackgroundCheckedPointerOver"] = StudioTheme.HoverSurface;
            button.Resources["ToggleButtonBackgroundCheckedPressed"] = StudioTheme.AccentSoft;
            button.Resources["ToggleButtonForegroundChecked"] = StudioTheme.Accent;
            button.Resources["ToggleButtonForegroundCheckedPointerOver"] = StudioTheme.Accent;
            button.Resources["ToggleButtonForegroundCheckedPressed"] = StudioTheme.Accent;
            AutomationProperties.SetName(button, label);
            ToolTip.SetTip(button, label);
            button.Click += (_, _) =>
            {
                CommitNotes(change(notes));
                button.IsChecked = active(notes);
            };
            markButtons.Add((button, active));
            Grid.SetColumn(button, bar.ColumnDefinitions.Count);
            bar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star) { MaxWidth = 26 });
            bar.Children.Add(button);
        }

        void Divider()
        {
            var divider = new Border { Width = 1, Height = 14, Background = StudioTheme.Border, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(divider, bar.ColumnDefinitions.Count);
            bar.ColumnDefinitions.Add(new ColumnDefinition(8, GridUnitType.Pixel));
            bar.Children.Add(divider);
        }
    }

    private Control CreateTagsEditor()
    {
        AutomationProperties.SetName(tagInput, "添加标签");
        AutomationProperties.SetName(existingTags, "选择已有标签");
        tagInput.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            var value = tagInput.Text?.Trim();
            if (string.IsNullOrEmpty(value)) return;
            var tag = knownTags.FirstOrDefault(t => StringComparer.OrdinalIgnoreCase.Equals(t, value)) ?? value;
            tagInput.Text = "";
            CommitNotes(notes.SetTag(tag, true));
        };
        existingTags.SelectionChanged += (_, _) =>
        {
            if (existingTags.SelectedItem is string tag) CommitNotes(notes.SetTag(tag, true));
        };
        var row = new Grid { ColumnDefinitions = new("*,108"), ColumnSpacing = 5, Children = { tagInput, existingTags } };
        Grid.SetColumn(existingTags, 1);
        return new StackPanel { Spacing = 4, Children = { new TextBlock { Text = "标签", FontSize = 11, Foreground = StudioTheme.InkMuted }, row, tagChips } };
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
            button.Foreground = selected ? StudioTheme.Accent : StudioTheme.InkMuted;
            button.Background = Brushes.Transparent;
        }
        if (!tagsChanged) return;
        tagChips.Children.Clear();
        foreach (var tag in value.Tags)
        {
            var chip = new Button
            {
                Classes = { "secondary", "compact" }, Margin = new Thickness(0, 0, 4, 3),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children =
                {
                    new TextBlock { Text = tag, FontSize = 11, MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis },
                    new PhosphorIcon("x") { Width = 10, Height = 10 }
                } }
            };
            AutomationProperties.SetName(chip, $"移除标签「{tag}」");
            ToolTip.SetTip(chip, $"移除标签「{tag}」");
            chip.Click += (_, _) => CommitNotes(notes.SetTag(tag, false));
            tagChips.Children.Add(chip);
        }
        UpdateTagChoices();
    }

    private void UpdateTagChoices()
    {
        var available = knownTags.Where(tag => !notes.HasTag(tag)).ToArray();
        existingTags.ItemsSource = available;
        existingTags.SelectedIndex = -1;
        existingTags.IsEnabled = available.Length > 0;
    }
}
