using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

internal sealed class MobileGalleryTile : Border
{
    private static readonly IBrush UnselectedBrowseRing = StudioTheme.Brush("#24000000");
    private static readonly IBrush UnselectedSelectRing = StudioTheme.Brush("#58000000");
    private static readonly IBrush UnselectedBrowseStroke = StudioTheme.Brush("#8CFFFFFF");
    private static readonly IBrush UnselectedSelectStroke = StudioTheme.Brush("#E6FFFFFF");

    private readonly MobileGalleryShell owner;
    private readonly Grid surface = new();
    private readonly Image photo = new() { Stretch = Stretch.UniformToFill };
    private readonly Border thumbnail;
    private readonly ScaleTransform thumbnailScale = new(1, 1);
    private readonly Button open;
    private readonly Button check;
    private readonly Border checkCircle;
    private readonly TextBlock checkNumber;
    private readonly Border selectionOutline = new()
    {
        CornerRadius = new(8), BorderThickness = new(2), BorderBrush = AppleBlue,
        Background = SelectionOverlay, IsHitTestVisible = false, Opacity = 0, IsVisible = false
    };
    private readonly TextBlock name = Text("", 14, true);
    private readonly TextBlock details = MutedText("", 12);
    private readonly TextBlock format = Text("", 10, true, Brushes.White);
    private readonly Border formatBadge;
    private readonly StackPanel notes = Row(4);
    private readonly Border favoriteBadge;
    private readonly Border ratingBadge;
    private readonly TextBlock ratingText;
    private readonly Border colorBadge;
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
    private bool? builtListMode;
    private bool builtHeadingVisible;
    private bool consumed, list, wasSelected;

    public MobileGalleryTile(MobileGalleryShell owner)
    {
        this.owner = owner;
        CornerRadius = new(4);
        ClipToBounds = true;
        Surface(this, "SurfaceMutedBrush");
        RenderOptions.SetBitmapInterpolationMode(photo, BitmapInterpolationMode.MediumQuality);
        thumbnail = new Border
        {
            CornerRadius = new(4), ClipToBounds = true, IsHitTestVisible = false,
            RenderTransformOrigin = RelativePoint.Center,
            RenderTransform = thumbnailScale
        };
        var eye = Icon("image", 22);
        eye.Opacity = 0.22;
        thumbnail.Child = new Grid { Children = { eye, photo } };
        formatBadge = Badge(format);
        formatBadge.Margin = new(5);
        formatBadge.HorizontalAlignment = HorizontalAlignment.Left;
        formatBadge.VerticalAlignment = VerticalAlignment.Bottom;
        heading = Badge(group);
        heading.Margin = new(5, 5, 0, 4);
        heading.HorizontalAlignment = HorizontalAlignment.Left;
        heading.VerticalAlignment = VerticalAlignment.Top;

        favoriteBadge = Badge(Icon("heart", 11, AppleRed));
        favoriteBadge.IsVisible = false;
        ratingText = Text("", 9.5, true, Brushes.White);
        ratingBadge = Badge(Row(2.5, Icon("star", 9.5, AppleOrange), ratingText));
        ratingBadge.IsVisible = false;
        var colorDot = new Border { Width = 6, Height = 6, CornerRadius = new(3), Background = AppleBlue };
        AutomationProperties.SetName(colorDot, "已调色");
        colorBadge = Badge(colorDot);
        colorBadge.IsVisible = false;
        notes.Children.AddRange([favoriteBadge, ratingBadge, colorBadge]);
        notes.Margin = new(0, 0, 5, 5);
        notes.HorizontalAlignment = HorizontalAlignment.Right;
        notes.VerticalAlignment = VerticalAlignment.Bottom;
        notes.IsHitTestVisible = false;

        checkNumber = Text("", 11, true, Brushes.White);
        checkNumber.HorizontalAlignment = HorizontalAlignment.Center;
        checkNumber.IsVisible = false;
        checkCircle = new Border
        {
            Width = 20, Height = 20, CornerRadius = new(10),
            BorderThickness = new(1.35), BorderBrush = UnselectedBrowseStroke,
            Background = UnselectedBrowseRing, Child = checkNumber,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new(0, 6, 6, 0)
        };

        open = Button("查看照片", () =>
        {
            if (!consumed && cell is { } value) owner.ActivatePhoto(value.Entry);
            consumed = false;
        }, tactile: false);
        open.Padding = new(0);
        open.CornerRadius = new(0);
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.VerticalAlignment = VerticalAlignment.Stretch;
        open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        open.VerticalContentAlignment = VerticalAlignment.Stretch;
        check = Button("勾选照片", () =>
        {
            if (cell is { } value) _ = owner.RunAsync(() => owner.ToggleSelectionAsync(value.Entry));
        }, tactile: false);
        check.Content = checkCircle;
        check.Width = check.Height = 44;
        check.Padding = new(0);
        check.HorizontalAlignment = HorizontalAlignment.Right;
        check.VerticalAlignment = VerticalAlignment.Top;
        check.AddHandler(PointerPressedEvent, StartSweep, RoutingStrategies.Tunnel);
        check.AddHandler(PointerMovedEvent, MoveSweep, RoutingStrategies.Tunnel);
        check.AddHandler(PointerReleasedEvent, FinishSweep, RoutingStrategies.Tunnel);
        check.PointerCaptureLost += (_, e) => { if (sweepPointer == e.Pointer) ResetSweep(); };
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        details.TextTrimming = TextTrimming.CharacterEllipsis;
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
        Child = body, Background = PhotoGlass, CornerRadius = new(999), Padding = new(6, 2), IsHitTestVisible = false
    };

