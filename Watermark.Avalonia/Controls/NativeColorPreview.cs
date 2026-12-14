using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Watermark.Avalonia.Rendering;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>A display adapter for the canonical controller's interactive presentation.</summary>
public sealed class NativeColorPreview : OpenGlControlBase, IDisposable
{
    private readonly IWMColorEngine engine;
    private readonly Queue<Readback> readbacks = [];
    private NativeColorGlRenderer? renderer;
    private NativeColorSource? source;
    private WMWorkspacePreviewPresentation? presentation;
    private string? appliedProgram, uploadedSource, histogramSignature;
    private bool disposed;
    private long attachment;
    private long displayFrames;
    public WMColorPreviewCapability? Capability { get; private set; }
    public NativeColorGlMetrics? Metrics => renderer?.Metrics;
    public bool HasFrame { get; private set; }
    public string? FrameProgramFingerprint { get; private set; }
    public event Action<WMColorPreviewCapability>? CapabilityChanged;
    public event Action<WMColorPreviewPerformanceSample>? PerformanceMeasured;
    public event Action? FrameChanged;
    public event Action<PhotoHistogramData?>? HistogramUpdated;

    public void Present(WMWorkspacePreviewPresentation? next, Func<string, NativeColorSource?> getSource)
    {
        if (disposed) return;
        var active = next is { Backend: WMInteractivePreviewBackend.NativeOpenGl, ColorProgram: not null, BaseUrl: not null };
        if (!active)
        {
            if (presentation is null) return;
            presentation = null; SetHasFrame(false); RequestNextFrameRendering(); return;
        }
        if (ReferenceEquals(presentation, next)) return;
        var sourceKey = !string.IsNullOrWhiteSpace(next!.LinearBasePath) ? "linear:" + next.LinearBasePath : next.BaseUrl!;
        if (HasFrame && presentation?.ColorProgram?.ProgramFingerprint == next.ColorProgram!.ProgramFingerprint && source?.Key == sourceKey)
        { presentation = next; return; }
        try
        {
            if (source?.Key != sourceKey)
            {
                source = !string.IsNullOrWhiteSpace(next.LinearBasePath) && File.Exists(next.LinearBasePath)
                    ? NativeColorSource.LoadCameraLinear(sourceKey, next.LinearBasePath)
                    : getSource(next.BaseUrl!);
                if (source is null) throw new InvalidOperationException("无法取得调色基础图。");
                SetHasFrame(false);
            }
            presentation = next; RequestNextFrameRendering();
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    public Task<byte[]> ValidateAsync(WMColorPreviewValidationRequest request, CancellationToken token = default)
    {
        Dispatcher.UIThread.VerifyAccess(); ObjectDisposedException.ThrowIf(disposed, this);
        if (token.IsCancellationRequested) return Task.FromCanceled<byte[]>(token);
        if (Capability is { Supported: false }) return Task.FromException<byte[]>(new PlatformNotSupportedException(Capability.Reason));
        var completion = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = token.Register(() => completion.TrySetCanceled(token));
        _ = completion.Task.ContinueWith(_ => registration.Dispose(), TaskScheduler.Default);
        readbacks.Enqueue(new(request, completion)); RequestNextFrameRendering(); return completion.Task;
    }

    public NativeColorPreview(IWMColorEngine engine) { this.engine = engine; Opacity = 0; }
    public NativeColorPreview() : this(new WMOcioColorEngine()) { }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e); attachment++; IsHitTestVisible = false;
        AutomationProperties.SetName(this, "实时调色预览"); WatchInitialization();
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible) WatchInitialization();
    }
    private async void WatchInitialization()
    {
        if (!IsEffectivelyVisible || Capability is not null || disposed) return;
        var generation = attachment; await Task.Delay(2000);
        if (!disposed && attachment == generation && Capability is null && IsEffectivelyVisible)
            Fail("当前图形后端没有提供 OpenGL 实时预览，使用 CPU 预览。");
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { attachment++; Capability = null; SetHasFrame(false); base.OnDetachedFromVisualTree(e); }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        if (disposed) return;
        try
        {
            var clock = Stopwatch.StartNew(); renderer = new NativeColorGlRenderer(gl, GlVersion);
            var validator = new WMColorPreviewValidator(engine); var request = validator.CreateRequest();
            var result = validator.Evaluate(request, renderer.Validate(request));
            if (result.Passed)
            {
                // Compile the common manual topology before advertising readiness,
                // rather than stalling the user's first slider interaction.
                var manual = validator.CreateRequest(new(), new());
                var manualResult = validator.Evaluate(manual, renderer.Validate(manual));
                if (!manualResult.Passed) result = manualResult;
            }
            var capability = new WMColorPreviewCapability(result.Passed, result.Reason, renderer.Maximum3DTextureSize,
                WMColorPipelineVersion.Current, true, renderer.Renderer, $"{renderer.Renderer}|{gl.Version}",
                result.AverageDeltaE, result.MaximumDeltaE, result.MaximumChannelError, WMInteractivePreviewBackend.NativeOpenGl);
            PublishCapability(capability); Performance("context-created", clock.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex) { Fail("OCIO GPU 校验失败：" + ex.Message); }
    }
    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var width = Math.Max(1, (int)(Bounds.Width * scaling)); var height = Math.Max(1, (int)(Bounds.Height * scaling));
        if (renderer is null) { gl.BindFramebuffer(0x8D40, fb); gl.ClearColor(0, 0, 0, 0); gl.Clear(0x4000); return; }
        if (disposed || Capability is not { Supported: true, Validated: true }) { renderer.Clear(fb, width, height); return; }
        try
        {
            while (readbacks.TryDequeue(out var readback))
            {
                if (readback.Completion.Task.IsCompleted) continue;
                try { readback.Completion.TrySetResult(renderer.Validate(readback.Request)); }
                catch (Exception ex) { readback.Completion.TrySetException(ex); }
                finally { appliedProgram = uploadedSource = null; }
            }
            if (presentation?.ColorProgram is not { } program || source is null) { renderer.Clear(fb, width, height); return; }
            var clock = Stopwatch.StartNew();
            if (uploadedSource != source.Key)
            {
                if (source.IsHalfFloat) renderer.SetSourceHalfFloat(source.Width, source.Height, source.HalfFloatRgba!);
                else renderer.SetSource(source.Width, source.Height, source.Rgba!);
                uploadedSource = source.Key;
                Performance("texture-upload", clock.Elapsed.TotalMilliseconds); clock.Restart();
            }
            if (appliedProgram != program.ProgramFingerprint)
            { renderer.SetProgram(program.GpuProgram); appliedProgram = program.ProgramFingerprint; }
            renderer.Draw(fb, width, height);
            if (HistogramUpdated is not null)
            {
                var nextSignature = $"{uploadedSource}|{appliedProgram}";
                if (nextSignature != histogramSignature)
                {
                    histogramSignature = nextSignature;
                    var sample = renderer.SampleHistogramRgba();
                    if (sample is not null)
                    {
                        var data = PhotoHistogramData.FromRgba(sample);
                        Dispatcher.UIThread.Post(() => { if (!disposed) HistogramUpdated?.Invoke(data); });
                    }
                }
            }
            displayFrames++;
            FrameProgramFingerprint = program.ProgramFingerprint; SetHasFrame(true);
            if (displayFrames == 1 || displayFrames % 60 == 0) Performance("frame", clock.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex) { renderer.Clear(fb, width, height); Fail(ex.Message); }
    }
    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        renderer?.Dispose(); renderer = null; appliedProgram = uploadedSource = histogramSignature = null; SetHasFrame(false);
        displayFrames = 0;
        while (readbacks.TryDequeue(out var pending)) pending.Completion.TrySetCanceled();
    }
    protected override void OnOpenGlLost()
    {
        renderer = null; appliedProgram = uploadedSource = histogramSignature = null;
        displayFrames = 0;
        Performance("context-lost", 0); Fail("OpenGL 上下文已丢失，使用 CPU 预览。");
    }
    private void PublishCapability(WMColorPreviewCapability capability)
    {
        Capability = capability;
        Dispatcher.UIThread.Post(() => { if (!disposed) CapabilityChanged?.Invoke(capability); });
        if (!capability.Supported)
            while (readbacks.TryDequeue(out var pending)) pending.Completion.TrySetException(new PlatformNotSupportedException(capability.Reason));
    }
    private void Fail(string reason)
    {
        presentation = null; SetHasFrame(false);
        PublishCapability(new(false, reason, PipelineVersion: WMColorPipelineVersion.Current, Validated: true, Backend: WMInteractivePreviewBackend.NativeOpenGl));
    }
    private void Performance(string stage, double duration) => PerformanceMeasured?.Invoke(new(stage, duration, Backend: WMInteractivePreviewBackend.NativeOpenGl));
    private void SetHasFrame(bool value)
    {
        if (HasFrame == value) return; HasFrame = value; if (!value) FrameProgramFingerprint = null;
        Dispatcher.UIThread.Post(() => { if (!disposed) { Opacity = HasFrame ? 1 : 0; FrameChanged?.Invoke(); } });
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; attachment++; source = null; presentation = null; SetHasFrame(false);
        while (readbacks.TryDequeue(out var pending)) pending.Completion.TrySetCanceled();
        // OpenGlControlBase releases driver objects in OnOpenGlDeinit with its context current.
    }
    private sealed record Readback(WMColorPreviewValidationRequest Request, TaskCompletionSource<byte[]> Completion);
}
