using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Themes.Fluent;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Rendering;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.GpuChecks;

internal static class Program
{
    [STAThread] public static void Main(string[] args)
    {
        var builder = AppBuilder.Configure<GpuCheckApplication>().UsePlatformDetect().LogToTrace();
        if (args.Contains("--software") && OperatingSystem.IsWindows())
            builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
        builder.StartWithClassicDesktopLifetime(args);
    }
}

/// <summary>Runs the production display adapter against a real driver; headless unit tests cannot prove this gate.</summary>
public sealed class GpuCheckApplication : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var engine = new WMOcioColorEngine(); var viewport = new NativeColorPreview(engine);
            var status = new TextBlock { Text = "正在校验原生 GPU…", Margin = new Thickness(12) };
            var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*") }; body.Children.Add(status); Grid.SetRow(viewport, 1); body.Children.Add(viewport);
            var window = new Window { Title = "轻影 · 原生 GPU 校验", Width = 800, Height = 600, Content = body };
            window.Opened += async (_, _) =>
            {
                var report = new Report(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                try
                {
                    await Until(() => viewport.Capability is not null, timeout.Token);
                    report.Capability = viewport.Capability;
                    if (desktop.Args?.Contains("--software") == true)
                    {
                        report.Mode = "SoftwareFallback";
                        Require(viewport.Capability is { Supported: false, Validated: true }, "软件图形模式不应启用 GPU。");
                        await CheckSoftwareAsync(viewport.Capability, engine, report, timeout.Token); status.Text = "CPU 回退校验通过";
                    }
                    else
                    {
                        Require(viewport.Capability is { Supported: true, Validated: true }, viewport.Capability?.Reason ?? "GPU 尚未初始化。");
                        await CheckAsync(viewport, body, engine, report, timeout.Token);
                        status.Text = $"校验通过 · {report.Cases.Count} 组像素 · 60 次动态调整 · 上下文重建";
                    }
                    report.Success = true;
                }
                catch (Exception ex) { report.Error = ex.ToString(); status.Text = "校验失败：" + ex.Message; }
                var args = desktop.Args ?? []; var outputIndex = Array.IndexOf(args, "--output");
                var output = Path.GetFullPath(outputIndex >= 0 && outputIndex + 1 < args.Length ? args[outputIndex + 1] : "artifacts/test-results/native-gpu-checks.json");
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                await File.WriteAllTextAsync(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } }));
                Environment.ExitCode = report.Success ? 0 : 1;
                if (!args.Contains("--keep-open")) { window.Close(); desktop.Shutdown(Environment.ExitCode); }
            };
            window.Closed += (_, _) => viewport.Dispose(); desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task CheckSoftwareAsync(WMColorPreviewCapability capability, IWMColorEngine engine, Report report, CancellationToken token)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-native-gpu-checks", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "source.png"); using (var bitmap = new SKBitmap(64, 32))
            {
                bitmap.Erase(new SKColor(60, 90, 130)); using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray());
            }
            await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions")); await host.CreateAsync(token);
            await host.Controller.ImportMediaAsync([new WMPhotoImportSource("source.png", _ => Task.FromResult<Stream>(File.OpenRead(path)))], token);
            await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade, token); await host.Controller.SetColorPreviewCapabilityAsync(capability, token);
            var previous = host.Controller.State.PreviewUrl; using var sourceStream = host.Surfaces.OpenRead(previous!); using var sourceBitmap = new Bitmap(sourceStream!); var source = NativeColorSource.Capture("source", sourceBitmap);
            var grade = new WMColorGradeSettings { Exposure = .75f };
            using var processor = engine.CreateProcessor(new(), new(grade)); var expected = Request(source.Rgba, source.Width, source.Height, processor, engine);
            var before = host.Metrics.Snapshot(); await host.Controller.UpdateColorDraftAsync(new() { Grade = grade }, token);
            await Until(() => host.Controller.State.PreviewUrl != previous && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady, token);
            Require(host.Controller.State.PreviewPresentation.Backend == WMInteractivePreviewBackend.CpuSkia && host.Controller.State.PreviewPresentation.ColorProgram is null, "GPU 失效后没有回退共享 CPU 预览。");
            foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
                Require(host.Metrics.Snapshot().Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage) == 1, "软件回退重复执行 " + stage);
            using var actualStream = host.Surfaces.OpenRead(host.Controller.State.PreviewUrl!); using var actualBitmap = new Bitmap(actualStream!);
            var actual = NativeColorSource.Capture("actual", actualBitmap); var result = new WMColorPreviewValidator(engine).Evaluate(expected, actual.Rgba);
            report.Cases.Add(new("软件图形后端的共享 CPU 预览", result, 0)); Require(result.Passed, result.Reason ?? "CPU 回退像素不同。");
            report.SoftwareFallbackVerified = true;
        }
        finally { DeleteTestRoot(root); }
    }

    private static async Task CheckAsync(NativeColorPreview viewport, Grid body, WMOcioColorEngine engine, Report report, CancellationToken token)
    {
        var validator = new WMColorPreviewValidator(engine); var chart = validator.CreateRequest();
        using (var common = engine.CreateProcessor(new(), new(new())))
        {
            var initial = viewport.Metrics!; double? firstFrame = null;
            void Measure(WMColorPreviewPerformanceSample sample) { if (sample.Stage == "frame") firstFrame ??= sample.DurationMilliseconds; }
            viewport.PerformanceMeasured += Measure;
            viewport.Present(Presentation("first-manual", engine.CreateGpuProgram(common)) with { BaseUrl = "warm-chart" }, key => new(key, chart.Width, chart.Height, chart.SourceRgba));
            await Until(() => viewport.FrameProgramFingerprint == "first-manual", token);
            viewport.PerformanceMeasured -= Measure;
            Require(viewport.Metrics!.ShaderCompiles == initial.ShaderCompiles, "首次手动调色重新编译了已预热的 Shader。");
            report.FirstManualFrameMilliseconds = firstFrame;
        }
        await Compare("自动匹配＋残差 LUT＋八组 HSL＋RGB 曲线", chart);
        using (var compiler = new WMColorPipelineCompiler(new WMColorLookMapper(), new WMColorAnalysisService(), engine))
        {
            var target = new WMImageArtifact { Id = "film-chart", FilePath = "film-chart" };
            var films = WMFilmLooks.CreatePresets();
            foreach (var film in new[] { films[0], films[1], films[0] })
            {
                var compiled = await compiler.CompileAsync(target, film, token);
                var expected = validator.CreateRequest(new(ReferenceLut: WMFilmLooks.ResolveLut(film.FilmLookId, null)), film.Grade);
                await Compare(film.Name, expected with { Program = compiled.GpuProgram });
            }
        }
        using var processor = engine.CreateProcessor(new(), new(new()));
        var hsl = new WMColorGradeSettings();
        foreach (var (band, i) in Enum.GetValues<WMHslBand>().Select((band, index) => (band, index))) hsl.Hsl[band] = new() { Hue = i % 2 == 0 ? 24 : -24, Saturation = 32, Luminance = -18 };
        var cases = new (string Name, WMColorGradeSettings Grade)[]
        {
            ("恒等", new()), ("曝光／白平衡", new() { Exposure = 1.25f, Contrast = 25, Saturation = 12, Temperature = -24, Tint = 8 }),
            ("暗部／高光", new() { Exposure = -1.75f, Highlights = -80, Shadows = 70, Blacks = -30, Whites = 25, Vibrance = 80 }),
            ("曲线", new() { MasterCurve = [new() { X = 0, Y = .03f }, new() { X = .3f, Y = .2f }, new() { X = .7f, Y = .85f }, new() { X = 1, Y = 1 }] }), ("八组 HSL", hsl)
        };
        foreach (var item in cases)
        {
            item.Grade.Normalize(); engine.Update(processor, new(item.Grade));
            await Compare(item.Name, Request(chart.SourceRgba, chart.Width, chart.Height, processor, engine));
        }
        var alpha = chart.SourceRgba.ToArray(); for (var i = 3; i < alpha.Length; i += 4) alpha[i] = (byte)((i / 4 % 4) * 85);
        await Compare("非预乘 Alpha", Request(alpha, chart.Width, chart.Height, processor, engine));

        engine.Update(processor, new(new()));
        var sourceCopies = 0; var first = Presentation("first", engine.CreateGpuProgram(processor));
        using var sourceBitmap = BitmapFromRgba(chart.SourceRgba, chart.Width, chart.Height);
        NativeColorSource? Source(string key) { sourceCopies++; return NativeColorSource.Capture(key, sourceBitmap); }
        viewport.Present(first, Source); await Until(() => viewport.FrameProgramFingerprint == "first", token);
        var baseline = viewport.Metrics!;
        for (var i = 0; i < 60; i++)
        {
            engine.Update(processor, new(new() { Exposure = i / 80f, Contrast = 12 }));
            var key = "dynamic-" + i; viewport.Present(Presentation(key, engine.CreateGpuProgram(processor)), Source);
            await Until(() => viewport.FrameProgramFingerprint == key, token);
        }
        var after = viewport.Metrics!; report.DynamicBefore = baseline; report.DynamicAfter = after;
        Require(sourceCopies == 1, "连续拖动重复读取了基础图像素。");
        Require(after.SourceUploads == baseline.SourceUploads && after.ShaderCompiles == baseline.ShaderCompiles && after.TextureAllocations == baseline.TextureAllocations,
            "连续拖动重新上传了基础图、编译了 Shader 或分配了纹理。");
        Require(after.Frames - baseline.Frames >= 60 && after.TextureUpdates > baseline.TextureUpdates && after.UniformUpdates > baseline.UniformUpdates, "动态参数没有绘制到 GPU。");
        var unchanged = Presentation("dynamic-59", engine.CreateGpuProgram(processor));
        for (var i = 0; i < 40; i++) viewport.Present(unchanged with { Version = i + 2, StableUrl = "stable-" + i }, Source);
        await Task.Delay(100, token);
        Require(viewport.Metrics == after, "相同像素的 UI 刷新重复执行了 GPU 绘制或上传。");
        report.UnchangedRefreshesReusedFrame = true;
        var contexts = 0; viewport.PerformanceMeasured += sample => { if (sample.Stage == "context-created") contexts++; };
        viewport.IsVisible = false;
        await Task.Delay(100, token);
        viewport.IsVisible = true;
        viewport.Present(unchanged, Source);
        viewport.RequestNextFrameRendering();
        await Until(() => contexts > 0 || viewport.Metrics is { } metrics && metrics.Frames > after.Frames, token);
        Require(contexts == 0 && viewport.HasFrame && sourceCopies == 1 &&
            viewport.Metrics!.TextureAllocations == after.TextureAllocations && viewport.Metrics.SourceUploads == after.SourceUploads,
            "原图对比结束时重新创建了上下文、分配了纹理或上传了基础图。");
        body.Children.Remove(viewport); await Task.Delay(100, token); body.Children.Add(viewport);
        await Until(() => contexts > 0 && viewport.HasFrame && viewport.Capability is { Supported: true, Validated: true }, token);
        report.ContextRecreated = true;
        await CheckCanonicalBaseAsync(viewport, report, token);

        async Task Compare(string name, WMColorPreviewValidationRequest request)
        {
            var actual = await viewport.ValidateAsync(request, token); var result = validator.Evaluate(request, actual);
            var alphaError = Enumerable.Range(0, request.Width * request.Height).Max(i => Math.Abs(actual[i * 4 + 3] - request.ExpectedRgba[i * 4 + 3]));
            report.Cases.Add(new(name, result, alphaError)); Require(result.Passed && alphaError == 0, name + "：" + (result.Reason ?? "Alpha 不一致。"));
        }
    }

    private static async Task CheckCanonicalBaseAsync(NativeColorPreview viewport, Report report, CancellationToken token)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-native-gpu-checks", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            using var pixels = new SKBitmap(160, 80);
            for (var y = 0; y < pixels.Height; y++) for (var x = 0; x < pixels.Width; x++) pixels.SetPixel(x, y, new((byte)(x + 30), (byte)(y * 2), (byte)(220 - x)));
            var source = Path.Combine(root, "source.png"); using (var image = SKImage.FromBitmap(pixels)) using (var data = image.Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(source, data.ToArray());
            using var reference = pixels.Copy(); reference.Erase(new SKColor(120, 160, 205));
            var profile = new WMColorAnalysisService().Analyze(reference);
            await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions")); await host.CreateAsync(token);
            await host.Controller.ImportMediaAsync([new WMPhotoImportSource("source.png", _ => Task.FromResult<Stream>(File.OpenRead(source)))], token);
            await host.Controller.BeginCropEditAsync(token); await host.Controller.UpdateCropDraftAsync(new() { VisibleWidth = .75, VisibleHeight = .75, AspectPreset = WMCropAspectPreset.Free }, token);
            await host.Controller.CommitCropDraftAsync(token);
            var canvas = new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary }, ImageProperties = new WMImage { Show = true } }; WMPosterAssetSlots.EnsurePrimary(canvas);
            var line = new WMLine { ID = "LINE", Thickness = 24, Color = "#EE3311FF", Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(0), Top = WMStyleLength.Percent(30), Width = WMStyleLength.Percent(90) } }; canvas.Children.Add(line);
            foreach (var color in new[] { "#EE3311FF", "#11CC44FF" })
            {
                line.Color = color; await host.Controller.CommitTemplateAsync(new(canvas.ID, Global.CanvasSerialize(canvas)), WMApplyScope.Current, token);
                await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade, token); await host.Controller.SetColorPreviewCapabilityAsync(viewport.Capability!, token);
                var previous = host.Controller.State.PreviewPresentation.Version;
                var recipe = new WMColorRecipe { ReferenceProfile = profile, ReferenceMapping = new() { Enabled = true, IsConfigured = true, Strength = .75f }, Grade = new() { Exposure = .2f, Tint = 4 } };
                await host.Controller.UpdateColorDraftAsync(recipe, token);
                await Until(() => host.Controller.State.PreviewPresentation.ColorProgram is not null && host.Controller.State.PreviewPresentation.Version > previous, token);
                var presentation = host.Controller.State.PreviewPresentation;
                using var baseStream = host.Surfaces.OpenRead(presentation.BaseUrl!); using var baseBitmap = new Bitmap(baseStream!); var upload = NativeColorSource.Capture(presentation.BaseUrl!, baseBitmap);
                await host.Controller.CommitColorDraftAsync(WMApplyScope.Current, token);
                using var expectedStream = host.Surfaces.OpenRead(host.Controller.State.PreviewUrl!); using var expectedBitmap = new Bitmap(expectedStream!); var expected = NativeColorSource.Capture("expected", expectedBitmap);
                Require((upload.Width, upload.Height) == (expected.Width, expected.Height), "GPU 与 CPU 的模板尺寸不同。");
                var request = new WMColorPreviewValidationRequest(upload.Width, upload.Height, upload.Rgba, expected.Rgba, presentation.ColorProgram!.GpuProgram);
                var actual = await viewport.ValidateAsync(request, token); var result = new WMColorPreviewValidator(host.ColorEngine).Evaluate(request, actual);
                var alphaError = Enumerable.Range(0, upload.Width * upload.Height).Max(i => Math.Abs(actual[i * 4 + 3] - expected.Rgba[i * 4 + 3]));
                report.Cases.Add(new("裁切＋模板＋参考图 " + color, result, alphaError)); Require(result.Passed && alphaError == 0, result.Reason ?? "共享产物校验失败。");
                if (color == "#EE3311FF")
                {
                    using var wrongCompiler = new WMColorPipelineCompiler(new WMColorLookMapper(), new WMColorAnalysisService(), host.ColorEngine);
                    var wrongProgram = await wrongCompiler.CompileAsync(host.Controller.State.CurrentMedia!.Artifact, recipe, token);
                    var wrongRequest = request with { Program = wrongProgram.GpuProgram };
                    var wrongResult = new WMColorPreviewValidator(host.ColorEngine).Evaluate(wrongRequest, await viewport.ValidateAsync(wrongRequest, token));
                    report.RejectedWrongBases.Add(new("红色模板回归样本：拒绝原代理图分析", wrongResult, 0));
                    Require(!wrongResult.Passed, "测试图未能识别错误的原代理图分析路径。");
                }
                viewport.Present(presentation, _ => upload); await Until(() => viewport.FrameProgramFingerprint == presentation.ColorProgram.ProgramFingerprint, token);
            }
        }
        finally
        {
            DeleteTestRoot(root);
        }
    }
    private static WMWorkspacePreviewPresentation Presentation(string key, WMColorGpuProgram program) => new(1, "chart", "chart", null, new(WMColorPipelineVersion.Current, key, program), WMInteractivePreviewBackend.NativeOpenGl, false, null);
    private static WMColorPreviewValidationRequest Request(byte[] rgba, int width, int height, WMColorProcessorLease processor, IWMColorEngine engine)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul, SKColorSpace.CreateSrgb()));
        Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length); engine.Apply(processor, bitmap);
        var expected = new byte[rgba.Length]; Marshal.Copy(bitmap.GetPixels(), expected, 0, expected.Length);
        return new(width, height, rgba, expected, engine.CreateGpuProgram(processor));
    }
    private static Bitmap BitmapFromRgba(byte[] rgba, int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul)); Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
        using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); using var stream = new MemoryStream(data.ToArray()); return new Bitmap(stream);
    }
    private static async Task Until(Func<bool> condition, CancellationToken token) { while (!condition()) await Task.Delay(10, token); }
    private static void Require(bool condition, string error) { if (!condition) throw new InvalidOperationException(error); }
    private static void DeleteTestRoot(string root)
    {
        var absolute = Path.GetFullPath(root); var prefix = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "watermark-native-gpu-checks")) + Path.DirectorySeparatorChar;
        Require(absolute.StartsWith(prefix, StringComparison.OrdinalIgnoreCase), "测试清理路径越界。");
        if (Directory.Exists(absolute)) Directory.Delete(absolute, true);
    }
    private sealed class Report
    {
        public bool Success { get; set; }
        public string Mode { get; set; } = "Gpu";
        public string? Error { get; set; }
        public WMColorPreviewCapability? Capability { get; set; }
        public List<Case> Cases { get; } = [];
        public List<Case> RejectedWrongBases { get; } = [];
        public NativeColorGlMetrics? DynamicBefore { get; set; }
        public NativeColorGlMetrics? DynamicAfter { get; set; }
        public bool ContextRecreated { get; set; }
        public double? FirstManualFrameMilliseconds { get; set; }
        public bool SoftwareFallbackVerified { get; set; }
        public bool UnchangedRefreshesReusedFrame { get; set; }
    }
    private sealed record Case(string Name, WMColorPreviewValidationResult Result, int MaximumAlphaError);
}
