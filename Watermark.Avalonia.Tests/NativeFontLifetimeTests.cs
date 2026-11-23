using Avalonia.Headless.XUnit;
using Avalonia.Media;
using System.Security.Cryptography;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeFontLifetimeTests
{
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
