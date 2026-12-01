#nullable enable

using Microsoft.JSInterop;

namespace Watermark.Razor.Workspace;

/// <summary>
/// Owns every Blob URL created by a workspace scope. Publishing is a
/// generation-aware compare-and-swap: a late producer may revoke only its own
/// candidate and can never replace or release a newer owner generation.
/// </summary>
public sealed class WMObjectUrlRegistry : IWMObjectUrlRegistry
{
    private readonly IWMObjectUrlBackend backend;
    private readonly IWMWorkspacePerformanceCounters metrics;

    public WMObjectUrlRegistry(IJSRuntime jsRuntime, IWMWorkspacePerformanceCounters metrics)
        : this(new WMJavaScriptObjectUrlBackend(jsRuntime), metrics) { }

    public WMObjectUrlRegistry(IWMObjectUrlBackend backend, IWMWorkspacePerformanceCounters metrics)
    {
        this.backend = backend;
        this.metrics = metrics;
    }
    private readonly object gate = new();
    private readonly Dictionary<string, WMObjectUrlLease> leases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> requestedGenerations = new(StringComparer.Ordinal);
    private long generation;
    private int pendingPublishes;
    private TaskCompletionSource? publishesDrained;
    private bool disposed;

    public int ActiveLeaseCount
    {
        get
        {
            lock (gate) return leases.Count;
        }
    }

    public ValueTask<WMObjectUrlLease?> PublishAsync(
        string ownerKey,
        long ownerVersion,
        Stream content,
        string mimeType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanRead) throw new ArgumentException("Blob 内容流不可读。", nameof(content));
        return PublishCoreAsync(ownerKey, ownerVersion, mimeType,
            (type, token) => backend.CreateAsync(content, type, token), cancellationToken);
    }

    public ValueTask<WMObjectUrlLease?> PublishFileAsync(
        string ownerKey, long ownerVersion, string path, string mimeType, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return PublishCoreAsync(ownerKey, ownerVersion, mimeType,
            (type, token) => backend.CreateFileAsync(path, type, token), cancellationToken);
    }

    private async ValueTask<WMObjectUrlLease?> PublishCoreAsync(
        string ownerKey, long ownerVersion, string mimeType,
        Func<string, CancellationToken, ValueTask<string>> create, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        if (ownerVersion < 0) throw new ArgumentOutOfRangeException(nameof(ownerVersion));

        long candidateGeneration;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (leases.TryGetValue(ownerKey, out var current) && ownerVersion < current.OwnerVersion)
                return null;

            candidateGeneration = ++generation;
            requestedGenerations[ownerKey] = candidateGeneration;
            pendingPublishes++;
            publishesDrained ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        string? candidateUrl = null;
        try
        {
            using (metrics.Measure(WMWorkspaceMetricStage.BlobCreate))
            {
                candidateUrl = await create(
                    string.IsNullOrWhiteSpace(mimeType) ? "application/octet-stream" : mimeType,
                    cancellationToken).ConfigureAwait(false);
            }

            WMObjectUrlLease? previous = null;
            WMObjectUrlLease? published = null;
            lock (gate)
            {
                var isLatestRequest = requestedGenerations.TryGetValue(ownerKey, out var requested)
                                      && requested == candidateGeneration;
                var isNewEnough = !leases.TryGetValue(ownerKey, out var current)
                                  || ownerVersion >= current.OwnerVersion;
                if (!disposed && isLatestRequest && isNewEnough)
                {
                    previous = current;
                    published = new WMObjectUrlLease(ownerKey, ownerVersion, candidateUrl, candidateGeneration);
                    leases[ownerKey] = published;
                }
            }

            if (published is null)
            {
                await RevokeAsync(candidateUrl).ConfigureAwait(false);
                return null;
            }

            if (previous is not null && previous.Generation != published.Generation)
                await RevokeAsync(previous.Url).ConfigureAwait(false);
            return published;
        }
        catch
        {
            if (!string.IsNullOrWhiteSpace(candidateUrl))
                await RevokeAsync(candidateUrl).ConfigureAwait(false);
            throw;
        }
        finally
        {
            TaskCompletionSource? drained = null;
            lock (gate)
            {
                // Older in-flight requests also lose if the newer request has already finished.
                if (requestedGenerations.TryGetValue(ownerKey, out var requested) && requested == candidateGeneration)
                    requestedGenerations.Remove(ownerKey);
                pendingPublishes--;
                if (pendingPublishes == 0)
                {
                    drained = publishesDrained;
                    publishesDrained = null;
                }
            }
            drained?.TrySetResult();
        }
    }

    public async ValueTask ReleaseAsync(WMObjectUrlLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var shouldRevoke = false;
        lock (gate)
        {
            if (leases.TryGetValue(lease.OwnerKey, out var current)
                && current.Generation == lease.Generation)
            {
                leases.Remove(lease.OwnerKey);
                shouldRevoke = true;
            }
        }
        if (shouldRevoke) await RevokeAsync(lease.Url).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        WMObjectUrlLease[] snapshot;
        Task waitForPublishes;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            snapshot = leases.Values.ToArray();
            leases.Clear();
            requestedGenerations.Clear();
            waitForPublishes = pendingPublishes == 0
                ? Task.CompletedTask
                : publishesDrained?.Task ?? Task.CompletedTask;
        }

        await waitForPublishes.ConfigureAwait(false);
        foreach (var lease in snapshot)
            await RevokeAsync(lease.Url).ConfigureAwait(false);
    }

    private async Task RevokeAsync(string url)
    {
        try { await backend.RevokeAsync(url); }
        catch (JSDisconnectedException) { }
        catch (TaskCanceledException) { }
    }
}
