using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class DesktopTemplateDesigner
{
    private readonly Grid canvasStage;
    private readonly IWMPosterAssetLibrary? posterAssets;
    private readonly Func<string, Stream?>? openAssetPreview;
    private DesktopPosterAssetEditor? assetEditor;
    private NavigationMethod assetReturnNavigation;
    private Task assetDisposal = Task.CompletedTask;

    private void OpenAssetEditor(IWMControl target)
    {
        if (disposing || saving || pickingResource || editingContent || assetEditor is not null
            || target.IsLocked || !WMPosterAssetSlots.Supports(target) || editor.IsTransactionActive) return;

        WMNativePosterAssetLibrary? owned = null;
        try
        {
            var library = posterAssets ?? (owned = new WMNativePosterAssetLibrary(
                NativePhotoPicker.ForWindow(HostWindow, "选择素材照片"), templateDirectory, allowDefaultTemplateDirectory: applyInstance is null));
            Func<string, Stream?> preview = owned is null ? openAssetPreview ?? (_ => null) : owned.Surfaces.OpenRead;
            var panel = new DesktopPosterAssetEditor(editor, target, library, preview, owned);
            assetEditor = panel;
            assetReturnNavigation = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control focused
                && focused.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Pointer;
            panel.Notice += ShowToast;
            panel.CloseRequested += CloseAssetEditor;
            panel.CropVisibilityChanged += show =>
            {
                if (!ReferenceEquals(assetEditor, panel)) return;
                canvas.IsVisible = !show;
                panel.CropView.IsVisible = show;
            };
            canvas.IsEnabled = false;
            inspector.IsVisible = false;
            layoutOverlay.IsVisible = false;
            canvasStage.Children.Add(panel.CropView);
            editorWorkspace.Children.Add(At(panel, 0, 4));
            InvalidateMeasure();
            panel.Start();
            panel.FocusEntry();
            RefreshToolbar();
        }
        catch (Exception error)
        {
            if (assetEditor is not null) CloseAssetEditor();
            else if (owned is not null) assetDisposal = Task.WhenAll(assetDisposal, owned.DisposeAsync().AsTask());
            ShowToast(error.Message, true);
        }
    }

    private void CloseAssetEditor()
    {
        if (assetEditor is not { } panel) return;
        assetEditor = null;
        panel.CloseRequested -= CloseAssetEditor;
        editorWorkspace.Children.Remove(panel);
        canvasStage.Children.Remove(panel.CropView);
        canvas.IsVisible = true;
        canvas.IsEnabled = true;
        inspector.IsVisible = true;
        layoutOverlay.IsVisible = true;
        InvalidateMeasure();
        assetDisposal = Task.WhenAll(assetDisposal, panel.DisposeAsync().AsTask());
        RefreshToolbar();
        var targetId = panel.TargetControlId;
        var navigation = assetReturnNavigation;
        Dispatcher.UIThread.Post(() =>
        {
            if (assetEditor is not null || closing || disposing || editor.SelectedControlId != targetId) return;
            // Cancel and confirm rebuild the inspector, replacing the button that opened the drawer.
            var choose = inspector.GetVisualDescendants().OfType<InspectorResourceField>().FirstOrDefault()?.Choose;
            if (choose is not { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } || (!choose.IsFocused && !choose.Focus(navigation)))
                canvas.Focus();
        });
    }
}
