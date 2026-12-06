using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed class MobileExternalCopySheet : UserControl, IDisposable
{
    private readonly MobileExternalCopyService copier;
    private readonly IReadOnlyList<MobilePhotoEntry> entries, selection;
    private readonly MobilePhotoBrowserStateRecord state;
    private readonly MobileGalleryRecord[] targets;
    private readonly CancellationToken lifetime;
    private readonly NativeFields fields;
    private readonly TextBox name;
    private readonly TextBlock status = Text("", 12);
    private readonly ProgressBar progress = new() { Minimum = 0, Maximum = 1, IsVisible = false };
    private readonly Button start;
    private readonly Button cancel;
    private CancellationTokenSource? operation;
    private bool disposed;
    public bool IsCopying => operation is not null;
    internal Task PendingCopy { get; private set; } = Task.CompletedTask;
    public event Action<MobileExternalCopyResult?>? Closed;

    public MobileExternalCopySheet(MobileGalleryRecord[] galleries, string volumeName, int selectedCount, MobileExternalCopyService copier,
        IReadOnlyList<MobilePhotoEntry> entries, IReadOnlyList<MobilePhotoEntry> selection, MobilePhotoBrowserStateRecord state, CancellationToken lifetime)
    {
        this.copier = copier; this.entries = entries; this.selection = selection; this.state = state; this.lifetime = lifetime;
        targets = galleries.Where(gallery => gallery.ExternalVolume is null).ToArray();
        fields = new(Select("拷回范围", [$"当前已选 ({selectedCount})", "全部收藏", "全部已评分", "全部照片"], selectedCount > 0 ? 0 : 3),
            Select("目录组织", ["按拍摄日期", "平铺到同一目录", "保留原目录结构"]),
            Select("重名处理", ["智能去重", "自动重命名", "跳过同名"]),
            Select("目标图库", new[] { "新建图库" }.Concat(targets.Select(gallery => gallery.Name))));
        name = new TextBox { Text = volumeName, Watermark = "新图库名称", MinHeight = 44, MaxLength = 80 };
        AutomationProperties.SetName(name, "新图库名称");
        AutomationProperties.SetName(progress, "照片拷回进度");
        start = MobileMotion.SurfaceButton(Button("开始拷回", () => { if (!IsCopying) PendingCopy = CopyAsync(); }, primary: true));
        start.HorizontalAlignment = HorizontalAlignment.Stretch;
        start.MinHeight = 48;
        start.CornerRadius = new(14);
        cancel = MobileMotion.SurfaceButton(Button("取消", () => { if (!TryCancelCopy()) Closed?.Invoke(null); }));
        cancel.HorizontalAlignment = HorizontalAlignment.Stretch;
        cancel.MinHeight = 48;
        cancel.CornerRadius = new(14);
        Token(cancel, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "SurfaceBrush");
        fields.Target.SelectionChanged += (_, _) => name.IsVisible = fields.Target.SelectedIndex <= 0;
        status.TextWrapping = TextWrapping.Wrap;
        var formCard = Card(Column(10,
            Field("拷回范围", fields.Scope), Field("目录组织", fields.Layout), Field("重名处理", fields.Conflict),
            Field("目标图库", fields.Target), name), radius: 16, padding: new Thickness(14, 14), surfaceKey: "SurfaceBrush");
        var actions = new Grid { ColumnDefinitions = new("*,1.35*"), ColumnSpacing = 10, Margin = new Thickness(0, 6, 0, 0), Children = { cancel } };
        Grid.SetColumn(start, 1); actions.Children.Add(start);
        var closeBtn = CloseCircleButton("关闭拷回本地", () => { if (!TryCancelCopy()) Closed?.Invoke(null); });
        var heading = Text("拷回本地", 17, true);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Bar(new Border { Width = 44 }, heading, closeBtn, 44);
        var desc = MutedText("保持外置存储只读，安全复制所选照片到手机本地图库", 12.5);
        desc.HorizontalAlignment = HorizontalAlignment.Center;
        var body = Column(10, header, desc, formCard, progress, status, actions);
        body.Margin = new Thickness(16, 2, 16, 18);
        Content = body;
    }

    private static StackPanel Field(string label, Control control) => Column(6, MutedText(label, 12, true), control);

    public bool TryCancelCopy()
    {
        if (operation is null) return false;
        operation.Cancel();
        status.Text = "正在取消…";
        return true;
    }

    private async Task CopyAsync()
    {
        if (IsCopying || disposed) return;
        if (fields.Target.SelectedIndex <= 0 && string.IsNullOrWhiteSpace(name.Text))
        { status.Text = "请输入新图库名称。"; return; }
        var current = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        operation = current;
        SetWorking(true);
        progress.Value = 0;
        status.Text = "正在准备拷回…";
        MobileExternalCopyResult? completed = null;
        try
        {
            var options = new MobileExternalCopyOptions((MobileExternalCopyScope)Math.Max(0, fields.Scope.SelectedIndex),
                fields.Layout.SelectedIndex switch { 1 => MobileExternalCopyLayout.Flat, 2 => MobileExternalCopyLayout.PreserveFolders, _ => MobileExternalCopyLayout.TakenDate },
                (MobileExternalCopyConflict)Math.Max(0, fields.Conflict.SelectedIndex),
                fields.Target.SelectedIndex > 0 ? targets[fields.Target.SelectedIndex - 1].Id : null, name.Text ?? "");
            var updates = new Progress<MobileExternalCopyProgress>(value =>
            {
                if (disposed || operation != current || current.IsCancellationRequested) return;
                var fraction = value.CurrentFileSize > 0 ? Math.Clamp(value.CurrentBytes / (double)value.CurrentFileSize, 0, 1) : 0;
                progress.Value = value.Total > 0 ? (value.Completed + fraction) / value.Total : 0;
                progress.IsIndeterminate = value.CurrentFile is not null && value.CurrentFileSize <= 0;
                status.Text = $"{value.Completed} / {value.Total}  {value.CurrentFile}";
            });
            var result = await copier.CopyAsync(entries, selection, state, options, updates, current.Token);
            if (result.Copied + result.Skipped == 0) status.Text = "指定范围内没有可拷回的照片。";
            else completed = result;
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { status.Text = "拷回已取消。"; }
        catch (Exception ex)
        {
            Console.Error.WriteLine("外置拷回失败 " + ex.GetType().Name);
            status.Text = "拷回失败，请检查外置存储连接和本机可用空间。";
        }
        finally
        {
            operation = null;
            current.Dispose();
            SetWorking(false);
        }
        if (!disposed && completed is not null) Closed?.Invoke(completed);
    }

    private void SetWorking(bool working)
    {
        progress.IsVisible = working;
        start.IsEnabled = name.IsEnabled = fields.Scope.IsEnabled = fields.Layout.IsEnabled =
            fields.Conflict.IsEnabled = fields.Target.IsEnabled = !working;
    }

    public void Dispose()
    {
        disposed = true;
        operation?.Cancel();
    }

    private sealed record NativeFields(NativeSelect Scope, NativeSelect Layout, NativeSelect Conflict, NativeSelect Target);
}
