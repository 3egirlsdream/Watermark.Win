#nullable enable

using Watermark.Editor;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public sealed record WMTemplateControlGeometry(
    string Id,
    double Width,
    double Height,
    double DesignX,
    double DesignY);

public sealed record WMTemplateEditorSnapshotState(
    string Json,
    string Path,
    IReadOnlyDictionary<string, Dictionary<string, string>> Exif,
    IReadOnlyList<WMTemplateControlGeometry> Geometry);

public sealed record WMTemplateEditorDraftState(
    IReadOnlyList<WMTemplateEditorSnapshotState> History,
    int HistoryCursor,
    string SavedSnapshot,
    string? SelectedControlId)
{
    public string? SavedPrimaryPath { get; init; }
}

public sealed class WMTemplateEditorState
{
    private const int HistoryLimit = 50;
    private readonly List<Snapshot> history;
    private int historyIndex;
    private string savedSnapshot;
    // Workspace instances use Path as runtime photo input. Template designers
    // can opt in when the same field is the default they intend to publish.
    private string? savedPrimaryPath;
    private Snapshot? transactionStart;
    private long? transactionPreviewRevision;
    private string transactionLabel = string.Empty;
    private WMTemplateChangeKind transactionKind;
    private readonly HashSet<string> transactionNodeIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> unlockedLogoAspectRatioIds = new(StringComparer.Ordinal);
    private long revision;
    private long interactionPreferenceVersion;

    private WMTemplateEditorState(WMCanvas draft, bool trackDefaultPrimary)
    {
        Draft = draft;
        var initial = Snapshot.From(draft);
        history = [initial];
        savedSnapshot = initial.Json;
        savedPrimaryPath = trackDefaultPrimary ? draft.Path ?? string.Empty : null;
    }

    public WMCanvas Draft { get; private set; }
    public string? SelectedControlId { get; private set; }
    public bool IsDirty => (savedPrimaryPath is not null && (Draft.Path ?? string.Empty) != savedPrimaryPath)
        || Serialize(Draft) != savedSnapshot;
    public bool CanUndo => historyIndex > 0;
    public bool CanRedo => historyIndex < history.Count - 1;
    public int HistoryCount => history.Count;
    public int HistoryCursor => historyIndex;
    public bool IsTransactionActive => transactionStart is not null;
    public long CurrentRevision => revision;
    // Available during a commit notification whose caller guarantees that the
    // final values were fully published by its last interactive update.
    public long? MatchingPreviewRevision { get; private set; }
    public long InteractionPreferenceVersion => interactionPreferenceVersion;
    public event Action? Changed;
    public event Action<WMTemplateChangeSet>? DetailedChanged;
    public event Action? InteractionPreferencesChanged;

    public string? SerializeChanges()
    {
        var json = Serialize(Draft);
        return json == savedSnapshot ? null : json;
    }

    public bool IsLogoAspectRatioLocked(string controlId) =>
        !unlockedLogoAspectRatioIds.Contains(controlId);

