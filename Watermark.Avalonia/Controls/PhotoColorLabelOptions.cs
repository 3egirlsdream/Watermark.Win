using Avalonia.Media;
using Avalonia.Media.Immutable;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public static class PhotoColorLabelOptions
{
    public static readonly (WMPhotoColorLabel Value, string Label, string Hex, string? Shortcut)[] Choices =
    [
        (WMPhotoColorLabel.Red, "红色", "#E5484D", "6"),
        (WMPhotoColorLabel.Yellow, "黄色", "#EAB308", "7"),
        (WMPhotoColorLabel.Green, "绿色", "#22A06B", "8"),
        (WMPhotoColorLabel.Blue, "蓝色", "#2563EB", "9"),
        (WMPhotoColorLabel.Purple, "紫色", "#9333EA", null)
    ];

    private static readonly IBrush RedBrush = ImmutableBrush("#E5484D");
    private static readonly IBrush YellowBrush = ImmutableBrush("#EAB308");
    private static readonly IBrush GreenBrush = ImmutableBrush("#22A06B");
    private static readonly IBrush BlueBrush = ImmutableBrush("#2563EB");
    private static readonly IBrush PurpleBrush = ImmutableBrush("#9333EA");
    private static readonly IBrush RedSoftBrush = ImmutableBrush("#22E5484D");
    private static readonly IBrush YellowSoftBrush = ImmutableBrush("#26EAB308");
    private static readonly IBrush GreenSoftBrush = ImmutableBrush("#2222A06B");
    private static readonly IBrush BlueSoftBrush = ImmutableBrush("#222563EB");
    private static readonly IBrush PurpleSoftBrush = ImmutableBrush("#229333EA");

    private static IBrush ImmutableBrush(string hex) => new ImmutableSolidColorBrush(global::Avalonia.Media.Color.Parse(hex));

    public static string Label(WMPhotoColorLabel label) => label switch
    {
        WMPhotoColorLabel.Red => "红色",
        WMPhotoColorLabel.Yellow => "黄色",
        WMPhotoColorLabel.Green => "绿色",
        WMPhotoColorLabel.Blue => "蓝色",
        WMPhotoColorLabel.Purple => "紫色",
        _ => "无颜色"
    };

    public static string? Shortcut(WMPhotoColorLabel label) => label switch
    {
        WMPhotoColorLabel.Red => "6",
        WMPhotoColorLabel.Yellow => "7",
        WMPhotoColorLabel.Green => "8",
        WMPhotoColorLabel.Blue => "9",
        _ => null
    };

    public static IBrush? Brush(WMPhotoColorLabel label) => label switch
    {
        WMPhotoColorLabel.Red => RedBrush,
        WMPhotoColorLabel.Yellow => YellowBrush,
        WMPhotoColorLabel.Green => GreenBrush,
        WMPhotoColorLabel.Blue => BlueBrush,
        WMPhotoColorLabel.Purple => PurpleBrush,
        _ => null
    };

    public static IBrush? SoftBrush(WMPhotoColorLabel label) => label switch
    {
        WMPhotoColorLabel.Red => RedSoftBrush,
        WMPhotoColorLabel.Yellow => YellowSoftBrush,
        WMPhotoColorLabel.Green => GreenSoftBrush,
        WMPhotoColorLabel.Blue => BlueSoftBrush,
        WMPhotoColorLabel.Purple => PurpleSoftBrush,
        _ => null
    };
}
