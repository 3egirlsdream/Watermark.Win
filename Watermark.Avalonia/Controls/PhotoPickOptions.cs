using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia;

namespace Watermark.Avalonia.Controls;

public static class PhotoPickOptions
{
    public static readonly (PhotoPick Value, string Label)[] Choices =
        [(PhotoPick.Accepted, "已选"), (PhotoPick.Rejected, "已排除"), (PhotoPick.None, "待筛选")];

    public static string Label(PhotoPick pick) => Choices.FirstOrDefault(option => option.Value == pick).Label ?? "待筛选";

    public static Control Icon(PhotoPick pick, double size = 15)
    {
        var icon = new PhosphorIcon(pick == PhotoPick.Accepted ? "flag-checkered" : "flag") { Width = size, Height = size };
        if (pick != PhotoPick.Rejected) return icon;
        var inset = Math.Max(1, size * 0.08);
        var slash = new Line { StartPoint = new Point(inset, inset), EndPoint = new Point(size - inset, size - inset), StrokeThickness = size <= 13 ? 1.15 : 1.25 };
        slash[!Shape.StrokeProperty] = icon[!TextElement.ForegroundProperty];
        return new Grid { Width = size, Height = size, Children = { icon, slash } };
    }
}
