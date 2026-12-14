using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;

namespace Watermark.Avalonia;

internal sealed record SubAlbumKeepDecision(bool Confirmed, bool MoveRemovedToTrash);

/// <summary>
/// Confirmation dialog for keeping selected photos inside a merged sub-album and removing the rest.
/// Local galleries offer an opt-in checkbox to also move unretained originals to Trash/Recycle Bin;
/// external storage galleries are strictly read-only and never show physical deletion.
/// </summary>
internal sealed class SubAlbumKeepConfirmDialog : DesktopModalDialog<SubAlbumKeepDecision?>
{
    public SubAlbumKeepConfirmDialog(
        Window owner,
        Control background,
        int retainedCount,
        int removedCount,
        bool isExternal,
        bool allowPhysicalTrash,
        string scopeLabel)
        : this(owner, background, Build(retainedCount, removedCount, isExternal, allowPhysicalTrash, scopeLabel))
    {
    }

    private SubAlbumKeepConfirmDialog(
        Window owner,
        Control background,
        (ScrollViewer Content, Button Cancel, Button Confirm, CheckBox? TrashOption) form)
        : base(owner, background, form.Content, 440, "sub-album-keep-confirm", "保留选中照片", true, () => { }, () => Task.CompletedTask)
    {
        form.Cancel.Click += (_, _) => Complete(null);
        form.Confirm.Click += (_, _) => Complete(new SubAlbumKeepDecision(true, form.TrashOption?.IsChecked == true));
        CycleButtonFocus([form.Cancel, form.Confirm]);
    }

    private static (ScrollViewer Content, Button Cancel, Button Confirm, CheckBox? TrashOption) Build(
        int retainedCount,
        int removedCount,
        bool isExternal,
        bool allowPhysicalTrash,
        string scopeLabel)
    {
        var message = isExternal
            ? $"将保留已勾选的 {retainedCount} 张照片，并将未勾选的 {removedCount} 张从当前选片视图中移出。外置磁盘为只读模式，原始文件不会被修改或删除。"
            : $"将保留已勾选的 {retainedCount} 张照片，并将未勾选的 {removedCount} 张移出{scopeLabel}。";

        var body = new TextBlock
        {
            Text = message,
            Classes = { "settings-description" },
            FontSize = 13,
            LineHeight = 20,
            Foreground = StudioTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(body, "sub-album-keep-message");

        CheckBox? trashOption = null;
        Border? trashBox = null;
        var trashName = GalleryFileActions.TrashName;
        var cancel = FKDialogChrome.CreateActionButton("取消", "secondary", isCancel: true);
        var confirm = FKDialogChrome.CreateActionButton("确认保留", "primary", isDefault: true);
        AutomationProperties.SetAutomationId(cancel, "sub-album-keep-cancel");
        AutomationProperties.SetAutomationId(confirm, "sub-album-keep-accept");

        if (!isExternal && allowPhysicalTrash)
        {
            trashOption = new CheckBox
            {
                Content = $"同时将未保留的 {removedCount} 个原图移到{trashName}（物理移除）",
                FontSize = 12.5,
                IsChecked = false
            };
            AutomationProperties.SetAutomationId(trashOption, "sub-album-keep-trash-checkbox");
            AutomationProperties.SetName(trashOption, $"同时将未保留的原图移到{trashName}");

            var hint = new TextBlock
            {
                Text = $"不勾选时仅从{scopeLabel}移出，磁盘上的原始文件会保留。",
                FontSize = 11.5,
                Foreground = StudioTheme.InkMuted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(24, 2, 0, 0)
            };

            trashOption.IsCheckedChanged += (_, _) =>
            {
                var physical = trashOption.IsChecked == true;
                confirm.Classes.Set("primary", !physical);
                confirm.Classes.Set("danger", physical);
                confirm.Content = physical ? $"保留并移到{trashName}" : "确认保留";
                hint.Text = physical
                    ? $"未勾选的 {removedCount} 个原始文件将被移到系统{trashName}。"
                    : $"不勾选时仅从{scopeLabel}移出，磁盘上的原始文件会保留。";
                hint.Foreground = physical ? StudioTheme.Danger : StudioTheme.InkMuted;
            };

            trashBox = new Border
            {
                Background = StudioTheme.SubtleSurface,
                BorderBrush = StudioTheme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = StudioTheme.RadiusMd,
                Padding = new Thickness(10, 8),
                Child = new StackPanel
                {
                    Spacing = 2,
                    Children = { trashOption, hint }
                }
            };
        }

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, confirm }
        };

        var card = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 14,
            Children = { body }
        };
        if (trashBox is not null) card.Children.Add(trashBox);
        card.Children.Add(footer);

        var scroll = new ScrollViewer
        {
            Padding = default,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = card
        };
        return (scroll, cancel, confirm, trashOption);
    }
}
