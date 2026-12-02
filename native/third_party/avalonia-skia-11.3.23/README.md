# Avalonia.Skia 11.3.23 font stream backport

The 59 source, resource, license and signing-key blobs are pinned to the official
Avalonia tag `11.3.23`, commit `03bd7e694d8ae1247663b8a9a36f536f785c2bd3`.
`upstream-manifest.json` records the official Git blob hashes and archive hash.
The MIT license and upstream notice are included unchanged.

In `GlyphTypefaceImpl.TryGetStream`, `var asset` becomes
`using var asset`. SkiaSharp 2.88.9 stream reads pass a native handle to P/Invoke.
Without a subsequent managed use, the stream wrapper can become eligible for
finalization before the native read finishes. The `using` keeps the wrapper alive
through the read and deterministically releases it on every exit.

The original backend reproduced `0xC0000005` in `sk_stream_read` in a small console
program under native-transition GC stress. The source backport completes 512
identical font stream reads under the same settings. The native test suite runs
that process as a regression; GC stress is applied only to the child process.
The application does not change GC settings.

On macOS, `FontManagerImpl` passes the requested system typeface key to
`GlyphTypefaceImpl`. The font manager keeps CoreText's selected face and
simulates missing bold or oblique traits on it. This avoids Avalonia
serializing and reopening the entire system font to satisfy a cache-key
mismatch. Embedded fonts and explicit font-stream reads retain the original
path.

`ImmutableBitmap` keeps each resized bitmap dimension at least one pixel, so
bounding a very tall or very wide thumbnail by its long edge succeeds.

`Watermark.Avalonia.Skia.csproj` builds the original signed assembly identity
against the matching Avalonia runtime assemblies. The published reference
assemblies intentionally hide platform implementation APIs. The package version,
public key, Skia 88.1 ABI and rendering sources are retained. Native entry points
import `native/Avalonia.Skia.Source.props` to exclude the unpatched NuGet assembly.
The original upstream project file is retained for provenance and is not built.

`build/WatermarkDrawingContext.cs` records the designer's selection and guide
drawing as a single Skia picture for the group drop shadow. The application
helper sits alongside the project build files.

Run `scripts/Test-AvaloniaSkiaSource.ps1` to verify all 59 blobs after reversing
the approved source changes. The full `scripts/test-avalonia.ps1` gate runs
this verification automatically. On a future Avalonia update, review the upstream
fix and remove this backport when the equivalent lifetime protection is present.

Upstream source: https://github.com/AvaloniaUI/Avalonia/tree/11.3.23/src/Skia/Avalonia.Skia
