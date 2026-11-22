using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public enum InspectorResourceKind { Image, Font, Photo }

public sealed partial class TemplateInspector : DockPanel, IDisposable
{
    private WMTemplateEditorState editor = null!;
    private readonly StackPanel body = new() { Spacing = 0 };
    private readonly StackPanel header = new() { Spacing = 5, Margin = new Thickness(12, 10, 12, 9) };
    private StackPanel group = null!;
    private bool building;
    private bool applying;
    private bool queued;
    private bool disposed;
    private bool ownsTransaction;
    private bool keepTransformRatio = true;
    public Func<InspectorResourceKind, Task<string?>> PickResourceAsync { get; set; } = _ => Task.FromResult<string?>(null);
    public Action<string> ReportError { get; set; } = _ => { };
    public Func<WMDesignSceneFrame?> GetFrame { get; set; } = () => null;
    public Func<string, Task>? DeleteRequested { get; set; }
    public Action<string>? DuplicateRequested { get; set; }
    public Func<string, Task>? EditTextContentRequested { get; set; }
    private IWMControl? Selected => editor.SelectedControlId is { } id ? WMControlTree.Find(editor.Draft, id) : null;
    private const WMTemplateChangeKind LayoutPaint = WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint;

    public TemplateInspector()
    {
        Background = new SolidColorBrush(Color.Parse("#FBFBFC"));
        var heading = new Border { Child = header, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brush("#DCE1E8") };
        SetDock(heading, Dock.Top); Children.Add(heading);
        Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
    }

    public void Display(WMTemplateEditorState state)
    {
        if (ReferenceEquals(editor, state)) return;
        if (editor is not null) editor.DetailedChanged -= OnChanged;
        editor = state;
        editor.DetailedChanged += OnChanged;
        Refresh();
    }

    public void Clear()
    {
        EndNumber(true);
        if (editor is not null) editor.DetailedChanged -= OnChanged;
        editor = null!; header.Children.Clear(); body.Children.Clear();
    }

    private void OnChanged(WMTemplateChangeSet change)
    {
        if (!applying && change.Phase is WMTemplateChangePhase.Commit or WMTemplateChangePhase.Cancel)
            RefreshLater();
    }

    private void RefreshLater()
    {
        if (queued || disposed) return;
        queued = true;
        Dispatcher.UIThread.Post(() => { queued = false; if (!disposed) Refresh(); });
    }

