using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly CollagePhotoPicker collagePhotos;
    private bool? mediaPaneBeforeCollage;
    private bool previewCollage;
    private bool returnCollageToLibrary;

    private Task OpenCollageDesignerAsync(WMTemplateList? item, bool use, bool pickFirst = false) =>
        OpenLibraryTemplateEditorAsync(item?.ID, item?.Path, collage: true, use: use, pickFirst: pickFirst);

    private async Task ExitDirectTemplateAsync()
    {
        var returnToLibrary = returnCollageToLibrary;
        if (await ConfirmCloseDirectTemplateEditorAsync() && returnToLibrary) ShowLibrary(true);
    }

    private readonly StackPanel canvasPhotoActions = new()
    {
        IsVisible = false, Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(8, 8, 8, 16),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom
    };

    private bool photoActionsQueued;

    private void OnCanvasPhotoActionsChanged(WMTemplateChangeSet change)
    {
        if (photoActionsQueued || change.Phase is WMTemplateChangePhase.Begin or WMTemplateChangePhase.Update) return;
        photoActionsQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            photoActionsQueued = false;
            if (closed || closing) return;
            if (appliedComponents.IsExpanded) appliedLayers.Present(ActiveTemplateEditor);
            RefreshCanvasPhotoActions();
        });
    }

    private void RefreshCanvasPhotoActions()
    {
        canvasPhotoActions.Children.Clear();
        canvasPhotoActions.IsVisible = false;
        var editor = ActiveTemplateEditor;
        if (editor?.SelectedControlId is not { } id || WMControlTree.Find(editor.Draft, id) is not WMContainer { IsLocked: false } container) return;
        bool Current() => CanEditApplied && ReferenceEquals(editor, ActiveTemplateEditor) && editor.SelectedControlId == id
            && ReferenceEquals(WMControlTree.Find(editor.Draft, id), container) && !container.IsLocked;
        if (WMCollageTemplate.IsFrame(editor.Draft, container))
        {
            var filled = !string.IsNullOrEmpty(container.Path);
            Add(filled ? "更换照片" : "选择照片", () => collagePhotos.PickAsync(id));
            if (filled)
            {
                Add("清除照片", () =>
                {
                    editor.Mutate("清除照片", () => WMCollageTemplate.Assign(editor.Draft, container, null),
                        WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint, [id]);
                    return Task.CompletedTask;
                });
            }
        }
        else
        {
            Add(string.IsNullOrEmpty(container.Path) ? "选择背景图片" : "更换背景图片", appliedInspector.ChooseContainerBackgroundAsync);
            if (!string.IsNullOrEmpty(container.Path))
                Add("清除背景图片", () => { appliedInspector.ClearContainerBackground(); return Task.CompletedTask; });
        }
        canvasPhotoActions.IsVisible = appliedComponents.IsVisible && appliedAssetEditor is null;

        void Add(string label, Func<Task> action)
        {
            var button = new Button { Content = label, Padding = new Thickness(10, 5), CornerRadius = new CornerRadius(7),
                Background = StudioTheme.CardSurface, BorderBrush = StudioTheme.BorderStrong, BorderThickness = new Thickness(1) };
            AutomationProperties.SetName(button, label);
            button.Click += async (_, _) => { if (Current()) await RunAsync(action); };
            canvasPhotoActions.Children.Add(button);
        }
    }
}
