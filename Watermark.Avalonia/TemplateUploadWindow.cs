using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Upload metadata/consent view; packaging, ownership and publishing use the shared service.</summary>
public sealed class TemplateUploadWindow : Window
{
    private readonly IWMTemplateMarketplaceService marketplace;
    private readonly WMTemplateList template;
    private readonly CancellationTokenSource lifetime = new();
    private readonly TextBox name = new();
    private readonly TextBox description = new();
    private readonly TextBox tags = new();
    private readonly NumericUpDown coins = new() { Minimum = 0, Maximum = int.MaxValue, Increment = 1, Value = 0, ShowButtonSpinner = false };
    private readonly CheckBox agreement = new() { Content = "我确认模板内的图片、图标和字体可用于发布", FontSize = 11 };
    private readonly TextBlock progress = new() { Text = "正在加载市场信息…", Foreground = Brushes.SlateGray, FontSize = 12 };
    private readonly NativeToast toast = new();
    private readonly Button upload = new() { Content = "上传到市场", Background = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#1769D2")), Foreground = Brushes.White, Classes = { "color-action" } };
    private readonly Button cancel = new() { Content = "取消" };
    private bool loading = true;
    private bool busy;
    private bool closed;
    public event Action<string, bool>? Notice;

    public TemplateUploadWindow(IWMTemplateMarketplaceService marketplace, WMTemplateList template)
    {
        this.marketplace = marketplace; this.template = template;
        Title = "上传模板"; Width = 460; SizeToContent = SizeToContent.Height; CanResize = false; ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        name.Text = template.Canvas?.Name ?? "";
        var body = new StackPanel { Spacing = 12, Margin = new Thickness(18, 16) };
        body.Children.Add(new TextBlock { Text = "TEMPLATE MARKET", FontSize = 11, Foreground = Brushes.SlateGray });
        body.Children.Add(new TextBlock { Text = "上传模板", FontSize = 16, FontWeight = FontWeight.SemiBold });
        body.Children.Add(new TextBlock { Text = "上传后会生成市场预览图，并将模板及所需资源打包发布。", FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray });
        void Field(string label, Control field)
        { var group = new StackPanel { Spacing = 5 }; group.Children.Add(new TextBlock { Text = label, FontSize = 11 }); field.Height = 40; AutomationProperties.SetName(field, label); group.Children.Add(field); body.Children.Add(group); }
        Field("模板名称", name); Field("模板描述", description); Field("下载点数", coins); Field("标签", tags);
        body.Children.Add(new TextBlock { Text = "多个标签用分号分隔", FontSize = 10, Foreground = Brushes.SlateGray }); body.Children.Add(agreement); body.Children.Add(progress);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 }; buttons.Children.Add(cancel); buttons.Children.Add(upload); body.Children.Add(buttons);
        var overlay = new Grid(); overlay.Children.Add(body); overlay.Children.Add(toast); Content = overlay;
        AutomationProperties.SetName(upload, "上传到市场"); agreement.IsCheckedChanged += (_, _) => Refresh(); name.TextChanged += (_, _) => Refresh();
        cancel.Click += (_, _) => Close(); upload.Click += async (_, _) => await UploadAsync();
        Opened += async (_, _) => await LoadDefaultsAsync(); Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => { closed = true; lifetime.Cancel(); lifetime.Dispose(); toast.Dispose(); };
        Refresh();
    }
    private async Task LoadDefaultsAsync()
    {
        try
        {
            var defaults = await marketplace.GetUploadDefaultsAsync(template.ID, lifetime.Token);
            if (closed) return;
            if (defaults is not null) { if (!string.IsNullOrWhiteSpace(defaults.Name)) name.Text = defaults.Name; description.Text = defaults.Description; coins.Value = defaults.Coins; tags.Text = defaults.Tags; }
            var values = NormalizeTags(tags.Text).Split(';', StringSplitOptions.RemoveEmptyEntries).Where(value => value != "自动图标").ToList();
            if (template.Canvas is { } canvas && WMControlTree.Flatten(canvas).OfType<WMLogo>().Any(logo => logo.AutoSetLogo)) values.Add("自动图标"); tags.Text = string.Join(';', values);
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception ex) { if (!closed) toast.Show(ex.Message, true); }
        finally { loading = false; if (!closed) Refresh(); }
    }
    private static string NormalizeTags(string? value) => string.Join(';', (value ?? "").Split([';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal));
    private void Refresh()
    {
        foreach (var field in new Control[] { name, description, tags, coins, agreement }) field.IsEnabled = !busy && !loading;
        cancel.IsEnabled = !busy; upload.IsEnabled = !busy && !loading && agreement.IsChecked == true && !string.IsNullOrWhiteSpace(name.Text);
        progress.IsVisible = loading || busy; progress.Text = loading ? "正在加载市场信息…" : "正在生成并上传模板…";
    }
    private async Task UploadAsync()
    {
        if (!upload.IsEnabled || busy || closed) return;
        busy = true; Refresh();
        try
        {
            var result = await marketplace.UploadLocalAsync(new(template.ID, name.Text ?? "", (int)(coins.Value ?? 0), description.Text, NormalizeTags(tags.Text)), lifetime.Token);
            if (result.IsSuccess) { Notice?.Invoke(result.Message ?? "模板已上传到市场。", false); busy = false; Close(true); }
            else if (result.Status != WMTemplateMarketplaceStatus.Cancelled) toast.Show(result.Message ?? "模板上传失败，请稍后重试。", true);
        }
        catch (Exception ex) { toast.Show(ex.Message, true); }
        finally { busy = false; if (!closed) Refresh(); }
    }
}
