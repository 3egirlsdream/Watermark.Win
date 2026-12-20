using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateLayoutPanel : StackPanel, IDisposable
{
    private const WMTemplateChangeKind LayoutPaint = WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint;
    private readonly bool workbench;
    private WMTemplateEditorState? editor;
    private (WMTemplateEditorState Owner, string Label)? transaction;
    private bool applying, queued, disposed;
    private long fieldVersion;
    private (string Label, bool Track, NavigationMethod Navigation)? numericFocusAfterCancel;
    private string? presentedSelection;
    private StackPanel group = null!;
    private readonly List<InspectorNumericField> numbers = [];
    private readonly List<NativeSelect> selects = [];
    private readonly List<Action> inputCommits = [];
    private readonly List<TextBlock> inputErrors = [];

    public Func<WMDesignSceneFrame?> GetFrame { get; set; } = () => null;
    public Func<(int Width, int Height)?> PrimarySourceSize { get; set; } = () => null;
    public Action<string> ReportError { get; set; } = _ => { };
    private bool ownsTransaction => transaction is not null;

    public TemplateLayoutPanel(bool workbench = false)
    {
        this.workbench = workbench;
        Margin = new Thickness(10);
        Spacing = 8;
        AutomationProperties.SetAutomationId(this, "template-layout-panel");
    }

    public void Display(WMTemplateEditorState? state)
    {
        if (ReferenceEquals(editor, state)) return;
        if (editor is { } previous) previous.DetailedChanged -= OnChanged;
        EndNumber(cancel: true);
        editor = state;
        if (editor is not null) editor.DetailedChanged += OnChanged;
        Refresh();
    }

    public bool CommitPendingInputs()
    {
        foreach (var commit in inputCommits.ToArray()) commit();
        foreach (var field in numbers.ToArray()) field.CloseEditor();
        EndNumber();
        return inputErrors.All(error => !error.IsVisible);
    }

    public void CloseEditors()
    {
        foreach (var select in selects) select.IsDropDownOpen = false;
        foreach (var field in numbers.ToArray()) field.CloseEditor();
        EndNumber();
    }

    private void OnChanged(WMTemplateChangeSet change)
    {
        if (!applying && change.Phase is WMTemplateChangePhase.Commit or WMTemplateChangePhase.Cancel)
        {
            // A selection change cannot leave the previous node's slider transaction open.
            if (change.IsSelectionOnly) EndNumber();
            RefreshLater();
        }
    }

    private void RefreshLater()
    {
        if (queued || disposed) return;
        queued = true;
        Dispatcher.UIThread.Post(() => { queued = false; if (!disposed) Refresh(); });
    }

    private void Refresh()
    {
        if (transaction is not null) return;
        var selection = editor?.SelectedControlId;
        var focus = presentedSelection == selection ? numericFocusAfterCancel ?? CaptureNumericFocus() : null;
        numericFocusAfterCancel = null;
        presentedSelection = selection;
        ClearFields();
        if (editor is null) return;
        var draft = editor.Draft;
        var node = selection is not null ? WMControlTree.Find(draft, selection) : null;
        if (!workbench || node is null) BuildCanvas(draft);
        Children.Add(DesktopColorTypography.Text("当前组件布局", 12, 18, "#465365", 750));
        if (node is not null)
        {
            BuildNode(draft, node);
            if (workbench) BuildCanvas(draft);
        }
        else
        {
            Section("选择组件");
            AddField(new TextBlock
            {
                Text = "点击画布中的组件即可调整尺寸和布局",
                FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = StudioTheme.InkSecondary
            }, "选择组件");
        }
        if (focus is { } remembered) RestoreNumericFocus(remembered);
    }

    private (string Label, bool Track, NavigationMethod Navigation)? CaptureNumericFocus()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Control focused) return null;
        var field = numbers.FirstOrDefault(item => item.IsVisualAncestorOf(focused));
        return field is not null && AutomationProperties.GetName(field.Track) is { } label
            ? (label, ReferenceEquals(focused, field.Track), focused.Classes.Contains(":focus-visible")
                ? NavigationMethod.Tab : NavigationMethod.Pointer)
            : null;
    }

    private void RestoreNumericFocus((string Label, bool Track, NavigationMethod Navigation) focus)
    {
        var field = numbers.FirstOrDefault(item => item.IsEffectivelyEnabled
            && AutomationProperties.GetName(item.Track) == focus.Label);
        if (field is null) return;
        if (focus.Track) { field.Track.Focus(focus.Navigation); return; }
        var manager = TopLevel.GetTopLevel(this)?.FocusManager;
        var fallback = manager?.GetFocusedElement();
        // The numeric text box is created during the next layout.
        Dispatcher.UIThread.Post(() =>
        {
            if (disposed || !numbers.Contains(field) || !field.IsEffectivelyEnabled || !field.IsEffectivelyVisible
                || manager?.GetFocusedElement() is { } current && !ReferenceEquals(current, fallback)) return;
            field.Number.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus(focus.Navigation);
        }, DispatcherPriority.Loaded);
    }

    private void ClearFields()
    {
        fieldVersion++;
        foreach (var select in selects) select.IsDropDownOpen = false;
        foreach (var field in numbers) field.Dispose();
        selects.Clear();
        numbers.Clear();
        inputCommits.Clear();
        inputErrors.Clear();
        Children.Clear();
    }

    private Func<bool> CurrentContext()
    {
        var owner = editor;
        var draft = owner?.Draft;
        var selection = owner?.SelectedControlId;
        var version = fieldVersion;
        return () => !disposed && version == fieldVersion && ReferenceEquals(editor, owner)
            && ReferenceEquals(owner?.Draft, draft) && owner?.SelectedControlId == selection;
    }

    private void BeginNumber(string label, WMTemplateChangeKind kind)
    {
        if (editor is not { IsTransactionActive: false } owner || !CanEdit(owner, kind)) return;
        owner.BeginTransaction(label, kind, ChangeIds(owner, kind));
        transaction = (owner, label);
    }

    private void EndNumber(bool cancel = false)
    {
        if (transaction is not { } edit) return;
        transaction = null;
        if (cancel) numericFocusAfterCancel = CaptureNumericFocus();
        applying = true;
        try
        {
            if (cancel) edit.Owner.CancelTransaction();
            else edit.Owner.CommitTransaction(reuseLatestPreview: true);
        }
        finally { applying = false; }
        if (cancel) RefreshLater();
    }

    private void Write(string label, Action change, WMTemplateChangeKind kind, bool refresh = false)
    {
        if (disposed || editor is not { } owner || !IsEffectivelyEnabled || !CanEdit(owner, kind)
            || owner.IsTransactionActive && transaction?.Label != label) return;
        applying = true;
        try { owner.Mutate(label, change, kind, ChangeIds(owner, kind)); }
        catch (Exception error) { ReportError(error.Message); refresh = true; }
        finally { applying = false; }
        if (refresh) RefreshLater();
    }

    private static bool CanEdit(WMTemplateEditorState owner, WMTemplateChangeKind kind) =>
        kind.HasFlag(WMTemplateChangeKind.Canvas) || owner.SelectedControlId is not { } id
        || WMControlTree.Find(owner.Draft, id)?.IsLocked != true;

    private static string[] ChangeIds(WMTemplateEditorState owner, WMTemplateChangeKind kind) =>
        !kind.HasFlag(WMTemplateChangeKind.Canvas) && owner.SelectedControlId is { } id ? [id] : [];

    private void Section(string title, bool enabled = true)
    {
        group = new StackPanel { Spacing = 8, IsEnabled = enabled };
        group.Children.Add(DesktopColorTypography.Text(title, 11, 16.5, "#465365", 780));
        AddCard(group);
    }

    private void AddCard(Control child)
    {
        Children.Add(new Border
        {
            Background = StudioTheme.CardSurface, BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Child = child
        });
    }

    private void AddField(Control field, string label)
    {
        if (AutomationProperties.GetName(field) is null) AutomationProperties.SetName(field, label);
        group.Children.Add(field);
    }

    private InspectorNumericField Number(string label, double value, double min, double max, double step, Action<double> set,
        WMTemplateChangeKind kind = LayoutPaint, string unit = "%")
    {
        var current = CurrentContext();
        var field = new InspectorNumericField(label, value, min, max, step, next =>
        {
            if (!current()) return;
            BeginNumber(label, kind);
            if (transaction?.Label == label) Write(label, () => set(next), kind);
        }, () => { if (current()) BeginNumber(label, kind); },
        () => { if (transaction?.Label == label) EndNumber(); },
        () => { if (transaction?.Label == label) EndNumber(cancel: true); },
        unit, desktopInspector: true, responsive: workbench);
        numbers.Add(field);
        AddField(field, label);
        return field;
    }

    private void ThicknessFields(string label, WMThickness thickness, double min, double max,
        WMTemplateChangeKind kind)
    {
        Number(label + "上", thickness.Top, min, max, .1, value => thickness.Top = value, kind);
        Number(label + "右", thickness.Right, min, max, .1, value => thickness.Right = value, kind);
        Number(label + "下", thickness.Bottom, min, max, .1, value => thickness.Bottom = value, kind);
        Number(label + "左", thickness.Left, min, max, .1, value => thickness.Left = value, kind);
    }

    private void Toggle(string label, bool value, Action<bool> set, WMTemplateChangeKind kind = LayoutPaint)
    {
        var field = new InspectorSwitchField(label, value, false, false);
        var current = CurrentContext();
        field.Toggle.IsCheckedChanged += (_, _) =>
        {
            if (current()) Write(label, () => set(field.Toggle.IsChecked == true), kind, refresh: true);
        };
        AddField(field, label);
    }

    private void Options<T>(string label, T value, InspectorOption<T>[] choices, Action<T> set,
        WMTemplateChangeKind kind = LayoutPaint, bool fixedSelection = false)
    {
        var current = CurrentContext();
        AddField(new InspectorOptionGroup<T>(label, value, choices, next =>
        {
            if (current()) Write(label, () => set(next), kind, refresh: true);
        }, desktopTypography: true, fixedSelection: fixedSelection, wrapOptions: workbench), label);
    }

    private void VisualCards<T>(string label, T value, (T Value, string Label)[] choices,
        Func<T, Control> previewFactory, Action<T> set, WMTemplateChangeKind kind = LayoutPaint)
    {
        var current = CurrentContext();
        AddField(new InspectorVisualCardGroup<T>(label, value, choices, previewFactory, next =>
        {
            if (current()) Write(label, () => set(next), kind, refresh: true);
        }, desktopTypography: true), label);
    }

    private sealed record Choice<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }

    private void Select<T>(string label, T value, IEnumerable<(T Value, string Label)> choices, Action<T> set,
        WMTemplateChangeKind kind = LayoutPaint)
    {
        var current = CurrentContext();
        var items = choices.Select(choice => new Choice<T>(choice.Value, choice.Label)).ToArray();
        var select = new NativeSelect
        {
            ItemsSource = items,
            SelectedItem = items.FirstOrDefault(item => EqualityComparer<T>.Default.Equals(item.Value, value))
        };
        select.SelectionChanged += (_, _) =>
        {
            if (current() && select.SelectedItem is Choice<T> item && !EqualityComparer<T>.Default.Equals(item.Value, value))
                Write(label, () => set(item.Value), kind, refresh: true);
        };
        AutomationProperties.SetName(select, label);
        selects.Add(select);
        AddField(new StackPanel
        {
            Spacing = 4, Children = { new TextBlock { Text = label, FontSize = 11 }, select }
        }, label);
    }

    private Button Command(string label, string? icon, Action action, bool showLabel = true)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) content.Children.Add(new PhosphorIcon(icon) { Width = 14, Height = 14 });
        if (showLabel) content.Children.Add(new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = content, Padding = new Thickness(7, 4), MinHeight = 26, MinWidth = 0,
            Classes = { "color-action" }, HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = StudioTheme.SubtleSurface, Foreground = StudioTheme.InkPrimary,
            BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5)
        };
        var current = CurrentContext();
        button.Click += (_, _) => { if (current() && button.IsEffectivelyEnabled && button.IsEffectivelyVisible) action(); };
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        return button;
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    public void Dispose()
    {
        if (disposed) return;
        Display(null);
        disposed = true;
    }
}
