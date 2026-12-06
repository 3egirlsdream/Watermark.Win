using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed class MobileGallerySwitcherDrawer : Grid
{
    private readonly MobileGalleryShell owner;
    private readonly Border scrim = new() { Background = DrawerScrim, Opacity = 0 };
    private readonly Border drawer = new() { ClipToBounds = true };
    private readonly Border grabber = Grabber();
    private readonly StackPanel contents = Column(8);
    private readonly ScrollViewer scroll;
    private MobileGalleryRecord[] galleries = [];
    private string[] tags = [];
    private string active = "";
    private IPointer? dragPointer;
    private Point dragStart;
    private bool dragging, isOpen;
    private int animationVersion;
    private Thickness safe;
    private double viewportWidth, viewportHeight;
    private bool Compact => viewportWidth <= 0 || viewportWidth < 720;
    private readonly TranslateTransform slide = new();
    private readonly Transitions slideTransitions = MobileMotion.TranslateTransitions(MobileMotion.SheetEnter);

    public bool IsOpen => isOpen;

    public MobileGallerySwitcherDrawer(MobileGalleryShell owner)
    {
        this.owner = owner;
        IsVisible = false;
        scrim.PointerPressed += (_, _) => owner.CloseSwitcher();
        Surface(drawer, "WindowBackgroundBrush");
        BorderLine(drawer);
        scroll = Scroll(contents);
        var host = new Grid { RowDefinitions = new("Auto,*") };
        host.Children.Add(grabber);
        Grid.SetRow(scroll, 1);
        host.Children.Add(scroll);
        drawer.Child = host;
        drawer.RenderTransform = slide;
        Children.Add(scrim); Children.Add(drawer);
        WireDragGesture();
        ArrangeChrome();
    }

    private double Travel => Compact
        ? Math.Max(360, (drawer.Bounds.Height > 0 ? drawer.Bounds.Height : viewportHeight * 0.72) + safe.Bottom + 24)
        : (double.IsFinite(drawer.Width) ? drawer.Width : 320) + safe.Left + 16;

    private void WireDragGesture()
    {
        drawer.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (isOpen && dragPointer is null && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                dragPointer = e.Pointer;
                dragStart = e.GetPosition(this);
            }
        }, RoutingStrategies.Tunnel);
        drawer.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (dragPointer != e.Pointer) return;
            var delta = e.GetPosition(this) - dragStart;
            var compact = Compact;
            var primary = compact ? delta.Y : -delta.X;
            var secondary = compact ? Math.Abs(delta.X) : Math.Abs(delta.Y);
            if (!dragging)
            {
                if (secondary > 10 && secondary > Math.Abs(primary)) { dragPointer = null; return; }
                if (primary < 10 || primary < secondary) return;
                if (compact && scroll.Offset.Y > 1) { dragPointer = null; return; }
                e.Pointer.Capture(drawer);
                dragging = true;
            }
            e.PreventGestureRecognition();
            e.Handled = true;
            var travel = Travel;
            var clamped = Math.Clamp(primary, 0, travel);
            slide.Transitions = null;
            if (compact) slide.Y = clamped;
            else slide.X = -clamped;
            scrim.Transitions = null;
            scrim.Opacity = Math.Clamp(1 - clamped / travel, 0, 1);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        drawer.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (dragPointer != e.Pointer) return;
            var wasDragging = dragging;
            var end = e.GetPosition(this);
            var distance = Compact ? end.Y - dragStart.Y : dragStart.X - end.X;
            EndDrag();
            if (!wasDragging) return;
            e.PreventGestureRecognition();
            e.Handled = true;
            if (distance > 64) owner.CloseSwitcher();
            else
            {
                slide.Transitions = slideTransitions;
                slide.X = 0; slide.Y = 0;
                MobileMotion.FadeTo(scrim, 1, MobileMotion.Fast);
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        drawer.PointerCaptureLost += (_, e) =>
        {
            if (!dragging || dragPointer != e.Pointer) return;
            EndDrag();
            if (isOpen)
            {
                slide.Transitions = slideTransitions;
                slide.X = 0; slide.Y = 0;
                MobileMotion.FadeTo(scrim, 1, MobileMotion.Fast);
            }
        };
    }

    private void EndDrag()
    {
        var pointer = dragPointer;
        dragPointer = null;
        dragging = false;
        if (pointer?.Captured == drawer) pointer.Capture(null);
    }

    public void Open(MobileGalleryRecord[] records, string[] userTags, string galleryId)
    {
        UpdateContents(records, userTags, galleryId);
        ArrangeChrome();
        animationVersion++;
        isOpen = true;
        slide.Transitions = null;
        scrim.Transitions = null;
        scrim.Opacity = 0;
        if (Compact)
        {
            slide.X = 0;
            slide.Y = Travel;
        }
        else
        {
            slide.Y = 0;
            slide.X = -Travel;
        }
        IsVisible = true;
        IsHitTestVisible = true;
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!isOpen || dragging) return;
            slide.Transitions = MobileMotion.ReducedMotion ? null : slideTransitions;
            slide.X = 0; slide.Y = 0;
            MobileMotion.FadeTo(scrim, 1, MobileMotion.Standard);
        }, global::Avalonia.Threading.DispatcherPriority.Render);
    }

    public void Close()
    {
        EndDrag();
        if (!isOpen)
        {
            IsVisible = false;
            return;
        }
        isOpen = false;
        IsHitTestVisible = false;
        if (MobileMotion.ReducedMotion)
        {
            IsVisible = false;
            return;
        }
        var version = ++animationVersion;
        slide.Transitions = MobileMotion.TranslateTransitions(MobileMotion.SheetExit);
        if (Compact) slide.Y = Travel;
        else slide.X = -Travel;
        MobileMotion.FadeTo(scrim, 0, MobileMotion.SheetExit);
        global::Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            if (animationVersion != version || isOpen) return;
            IsVisible = false;
        }, TimeSpan.FromMilliseconds(200));
    }
    public void UpdateWidth(double width) => UpdateSize(width, viewportHeight);
    public void UpdateSize(double width, double height) { viewportWidth = width; viewportHeight = height; ArrangeChrome(); }
    public void ApplySafeArea(Thickness padding) { safe = padding; ArrangeChrome(); }

    private void ArrangeChrome()
    {
        grabber.IsVisible = Compact;
        if (Compact)
        {
            drawer.HorizontalAlignment = HorizontalAlignment.Stretch;
            drawer.VerticalAlignment = VerticalAlignment.Bottom;
            drawer.Width = double.NaN;
            drawer.MaxWidth = 600;
            drawer.MaxHeight = viewportHeight > 0 ? Math.Max(340, viewportHeight * 0.80) : 640;
            drawer.CornerRadius = new(26, 26, 0, 0);
            drawer.BorderThickness = new(0, 0.8, 0, 0);
            drawer.Padding = new(16 + safe.Left, 0, 16 + safe.Right, Math.Max(safe.Bottom, 16));
            drawer.BoxShadow = AppleSheetShadow;
        }
        else
        {
            drawer.HorizontalAlignment = HorizontalAlignment.Left;
            drawer.VerticalAlignment = VerticalAlignment.Stretch;
            drawer.Width = Math.Min(320, Math.Max(260, viewportWidth * 0.42));
            drawer.MaxWidth = 340;
            drawer.MaxHeight = double.PositiveInfinity;
            drawer.CornerRadius = new(0, 20, 20, 0);
            drawer.BorderThickness = new(0, 0, 1, 0);
            drawer.Padding = new(14 + safe.Left, safe.Top + 10, 14, Math.Max(safe.Bottom, 16));
            drawer.BoxShadow = BoxShadows.Parse("6 0 22 -6 #36000000");
        }
    }

    internal void UpdateContents(MobileGalleryRecord[] records, string[] userTags, string galleryId)
    {
        galleries = records;
        tags = userTags;
        active = galleryId;
        contents.Children.Clear();

        var close = CloseCircleButton("关闭图库切换", owner.CloseSwitcher);
        var title = Text("图库与相册", 17, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Bar(new Border { Width = 44 }, title, close, 46);
        contents.Children.Add(header);

        contents.Children.Add(SectionLabel("我的图库", new Thickness(8, 6, 0, 2)));
        var localRows = new List<Control>();
        foreach (var gallery in galleries.Where(item => item.ExternalVolume is null))
        {
            var row = new Grid { ColumnDefinitions = new("*,44") };
            var button = Choice(gallery.Name, "folder", AppleBlue, () => owner.SwitchGalleryAsync(gallery.Id), gallery.Id == active,
                $"{gallery.Folders.Length} 个文件夹 · {gallery.ImportedFiles.Length} 张导入");
            var more = MobileMotion.ChromeButton(Button(gallery.Name + " 的操作", () => owner.ShowGalleryActions(gallery), "dots-three"));
            more.Width = more.Height = 44;
            more.VerticalAlignment = VerticalAlignment.Center;
            more.CornerRadius = new(22);
            row.Children.Add(button); Grid.SetColumn(more, 1); row.Children.Add(more);
            localRows.Add(row);
        }
        localRows.Add(Choice("新建图库", "plus", AppleBlue, owner.CreateGalleryAsync, false, "创建独立相册分类", accentAction: true));
        contents.Children.Add(InsetGroup(56, "SurfaceBrush", localRows.ToArray()));

        contents.Children.Add(SectionLabel("外置存储", new Thickness(8, 10, 0, 2)));
        var externalRows = new List<Control>();
        foreach (var gallery in galleries.Where(item => item.ExternalVolume is not null))
        {
            var status = owner.IsOnline(gallery);
            externalRows.Add(Choice(gallery.Name, "hard-drives", AppleIndigo, () => owner.SwitchGalleryAsync(gallery.Id), gallery.Id == active,
                status ? "在线 · 只读浏览" : "离线 · 保留选片记录", status));
        }
        foreach (var volume in owner.UndiscoveredVolumes())
        {
            var item = Choice(volume.DisplayName, "hard-drives", AppleOrange, () => owner.ConnectExternalAsync(volume), false,
                volume.IsOnline ? volume.IsAuthorized ? "在线" : "点击授权读取" : "离线", volume.IsOnline);
            item.IsEnabled = volume.IsOnline;
            if (!volume.IsOnline) item.Opacity = 0.42;
            externalRows.Add(item);
        }
        externalRows.Add(Choice("连接外置存储 / SD 卡", "plus", AppleIndigo, owner.ConnectExternalAsync, false, "直读读卡器、SD 卡或 U 盘", accentAction: true));
        contents.Children.Add(InsetGroup(56, "SurfaceBrush", externalRows.ToArray()));

        contents.Children.Add(SectionLabel("智能分类", new Thickness(8, 10, 0, 2)));
        var smartRows = new List<Control>
        {
            Choice("我的收藏", "heart", AppleRed, () => owner.OpenSmartAsync(null), active == "smart:favorites", null)
        };
        foreach (var tag in tags)
            smartRows.Add(Choice(tag, "tag", AppleOrange, () => owner.OpenSmartAsync(tag), active == "smart:tag:" + tag, null));
        contents.Children.Add(InsetGroup(56, "SurfaceBrush", smartRows.ToArray()));
    }

    private Button Choice(string name, string icon, IBrush iconFill, Func<Task> callback, bool selected, string? detail, bool? online = null, bool accentAction = false)
    {
        var button = MobileMotion.RowButton(Button(name, () => _ = owner.RunAsync(callback)));
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.MinHeight = detail is null ? 50 : 58;
        button.CornerRadius = new(0);
        button.Padding = new(14, 10);
        var leading = accentAction
            ? IconBadge(icon, AppleBlueSoft, AppleBlue, size: 30, iconSize: 16, radius: 7.5)
            : AppleIconTile(icon, iconFill, size: 30, iconSize: 16, radius: 7.5);
        var row = new Grid { ColumnDefinitions = new("30,*,Auto"), ColumnSpacing = 12, Children = { leading } };
        var labels = Column(2, Text(name, 15, selected || accentAction, accentAction ? AppleBlue : null));
        if (detail is not null)
        {
            var sub = MutedText(detail, 12);
            labels.Children.Add(sub);
        }
        labels.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(labels, 1); row.Children.Add(labels);
        if (online.HasValue)
        {
            var dot = Dot(online.Value);
            Grid.SetColumn(dot, 2); row.Children.Add(dot);
        }
        else if (selected)
        {
            var check = Icon("check", 17, AppleBlue);
            Grid.SetColumn(check, 2); row.Children.Add(check);
        }
        button.Content = row;
        return button;
    }
}
