using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    private readonly ScrollViewer contentScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private StackPanel group = null!;
    private bool building;
    private bool applying, flushingInputs;
    private bool queued;
    private bool disposed;
    private bool ownsTransaction;
    private long fieldsVersion;
    private WMTemplateEditorState? transactionOwner;
    private bool keepTransformRatio = true;
    private IWMControl? displayedNode;
    private bool displayedNodeLocked;
    private (WMCanvas Draft, string? Selection)? preserveColorPalettes;
    private readonly List<INativeNumericPresentation> numericFields = [];
    private readonly List<InspectorColorField> colorFields = [];
    private readonly List<Action> inputCommits = [];
    private readonly List<TextBlock> inputErrors = [];
    public bool MobileStyle { get; init; }
    public bool EditDefaultPrimary { get; set; } = true;
    public Func<NativeNumericRequest, INativeNumericPresentation>? NumericFactory { get; init; }
    private WMTemplateMobileInspectorSection? sectionFilter;
    private string currentSection = "";
    public WMTemplateMobileInspectorSection? SectionFilter
    {
        get => sectionFilter;
        set { if (sectionFilter == value) return; CloseEditors(); sectionFilter = value; Refresh(); contentScroll.Offset = default; }
    }
    private bool Show(params WMTemplateMobileInspectorSection[] sections) => sectionFilter is null || sections.Contains(sectionFilter.Value);
    public void CloseEditors()
    {
        foreach (var select in selects) select.IsDropDownOpen = false;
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
        if (disposed || nameInput is not { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } input) return false;
        var focused = input.Focus(); if (focused) input.SelectAll(); return focused;
    }
    public bool FocusTextContent(string id)
    {
        if (disposed || editor is null || editor.SelectedControlId != id || Selected is not WMText { IsLocked: false }) return false;
        if (queued)
        {
            var owner = editor;
            Dispatcher.UIThread.Post(() => { if (!disposed && ReferenceEquals(editor, owner)) FocusTextContent(id); });
            return true;
        }
        var button = this.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => AutomationProperties.GetName(b) == "编辑文字内容");
        return button is { IsEffectivelyEnabled: true, IsEffectivelyVisible: true } && button.IsAttachedToVisualTree() && button.Focus();
    }
    public bool CommitPendingInputs()
    { flushingInputs = true; try { foreach (var commit in inputCommits.ToArray()) commit(); foreach (var field in colorFields.ToArray()) field.CommitPendingText(force: true); } finally { flushingInputs = false; } return !inputErrors.Any(error => error.IsEffectivelyVisible); }
    private void DisposeFields()
    {
        fieldsVersion++;
        foreach (var select in selects) select.IsDropDownOpen = false; selects.Clear();
        foreach (var field in numericFields) field.Dispose(); numericFields.Clear();
        foreach (var field in colorFields) field.Dispose(); colorFields.Clear(); inputCommits.Clear(); inputErrors.Clear();
    }
    public Func<InspectorResourceKind, Task<string?>> PickResourceAsync { get; set; } = _ => Task.FromResult<string?>(null);
    public bool WatermarkToolsOnly { get; set; }
    public bool CollagePhotoPreview { get; set; }
    public Action<string> ReportError { get; set; } = _ => { };
    public Func<WMDesignSceneFrame?> GetFrame { get; set; } = () => null;
    public Func<string, Task>? DeleteRequested { get; set; }
    public Action<string>? DuplicateRequested { get; set; }
    public Func<string, Task>? EditTextContentRequested { get; set; }
    public Action<IWMControl>? EditAssetRequested { get; set; }
    public Func<string, Task>? PickCollagePhotoRequested { get; set; }
    private IWMControl? Selected => editor.SelectedControlId is { } id ? WMControlTree.Find(editor.Draft, id) : null;
    private const WMTemplateChangeKind LayoutPaint = WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint;

    public TemplateInspector()
    {
        Background = new SolidColorBrush(Color.Parse("#FBFBFC"));
        var heading = new Border { Child = header, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brush("#DCE1E8") };
        SetDock(heading, Dock.Top); Children.Add(heading);
        contentScroll.Content = body; Children.Add(contentScroll);
    }

    public void Display(WMTemplateEditorState state)
    {
        if (ReferenceEquals(editor, state)) return;
        EndNumber(true);
        if (editor is not null) editor.DetailedChanged -= OnChanged;
        editor = state;
        displayedNode = null;
        preserveColorPalettes = null;
        editor.DetailedChanged += OnChanged;
        Refresh();
    }

    public void Clear()
    {
        EndNumber(true);
        if (editor is not null) editor.DetailedChanged -= OnChanged;
        editor = null!; displayedNode = null; preserveColorPalettes = null; DisposeFields();
        nameInput = null; header.Children.Clear(); body.Children.Clear();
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
        if (!MobileStyle && !contentScroll.Classes.Contains("desktop-webview-scroll"))
        {
            // A stable 11 DIP gutter keeps the property rows the same width as overflow changes.
            contentScroll.AllowAutoHide = false;
            contentScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Visible;
            contentScroll.Classes.Add("desktop-webview-scroll");
            body.Margin = new Thickness(0, 0, 0, 18);
        }
        var node = Selected;
        var preserveFocus = !MobileStyle && node?.ID == displayedNode?.ID;
        var focusedOption = preserveFocus ? CaptureOptionFocus() : null;
        var focusedNumeric = preserveFocus ? CaptureNumericFocus() : null;
        var locked = node?.IsLocked == true;
        var lockChanged = !MobileStyle && node is not null && ReferenceEquals(node, displayedNode) && locked != displayedNodeLocked;
        var restoreAfterCancel = preserveColorPalettes is { } restored && ReferenceEquals(restored.Draft, editor.Draft) && restored.Selection == editor.SelectedControlId;
        preserveColorPalettes = null;
        var expandedColors = lockChanged || restoreAfterCancel
            ? colorFields.Where(field => field.IsInlinePaletteOpen).Select(field => AutomationProperties.GetName(field.Hex)).ToHashSet()
            : null;
        building = true;
        try
        {
            DisposeFields(); header.Children.Clear(); body.Children.Clear();
            BuildHeader(node);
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
                if (MobileStyle)
                {
                    BuildMobileLayout(node);
                    if (node.Style.Position == WMPosition.Absolute && !WMCollageTemplate.IsFrame(editor.Draft, node)) BuildMobileTransform(node);
                }
                else if (editor.Draft.PosterManifest.Kind == WMTemplateKind.Collage && !CollagePhotoPreview)
                {
                    BuildDesktopCollageNodeLayout(node);
                    BuildDesktopCollageCanvasQuickSection();
                }
            }
            foreach (var section in body.Children.OfType<Border>()) section.IsEnabled = !locked;
            if (expandedColors is not null)
            {
                foreach (var field in colorFields)
                    if (expandedColors.Contains(AutomationProperties.GetName(field.Hex))) field.RestoreInlinePalette();
            }
            displayedNode = node;
            displayedNodeLocked = locked;
        }
        finally { building = false; }
        if (focusedOption is { } focus) RestoreOptionFocus(focus);
        if (focusedNumeric is { } numeric) RestoreNumericFocus(numeric);
    }

    private (string Group, string Option, NavigationMethod Navigation)? CaptureOptionFocus()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not RadioButton button
            || !button.Classes.Contains("desktop-inspector-option")
            || !body.IsVisualAncestorOf(button)) return null;
        var owner = button.GetVisualAncestors().OfType<Control>().FirstOrDefault(control => control.Classes.Contains("inspector-options"));
        return owner is not null && AutomationProperties.GetName(owner) is { } groupName
            && AutomationProperties.GetName(button) is { } optionName
            ? (groupName, optionName, button.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Pointer)
            : null;
    }

    private void RestoreOptionFocus((string Group, string Option, NavigationMethod Navigation) focus)
    {
        var owner = body.GetVisualDescendants().OfType<Control>().FirstOrDefault(control =>
            control.Classes.Contains("inspector-options") && AutomationProperties.GetName(control) == focus.Group);
        owner?.GetVisualDescendants().OfType<RadioButton>().FirstOrDefault(button =>
            button.IsEffectivelyEnabled && AutomationProperties.GetName(button) == focus.Option)?.Focus(focus.Navigation);
    }

    private (string Label, bool Slider, NavigationMethod Navigation)? CaptureNumericFocus()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Control focused) return null;
        var field = numericFields.OfType<InspectorNumericField>().FirstOrDefault(item => item.IsVisualAncestorOf(focused));
        return field is not null && AutomationProperties.GetName(field.Track) is { } label
            ? (label, ReferenceEquals(focused, field.Track), focused.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Pointer)
            : null;
    }

    private void RestoreNumericFocus((string Label, bool Slider, NavigationMethod Navigation) focus)
    {
        var field = numericFields.OfType<InspectorNumericField>().FirstOrDefault(item =>
            item.IsEffectivelyEnabled && item.IsEffectivelyVisible && AutomationProperties.GetName(item.Track) == focus.Label);
        if (field is null) return;
        if (focus.Slider)
        {
            field.Track.Focus(focus.Navigation);
            return;
        }
        var focusManager = TopLevel.GetTopLevel(this)?.FocusManager;
        var fallback = focusManager?.GetFocusedElement();
        Dispatcher.UIThread.Post(() =>
        {
            // NumericUpDown creates its editable text box during the next layout.
            if (disposed || !numericFields.Contains(field) || !field.IsEffectivelyEnabled || !field.IsEffectivelyVisible
                || focusManager?.GetFocusedElement() is { } current && !ReferenceEquals(current, fallback)) return;
            field.Number.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus(focus.Navigation);
        }, DispatcherPriority.Loaded);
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

    private void EndNumber(bool cancel = false, bool restoreColorPalette = false)
    {
        if (!ownsTransaction) return;
        ownsTransaction = false; var owner = transactionOwner; transactionOwner = null;
        var draft = owner?.Draft;
        applying = true;
        try
        {
            if (cancel) owner?.CancelTransaction();
            else owner?.CommitTransaction();
        }
        finally { applying = false; }
        if (cancel && owner is not null && (MobileStyle || !ReferenceEquals(draft, owner.Draft)))
        {
            if (restoreColorPalette && ReferenceEquals(editor, owner)) preserveColorPalettes = (owner.Draft, owner.SelectedControlId);
            RefreshLater();
        }
    }

    private void Section(string title, Control? action = null)
    {
        currentSection = title;
        group = new StackPanel { Spacing = 9, Margin = new Thickness(12, 13, MobileStyle ? 15 : 12, 14) };
        var heading = MobileStyle && sectionFilter == WMTemplateMobileInspectorSection.TextTypography && title == "文字" ? "字体"
            : MobileStyle && sectionFilter == WMTemplateMobileInspectorSection.TextFormat && title == "文字" ? "排版"
            : MobileStyle && sectionFilter == WMTemplateMobileInspectorSection.LogoSizing && title == "图片" ? "缩放"
            : title == "间距（相对画布短边）" ? sectionFilter switch
            {
                WMTemplateMobileInspectorSection.MarginTop => "上边距（相对画布短边）",
                WMTemplateMobileInspectorSection.MarginRight => "右边距（相对画布短边）",
                WMTemplateMobileInspectorSection.MarginBottom => "下边距（相对画布短边）",
                WMTemplateMobileInspectorSection.MarginLeft => "左边距（相对画布短边）",
                WMTemplateMobileInspectorSection.Padding => "内边距（相对画布短边）",
                WMTemplateMobileInspectorSection.Overflow => "溢出内容",
                _ => title
            } : title;
        var caption = InspectorHeading(heading);
        if (action is null) group.Children.Add(caption);
        else
        {
            var row = new Grid { ColumnDefinitions = new("*,Auto") };
            caption.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(caption);
            Grid.SetColumn(action, 1); row.Children.Add(action); group.Children.Add(row);
        }
        body.Children.Add(new Border { Child = group, IsVisible = SectionVisible(title), BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brush("#E1E5EB") });
    }

    private TextBlock InspectorHeading(string title) => MobileStyle
        ? new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brush("#465365") }
        : new NativeCssTextBlock { Text = title, FontSize = 11, LineHeight = 16.5, FontWeight = (FontWeight)780,
            FontFamily = NativeCssSystemFonts.Resolve(DesktopColorTypography.Family, (FontWeight)780), Foreground = Brush("#465365") };

    private INativeNumericPresentation Number(string label, double value, double min, double max, double step, Action<double> set,
        WMTemplateChangeKind kind = LayoutPaint, string unit = "", bool showLabel = true, bool addToGroup = true)
    {
        var current = CurrentContext();
        var request = new NativeNumericRequest(label, value, min, max, step,
            next => { if (!current()) return; BeginNumber(label, kind); if (ownsTransaction) Write(label, () => set(next), kind); }, () => { if (current()) BeginNumber(label, kind); },
            () => EndNumber(), () => EndNumber(true)) { Unit = unit, ShowLabel = showLabel };
        var field = NumericFactory?.Invoke(request) ?? new InspectorNumericField(label, value, min, max, step,
            request.Changed, request.Begin, request.End, request.Cancel, unit, showLabel, desktopInspector: !MobileStyle);
        numericFields.Add(field); if (addToGroup) AddField(field.View, label);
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
            if (building || !current()) return;
            if (last == input.Text) { validation.IsVisible = false; return; }
            var valid = true;
            Write(label, () => set(input.Text ?? ""), kind, error: message => { valid = false; validation.Text = message; validation.IsVisible = true; });
            if (valid) { last = input.Text; validation.IsVisible = false; }
        }
        inputCommits.Add(Commit);
        input.LostFocus += (_, _) => Commit();
        input.KeyDown += (_, e) => { if (e.Key == global::Avalonia.Input.Key.Enter) { Commit(); e.Handled = true; } };
        field.Children.Add(input); field.Children.Add(validation); AddField(field, label);
    }

    private InspectorSwitchGrid Switches(string name)
    {
        var cards = new InspectorSwitchGrid(name, MobileStyle); AddField(cards, name); return cards;
    }

    private void Toggle(string label, bool value, Action<bool> set, WMTemplateChangeKind kind = LayoutPaint, bool enabled = true, InspectorSwitchGrid? cards = null, string? caption = null)
    {
        var row = new InspectorSwitchField(label, value, cards is not null, MobileStyle, caption);
        var toggle = row.Toggle; toggle.IsEnabled = enabled;
        var current = CurrentContext();
        toggle.IsCheckedChanged += (_, _) => { if (current()) Write(label, () => set(toggle.IsChecked == true), kind, true); };
        if (cards is null) AddField(row, label); else cards.Add(row);
    }

    private sealed record Choice<T>(T Value, string Label) { public override string ToString() => Label; }
    private void Options<T>(string label, T value, IEnumerable<(T Value, string Label)> values,
        Action<T> set, WMTemplateChangeKind kind = LayoutPaint, bool enabled = true, bool fixedSelection = false)
    {
        var choices = values.Select(pair => new Choice<T>(pair.Value, pair.Label)).ToArray();
        if (typeof(T).IsEnum && choices.Length <= 4)
        {
            var segmentContext = CurrentContext();
            var segments = new InspectorOptionGroup<T>(label, value, InspectorOptions(choices.Select(pair => (pair.Value, pair.Label))),
                next => { if (segmentContext()) Write(label, () => set(next), kind, true); },
                desktopTypography: !MobileStyle, fixedSelection: fixedSelection) { IsEnabled = enabled };
            AddField(segments, label); return;
        }
        var row = new StackPanel { Spacing = 5 };
        row.Children.Add(new TextBlock { Text = label, FontSize = 11 });
        var input = new NativeSelect { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, value)),
            TouchStyle = MobileStyle, PlaceholderText = value?.ToString(), IsEnabled = enabled, VerticalContentAlignment = VerticalAlignment.Center };
        selects.Add(input);
        global::Avalonia.Automation.AutomationProperties.SetName(input, label);
        var current = CurrentContext();
        input.SelectionChanged += (_, _) =>
        {
            if (current() && input.SelectedItem is Choice<T> choice && !EqualityComparer<T>.Default.Equals(choice.Value, value))
                Write(label, () => set(choice.Value), kind, true);
        };
        row.Children.Add(input); AddField(row, label);
    }

    private void VisualCards<T>(string label, T value, IEnumerable<(T Value, string Label)> values,
        Func<T, Control> previewFactory, Action<T> set, WMTemplateChangeKind kind = LayoutPaint,
        bool enabled = true, int? preferredColumns = null)
    {
        var cardContext = CurrentContext();
        var cards = new InspectorVisualCardGroup<T>(label, value, values, previewFactory,
            next => { if (cardContext()) Write(label, () => set(next), kind, true); },
            desktopTypography: !MobileStyle, preferredColumns: preferredColumns) { IsEnabled = enabled };
        AddField(cards, label);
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

    private void ColorField(string label, string? value, Action<string> set, WMTemplateChangeKind kind = LayoutPaint)
    {
        var current = CurrentContext();
        var validation = new TextBlock { IsVisible = false, FontSize = 10, Foreground = Brush("#BA3346"), TextWrapping = TextWrapping.Wrap }; inputErrors.Add(validation);
        var field = new InspectorColorField(label, value,
            next => { if (current()) { Write(label, () => set(next), kind); validation.IsVisible = false; } }, () => { if (current()) BeginNumber(label, kind); },
            () => EndNumber(), () => EndNumber(true, restoreColorPalette: !MobileStyle), message => { validation.Text = message; validation.IsVisible = true; }, useOverlay: MobileStyle, desktopStyle: !MobileStyle);
        if (MobileStyle) { field.Hex.MinHeight = field.Hex.Height = 40; field.Hex.HorizontalContentAlignment = HorizontalAlignment.Center; field.Hex.VerticalContentAlignment = VerticalAlignment.Center; field.Hex.TextAlignment = TextAlignment.Center; }
        field.TextValidated += () => validation.IsVisible = false;
        colorFields.Add(field); AddField(field, label); group.Children.Add(validation);
    }

    private void Thickness(string label, WMThickness thickness, double min = -25, double max = 25,
        WMTemplateChangeKind kind = LayoutPaint)
    {
        Number(label + "上", thickness.Top, min, max, .1, value => thickness.Top = value, kind, unit: "%");
        Number(label + "右", thickness.Right, min, max, .1, value => thickness.Right = value, kind, unit: "%");
        Number(label + "下", thickness.Bottom, min, max, .1, value => thickness.Bottom = value, kind, unit: "%");
        Number(label + "左", thickness.Left, min, max, .1, value => thickness.Left = value, kind, unit: "%");
    }

    private Func<bool> CurrentContext()
    {
        var owner = editor; var draft = editor.Draft; var id = editor.SelectedControlId; var version = fieldsVersion;
        return () => !disposed && version == fieldsVersion && ReferenceEquals(editor, owner) && ReferenceEquals(editor.Draft, draft) && editor.SelectedControlId == id;
    }

    private void AddField(Control field, string label)
    {
        var format = label is "文字样式" or "粗体" or "斜体" or "自动换行" or "关联容器" or "关联数据源";
        field.IsVisible = sectionFilter switch
        {
            WMTemplateMobileInspectorSection.TextTypography => currentSection != "文字" || !format,
            WMTemplateMobileInspectorSection.TextFormat => currentSection != "文字" || format,
            WMTemplateMobileInspectorSection.LogoSizing => currentSection == "图片" && label is "角点调整保持图片比例" or "尺寸",
            WMTemplateMobileInspectorSection.Logo => currentSection != "图片" || label is not "角点调整保持图片比例" and not "尺寸",
            _ => true
        };
        group.Children.Add(field);
    }

    private bool SectionVisible(string title) => sectionFilter is null || title switch
    {
        "容器" => Show(WMTemplateMobileInspectorSection.Container),
        "容器效果" => Show(WMTemplateMobileInspectorSection.ContainerImage, WMTemplateMobileInspectorSection.ContainerCorner, WMTemplateMobileInspectorSection.ContainerShadow, WMTemplateMobileInspectorSection.ContainerBlur),
        "容器描边" => Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.ContainerBorder),
        "渐变背景" => Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.ContainerGradient),
        "图片" => Show(WMTemplateMobileInspectorSection.Logo, WMTemplateMobileInspectorSection.LogoSizing),
        "动态矢量图形" => Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.Logo, WMTemplateMobileInspectorSection.GeneratedGraphic),
        "混合与联动分组" => Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.Logo, WMTemplateMobileInspectorSection.Line, WMTemplateMobileInspectorSection.TextFormat, WMTemplateMobileInspectorSection.LayerBlend),
        "文字" => Show(WMTemplateMobileInspectorSection.TextTypography),
        "排版" => Show(WMTemplateMobileInspectorSection.TextFormat),
        "文字阴影" => Show(WMTemplateMobileInspectorSection.TextFormat, WMTemplateMobileInspectorSection.TextBorder),
        "文字边框" => Show(WMTemplateMobileInspectorSection.TextBorder),
        "分割线" => Show(WMTemplateMobileInspectorSection.Line),
        "画纸展示" => Show(WMTemplateMobileInspectorSection.Canvas),
        "尺寸" => Show(WMTemplateMobileInspectorSection.Size),
        "位置" or "图层层级" => Show(WMTemplateMobileInspectorSection.Position),
        "间距（相对画布短边）" => Show(WMTemplateMobileInspectorSection.Spacing, WMTemplateMobileInspectorSection.MarginTop, WMTemplateMobileInspectorSection.MarginRight, WMTemplateMobileInspectorSection.MarginBottom, WMTemplateMobileInspectorSection.MarginLeft, WMTemplateMobileInspectorSection.Padding, WMTemplateMobileInspectorSection.Overflow),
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
        displayedNode = null;
        preserveColorPalettes = null;
        DisposeFields();
    }
}
