using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed partial class TextContentEditor
{
    private bool compactDesktop;
    private Grid? desktopHeader, compactActions;
    private Button? desktopCancel, desktopDone;
    private StackPanel? desktopCompose, compactSegments;
    private WrapPanel? wideActions;
    private Border? actionHost, desktopFooter, desktopSourceRow;
    private Button[] desktopActions = [];
    private readonly List<(WMExifConfigInfo Entry, Border Frame, TextBlock Caption)> compactSegmentRows = [];
    private Thickness DesktopComposeMargin => compactDesktop ? new(13, 14, 13, 26) : new(20, 18, 30, 24);

    private void SetDesktopChoicePopupBottom(double? bottom)
    {
        if (desktopCompose is not { } compose) return;
        var margin = DesktopComposeMargin;
        var padding = bottom is { } popupBottom ? Math.Max(margin.Bottom, popupBottom - compose.Bounds.Height) : margin.Bottom;
        compose.Margin = new Thickness(margin.Left, margin.Top, margin.Right, padding);
    }

    private bool UseCompactDesktopLayout
    {
        get
        {
            var width = TopLevel.GetTopLevel(this)?.ClientSize.Width ?? Bounds.Width;
            return width > 0 && width <= 760;
        }
    }

    private void PrepareDesktopLayout(Grid header, Button? cancel, Button done, StackPanel compose, StackPanel content, WrapPanel actions)
    {
        panes.ColumnDefinitions[1].MinWidth = 300;
        desktopHeader = header;
        desktopCancel = cancel;
        desktopDone = done;
        desktopCompose = compose;
        wideActions = actions;
        desktopActions = actions.Children.OfType<Button>().ToArray();
        compactActions = new Grid { ColumnDefinitions = new("*,*"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 7, RowSpacing = 7, Margin = actions.Margin };
        AutomationProperties.SetAutomationId(compactActions, "text-composer-actions");
        var index = content.Children.IndexOf(actions);
        content.Children.RemoveAt(index);
        actionHost = new Border { Child = actions };
        content.Children.Insert(index, actionHost);

        compactSegments = new StackPanel { Spacing = 7, IsVisible = false, Margin = new(0, 2, 0, 0) };
        AutomationProperties.SetAutomationId(compactSegments, "text-compact-segments");
        compose.Children.Add(compactSegments);

        var button = FieldCommand("完成编辑文字内容", DesktopCopy("完成", 12, 18, "#FFFFFF", 780), Complete);
        button.Height = 46;
        button.CornerRadius = new(9);
        button.Background = Brush("#176FD1");
        AutomationProperties.SetAutomationId(button, "text-content-footer-complete");
        var buttonShadow = new Border
        {
            Child = button, CornerRadius = button.CornerRadius, VerticalAlignment = VerticalAlignment.Center,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 6, Blur = 14, Color = Color.Parse("#2E176FD1") })
        };
        desktopFooter = new Border
        {
            Child = buttonShadow, Background = Brush("#F7FFFFFF"), BorderBrush = Brush("#DFE4EA"),
            BorderThickness = new(0, 1, 0, 0), Padding = new(13, 9, 13, 13), IsVisible = false
        };
        AutomationProperties.SetAutomationId(desktopFooter, "text-content-footer");
        Grid.SetRow(desktopFooter, 1);
        panes.Children.Add(desktopFooter);
        AutomationProperties.SetAutomationId(composeScroll, "text-content-compose");
        AutomationProperties.SetAutomationId(library, "text-content-library");
    }

    private void ResizeDesktopPanes()
    {
        var compact = UseCompactDesktopLayout;
        var layoutChanged = compactDesktop != compact;
        if (layoutChanged)
        {
            compactDesktop = compact;
            RowDefinitions[0].Height = new GridLength(compact ? 58 : 56);
            desktopHeader!.Margin = new(compact ? 9 : 16, 0);
            foreach (var button in desktopCancel is null ? new[] { desktopDone! } : new[] { desktopCancel, desktopDone! })
            {
                button.Height = button.MinHeight = compact ? 42 : 34;
                button.MinWidth = compact ? 46 : 0;
            }
            count.IsVisible = !compact;
            panes.ColumnDefinitions = new(compact ? "*" : "1.12*,.88*");
            if (!compact) panes.ColumnDefinitions[1].MinWidth = 300;
            panes.RowDefinitions = new(compact ? "*,72" : "*");
            Grid.SetColumn(library, compact ? 0 : 1);
            Grid.SetRowSpan(library, compact ? 2 : 1);
            desktopFooter!.IsVisible = compact;
            desktopCompose!.Margin = DesktopComposeMargin;
            composeScroll.VerticalScrollBarVisibility = compact ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;
            composerSurface.MinHeight = compact ? 124 : 112;
            composerSurface.Padding = new(compact ? 11 : entries.Count == 0 ? 8 : 13);
            if (desktopSourceRow is not null) desktopSourceRow.MinHeight = compact ? 48 : 42;
            foreach (var choice in persistentChoices) choice.TouchStyle = compact;
            foreach (var token in tokens.Values) ResizeComposerToken(token);
            ArrangeDesktopActions();
            ArrangeDesktopSettings();
            ResizeDesktopFieldLibrary();
            compactSegments!.IsVisible = compact;
            RenderCompactSegments();
        }

        library.IsVisible = !compact || libraryOpen;
        var overlayOpen = compact && libraryOpen;
        if (overlayOpen) desktopChoices!.CloseAll();
        foreach (var control in new Control[] { composeScroll, desktopFooter! })
        {
            control.IsHitTestVisible = !overlayOpen;
            KeyboardNavigation.SetTabNavigation(control, overlayOpen ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
        }
        if (layoutChanged && overlayOpen) search.Focus();
    }

    private void ArrangeDesktopActions()
    {
        wideActions!.Children.Clear();
        compactActions!.Children.Clear();
        var current = compactDesktop ? (Panel)compactActions : wideActions;
        for (var i = 0; i < desktopActions.Length; i++)
        {
            var button = desktopActions[i];
            button.MinHeight = compactDesktop ? 42 : 32;
            Grid.SetRow(button, i == 1 ? 0 : 1);
            Grid.SetColumn(button, i == 2 ? 1 : 0);
            Grid.SetColumnSpan(button, i == 1 ? 2 : 1);
            current.Children.Add(button);
        }
        actionHost!.Child = current;
    }

    private void ResizeComposerToken(Control token)
    {
        if (token is TextBox input) input.MinHeight = input.Height = compactDesktop ? 34 : 30;
        else if (token is Button button) button.MinHeight = compactDesktop ? 34 : 30;
    }

    private void RenderCompactSegments()
    {
        if (compactSegments is null) return;
        compactSegments.Children.Clear();
        compactSegmentRows.Clear();
        if (!compactDesktop) return;
        var heading = DesktopSectionHeading("内容片段", "使用箭头调整顺序");
        heading.Margin = new(0, 0, 0, 1);
        compactSegments.Children.Add(heading);
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var caption = DesktopCopy(SegmentTitle(entry), 11, 16.5, "#354356", 700);
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            var detail = DesktopCopy(IsBreak(entry) ? "布局控制" : IsLiteral(entry) ? "自定义文字" : "照片信息", 9, 13.5, "#909BA9");
            var label = new StackPanel { Children = { caption, detail }, Spacing = 3 };
            var row = new Grid { ColumnDefinitions = new("*,Auto") };
            var frame = Card(row, 0);
            frame.MinHeight = 54;
            frame.CornerRadius = new(9);
            frame.ClipToBounds = true;
            AutomationProperties.SetAutomationId(frame, "text-compact-segment");
            var select = FieldCommand(SegmentTitle(entry), label, () => Select(entry));
            select.MinHeight = 52;
            select.Padding = new(9, 7, 4, 7);
            select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            row.Children.Add(select);
            var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            commands.Children.Add(CompactSegmentMove(entry, index > 0, -1));
            commands.Children.Add(CompactSegmentMove(entry, index < entries.Count - 1, 1));
            Grid.SetColumn(commands, 1);
            row.Children.Add(commands);
            compactSegmentRows.Add((entry, frame, caption));
            compactSegments.Children.Add(frame);
        }
        RefreshCompactSegments();
    }

    private Button CompactSegmentMove(WMExifConfigInfo entry, bool enabled, int offset)
    {
        var icon = new PhosphorIcon(offset < 0 ? "arrow-up" : "arrow-down") { Width = 14, Height = 14 };
        var button = FieldCommand(offset < 0 ? "上移" : "下移", icon, () => MoveEntry(entry, offset));
        button.Width = 34;
        button.Height = 36;
        button.IsEnabled = enabled;
        button.Opacity = enabled ? 1 : .35;
        StyleSegmentAction(button);
        return button;
    }

    private void RefreshCompactSegments()
    {
        foreach (var (entry, frame, caption) in compactSegmentRows)
        {
            caption.Text = SegmentTitle(entry);
            frame.BorderBrush = Brush(ReferenceEquals(entry, selected) ? "#8AB7E2" : "#DCE2E9");
        }
    }
}
