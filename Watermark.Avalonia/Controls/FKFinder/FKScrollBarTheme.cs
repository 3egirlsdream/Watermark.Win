using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Watermark.Avalonia.Controls;

/// <summary>Migrated from FKFinder AppScrollBarTheme: preserves the slim Fluent scrollbar.</summary>
public sealed class FKScrollBarTheme : ControlTheme
{
    private static readonly FluentTheme Source = new();

    public FKScrollBarTheme()
    {
        TargetType = typeof(ScrollBar);
        if (Source.TryGetResource(typeof(ScrollBar), ThemeVariant.Default, out var theme) && theme is ControlTheme controlTheme)
            BasedOn = controlTheme;
    }
}
