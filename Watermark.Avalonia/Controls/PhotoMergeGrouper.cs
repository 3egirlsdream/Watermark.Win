using System.Globalization;
using System.Text.RegularExpressions;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public enum PhotoMergeKind
{
    Single,
    RawJpgPair,
    SubAlbum
}

public enum PhotoStackReason
{
    None,
    Burst,
    ExposureBracketing,
    FilmSimulationBracketing
}

public sealed record PhotoMergeGroup(
    PhotoMergeKind Kind,
    PhotoStackReason Reason,
    string GroupId,
    string PrimaryPath,
    string? SecondaryPath,
    string? RawPath,
    string? JpgPath,
    string[] MemberPaths,
    string[] BadgeTypes,
    DesktopAssetRow[] CoverRows)
{
    public int ShotCount => Kind switch
    {
        PhotoMergeKind.SubAlbum => Math.Max(CoverRows.Length, ShotCountValue),
        _ => 1
    };

    public int ShotCountValue { get; init; } = 1;

    public string ReasonLabel => Reason switch
    {
        PhotoStackReason.FilmSimulationBracketing => "胶片模拟",
        PhotoStackReason.ExposureBracketing => "包围曝光",
        PhotoStackReason.Burst => "连拍",
        _ => "子相册"
    };

    public string ShortReasonCode => Reason switch
    {
        PhotoStackReason.FilmSimulationBracketing => "FILM",
        PhotoStackReason.ExposureBracketing => "AEB",
        PhotoStackReason.Burst => "BURST",
        _ => "STACK"
    };
}

