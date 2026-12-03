using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed class GalleryCompressionDialog : DesktopModalDialog<GalleryCompressionBatch>
{
    private const int TargetSizePreset = 4;
    private static readonly string[] Presets = ["无损优化", "低损 · 高画质", "低损 · 均衡", "压缩 · 更小体积", "高压缩 · 约缩小 2/3", "自定义"];
    private static readonly int[] PresetQuality = [0, 96, GalleryCompressionOptions.DefaultQuality, 72];

    private sealed class CompressionLifetime
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public Task Pending { get; set; } = Task.CompletedTask;

        public async Task DisposeAsync()
        {
            try { await Pending; }
            finally { Cancellation.Dispose(); }
        }
    }

    private readonly CompressionLifetime lifetime;

    internal GalleryCompressionDialog(Window owner, Control background, int count, int unsupported, int lossyPhotoCount,
        string? destination, Func<GalleryCompressionOptions, IProgress<int>, CancellationToken, Task<GalleryCompressionBatch>> run)
        : this(owner, background, count, unsupported, lossyPhotoCount, destination, run,
            new Grid { RowDefinitions = new("*,Auto") }, new CompressionLifetime()) { }

    private GalleryCompressionDialog(Window owner, Control background, int count, int unsupported, int lossyPhotoCount,
        string? destination, Func<GalleryCompressionOptions, IProgress<int>, CancellationToken, Task<GalleryCompressionBatch>> run,
        Grid shell, CompressionLifetime lifetime)
        : base(owner, background, shell,
            450, "gallery-compression", "压缩图片", false, lifetime.Cancellation.Cancel, lifetime.DisposeAsync)
    {
        this.lifetime = lifetime;
        var body = new StackPanel { Margin = new Thickness(18, 16), Spacing = 12 };
        var cancellation = lifetime.Cancellation;
        var summary = new TextBlock
        {
            Text = $"压缩 {count} 张图片，保留原尺寸、格式和元数据。"
                + (unsupported > 0 ? $" 已跳过 {unsupported} 张不支持的图片。" : ""),
            TextWrapping = TextWrapping.Wrap
        };
        var presets = lossyPhotoCount > 0 ? new NativeSelect { ItemsSource = Presets, SelectedIndex = 0 } : null;
        if (presets is not null) AutomationProperties.SetName(presets, "压缩预设");
        double value = GalleryCompressionOptions.DefaultQuality;
        bool updatingPreset = false;
        var quality = new InspectorNumericField(
            "图片质量", value, GalleryCompressionOptions.MinimumQuality, GalleryCompressionOptions.MaximumQuality, 0.1,
            next =>
            {
                value = next;
                if (updatingPreset || presets is null) return;
                var preset = Array.FindIndex(PresetQuality, q => q == next);
                presets.SelectedIndex = preset > 0 ? preset : Presets.Length - 1;
            }, () => { }, () => { }, () => { }, "%")
        {
            IsVisible = false
        };
        AutomationProperties.SetAutomationId(quality.Track, "gallery-compression-quality-slider");
        AutomationProperties.SetAutomationId(quality.Number, "gallery-compression-quality-number");
        quality.Track.IsSnapToTickEnabled = false;
        quality.Track.SmallChange = 0.1;
        quality.Track.LargeChange = 1;
        var targetHint = new TextBlock
        {
            Text = "逐张调整 JPEG 和 WebP 的画质，目标体积为原图的三分之一。",
            Classes = { "settings-description" },
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        if (presets is not null) presets.SelectionChanged += (_, _) =>
        {
            var selected = presets.SelectedIndex;
            quality.IsVisible = selected > 0 && selected != TargetSizePreset;
            targetHint.IsVisible = selected == TargetSizePreset;
            if (selected <= 0 || selected >= PresetQuality.Length) return;
            updatingPreset = true;
            value = PresetQuality[selected];
            quality.SetValue(value);
            updatingPreset = false;
        };

        var location = new TextBlock
        {
            Text = destination is null ? "保存位置：原图所在文件夹" : $"保存位置：{destination}",
            Classes = { "settings-description" },
            TextWrapping = TextWrapping.Wrap
        };
        var counter = new TextBlock { IsVisible = false };
        var progress = new ProgressBar { Minimum = 0, Maximum = count, IsVisible = false };
        var start = FKDialogChrome.CreateActionButton("生成压缩副本", "primary", isDefault: true);
        var cancel = FKDialogChrome.CreateActionButton("取消", "secondary", RequestClose, isCancel: true);
        AutomationProperties.SetAutomationId(start, "gallery-compression-start");
        AutomationProperties.SetAutomationId(cancel, "gallery-compression-cancel");
        body.Children.Add(summary);
        if (presets is null)
        {
            var mode = new TextBlock { Text = "无损压缩", Classes = { "settings-label" } };
            body.Children.Add(FKDialogChrome.CreateGroup(
                FKDialogChrome.CreateRow("压缩方式", mode, divider: false, labelWidth: 76, compact: false)));
            body.Children.Add(new TextBlock { Text = "保留每个像素，文件变小时才生成副本。", Classes = { "settings-description" } });
        }
        else
        {
            body.Children.Add(FKDialogChrome.CreateGroup(
                FKDialogChrome.CreateRow("压缩预设", presets, divider: false, labelWidth: 76, compact: false)));
            body.Children.Add(quality);
            body.Children.Add(targetHint);
            if (lossyPhotoCount < count)
                body.Children.Add(new TextBlock { Text = "PNG 和 TIFF 始终使用无损压缩。", Classes = { "settings-description" } });
        }
        body.Children.Add(location);
        body.Children.Add(counter);
        body.Children.Add(progress);
        shell.Children.Add(new ScrollViewer
        {
            Content = body,
            Padding = default,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        var footer = FKDialogChrome.CreateFooter(leading: null, cancel, start);
        Grid.SetRow(footer, 1);
        shell.Children.Add(footer);
        CycleFocus(() => presets is null ? [cancel, start] : [presets, quality.Track, quality.Number, cancel, start]);
        start.Click += (_, _) =>
        {
            if (lifetime.Pending.IsCompleted && IsOpen) lifetime.Pending = CompressAsync();
        };

        async Task CompressAsync()
        {
            quality.CloseEditor();
            var selected = presets?.SelectedIndex ?? 0;
            var options = new GalleryCompressionOptions(selected == 0, value, selected == TargetSizePreset);
            if (presets is not null) presets.IsEnabled = false;
            quality.IsEnabled = start.IsEnabled = false;
            cancel.Content = "停止";
            counter.Text = $"正在压缩 0 / {count}";
            counter.IsVisible = progress.IsVisible = true;
            try
            {
                var updates = new Progress<int>(done =>
                {
                    if (!IsOpen || cancellation.IsCancellationRequested) return;
                    progress.Value = done;
                    counter.Text = $"正在压缩 {done} / {count}";
                });
                Complete(await run(options, updates, cancellation.Token));
            }
            catch (Exception error)
            {
                if (!IsOpen) return;
                progress.IsVisible = false;
                counter.Text = error.Message;
                cancel.Content = "关闭";
            }
        }
    }

    public override void RequestClose()
    {
        if (lifetime.Pending.IsCompleted) base.RequestClose();
        else lifetime.Cancellation.Cancel();
    }
}
