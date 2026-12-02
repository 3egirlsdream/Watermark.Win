using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>MacExplorer/FKFinder-styled designer unsaved changes confirmation body; title lives in FKDialogTitleBar.</summary>
public sealed class DesktopDesignerExitForm : StackPanel
{
    public const string Heading = "保存模板更改？";
    public IReadOnlyList<Button> Commands { get; }
    public event Action<bool>? Completed;

    public DesktopDesignerExitForm(Func<Task<bool>> trySave)
    {
        global::Avalonia.Controls.Documents.TextElement.SetFontFamily(this, StudioTheme.UiFont);
        var description = new TextBlock
        {
            Text = "退出前可保存当前修改，或放弃本次编辑。",
            Classes = { "settings-description" },
            FontSize = 13,
            LineHeight = 20,
            Foreground = StudioTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap
        };
        Children.Add(new Border
        {
            Padding = new Thickness(16, 16, 16, 14),
            Child = description
        });

        var resume = FKDialogChrome.CreateActionButton("继续编辑", "ghost", isCancel: true);
        var discard = FKDialogChrome.CreateActionButton("放弃更改", "secondary");
        var save = FKDialogChrome.CreateActionButton("保存并退出", "primary", isDefault: true);
        Commands = [save, discard, resume];

        var footer = FKDialogChrome.CreateFooter(resume, discard, save);
        Children.Add(footer);

        save.Click += async (_, _) =>
        {
            if (!IsEffectivelyVisible || !footer.IsEnabled) return;
            footer.IsEnabled = false;
            try { if (await trySave()) Completed?.Invoke(true); }
            finally { if (IsEffectivelyVisible) { footer.IsEnabled = true; save.Focus(); } }
        };
        discard.Click += (_, _) => { if (footer.IsEnabled) Completed?.Invoke(true); };
        resume.Click += (_, _) => { if (footer.IsEnabled) Completed?.Invoke(false); };
    }
}
