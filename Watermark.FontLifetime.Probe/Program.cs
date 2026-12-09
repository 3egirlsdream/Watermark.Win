using System.Reflection;
using System.Security.Cryptography;
using Avalonia.Media;
using Avalonia.Platform;

// Keep this process small: stressing an entire xUnit/testhost startup hides the native lifetime bug.
var backend = Assembly.Load("Avalonia.Skia");
var version = backend.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
if (version?.StartsWith("12.", StringComparison.Ordinal) != true)
    throw new InvalidOperationException("The probe must exercise the Avalonia 12 Skia backend.");
backend.GetType("Avalonia.Skia.SkiaPlatform", true)!.GetMethod("Initialize", Type.EmptyTypes)!.Invoke(null, null);
var manager = (IFontManagerImpl)Activator.CreateInstance(backend.GetType("Avalonia.Skia.FontManagerImpl", true)!, true)!;
var create = manager.GetType().GetMethods().Single(method => method.Name == "TryCreateGlyphTypeface"
    && method.GetParameters()[0].ParameterType == typeof(string));
var getDefault = manager.GetType().GetMethod("GetDefaultFontFamilyName")!;
var defaultName = (string?)getDefault.Invoke(manager, null);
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
        IPlatformTypeface? ownedFace = null;
        foreach (var candidate in new[] { name, defaultName, "Helvetica", "Arial", "DejaVu Sans" }.OfType<string>().Distinct())
        {
            object?[] creation = [candidate, FontStyle.Normal, weight, FontStretch.Normal, null];
            if ((bool)create.Invoke(manager, creation)! && creation[4] is IPlatformTypeface found)
            {
                ownedFace = found;
                break;
            }
        }
        if (ownedFace is null) throw new InvalidOperationException("No system font available.");
        using (ownedFace)
        {
            var glyph = new GlyphTypeface(ownedFace);
            byte[]? fingerprint = null;
            for (var index = 0; index < 128; index++)
            {
                if (!ownedFace.TryGetStream(out var stream) || stream is null) throw new InvalidOperationException("No font stream.");
                using var ownedStream = stream;
                if (ownedStream.Length < 128) throw new InvalidDataException("Truncated font stream.");
                var current = SHA256.HashData(ownedStream);
                if (fingerprint is not null && !fingerprint.AsSpan().SequenceEqual(current))
                    throw new InvalidDataException("Font data changed during collection.");
                fingerprint = current;
                iterations++;
            }
            if (!glyph.CharacterToGlyphMap.TryGetGlyph('A', out var glyphId) || glyphId == 0)
                throw new InvalidDataException("Glyph lost after stream collection.");
            Console.WriteLine($"{glyph.FamilyName} {weight}: 128 identical streams, SHA256={Convert.ToHexString(fingerprint!)}");
        }
    }
}
finally { stop.Cancel(); await collector; }
Console.WriteLine($"FONT-LIFETIME-PASS iterations={iterations} collections={collections} GCStress={Environment.GetEnvironmentVariable("DOTNET_GCStress")} version={version}");
