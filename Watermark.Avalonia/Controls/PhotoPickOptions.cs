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

    public static Control Icon(PhotoPick pick)
    {
        var icon = new PhosphorIcon(pick == PhotoPick.Accepted ? "flag-checkered" : "flag") { Width = 15, Height = 15 };
        if (pick != PhotoPick.Rejected) return icon;
        var slash = new Line { StartPoint = new Point(1, 1), EndPoint = new Point(14, 14), StrokeThickness = 1.25 };
        slash[!Shape.StrokeProperty] = icon[!TextElement.ForegroundProperty];
        return new Grid { Width = 15, Height = 15, Children = { icon, slash } };
    }
}
