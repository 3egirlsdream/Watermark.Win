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

namespace Watermark.Avalonia.Controls;

/// <summary>FKFinder-styled template upload dialog content.</summary>
public sealed class DesktopTemplateUploadForm : Border, IDisposable
{
    private const string Consent = "我确认模板内的图片、图标和字体可用于发布";
    private readonly IWMTemplateMarketplaceService marketplace;
    private readonly WMTemplateList template;
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource disposal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TextBox name = InlineInput("模板名称", "请输入模板名称");
    private readonly TextBox description = InlineInput("模板描述", "简短介绍模板风格或适用场景");
    private readonly TextBox tags = InlineInput("标签", "多个标签用分号分隔");
    private readonly NumericUpDown coins = new()
    {
        Minimum = 0, Maximum = int.MaxValue, Increment = 1, Value = 0, ShowButtonSpinner = false,
        TextAlignment = TextAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        Classes = { "settings-inline-input" }
    };
    private readonly CheckBox agreement = new()
    {
        Content = new TextBlock { Text = Consent, FontSize = 12, Foreground = StudioTheme.InkSecondary, TextWrapping = TextWrapping.Wrap },
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly Button cancel;
    private readonly Button upload;
    private readonly DesktopLoadingSpinner spinner = new(14, 2, StudioTheme.InkMuted);
    private readonly TextBlock progressText = new() { Text = "正在生成并上传模板…", FontSize = 12, Foreground = StudioTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel progress;
    private readonly DispatcherTimer animation = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch animationClock = new();
    private readonly global::Avalonia.Media.Imaging.Bitmap? coverPreview;
    private bool initialized, loading = true, busy, disposed;

    public event Action<string, bool>? Notice;
    public event Action<bool>? Finished;
    public event Action<bool>? BusyChanged;
    public Task PendingDisposal => disposal.Task;
    public bool IsBusy => busy;

    public IReadOnlyList<Control> GetKeyboardOrder() =>
        [name, description, (Control?)coins.FindDescendantOfType<TextBox>() ?? coins, tags, agreement, cancel, upload];

    public DesktopTemplateUploadForm(IWMTemplateMarketplaceService marketplace, WMTemplateList template)
    {
        this.marketplace = marketplace;
        this.template = template;
        UseLayoutRounding = false;
        global::Avalonia.Controls.Documents.TextElement.SetFontFamily(this, StudioTheme.UiFont);
        Background = Brushes.Transparent;
        Id(this, "card");
        name.Text = template.Canvas?.Name ?? "";
        AutomationProperties.SetName(coins, "下载点数");
        AutomationProperties.SetName(agreement, Consent);

        var form = new StackPanel();
        Child = form;

        var intro = new TextBlock
        {
            Text = template.Canvas?.PosterManifest.Kind == WMTemplateKind.Collage
                ? "市场展示合成预览图。下载的拼图模板保留空照片框、裁切设置和装饰。"
                : "上传后将自动生成预览图并打包发布到模板市场。",
            Classes = { "settings-description" }
        };

        var fieldsGroup = FKDialogChrome.CreateGroup(
            FKDialogChrome.CreateRow("模板名称", name, divider: true, labelWidth: 68),
            FKDialogChrome.CreateRow("模板描述", description, divider: true, labelWidth: 68),
            FKDialogChrome.CreateRow("下载点数", coins, divider: true, labelWidth: 68),
            FKDialogChrome.CreateRow("标签", tags, divider: false, labelWidth: 68));

        Id(name, "input0"); Id(description, "input1"); Id(coins, "input2"); Id(tags, "input3");
        Id(agreement, "consent");

        spinner.VerticalAlignment = VerticalAlignment.Center;
        progress = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Height = 20, Children = { spinner, progressText } };
        Id(progress, "progress");

        var body = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(16, 14, 16, 14),
            Children = { intro, fieldsGroup, agreement, progress }
        };
        if (template.Canvas?.PosterManifest.Kind == WMTemplateKind.Collage && !string.IsNullOrEmpty(template.Path))
        {
            var cover = Path.Combine(Path.GetDirectoryName(template.Path)!, WMTemplateStore.CollagePreviewFile);
            if (File.Exists(cover))
            {
                using var stream = File.OpenRead(cover);
                coverPreview = global::Avalonia.Media.Imaging.Bitmap.DecodeToHeight(stream, 180);
                body.Children.Insert(1, new Image { Source = coverPreview, Height = 110, Stretch = Stretch.Uniform });
            }
        }
        form.Children.Add(body);

        cancel = FKDialogChrome.CreateActionButton("取消", "secondary", RequestClose, isCancel: true);
        upload = FKDialogChrome.CreateActionButton("上传到市场", "primary", isDefault: true);
        var footer = FKDialogChrome.CreateFooter(cancel, upload);
        Id(footer, "actions"); Id(cancel, "cancel"); Id(upload, "submit");
        form.Children.Add(footer);

        name.TextChanged += (_, _) => Refresh();
        agreement.IsCheckedChanged += (_, _) => Refresh();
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
        cancel.IsEnabled = !busy;
        upload.IsEnabled = !busy && !loading && agreement.IsChecked == true && !string.IsNullOrWhiteSpace(name.Text);
        progress.IsVisible = busy || loading;
        progressText.Text = loading ? "正在加载市场信息…" : "正在生成并上传模板…";
        if (progress.IsVisible && initialized && !animation.IsEnabled) { animationClock.Restart(); animation.Start(); }
        else if (!progress.IsVisible) animation.Stop();
        BusyChanged?.Invoke(busy);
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
        coverPreview?.Dispose();
        lifetime.Cancel();
        EndOperation();
    }

    public static ScrollViewer Scrollable(Control content) => new()
    {
        Content = content, Padding = default, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
    };

    private static string NormalizeTags(string? value) => string.Join(';', (value ?? "").Split([';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal));

    private static TextBox InlineInput(string label, string placeholder)
    {
        var input = new TextBox
        {
            Watermark = placeholder,
            Classes = { "settings-inline-input" }
        };
        AutomationProperties.SetName(input, label);
        return input;
    }

    private static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, "desktop-template-upload-" + id);
}
