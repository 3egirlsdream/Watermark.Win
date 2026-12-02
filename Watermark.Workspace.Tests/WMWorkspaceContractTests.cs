using System.Text.Json;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMWorkspaceContractTests
{
    [Fact]
    public void EffectiveOperations_PrefersExplicitAssignments()
    {
        var legacy = Operation("legacy");
        var assigned = Operation("assigned");
        var transaction = new WMWorkspaceTransaction
        {
            Id = "transaction",
            Label = "模板",
            Operations = [legacy],
            Assignments = [new WMWorkspaceOperationAssignment(["media-a"], [assigned])],
            CreatedAtUtc = DateTime.UtcNow
        };

        Assert.Equal([assigned.Id], transaction.EffectiveOperations.Select(item => item.Id));
    }

    [Fact]
    public void AssignmentTargets_RoundTripWithoutInferringFromArtifacts()
    {
        var transaction = new WMWorkspaceTransaction
        {
            Id = "transaction",
            Label = "批量调色",
            Assignments = [new WMWorkspaceOperationAssignment(["media-a", "media-c"], [Operation("grade")])],
            CreatedAtUtc = DateTime.UtcNow
        };

        var restored = JsonSerializer.Deserialize<WMWorkspaceTransaction>(
            JsonSerializer.Serialize(transaction))!;

        Assert.Equal(["media-a", "media-c"], Assert.Single(restored.Assignments).MediaIds);
    }

    private static WMImageOperation Operation(string id) =>
        WMImageOperation.Create(
            WMImageOperationKind.ColorGrade,
            ["input"],
            [$"output-{id}"],
            new WMColorRecipe { Name = id });
}
