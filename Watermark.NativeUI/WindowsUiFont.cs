using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>The embedded UI font identity, available before the platform dispatcher starts.</summary>
public static class WindowsUiFont
{
    public const string Name = "fonts:Watermark.WindowsUi#MiSans";
    public static readonly FontFamily Family = new(Name);
}
