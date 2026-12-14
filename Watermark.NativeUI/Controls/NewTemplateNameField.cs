using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

internal sealed class NewTemplateNameField : StackPanel, IDisposable
{
    public TextBox Input { get; } = new()
    {
        FontFamily = StudioTheme.UiFont, FontSize = 13, LineHeight = 20, Height = 36, MinHeight = 0, MinWidth = 0,
        Padding = new Thickness(11, 0), BorderThickness = default, Background = Brushes.Transparent,
        Foreground = StudioTheme.InkPrimary, VerticalContentAlignment = VerticalAlignment.Center, FocusAdorner = null,
        Classes = { "embedded-input" }
    };

    public NativeCssTextBlock Label { get; } = new()
    {
        Text = "模板名称", FontFamily = StudioTheme.UiFont, FontSize = 11, LineHeight = 15,
        FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkSecondary
    };

    private readonly Border box;
    private readonly NativeCssTextBlock error = new()
    {
        Text = "模板名称不能为空", FontFamily = StudioTheme.UiFont, FontSize = 11, LineHeight = 14,
        Foreground = StudioTheme.Danger, IsVisible = false
    };

    private bool validated, invalid, disposed;

    public NewTemplateNameField()
    {
        Spacing = 5;
        UseLayoutRounding = false;
        box = new Border
        {
            Child = Input, Height = 36, CornerRadius = new CornerRadius(8),
            Background = StudioTheme.ChromeSurface, BorderThickness = new Thickness(1),
            BorderBrush = StudioTheme.BorderStrong
        };
        Children.Add(box);
        Children.Add(error);
        AutomationProperties.SetAutomationId(this, "new-template-name");
        AutomationProperties.SetAutomationId(box, "new-template-name-outline");
        AutomationProperties.SetAutomationId(Input, "new-template-name-input");
        AutomationProperties.SetAutomationId(Label, "new-template-name-label");
        AutomationProperties.SetAutomationId(error, "new-template-name-error");
        Input.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<Border>("PART_BorderElement") is { } border)
            {
                border.Background = Brushes.Transparent;
                border.BorderBrush = Brushes.Transparent;
                border.BorderThickness = default;
            }
        };
        Input.TextChanged += (_, _) => { if (Input.IsFocused || validated) Validate(); Present(); };
        Input.GotFocus += (_, _) => Present();
        Input.LostFocus += (_, _) => { Validate(); Present(); };
        Input.PointerEntered += (_, _) => Present();
        Input.PointerExited += (_, _) => Present();
        Present();
    }

    private void Present()
    {
        Label.Foreground = invalid ? StudioTheme.Danger : Input.IsFocused ? StudioTheme.Accent : StudioTheme.InkSecondary;
        box.BorderBrush = invalid ? StudioTheme.Danger : Input.IsFocused ? StudioTheme.Accent : Input.IsPointerOver ? StudioTheme.InkMuted : StudioTheme.BorderStrong;
        box.BorderThickness = new Thickness(Input.IsFocused || invalid ? 1.5 : 1);
    }

    private void Validate()
    {
        if (disposed) return;
        validated = true;
        invalid = string.IsNullOrWhiteSpace(Input.Text);
        error.IsVisible = invalid;
        AutomationProperties.SetHelpText(Input, invalid ? error.Text : null);
    }

    public void Dispose() { disposed = true; }
}
