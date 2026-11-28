using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed class DesktopAppliedTemplateFooter : Border
{
    private readonly CheckBox scope;
    private readonly TextBlock scopeLabel;
    private readonly Button cancel, fullEditor, apply;
    private readonly TextBlock applyLabel;
    private bool presenting;

    public event Action<WMApplyScope>? ScopeChanged;
    public event Action? CancelRequested, FullEditorRequested, ApplyRequested;

    public DesktopAppliedTemplateFooter()
    {
        UseLayoutRounding = false;
        Background = Brush("#FAFFFFFF");
        BorderBrush = Brush("#D7DDE6");
        BorderThickness = new Thickness(0, 1, 0, 0);
        BoxShadow = BoxShadows.Parse("0 -8 24 0 #0F233142");
        Padding = new Thickness(12);
        Id(this, "applied-footer");

        scopeLabel = Label("", 18, "#3F4B5A");
        scopeLabel.HorizontalAlignment = HorizontalAlignment.Left;
        scope = new CheckBox
        {
            Content = scopeLabel, Height = 18, MinHeight = 0, Padding = default,
            HorizontalAlignment = HorizontalAlignment.Stretch, Template = ScopeTemplate(),
            ClipToBounds = false, FocusAdorner = null, Classes = { "applied-scope-check" }
        };
        Id(scope, "applied-scope");
        Id(scopeLabel, "applied-scope-label");
        scope.IsCheckedChanged += (_, _) =>
        {
            if (!presenting) ScopeChanged?.Invoke(scope.IsChecked == true ? WMApplyScope.Selected : WMApplyScope.Current);
        };

        cancel = Command("取消预览", "cancel", false, out _);
        fullEditor = Command("完整编辑", "full-editor", false, out _);
        apply = Command("应用模板", "apply", true, out applyLabel);
        cancel.Click += (_, _) => CancelRequested?.Invoke();
        fullEditor.Click += (_, _) => FullEditorRequested?.Invoke();
        apply.Click += (_, _) => ApplyRequested?.Invoke();
        var applyFrame = new Border
        {
            Child = apply, CornerRadius = new CornerRadius(4),
            BoxShadow = BoxShadows.Parse("0 3 1 -2 #33000000, 0 2 2 0 #24000000, 0 1 5 0 #1F000000")
        };
        Grid.SetColumn(fullEditor, 1);
        Grid.SetRow(applyFrame, 1);
        var actions = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("36,36"),
            ColumnSpacing = 8, RowSpacing = 8, Children = { cancel, fullEditor, applyFrame }
        };
        Id(actions, "applied-actions");
        Child = new StackPanel { Spacing = 10, Children = { scope, actions } };
        Present(WMApplyScope.Current, 0, false, false);
    }

    public void Present(WMApplyScope selection, int selectedCount, bool ready, bool busy, bool allowScopeChangeWhileBusy = false)
    {
        presenting = true;
        scope.IsChecked = selection == WMApplyScope.Selected;
        presenting = false;
        scopeLabel.Text = $"同时应用到已选 {selectedCount} 张图片";
        AutomationProperties.SetName(scope, scopeLabel.Text);
        applyLabel.Text = selection == WMApplyScope.Selected && selectedCount > 0
            ? $"应用模板到 {selectedCount} 张图片"
            : "应用模板到当前图片";
        scope.IsEnabled = !busy || allowScopeChangeWhileBusy;
        cancel.IsEnabled = !busy;
        fullEditor.IsEnabled = apply.IsEnabled = ready && !busy;
    }

    private static FuncControlTemplate<CheckBox> ScopeTemplate() => new((parent, names) =>
    {
        var square = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(2), Background = Brushes.White,
            BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        Id(square, "applied-scope-box");
        var check = new PhosphorIcon("check") { Width = 13, Height = 13, IsHitTestVisible = false };
        TextElement.SetForeground(check, Brushes.White);
        square.Child = check;
        square.Bind(BackgroundProperty, new Binding(nameof(ToggleButton.IsChecked))
        { Source = parent, Converter = new FuncValueConverter<bool?, IBrush>(value => value == true ? Brush("#1769D2") : Brushes.White) });
        square.Bind(BorderBrushProperty, new Binding(nameof(ToggleButton.IsChecked))
        { Source = parent, Converter = new FuncValueConverter<bool?, IBrush>(value => value == true ? Brush("#1769D2") : Brush("#767676")) });
        check.Bind(IsVisibleProperty, new Binding(nameof(ToggleButton.IsChecked))
        { Source = parent, Converter = new FuncValueConverter<bool?, bool>(value => value == true) });
        var outline = new DesktopAccountFocusOutline
        {
            Margin = new Thickness(-4), TargetCornerRadius = new CornerRadius(3),
            SnapToDevicePixels = true, IsHitTestVisible = false
        };
        var indicator = new Grid
        {
            Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center,
            Children = { square, outline }
        };
        var text = new ContentPresenter { Name = "PART_ContentPresenter", VerticalContentAlignment = VerticalAlignment.Center };
        names.Register(text.Name, text);
        text.Bind(ContentPresenter.ContentProperty, new TemplateBinding(ContentControl.ContentProperty), BindingPriority.Template);
        Grid.SetColumn(text, 1);
        return new Grid
        {
            Background = Brushes.Transparent, ColumnDefinitions = new ColumnDefinitions("16,*"), ColumnSpacing = 8,
            Children = { indicator, text }
        };
    });

    private static Button Command(string text, string id, bool primary, out TextBlock label)
    {
        var color = primary ? "#FFFFFF" : "#000000";
        label = Label(text, 16, color);
        label.FontWeight = FontWeight.Medium;
        label.LetterSpacing = 1.07142857;
        // The CSS content box includes a final letter-spacing advance.
        label.Padding = new Thickness(label.LetterSpacing / 2, 0);
        label.TextAlignment = TextAlignment.Center;
        Id(label, "applied-" + id + "-label");
        var button = new Button
        {
            Height = 36, MinHeight = 36, MinWidth = 64, CornerRadius = new CornerRadius(4),
            Padding = new Thickness(16, 0), BorderThickness = default,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = primary ? Brush("#4318FF") : Brushes.Transparent, Foreground = Brush(color),
            Content = label, Classes = { "desktop-confirm-action" }
        };
        Id(button, "applied-" + id);
        AutomationProperties.SetName(button, text);
        return button;
    }

    private static NativeCssTextBlock Label(string text, double lineHeight, string color) =>
        DesktopColorTypography.Text(text, 12, lineHeight, color);
    private static IBrush Brush(string hex) => DesktopColorTypography.Brush(hex);
    private static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, id);
}
