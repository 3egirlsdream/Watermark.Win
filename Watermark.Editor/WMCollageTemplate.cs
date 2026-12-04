using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public static class WMCollageTemplate
{
    public const int DefaultExportLongEdge = 2560;

    public static WMCanvas Create() => new()
    {
        Name = "未命名拼图",
        LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
        CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1600 },
        PosterManifest = new WMPosterTemplateManifest { Kind = WMTemplateKind.Collage },
        ImageProperties = new WMImage { Show = false },
        BackgroundColor = "#FFFFFFFF"
    };

    public static string AspectLabel(WMCanvasSizing sizing)
    {
        var width = Math.Max(1, sizing.ReferenceWidth);
        var height = Math.Max(1, sizing.ReferenceHeight);
        var divisor = GreatestCommonDivisor(width, height);
        return $"{width / divisor}:{height / divisor}";
    }

    public static void SetAspect(WMCanvasSizing sizing, WMAspectRatio ratio)
    {
        // Preserve ratios such as 2.35:1 exactly on the integer design grid.
        var edge = 1600;
        if (Math.Max(ratio.Width, ratio.Height) < int.MaxValue / 1000)
        {
            var w = (int)Math.Round(ratio.Width * 1000);
            var h = (int)Math.Round(ratio.Height * 1000);
            if (w > 0 && h > 0)
            {
                var units = Math.Max(w, h) / GreatestCommonDivisor(w, h);
                if (units <= edge) edge -= edge % units;
            }
        }
        sizing.SetRatio(ratio.Width, ratio.Height, edge);
    }

    private static int GreatestCommonDivisor(int a, int b)
    {
        while (b > 0) (a, b) = (b, a % b);
        return a;
    }

    public static bool IsFrame(WMCanvas canvas, IWMControl node) =>
        canvas.PosterManifest.Kind == WMTemplateKind.Collage && WMPosterAssetSlots.Find(canvas, node)?.IsCollageFrame == true;

    public static IReadOnlyList<WMContainer> Frames(WMCanvas canvas)
    {
        if (canvas.PosterManifest.Kind != WMTemplateKind.Collage) return [];
        var owners = canvas.RootContainers.Where(n => !string.IsNullOrWhiteSpace(n.PosterMetadata?.AssetSlotId))
            .ToLookup(n => n.PosterMetadata!.AssetSlotId, StringComparer.Ordinal);
        return canvas.PosterManifest.AssetSlots.Where(slot => slot.IsCollageFrame)
            .SelectMany(slot => owners[slot.Id]).ToArray();
    }

    public static WMContainer AddFrame(WMCanvas canvas, int? insertionIndex = null)
    {
        if (canvas.PosterManifest.Kind != WMTemplateKind.Collage) throw new InvalidOperationException("请在拼图模板中添加图片占位。");
        var index = Frames(canvas).Count;
        var rootIndex = insertionIndex ?? (canvas.Children.FindLastIndex(node => IsFrame(canvas, node)) + 1);
        var frame = (WMContainer)WMControlTree.Add(canvas, typeof(WMContainer), null, rootIndex);
        frame.Name = $"照片框 {index + 1}";
        frame.Style.Left = WMStyleLength.Percent(5 + index % 2 * 46);
        frame.Style.Top = WMStyleLength.Percent(5 + index / 2 % 2 * 46);
        frame.Style.Width = WMStyleLength.Percent(44);
        frame.Style.Height = WMStyleLength.Percent(44);
        frame.Style.ZIndex = int.MinValue;
        frame.BackgroundColor = null;
        frame.ContainerProperties.Show = true;
        WMPosterAssetSlots.Ensure(canvas, frame, frame.Name).IsCollageFrame = true;
        SynchronizeFrameOrder(canvas);
        return frame;
    }

    internal static void SynchronizeFrameOrder(WMCanvas canvas)
    {
        // Watermark assets may share this manifest. Only replace positions belonging to root photo frames.
        var slots = canvas.PosterManifest.AssetSlots;
        var ordered = canvas.RootContainers.Select(frame => WMPosterAssetSlots.Find(canvas, frame))
            .OfType<WMPosterAssetSlot>().Where(slot => slot.IsCollageFrame).ToArray();
        var owners = ordered.ToHashSet();
        if (owners.Count != ordered.Length) return;
        var next = 0;
        for (var i = 0; i < slots.Count; i++)
            if (owners.Contains(slots[i])) slots[i] = ordered[next++];
    }

    public static void Assign(WMCanvas canvas, WMContainer frame, string? path)
    {
        var slot = WMPosterAssetSlots.Find(canvas, frame)!;
        frame.Path = path ?? "";
        frame.ContainerProperties.Show = true;
        slot.DefaultAssetId = string.IsNullOrEmpty(path) ? null : $"template:{frame.ID}";
        canvas.Exif.Remove(frame.ID);
        if (!string.IsNullOrEmpty(path)) canvas.Exif[frame.ID] = ExifHelper.ReadImage(path);
    }

    public static IReadOnlyList<string> MovePhoto(WMCanvas canvas, string sourceId, string targetId)
    {
        var frames = canvas.RootContainers.Where(frame => IsFrame(canvas, frame)).ToList();
        var from = frames.FindIndex(f => f.ID == sourceId);
        var to = frames.FindIndex(f => f.ID == targetId);
        if (from < 0 || to < 0 || from == to || string.IsNullOrEmpty(frames[from].Path)) return [];
        var first = Math.Min(from, to);
        var affected = frames.GetRange(first, Math.Abs(from - to) + 1);
        if (affected.Any(f => f.IsLocked)) return [];
        var photos = affected.Select(f => (f.Path, Metadata: canvas.Exif.GetValueOrDefault(f.ID))).ToList();
        var moving = photos[from - first];
        photos.RemoveAt(from - first);
        photos.Insert(to - first, moving);
        for (var i = 0; i < affected.Count; i++)
        {
            var frame = affected[i];
            var photo = photos[i];
            frame.Path = photo.Path ?? "";
            WMPosterAssetSlots.Find(canvas, frame)!.DefaultAssetId = string.IsNullOrEmpty(photo.Path) ? null : $"template:{frame.ID}";
            if (photo.Metadata is null) canvas.Exif.Remove(frame.ID);
            else canvas.Exif[frame.ID] = photo.Metadata;
        }
        return affected.Select(f => f.ID).ToArray();
    }

    public static void ClearTemplatePhotos(WMCanvas canvas)
    {
        foreach (var frame in Frames(canvas))
        {
            frame.Path = "";
            WMPosterAssetSlots.Find(canvas, frame)!.DefaultAssetId = null;
            canvas.Exif.Remove(frame.ID);
        }
    }
}
