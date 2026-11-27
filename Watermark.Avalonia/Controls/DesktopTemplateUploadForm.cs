using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed class DesktopTemplateUploadForm : Border, IDisposable
{
    private const string Consent = "我确认模板内的图片、图标和字体可用于发布";
    private static readonly FontFamily Typeface = new("MiSans, Microsoft YaHei UI, Arial, sans-serif");
    private static readonly BoxShadows SubmitShadow = BoxShadows.Parse("0 3 1 -2 #33000000, 0 2 2 0 #24000000, 0 1 5 0 #1F000000");
    private readonly IWMTemplateMarketplaceService marketplace;
    private readonly WMTemplateList template;
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource disposal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TextBox name = Input(), description = Input(), tags = Input();
    private readonly NumericUpDown coins = new()
    {
        Minimum = 0, Maximum = int.MaxValue, Increment = 1, Value = 0, ShowButtonSpinner = false,
        TextAlignment = TextAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Stretch
    };
    private readonly CheckBox agreement = new()
    {
        Classes = { "template-upload-consent" }, MinHeight = 58, Margin = new Thickness(0, 8, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly Button close = Action("关闭上传模板", 50, 28), cancel = Action("取消", 64, 36), upload = Action("上传到市场", 93.5, 36);
    private readonly Border submitSurface;
    private readonly DesktopLoadingSpinner spinner = new(14, 2, Brush("#64748B"));
    private readonly TextBlock progressText = Text("正在生成并上传模板…", 12, 18, "#64748B");
    private readonly StackPanel progress;
    private readonly DispatcherTimer animation = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch animationClock = new();
    private bool initialized, loading = true, busy, disposed;

    public event Action<string, bool>? Notice;
    public event Action<bool>? Finished;
    public Task PendingDisposal => disposal.Task;
    public bool IsBusy => busy;

    public IReadOnlyList<Control> GetKeyboardOrder() =>
        [close, name, description, (Control?)coins.FindDescendantOfType<TextBox>() ?? coins, tags, agreement, cancel, upload];

    public DesktopTemplateUploadForm(IWMTemplateMarketplaceService marketplace, WMTemplateList template)
    {
        this.marketplace = marketplace;
        this.template = template;
        UseLayoutRounding = false;
        Background = Brushes.White;
        CornerRadius = new CornerRadius(4);
        ClipToBounds = true;
        Id(this, "card");
        name.Text = template.Canvas?.Name ?? "";
        var form = new StackPanel();
        Child = form;

        close.Content = new PhosphorIcon("x", "light") { Width = 16, Height = 16 };
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Center;
        close.Click += (_, _) => RequestClose();
        Id(close, "close");
        var headings = new StackPanel { Spacing = 3, Children = { Text("TEMPLATE MARKET", 11, 16.5, "#7B8492", 760), Text("上传模板", 16, 20, "#182131", 760) } };
        var header = new Grid { Children = { headings, close }, Margin = new Thickness(16, 14, 16, 12) };
        var headerEdge = new Border { Child = header, BorderBrush = Brush("#1A1F2937"), BorderThickness = new Thickness(0, 0, 0, 1) };
        Id(headerEdge, "header");
        form.Children.Add(headerEdge);

        var body = new StackPanel { Spacing = 12, Margin = new Thickness(18, 16, 18, 14) };
        var intro = Text("上传后会生成市场预览图，并将模板及所需资源打包发布。", 12, 18.59375, "#667085");
        intro.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(intro);
        body.Children.Add(new UploadField(0, "模板名称", name, required: true));
        body.Children.Add(new UploadField(1, "模板描述", description));
        body.Children.Add(new UploadField(2, "下载点数", coins));
        body.Children.Add(new UploadField(3, "标签", tags, hint: "多个标签用分号分隔"));
        var consentText = Text(Consent, 16, 20, "#99000000");
        consentText.TextWrapping = TextWrapping.Wrap;
        Id(consentText, "consent-label");
        agreement.Content = consentText;
        AutomationProperties.SetName(agreement, Consent);
        Id(agreement, "consent");
        body.Children.Add(agreement);
        spinner.VerticalAlignment = VerticalAlignment.Center;
        progress = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Height = 18, Children = { spinner, progressText } };
        Id(progress, "progress");
        body.Children.Add(progress);
        form.Children.Add(body);

        upload.Classes.Add("template-upload-primary");
        upload.Foreground = Brushes.White;
        upload.Background = Brush("#4318FF");
        upload.Content = Text("上传到市场", 14, 21, "#FFFFFF", 500);
        submitSurface = new Border { Child = upload, CornerRadius = new CornerRadius(4) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Spacing = 8, Children = { cancel, submitSurface }
        };
        var footer = new Border { Child = buttons, Height = 52, Padding = new Thickness(16, 0) };
        Id(footer, "actions"); Id(cancel, "cancel"); Id(upload, "submit");
        form.Children.Add(footer);

        name.TextChanged += (_, _) => Refresh();
        agreement.IsCheckedChanged += (_, _) => Refresh();
        cancel.Click += (_, _) => RequestClose();
        upload.Click += async (_, _) => await UploadAsync();
        animation.Tick += (_, _) => spinner.Elapsed = animationClock.Elapsed;
        AttachedToVisualTree += async (_, _) => await LoadDefaultsAsync();
        Refresh();
    }

    public void RequestClose()
    {
        if (!busy && !disposed) Finished?.Invoke(false);
    }

    private async Task LoadDefaultsAsync()
    {
        if (initialized || disposed) return;
        initialized = true;
        Refresh();
        try
        {
            var defaults = await marketplace.GetUploadDefaultsAsync(template.ID, lifetime.Token);
            if (disposed) return;
            if (defaults is not null)
            {
                if (!string.IsNullOrWhiteSpace(defaults.Name)) name.Text = defaults.Name;
                description.Text = defaults.Description;
                coins.Value = defaults.Coins;
                tags.Text = defaults.Tags;
            }
            var values = NormalizeTags(tags.Text).Split(';', StringSplitOptions.RemoveEmptyEntries).Where(value => value != "自动图标").ToList();
            if (template.Canvas is { } canvas && WMControlTree.Flatten(canvas).OfType<WMLogo>().Any(logo => logo.AutoSetLogo)) values.Add("自动图标");
            tags.Text = string.Join(';', values);
        }
        catch (OperationCanceledException) when (disposed) { }
        catch (Exception ex) { Report(ex.Message, true); }
        finally { loading = false; EndOperation(); }
    }

    private async Task UploadAsync()
    {
        if (disposed || !upload.IsEnabled || busy) return;
        var restoreFocus = upload.IsFocused;
        busy = true;
        var request = new WMTemplateUploadRequest(template.ID, name.Text ?? "", (int)(coins.Value ?? 0), description.Text, NormalizeTags(tags.Text));
        Refresh();
        var succeeded = false;
        var cancelled = false;
        try
        {
            var result = await marketplace.UploadLocalAsync(request, lifetime.Token, template.Path);
            if (disposed) return;
            succeeded = result.IsSuccess;
            cancelled = result.Status == WMTemplateMarketplaceStatus.Cancelled;
            if (succeeded) Report(result.Message ?? "模板已上传到市场。", false);
            else if (!cancelled) Report(result.Message ?? "模板上传失败，请稍后重试。", true);
        }
        catch (OperationCanceledException) when (disposed) { }
        catch (Exception ex) { Report(ex.Message, true); }
        finally { busy = false; EndOperation(); }
        if (cancelled && restoreFocus && !disposed && upload.IsEffectivelyEnabled) upload.Focus();
        if (succeeded && !disposed) Finished?.Invoke(true);
    }

    private void Report(string message, bool error)
    {
        if (!disposed) Notice?.Invoke(message, error);
    }

    private void Refresh()
    {
        foreach (var field in new Control[] { name, description, tags, coins, agreement }) field.IsEnabled = !busy && !loading;
        close.IsEnabled = cancel.IsEnabled = !busy;
        upload.IsEnabled = !busy && !loading && agreement.IsChecked == true && !string.IsNullOrWhiteSpace(name.Text);
        submitSurface.BoxShadow = upload.IsEnabled ? SubmitShadow : default;
        progress.IsVisible = busy || loading;
        progressText.Text = loading ? "正在加载市场信息…" : "正在生成并上传模板…";
        if (progress.IsVisible && initialized && !animation.IsEnabled) { animationClock.Restart(); animation.Start(); }
        else if (!progress.IsVisible) animation.Stop();
    }

    private void EndOperation()
    {
        if (disposed && !busy && (!initialized || !loading))
        {
            if (disposal.TrySetResult()) lifetime.Dispose();
        }
        else if (!disposed) Refresh();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        animation.Stop();
        lifetime.Cancel();
        EndOperation();
    }

    public static ScrollViewer Scrollable(Control content) => new()
    {
        Content = content, Padding = default, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
    };

    private static string NormalizeTags(string? value) => string.Join(';', (value ?? "").Split([';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal));
    private static Button Action(string name, double width, double height)
    {
        var button = new Button
        {
            Width = width, Height = height, MinHeight = 0, MinWidth = 0, Padding = default, BorderThickness = default,
            CornerRadius = new CornerRadius(4), Content = name, FontFamily = Typeface, FontSize = 14, Background = Brushes.Transparent,
            Foreground = Brush("#DE000000"), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "color-action", "template-upload-button", "desktop-dialog-button" }
        };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static TextBox Input() => new() { LineHeight = 19.5, FocusAdorner = null };
    private static TextBlock Text(string text, double size, double line, string ink, int weight = 400) => new NativeCssTextBlock
    {
        Text = text, FontFamily = Typeface, FontSize = size, LineHeight = line, Foreground = Brush(ink), FontWeight = (FontWeight)weight,
        VerticalAlignment = VerticalAlignment.Center
    };
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, "desktop-template-upload-" + id);

    private sealed class UploadField : Grid
    {
        private bool touched;

        public UploadField(int index, string label, TemplatedControl input, bool required = false, string? hint = null)
        {
            Height = 66;
            UseLayoutRounding = false;
            var outline = new Border { Height = 40, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), IsHitTestVisible = false };
            var caption = Text(label, 12, 15, "#99000000");
            var floating = new Border { Child = caption, Background = Brushes.White, Padding = new Thickness(3, 0), IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var details = Text(hint ?? "模板名称不能为空", 12, 12, hint is null ? "#FF5449" : "#99000000");
            details.Margin = new Thickness(12, 44, 12, 0);
            details.VerticalAlignment = VerticalAlignment.Top;
            input.Classes.Add("template-upload-input");
            input.FontFamily = Typeface; input.FontSize = 13; input.MinWidth = input.MinHeight = 0;
            input.Height = 32; input.Margin = new Thickness(12, 4, 12, 0); input.Padding = default;
            input.BorderThickness = default; input.Background = Brushes.Transparent; input.Foreground = Brushes.Black;
            input.VerticalAlignment = VerticalAlignment.Top;
            AutomationProperties.SetName(input, label);
            Id(this, $"field{index}"); Id(input, $"input{index}"); Id(outline, $"slot{index}"); Id(caption, $"label{index}");
            if (hint is not null) Id(details, "hint");
            Children.Add(outline); Children.Add(input); Children.Add(floating); Children.Add(details);

            void Update()
            {
                var text = (input as TextBox)?.Text;
                var focused = input.IsKeyboardFocusWithin;
                var raised = focused || !string.IsNullOrEmpty(text) || input is NumericUpDown;
                var invalid = required && touched && string.IsNullOrWhiteSpace(text);
                outline.BorderBrush = Brush(invalid ? "#FF5449" : focused ? "#4318FF" : input.IsPointerOver ? "#DE000000" : "#61000000");
                outline.BorderThickness = new Thickness(focused || invalid ? 2 : 1);
                caption.Foreground = Brush(invalid ? "#FF5449" : focused ? "#4318FF" : "#99000000");
                caption.FontSize = raised ? 12 : 16;
                caption.LineHeight = raised ? 15 : 20;
                floating.Margin = new Thickness(9, raised ? -6 : 10, 0, 0);
                details.IsVisible = hint is not null || invalid;
            }
            input.GotFocus += (_, _) => Update();
            input.LostFocus += (_, _) => { touched = true; Update(); };
            input.PointerEntered += (_, _) => Update();
            input.PointerExited += (_, _) => Update();
            if (input is TextBox entry)
                entry.PropertyChanged += (_, args) => { if (args.Property == TextBox.TextProperty) Update(); };
            Update();
        }
    }
}
