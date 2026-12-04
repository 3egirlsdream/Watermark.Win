using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

internal sealed class MobileGalleryTile : Border
{
    private readonly MobileGalleryShell owner;
    private readonly Grid surface = new();
    private readonly Image photo = new() { Stretch = Stretch.UniformToFill };
    private readonly Border thumbnail;
    private readonly Button open;
    private readonly Button check;
    private readonly TextBlock name = Text("", 14, true);
    private readonly TextBlock details = Text("", 12);
    private readonly TextBlock format = Text("", 9, true, Brushes.White);
    private readonly Border formatBadge;
    private readonly StackPanel notes = Row(3);
    private readonly Border heading;
    private readonly TextBlock group = Text("", 11, true, Brushes.White);
    private readonly DispatcherTimer hold = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private MobileGalleryShell.GalleryCell? cell;
    private CancellationTokenSource? loading;
    private NativePreviewBitmapCache.Lease? lease;
    private Point pressed;
    private IPointer? pointer;
    private IPointer? sweepPointer;
    private Point sweepStart, lastSweepPoint;
    private List<(MobileGalleryTile Tile, MobilePhotoEntry Photo)>? swept;
    private bool consumed, list;

    public MobileGalleryTile(MobileGalleryShell owner)
    {
        this.owner = owner;
        CornerRadius = new(6);
        ClipToBounds = true;
        Surface(this, "SurfaceMutedBrush");
        thumbnail = new Border { CornerRadius = new(6), ClipToBounds = true, IsHitTestVisible = false };
        var eye = Icon("image", 22);
        eye.Opacity = 0.32;
        thumbnail.Child = new Grid { Children = { eye, photo } };
        formatBadge = Badge(format);
        formatBadge.Margin = new(4);
        formatBadge.HorizontalAlignment = HorizontalAlignment.Left;
        formatBadge.VerticalAlignment = VerticalAlignment.Bottom;
        heading = Badge(group);
        heading.Margin = new(4, 6, 0, 3);
        heading.HorizontalAlignment = HorizontalAlignment.Left;
        heading.VerticalAlignment = VerticalAlignment.Top;
        notes.Margin = new(0, 0, 4, 4);
        notes.HorizontalAlignment = HorizontalAlignment.Right;
        notes.VerticalAlignment = VerticalAlignment.Bottom;
        notes.IsHitTestVisible = false;
        open = Button("查看照片", () =>
        {
            if (!consumed && cell is { } value) owner.ActivatePhoto(value.Entry);
            consumed = false;
        });
        open.Padding = new(0);
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.VerticalAlignment = VerticalAlignment.Stretch;
        open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        open.VerticalContentAlignment = VerticalAlignment.Stretch;
        check = Button("勾选照片", () =>
        {
            if (cell is { } value) _ = owner.RunAsync(() => owner.ToggleSelectionAsync(value.Entry));
        });
        check.Width = check.Height = 44;
        check.Padding = new(0);
        check.HorizontalAlignment = HorizontalAlignment.Right;
        check.VerticalAlignment = VerticalAlignment.Top;
        check.AddHandler(PointerPressedEvent, StartSweep, RoutingStrategies.Tunnel);
        check.AddHandler(PointerMovedEvent, MoveSweep, RoutingStrategies.Tunnel);
        check.AddHandler(PointerReleasedEvent, FinishSweep, RoutingStrategies.Tunnel);
        check.PointerCaptureLost += (_, e) => { if (sweepPointer == e.Pointer) ResetSweep(); };
        Child = surface;
        hold.Tick += (_, _) =>
        {
            hold.Stop();
            if (pointer is null || cell is not { } value) return;
            consumed = true;
            owner.LongPress(value.Entry);
        };
        open.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(open).Properties.IsLeftButtonPressed) return;
            pressed = e.GetPosition(open);
            pointer = e.Pointer;
            consumed = false;
            hold.Start();
        }, RoutingStrategies.Tunnel);
        open.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (pointer != e.Pointer) return;
            var delta = e.GetPosition(open) - pressed;
            if (((Vector)delta).Length > 8) { consumed = true; StopHold(); }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        open.AddHandler(PointerReleasedEvent, (_, _) => StopHold(), RoutingStrategies.Tunnel, handledEventsToo: true);
        open.PointerCaptureLost += (_, _) => StopHold();
    }

    private static Border Badge(Control body) => new()
    {
        Child = body, Background = PhotoScrim, CornerRadius = new(8), Padding = new(4, 1), IsHitTestVisible = false
    };

    private void StopHold() { hold.Stop(); pointer = null; }

    private void StartSweep(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Touch || owner.SelectedCount == 0 || list || sweepPointer is not null) return;
        sweepPointer = e.Pointer;
        sweepStart = lastSweepPoint = e.GetPosition(owner);
        sweepPointer.Capture(check);
        e.PreventGestureRecognition();
        e.Handled = true;
    }

    private void MoveSweep(object? sender, PointerEventArgs e)
    {
        if (sweepPointer != e.Pointer) return;
        var point = e.GetPosition(owner);
        if (swept is null && ((Vector)(point - sweepStart)).Length < 10) return;
        if (swept is null)
        {
            swept = [];
            AddSweepTile(this);
        }
        // Sample the segment so a fast drag still visits the intervening cells.
        var delta = (Vector)(point - lastSweepPoint);
        var count = Math.Max(1, (int)Math.Ceiling(delta.Length / 12));
        for (var i = 1; i <= count; i++)
            if (owner.FindSweepTile(lastSweepPoint + delta * (i / (double)count)) is { } tile) AddSweepTile(tile);
        lastSweepPoint = point;
        e.Handled = true;
    }

    private void AddSweepTile(MobileGalleryTile tile)
    {
        if (swept is not { } entries || tile.cell is not { Entry: var photo } || owner.SelectionIndex(photo) > 0 ||
            entries.Any(item => item.Photo.EntryId == photo.EntryId)) return;
        entries.Add((tile, photo));
        tile.check.Content = CheckMark(owner.SelectedCount + entries.Count);
    }

    private void FinishSweep(object? sender, PointerReleasedEventArgs e)
    {
        if (sweepPointer != e.Pointer) return;
        MoveSweep(sender, e);
        var entries = swept?.Select(item => item.Photo).ToArray();
        var tap = entries is null && cell is { } current && new Rect(check.Bounds.Size).Contains(e.GetPosition(check))
            ? current.Entry : null;
        ResetSweep();
        if (entries is { Length: > 0 }) _ = owner.RunAsync(() => owner.AddSweptPhotosAsync(entries));
        else if (tap is not null) _ = owner.RunAsync(() => owner.ToggleSelectionAsync(tap));
        e.Handled = true;
    }

    private void ResetSweep()
    {
        var contact = sweepPointer;
        sweepPointer = null;
        if (contact?.Captured == check) contact.Capture(null);
        if (swept is null) return;
        foreach (var item in swept) item.Tile.RefreshNotes();
        swept = null;
    }

    public void Prepare(MobileGalleryShell.GalleryCell value, bool asList)
    {
        if (cell == value && list == asList) { RefreshNotes(); return; }
        Clear();
        cell = value;
        list = asList;
        AutomationProperties.SetName(open, "查看 " + value.Entry.DisplayName);
        name.Text = value.Entry.DisplayName;
        var file = value.Entry;
        details.Text = $"{MobilePhotoExtensions.GetFormatBadge(file.DisplayName)} · {new PhotoFileFacts(Bytes: file.FileSize).SizeText ?? "—"}";
        var label = MobilePhotoExtensions.GetFormatBadge(file.DisplayName);
        format.Text = label;
        formatBadge.IsVisible = MobilePhotoExtensions.IsRawExtension(file.Extension) || label is "TIFF" or "HEIC";
        group.Text = value.GroupHeading;
        heading.IsVisible = !string.IsNullOrEmpty(value.GroupHeading);
        BuildLayout();
        RefreshNotes();
        QueueThumbnail();
    }

    public void UpdateMode(bool asList)
    {
        if (cell is { } value) Prepare(value, asList);
    }

    private void BuildLayout()
    {
        surface.Children.Clear();
        open.Content = null;
        Grid.SetRow(open, 0); Grid.SetRow(check, 0);
        if (!list)
        {
            Height = double.NaN;
            thumbnail.Width = thumbnail.Height = double.NaN;
            surface.RowDefinitions = new();
            open.Content = thumbnail;
            surface.Children.Add(open);
            surface.Children.Add(heading);
            surface.Children.Add(formatBadge);
            surface.Children.Add(notes);
            surface.Children.Add(check);
            return;
        }

        Height = heading.IsVisible ? 98 : 76;
        thumbnail.Width = thumbnail.Height = 64;
        surface.RowDefinitions = new(heading.IsVisible ? "22,*" : "0,*");
        var picture = new Grid { Children = { thumbnail, formatBadge } };
        var info = Column(4, name, details, notes);
        notes.HorizontalAlignment = HorizontalAlignment.Left;
        info.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid { ColumnDefinitions = new("64,*,44"), ColumnSpacing = 9, Margin = new(6, 0, 0, 0), Children = { picture } };
        Grid.SetColumn(info, 1); row.Children.Add(info);
        open.Content = row;
        Grid.SetRow(open, 1); Grid.SetRow(check, 1);
        surface.Children.Add(open);
        surface.Children.Add(heading);
        surface.Children.Add(check);
    }

    public void RefreshNotes()
    {
        if (cell is not { } value) return;
        var entry = value.Entry;
        var index = owner.SelectionIndex(entry);
        check.Content = CheckMark(index);
        AutomationProperties.SetName(check, (index > 0 ? "取消勾选 " : "勾选 ") + entry.DisplayName);
        notes.Children.Clear();
        notes.HorizontalAlignment = list ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        var note = owner.GetNote(entry);
        if (note.Favorite) notes.Children.Add(Badge(Icon("heart", 12, StudioTheme.Danger)));
        if (note.Rating > 0) notes.Children.Add(Badge(Row(2, Icon("star", 10, Brushes.White), Text(note.Rating.ToString(), 10, true, Brushes.White))));
        if (!string.IsNullOrEmpty(note.ColorRecipeJson))
        {
            var dot = new Border { Width = 6, Height = 6, CornerRadius = new(3), Background = StudioTheme.Accent };
            AutomationProperties.SetName(dot, "已调色");
            notes.Children.Add(Badge(dot));
        }
    }

    private void QueueThumbnail()
    {
        if (cell is not { } current) return;
        var source = new CancellationTokenSource();
        var token = source.Token;
        loading = source;
        _ = owner.RunAsync(async () =>
        {
            try
            {
                // Preparation happens during measure. Defer until the repeater has sized the new tile.
                await Task.Yield();
                if (token.IsCancellationRequested) return;
                var decoded = await owner.LoadThumbnailAsync(current.Entry, list, token);
                if (token.IsCancellationRequested || cell != current) { decoded?.Dispose(); return; }
                lease = decoded;
                photo.Source = decoded?.Bitmap;
            }
            finally
            {
                if (ReferenceEquals(loading, source)) loading = null;
                source.Dispose();
            }
        });
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (loading is null && lease is null) QueueThumbnail();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ReleaseThumbnail();
        base.OnDetachedFromVisualTree(e);
    }

    private void ReleaseThumbnail()
    {
        loading?.Cancel(); loading = null;
        photo.Source = null;
        lease?.Dispose(); lease = null;
        StopHold();
        ResetSweep();
        consumed = false;
    }

    public void Clear()
    {
        cell = null;
        ReleaseThumbnail();
        if (formatBadge.Parent is Grid parent && !ReferenceEquals(parent, surface)) parent.Children.Remove(formatBadge);
        if (thumbnail.Parent is Grid container) container.Children.Remove(thumbnail);
        if (name.Parent is StackPanel panel) panel.Children.Clear();
    }
}
