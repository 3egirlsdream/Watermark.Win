using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>Shared FKFinder dialog chrome helpers (headers, grouped settings rows, footers, action buttons).</summary>
public static class FKDialogChrome
{
    public static Border CreateHeader(string title, string? subtitle, Action? onClose, string? closeName,
        out Button? closeButton, bool showDivider = true)
    {
        var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var titleBlock = new TextBlock
        {
            Text = title,
            Classes = { "dialog-window-title" }
        };
        copy.Children.Add(titleBlock);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            copy.Children.Add(new TextBlock
            {
                Text = subtitle,
                Classes = { "dialog-subtitle" }
            });
        }

        var grid = new Grid
        {
            ColumnDefinitions = onClose is not null ? new ColumnDefinitions("*,Auto") : new ColumnDefinitions("*"),
            ColumnSpacing = 12
        };
        grid.Children.Add(copy);

        if (onClose is not null)
        {
            closeButton = CreateCloseButton(closeName ?? "关闭", onClose);
            Grid.SetColumn(closeButton, 1);
            grid.Children.Add(closeButton);
        }
        else
        {
            closeButton = null;
        }

        var header = new Border
        {
            Child = grid,
            Classes = { "fk-dialog-header" }
        };
        if (!showDivider)
            header.BorderThickness = default;
        return header;
    }

    public static Border CreateHeader(string title, string? subtitle = null, Action? onClose = null, string? closeName = null, bool showDivider = true)
        => CreateHeader(title, subtitle, onClose, closeName, out _, showDivider);

    public static Button CreateCloseButton(string name, Action onClick)
    {
        var icon = new PhosphorIcon("x") { Width = 14, Height = 14 };
        TextElement.SetForeground(icon, StudioTheme.InkSecondary);
        var button = new Button
        {
            Content = icon,
            Width = 28,
            Height = 28,
            MinWidth = 28,
            MinHeight = 28,
            Padding = default,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Classes = { "icon-action" }
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Button CreateActionButton(string label, string variant = "secondary", Action? onClick = null,
        bool isDefault = false, bool isCancel = false, string? automationName = null)
    {
        var button = new Button
        {
            Content = label,
            IsDefault = isDefault,
            IsCancel = isCancel,
            Classes = { variant, "compact", "dialog-action" }
        };
        AutomationProperties.SetName(button, automationName ?? label);
        if (onClick is not null)
            button.Click += (_, _) => onClick();
        return button;
    }

    public static Border CreateFooter(params Control[] trailingActions)
        => CreateFooter(leading: null, trailingActions);

    public static Border CreateFooter(Control? leading, params Control[] trailingActions)
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 8
        };
        foreach (var action in trailingActions)
            actions.Children.Add(action);

        Control child;
        if (leading is not null)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 12
            };
            leading.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(leading);
            Grid.SetColumn(actions, 1);
            grid.Children.Add(actions);
            child = grid;
        }
        else
        {
            child = actions;
        }

        return new Border
        {
            Child = child,
            Classes = { "fk-dialog-footer" }
        };
    }

    public static Border CreateGroup(params Control[] rows)
    {
        var stack = new StackPanel();
        foreach (var row in rows)
            stack.Children.Add(row);
        return new Border
        {
            Classes = { "settings-group" },
            Child = stack
        };
    }

    public static Border CreateRow(string label, Control input, bool divider = true, double labelWidth = 76, bool compact = true)
        => CreateRow(new TextBlock { Text = label, Classes = { "settings-label" } }, input, divider, labelWidth, compact);

    internal static Border CreateRow(Control caption, Control input, bool divider = true, double labelWidth = 76, bool compact = true)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{labelWidth},*"),
            ColumnSpacing = 10
        };
        grid.Children.Add(caption);
        Grid.SetColumn(input, 1);
        grid.Children.Add(input);

        var row = new Border
        {
            Classes = { compact ? "settings-compact-row" : "settings-row" },
            Child = grid
        };
        if (divider)
            row.Classes.Add("settings-divider");
        return row;
    }
}
