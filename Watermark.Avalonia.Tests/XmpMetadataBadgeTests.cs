using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class XmpMetadataBadgeTests
{
    [AvaloniaFact]
    public void DesktopPhotoDetailsPanelShowsXmpBadgesOnlyForXmpSourcedEntriesAndSupportsXmpSearch()
    {
        var details = new PhotoDetailsPanel { Width = 335 };
        var photo = new WMPhotoMetadata
        {
            Make = "Sony",
            Model = "ILCE-7M4",
            LensModel = "FE 35mm F1.4 GM",
            ExposureSeconds = 1d / 250,
            FNumber = 2.8,
            Iso = 400,
            FocalLengthMm = 35,
            Width = 1920,
            Height = 1280,
            XmpKeys = ["LensModel", "ExposureTime", "ShutterSpeedValue", "Artist"]
        };
        var exif = new Dictionary<string, string>
        {
            ["Make"] = "Sony",
            ["Model"] = "ILCE-7M4",
            ["LensModel"] = "FE 35mm F1.4 GM",
            ["ExposureTime"] = "1/250",
            ["ShutterSpeedValue"] = "1/250",
            ["FNumber"] = "2.8",
            ["ISOSpeedRatings"] = "400",
            ["FocalLength"] = "35",
            ["Artist"] = "Ada Lovelace"
        };
        var file = new GalleryFile("/photos/xmp.jpg", 1024, DateTime.UtcNow.Ticks, null, false, DateTime.UtcNow.Ticks);
        details.Show(file, GalleryPhotoMetadata.From(photo, exif), new PhotoNotes(), "xmp.jpg");

        var window = new Window { Width = 360, Height = 780, Content = details };
        try
        {
            window.Show();
            window.UpdateLayout();

            // Summary card shows XMP badge on Lens & Exposure (since LensModel and ExposureTime came from XMP), not on Camera.
            var visibleSummaryBadges = details.GetVisualDescendants()
                .OfType<Border>()
                .Count(b => b.Classes.Contains("exif-xmp-badge") && b.IsEffectivelyVisible);
            Assert.Equal(2, visibleSummaryBadges);

            // Expand All EXIF and verify exact XMP badges on XMP-sourced rows.
            var exifToggle = details.GetVisualDescendants().OfType<ToggleButton>()
                .Single(t => AutomationProperties.GetName(t) == "全部 EXIF");
            exifToggle.IsChecked = true;
            window.UpdateLayout();

            var rows = details.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("exif-row")).ToArray();
            var lensRow = rows.Single(r => r.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "LensModel"));
            var artistRow = rows.Single(r => r.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Artist"));
            var makeRow = rows.Single(r => r.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Make"));

            Assert.Single(lensRow.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("exif-xmp-badge")));
            Assert.Single(artistRow.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("exif-xmp-badge")));
            Assert.Empty(makeRow.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("exif-xmp-badge")));

            // Searching "xmp" narrows to only XMP-sourced entries.
            var searchBox = details.GetVisualDescendants().OfType<TextBox>()
                .Single(t => AutomationProperties.GetName(t) == "搜索 EXIF 字段");
            searchBox.Text = "xmp";
            window.UpdateLayout();
            var filteredRows = details.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("exif-row")).ToArray();
            Assert.Equal(4, filteredRows.Length);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DesktopPhotoExifTableShowsXmpBadgesOnlyForXmpKeys()
    {
        var snapshot = new Dictionary<string, string>
        {
            ["Make"] = "Sony",
            ["LensModel"] = "FE 35mm F1.4 GM",
            ["Artist"] = "Ada"
        };
        var table = new DesktopPhotoExifTable(snapshot, ["LensModel", "Artist"]);
        var window = new Window { Width = 520, Height = 300, Content = table };
        try
        {
            window.Show();
            window.UpdateLayout();

            var badges = table.GetVisualDescendants().OfType<Border>()
                .Where(b => b.Classes.Contains("exif-xmp-badge"))
                .ToArray();
            Assert.Equal(2, badges.Length);

            var makeRow = table.GetVisualDescendants().OfType<Border>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "desktop-photo-exif-row-2");
            Assert.Empty(makeRow.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("exif-xmp-badge")));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MobileExifDetailsSheetShowsXmpBadgesForSidecarAndEmbeddedXmpFields()
    {
        var root = Directory.CreateTempSubdirectory("wm-mobile-xmp-");
        try
        {
            var photoPath = Path.Combine(root.FullName, "sample.jpg");
            using (var bitmap = new SKBitmap(64, 48))
            {
                bitmap.Erase(SKColors.SteelBlue);
                using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
                var withExif = JpegMetadataHelper.AddExifMetadata(
                    encoded.ToArray(),
                    new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4" },
                    64, 48);
                File.WriteAllBytes(photoPath, withExif);
            }

            File.WriteAllText(WMXmpMetadata.GetPrimarySidecarPath(photoPath), """
                <x:xmpmeta xmlns:x="adobe:ns:meta/">
                  <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                    <rdf:Description rdf:about=""
                      xmlns:aux="http://ns.adobe.com/exif/1.0/aux/"
                      xmlns:exif="http://ns.adobe.com/exif/1.0/"
                      aux:Lens="FE 50mm F1.2 GM"
                      exif:ExposureTime="1/1000"
                      exif:ExposureBiasValue="+2/3" />
                  </rdf:RDF>
                </x:xmpmeta>
                """, new UTF8Encoding(false));

            var info = new FileInfo(photoPath);
            var entry = new MobilePhotoEntry(
                "m1", "sample.jpg", "sample.jpg", photoPath,
                info.Length, new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds(), new DateTimeOffset(info.CreationTimeUtc).ToUnixTimeMilliseconds(),
                ".jpg", false, null);

            using var imaging = new MobileThumbnailAndMetadataService(new LocalOnlyStorage(), root.FullName);
            using var sheet = new MobileExifDetailsSheet(entry, imaging);
            var window = new Window { Width = 390, Height = 820, Content = sheet };
            try
            {
                window.Show();
                await sheet.PendingLoad;
                window.UpdateLayout();

                // Camera came from EXIF, while lens, shutter speed, and exposure bias came from sidecar XMP (3 badges).
                var badges = sheet.GetVisualDescendants().OfType<Border>()
                    .Where(b => b.Classes.Contains("exif-xmp-badge"))
                    .ToArray();
                Assert.Equal(3, badges.Length);

                // Verify search for "xmp" returns the XMP-sourced fields.
                var search = sheet.GetVisualDescendants().OfType<TextBox>()
                    .Single(t => AutomationProperties.GetName(t) == "搜索 EXIF 参数");
                search.Text = "xmp";
                window.UpdateLayout();
                var searchBadges = sheet.GetVisualDescendants().OfType<Border>()
                    .Where(b => b.Classes.Contains("exif-xmp-badge"))
                    .ToArray();
                Assert.Equal(3, searchBadges.Length);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            try { root.Delete(true); } catch { }
        }
    }

    private sealed class LocalOnlyStorage : IMobileGalleryStorageService
    {
        public event Action? VolumesChanged { add { } remove { } }
        public Task<IReadOnlyList<MobileStorageVolume>> GetExternalVolumesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MobileStorageVolume>>([]);
        public Task<MobileStorageVolume?> PickFolderAsync(bool preferExternal, CancellationToken ct = default) => Task.FromResult<MobileStorageVolume?>(null);
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickPhotosAsync(bool allowMultiple, bool includeRawFiles, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);
        public async IAsyncEnumerable<IReadOnlyList<MobilePhotoEntry>> ScanFolderAsync(MobileStorageVolume folder, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }
        public Task<Stream> OpenReadAsync(MobilePhotoEntry entry, CancellationToken ct = default) => Task.FromResult<Stream>(File.OpenRead(entry.SourceUriOrPath));
        public Task<string> MaterializeLocalReadOnlyPathAsync(MobilePhotoEntry entry, CancellationToken ct = default) => Task.FromResult(entry.SourceUriOrPath);
        public Task<string> CopyToLocalDirectoryAsync(MobilePhotoEntry entry, string localTargetDir, string fileName, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> DeleteOriginalAsync(MobilePhotoEntry entry, CancellationToken ct = default) => Task.FromResult(false);
        public Task ReleaseFolderAccessAsync(string rootUriOrPath, CancellationToken ct = default) => Task.CompletedTask;
    }
}
