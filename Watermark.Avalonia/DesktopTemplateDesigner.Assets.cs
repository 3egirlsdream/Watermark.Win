using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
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
    private IInputElement? assetReturnFocus;
    private Task assetDisposal = Task.CompletedTask;

    private void OpenAssetEditor(IWMControl target)
    {
        if (disposing || saving || pickingResource || editingContent || assetEditor is not null
            || target.IsLocked || !WMPosterAssetSlots.Supports(target) || editor.IsTransactionActive) return;

        WMNativePosterAssetLibrary? owned = null;
        try
        {
            var library = posterAssets ?? (owned = new WMNativePosterAssetLibrary(
                NativePhotoPicker.ForWindow(HostWindow, "选择素材照片"), templateDirectory));
            Func<string, Stream?> preview = owned is null ? openAssetPreview ?? (_ => null) : owned.Surfaces.OpenRead;
            var panel = new DesktopPosterAssetEditor(editor, target, library, preview, owned);
            assetEditor = panel;
            assetReturnFocus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            panel.Notice += ShowToast;
            panel.CloseRequested += CloseAssetEditor;
            panel.CropVisibilityChanged += show =>
            {
                if (!ReferenceEquals(assetEditor, panel)) return;
                canvas.IsVisible = !show;
                panel.CropView.IsVisible = show;
            };
            editorWorkspace.ColumnDefinitions[0].Width = new GridLength(220);
            UpdateAssetColumn();
            canvas.IsEnabled = false;
            inspector.IsVisible = false;
            canvasStage.Children.Add(panel.CropView);
            editorWorkspace.Children.Add(At(panel, 0, 2));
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

    private void UpdateAssetColumn()
    {
        if (assetEditor is null) return;
        editorWorkspace.ColumnDefinitions[2].Width = new GridLength(Math.Clamp(editorWorkspace.Bounds.Width - 580, 420, 520));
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
        editorWorkspace.ColumnDefinitions[0].Width = new GridLength(248);
        editorWorkspace.ColumnDefinitions[2].Width = new GridLength(300);
        assetDisposal = Task.WhenAll(assetDisposal, panel.DisposeAsync().AsTask());
        RefreshToolbar();
        var returnFocus = assetReturnFocus;
        assetReturnFocus = null;
        if (!closing && !disposing && editor.SelectedControlId == panel.TargetControlId)
            Dispatcher.UIThread.Post(() =>
            {
                if (assetEditor is null && !disposing && returnFocus?.Focus() != true) canvas.Focus();
            });
    }
}
