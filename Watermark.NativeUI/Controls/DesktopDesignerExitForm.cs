using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

public sealed class DesktopDesignerExitForm : StackPanel
{
    public const string Heading = "保存模板更改？";
    private static readonly FontFamily FontFamilies = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    private readonly Button[] commands;
    public event Action<bool>? Completed;

    public DesktopDesignerExitForm(Func<Task<bool>> trySave)
    {
        var heading = new NativeCssTextBlock { Text = Heading, FontFamily = NativeCssSystemFonts.Resolve(FontFamilies, FontWeight.Bold),
            FontSize = 18, FontWeight = FontWeight.Bold, LineHeight = 23.4, Foreground = Brush("#182230") };
        var description = new NativeCssTextBlock { Text = "退出前可保存当前修改，或放弃本次编辑。", FontFamily = FontFamilies,
            FontSize = 13, LineHeight = 20.15, Foreground = Brush("#667386"), TextWrapping = TextWrapping.Wrap };
        Children.Add(new Border { Padding = new Thickness(24, 22, 24, 18),
            Child = new StackPanel { Spacing = 7, Children = { heading, description } } });

        var save = Command("保存并退出", "#4318FF", "#FFFFFF");
        var discard = Command("放弃更改", "#00000000", "#000000");
        var resume = Command("继续编辑", "#00000000", "#000000");
        commands = [save, discard, resume];
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { save, discard, resume } };
        Children.Add(new Border { Background = Brush("#F7F8FA"), BorderBrush = Brush("#E1E5EB"),
            BorderThickness = new Thickness(0, 1, 0, 0), CornerRadius = new CornerRadius(0, 0, 7, 7),
            Padding = new Thickness(16, 12), Child = buttons });

        save.Click += async (_, _) =>
        {
            if (!IsEffectivelyVisible || !buttons.IsEnabled) return;
            buttons.IsEnabled = false;
            try { if (await trySave()) Completed?.Invoke(true); }
            finally { if (IsEffectivelyVisible) { buttons.IsEnabled = true; save.Focus(); } }
        };
        discard.Click += (_, _) => { if (buttons.IsEnabled) Completed?.Invoke(true); };
        resume.Click += (_, _) => { if (buttons.IsEnabled) Completed?.Invoke(false); };
    }

    public void MoveFocus(bool reverse)
    {
        if (!commands[0].IsEffectivelyEnabled) return;
        var focused = Array.FindIndex(commands, button => button.IsFocused);
        if (focused < 0) focused = reverse ? 0 : -1;
        var next = (focused + (reverse ? -1 : 1) + commands.Length) % commands.Length;
        commands[next].Focus(NavigationMethod.Tab);
    }

    private static Button Command(string text, string background, string foreground)
    {
        var label = new NativeCssTextBlock
        {
            Text = text, FontFamily = FontFamilies, FontSize = 12, FontWeight = FontWeight.Medium, LineHeight = 16,
            LetterSpacing = 15d / 14, Padding = new Thickness(0, 0, 15d / 14, 0),
            Foreground = Brush(foreground), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        var button = new Button
        {
            Content = label, Background = Brush(background), Foreground = label.Foreground, BorderThickness = default,
            CornerRadius = new CornerRadius(4), Height = 28, MinWidth = 50, MinHeight = 0, Padding = new Thickness(12.4375, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "color-action" }
        };
        AutomationProperties.SetName(button, text);
        return button;
    }

    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));
}
