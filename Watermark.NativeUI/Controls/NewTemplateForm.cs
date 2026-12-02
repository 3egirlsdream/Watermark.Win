using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>FKFinder-styled new-poster template dialog, shared by desktop and touch hosts.</summary>
public partial class NewTemplateForm : Grid, IDisposable
{
    private sealed record Option<T>(T Value, string Label) { public override string ToString() => Label; }
    private readonly Func<WMNewPosterTemplateOptions, CancellationToken, Task<WMLocalTemplateResult>> createTemplate;
    private readonly IWMPhotoPicker picker;
    private readonly CancellationTokenSource lifetime = new();
    private readonly NativeSelect mode, ratio;
    private readonly NewTemplateNameField nameField = new();
    private TextBox name => nameField.Input;
    private readonly ToggleSwitch primary;
    private readonly StackPanel fixedOptions = new() { Spacing = 0 };
    private readonly StackPanel fields = new() { Spacing = 12 };
    private readonly Button choose, create, cancel;
    private readonly Button? close;
    private readonly NewTemplatePhotoFrame photoFrame = new() { BorderThickness = new(1) };
    private readonly TextBlock selected = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkPrimary };
    private readonly TextBlock hint = new() { FontSize = 11, Foreground = StudioTheme.InkMuted };
    private readonly TextBlock message = new() { FontSize = 12, Foreground = StudioTheme.Danger, TextWrapping = TextWrapping.Wrap };
    private readonly Border messageBox;
    private readonly StackPanel processing;
    private readonly DesktopLoadingSpinner spinner = new(14, 2, StudioTheme.InkMuted);
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch elapsed = new();
    private readonly List<Visual> visibilitySources = [];
    private IWMPhotoImportSource? source;
    private bool disposed, busy, creating;
    public bool IsBusy => !disposed && busy;
    public Task PendingAction { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public event Action<string>? Created;
    public event Action? Canceled, BusyChanged;

    public IReadOnlyList<Control> GetKeyboardOrder() =>
        close is { IsEffectivelyVisible: true }
            ? [close, name, .. mode.GetKeyboardOrder(), .. ratio.GetKeyboardOrder(), primary, choose, cancel, create]
            : [name, .. mode.GetKeyboardOrder(), .. ratio.GetKeyboardOrder(), primary, choose, cancel, create];

    public NewTemplateForm(WMNativeTemplateLibraryHost library, IWMPhotoPicker picker, bool touch = false, bool scrollBody = true)
        : this(library.Local.CreateLocalAsync, picker, touch, scrollBody) { }

    public NewTemplateForm(Func<WMNewPosterTemplateOptions, CancellationToken, Task<WMLocalTemplateResult>> createTemplate,
        IWMPhotoPicker picker, bool touch = false, bool scrollBody = true)
    {
        this.createTemplate = createTemplate;
        this.picker = picker;
        UseLayoutRounding = false;
        TextElement.SetFontFamily(this, StudioTheme.UiFont);
        MaxWidth = 420;

        var layout = new Grid
        {
            RowDefinitions = new(scrollBody ? "Auto,*,Auto" : "Auto,Auto,Auto"),
            VerticalAlignment = scrollBody ? VerticalAlignment.Stretch : VerticalAlignment.Top
        };
        var card = new Border
        {
            Background = touch ? StudioTheme.CardSurface : Brushes.Transparent,
            CornerRadius = touch ? StudioTheme.RadiusXl : default,
            ClipToBounds = true,
            Child = layout
        };
        Children.Add(card);
        Id(card, "new-template-card");

        if (touch)
        {
            var header = FKDialogChrome.CreateHeader("新建模板", null, RequestCancel, "关闭新建模板", out close);
            layout.Children.Add(header);
            Id(header, "new-template-header");
            if (close is not null) Id(close, "new-template-close");
        }

        name.Text = $"我的模板 {DateTime.Now:MM-dd}";
        name.Classes.Add("settings-inline-input");
        AutomationProperties.SetName(name, "模板名称");

        mode = new NativeSelect { TouchStyle = touch, VerticalContentAlignment = VerticalAlignment.Center };
        ratio = new NativeSelect { TouchStyle = touch, VerticalContentAlignment = VerticalAlignment.Center };
        mode.ItemsSource = new[]
        {
            new Option<WMCanvasSizingMode>(WMCanvasSizingMode.FollowPrimary, "跟随主图"),
            new Option<WMCanvasSizingMode>(WMCanvasSizingMode.Fixed, "固定比例")
        };
        mode.SelectedIndex = 0;
        ratio.ItemsSource = new[] { "1:1", "4:3", "3:4", "3:2", "2:3", "16:9", "9:16" };
        ratio.SelectedIndex = 0;
        AutomationProperties.SetName(mode, "画布策略");
        AutomationProperties.SetName(ratio, "画布比例");
        Id(mode, "new-template-select");
        Id(ratio, "new-template-select");

        primary = new ToggleSwitch
        {
            IsChecked = true,
            OnContent = "",
            OffContent = "",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(primary, "启用主图");
        Id(primary, "new-template-switch");

        var fixedRatioRow = FKDialogChrome.CreateRow("画布比例", ratio, divider: true, labelWidth: 68);
        var fixedPrimaryRow = FKDialogChrome.CreateRow("启用主图", primary, divider: false, labelWidth: 68);
        fixedOptions.Children.Add(fixedRatioRow);
        fixedOptions.Children.Add(fixedPrimaryRow);

        var nameRow = FKDialogChrome.CreateRow(nameField.Label, nameField, divider: true, labelWidth: 68);
        var modeRow = FKDialogChrome.CreateRow("画布策略", mode, divider: false, labelWidth: 68);
        var configGroup = FKDialogChrome.CreateGroup(nameRow, modeRow);
        fields.Children.Add(configGroup);

        var fixedGroup = new Border { Classes = { "settings-group" }, Child = fixedOptions };
        fields.Children.Add(fixedGroup);

        var icon = new PhosphorIcon("image-square") { Width = 24, Height = 24 };
        TextElement.SetForeground(icon, StudioTheme.InkSecondary);
        var tile = new Border
        {
            Width = 38, Height = 38, CornerRadius = StudioTheme.RadiusLg,
            BorderThickness = new(1), BorderBrush = StudioTheme.Border,
            Background = StudioTheme.CardSurface, Child = icon,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        selected.TextTrimming = TextTrimming.CharacterEllipsis;
        selected.TextWrapping = TextWrapping.NoWrap;
        selected.MaxWidth = 320;
        selected.HorizontalAlignment = hint.HorizontalAlignment = HorizontalAlignment.Center;
        var pickBody = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { tile, selected, hint } };
        var pickInner = new Border { Padding = new(16), Child = pickBody };
        photoFrame.Child = pickInner;
        Id(photoFrame, "new-template-photo-frame");

        choose = new Button
        {
            Content = photoFrame,
            Height = 136,
            MinWidth = 0,
            MinHeight = 0,
            Padding = default,
            BorderThickness = default,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            CornerRadius = StudioTheme.RadiusLg,
            Classes = { "color-action" }
        };
        AutomationProperties.SetName(choose, "选择默认主图");
        choose.Click += (_, _) => _ = ChooseAsync();
        choose.PointerEntered += (_, _) => PaintPhoto();
        choose.PointerExited += (_, _) => PaintPhoto();
        fields.Children.Add(choose);
        Id(choose, "new-template-photo"); Id(pickInner, "new-template-photo-content");
        Id(tile, "new-template-photo-icon-frame"); Id(icon, "new-template-photo-icon");
        Id(selected, "new-template-photo-name"); Id(hint, "new-template-photo-hint");

        messageBox = new Border
        {
            Child = message,
            Padding = new(10, 8),
            Classes = { "dialog-status-surface", "danger" },
            IsVisible = false
        };
        fields.Children.Add(messageBox);
        Id(messageBox, "new-template-error");

        processing = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = false };
        spinner.VerticalAlignment = VerticalAlignment.Center;
        processing.Children.Add(spinner);
        var progressText = new TextBlock { Text = "正在创建模板…", FontSize = 12, Foreground = StudioTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center };
        processing.Children.Add(progressText);
        fields.Children.Add(processing);
        Id(processing, "new-template-progress"); Id(spinner, "new-template-spinner"); Id(progressText, "new-template-progress-text");

        var body = new Border { Child = fields, Padding = new(16, 14, 16, 14) };
        var scroll = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = scrollBody ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
        };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        Id(body, "new-template-body"); Id(scroll, "new-template-scroll");

        cancel = FKDialogChrome.CreateActionButton("取消", "secondary", RequestCancel, isCancel: true, automationName: "取消新建模板");
        create = FKDialogChrome.CreateActionButton("创建并编辑", "primary", () => _ = CreateAsync(), isDefault: true);
        var footer = FKDialogChrome.CreateFooter(cancel, create);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        Id(footer, "new-template-footer"); Id(cancel, "new-template-cancel"); Id(create, "new-template-create");

        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedItem is Option<WMCanvasSizingMode> { Value: WMCanvasSizingMode.FollowPrimary })
                primary.IsChecked = true;
            Refresh();
        };
        name.TextChanged += (_, _) => Refresh();
        clock.Tick += (_, _) =>
        {
            if (disposed || !creating || !IsEffectivelyVisible) { SyncClock(); return; }
            spinner.Elapsed += elapsed.Elapsed;
            elapsed.Restart();
        };
        Refresh();
    }

    private void Refresh()
    {
        if (disposed) return;
        var follows = mode.SelectedItem is Option<WMCanvasSizingMode> { Value: WMCanvasSizingMode.FollowPrimary };
        if (fixedOptions.Parent is Control fixedGroup) fixedGroup.IsVisible = !follows;
        selected.Text = source?.DisplayName ?? (follows ? "选择默认主图（必选）" : "选择默认主图（可选）");
        hint.Text = source is null ? "固定画布可创建纯文字或图形海报" : "点击可重新选择图片";
        choose.IsEnabled = cancel.IsEnabled = !busy;
        create.IsEnabled = !busy && !string.IsNullOrWhiteSpace(name.Text) && (!follows || source is not null);
        processing.IsVisible = creating;
        messageBox.IsVisible = !string.IsNullOrWhiteSpace(message.Text);
        PaintPhoto();
        SyncClock();
    }

    private void PaintPhoto()
    {
        var hover = choose.IsPointerOver && choose.IsEffectivelyEnabled;
        photoFrame.HasSource = source is not null;
        photoFrame.Hovered = hover;
        photoFrame.Background = source is not null ? StudioTheme.AccentSoft : hover ? StudioTheme.HoverSurface : StudioTheme.DialogGroupSurface;
        photoFrame.BorderBrush = source is not null ? StudioTheme.AccentBorder : hover ? StudioTheme.Accent : StudioTheme.BorderStrong;
        photoFrame.InvalidateVisual();
    }

    private void SyncClock()
    {
        if (clock is null) return;
        var visible = IsVisible && visibilitySources.All(ancestor => ancestor.IsVisible);
        if (!disposed && creating && visible && this.GetVisualRoot() is not null)
        {
            if (!clock.IsEnabled) { elapsed.Restart(); clock.Start(); }
        }
        else
        {
            clock.Stop();
            elapsed.Reset();
            if (!creating) spinner.Elapsed = TimeSpan.Zero;
        }
    }

    private void StopClock() { clock.Stop(); elapsed.Reset(); spinner.Elapsed = TimeSpan.Zero; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        foreach (var ancestor in this.GetVisualAncestors())
        {
            visibilitySources.Add(ancestor);
            ancestor.PropertyChanged += VisibilityChanged;
        }
        SyncClock();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        foreach (var ancestor in visibilitySources) ancestor.PropertyChanged -= VisibilityChanged;
        visibilitySources.Clear();
        StopClock();
        base.OnDetachedFromVisualTree(e);
    }

    private void VisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs e) { if (e.Property == IsVisibleProperty) SyncClock(); }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsVisibleProperty) SyncClock(); }
    private static void Id(Control c, string id) => AutomationProperties.SetAutomationId(c, id);
}
