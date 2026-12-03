using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Watermark.Avalonia.Controls;

public sealed record PhotoListColumnFilters(string FileName = "", ImmutableDictionary<PhotoListColumn, ImmutableHashSet<string>>? Columns = null)
{
    private const string Unknown = "未知";
    private const string NoExtension = "无后缀";
    private static readonly string[] Names = ["A–D", "E–H", "I–L", "M–P", "Q–T", "U–Z", "0–9", "中文", "其他"];
    private static readonly string[] Dates = ["未来", "今天", "昨天", "最近 7 天", "最近 30 天", "最近 3 个月", "今年更早", "更早", Unknown];
    private static readonly string[] Sizes = ["空文件", "小于 1 KB", "1 KB – 1 MB", "1 MB – 100 MB", "100 MB – 1 GB", "1 GB 及以上", Unknown];

    [JsonIgnore]
    public bool IsActive => !string.IsNullOrWhiteSpace(FileName) || Columns?.Count > 0;
    public bool IsFiltered(PhotoListColumn column) => Selection(column).Count > 0 ||
        (column == PhotoListColumn.Name && !string.IsNullOrWhiteSpace(FileName));

    public ImmutableHashSet<string> Selection(PhotoListColumn column) =>
        Columns?.GetValueOrDefault(column) ?? ImmutableHashSet<string>.Empty;

    public PhotoListColumnFilters Set(PhotoListColumn column, string key, bool selected)
    {
        var values = Selection(column);
        var next = selected ? values.Add(key) : values.Remove(key);
        if (values == next) return this;
        var columns = Columns ?? ImmutableDictionary<PhotoListColumn, ImmutableHashSet<string>>.Empty;
        return this with { Columns = next.IsEmpty ? columns.Remove(column) : columns.SetItem(column, next) };
    }

    public PhotoListColumnFilters Clear(PhotoListColumn column) =>
        this with { Columns = Columns?.Remove(column), FileName = column == PhotoListColumn.Name ? "" : FileName };

    public bool Matches(DesktopAssetRow row, DateTime today, PhotoListColumn? excluded = null)
    {
        if (!string.IsNullOrWhiteSpace(FileName) && !row.DisplayName.Contains(FileName.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;
        if (Columns is not null)
            foreach (var (column, keys) in Columns)
                if (column != excluded && !keys.Contains(Key(row, column, today))) return false;
        return true;
    }

    public (string Key, int Count)[] Options(IReadOnlyList<DesktopAssetRow> rows, PhotoFilter photoFilter, PhotoListColumn column)
    {
        var today = DateTime.Today;
        var options = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!photoFilter.Matches(row)) continue;
            var key = Key(row, column, today);
            options.TryAdd(key, 0);
            if (Matches(row, today, column)) options[key]++;
        }
        IEnumerable<string> keys = column switch
        {
            PhotoListColumn.Name => Names,
            PhotoListColumn.Modified => Dates,
            PhotoListColumn.Size => Sizes,
            _ => options.Keys.Union(Selection(column)).OrderBy(k => k != NoExtension).ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
        };
        return keys.Select(key => (key, options.GetValueOrDefault(key))).ToArray();
    }

    private static string Key(DesktopAssetRow row, PhotoListColumn column, DateTime today) => column switch
    {
        PhotoListColumn.Name => Names[NameRange(row.DisplayName)],
        PhotoListColumn.Modified => Dates[DateRange(row.Facts?.Modified, today)],
        PhotoListColumn.Size => Sizes[SizeRange(row.Facts?.Bytes)],
        _ => row.FileType is { Length: > 0 } type ? type : NoExtension
    };

    private static int NameRange(string name) => (name.Length == 0 ? '\0' : char.ToUpperInvariant(name[0])) switch
    {
        >= 'A' and <= 'D' => 0,
        >= 'E' and <= 'H' => 1,
        >= 'I' and <= 'L' => 2,
        >= 'M' and <= 'P' => 3,
        >= 'Q' and <= 'T' => 4,
        >= 'U' and <= 'Z' => 5,
        >= '0' and <= '9' => 6,
        >= '\u3400' and <= '\u9fff' => 7,
        _ => 8
    };

    private static int DateRange(long? ticks, DateTime today)
    {
        if (ticks is not { } validTicks || validTicks <= 0 || validTicks > DateTime.MaxValue.Ticks) return 8;
        var date = new DateTime(validTicks, DateTimeKind.Utc).ToLocalTime().Date;
        return (today - date).Days switch
        {
            < 0 => 0,
            0 => 1,
            1 => 2,
            < 7 => 3,
            < 30 => 4,
            _ when date >= today.AddMonths(-3) => 5,
            _ when date.Year == today.Year => 6,
            _ => 7
        };
    }

    private static int SizeRange(long? bytes) => bytes switch
    {
        null or < 0 => 6,
        0 => 0,
        < 1024 => 1,
        < 1024 * 1024 => 2,
        < 100 * 1024 * 1024 => 3,
        < 1024 * 1024 * 1024 => 4,
        _ => 5
    };
}
