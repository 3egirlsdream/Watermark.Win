using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

internal static class MobileDesignerFields
{
    public static MobileNumericField Create(NativeNumericRequest request, IWMHapticFeedback? haptic, IWMSystemBackDispatcher? back)
    {
        var field = new MobileNumericField(haptic, back) { Label = request.Label, Minimum = request.Minimum,
            Maximum = request.Maximum, Step = request.Step, Value = request.Value, Unit = request.Unit, ShowLabel = request.ShowLabel,
            MinHeight = request.ShowLabel ? 46 : 40 };
        field.ValueChanged += request.Changed;
        field.InteractionStarted += request.Begin;
        field.InteractionEnded += request.End;
        return field;
    }
}
