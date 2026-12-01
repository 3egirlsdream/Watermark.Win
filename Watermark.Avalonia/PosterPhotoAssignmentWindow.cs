using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Standalone MacExplorer/FKFinder DialogWindow host for poster photo assignment.</summary>
public sealed class PosterPhotoAssignmentWindow : DesktopDialogWindow, IAsyncDisposable
{
    private readonly NativeToast toast = new();
    public PosterPhotoAssignmentForm Form { get; }

    public PosterPhotoAssignmentWindow(WMNativePhotoSelection selection, int slotCount, Func<Task<IReadOnlyList<IWMPhotoImportSource>>>? pickReplacement = null)
    {
        Title = "确认照片顺序";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 680;
        ShowInTaskbar = false;
        Form = new(selection, slotCount, pickReplacement is null ? NativePhotoPicker.ForWindow(this, "替换照片", false) : new Picker(pickReplacement));
        Form.UseDesktopDialogLayout();
        Content = new Grid { Children = { Form, toast } };
        Form.Finished += value => Close(value);
        Form.Notice += toast.Show;
        Closing += (_, _) => Form.Dispose();
        Closed += (_, _) => toast.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        Form.Dispose();
        await Form.PendingDisposal;
        toast.Dispose();
    }

    private sealed class Picker(Func<Task<IReadOnlyList<IWMPhotoImportSource>>> pick) : IWMPhotoPicker
    {
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken = default, WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return pick();
        }
    }
}
