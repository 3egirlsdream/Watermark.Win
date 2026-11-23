using Avalonia.Controls;

namespace Watermark.Avalonia.Controls;

/// <summary>Presentation hook; desktop ranges and mobile wheels share the inspector's transactions.</summary>
public interface INativeNumericPresentation : IDisposable
{
    Control View { get; }
    void SetValue(double value);
    void CloseEditor();
}

public sealed record NativeNumericRequest(string Label, double Value, double Minimum, double Maximum, double Step,
    Action<double> Changed, Action Begin, Action End, Action Cancel)
{
    public string Unit { get; init; } = "";
    public bool ShowLabel { get; init; } = true;
}
