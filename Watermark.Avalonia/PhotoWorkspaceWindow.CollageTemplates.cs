using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private DesktopTemplateDesignerDialog? collageDesigner;

    private async Task OpenCollageDesignerAsync(WMTemplateList? item, bool use, bool pickFirst = false)
    {
        if (closed || closing || openingDesigner || collageDesigner is not null) return;
        openingDesigner = true;
        try
        {
            var document = item is null ? WMCollageTemplate.Create() : await WMTemplateDocument.LoadAsync(item.Path);
            if (closed || closing) return;
            if (item is not null && (document.ID != item.ID || document.PosterManifest.Kind != WMTemplateKind.Collage))
                throw new IOException("拼图模板已更换，请刷新模板库。");
            var expected = host.Controller.State;
            var generated = false;
            var designer = new DesktopTemplateDesigner(document, item?.Path, templateLibrary.TemplatesRoot,
                applyInstance: use ? GenerateAsync : null, templateLibrary: templateLibrary, collagePhotoPicker: photoPickers);
            var dialog = new DesktopTemplateDesignerDialog(this, applicationContent, designer);
            collageDesigner = dialog;
            var overlay = ModalOverlayHost;
            overlay.Children.Add(dialog);
            try
            {
                if (pickFirst) await designer.PickInitialCollagePhotosAsync();
                await dialog.Result;
            }
            finally
            {
                overlay.Children.Remove(dialog);
                await dialog.DisposeAsync();
                collageDesigner = null;
            }
            if (generated && !closed && !closing)
            {
                EnterWatermarkWorkspace(refresh: false);
                ShowLibrary(false);
                Refresh();
                ShowToast("拼图已生成");
            }

            async Task GenerateAsync(WMCanvas draft)
            {
                if (!IsWorkspaceContextCurrent(expected)) throw new InvalidOperationException("工作台已切换，请重新打开拼图。");
                var frames = WMCollageTemplate.Frames(draft).Where(f => !string.IsNullOrEmpty(f.Path)).ToArray();
                var sources = frames.Select(f => (IWMPhotoImportSource)new WMPhotoImportSource(Path.GetFileName(f.Path),
                    _ => Task.FromResult<Stream>(File.OpenRead(f.Path)), localPath: f.Path)).ToArray();
                var clean = Global.ReadConfig(Global.CanvasSerialize(draft));
                WMCollageTemplate.ClearTemplatePhotos(clean);
                var slots = frames.Select(f => f.PosterMetadata!.AssetSlotId).ToArray();
                if (!await StartPosterAsync(WMWorkspaceTemplateEdit.FromCanvas(clean), sources, slots))
                    throw new InvalidOperationException("拼图未生成，可以继续编辑。");
                generated = true;
            }
        }
        finally { openingDesigner = false; }
    }
}
