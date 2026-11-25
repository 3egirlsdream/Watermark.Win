using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Watermark.Avalonia.Controls;

/// <summary>Read-only EXIF snapshot with the desktop WebView table's dense rows and automatic columns.</summary>
public sealed class DesktopPhotoExifTable : ScrollViewer
{
    private const string FieldHeading = "EXIF信息摘要";
    private const string ValueHeading = "值";
    private const double CellPadding = 16;
    private static readonly FontFamily Families = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    private static readonly IBrush SecondaryInk = new SolidColorBrush(Color.Parse("#99000000"));
    private static readonly IBrush DividerInk = new SolidColorBrush(Color.Parse("#1F000000"));
    private static readonly Regex CollapsibleWhitespace = new("[\u0009\u000A\u000C\u000D ]+", RegexOptions.Compiled);
    private static readonly Regex IdentifierHyphen = new(@"(?<=[\p{L}\p{N}])-(?=[0-9])", RegexOptions.Compiled);
    private readonly TableViewport surface;

    protected override Type StyleKeyOverride => typeof(ScrollViewer);
    public double SurfaceHeight { set => surface.MinHeight = value; }

    public DesktopPhotoExifTable(IReadOnlyDictionary<string, string> snapshot)
    {
        Classes.Add("desktop-exif-scroll");
        AllowAutoHide = false;
        Focusable = true;
        Padding = default;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        AutomationProperties.SetAutomationId(this, "desktop-photo-exif-scroll");

        var values = snapshot.OrderBy(pair => pair.Key, StringComparer.CurrentCulture).ToArray();
        var normal = NativeCssSystemFonts.Resolve(Families, FontWeight.Normal);
        var bold = NativeCssSystemFonts.Resolve(Families, FontWeight.Bold);
        var fields = new Column(Measure(FieldHeading, bold, FontWeight.Bold, 12));
        var details = new Column(Measure(ValueHeading, bold, FontWeight.Bold, 12));
        var rows = new StackPanel();
        AutomationProperties.SetAutomationId(rows, "desktop-photo-exif-table");
        rows.Children.Add(Row(Text(FieldHeading, bold, 12, 18, FontWeight.Bold, SecondaryInk),
            Text(ValueHeading, bold, 12, 18, FontWeight.Bold, SecondaryInk), null, true));

        for (var index = 0; index < values.Length; index++)
        {
            var (key, value) = values[index];
            fields.Include(Measure(key, normal, FontWeight.Normal, 14));
            details.Include(Measure(value ?? "", normal, FontWeight.Normal, 14));
            var valueBox = new ExifValueBox
            {
                Text = value, IsReadOnly = true, AcceptsReturn = true,
                FontFamily = normal, FontSize = 14, LineHeight = 21, Foreground = Brushes.Black,
                Padding = default, BorderThickness = default, Background = Brushes.Transparent,
                MinWidth = 0, MinHeight = 0, VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                TextWrapping = TextWrapping.WrapWithOverflow, Classes = { "desktop-exif-value" }
            };
            SetHorizontalScrollBarVisibility(valueBox, ScrollBarVisibility.Disabled);
            SetVerticalScrollBarVisibility(valueBox, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(valueBox, key);
            rows.Children.Add(Row(Text(CollapseWhitespace(key), normal, 14, 21, FontWeight.Normal, Brushes.Black),
                valueBox, index, index + 1 < values.Length));
        }
        if (values.Length == 0)
        {
            var empty = Text("这张照片没有可用的 EXIF 信息", normal, 14, 21, FontWeight.Normal, SecondaryInk);
            empty.Margin = new Thickness(CellPadding, 8);
            rows.Children.Add(empty);
        }
        surface = new TableViewport(rows, fields, details) { VerticalAlignment = VerticalAlignment.Top };
        Content = surface;
    }

    private static Border Row(Control key, Control value, int? index, bool hasDivider)
    {
        var keyCell = new Border { Padding = new Thickness(CellPadding, 0), Child = key };
        var valueCell = new Border { Padding = new Thickness(CellPadding, 0), Child = value };
        var grid = new Grid { ColumnDefinitions = new("Auto,*"), Children = { keyCell, valueCell } };
        Grid.SetColumn(valueCell, 1);
        var row = new Border
        {
            MinHeight = 32, Child = grid, BorderThickness = new Thickness(0, 0, 0, hasDivider ? 1 : 0),
            BorderBrush = DividerInk
        };
        if (index is not null) row.Classes.Add("desktop-exif-row");
        var id = index is null ? "header" : $"row-{index}";
        AutomationProperties.SetAutomationId(row, $"desktop-photo-exif-{id}");
        AutomationProperties.SetAutomationId(keyCell, $"desktop-photo-exif-{id}-field");
        AutomationProperties.SetAutomationId(valueCell, $"desktop-photo-exif-{id}-value");
        return row;
    }

    private static TextBlock Text(string value, FontFamily font, double size, double line, FontWeight weight, IBrush ink) =>
        new NativeCssTextBlock
        {
            Text = value, FontFamily = font, FontSize = size, LineHeight = line, FontWeight = weight, Foreground = ink,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.WrapWithOverflow
        };

    private static (double Min, double Max) Measure(string value, FontFamily font, FontWeight weight, double size)
    {
        var text = CollapseWhitespace(value);
        var typeface = new Typeface(font, weight: weight);
        using var longestLine = new TextLayout(text, typeface, size, Brushes.Black);
        // Chromium permits a break before an identifier's numeric suffix after a hyphen.
        // Avalonia's default Unicode wrapping keeps that suffix with the preceding word.
        var opportunities = IdentifierHyphen.Replace(text, "-\u200B");
        using var longestSegment = new TextLayout(opportunities, typeface, size, Brushes.Black,
            textWrapping: TextWrapping.WrapWithOverflow, maxWidth: 1);
        return (2 * CellPadding + longestSegment.Width, 2 * CellPadding + longestLine.Width);
    }

    private static string CollapseWhitespace(string value) => CollapsibleWhitespace.Replace(value, " ").Trim(' ');

    private sealed class ExifValueBox : TextBox
    {
        private static readonly FuncValueConverter<string?, string> VisibleCopy = new(value =>
        {
            if (string.IsNullOrEmpty(value)) return "";
            // Keep UTF-16 offsets identical to the EXIF value so selection and copy
            // operate on the original bytes of whitespace while the cell wraps like HTML.
            return CollapsibleWhitespace.Replace(value, match =>
            {
                var interior = match.Index > 0 && match.Index + match.Length < value.Length;
                return interior ? " " + new string('\u2060', match.Length - 1) : new string('\u2060', match.Length);
            });
        });

        protected override Type StyleKeyOverride => typeof(TextBox);

        protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
        {
            base.OnApplyTemplate(e);
            if (e.NameScope.Find<TextPresenter>("PART_TextPresenter") is { } presenter)
                presenter.Bind(TextPresenter.TextProperty, new Binding(nameof(Text), BindingMode.OneWay)
                {
                    Source = this, Converter = VisibleCopy
                });
        }
    }

    private sealed class Column((double Min, double Max) heading)
    {
        public double Minimum { get; private set; } = heading.Min;
        public double Maximum { get; private set; } = heading.Max;

        public void Include((double Min, double Max) size)
        {
            Minimum = Math.Max(Minimum, size.Min);
            Maximum = Math.Max(Maximum, size.Max);
        }
    }

    private sealed class TableViewport : Decorator
    {
        private readonly StackPanel rows;
        private readonly Column fields;
        private readonly Column details;

        public TableViewport(StackPanel rows, Column fields, Column details)
        {
            this.rows = rows;
            this.fields = fields;
            this.details = details;
            AutomationProperties.SetAutomationId(this, "desktop-photo-exif-surface");
            Child = new ScrollViewer
            {
                Content = rows, Padding = default, VerticalAlignment = VerticalAlignment.Top, AllowAutoHide = false,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Classes = { "desktop-exif-scroll" }
            };
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var minimum = fields.Minimum + details.Minimum;
            var maximum = fields.Maximum + details.Maximum;
            var width = Math.Max(minimum, availableSize.Width);
            if (!double.IsFinite(width)) width = maximum;
            if (rows.Width != width)
            {
                // The WebView table expands proportionally from min-content to max-content,
                // then distributes the remaining space in proportion to each preferred column.
                var left = width >= maximum
                    ? width * fields.Maximum / maximum
                    : fields.Minimum + (width - minimum) * (fields.Maximum - fields.Minimum) / (maximum - minimum);
                rows.Width = width;
                foreach (var row in rows.Children.OfType<Border>())
                    ((Grid)row.Child!).ColumnDefinitions[0].Width = new GridLength(left);
            }
            return base.MeasureOverride(availableSize);
        }
    }
}
