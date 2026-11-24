using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public enum WMAdminDashboardRangePreset { SevenDays, ThirtyDays, NinetyDays, ThisYear, Custom }
public enum WMAdminDashboardTab { Overview, Traffic, Content, Commerce }

/// <summary>Presentation state for the existing, read-only administrator dashboard service.</summary>
public sealed class WMAdminDashboardSession : IAsyncDisposable
{
    private readonly IWMAdminDashboardService service;
    private readonly Func<DateTime> today;
    private readonly object gate = new();
    private readonly HashSet<Task> pending = [];
    private CancellationTokenSource? latest;
    private long version;
    private bool active, disposed, startCleared, endCleared;
    public WMAdminDashboardSession(IWMAdminDashboardService service, Func<DateTime>? today = null)
    {
        this.service = service; this.today = today ?? (() => DateTime.UtcNow.AddHours(8).Date);
        EndDate = Today; StartDate = EndDate.AddDays(-29);
    }
    public event Action? Changed;
    public event Action<string>? Notice;
    public bool IsAuthorized => !disposed && service.IsAuthorized;
    public bool IsLoading { get; private set; }
    public DashboardOverview? Data { get; private set; }
    public WMAdminDashboardRangePreset Preset { get; private set; } = WMAdminDashboardRangePreset.ThirtyDays;
    public WMAdminDashboardTab Tab { get; private set; }
    public DateTime Today => today().Date;
    public DateTime StartDate { get; private set; }
    public DateTime EndDate { get; private set; }
    public DateTime? StartDateInput => startCleared ? null : StartDate;
    public DateTime? EndDateInput => endCleared ? null : EndDate;
    public int RangeDays => (EndDate - StartDate).Days + 1;
    public string? FilterError { get; private set; }
    public string? ErrorMessage { get; private set; }
    public Task ActivateAsync() { lock (gate) { if (disposed) return Task.CompletedTask; active = true; RefreshAuthorization(); return LoadAsync(); } }
    public void Deactivate() { lock (gate) { active = false; Cancel(); } }
    public void RefreshAuthorization()
    {
        lock (gate)
        {
            if (disposed) return;
            if (!IsAuthorized) { Cancel(); Data = null; ErrorMessage = null; }
            Changed?.Invoke();
        }
    }
    /// <summary>Discard statistics and in-flight results before changing the account that owns this view.</summary>
    public void ResetAuthorizationContext()
    {
        lock (gate)
        {
            if (disposed) return;
            Cancel(); Data = null; ErrorMessage = null; Changed?.Invoke();
        }
    }
    public void SelectTab(WMAdminDashboardTab tab)
    { if (!disposed && IsAuthorized) { Tab = tab; Changed?.Invoke(); } }
    public Task SelectPresetAsync(WMAdminDashboardRangePreset preset)
    {
        if (disposed || !IsAuthorized) return Task.CompletedTask;
        Preset = preset;
        if (preset == WMAdminDashboardRangePreset.Custom) { Changed?.Invoke(); return Task.CompletedTask; }
        startCleared = endCleared = false;
        EndDate = Today;
        StartDate = preset switch
        {
            WMAdminDashboardRangePreset.SevenDays => EndDate.AddDays(-6),
            WMAdminDashboardRangePreset.NinetyDays => EndDate.AddDays(-89),
            WMAdminDashboardRangePreset.ThisYear => new DateTime(EndDate.Year, 1, 1),
            _ => EndDate.AddDays(-29)
        };
        FilterError = null; return LoadAsync();
    }
    public Task ChangeDateAsync(bool start, DateTime? value, bool retainClearedInput = false)
    {
        if (disposed || !IsAuthorized) return Task.CompletedTask;
        Cancel(); Preset = WMAdminDashboardRangePreset.Custom;
        if (start) startCleared = retainClearedInput && value is null;
        else endCleared = retainClearedInput && value is null;
        if (value is null) { FilterError = "请选择有效日期"; Changed?.Invoke(); return Task.CompletedTask; }
        if (start) StartDate = value.Value.Date; else EndDate = value.Value.Date;
        FilterError = ValidateRange(); Changed?.Invoke();
        return FilterError is null ? LoadAsync() : Task.CompletedTask;
    }
    public Task LoadAsync(bool forceRefresh = false)
    {
        lock (gate)
        {
            if (disposed || !active || !IsAuthorized) { RefreshAuthorization(); return Task.CompletedTask; }
            FilterError = ValidateRange();
            if (FilterError is not null) { Changed?.Invoke(); return Task.CompletedTask; }
            Cancel(); var cancellation = new CancellationTokenSource(); latest = cancellation;
            var request = ++version; IsLoading = true; ErrorMessage = null; Changed?.Invoke();
            var task = LoadCoreAsync(StartDate, EndDate, forceRefresh, request, cancellation);
            pending.Add(task); _ = ObserveAsync(task); return task;
        }
    }
    private async Task LoadCoreAsync(DateTime start, DateTime end, bool force, long request, CancellationTokenSource cancellation)
    {
        try
        {
            var result = await service.LoadAsync(start, end, force, cancellation.Token).ConfigureAwait(false);
            lock (gate)
            {
                if (!CanPublish(request, cancellation)) return;
                if (result is not null) Data = result;
                else ErrorMessage = service.LastError ?? "服务端没有返回可用数据";
                if (ErrorMessage is not null && Data is not null) Notice?.Invoke(ErrorMessage);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            lock (gate) { if (CanPublish(request, cancellation)) { ErrorMessage = ex.Message; if (Data is not null) Notice?.Invoke(ex.Message); } }
        }
        finally
        {
            lock (gate)
            {
                if (!disposed && request == version)
                {
                    IsLoading = false;
                    if (!service.IsAuthorized) Data = null;
                    Changed?.Invoke();
                }
                if (ReferenceEquals(latest, cancellation)) latest = null; cancellation.Dispose();
            }
        }
    }
    private bool CanPublish(long request, CancellationTokenSource cancellation) =>
        !disposed && active && request == version && !cancellation.IsCancellationRequested && service.IsAuthorized;
    private string? ValidateRange() => startCleared || endCleared ? "请选择有效日期" : StartDate > EndDate ? "起始日期不能晚于结束日期"
        : EndDate > Today ? "结束日期不能晚于今天" : RangeDays > 366 ? "查询范围不能超过 366 天" : null;
    private void Cancel() { lock (gate) { ++version; latest?.Cancel(); IsLoading = false; } }
    private async Task ObserveAsync(Task task)
    { try { await task.ConfigureAwait(false); } finally { lock (gate) pending.Remove(task); } }
    public async ValueTask DisposeAsync()
    {
        Task[] tasks;
        lock (gate) { if (disposed) return; disposed = true; active = false; Cancel(); Data = null; tasks = pending.ToArray(); }
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }
}
