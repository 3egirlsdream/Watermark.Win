using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed class DesktopAppliedTemplateFooter : Border
{
    private readonly CheckBox scope;
    private readonly TextBlock scopeLabel;
    private readonly Button cancel, saveTemplate, apply;
    private readonly TextBlock applyLabel;
    private bool presenting;

    public event Action<WMApplyScope>? ScopeChanged;
    public event Action? CancelRequested, SaveTemplateRequested, ApplyRequested;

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

        cancel = Command("取消预览", "cancel", false, subtle: false, out _);
        saveTemplate = Command("保存为模板", "save-template", false, subtle: true, out _);
        apply = Command("应用模板", "apply", true, subtle: false, out applyLabel);
        cancel.Click += (_, _) => CancelRequested?.Invoke();
        saveTemplate.Click += (_, _) => SaveTemplateRequested?.Invoke();
        apply.Click += (_, _) => ApplyRequested?.Invoke();
        Grid.SetColumn(saveTemplate, 1);
        Grid.SetRow(apply, 1);
        Grid.SetColumnSpan(apply, 2);
        var actions = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("34,38"),
            ColumnSpacing = 8, RowSpacing = 8, Children = { cancel, saveTemplate, apply }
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
        saveTemplate.IsEnabled = apply.IsEnabled = ready && !busy;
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
        square.Bind(BackgroundProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, value => value == true ? Brush("#1769D2") : Brushes.White));
        square.Bind(BorderBrushProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, value => value == true ? Brush("#1769D2") : Brush("#767676")));
        check.Bind(IsVisibleProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, value => value == true));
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

    private static Button Command(string text, string id, bool primary, bool subtle, out TextBlock label)
    {
        var color = primary ? "#FFFFFF" : subtle ? "#1D4ED8" : "#334155";
        label = Label(text, 16, color);
        label.FontWeight = primary ? FontWeight.SemiBold : FontWeight.Medium;
        label.TextAlignment = TextAlignment.Center;
        Id(label, "applied-" + id + "-label");
        var button = new DesktopRippleButton
        {
            Height = primary ? 38 : 34, MinHeight = primary ? 38 : 34, MinWidth = 64,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 0),
            BorderThickness = primary ? default : new Thickness(1),
            BorderBrush = primary ? null : subtle ? StudioTheme.AccentBorder : StudioTheme.BorderStrong,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = primary ? StudioTheme.Accent : subtle ? StudioTheme.AccentSoft : StudioTheme.ChromeSurface,
            Foreground = Brush(color),
            ClipToBounds = false, Content = label, Classes = { "desktop-confirm-action", "desktop-action" }
        };
        RenderOptions.SetRequiresFullOpacityHandling(button, true);
        button.Classes.Set("desktop-elevated-action", primary);
        Id(button, "applied-" + id);
        AutomationProperties.SetName(button, text);
        return button;
    }

    private static NativeCssTextBlock Label(string text, double lineHeight, string color) =>
        DesktopColorTypography.Text(text, 12, lineHeight, color);
    private static IBrush Brush(string hex) => DesktopColorTypography.Brush(hex);
    private static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, id);
}
