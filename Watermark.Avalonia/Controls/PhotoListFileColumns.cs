using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>The trailing columns share their layout between the header and each visible file row.</summary>
internal sealed class PhotoListFileColumns : Grid
{
    private readonly TextBlock modified;
    private readonly TextBlock type;
    private readonly TextBlock size;

    public PhotoListFileColumns(bool header = false)
    {
        ColumnDefinitions = new("146,72,78");
        modified = AddCell("修改时间", 0);
        type = AddCell("文件类型", 1);
        size = AddCell("大小", 2);

        TextBlock AddCell(string title, int column)
        {
            var text = new TextBlock
            {
                Text = header ? title : null, FontSize = header ? 11 : 12,
                FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = header ? StudioTheme.InkMuted : StudioTheme.InkSecondary,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            SetColumn(text, column);
            Children.Add(text);
            return text;
        }
    }

    public void Present(DesktopAssetRow row)
    {
        modified.Text = row.Facts?.Modified is > 0 and var ticks
            ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy/MM/dd HH:mm") : "—";
        type.Text = row.FileType is { Length: > 0 } extension ? extension : "—";
        size.Text = row.Facts?.SizeText ?? "—";
    }
}
