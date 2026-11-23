using System.Reflection;
using System.Security.Cryptography;
using Avalonia.Media;
using Avalonia.Platform;

// Keep this process small: stressing an entire xUnit/testhost startup hides the native lifetime bug.
var backend = Assembly.Load("Avalonia.Skia");
var version = backend.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
if (version?.StartsWith("11.3.23-watermark-font-lifetime.1", StringComparison.Ordinal) != true)
    throw new InvalidOperationException("The probe must exercise the pinned font lifetime source build.");
var manager = (IFontManagerImpl)Activator.CreateInstance(backend.GetType("Avalonia.Skia.FontManagerImpl", true)!, true)!;
// Avalonia's platform font creation/stream methods are internal interface members in this pinned version.
var create = manager.GetType().GetMethods().Single(method => method.Name == "TryCreateGlyphTypeface"
    && method.GetParameters()[0].ParameterType == typeof(string));
using var stop = new CancellationTokenSource();
var collections = 0;
var collector = Task.Run(() =>
{
    while (!stop.IsCancellationRequested)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        Interlocked.Increment(ref collections);
        Thread.Sleep(1);
    }
});
var iterations = 0;
try
{
    foreach (var name in new[] { "Microsoft YaHei UI", "Arial" })
    foreach (var weight in new[] { FontWeight.Normal, FontWeight.Bold })
    {
        object?[] creation = [name, FontStyle.Normal, weight, FontStretch.Normal, null];
        if (!(bool)create.Invoke(manager, creation)!)
        {
            creation[0] = manager.GetType().GetMethod("GetDefaultFontFamilyName")!.Invoke(manager, null);
            if (!(bool)create.Invoke(manager, creation)!) throw new InvalidOperationException("No system font available.");
        }
        using var glyph = (IGlyphTypeface)creation[4]!;
        var read = glyph.GetType().GetMethod("TryGetStream")!;
        byte[]? fingerprint = null;
        for (var index = 0; index < 128; index++)
        {
            object?[] output = [null];
            if (!(bool)read.Invoke(glyph, output)!) throw new InvalidOperationException("No font stream.");
            using var stream = (Stream)output[0]!;
            if (stream.Length < 128) throw new InvalidDataException("Truncated font stream.");
            var current = SHA256.HashData(stream);
            if (fingerprint is not null && !fingerprint.AsSpan().SequenceEqual(current))
                throw new InvalidDataException("Font data changed during collection.");
            fingerprint = current;
            iterations++;
        }
        if (glyph.GetGlyph('A') == 0) throw new InvalidDataException("Glyph lost after stream collection.");
        Console.WriteLine($"{glyph.FamilyName} {weight}: 128 identical streams, SHA256={Convert.ToHexString(fingerprint!)}");
    }
}
finally { stop.Cancel(); await collector; }
Console.WriteLine($"FONT-LIFETIME-PASS iterations={iterations} collections={collections} GCStress={Environment.GetEnvironmentVariable("DOTNET_GCStress")} version={version}");
