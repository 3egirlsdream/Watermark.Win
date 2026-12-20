using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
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
    private readonly bool touch;

    private bool validated, invalid, disposed;

    public NewTemplateNameField(bool touch = false)
    {
        this.touch = touch;
        Spacing = touch ? 4 : 5;
        UseLayoutRounding = false;
        box = new Border
        {
            Child = Input,
            Height = touch ? 42 : 36,
            CornerRadius = new CornerRadius(touch ? 12 : 8),
            Background = touch ? Brushes.Transparent : StudioTheme.ChromeSurface,
            BorderThickness = new Thickness(touch ? 0 : 1),
            BorderBrush = touch ? Brushes.Transparent : StudioTheme.BorderStrong
        };
        if (touch)
        {
            Input.FontSize = 15;
            Input.LineHeight = 22;
            Input.Height = 42;
            Input.Padding = new Thickness(12, 0);
            Input.Bind(TextBox.ForegroundProperty, new DynamicResourceExtension("TextPrimaryBrush"));
            Label.FontSize = 14.5;
            Label.LineHeight = 20;
            Label.FontWeight = FontWeight.Medium;
            Label.VerticalAlignment = VerticalAlignment.Center;
            Label.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextPrimaryBrush"));
            error.Margin = new Thickness(4, 0, 0, 0);
            error.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("DangerBrush"));
            VerticalAlignment = VerticalAlignment.Center;
        }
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
                border.BoxShadow = default;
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
        if (touch)
        {
            if (invalid)
            {
                Label.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("DangerBrush"));
                box.Bind(Border.BackgroundProperty, new DynamicResourceExtension("SurfaceMutedBrush"));
                box.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("DangerBrush"));
                box.BorderThickness = new Thickness(1.2);
                box.BoxShadow = default;
            }
            else if (Input.IsFocused)
            {
                Label.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("AccentTextBrush"));
                box.Bind(Border.BackgroundProperty, new DynamicResourceExtension("SurfaceBrush"));
                box.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"));
                box.BorderThickness = new Thickness(1.2);
                box.BoxShadow = BoxShadows.Parse("0 0 0 3 #1F2563EB");
            }
            else
            {
                Label.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextPrimaryBrush"));
                box.Bind(Border.BackgroundProperty, new DynamicResourceExtension("WindowBackgroundBrush"));
                box.BorderBrush = Brushes.Transparent;
                box.BorderThickness = new Thickness(0);
                box.BoxShadow = default;
            }
            return;
        }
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
