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
    private bool applying, flushingInputs;
    private bool queued;
    private bool disposed;
    private bool ownsTransaction;
    private long fieldsVersion;
    private WMTemplateEditorState? transactionOwner;
    private bool keepTransformRatio = true;
    private readonly List<INativeNumericPresentation> numericFields = [];
    private readonly List<InspectorColorField> colorFields = [];
    private readonly List<Action> inputCommits = [];
    private readonly List<TextBlock> inputErrors = [];
    public bool MobileStyle { get; init; }
    public Func<NativeNumericRequest, INativeNumericPresentation>? NumericFactory { get; init; }
    private WMTemplateMobileInspectorSection? sectionFilter;
    public WMTemplateMobileInspectorSection? SectionFilter
    {
        get => sectionFilter;
        set { if (sectionFilter == value) return; CloseEditors(); sectionFilter = value; Refresh(); }
    }
    private bool Show(params WMTemplateMobileInspectorSection[] sections) => sectionFilter is null || sections.Contains(sectionFilter.Value);
    public void CloseEditors()
    {
        foreach (var field in numericFields.ToArray()) field.CloseEditor();
        foreach (var field in colorFields.ToArray()) field.ClosePalette();
        EndNumber();
    }
    public bool FocusName()
    {
        if (disposed || editor is null) return false;
        if (queued)
        {
            var owner = editor; var selection = editor.SelectedControlId;
            Dispatcher.UIThread.Post(() => { if (ReferenceEquals(editor, owner) && editor.SelectedControlId == selection) FocusName(); });
            return true;
        }
        if (disposed || header.Children.OfType<TextBox>().FirstOrDefault() is not { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } input) return false;
        var focused = input.Focus(); if (focused) input.SelectAll(); return focused;
    }
    public bool CommitPendingInputs()
    { flushingInputs = true; try { foreach (var commit in inputCommits.ToArray()) commit(); foreach (var field in colorFields.ToArray()) field.CommitPendingText(force: true); } finally { flushingInputs = false; } return !inputErrors.Any(error => error.IsEffectivelyVisible); }
    private void DisposeFields()
    {
        fieldsVersion++;
        foreach (var field in numericFields) field.Dispose(); numericFields.Clear();
        foreach (var field in colorFields) field.Dispose(); colorFields.Clear(); inputCommits.Clear(); inputErrors.Clear();
    }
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
        EndNumber(true);
        if (editor is not null) editor.DetailedChanged -= OnChanged;
        editor = state;
        editor.DetailedChanged += OnChanged;
        Refresh();
    }

    public void Clear()
    {
        EndNumber(true);
        if (editor is not null) editor.DetailedChanged -= OnChanged;
        editor = null!; DisposeFields(); header.Children.Clear(); body.Children.Clear();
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
            DisposeFields(); header.Children.Clear(); body.Children.Clear();
            var node = Selected;
            var name = new TextBox { Text = node is null ? editor.Draft.Name : string.IsNullOrWhiteSpace(node.Name) ? Label(node) : node.Name, FontSize = 13,
                FontWeight = FontWeight.SemiBold, Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), IsEnabled = node?.IsLocked != true, MinHeight = MobileStyle ? 40 : 28,
                VerticalContentAlignment = VerticalAlignment.Center };
            var previous = name.Text; var current = CurrentContext();
            void CommitName()
            {
                if (building || !current() || previous == name.Text) return;
                Write("修改名称", () => { if (node is null) editor.Draft.Name = name.Text ?? ""; else node.Name = name.Text ?? ""; }, WMTemplateChangeKind.Selection);
                previous = name.Text;
            }
            inputCommits.Add(CommitName); name.LostFocus += (_, _) => CommitName();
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
        bool refresh = false, bool allowLocked = false, Action<string>? error = null)
    {
        if (building || disposed || editor is null || !IsEffectivelyEnabled && !flushingInputs || !allowLocked && Selected?.IsLocked == true) return;
        if (Selected is null && (kind & ~WMTemplateChangeKind.Selection) != WMTemplateChangeKind.None)
            kind |= WMTemplateChangeKind.Canvas;
        applying = true;
        try { editor.Mutate(label, mutation, kind, Selected is { } node ? [node.ID] : []); }
        catch (Exception ex) { (error ?? ReportError)(ex.Message); }
        finally { applying = false; }
        if (refresh) RefreshLater();
    }

    private void BeginNumber(string label, WMTemplateChangeKind kind)
    {
        if (editor is null || editor.IsTransactionActive || building || disposed || !IsEffectivelyEnabled) return;
        applying = true;
        try { editor.BeginTransaction(label, kind, Selected is { } node ? [node.ID] : []); ownsTransaction = true; transactionOwner = editor; }
        finally { applying = false; }
    }

    private void EndNumber(bool cancel = false)
    {
        if (!ownsTransaction) return;
        ownsTransaction = false; var owner = transactionOwner; transactionOwner = null;
        applying = true;
        try { if (cancel) owner?.CancelTransaction(); else owner?.CommitTransaction(); }
        finally { applying = false; }
        if (cancel) RefreshLater();
    }

    private void Section(string title)
    {
        group = new StackPanel { Spacing = 9, Margin = new Thickness(12, 13, 12, 14) };
        var heading = MobileStyle && sectionFilter == WMTemplateMobileInspectorSection.TextTypography && title == "文字" ? "字体"
            : MobileStyle && sectionFilter == WMTemplateMobileInspectorSection.TextFormat && title == "文字" ? "排版"
            : MobileStyle && sectionFilter == WMTemplateMobileInspectorSection.LogoSizing && title == "图片" ? "缩放" : title;
        group.Children.Add(new TextBlock { Text = heading, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brush("#465365") });
        body.Children.Add(new Border { Child = group, IsVisible = SectionVisible(title), BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brush("#E1E5EB") });
    }

    private INativeNumericPresentation Number(string label, double value, double min, double max, double step, Action<double> set,
        WMTemplateChangeKind kind = LayoutPaint)
    {
        var current = CurrentContext();
        var request = new NativeNumericRequest(label, value, min, max, step,
            next => { if (!current()) return; BeginNumber(label, kind); if (ownsTransaction) Write(label, () => set(next), kind); }, () => { if (current()) BeginNumber(label, kind); },
            () => EndNumber(), () => EndNumber(true));
        var field = NumericFactory?.Invoke(request) ?? new InspectorNumericField(label, value, min, max, step,
            request.Changed, request.Begin, request.End, request.Cancel);
        numericFields.Add(field); AddField(field.View, label);
        return field;
    }

    private void Text(string label, string? value, Action<string> set, WMTemplateChangeKind kind = LayoutPaint)
    {
        var field = new StackPanel { Spacing = 5 };
        field.Children.Add(new TextBlock { Text = label, FontSize = 11 });
        var input = new TextBox { Text = value ?? "", FontSize = 12, MinHeight = MobileStyle ? 40 : 30, VerticalContentAlignment = VerticalAlignment.Center };
        global::Avalonia.Automation.AutomationProperties.SetName(input, label);
        var last = input.Text; var current = CurrentContext();
        var validation = new TextBlock { IsVisible = false, FontSize = 10, Foreground = Brush("#BA3346"), TextWrapping = TextWrapping.Wrap }; inputErrors.Add(validation);
        void Commit()
        {
            if (building || !current() || last == input.Text) return;
            var valid = true;
            Write(label, () => set(input.Text ?? ""), kind, error: message => { valid = false; if (MobileStyle) { validation.Text = message; validation.IsVisible = true; } else ReportError(message); });
            if (valid) { last = input.Text; validation.IsVisible = false; }
        }
        inputCommits.Add(Commit);
        input.LostFocus += (_, _) => Commit();
        input.KeyDown += (_, e) => { if (e.Key == global::Avalonia.Input.Key.Enter) { Commit(); e.Handled = true; } };
        field.Children.Add(input); field.Children.Add(validation); AddField(field, label);
    }

    private void Toggle(string label, bool value, Action<bool> set, WMTemplateChangeKind kind = LayoutPaint, bool enabled = true)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 28 };
        row.Children.Add(new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        var toggle = new ToggleSwitch { IsChecked = value, FontSize = 11, IsEnabled = enabled,
            MinWidth = 0, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        global::Avalonia.Automation.AutomationProperties.SetName(toggle, label);
        var current = CurrentContext();
        toggle.IsCheckedChanged += (_, _) => { if (current()) Write(label, () => set(toggle.IsChecked == true), kind, true); };
        Grid.SetColumn(toggle, 1); row.Children.Add(toggle); AddField(row, label);
    }

    private sealed record Choice<T>(T Value, string Label) { public override string ToString() => Label; }
    private void Options<T>(string label, T value, IEnumerable<(T Value, string Label)> values,
        Action<T> set, WMTemplateChangeKind kind = LayoutPaint, bool enabled = true)
    {
        if (typeof(T).IsEnum)
        {
            var segmentContext = CurrentContext();
            var segments = new InspectorOptionGroup<T>(label, value, InspectorOptions(values),
                next => { if (segmentContext()) Write(label, () => set(next), kind, true); }) { IsEnabled = enabled };
            AddField(segments, label); return;
        }
        var choices = values.Select(pair => new Choice<T>(pair.Value, pair.Label)).ToArray();
        var row = new StackPanel { Spacing = 5 };
        row.Children.Add(new TextBlock { Text = label, FontSize = 11 });
        var input = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, value)),
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = MobileStyle ? 40 : 30, FontSize = 12, IsEnabled = enabled, VerticalContentAlignment = VerticalAlignment.Center };
        if (MobileStyle) input.TemplateApplied += (_, e) => { if (e.NameScope.Find<global::Avalonia.Controls.Primitives.Popup>("PART_Popup") is { } popup) popup.ShouldUseOverlayLayer = true; };
        global::Avalonia.Automation.AutomationProperties.SetName(input, label);
        var current = CurrentContext();
        input.SelectionChanged += (_, _) =>
        {
            if (current() && input.SelectedItem is Choice<T> choice && !EqualityComparer<T>.Default.Equals(choice.Value, value))
                Write(label, () => set(choice.Value), kind, true);
        };
        row.Children.Add(input); AddField(row, label);
    }

    private static IEnumerable<InspectorOption<T>> InspectorOptions<T>(IEnumerable<(T Value, string Label)> values) =>
        values.Select(pair => new InspectorOption<T>(pair.Value, pair.Label, pair.Value switch
        {
            WMCanvasSizingMode.FollowPrimary => "image", WMCanvasSizingMode.Fixed => "frame-corners",
            WMPosterAssetPurpose.Photo => "image", WMPosterAssetPurpose.Graphic => "shapes",
            WMPosterAssetFit.Cover => "crop", WMPosterAssetFit.Contain => "corners-out", WMPosterAssetFit.Fill => "resize",
            Watermark.Shared.Enums.Orientation.Horizontal => "rows", Watermark.Shared.Enums.Orientation.Vertical => "columns", _ => ""
        }));

    private void Button(string label, string icon, Func<Task> action)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new PhosphorIcon(icon)); content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, FontSize = 11, Classes = { "tool" } };
        global::Avalonia.Automation.AutomationProperties.SetName(button, label);
        var current = CurrentContext();
        button.Click += async (_, _) => { if (!current()) return; try { await action(); } catch (Exception ex) { ReportError(ex.Message); } };
        AddField(button, label);
    }

    private void HeaderButton(StackPanel panel, string icon, string label, Action action)
    {
        var button = new Button { Content = new PhosphorIcon(icon), Width = 28, Height = 26, MinHeight = 26, Padding = new Thickness(0), Classes = { "tool" } };
        global::Avalonia.Automation.AutomationProperties.SetName(button, label);
        var current = CurrentContext();
        ToolTip.SetTip(button, label); button.Click += (_, _) => { if (current()) action(); }; panel.Children.Add(button);
    }

    private void ColorField(string label, string? value, Action<string> set)
    {
        var current = CurrentContext();
        var validation = new TextBlock { IsVisible = false, FontSize = 10, Foreground = Brush("#BA3346"), TextWrapping = TextWrapping.Wrap }; inputErrors.Add(validation);
        var field = new InspectorColorField(label, value,
            next => { if (current()) { Write(label, () => set(next)); validation.IsVisible = false; } }, () => { if (current()) BeginNumber(label, LayoutPaint); },
            () => EndNumber(), () => EndNumber(true), message => { if (MobileStyle) { validation.Text = message; validation.IsVisible = true; } else ReportError(message); }, useOverlay: MobileStyle);
        if (MobileStyle) { field.Hex.MinHeight = field.Hex.Height = 40; field.Hex.HorizontalContentAlignment = HorizontalAlignment.Center; field.Hex.VerticalContentAlignment = VerticalAlignment.Center; field.Hex.TextAlignment = TextAlignment.Center; }
        field.TextValidated += () => validation.IsVisible = false;
        colorFields.Add(field); AddField(field, label); group.Children.Add(validation);
    }

    private void Thickness(string label, WMThickness thickness, double min = -25, double max = 25,
        WMTemplateChangeKind kind = LayoutPaint)
    {
        Number(label + "上", thickness.Top, min, max, .1, value => thickness.Top = value, kind);
        Number(label + "右", thickness.Right, min, max, .1, value => thickness.Right = value, kind);
        Number(label + "下", thickness.Bottom, min, max, .1, value => thickness.Bottom = value, kind);
        Number(label + "左", thickness.Left, min, max, .1, value => thickness.Left = value, kind);
    }

    private Func<bool> CurrentContext()
    {
        var owner = editor; var draft = editor.Draft; var id = editor.SelectedControlId; var version = fieldsVersion;
        return () => !disposed && version == fieldsVersion && ReferenceEquals(editor, owner) && ReferenceEquals(editor.Draft, draft) && editor.SelectedControlId == id;
    }

    private void AddField(Control field, string label)
    {
        var format = label is "粗体" or "斜体" or "自动换行" or "关联容器";
        field.IsVisible = sectionFilter switch
        {
            WMTemplateMobileInspectorSection.TextTypography => !format,
            WMTemplateMobileInspectorSection.TextFormat => format,
            WMTemplateMobileInspectorSection.LogoSizing => label is "角点调整保持图片比例" or "尺寸 % 短边",
            WMTemplateMobileInspectorSection.Logo => label is not "角点调整保持图片比例" and not "尺寸 % 短边",
            _ => true
        };
        group.Children.Add(field);
    }

    private bool SectionVisible(string title) => sectionFilter is null || title switch
    {
        "容器" => Show(WMTemplateMobileInspectorSection.Container),
        "图片效果" => Show(WMTemplateMobileInspectorSection.ContainerImage, WMTemplateMobileInspectorSection.ContainerCorner, WMTemplateMobileInspectorSection.ContainerShadow, WMTemplateMobileInspectorSection.ContainerBlur),
        "图片" => Show(WMTemplateMobileInspectorSection.Logo, WMTemplateMobileInspectorSection.LogoSizing),
        "文字" => Show(WMTemplateMobileInspectorSection.TextTypography, WMTemplateMobileInspectorSection.TextFormat),
        "文字边框" => Show(WMTemplateMobileInspectorSection.TextBorder),
        "分割线" => Show(WMTemplateMobileInspectorSection.Line),
        "尺寸" => Show(WMTemplateMobileInspectorSection.Size),
        "位置" or "图层层级" => Show(WMTemplateMobileInspectorSection.Position),
        "间距（相对画布短边）" => Show(WMTemplateMobileInspectorSection.Spacing, WMTemplateMobileInspectorSection.Padding, WMTemplateMobileInspectorSection.Overflow),
        "连续布局" => Show(WMTemplateMobileInspectorSection.Flow),
        "变换" => Show(WMTemplateMobileInspectorSection.Transform),
        _ => false
    };

    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
    private static string Label(IWMControl node) => node switch { WMText => "文字", WMLogo => "图片", WMLine => "分割线", _ => "容器" };
    public void Dispose()
    {
        if (disposed) return;
        EndNumber(true); disposed = true;
        if (editor is not null) editor.DetailedChanged -= OnChanged;
        DisposeFields();
    }
}
