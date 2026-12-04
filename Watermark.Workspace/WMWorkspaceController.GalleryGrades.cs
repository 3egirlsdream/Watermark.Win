#nullable enable
using System.Text.Json;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public sealed partial class WMWorkspaceController
{
    // Gallery sessions contain their own color transactions. Reuse the committed operation
    // payload for persistence, including after undo, without reading pixels or serializing drafts.
    public IReadOnlyDictionary<string, string> GetGalleryColorAssignments()
    {
        var snapshots = new Dictionary<string, string>(StringComparer.Ordinal);
        lock (gate)
        {
            if (watermarkOnly || session?.Mode != WMWorkspaceMode.ColorGrade) return snapshots;
            foreach (var transaction in session.Transactions.Take(session.HistoryCursor))
            foreach (var assignment in transaction.Assignments)
            foreach (var operation in assignment.Operations.Where(op => op.Kind == WMImageOperationKind.ColorGrade))
            foreach (var id in assignment.MediaIds)
                snapshots[id] = operation.ParametersJson;
        }
        return snapshots;
    }

    public Task RestoreGalleryColorAssignmentsAsync(IReadOnlyDictionary<string, string> recipes,
        CancellationToken cancellationToken = default)
    {
        if (recipes.Count == 0 || watermarkOnly) return Task.CompletedTask;
        return RunDurableCommandAsync(async context =>
        {
            var current = context.Session;
            if (current.Mode != WMWorkspaceMode.ColorGrade) return;
            var assignments = new List<WMWorkspaceOperationAssignment>();
            foreach (var group in current.Media.Where(m => recipes.ContainsKey(m.Id)).GroupBy(m => recipes[m.Id]))
            {
                var recipe = JsonSerializer.Deserialize(group.Key, WMImageJsonContext.Default.WMColorRecipe)
                    ?? throw new InvalidDataException("图库中的调色配方为空。");
                var inputs = group.Select(m => ResolveArtifact(current, m).Id).ToArray();
                var op = WMImageOperation.Create(WMImageOperationKind.ColorGrade, inputs,
                    inputs.Select(_ => Guid.NewGuid().ToString("N")), recipe, WMImageJsonContext.Default.WMColorRecipe);
                assignments.Add(new(group.Select(m => m.Id).ToArray(), [op]));
            }
            if (assignments.Count == 0) return;
            var transaction = new WMWorkspaceTransaction
            {
                Id = Guid.NewGuid().ToString("N"), Label = "恢复图库调色", Assignments = assignments,
                AddedMediaIds = [], RemovedMediaIds = [], CreatedAtUtc = DateTime.UtcNow
            };
            var transactions = current.Transactions.Take(current.HistoryCursor).Append(transaction).ToArray();
            var updated = NextRevision(MaterializeAtCursor(current with { Transactions = transactions }, transactions.Length));
            var intent = CommitSession(context.Epoch, updated, clearColorDraft: true, s => ProjectCommittedPhotos(s, updated));
            await PersistAndPreviewAsync(updated, context.Epoch, intent, context.Token).ConfigureAwait(false);
        }, cancellationToken);
    }
}