    private void Refresh()
    {
        if (editor is null || disposed) return;
        building = true;
        try
        {
            header.Children.Clear(); body.Children.Clear();
            var node = Selected;
            var name = new TextBox { Text = node is null ? editor.Draft.Name : string.IsNullOrWhiteSpace(node.Name) ? Label(node) : node.Name, FontSize = 13,
                FontWeight = FontWeight.SemiBold, Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), IsEnabled = node?.IsLocked != true, MinHeight = 28 };
            var previous = name.Text;
            name.LostFocus += (_, _) =>
            {
                if (building || previous == name.Text) return;
                Write("修改名称", () => { if (node is null) editor.Draft.Name = name.Text ?? ""; else node.Name = name.Text ?? ""; }, WMTemplateChangeKind.Selection);
                previous = name.Text;
            };
            header.Children.Add(name);
            header.Children.Add(new TextBlock { Text = node is null ? "画布" : $"画布 / {Label(node)}", FontSize = 10, Foreground = Brush("#8994A2") });
            if (node is not null)
            {
                var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
                HeaderButton(commands, node.Enabled ? "eye" : "eye-slash", "显示或隐藏", () => Write("切换可见性", () => node.Enabled = !node.Enabled, LayoutPaint, true, true));
                HeaderButton(commands, node.IsLocked ? "lock" : "lock-open", "锁定或解锁", () => Write("锁定图层", () => node.IsLocked = !node.IsLocked, WMTemplateChangeKind.Selection, true, true));
                HeaderButton(commands, "copy", "复制", () => DuplicateRequested?.Invoke(node.ID));
                HeaderButton(commands, "trash", "删除", async () =>
                {
                    if (!node.IsLocked && DeleteRequested is not null) await DeleteRequested(node.ID);
                });
                header.Children.Add(commands);
            }
            if (node is null) BuildCanvas();
            else
            {
                switch (node)
                {
                    case WMContainer container: BuildContainer(container); break;
                    case WMText text: BuildText(text); break;
                    case WMLogo logo: BuildLogo(logo); break;
                    case WMLine line: BuildLine(line); break;
                }
                BuildStyle(node);
                if (node.Style.Position == WMPosition.Absolute) BuildTransform(node);
            }
            foreach (var section in body.Children.OfType<Border>()) section.IsEnabled = node?.IsLocked != true;
        }
        finally { building = false; }
    }

    private void Write(string label, Action mutation, WMTemplateChangeKind kind = LayoutPaint,
        bool refresh = false, bool allowLocked = false)
    {
        if (building || disposed || !allowLocked && Selected?.IsLocked == true) return;
        if (Selected is null && (kind & ~WMTemplateChangeKind.Selection) != WMTemplateChangeKind.None)
            kind |= WMTemplateChangeKind.Canvas;
        applying = true;
        try { editor.Mutate(label, mutation, kind, Selected is { } node ? [node.ID] : []); }
        catch (Exception ex) { ReportError(ex.Message); }
        finally { applying = false; }
        if (refresh) RefreshLater();
    }

    private void BeginNumber(string label, WMTemplateChangeKind kind)
    {
        if (editor.IsTransactionActive || building) return;
        applying = true;
        try { editor.BeginTransaction(label, kind, Selected is { } node ? [node.ID] : []); ownsTransaction = true; }
        finally { applying = false; }
    }

    private void EndNumber(bool cancel = false)
    {
        if (!ownsTransaction) return;
        ownsTransaction = false;
        applying = true;
        try { if (cancel) editor.CancelTransaction(); else editor.CommitTransaction(); }
        finally { applying = false; }
        if (cancel) RefreshLater();
    }

    private void Section(string title)
    {
        group = new StackPanel { Spacing = 9, Margin = new Thickness(12, 13, 12, 14) };
        group.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brush("#465365") });
        body.Children.Add(new Border { Child = group, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brush("#E1E5EB") });
    }

    private InspectorNumericField Number(string label, double value, double min, double max, double step, Action<double> set,
        WMTemplateChangeKind kind = LayoutPaint)
    {
        var field = new InspectorNumericField(label, value, min, max, step,
            next => { BeginNumber(label, kind); Write(label, () => set(next), kind); }, () => BeginNumber(label, kind),
            () => EndNumber(), () => EndNumber(true));
        group.Children.Add(field);
        return field;
    }

    private void Text(string label, string? value, Action<string> set, WMTemplateChangeKind kind = LayoutPaint)
    {
        var field = new StackPanel { Spacing = 5 };
        field.Children.Add(new TextBlock { Text = label, FontSize = 11 });
        var input = new TextBox { Text = value ?? "", FontSize = 12, MinHeight = 30 };
        global::Avalonia.Automation.AutomationProperties.SetName(input, label);
        var last = input.Text;
        void Commit()
        {
            if (building || last == input.Text) return;
            Write(label, () => set(input.Text ?? ""), kind); last = input.Text;
        }
        input.LostFocus += (_, _) => Commit();
        input.KeyDown += (_, e) => { if (e.Key == global::Avalonia.Input.Key.Enter) { Commit(); e.Handled = true; } };
        field.Children.Add(input); group.Children.Add(field);
    }

    private void Toggle(string label, bool value, Action<bool> set, WMTemplateChangeKind kind = LayoutPaint, bool enabled = true)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 28 };
        row.Children.Add(new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        var toggle = new ToggleSwitch { IsChecked = value, FontSize = 11, IsEnabled = enabled,
            MinWidth = 0, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        global::Avalonia.Automation.AutomationProperties.SetName(toggle, label);
        toggle.IsCheckedChanged += (_, _) => Write(label, () => set(toggle.IsChecked == true), kind, true);
        Grid.SetColumn(toggle, 1); row.Children.Add(toggle); group.Children.Add(row);
    }

    private sealed record Choice<T>(T Value, string Label) { public override string ToString() => Label; }
    private void Options<T>(string label, T value, IEnumerable<(T Value, string Label)> values,
        Action<T> set, WMTemplateChangeKind kind = LayoutPaint, bool enabled = true)
    {
        var choices = values.Select(pair => new Choice<T>(pair.Value, pair.Label)).ToArray();
        var row = new StackPanel { Spacing = 5 };
        row.Children.Add(new TextBlock { Text = label, FontSize = 11 });
        var input = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, value)),
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 30, FontSize = 12, IsEnabled = enabled };
        global::Avalonia.Automation.AutomationProperties.SetName(input, label);
        input.SelectionChanged += (_, _) =>
        {
            if (input.SelectedItem is Choice<T> choice && !EqualityComparer<T>.Default.Equals(choice.Value, value))
                Write(label, () => set(choice.Value), kind, true);
        };
        row.Children.Add(input); group.Children.Add(row);
    }

    private void Button(string label, string icon, Func<Task> action)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new PhosphorIcon(icon)); content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, FontSize = 11, Classes = { "tool" } };
        global::Avalonia.Automation.AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => { try { await action(); } catch (Exception ex) { ReportError(ex.Message); } };
        group.Children.Add(button);
    }

    private static void HeaderButton(StackPanel panel, string icon, string label, Action action)
    {
        var button = new Button { Content = new PhosphorIcon(icon), Width = 28, Height = 26, MinHeight = 26, Padding = new Thickness(0), Classes = { "tool" } };
        global::Avalonia.Automation.AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label); button.Click += (_, _) => action(); panel.Children.Add(button);
    }

    private void ColorField(string label, string? value, Action<string> set)
    {
        group.Children.Add(new InspectorColorField(label, value,
            next => Write(label, () => set(next)), () => BeginNumber(label, LayoutPaint),
            () => EndNumber(), () => EndNumber(true), ReportError));
    }

    private void Thickness(string label, WMThickness thickness, double min = -25, double max = 25,
        WMTemplateChangeKind kind = LayoutPaint)
    {
        Number(label + "上", thickness.Top, min, max, .1, value => thickness.Top = value, kind);
        Number(label + "右", thickness.Right, min, max, .1, value => thickness.Right = value, kind);
        Number(label + "下", thickness.Bottom, min, max, .1, value => thickness.Bottom = value, kind);
        Number(label + "左", thickness.Left, min, max, .1, value => thickness.Left = value, kind);
    }

    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
    private static string Label(IWMControl node) => node switch { WMText => "文字", WMLogo => "图片", WMLine => "分割线", _ => "容器" };
    public void Dispose()
    {
        if (disposed) return;
        EndNumber(true); disposed = true;
        if (editor is not null) editor.DetailedChanged -= OnChanged;
    }
}
