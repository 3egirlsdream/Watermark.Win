using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using static Watermark.Shared.Models.WMPhotoMetadataField;

namespace Watermark.Avalonia.Galleries;

internal sealed class GalleryPhotoMetadataDialog : DesktopModalDialog<bool>
{
    private static readonly (string Name, (WMPhotoMetadataField Field, string Label, string? Example)[] Fields)[] Groups =
    [
        ("拍摄信息",
        [
            (CapturedAt, "拍摄时间", "2026-12-07 14:30:00 +08:00"),
            (Make, "相机品牌", null), (Model, "相机型号", null),
            (LensMake, "镜头品牌", null), (LensModel, "镜头型号", null),
            (ExposureTime, "快门（秒）", "1/250"), (FNumber, "光圈", "2.8"),
            (Iso, "ISO", "400"), (FocalLength, "焦距（mm）", "35")
        ]),
        ("地点", [(Coordinates, "纬度、经度", "31.2304, 121.4737"), (Altitude, "海拔（米）", null)]),
        ("署名与说明", [(Title, "标题", null), (Description, "描述", null), (Artist, "作者", null), (Copyright, "版权", null)])
    ];

    private readonly Dictionary<WMPhotoMetadataField, TextBox> fields = [];
    private readonly TextBlock note = new() { Classes = { "settings-description" }, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock error = new() { Foreground = StudioTheme.Danger, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly StackPanel form = new() { Spacing = 12, Margin = new Thickness(18, 12, 18, 16) };
    private readonly Button copy;
    private readonly Button save;
    private readonly Button cancel;
    private bool busy;

    private sealed class DialogWork
    {
        public Task PendingSave { get; set; } = Task.CompletedTask;
    }

    public GalleryPhotoMetadataDialog(Window owner, Control background, WMPhotoMetadataEdit edit,
        Func<Task<(string Name, IReadOnlyDictionary<WMPhotoMetadataField, string> Fields)?>> selectSource,
        Action<IReadOnlyDictionary<WMPhotoMetadataField, string>> write)
        : this(owner, background, edit, selectSource, write, new Grid { RowDefinitions = new("*,Auto") }, new DialogWork()) { }

    private GalleryPhotoMetadataDialog(Window owner, Control background, WMPhotoMetadataEdit edit,
        Func<Task<(string Name, IReadOnlyDictionary<WMPhotoMetadataField, string> Fields)?>> selectSource,
        Action<IReadOnlyDictionary<WMPhotoMetadataField, string>> write, Grid shell, DialogWork work)
        : base(owner, background, shell, 560, "gallery-metadata-editor", "编辑照片元数据", false, () => { }, () => work.PendingSave)
    {
        var photoName = Path.GetFileName(edit.Path);
        var target = new TextBlock
        {
            Text = photoName,
            Classes = { "settings-label" },
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        ToolTip.SetTip(target, edit.Path);
        note.Text = "保存会将改动写入原图。清空字段会删除对应的 EXIF 值。";
        copy = FKDialogChrome.CreateActionButton("从照片覆盖…", "secondary");
        AutomationProperties.SetAutomationId(copy, "gallery-metadata-copy");
        var sourceRow = new StackPanel { Spacing = 6, Children = { target, note, copy } };
        copy.HorizontalAlignment = HorizontalAlignment.Left;
        var header = new Border { Padding = new Thickness(18, 12, 18, 2), Child = sourceRow };

        var body = new Grid { RowDefinitions = new("Auto,*") };
        body.Children.Add(header);
        var scroll = new ScrollViewer { Content = form, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1);
        body.Children.Add(scroll);
        shell.Children.Add(body);

        foreach (var group in Groups)
        {
            form.Children.Add(new TextBlock { Text = group.Name, Classes = { "settings-label" }, FontWeight = FontWeight.SemiBold });
            var rows = new List<Control>();
            foreach (var (field, label, example) in group.Fields)
            {
                var input = new TextBox { Text = edit.Fields.GetValueOrDefault(field, ""), Watermark = example, MinWidth = 0 };
                AutomationProperties.SetName(input, label);
                AutomationProperties.SetAutomationId(input, "gallery-metadata-" + field);
                fields.Add(field, input);
                rows.Add(FKDialogChrome.CreateRow(label, input, divider: rows.Count < group.Fields.Length - 1, labelWidth: 100, compact: false));
                input.TextChanged += (_, _) => { if (!busy) UpdateSave(); };
            }
            form.Children.Add(FKDialogChrome.CreateGroup(rows.ToArray()));
        }

        cancel = FKDialogChrome.CreateActionButton("取消", "secondary", RequestClose, isCancel: true);
        save = FKDialogChrome.CreateActionButton("保存到原图", "primary");
        AutomationProperties.SetAutomationId(save, "gallery-metadata-save");
        AutomationProperties.SetAutomationId(error, "gallery-metadata-error");
        var footer = FKDialogChrome.CreateFooter(error, cancel, save);
        Grid.SetRow(footer, 1);
        shell.Children.Add(footer);
        CycleFocus(() => [copy, .. fields.Values, cancel, save], 8);
        copy.Click += async (_, _) => await ApplySourceAsync();
        save.Click += (_, _) =>
        {
            if (!busy) work.PendingSave = SaveAsync();
        };
        UpdateSave();

        Dictionary<WMPhotoMetadataField, string> Changes() => fields
            .Select(pair => (pair.Key, Value: (pair.Value.Text ?? "").Trim()))
            .Where(pair => pair.Value != edit.Fields.GetValueOrDefault(pair.Key, ""))
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        void UpdateSave() => save.IsEnabled = !busy && Changes().Count > 0;

        void SetBusy(bool value)
        {
            busy = value;
            copy.IsEnabled = cancel.IsEnabled = form.IsEnabled = !value;
            SetDialogCanClose(!value);
            UpdateSave();
        }

        async Task ApplySourceAsync()
        {
            if (busy) return;
            error.IsVisible = false;
            SetBusy(true);
            try
            {
                if (await selectSource() is not { } source || !IsOpen) return;
                if (source.Fields.Count == 0)
                {
                    ShowError("所选照片没有可复制的 EXIF 字段。");
                    return;
                }
                foreach (var (field, input) in fields)
                    input.Text = source.Fields.GetValueOrDefault(field, "");
                note.Text = $"已载入「{source.Name}」的可编辑字段。来源缺少的字段会在保存时从原图清除。";
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
            { ShowError(failure.Message); }
            finally { SetBusy(false); }
        }

        async Task SaveAsync()
        {
            if (busy) return;
            var changes = Changes();
            if (changes.Count == 0) return;
            error.IsVisible = false;
            SetBusy(true);
            WMPhotoMetadataField? invalidField = null;
            try
            {
                await Task.Run(() => write(changes));
                Complete(true);
            }
            catch (WMPhotoMetadataFieldException failure)
            {
                invalidField = failure.Field;
                ShowError($"{AutomationProperties.GetName(fields[failure.Field])}：{failure.Message}");
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
            { ShowError(failure.Message); }
            finally { SetBusy(false); }
            if (invalidField is { } field)
            {
                fields[field].BringIntoView();
                fields[field].Focus();
            }
        }

        void ShowError(string text)
        {
            error.Text = text;
            error.IsVisible = true;
        }
    }

    public override void RequestClose()
    {
        if (!busy) base.RequestClose();
    }

    protected override Size? FrameSizeForViewport(Size viewport) =>
        new Size(Math.Min(560, Math.Max(320, viewport.Width - 48)), Math.Min(660, Math.Max(300, viewport.Height - 56)));
}