    private void UpdateCheckCircle(int index, bool selecting)
    {
        var selected = index > 0;
        var size = selected ? 23 : selecting ? 22 : 19;
        checkCircle.Width = checkCircle.Height = size;
        checkCircle.CornerRadius = new(size / 2.0);
        checkCircle.BorderThickness = new(selected ? 1.75 : selecting ? 1.5 : 1.25);
        checkCircle.BorderBrush = selected ? Brushes.White : (selecting ? UnselectedSelectStroke : UnselectedBrowseStroke);
        checkCircle.Background = selected ? AppleBlue : (selecting ? UnselectedSelectRing : UnselectedBrowseRing);
        checkCircle.BoxShadow = selected ? BoxShadows.Parse("0 2 6 0 #3D000000") : default;
        check.HorizontalContentAlignment = list ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        check.VerticalContentAlignment = list ? VerticalAlignment.Center : VerticalAlignment.Top;
        checkCircle.HorizontalAlignment = list ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        checkCircle.VerticalAlignment = list ? VerticalAlignment.Center : VerticalAlignment.Top;
        checkCircle.Margin = list ? default : new Thickness(0, 6, 6, 0);
        checkNumber.IsVisible = selected;
        if (selected) checkNumber.Text = index.ToString();
    }

    private void ApplySelectionVisual(bool selected, bool animate)
    {
        var scale = !list && selected ? 0.925 : 1.0;
        if (animate && !MobileMotion.ReducedMotion)
        {
            thumbnailScale.Transitions = MobileMotion.ScaleTransitions(MobileMotion.Fast);
            selectionOutline.Transitions = MobileMotion.OpacityTransitions(MobileMotion.Fast);
        }
        else
        {
            thumbnailScale.Transitions = null;
            selectionOutline.Transitions = null;
        }
        thumbnailScale.ScaleX = scale;
        thumbnailScale.ScaleY = scale;
        if (!list) thumbnail.CornerRadius = new(selected ? 8 : 4);
        selectionOutline.IsVisible = selected;
        selectionOutline.Opacity = selected ? 1 : 0;
        wasSelected = selected;
    }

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
        tile.UpdateCheckCircle(owner.SelectedCount + entries.Count, selecting: true);
        tile.ApplySelectionVisual(selected: true, animate: true);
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
        foreach (var item in swept) item.Tile.RefreshNotes(animate: false);
        swept = null;
    }

    public void Prepare(MobileGalleryShell.GalleryCell value, bool asList)
    {
        if (cell == value && list == asList) { RefreshNotes(animate: true); return; }
        ReleaseThumbnail();
        cell = value;
        list = asList;
        AutomationProperties.SetName(open, "查看 " + value.Entry.DisplayName);
        var file = value.Entry;
        if (list)
        {
            name.Text = file.DisplayName;
            details.Text = $"{MobilePhotoExtensions.GetFormatBadge(file.DisplayName)} · {new PhotoFileFacts(Bytes: file.FileSize).SizeText ?? "—"}";
        }
        var label = MobilePhotoExtensions.GetFormatBadge(file.DisplayName);
        format.Text = label;
        formatBadge.IsVisible = MobilePhotoExtensions.IsRawExtension(file.Extension) || label is "TIFF" or "HEIC";
        group.Text = value.GroupHeading;
        heading.IsVisible = !string.IsNullOrEmpty(value.GroupHeading);
        if (builtListMode != list || (list && builtHeadingVisible != heading.IsVisible))
            BuildLayout();
        RefreshNotes(animate: false);
        QueueThumbnail();
    }

    public void UpdateMode(bool asList)
    {
        if (cell is { } value) Prepare(value, asList);
    }

    private void BuildLayout()
    {
        builtListMode = list;
        builtHeadingVisible = heading.IsVisible;
        if (formatBadge.Parent is Grid fbParent) fbParent.Children.Remove(formatBadge);
        if (thumbnail.Parent is Grid thumbParent) thumbParent.Children.Remove(thumbnail);
        if (name.Parent is StackPanel nameParent) nameParent.Children.Clear();
        surface.Children.Clear();
        open.Content = null;
        Grid.SetRow(open, 0); Grid.SetRow(check, 0); Grid.SetRow(selectionOutline, 0);
        if (!list)
        {
            CornerRadius = new(4);
            BorderThickness = new(0);
            Surface(this, "SurfaceMutedBrush");
            Height = double.NaN;
            thumbnail.Width = thumbnail.Height = double.NaN;
            thumbnail.CornerRadius = new(wasSelected ? 8 : 4);
            selectionOutline.CornerRadius = new(8);
            check.VerticalAlignment = VerticalAlignment.Top;
            check.Margin = default;
            surface.RowDefinitions = new();
            open.Content = thumbnail;
            surface.Children.Add(open);
            surface.Children.Add(selectionOutline);
            surface.Children.Add(heading);
            surface.Children.Add(formatBadge);
            surface.Children.Add(notes);
            surface.Children.Add(check);
            return;
        }

        CornerRadius = new(14);
        BorderThickness = new(0);
        Surface(this, "SurfaceBrush");
        Height = heading.IsVisible ? 102 : 78;
        thumbnail.Width = thumbnail.Height = 60;
        thumbnail.CornerRadius = new(9);
        selectionOutline.CornerRadius = new(14);
        check.VerticalAlignment = VerticalAlignment.Center;
        check.Margin = new(0, 0, 6, 0);
        surface.RowDefinitions = new(heading.IsVisible ? "24,*" : "0,*");
        var picture = new Grid { Children = { thumbnail, formatBadge } };
        var info = Column(3, name, details, notes);
        notes.HorizontalAlignment = HorizontalAlignment.Left;
        info.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid { ColumnDefinitions = new("60,*,44"), ColumnSpacing = 12, Margin = new(10, 0, 4, 0), Children = { picture } };
        Grid.SetColumn(info, 1); row.Children.Add(info);
        open.Content = row;
        Grid.SetRow(open, 1); Grid.SetRow(check, 1); Grid.SetRow(selectionOutline, 1);
        surface.Children.Add(open);
        surface.Children.Add(selectionOutline);
        surface.Children.Add(heading);
        surface.Children.Add(check);
    }

    public void RefreshNotes(bool animate = true)
    {
        if (cell is not { } value) return;
        var entry = value.Entry;
        var index = owner.SelectionIndex(entry);
        var selected = index > 0;
        var selecting = owner.IsSelectionMode;
        UpdateCheckCircle(index, selecting);
        if (selected != wasSelected || !animate)
            ApplySelectionVisual(selected, animate && selected != wasSelected);
        AutomationProperties.SetName(check, (selected ? "取消勾选 " : "勾选 ") + entry.DisplayName);
        notes.HorizontalAlignment = list ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        var note = owner.GetNote(entry);
        favoriteBadge.IsVisible = note.Favorite;
        ratingBadge.IsVisible = note.Rating > 0;
        if (note.Rating > 0) ratingText.Text = note.Rating.ToString();
        colorBadge.IsVisible = !string.IsNullOrEmpty(note.ColorRecipeJson);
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
                var task = owner.LoadThumbnailAsync(current.Entry, list, token);
                var instant = task.IsCompletedSuccessfully;
                var decoded = await task;
                if (token.IsCancellationRequested || cell != current) { decoded?.Dispose(); return; }
                lease = decoded;
                if (instant || MobileMotion.ReducedMotion)
                {
                    photo.Transitions = null;
                    photo.Opacity = 1;
                    photo.Source = decoded?.Bitmap;
                }
                else
                {
                    photo.Transitions = null;
                    photo.Opacity = 0;
                    photo.Source = decoded?.Bitmap;
                    MobileMotion.FadeTo(photo, 1, MobileMotion.Fast);
                }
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
        photo.Transitions = null;
        photo.Opacity = 1;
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
        ApplySelectionVisual(selected: false, animate: false);
    }
}