public static partial class PhotoMergeGrouper
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly HashSet<string> CompanionExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".heic", ".heif", ".hif"
    };

    [GeneratedRegex(@"^(.*?)(\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingDigitsRegex();

    internal static bool IsCompanionImage(string path) => CompanionExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// Groups already-filtered rows into RAW+JPG merged pairs and multi-shot sub-albums
    /// (exposure bracketing, Fujifilm film simulation bracketing, and multi-brand bursts).
    /// </summary>
    public static IReadOnlyList<DesktopAssetRow> Group(IReadOnlyList<DesktopAssetRow> rows)
    {
        if (rows.Count <= 1) return rows;

        // Partition by parent directory so photos from different folders never falsely merge.
        var byDirectory = new Dictionary<string, List<DesktopAssetRow>>(PathComparer);
        var directoryOrder = new List<string>();
        foreach (var row in rows)
        {
            var dir = row.Facts?.Folder ?? Path.GetDirectoryName(row.Id) ?? "";
            if (!byDirectory.TryGetValue(dir, out var list))
            {
                list = [];
                byDirectory[dir] = list;
                directoryOrder.Add(dir);
            }
            list.Add(row);
        }

        var output = new List<DesktopAssetRow>(rows.Count);
        foreach (var dir in directoryOrder)
        {
            var dirRows = byDirectory[dir];
            if (dirRows.Count <= 1)
            {
                output.AddRange(dirRows);
                continue;
            }

            // Step 1: Pair same-stem RAW + JPG/HEIF within the same directory.
            var shots = PairRawAndCompanion(dirRows);

            // Step 2: Cluster multi-shot sequences (Burst / AEB / Fujifilm Film Sim) into SubAlbums.
            var grouped = ClusterShotsIntoSubAlbums(shots);
            output.AddRange(grouped);
        }

        return output;
    }

    private static List<DesktopAssetRow> PairRawAndCompanion(List<DesktopAssetRow> dirRows)
    {
        var byStem = new Dictionary<string, List<DesktopAssetRow>>(StringComparer.OrdinalIgnoreCase);
        var stemOrder = new List<string>();
        foreach (var row in dirRows)
        {
            var stem = Path.GetFileNameWithoutExtension(row.DisplayName);
            if (string.IsNullOrEmpty(stem)) stem = row.DisplayName;
            if (!byStem.TryGetValue(stem, out var bucket))
            {
                bucket = [];
                byStem[stem] = bucket;
                stemOrder.Add(stem);
            }
            bucket.Add(row);
        }

        var shots = new List<DesktopAssetRow>(dirRows.Count);
        foreach (var stem in stemOrder)
        {
            var bucket = byStem[stem];
            if (bucket.Count == 1)
            {
                shots.Add(bucket[0]);
                continue;
            }

            var raws = bucket.Where(r => WMImageImportService.IsRaw(r.Id)).ToList();
            var companions = bucket.Where(r => IsCompanionImage(r.Id)).ToList();
            var others = bucket.Where(r => !WMImageImportService.IsRaw(r.Id) && !IsCompanionImage(r.Id)).ToList();

            if (raws.Count == 1 && companions.Count == 1)
            {
                shots.Add(BuildRawJpgPair(companions[0], raws[0]));
                shots.AddRange(others);
            }
            else if (raws.Count > 0 && companions.Count > 0)
            {
                var pairCount = Math.Min(raws.Count, companions.Count);
                for (var i = 0; i < pairCount; i++)
                    shots.Add(BuildRawJpgPair(companions[i], raws[i]));
                for (var i = pairCount; i < raws.Count; i++) shots.Add(raws[i]);
                for (var i = pairCount; i < companions.Count; i++) shots.Add(companions[i]);
                shots.AddRange(others);
            }
            else
            {
                shots.AddRange(bucket);
            }
        }

        return shots;
    }

    private static DesktopAssetRow BuildRawJpgPair(DesktopAssetRow jpgRow, DesktopAssetRow rawRow)
    {
        var mergedFacts = MergeFacts(jpgRow.Facts, rawRow.Facts);
        var rawType = rawRow.FileType.Length > 0 ? rawRow.FileType : "RAW";
        var jpgType = jpgRow.FileType.Length > 0 ? jpgRow.FileType : "JPG";
        var badges = new[] { rawType, jpgType };
        var group = new PhotoMergeGroup(
            Kind: PhotoMergeKind.RawJpgPair,
            Reason: PhotoStackReason.None,
            GroupId: jpgRow.Id,
            PrimaryPath: jpgRow.Id,
            SecondaryPath: rawRow.Id,
            RawPath: rawRow.Id,
            JpgPath: jpgRow.Id,
            MemberPaths: [jpgRow.Id, rawRow.Id],
            BadgeTypes: badges,
            CoverRows: [jpgRow])
        {
            ShotCountValue = 1
        };

        var thumbKey = $"pair|{jpgRow.ThumbnailKey ?? jpgRow.Id}|{rawRow.ThumbnailKey ?? rawRow.Id}";
        return jpgRow with
        {
            ThumbnailKey = thumbKey,
            Facts = mergedFacts,
            Imported = jpgRow.Imported || rawRow.Imported,
            SourceFolder = jpgRow.SourceFolder ?? rawRow.SourceFolder,
            Offline = jpgRow.Offline && rawRow.Offline,
            MergeGroup = group
        };
    }

    private static PhotoFileFacts? MergeFacts(PhotoFileFacts? primary, PhotoFileFacts? secondary)
    {
        if (primary is null) return secondary;
        if (secondary is null) return primary;

        var photo = MergePhotoMetadata(primary.Photo, secondary.Photo);
        var notes = MergeNotes(primary.Notes, secondary.Notes);
        var bytes = (primary.Bytes ?? 0) + (secondary.Bytes ?? 0);
        return primary with
        {
            Bytes = bytes > 0 ? bytes : primary.Bytes ?? secondary.Bytes,
            Created = MinPositive(primary.Created, secondary.Created),
            Modified = MaxPositive(primary.Modified, secondary.Modified),
            Added = MinPositive(primary.Added, secondary.Added),
            Photo = photo,
            DurationMs = primary.DurationMs ?? secondary.DurationMs,
            Place = primary.Place ?? secondary.Place,
            Notes = notes,
            Folder = primary.Folder ?? secondary.Folder
        };
    }

    private static WMPhotoMetadata? MergePhotoMetadata(WMPhotoMetadata? a, WMPhotoMetadata? b)
    {
        if (a is null) return b;
        if (b is null) return a;
        return a with
        {
            Make = a.Make ?? b.Make,
            Model = a.Model ?? b.Model,
            LensMake = a.LensMake ?? b.LensMake,
            LensModel = a.LensModel ?? b.LensModel,
            ExposureSeconds = a.ExposureSeconds ?? b.ExposureSeconds,
            FNumber = a.FNumber ?? b.FNumber,
            Iso = a.Iso ?? b.Iso,
            FocalLengthMm = a.FocalLengthMm ?? b.FocalLengthMm,
            FocalLength35Mm = a.FocalLength35Mm ?? b.FocalLength35Mm,
            DateTimeOriginal = a.DateTimeOriginal ?? b.DateTimeOriginal,
            TakenAtUnixMs = a.TakenAtUnixMs ?? b.TakenAtUnixMs,
            Orientation = a.Orientation ?? b.Orientation,
            ColorSpace = a.ColorSpace ?? b.ColorSpace,
            WhiteBalance = a.WhiteBalance ?? b.WhiteBalance,
            SequenceNumber = a.SequenceNumber ?? b.SequenceNumber,
            Width = a.Width ?? b.Width,
            Height = a.Height ?? b.Height,
            Latitude = a.Latitude ?? b.Latitude,
            Longitude = a.Longitude ?? b.Longitude,
            AltitudeMeters = a.AltitudeMeters ?? b.AltitudeMeters,
            BurstId = a.BurstId ?? b.BurstId,
            DriveMode = a.DriveMode ?? b.DriveMode,
            BracketMode = a.BracketMode ?? b.BracketMode,
            BracketShotNumber = a.BracketShotNumber ?? b.BracketShotNumber,
            ExposureBiasEv = a.ExposureBiasEv ?? b.ExposureBiasEv,
            FilmSimulation = a.FilmSimulation ?? b.FilmSimulation,
            SchemaVersion = Math.Max(a.SchemaVersion, b.SchemaVersion)
        };
    }

    private static PhotoNotes? MergeNotes(PhotoNotes? a, PhotoNotes? b)
    {
        if (a is null) return b;
        if (b is null) return a;
        var pick = a.Pick != PhotoPick.None ? a.Pick : b.Pick;
        var tags = a.Tags.Concat(b.Tags).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new PhotoNotes(
            Favorite: a.Favorite || b.Favorite,
            Rating: Math.Max(a.Rating, b.Rating),
            Pick: pick,
            Title: !string.IsNullOrWhiteSpace(a.Title) ? a.Title : b.Title,
            Description: !string.IsNullOrWhiteSpace(a.Description) ? a.Description : b.Description)
        {
            Tags = tags
        };
    }

    private static List<DesktopAssetRow> ClusterShotsIntoSubAlbums(List<DesktopAssetRow> shots)
    {
        if (shots.Count <= 1) return shots;

        var result = new List<DesktopAssetRow>(shots.Count);

        // First, group shots that share an explicit non-empty BurstId (e.g. Apple/Android Burst UUID)
        // regardless of interleaved filenames or timestamps.
        var byBurstId = new Dictionary<string, List<DesktopAssetRow>>(StringComparer.OrdinalIgnoreCase);
        var burstOrder = new List<string>();
        var remaining = new List<DesktopAssetRow>(shots.Count);
        foreach (var shot in shots)
        {
            var burstId = shot.Facts?.Photo?.BurstId;
            if (!string.IsNullOrWhiteSpace(burstId))
            {
                if (!byBurstId.TryGetValue(burstId, out var bucket))
                {
                    bucket = [];
                    byBurstId[burstId] = bucket;
                    burstOrder.Add(burstId);
                }
                bucket.Add(shot);
            }
            else
            {
                remaining.Add(shot);
            }
        }

        foreach (var burstId in burstOrder)
        {
            var bucket = byBurstId[burstId];
            if (bucket.Count >= 2)
            {
                bucket.Sort((x, y) =>
                {
                    var cmp = (ResolveTakenMs(x) ?? long.MaxValue).CompareTo(ResolveTakenMs(y) ?? long.MaxValue);
                    return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(x.DisplayName, y.DisplayName);
                });
                EmitCluster(result, bucket, PhotoStackReason.Burst);
            }
            else
            {
                remaining.AddRange(bucket);
            }
        }

        if (remaining.Count == 0) return result;
        if (remaining.Count == 1)
        {
            result.Add(remaining[0]);
            return result;
        }

        var ordered = remaining
            .Select((row, originalIndex) => (Row: row, OriginalIndex: originalIndex, TakenMs: ResolveTakenMs(row)))
            .OrderBy(x => x.TakenMs ?? long.MaxValue)
            .ThenBy(x => x.Row.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var cluster = new List<DesktopAssetRow> { ordered[0].Row };
        var clusterReason = PhotoStackReason.None;

        for (var i = 1; i < ordered.Length; i++)
        {
            var prev = ordered[i - 1].Row;
            var curr = ordered[i].Row;
            var match = MatchStackRelation(prev, curr, cluster);
            if (match != PhotoStackReason.None)
            {
                cluster.Add(curr);
                clusterReason = MergeReasonPriority(clusterReason, match);
            }
            else
            {
                EmitCluster(result, cluster, clusterReason);
                cluster.Clear();
                cluster.Add(curr);
                clusterReason = PhotoStackReason.None;
            }
        }
        EmitCluster(result, cluster, clusterReason);
        return result;
    }

    private static void EmitCluster(List<DesktopAssetRow> output, List<DesktopAssetRow> cluster, PhotoStackReason reason)
    {
        if (cluster.Count == 0) return;
        if (cluster.Count == 1)
        {
            output.Add(cluster[0]);
            return;
        }

        var lead = cluster[0];
        var memberPaths = new List<string>(cluster.Count * 2);
        var seen = new HashSet<string>(PathComparer);
        foreach (var shot in cluster)
        {
            if (shot.MergeGroup is { MemberPaths.Length: > 0 } mg)
            {
                foreach (var p in mg.MemberPaths)
                    if (seen.Add(p)) memberPaths.Add(p);
            }
            else if (seen.Add(shot.Id))
            {
                memberPaths.Add(shot.Id);
            }
        }

        var coverRows = cluster.Take(3).ToArray();
        var groupId = "stack:" + lead.Id;
        var resolvedReason = reason == PhotoStackReason.None ? PhotoStackReason.Burst : reason;
        var reasonText = resolvedReason switch
        {
            PhotoStackReason.FilmSimulationBracketing => "胶片模拟",
            PhotoStackReason.ExposureBracketing => "包围曝光",
            _ => "连拍"
        };
        var badges = new[] { $"{reasonText} · {cluster.Count}" };
        var group = new PhotoMergeGroup(
            Kind: PhotoMergeKind.SubAlbum,
            Reason: resolvedReason,
            GroupId: groupId,
            PrimaryPath: lead.Id,
            SecondaryPath: null,
            RawPath: null,
            JpgPath: null,
            MemberPaths: memberPaths.ToArray(),
            BadgeTypes: badges,
            CoverRows: coverRows)
        {
            ShotCountValue = cluster.Count
        };

        var totalBytes = cluster.Sum(r => Math.Max(0, r.Facts?.Bytes ?? 0));
        var facts = lead.Facts is { } leadFacts
            ? leadFacts with
            {
                Bytes = totalBytes > 0 ? totalBytes : leadFacts.Bytes,
                Notes = cluster.Select(r => r.Facts?.Notes).Aggregate<PhotoNotes?, PhotoNotes?>(null, MergeNotes)
            }
            : null;

        output.Add(lead with
        {
            Id = groupId,
            ThumbnailKey = groupId,
            Facts = facts,
            Offline = cluster.All(r => r.Offline),
            MergeGroup = group
        });
    }

    private static PhotoStackReason MatchStackRelation(DesktopAssetRow prev, DesktopAssetRow curr, List<DesktopAssetRow> currentCluster)
    {
        var a = prev.Facts?.Photo;
        var b = curr.Facts?.Photo;
        if (a is null || b is null) return PhotoStackReason.None;

        // 1. Explicit Burst UUID / Media Group UUID (iPhone / Android / cameras with burst UUID)
        if (!string.IsNullOrWhiteSpace(a.BurstId) && !string.IsNullOrWhiteSpace(b.BurstId)
            && string.Equals(a.BurstId, b.BurstId, StringComparison.OrdinalIgnoreCase))
            return PhotoStackReason.Burst;

        // Must be from the same camera body when using camera-based rules.
        if (!SameCamera(a, b)) return PhotoStackReason.None;

        var aMs = ResolveTakenMs(prev);
        var bMs = ResolveTakenMs(curr);
        if (aMs is null || bMs is null) return PhotoStackReason.None;

        var exposureMs = a.ExposureSeconds is > 0 and <= 60 ? (long)Math.Round(a.ExposureSeconds.Value * 1000.0) : 0L;
        var rawDeltaMs = bMs.Value - aMs.Value;
        if (rawDeltaMs < 0) return PhotoStackReason.None;
        var postExposureGapMs = Math.Max(0, rawDeltaMs - exposureMs);

        // 2. Fujifilm Film Simulation Bracketing (multiple film simulations shot simultaneously)
        if (IsFujifilm(a) && IsFujifilm(b) && rawDeltaMs <= 2000)
        {
            if (IsFilmSimBracket(a) && IsFilmSimBracket(b))
            {
                if (SplitsOnResetSequence(a, b)) return PhotoStackReason.None;
                return PhotoStackReason.FilmSimulationBracketing;
            }
            if (!string.IsNullOrWhiteSpace(a.FilmSimulation) && !string.IsNullOrWhiteSpace(b.FilmSimulation)
                && !string.Equals(a.FilmSimulation, b.FilmSimulation, StringComparison.OrdinalIgnoreCase)
                && rawDeltaMs <= 1500
                && SameOpticalSettings(a, b))
            {
                if (SplitsOnResetSequence(a, b)) return PhotoStackReason.None;
                return PhotoStackReason.FilmSimulationBracketing;
            }
        }

        // 3. Exposure / WB / DR / Focus Bracketing (AEB)
        var aBracket = !string.IsNullOrWhiteSpace(a.BracketMode);
        var bBracket = !string.IsNullOrWhiteSpace(b.BracketMode);
        if (aBracket && bBracket && postExposureGapMs <= 3500)
        {
            if (SplitsOnResetSequence(a, b)) return PhotoStackReason.None;
            if (IsFilmSimBracket(a) || IsFilmSimBracket(b))
                return PhotoStackReason.FilmSimulationBracketing;
            return PhotoStackReason.ExposureBracketing;
        }
        if ((aBracket || bBracket) && postExposureGapMs <= 2000
            && a.ExposureBiasEv.HasValue && b.ExposureBiasEv.HasValue
            && Math.Abs(a.ExposureBiasEv.Value - b.ExposureBiasEv.Value) >= 0.25
            && SameFocalLength(a, b))
        {
            if (SplitsOnResetSequence(a, b)) return PhotoStackReason.None;
            return PhotoStackReason.ExposureBracketing;
        }

        // 4. Multi-brand Burst / Continuous Shooting
        var aContinuous = string.Equals(a.DriveMode, "Continuous", StringComparison.OrdinalIgnoreCase);
        var bContinuous = string.Equals(b.DriveMode, "Continuous", StringComparison.OrdinalIgnoreCase);
        var seqStep = SequenceStep(a, b);
        if (seqStep == -1) return PhotoStackReason.None;

        if ((aContinuous && bContinuous && postExposureGapMs <= 1500)
            || (seqStep == 1 && postExposureGapMs <= 1500))
        {
            return PhotoStackReason.Burst;
        }

        // 5. Fallback fast-burst heuristic (cameras/DNGs without MakerNote drive mode tags):
        if (postExposureGapMs <= 800
            && SameFocalLength(a, b)
            && HasConsecutiveFilename(prev.DisplayName, curr.DisplayName))
        {
            return PhotoStackReason.Burst;
        }

        if (rawDeltaMs == 0 && !HasSubSecondPrecision(a) && !HasSubSecondPrecision(b)
            && SameFocalLength(a, b)
            && HasConsecutiveFilename(prev.DisplayName, curr.DisplayName)
            && currentCluster.Count < 100)
        {
            return PhotoStackReason.Burst;
        }

        return PhotoStackReason.None;
    }

    private static bool HasSubSecondPrecision(WMPhotoMetadata meta) =>
        meta.TakenAtUnixMs is { } ms && (ms % 1000) != 0;

    private static long? ResolveTakenMs(DesktopAssetRow row)
    {
        var photo = row.Facts?.Photo;
        if (photo?.TakenAtUnixMs is { } ms) return ms;
        if (photo?.DateTimeOriginal is { } dt) return dt.ToUnixTimeMilliseconds();
        return null;
    }

    private static bool SameCamera(WMPhotoMetadata a, WMPhotoMetadata b)
    {
        var hasModelA = !string.IsNullOrWhiteSpace(a.Model);
        var hasModelB = !string.IsNullOrWhiteSpace(b.Model);
        if (hasModelA && hasModelB)
            return string.Equals(a.Model!.Trim(), b.Model!.Trim(), StringComparison.OrdinalIgnoreCase);
        var hasMakeA = !string.IsNullOrWhiteSpace(a.Make);
        var hasMakeB = !string.IsNullOrWhiteSpace(b.Make);
        return hasMakeA && hasMakeB && string.Equals(a.Make!.Trim(), b.Make!.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsFujifilm(WMPhotoMetadata meta) =>
        meta.Make?.Contains("Fuji", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsFilmSimBracket(WMPhotoMetadata meta) =>
        string.Equals(meta.BracketMode, "FilmSimulation", StringComparison.OrdinalIgnoreCase);

    private static bool SameFocalLength(WMPhotoMetadata a, WMPhotoMetadata b)
    {
        if (a.FocalLengthMm is null || b.FocalLengthMm is null) return true;
        return Math.Abs(a.FocalLengthMm.Value - b.FocalLengthMm.Value) <= 2.0;
    }

    private static bool SameOpticalSettings(WMPhotoMetadata a, WMPhotoMetadata b)
    {
        if (!SameFocalLength(a, b)) return false;
        if (a.FNumber.HasValue && b.FNumber.HasValue && Math.Abs(a.FNumber.Value - b.FNumber.Value) > 0.2)
            return false;
        return true;
    }

    private static int SequenceStep(WMPhotoMetadata a, WMPhotoMetadata b)
    {
        var numA = a.BracketShotNumber ?? ParseSeq(a.SequenceNumber);
        var numB = b.BracketShotNumber ?? ParseSeq(b.SequenceNumber);
        if (numA is null || numB is null || numA <= 0 || numB <= 0) return 0;
        if (numB == 1 && numA > 1) return -1;
        return numB == numA + 1 ? 1 : 0;
    }

    private static bool SplitsOnResetSequence(WMPhotoMetadata a, WMPhotoMetadata b) => SequenceStep(a, b) == -1;

    private static int? ParseSeq(string? value) =>
        !string.IsNullOrWhiteSpace(value) && int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    private static bool HasConsecutiveFilename(string nameA, string nameB)
    {
        var stemA = Path.GetFileNameWithoutExtension(nameA);
        var stemB = Path.GetFileNameWithoutExtension(nameB);
        var matchA = TrailingDigitsRegex().Match(stemA);
        var matchB = TrailingDigitsRegex().Match(stemB);
        if (!matchA.Success || !matchB.Success) return false;
        if (!string.Equals(matchA.Groups[1].Value, matchB.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!long.TryParse(matchA.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numA)
            || !long.TryParse(matchB.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numB))
            return false;
        return numB - numA is >= 1 and <= 2;
    }

    private static PhotoStackReason MergeReasonPriority(PhotoStackReason current, PhotoStackReason next)
    {
        if (current == PhotoStackReason.FilmSimulationBracketing || next == PhotoStackReason.FilmSimulationBracketing)
            return PhotoStackReason.FilmSimulationBracketing;
        if (current == PhotoStackReason.ExposureBracketing || next == PhotoStackReason.ExposureBracketing)
            return PhotoStackReason.ExposureBracketing;
        return next != PhotoStackReason.None ? next : current;
    }

    private static long? MinPositive(long? a, long? b) => (a, b) switch
    {
        ( > 0 and var x, > 0 and var y) => Math.Min(x, y),
        ( > 0 and var x, _) => x,
        (_, > 0 and var y) => y,
        _ => a ?? b
    };

    private static long? MaxPositive(long? a, long? b) => (a, b) switch
    {
        ( > 0 and var x, > 0 and var y) => Math.Max(x, y),
        ( > 0 and var x, _) => x,
        (_, > 0 and var y) => y,
        _ => a ?? b
    };
}
