using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class PhotoMergeGrouperTests
{
    private static DesktopAssetRow MakeRow(
        string dir,
        string name,
        WMPhotoMetadata? meta = null,
        PhotoNotes? notes = null,
        long bytes = 1024,
        long added = 0)
    {
        var path = Path.Combine(dir, name);
        return new DesktopAssetRow(
            Id: path,
            DisplayName: name,
            IsSelected: false,
            ThumbnailKey: $"{path}|{bytes}|100",
            Facts: new PhotoFileFacts(Bytes: bytes, Added: added, Photo: meta, Notes: notes, Folder: dir));
    }

    [Fact]
    public void PairsSameStemRawAndJpgInSameDirectoryWithTwoTypeBadges()
    {
        var dirA = Path.Combine("/tmp", "shoot-a");
        var dirB = Path.Combine("/tmp", "shoot-b");
        var rows = new[]
        {
            MakeRow(dirA, "DSC0001.ARW", new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4", Width = 7008, Height = 4672 }),
            MakeRow(dirA, "DSC0001.JPG", new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4", Width = 7008, Height = 4672 }),
            MakeRow(dirB, "DSC0001.JPG", new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4" }),
            MakeRow(dirA, "DSC0002.JPG", new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4", TakenAtUnixMs = 1_700_000_100_000 })
        };

        var grouped = PhotoMergeGrouper.Group(rows);

        Assert.Equal(3, grouped.Count);
        var pair = Assert.Single(grouped, r => r.IsRawJpgPair);
        Assert.Equal(Path.Combine(dirA, "DSC0001.JPG"), pair.Id);
        Assert.Equal(Path.Combine(dirA, "DSC0001.ARW"), pair.MergeGroup!.RawPath);
        Assert.Equal(Path.Combine(dirA, "DSC0001.JPG"), pair.MergeGroup.JpgPath);
        Assert.Equal(["ARW", "JPG"], pair.TypeBadges);
        Assert.Equal(2, pair.MemberPaths.Count);
        // Different directory with same filename must not merge into dirA's pair
        Assert.Contains(grouped, r => !r.IsRawJpgPair && r.Id == Path.Combine(dirB, "DSC0001.JPG"));
    }

    [Fact]
    public void FilterRunsBeforeMergeSoFilteredFileTypeSplitsMergedPair()
    {
        var dir = Path.Combine("/tmp", "filter-merge");
        var rows = new[]
        {
            MakeRow(dir, "DSCF1001.RAF", new WMPhotoMetadata { Make = "Fujifilm", Model = "X-T5" }),
            MakeRow(dir, "DSCF1001.JPG", new WMPhotoMetadata { Make = "Fujifilm", Model = "X-T5" }),
            MakeRow(dir, "DSCF1002.JPG", new WMPhotoMetadata { Make = "Fujifilm", Model = "X-T5" })
        };

        var unfiltered = new PhotoListSnapshot(rows, new PhotoListOptions(PhotoSort.Name), PhotoFilter.All, mergePhotos: true);
        Assert.Equal(2, unfiltered.VisibleRows.Count);
        Assert.True(unfiltered.VisibleRows[0].IsRawJpgPair);
        Assert.Equal(["RAF", "JPG"], unfiltered.VisibleRows[0].TypeBadges);

        var jpgOnly = new PhotoListSnapshot(rows, new PhotoListOptions(PhotoSort.Name), new PhotoFilter(FileTypes: ["JPG"]), mergePhotos: true);
        Assert.Equal(2, jpgOnly.VisibleRows.Count);
        Assert.All(jpgOnly.VisibleRows, r =>
        {
            Assert.False(r.IsRawJpgPair);
            Assert.Equal(["JPG"], r.TypeBadges);
        });

        var rafOnly = new PhotoListSnapshot(rows, new PhotoListOptions(PhotoSort.Name), new PhotoFilter(FileTypes: ["RAF"]), mergePhotos: true);
        var singleRaf = Assert.Single(rafOnly.VisibleRows);
        Assert.False(singleRaf.IsRawJpgPair);
        Assert.Equal(["RAF"], singleRaf.TypeBadges);
    }

    [Fact]
    public void GroupsExposureBracketingAndSplitsConsecutiveBracketSequencesOnReset()
    {
        var dir = Path.Combine("/tmp", "aeb");
        const long t0 = 1_700_000_000_000;
        var rows = new[]
        {
            // First 3-shot AEB sequence (long exposure 2s included)
            MakeRow(dir, "IMG_001.JPG", new WMPhotoMetadata { Make = "Canon", Model = "EOS R5", TakenAtUnixMs = t0, ExposureSeconds = 0.5, BracketMode = "Exposure", BracketShotNumber = 1, ExposureBiasEv = 0 }),
            MakeRow(dir, "IMG_002.JPG", new WMPhotoMetadata { Make = "Canon", Model = "EOS R5", TakenAtUnixMs = t0 + 900, ExposureSeconds = 2.0, BracketMode = "Exposure", BracketShotNumber = 2, ExposureBiasEv = -1 }),
            MakeRow(dir, "IMG_003.JPG", new WMPhotoMetadata { Make = "Canon", Model = "EOS R5", TakenAtUnixMs = t0 + 3400, ExposureSeconds = 0.25, BracketMode = "Exposure", BracketShotNumber = 3, ExposureBiasEv = 1 }),
            // Immediately followed by a second AEB sequence starting at shot 1
            MakeRow(dir, "IMG_004.JPG", new WMPhotoMetadata { Make = "Canon", Model = "EOS R5", TakenAtUnixMs = t0 + 4200, ExposureSeconds = 0.5, BracketMode = "Exposure", BracketShotNumber = 1, ExposureBiasEv = 0 }),
            MakeRow(dir, "IMG_005.JPG", new WMPhotoMetadata { Make = "Canon", Model = "EOS R5", TakenAtUnixMs = t0 + 5000, ExposureSeconds = 1.0, BracketMode = "Exposure", BracketShotNumber = 2, ExposureBiasEv = -1 })
        };

        var grouped = PhotoMergeGrouper.Group(rows);

        Assert.Equal(2, grouped.Count);
        Assert.All(grouped, r =>
        {
            Assert.True(r.IsSubAlbum);
            Assert.Equal(PhotoStackReason.ExposureBracketing, r.MergeGroup!.Reason);
        });
        Assert.Equal(3, grouped[0].MergeGroup!.ShotCount);
        Assert.Equal(2, grouped[1].MergeGroup!.ShotCount);
    }

    [Fact]
    public void GroupsFujifilmFilmSimulationBracketingIntoSubAlbum()
    {
        var dir = Path.Combine("/tmp", "fuji");
        const long t0 = 1_700_000_000_000;
        var rows = new[]
        {
            MakeRow(dir, "DSCF0001.JPG", new WMPhotoMetadata { Make = "Fujifilm", Model = "X-T5", TakenAtUnixMs = t0, FocalLengthMm = 35, FNumber = 2.0, FilmSimulation = "Provia/Standard", BracketMode = "FilmSimulation" }),
            MakeRow(dir, "DSCF0002.JPG", new WMPhotoMetadata { Make = "Fujifilm", Model = "X-T5", TakenAtUnixMs = t0 + 100, FocalLengthMm = 35, FNumber = 2.0, FilmSimulation = "Classic Chrome", BracketMode = "FilmSimulation" }),
            MakeRow(dir, "DSCF0003.JPG", new WMPhotoMetadata { Make = "Fujifilm", Model = "X-T5", TakenAtUnixMs = t0 + 200, FocalLengthMm = 35, FNumber = 2.0, FilmSimulation = "Acros", BracketMode = "FilmSimulation" })
        };

        var grouped = PhotoMergeGrouper.Group(rows);

        var sub = Assert.Single(grouped);
        Assert.True(sub.IsSubAlbum);
        Assert.Equal(PhotoStackReason.FilmSimulationBracketing, sub.MergeGroup!.Reason);
        Assert.Equal(3, sub.MergeGroup.ShotCount);
        Assert.Equal(3, sub.MergeGroup.CoverRows.Length);
        Assert.Equal(3, sub.MemberPaths.Count);
    }

    [Fact]
    public void GroupsRawPlusJpgBurstWithFirstThreeDistinctShotsAsCoversAndAllTenFilesAsMembers()
    {
        var dir = Path.Combine("/tmp", "burst-raw-jpg");
        const long t0 = 1_700_000_000_000;
        var rows = new List<DesktopAssetRow>();
        for (var i = 1; i <= 5; i++)
        {
            var meta = new WMPhotoMetadata
            {
                Make = "Sony",
                Model = "ILCE-1",
                TakenAtUnixMs = t0 + i * 150,
                DriveMode = "Continuous",
                SequenceNumber = i.ToString(),
                FocalLengthMm = 85
            };
            rows.Add(MakeRow(dir, $"DSC000{i}.ARW", meta));
            rows.Add(MakeRow(dir, $"DSC000{i}.JPG", meta));
        }

        var grouped = PhotoMergeGrouper.Group(rows);

        var sub = Assert.Single(grouped);
        Assert.True(sub.IsSubAlbum);
        Assert.Equal(PhotoStackReason.Burst, sub.MergeGroup!.Reason);
        Assert.Equal(5, sub.MergeGroup.ShotCount);
        Assert.Equal(3, sub.MergeGroup.CoverRows.Length);
        Assert.All(sub.MergeGroup.CoverRows, cover => Assert.True(cover.IsRawJpgPair));
        // All 10 underlying files are included so entering the sub-album expands all 10 files
        Assert.Equal(10, sub.MemberPaths.Count);
    }

    [Fact]
    public void GroupsAppleBurstByBurstIdEvenWithoutConsecutiveFilenames()
    {
        var dir = Path.Combine("/tmp", "iphone");
        var rows = new[]
        {
            MakeRow(dir, "IMG_A.JPG", new WMPhotoMetadata { Make = "Apple", Model = "iPhone 16 Pro", BurstId = "BURST-UUID-1" }),
            MakeRow(dir, "IMG_Z.JPG", new WMPhotoMetadata { Make = "Apple", Model = "iPhone 16 Pro", BurstId = "BURST-UUID-1" }),
            MakeRow(dir, "IMG_OTHER.JPG", new WMPhotoMetadata { Make = "Apple", Model = "iPhone 16 Pro", BurstId = "BURST-UUID-2" })
        };

        var grouped = PhotoMergeGrouper.Group(rows);

        Assert.Equal(2, grouped.Count);
        var burst = Assert.Single(grouped, r => r.IsSubAlbum);
        Assert.Equal(2, burst.MemberPaths.Count);
    }

    [Fact]
    public void IgnoreFileFormatKeepsSameNameDifferentTypesAdjacentAcrossSortsAndGroups()
    {
        var dir = Path.Combine("/tmp", "ignore-format");
        var rows = new[]
        {
            MakeRow(dir, "DSC0001.ARW", new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4" }, bytes: 50_000_000),
            MakeRow(dir, "DSC0001.JPG", new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4" }, bytes: 4_000_000),
            MakeRow(dir, "DSC0002.ARW", new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4" }, bytes: 48_000_000),
            MakeRow(dir, "DSC0002.JPG", new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4" }, bytes: 6_000_000),
            MakeRow(dir, "DSC0003.JPG", new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4" }, bytes: 5_000_000)
        };

        // Without IgnoreFileFormat: sorting by Size separates ARW (48-50MB) from JPG (4-6MB)
        var bySizeDefault = PhotoListOrdering.Order(rows, new PhotoListOptions(PhotoSort.Size, Descending: true, IgnoreFileFormat: false));
        Assert.Equal(["DSC0001.ARW", "DSC0002.ARW", "DSC0002.JPG", "DSC0003.JPG", "DSC0001.JPG"], bySizeDefault.Select(r => r.DisplayName));

        // With IgnoreFileFormat: same-stem ARW + JPG always stay adjacent!
        var bySizeIgnored = PhotoListOrdering.Order(rows, new PhotoListOptions(PhotoSort.Size, Descending: true, IgnoreFileFormat: true));
        Assert.Equal(["DSC0001.ARW", "DSC0001.JPG", "DSC0002.ARW", "DSC0002.JPG", "DSC0003.JPG"], bySizeIgnored.Select(r => r.DisplayName));

        // Sorting & grouping by Type with IgnoreFileFormat also keeps same-stem files together in one unified section
        var byTypeSnapshot = new PhotoListSnapshot(rows, new PhotoListOptions(PhotoSort.Type, Group: PhotoGroup.Type, IgnoreFileFormat: true), PhotoFilter.All, mergePhotos: false);
        Assert.Equal(["DSC0001.ARW", "DSC0001.JPG", "DSC0002.ARW", "DSC0002.JPG", "DSC0003.JPG"], byTypeSnapshot.VisibleRows.Select(r => r.DisplayName));
        Assert.Single(byTypeSnapshot.Sections);
    }
}
