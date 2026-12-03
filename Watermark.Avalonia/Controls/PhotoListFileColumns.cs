using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>The metadata cells of a virtualized photo list row.</summary>
internal sealed class PhotoListFileColumns : Grid
{
    private readonly TextBlock modified;
    private readonly TextBlock type;
    private readonly TextBlock size;

    public PhotoListFileColumns()
    {
        ColumnDefinitions = new("0,0,0");
        AutomationProperties.SetAutomationId(this, "desktop-media-file-metadata");
        modified = AddCell(0);
        size = AddCell(1);
        type = AddCell(2);

        TextBlock AddCell(int column)
        {
            var text = new TextBlock
            {
                FontSize = 12, Foreground = StudioTheme.InkSecondary,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            SetColumn(text, column);
            Children.Add(text);
            return text;
        }
    }

    public void SetWidths(PhotoListWidths widths)
    {
        ColumnDefinitions[0].Width = new GridLength(widths.Modified);
        ColumnDefinitions[1].Width = new GridLength(widths.Size);
        ColumnDefinitions[2].Width = new GridLength(widths.Type);
        modified.IsVisible = widths.Modified > 0;
        size.IsVisible = widths.Size > 0;
        type.IsVisible = widths.Type > 0;
        IsVisible = widths.Modified + widths.Size + widths.Type > 0;
    }

    public void Present(DesktopAssetRow row)
    {
        modified.Text = row.Facts?.Modified is > 0 and var ticks && ticks <= DateTime.MaxValue.Ticks
            ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy/MM/dd HH:mm") : "—";
        type.Text = row.FileType is { Length: > 0 } extension ? extension : "—";
        size.Text = row.Facts?.SizeText ?? "—";
    }
}