    public void SetLogoAspectRatioLocked(string controlId, bool locked)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(controlId);
        var changed = locked
            ? unlockedLogoAspectRatioIds.Remove(controlId)
            : unlockedLogoAspectRatioIds.Add(controlId);
        if (!changed) return;
        interactionPreferenceVersion++;
        InteractionPreferencesChanged?.Invoke();
    }

    public static WMTemplateEditorState Create(WMCanvas original) => Create(original, trackDefaultPrimary: false);

    public static WMTemplateEditorState Create(WMCanvas original, bool trackDefaultPrimary)
    {
        ArgumentNullException.ThrowIfNull(original);
        var draft = Clone(original);
        WMLayoutMigration.UpgradeInMemory(draft);
        return new WMTemplateEditorState(draft, trackDefaultPrimary);
    }

    public static WMTemplateEditorState Restore(
        WMCanvas original,
        WMTemplateEditorDraftState persisted)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(persisted);
        if (persisted.History.Count == 0)
            return Create(original, trackDefaultPrimary: persisted.SavedPrimaryPath is not null);

        var history = persisted.History
            .Take(HistoryLimit)
            .Select(Snapshot.FromState)
            .ToList();
        var snapshots = history.Select(snapshot => snapshot.UpgradeLayout()).ToList();
        var cursor = Math.Clamp(persisted.HistoryCursor, 0, snapshots.Count - 1);
        var savedIndex = history.FindIndex(snapshot => snapshot.Json == persisted.SavedSnapshot);
        var saved = savedIndex >= 0 ? snapshots[savedIndex].Json : persisted.SavedSnapshot;
        if (savedIndex < 0 && !string.IsNullOrWhiteSpace(saved))
        {
            var savedDocument = Global.ReadConfig(saved);
            savedDocument.Path = persisted.SavedPrimaryPath ?? original.Path;
            savedDocument.Exif = original.Exif;
            if (WMLayoutMigration.UpgradeInMemory(savedDocument))
                saved = Serialize(savedDocument);
        }
        var restored = new WMTemplateEditorState(snapshots[cursor].Restore(), persisted.SavedPrimaryPath is not null)
        {
            historyIndex = cursor,
            savedSnapshot = saved,
            savedPrimaryPath = persisted.SavedPrimaryPath,
            SelectedControlId = persisted.SelectedControlId
        };
        restored.history.Clear();
        restored.history.AddRange(snapshots);
        if (!string.IsNullOrWhiteSpace(restored.SelectedControlId)
            && WMControlTree.Find(restored.Draft, restored.SelectedControlId) is null)
            restored.SelectedControlId = null;
        return restored;
    }

    public bool TryExportDraftState(out WMTemplateEditorDraftState? persisted)
    {
        if (transactionStart is not null)
        {
            persisted = null;
            return false;
        }

        persisted = new WMTemplateEditorDraftState(
            history.Select(snapshot => snapshot.ToState()).ToArray(),
            historyIndex,
            savedSnapshot,
            SelectedControlId)
        {
            SavedPrimaryPath = savedPrimaryPath
        };
        return true;
    }

    public void Select(string? controlId)
    {
        if (SelectedControlId == controlId) return;
        SelectedControlId = controlId;
        PublishChange(
            WMTemplateChangePhase.Commit,
            WMTemplateChangeKind.Selection,
            string.IsNullOrWhiteSpace(controlId) ? [] : [controlId],
            "选择图层");
    }

    public void NotifyResourceAvailable(string controlId)
    {
        if (WMControlTree.Find(Draft, controlId) is null) return;
        PublishChange(WMTemplateChangePhase.Commit,
            WMTemplateChangeKind.Resource | WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint,
            [controlId], "资源已就绪");
    }

    public void BeginTransaction(
        string label,
        WMTemplateChangeKind kind = WMTemplateChangeKind.All,
        IEnumerable<string>? nodeIds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (transactionStart != null)
            throw new InvalidOperationException("已有正在进行的编辑事务。");

        transactionStart = Snapshot.From(Draft);
        transactionLabel = label;
        transactionKind = kind;
        transactionNodeIds.Clear();
        AddNodeIds(transactionNodeIds, nodeIds);
        PublishChange(
            WMTemplateChangePhase.Begin,
            kind,
            transactionNodeIds,
            label,
            incrementRevision: false);
    }

    public bool CommitTransaction(
        WMTemplateChangeKind additionalKind = WMTemplateChangeKind.None,
        bool publishUnchangedAsCanceled = false,
        bool reuseLatestPreview = false)
    {
        if (transactionStart == null) return false;

        var start = transactionStart;
        var label = transactionLabel;
        var kind = transactionKind | additionalKind;
        var nodeIds = transactionNodeIds.ToArray();
        var matchingPreview = reuseLatestPreview && transactionPreviewRevision == revision ? transactionPreviewRevision : null;
        transactionStart = null;
        ResetTransactionDetails();
        if (start.Matches(Draft))
        {
            // Some previews can still have an intermediate update in flight.
            // Report cancellation so that update is superseded without adding history.
            if (publishUnchangedAsCanceled)
                PublishChange(WMTemplateChangePhase.Cancel, kind, nodeIds, label, incrementRevision: false);
            else Changed?.Invoke();
            return false;
        }

        var committed = CommitCurrentSnapshot();
        if (committed)
        {
            MatchingPreviewRevision = matchingPreview;
            try { PublishChange(WMTemplateChangePhase.Commit, kind, nodeIds, label); }
            finally { MatchingPreviewRevision = null; }
        }
        return committed;
    }

    public void CancelTransaction()
    {
        if (transactionStart == null) return;

        var start = transactionStart;
        var label = transactionLabel;
        var kind = transactionKind;
        var nodeIds = transactionNodeIds.ToArray();
        transactionStart = null;
        ResetTransactionDetails();
        if (start.Matches(Draft))
        {
            PublishChange(
                WMTemplateChangePhase.Cancel,
                kind,
                nodeIds,
                label,
                incrementRevision: false);
            return;
        }

        Draft = start.Restore();
        PublishChange(WMTemplateChangePhase.Cancel, kind, nodeIds, label);
    }

    public void ReplaceDocument(WMCanvas source, string label)
    {
        ArgumentNullException.ThrowIfNull(source);
        EnsureNoActiveTransaction();
        var replacement = Clone(source);
        WMLayoutMigration.UpgradeInMemory(replacement);
        Mutate(label, () =>
        {
            Draft = replacement;
            SelectedControlId = null;
        });
    }

    public void Mutate(
        string label,
        Action mutation,
        WMTemplateChangeKind kind = WMTemplateChangeKind.All,
        IEnumerable<string>? nodeIds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(mutation);

        if (transactionStart != null)
        {
            // During an active interactive gesture (drag/resize/rotate), avoid double full-JSON
            // serialization on every pointer move (120Hz+). CommitTransaction performs the exact
            // snapshot diff against transactionStart so no-op drags still never pollute history.
            ApplyMutation(mutation);
            transactionKind |= kind;
            AddNodeIds(transactionNodeIds, nodeIds);
            transactionPreviewRevision = revision + 1;
            PublishChange(
                WMTemplateChangePhase.Update,
                transactionKind,
                transactionNodeIds,
                transactionLabel,
                incrementRevision: true);
            return;
        }

        var before = Snapshot.From(Draft);
        ApplyMutation(mutation);
        if (before.Matches(Draft)) return;

        CommitCurrentSnapshot();
        PublishChange(
            WMTemplateChangePhase.Commit,
            kind,
            nodeIds?.ToArray() ?? [],
            label);
    }

    private void ApplyMutation(Action mutation)
    {
        var primaryPath = Draft.Path;
        var primaryExif = Draft.Exif.GetValueOrDefault(Draft.ID);
        mutation();
        // Keep explicitly supplied EXIF and let the normal preview resolve a replacement photo's tags.
        if (primaryExif is not null && primaryPath != Draft.Path
            && ReferenceEquals(primaryExif, Draft.Exif.GetValueOrDefault(Draft.ID)))
            Draft.Exif.Remove(Draft.ID);
    }

    public bool Undo()
    {
        EnsureNoActiveTransaction();
        if (!CanUndo) return false;

        historyIndex--;
        Draft = history[historyIndex].Restore();
        PublishChange(WMTemplateChangePhase.Commit, WMTemplateChangeKind.All, [], "撤销");
        return true;
    }

    public bool Redo()
    {
        EnsureNoActiveTransaction();
        if (!CanRedo) return false;

        historyIndex++;
        Draft = history[historyIndex].Restore();
        PublishChange(WMTemplateChangePhase.Commit, WMTemplateChangeKind.All, [], "重做");
        return true;
    }

    public void MarkSaved()
    {
        savedSnapshot = Serialize(Draft);
        if (savedPrimaryPath is not null) savedPrimaryPath = Draft.Path ?? string.Empty;
        Changed?.Invoke();
    }

    /// <summary>Updates the file locations of existing images and fonts after a successful publish.</summary>
    public void MarkSavedWithResources(IReadOnlyDictionary<string, string> moved)
    {
        ArgumentNullException.ThrowIfNull(moved);
        EnsureNoActiveTransaction();
        if (moved.Count > 0)
        {
            for (var index = 0; index < history.Count; index++)
            {
                var snapshot = history[index].Restore();
                if (RebindResources(snapshot, moved))
                    history[index] = Snapshot.From(snapshot);
            }
            RebindResources(Draft, moved);
            history[historyIndex] = Snapshot.From(Draft);
            savedSnapshot = history[historyIndex].Json;
            if (savedPrimaryPath is not null) savedPrimaryPath = Draft.Path ?? string.Empty;
            // Only the filenames moved. Refresh inspector labels while the
            // designer continues to present the same composited frame.
            PublishChange(WMTemplateChangePhase.Commit, WMTemplateChangeKind.Selection, [], "保存素材", incrementRevision: false);
            return;
        }
        MarkSaved();
    }

    private static bool RebindResources(WMCanvas canvas, IReadOnlyDictionary<string, string> moved)
    {
        bool changed = false;
        string Map(string? path)
        {
            if (path is not null && moved.TryGetValue(path, out var destination))
            {
                changed = true;
                return destination;
            }
            return path ?? string.Empty;
        }

        if (canvas.Path is not null) canvas.Path = Map(canvas.Path);
        foreach (var node in Global.EnumerateControls(canvas))
        {
            if (node is WMContainer { Path: not null } container) container.Path = Map(container.Path);
            if (node is WMLogo { Path: not null } logo) logo.Path = Map(logo.Path);
        }
        foreach (var font in WMTemplateFontReferences.Enumerate(canvas))
        {
            if (font.Read() is { } path) font.Write(Map(path));
        }
        return changed;
    }

    private void PublishChange(
        WMTemplateChangePhase phase,
        WMTemplateChangeKind kind,
        IEnumerable<string> nodeIds,
        string label,
        bool incrementRevision = true)
    {
        if (incrementRevision) revision++;
        Changed?.Invoke();
        DetailedChanged?.Invoke(new WMTemplateChangeSet(
            revision,
            phase,
            kind,
            nodeIds.Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
            label));
    }

    private static void AddNodeIds(
        ISet<string> destination,
        IEnumerable<string>? nodeIds)
    {
        if (nodeIds is null) return;
        foreach (var nodeId in nodeIds)
        {
            if (!string.IsNullOrWhiteSpace(nodeId))
                destination.Add(nodeId);
        }
    }

    private void ResetTransactionDetails()
    {
        transactionLabel = string.Empty;
        transactionKind = WMTemplateChangeKind.None;
        transactionPreviewRevision = null;
        transactionNodeIds.Clear();
    }

    private bool CommitCurrentSnapshot()
    {
        var snapshot = Snapshot.From(Draft);
        if (snapshot.IsEquivalentTo(history[historyIndex])) return false;

        if (historyIndex < history.Count - 1)
            history.RemoveRange(historyIndex + 1, history.Count - historyIndex - 1);

        history.Add(snapshot);
        historyIndex = history.Count - 1;
        if (history.Count > HistoryLimit)
        {
            history.RemoveAt(0);
            historyIndex--;
        }

        return true;
    }

    private void EnsureNoActiveTransaction()
    {
        if (transactionStart != null)
            throw new InvalidOperationException("请先提交或取消当前编辑事务。");
    }

    private static string Serialize(WMCanvas canvas) => Global.CanvasSerialize(canvas);

    private static WMCanvas Clone(WMCanvas source)
    {
        var copy = Global.ReadConfig(Global.CanvasSerialize(source));
        copy.Path = source.Path;
        copy.Exif = source.Exif.ToDictionary(
            pair => pair.Key,
            pair => new Dictionary<string, string>(pair.Value));
        CopyRuntimeGeometry(source, copy);
        return copy;
    }

    private static void CopyRuntimeGeometry(WMCanvas source, WMCanvas target)
    {
        var sourceControls = WMControlTree.Flatten(source).ToLookup(control => control.ID, StringComparer.Ordinal);
        foreach (var control in WMControlTree.Flatten(target))
        {
            if (sourceControls[control.ID].FirstOrDefault() is not { } runtime) continue;
            control.Width = runtime.Width;
            control.Height = runtime.Height;
            control.DesignX = runtime.DesignX;
            control.DesignY = runtime.DesignY;
        }
    }

    private sealed record Snapshot(
        string Json,
        string Path,
        Dictionary<string, Dictionary<string, string>> Exif,
        IReadOnlyList<ControlGeometry> Geometry)
    {
        public static Snapshot From(WMCanvas canvas) => new(
            Serialize(canvas),
            canvas.Path,
            canvas.Exif.ToDictionary(
                pair => pair.Key,
                pair => new Dictionary<string, string>(pair.Value)),
            WMControlTree.Flatten(canvas)
                .Select(control => new ControlGeometry(control.ID, control.Width, control.Height, control.DesignX, control.DesignY))
                .ToList());

        public bool Matches(WMCanvas canvas) => IsEquivalentTo(From(canvas));

        public bool IsEquivalentTo(Snapshot other) =>
            Json == other.Json
            && Path == other.Path
            && ExifEqual(Exif, other.Exif)
            && Geometry.SequenceEqual(other.Geometry);

        public WMCanvas Restore()
        {
            var canvas = Global.ReadConfig(Json);
            canvas.Path = Path;
            canvas.Exif = Exif.ToDictionary(
                pair => pair.Key,
                pair => new Dictionary<string, string>(pair.Value));
            var geometryById = Geometry.ToLookup(item => item.Id, StringComparer.Ordinal);
            foreach (var control in WMControlTree.Flatten(canvas))
            {
                if (geometryById[control.ID].FirstOrDefault() is not { } geometry) continue;
                control.Width = geometry.Width;
                control.Height = geometry.Height;
                control.DesignX = geometry.DesignX;
                control.DesignY = geometry.DesignY;
            }
            return canvas;
        }

        public Snapshot UpgradeLayout()
        {
            var canvas = Restore();
            return WMLayoutMigration.UpgradeInMemory(canvas) ? From(canvas) : this;
        }

        public WMTemplateEditorSnapshotState ToState() =>
            new(
                Json,
                Path,
                Exif.ToDictionary(
                    pair => pair.Key,
                    pair => new Dictionary<string, string>(pair.Value)),
                Geometry.Select(item => new WMTemplateControlGeometry(
                    item.Id,
                    item.Width,
                    item.Height,
                    item.DesignX,
                    item.DesignY)).ToArray());

        public static Snapshot FromState(WMTemplateEditorSnapshotState state) =>
            new(
                state.Json,
                state.Path,
                state.Exif.ToDictionary(
                    pair => pair.Key,
                    pair => new Dictionary<string, string>(pair.Value)),
                state.Geometry.Select(item => new ControlGeometry(
                    item.Id,
                    item.Width,
                    item.Height,
                    item.DesignX,
                    item.DesignY)).ToArray());

        private static bool ExifEqual(
            IReadOnlyDictionary<string, Dictionary<string, string>> left,
            IReadOnlyDictionary<string, Dictionary<string, string>> right) =>
            left.Count == right.Count
            && left.All(pair => right.TryGetValue(pair.Key, out var value)
                && pair.Value.Count == value.Count
                && pair.Value.All(inner => value.TryGetValue(inner.Key, out var innerValue) && inner.Value == innerValue));
    }

    private sealed record ControlGeometry(string Id, double Width, double Height, double DesignX, double DesignY);
}
