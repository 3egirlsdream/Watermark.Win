using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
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
    private string[]? presentedTags;
    private string? presentedGalleryId;
    private readonly ChoiceGroup localGroup = new();
    private readonly ChoiceGroup externalGroup = new();
    private readonly ChoiceGroup smartGroup = new();
    private IPointer? dragPointer;
    private Point dragStart;
    private bool dragging, isOpen;
    private Thickness safe;
    private double viewportWidth, viewportHeight;
    private bool Compact => viewportWidth <= 0 || viewportWidth < 720;
    private readonly TranslateTransform slide = new();
    private CancellationTokenSource? motion;

    public bool IsOpen => isOpen;

    public MobileGallerySwitcherDrawer(MobileGalleryShell owner)
    {
        this.owner = owner;
        IsVisible = false;
        scrim.PointerPressed += (_, _) => owner.CloseSwitcher();
        Surface(drawer, "WindowBackgroundBrush");
        drawer.BorderThickness = new(0);
        var title = Text("图库与相册", 16.5, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 0, 0, 4);
        contents.Children.Add(title);
        contents.Children.Add(SectionLabel("我的图库", new Thickness(8, 6, 0, 2)));
        contents.Children.Add(localGroup.Card);
        contents.Children.Add(SectionLabel("外置存储", new Thickness(8, 12, 0, 4)));
        contents.Children.Add(externalGroup.Card);
        contents.Children.Add(SectionLabel("智能分类", new Thickness(8, 12, 0, 4)));
        contents.Children.Add(smartGroup.Card);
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
        double dragOrigin = 0;
        var startedOnGrabber = false;
        var scrollScopeActive = false;
        var snapGen = 0;

        drawer.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!isOpen || dragPointer is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            var onGrabber = Compact && e.GetPosition(drawer).Y <= 24;
            startedOnGrabber = onGrabber;
            if (!onGrabber && Compact && scroll.Offset.Y > 0.5) return;
            snapGen++;
            dragPointer = e.Pointer;
            dragStart = e.GetPosition(this);
        }, RoutingStrategies.Tunnel);
        drawer.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (dragPointer != e.Pointer) return;
            var current = e.GetPosition(this);
            var delta = current - dragStart;
            var compact = Compact;
            var primary = compact ? delta.Y : -delta.X;
            var secondary = compact ? Math.Abs(delta.X) : Math.Abs(delta.Y);
            if (!dragging)
            {
                if (!startedOnGrabber)
                {
                    if (primary < -6 || (secondary > 10 && secondary > Math.Abs(primary))) { dragPointer = null; return; }
                    if (compact && scroll.Offset.Y > 0.5) { dragPointer = null; return; }
                }
                if (primary < (startedOnGrabber ? 4 : 14) || primary < secondary * 1.15) return;
                e.Pointer.Capture(drawer);
                dragging = true;
                dragOrigin = compact ? current.Y : -current.X;
                SetScrollScope(true);
            }
            e.PreventGestureRecognition();
            e.Handled = true;
            var travel = Travel;
            var clamped = Math.Clamp((compact ? current.Y : -current.X) - dragOrigin, 0, travel);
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
            var distance = (Compact ? end.Y : -end.X) - dragOrigin;
            EndDrag();
            SetScrollScope(false);
            if (!wasDragging) return;
            e.PreventGestureRecognition();
            e.Handled = true;
            if (distance > 64) owner.CloseSwitcher();
            else SnapBack();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        drawer.PointerCaptureLost += (_, e) =>
        {
            if (!dragging || dragPointer != e.Pointer) return;
            EndDrag();
            SetScrollScope(false);
            if (isOpen) SnapBack();
        };

        void SetScrollScope(bool active)
        {
            if (scrollScopeActive == active) return;
            scrollScopeActive = active;
            if (active) FrostedGlassBackdrop.BeginScrollActivity();
            else FrostedGlassBackdrop.EndScrollActivity();
        }

        void SnapBack()
        {
            var startX = slide.X;
            var startY = slide.Y;
            var startOpacity = scrim.Opacity;
            if ((Math.Abs(startX) < 0.5 && Math.Abs(startY) < 0.5) || TopLevel.GetTopLevel(drawer) is not { } top || !MobileMotion.ShouldAnimatePages)
            {
                slide.Transitions = null;
                slide.X = 0; slide.Y = 0;
                scrim.Opacity = 1;
                return;
            }
            var gen = ++snapGen;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            void Step(TimeSpan _)
            {
                if (gen != snapGen || !isOpen || !drawer.IsAttachedToVisualTree()) return;
                var t = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds / 150.0, 0.0, 1.0);
                var ease = 1.0 - Math.Pow(1.0 - t, 3);
                slide.X = startX * (1.0 - ease);
                slide.Y = startY * (1.0 - ease);
                scrim.Opacity = startOpacity + (1.0 - startOpacity) * ease;
                if (t < 1.0) top.RequestAnimationFrame(Step);
                else { slide.X = 0; slide.Y = 0; scrim.Opacity = 1; }
            }
            top.RequestAnimationFrame(Step);
        }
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
        if (!ReferenceEquals(galleries, records) || !ReferenceEquals(presentedTags, userTags) || presentedGalleryId != galleryId)
            UpdateContents(records, userTags, galleryId);
        isOpen = true;
        motion?.Cancel();
        motion?.Dispose();
        motion = null;
        slide.Transitions = null;
        slide.X = 0;
        slide.Y = 0;
        scrim.Transitions = null;
        IsVisible = true;
        IsHitTestVisible = true;
        var anchor = Compact ? new Vector(0, -1) : new Vector(1, 0);
        motion = MobileMotion.AnimateSheet(this, drawer, scrim, anchor, entering: true);
    }

    public void Close()
    {
        EndDrag();
        if (!isOpen && !IsVisible) return;
        isOpen = false;
        IsHitTestVisible = false;
        motion?.Cancel();
        motion?.Dispose();
        motion = null;
        slide.Transitions = null;
        scrim.Transitions = null;
        var anchor = Compact ? new Vector(0, -1) : new Vector(1, 0);
        motion = MobileMotion.AnimateSheetDismiss(this, drawer, scrim, slide, anchor, Travel, () =>
        {
            if (!isOpen)
            {
                scrim.Opacity = 0;
                IsVisible = false;
                drawer.Opacity = 1;
            }
        });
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
            drawer.BorderThickness = new(0);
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
            drawer.BorderThickness = new(0);
            drawer.Padding = new(14 + safe.Left, safe.Top + 10, 14, Math.Max(safe.Bottom, 16));
            drawer.BoxShadow = BoxShadows.Parse("2 0 12 0 #1C000000");
        }
    }

    internal void UpdateContents(MobileGalleryRecord[] records, string[] userTags, string galleryId)
    {
        galleries = records;
        presentedTags = userTags;
        presentedGalleryId = galleryId;
        var localRows = new List<ChoiceRow>();
        var externalRows = new List<ChoiceRow>();
        foreach (var gallery in records)
        {
            var id = gallery.Id;
            var selected = id == galleryId;
            if (gallery.ExternalVolume is null)
            {
                var detail = $"{gallery.Folders.Length} 个文件夹 · {gallery.ImportedFiles.Length} 张导入";
                localRows.Add(new("gallery:" + id, new(gallery.Name, detail, selected), () =>
                {
                    var row = new Grid { ColumnDefinitions = new("*,44") };
                    row.Children.Add(Choice(gallery.Name, "folder", AmberSoft, AmberText, () => owner.SwitchGalleryAsync(id), selected, detail));
                    var more = MobileMotion.ChromeButton(Button(gallery.Name + " 的操作", () =>
                    {
                        if (galleries.FirstOrDefault(record => record.Id == id) is { } current)
                            owner.ShowGalleryActions(current);
                    }, "dots-three"));
                    more.Width = more.Height = 44;
                    more.VerticalAlignment = VerticalAlignment.Center;
                    more.CornerRadius = new(22);
                    Grid.SetColumn(more, 1);
                    row.Children.Add(more);
                    return row;
                }));
            }
            else
            {
                var online = owner.IsOnline(gallery);
                var detail = online ? "在线 · 只读浏览" : "离线 · 保留选片记录";
                externalRows.Add(new("gallery:" + id, new(gallery.Name, detail, selected, online),
                    () => Choice(gallery.Name, "hard-drives", AppleIndigoSoft, AppleIndigo, () => owner.SwitchGalleryAsync(id), selected, detail, online)));
            }
        }
        localRows.Add(new("new", default, () =>
            Choice("新建图库", "plus", AmberSoft, AmberText, owner.CreateGalleryAsync, false, "创建独立相册分类", accentAction: true)));
        localGroup.Present(localRows);

        foreach (var volume in owner.UndiscoveredVolumes())
        {
            var detail = volume.IsOnline ? volume.IsAuthorized ? "在线" : "点击授权读取" : "离线";
            externalRows.Add(new("volume:" + volume.Id + "|" + volume.RootUriOrPath, new(volume.DisplayName, detail, false, volume.IsOnline), () =>
            {
                var item = Choice(volume.DisplayName, "hard-drives", AmberSoft, AmberText, () =>
                {
                    var current = owner.UndiscoveredVolumes().FirstOrDefault(candidate =>
                        candidate.Id == volume.Id && candidate.RootUriOrPath == volume.RootUriOrPath);
                    return current is { IsOnline: true } ? owner.ConnectExternalAsync(current) : Task.CompletedTask;
                }, false, detail, volume.IsOnline);
                item.IsEnabled = volume.IsOnline;
                if (!volume.IsOnline) item.Opacity = 0.42;
                return item;
            }));
        }
        externalRows.Add(new("connect", default, () =>
            Choice("连接外置存储 / SD 卡", "plus", AppleIndigoSoft, AppleIndigo, owner.ConnectExternalAsync, false, "直读读卡器、SD 卡或 U 盘", accentAction: true)));
        externalGroup.Present(externalRows);

        var favoriteSelected = galleryId == "smart:favorites";
        var smartRows = new List<ChoiceRow>
        {
            new("favorites", new("我的收藏", null, favoriteSelected), () =>
                Choice("我的收藏", "heart", AppleRedSoft, AppleRed, () => owner.OpenSmartAsync(null), favoriteSelected, null))
        };
        foreach (var tag in userTags)
        {
            var selected = galleryId == "smart:tag:" + tag;
            smartRows.Add(new("tag:" + tag, new(tag, null, selected),
                () => Choice(tag, "tag", AmberSoft, AmberText, () => owner.OpenSmartAsync(tag), selected, null)));
        }
        smartGroup.Present(smartRows);
    }

    private readonly record struct ChoiceState(string? Name, string? Detail, bool Selected, bool? Online = null);
    private sealed record ChoiceRow(string Key, ChoiceState State, Func<Control> CreateControl);

    private sealed class ChoiceGroup
    {
        public Border Card { get; } = InsetGroup(58, "SurfaceBrush");
        private readonly Dictionary<string, (ChoiceState State, StackPanel Row)> rows = new(StringComparer.Ordinal);

        public void Present(IReadOnlyList<ChoiceRow> desired)
        {
            var children = ((StackPanel)Card.Child!).Children;
            var desiredKeys = desired.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var key in rows.Keys.Where(key => !desiredKeys.Contains(key)).ToArray())
            {
                children.Remove(rows[key].Row);
                rows.Remove(key);
            }

            for (var i = 0; i < desired.Count; i++)
            {
                var item = desired[i];
                if (!rows.TryGetValue(item.Key, out var entry))
                {
                    entry = (item.State, Column(0, Hairline(new Thickness(58, 0, 0, 0)), item.CreateControl()));
                    rows.Add(item.Key, entry);
                }
                else if (entry.State != item.State)
                {
                    entry.Row.Children[1] = item.CreateControl();
                    rows[item.Key] = (item.State, entry.Row);
                }

                entry.Row.Children[0].IsVisible = i != 0;
                if (i < children.Count && ReferenceEquals(children[i], entry.Row)) continue;
                var oldIndex = children.IndexOf(entry.Row);
                if (oldIndex >= 0) children.Move(oldIndex, i);
                else children.Insert(i, entry.Row);
            }
        }
    }

    private Button Choice(string name, string icon, IBrush iconBg, IBrush iconFg, Func<Task> callback, bool selected, string? detail, bool? online = null, bool accentAction = false)
    {
        var button = MobileMotion.RowButton(Button(name, () => _ = owner.RunAsync(callback)));
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.MinHeight = detail is null ? 52 : 60;
        button.CornerRadius = new(0);
        button.Padding = new(14, 10);
        var leading = IconBadge(icon, iconBg, iconFg, size: 32, iconSize: 17, radius: 9);
        var row = new Grid { ColumnDefinitions = new("32,*,Auto"), ColumnSpacing = 12, Children = { leading } };
        var labels = Column(2, Text(name, 15, selected || accentAction, accentAction ? AmberText : null));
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
            var check = Icon("check", 18, AmberText);
            Grid.SetColumn(check, 2); row.Children.Add(check);
        }
        button.Content = row;
        return button;
    }
}
