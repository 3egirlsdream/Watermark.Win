using Watermark.Razor.Workspace;

namespace InteractiveReference;

internal sealed class ReferenceCanvasProfile : IWMEditorInteractionProfileProvider
{
    public WMEditorInteractionProfile Current { get; } = new(
        "mouse", true, true, true, true, true, true, 0, 0, 0, 0, 2, false, 64L * 1024 * 1024);

    public ValueTask<WMEditorInteractionProfile> GetAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Current);

    public void ObservePointer(string pointerType, bool hasHover, bool finePointer) { }
}

internal sealed class ReferenceCanvasHaptics : IWMHapticFeedback
{
    public void Perform() { }
}
