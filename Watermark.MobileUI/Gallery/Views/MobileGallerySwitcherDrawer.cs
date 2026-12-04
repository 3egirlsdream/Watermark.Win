using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed class MobileGallerySwitcherDrawer : Grid
{
    private readonly MobileGalleryShell owner;
    private readonly Border drawer = new() { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new(0, 16, 16, 0) };
    private readonly StackPanel contents = Column(6);
    private MobileGalleryRecord[] galleries = [];
    private string[] tags = [];
    private string active = "";
    private Point? start;
    private readonly TranslateTransform slide = new();

    public MobileGallerySwitcherDrawer(MobileGalleryShell owner)
    {
        this.owner = owner;
        IsVisible = false;
        var scrim = new Border { Background = DrawerScrim };
        scrim.PointerPressed += (_, _) => owner.CloseSwitcher();
        Surface(drawer);
        drawer.Child = Scroll(contents);
        drawer.RenderTransform = slide;
        slide.Transitions = new Transitions { new DoubleTransition
        {
            Property = TranslateTransform.XProperty, Duration = TimeSpan.FromMilliseconds(150)
        } };
        Children.Add(scrim); Children.Add(drawer);
        drawer.AddHandler(PointerPressedEvent, (_, e) => start = e.GetPosition(this), RoutingStrategies.Tunnel);
        drawer.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            var end = e.GetPosition(this);
            if (start is { } point && point.X - end.X > 45 && Math.Abs(point.Y - end.Y) < point.X - end.X)
            {
                e.Handled = true;
                owner.CloseSwitcher();
            }
            start = null;
        }, RoutingStrategies.Tunnel);
        drawer.PointerCaptureLost += (_, _) => start = null;
    }

    public void Open(MobileGalleryRecord[] records, string[] userTags, string galleryId)
    {
        UpdateContents(records, userTags, galleryId);
        slide.X = double.IsFinite(drawer.Width) ? -drawer.Width : 0;
        IsVisible = true;
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => slide.X = 0,
            global::Avalonia.Threading.DispatcherPriority.Render);
    }

    public void Close() { start = null; IsVisible = false; }
    public void UpdateWidth(double width) => drawer.Width = Math.Min(300, Math.Max(0, width) * 0.8);
    public void ApplySafeArea(Thickness safe) => drawer.Padding = new(10 + safe.Left, safe.Top + 5, 10, safe.Bottom);

    internal void UpdateContents(MobileGalleryRecord[] records, string[] userTags, string galleryId)
    {
        galleries = records;
        tags = userTags;
        active = galleryId;
        contents.Children.Clear();
        var title = Text("图库", 19, true);
        contents.Children.Add(Bar(Icon("images-square"), title, Button("关闭图库切换", owner.CloseSwitcher, "x"), 48));
        Header("外置存储");
        foreach (var gallery in galleries.Where(item => item.ExternalVolume is not null))
        {
            var status = owner.IsOnline(gallery);
            AddChoice(gallery.Name, "hard-drives", () => owner.SwitchGalleryAsync(gallery.Id), gallery.Id == active,
                status ? "在线" : "离线", status);
        }
        foreach (var volume in owner.UndiscoveredVolumes())
        {
            var item = Choice(volume.DisplayName, "hard-drives", () => owner.ConnectExternalAsync(volume), false,
                volume.IsOnline ? volume.IsAuthorized ? "在线" : "待授权" : "离线", volume.IsOnline);
            item.IsEnabled = volume.IsOnline;
            contents.Children.Add(item);
        }
        AddChoice("连接外置存储 / SD 卡", "plus", owner.ConnectExternalAsync);
        Header("我的图库");
        foreach (var gallery in galleries.Where(item => item.ExternalVolume is null))
        {
            var row = new Grid { ColumnDefinitions = new("*,44") };
            var button = Choice(gallery.Name, "folder", () => owner.SwitchGalleryAsync(gallery.Id), gallery.Id == active,
                $"{gallery.Folders.Length} 个文件夹 · {gallery.ImportedFiles.Length} 张导入");
            var more = Button(gallery.Name + " 的操作", () => owner.ShowGalleryActions(gallery), "dots-three");
            row.Children.Add(button); Grid.SetColumn(more, 1); row.Children.Add(more);
            contents.Children.Add(row);
        }
        AddChoice("新建图库", "plus", owner.CreateGalleryAsync);
        Header("智能分类");
        AddChoice("我的收藏", "heart", () => owner.OpenSmartAsync(null), active == "smart:favorites");
        foreach (var tag in tags) AddChoice(tag, "tag", () => owner.OpenSmartAsync(tag), active == "smart:tag:" + tag);

        void Header(string text)
        {
            var label = Text(text, 12, true);
            label.Margin = new(7, 9, 0, 0);
            contents.Children.Add(label);
        }
        void AddChoice(string name, string icon, Func<Task> callback, bool selected = false, string? detail = null, bool? online = null) =>
            contents.Children.Add(Choice(name, icon, callback, selected, detail, online));
    }

    private Button Choice(string name, string icon, Func<Task> callback, bool selected, string? detail, bool? online = null)
    {
        var button = Button(name, () => _ = owner.RunAsync(callback), primary: selected);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var ink = selected ? Brushes.White : null;
        var row = new Grid { ColumnDefinitions = new("20,*,Auto"), ColumnSpacing = 8, Children = { Icon(icon, 18, ink) } };
        var labels = Column(1, Text(name, 13, selected, ink));
        if (detail is not null) labels.Children.Add(Text(detail, 11, ink: ink));
        labels.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(labels, 1); row.Children.Add(labels);
        if (online.HasValue)
        {
            var dot = Dot(online.Value);
            Grid.SetColumn(dot, 2); row.Children.Add(dot);
        }
        button.Content = row;
        return button;
    }
}
