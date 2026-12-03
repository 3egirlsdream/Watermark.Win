using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using System.Security.Cryptography;
using System.Diagnostics;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

[CollectionDefinition(nameof(FontLifetimeTestCollection), DisableParallelization = true)]
public sealed class FontLifetimeTestCollection
{
}

[Collection(nameof(FontLifetimeTestCollection))]
public sealed class NativeFontLifetimeTests
{
    [Fact]
    [Trait("Platform", "Windows")]
    public async Task EmbeddedWindowsMiSans_ReusesBundledFacesAcrossUiAliasesAndWeights()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var measured = await NativeCssFontMetricsTests.Measure(400, "embedded-windows");
        var sample = measured.RootElement;
        Assert.Equal(WindowsUiFont.Name, sample.GetProperty("defaultFamily").GetString());
        Assert.Equal(new[] { "MiSans-Bold.ttf", "MiSans-Medium.ttf", "MiSans-Regular.ttf", "MiSans-Semibold.ttf" },
            sample.GetProperty("files").EnumerateArray().Select(file => file.GetString()));
        Assert.Equal(new[] { 400, 500, 600, 700 },
            sample.GetProperty("faces").EnumerateArray().Select(face => face.GetProperty("weight").GetInt32()));
        Assert.All(sample.GetProperty("faces").EnumerateArray(), face =>
        {
            Assert.Contains("MiSans", face.GetProperty("family").GetString());
            Assert.True(face.GetProperty("hasCjkGlyph").GetBoolean());
        });
        Assert.True(sample.GetProperty("reusesFaces").GetBoolean());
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
