using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Platform;
using System.Security.Cryptography;
using System.Diagnostics;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

// The separate headless application uses the process-wide Avalonia dispatcher.
[CollectionDefinition(nameof(WindowsUiFontTestCollection), DisableParallelization = true)]
public sealed class WindowsUiFontTestCollection
{
}

[Collection(nameof(WindowsUiFontTestCollection))]
public sealed class NativeFontLifetimeTests
{
    [Fact]
    public async Task EmbeddedWindowsMiSans_ReusesBundledFacesAcrossUiAliasesAndWeights()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var session = HeadlessUnitTestSession.StartNew(typeof(MiSansTestApp));
        await session.Dispatch(() =>
        {
            var source = new Uri($"avares://{typeof(App).Assembly.GetName().Name}/Assets/WindowsFonts");
            Assert.Equal(
                new[] { "MiSans-Bold.ttf", "MiSans-Medium.ttf", "MiSans-Regular.ttf", "MiSans-Semibold.ttf" },
                AssetLoader.GetAssets(source, null).Select(uri => Path.GetFileName(uri.AbsolutePath)).Order());

            var manager = FontManager.Current;
            Assert.Equal(WindowsUiFont.Family, manager.DefaultFontFamily);
            var regular = Resolve(FontFamily.Default, FontWeight.Normal);
            var medium = Resolve(FontFamily.Default, FontWeight.Medium);
            var semibold = Resolve(FontFamily.Default, FontWeight.SemiBold);
            var bold = Resolve(FontFamily.Default, FontWeight.Bold);
            Assert.Equal(FontWeight.Normal, regular.Weight);
            Assert.Equal(FontWeight.Medium, medium.Weight);
            Assert.Equal(FontWeight.SemiBold, semibold.Weight);
            Assert.Equal(FontWeight.Bold, bold.Weight);
            Assert.All(new[] { regular, medium, semibold, bold }, face =>
            {
                Assert.Contains("MiSans", face.FamilyName);
                Assert.True(face.TryGetGlyph('影', out _));
            });

            FontFamily legacy = new("MiSans, OPPO Sans, Segoe UI");
            for (var i = 0; i < 128; i++)
            {
                Assert.Same(regular, Resolve(StudioTheme.UiFont, FontWeight.Normal));
                Assert.Same(medium, Resolve(legacy, FontWeight.Medium));
                Assert.Same(semibold, Resolve(StudioTheme.UiFont, (FontWeight)550));
                var weighted = NativeCssFontWeight.SystemTypeface(legacy, (FontWeight)(650 + i));
                Assert.Equal(WindowsUiFont.Family, weighted.FontFamily);
                Assert.Same(bold, Resolve(weighted.FontFamily, weighted.Weight));
            }

            IGlyphTypeface Resolve(FontFamily font, FontWeight weight)
            {
                Assert.True(manager.TryGetGlyphTypeface(new Typeface(font, weight: weight), out var face));
                return face;
            }
        }, CancellationToken.None);
    }

    public static class MiSansTestApp
    {
        public static AppBuilder BuildAvaloniaApp()
        {
            var builder = TestApp.BuildAvaloniaApp();
            return OperatingSystem.IsWindows() ? WindowsUiFonts.Configure(builder) : builder;
        }
    }

    [Fact]
    public async Task ProductionFontBackend_CompletesRealStreamReadsUnderNativeTransitionGcStress()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "font-lifetime-probe");
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Avalonia.Skia.dll"))),
            SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, "Avalonia.Skia.dll"))));
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.Combine(directory, "Watermark.FontLifetime.Probe.dll"));
        start.Environment["DOTNET_GCStress"] = "0x2";
        start.Environment["DOTNET_ReadyToRun"] = "0";
        start.Environment["DOTNET_TieredCompilation"] = "0";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await process.WaitForExitAsync(timeout.Token); }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
        var log = await output + await error;
        var reports = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/test-results/font-lifetime"));
        Directory.CreateDirectory(reports);
        File.WriteAllText(Path.Combine(reports, "native-transition-gc-stress.log"), log);
        Assert.True(process.ExitCode == 0, log);
        Assert.Contains("FONT-LIFETIME-PASS iterations=512", log);
        Assert.Contains("GCStress=0x2", log);
    }

    [AvaloniaTheory]
    [InlineData("Microsoft YaHei UI,PingFang SC,sans-serif", false)]
    [InlineData("Arial,sans-serif", false)]
    [InlineData("Microsoft YaHei UI,PingFang SC,sans-serif", true)]
    [InlineData("Arial,sans-serif", true)]
    public async Task CachedUiFont_StreamRemainsValidDuringConcurrentCollection(string families, bool synthetic)
    {
        var requested = new Typeface(new FontFamily(families), FontStyle.Normal,
            synthetic ? FontWeight.ExtraBold : FontWeight.Normal);
        if (synthetic)
            Assert.True(FontManager.Current.TryMatchCharacter(families.StartsWith("Arial") ? 'A' : '字',
                requested.Style, requested.Weight, requested.Stretch, requested.FontFamily, null, out requested));
        Assert.True(FontManager.Current.TryGetGlyphTypeface(requested, out var glyph));
        // The stream interface is internal to Avalonia, so exercise the concrete implementation.
        var read = glyph.GetType().GetMethod("TryGetStream");
        Assert.NotNull(read);
        long streamLength = 0;
        byte[] Fingerprint()
        {
            object?[] output = [null];
            Assert.True((bool)read.Invoke(glyph, output)!);
            using var stream = Assert.IsAssignableFrom<Stream>(output[0]);
            Assert.True(stream.Length > 128);
            streamLength = stream.Length;
            return SHA256.HashData(stream);
        }
        var expected = Fingerprint();
        using var stop = new CancellationTokenSource();
        var collections = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pressure = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                Interlocked.Increment(ref collections);
                started.TrySetResult();
                Thread.Sleep(1);
            }
        });
        try
        {
            await started.Task;
            for (var index = 0; index < 32; index++) Assert.Equal(expected, Fingerprint());
        }
        finally
        {
            stop.Cancel();
            await pressure;
        }
        Assert.True(collections > 0);
        Assert.NotEqual((ushort)0, glyph.GetGlyph('A'));
        var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/test-results/font-lifetime"));
        Directory.CreateDirectory(directory);
        var report = new
        {
            requested = families, synthetic, actual = glyph.FamilyName, weight = glyph.Weight,
            streamLength, iterations = 32, collections, hash = Convert.ToHexString(expected)
        };
        File.WriteAllText(Path.Combine(directory, (families.StartsWith("Arial") ? "latin" : "cjk") + "-" + synthetic + ".json"),
            System.Text.Json.JsonSerializer.Serialize(report));
    }
}
