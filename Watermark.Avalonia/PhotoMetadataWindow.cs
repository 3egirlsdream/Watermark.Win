using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Displays the imported photo's existing EXIF snapshot in the Windows workbench.</summary>
public sealed class PhotoMetadataWindow : Window
{
    private readonly PhotoExifDialog overlay;

    public PhotoMetadataWindow(WMWorkspaceMedia media)
    {
        Title = "照片信息 · " + media.DisplayName;
        Width = 640;
        Height = 580;
        NativeDialogs.ConfigureClientOverlay(this);

        var backdrop = new Grid();
        var table = new DesktopPhotoExifTable(media.Artifact.Exif.Count == 0 && media.Artifact.Metadata is { } metadata
            ? metadata.ToExifDictionary()
            : media.Artifact.Exif);
        overlay = new PhotoExifDialog(this, backdrop, table);
        Content = new Grid { Children = { backdrop, overlay } };
        Opened += (_, _) => UpdateLayout();
    }

    internal Task ShowInWorkbenchAsync(Window owner) => NativeDialogs.ShowOverClientAsync(owner, this, overlay);

    private sealed class PhotoExifDialog : DesktopModalDialog<bool>
    {
        private readonly DesktopPhotoExifTable table;

        public PhotoExifDialog(Window owner, Control background, DesktopPhotoExifTable table)
            : base(owner, background, table, 450, "desktop-photo-exif", owner.Title!, false,
                () => { }, () => Task.CompletedTask, requestClose: owner.Close)
        {
            this.table = table;
            Frame.Background = Brushes.White;
            Frame.CornerRadius = new CornerRadius(4);
            Frame.BoxShadow = NativeDialogs.DesktopDialogShadow;
        }

        protected override Size? FrameSizeForViewport(Size viewport)
        {
            var height = viewport.Height * .9;
            if (table is not null) table.SurfaceHeight = height * .8;
            return new Size(Math.Min(450, Math.Max(0, viewport.Width - 48)), height);
        }
    }
}
