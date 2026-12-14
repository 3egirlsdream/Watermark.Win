# Watermark.Imaging.Native

Stable C ABI for the cross-platform imaging pipeline. The managed layer owns
WM16, job scheduling and manifests; this library owns LibRaw decoding (including
pure Camera-Linear RGB16 output with camera calibration metadata), DNG Camera
Profile (`.dcp`) parsing and dual-illuminant matrix/HSV evaluation, deterministic
star alignment, RGB16 transforms, native float32 stacking, LibTIFF output and
OpenColorIO color processing. The current public contract is ABI V5
(`WMI_CAP_CAMERA_PROFILE` + `wmi_decode_raw_camera_rgb16` + `wmi_probe_dcp`).

Pinned native dependencies:

- LibRaw 0.22.1
- LibTIFF 4.7.2
- OpenColorIO 2.5.2
- Expat 2.7.2
- yaml-cpp 0.8.0
- Imath 3.2.1
- pystring 1.1.4
- minizip-ng 4.0.10
- zlib 1.3.2
- sse2neon commit `227cc413fb2d50b2a10073087be96b59d5364aea`

The exact source URLs, revisions and SHA-256 values for OCIO and its transitive
dependencies are stored in `native/dependencies.lock.json`. A maintainer places
the archives in the ignored `native/downloads` directory. The preparation step
verifies every archive before extracting it to ignored `native/third_party` and
never downloads sources. Application builds only consume verified binaries
under `native/artifacts`; they never download or compile native dependencies.

OpenColorIO is linked statically with apps, Python, Java, documentation, tests,
GPU tests and OpenFX disabled. The wrapper exposes both the CPU Processor and an
OCIO-authored GLSL ES 3.0 snapshot. No handwritten production color formula is
used as a fallback. The build also excludes OpenCV, OpenMP, LCMS and lossy-DNG
JPEG support.

Offline preparation
-------------------

Place every archive named by `native/dependencies.lock.json` in
`native/downloads`, then run:

```sh
cmake -DWMI_ROOT="$PWD" -DWMI_EXTRACT=ON \
  -P native/cmake/PrepareLockedDependencies.cmake
```

Missing archives and checksum mismatches fail immediately. Generated build and
stage files remain in ignored `native/build` and `native/stage` directories.

An explicit, optional download command is available for maintainers and CI:
`pwsh -File native/scripts/fetch-locked-dependencies.ps1`. It uses only the
locked source URLs, verifies every SHA-256 before publication, reuses valid
archives and refuses to replace a mismatched existing file. Partial downloads
use unique temporary files and are cleaned on failure. This command is never
called by application builds or by the offline preparation step.

Host smoke build
----------------

On macOS, the following command builds the locked OCIO dependency graph, ABI V4
wrapper and native tests without changing packaged platform artifacts:

```sh
native/scripts/build-native-host.sh
```

Apple builds
------------

Requirements: Xcode command-line tools, CMake, Autotools-compatible `make`, and
the pinned LibRaw/LibTIFF source trees. Run:

```sh
native/scripts/build-native-apple.sh
```

This produces iOS device/simulator static
XCFrameworks. `build-libraw-apple.sh` remains a compatibility entry and calls
the same builder.

macOS desktop builds (Avalonia)
-------------------------------

Desktop .NET applications cannot load the Catalyst static XCFramework. On a
Mac with Xcode command-line tools, CMake and `make`, prepare the same locked
offline archives, then run:

```sh
bash native/scripts/build-native-macos.sh          # arm64 and x64
bash native/scripts/build-native-macos.sh arm64    # one slice
```

This builds ordinary macOS 11+ dylibs in
`native/artifacts/osx-arm64/libWatermark.Imaging.Native.dylib` and
`native/artifacts/osx-x64/libWatermark.Imaging.Native.dylib`. The wrapper links
the pinned LibRaw, LibTIFF, OCIO and their dependencies statically; only Apple
system libraries/frameworks may remain dynamic dependencies. Each slice is
checked with `lipo`, `otool` and all public `wmi_*` header exports. CTest runs
the backend smoke, star alignment, preview, OCIO and TIFF tests for the current
process architecture. A cross-compiled slice still needs execution tests on
the matching process architecture. The GitHub Actions build sets
`WMI_MACOS_BUILD_TESTS=OFF` to compile only the library.

The Avalonia host copies the dylib under `runtimes/<rid>/native` and the shared
loader chooses the process architecture, including x64 under Rosetta. The
existing Catalyst/iOS main-program lookup and Android runtime loader are
unchanged. Explicit RID publishing includes only that slice, and publishing
fails when the selected imaging library is missing. Plain managed builds do
not compile native dependencies. The test target prefers a packaged desktop
dylib over the older OCIO-only host smoke library.

```sh
dotnet test Watermark.Avalonia.slnx -m:1
dotnet run --project Watermark.Avalonia.GpuChecks
dotnet publish Watermark.Avalonia -c Release -r osx-arm64 --self-contained true
```

These are build/validation entry points, not evidence of macOS acceptance.
The desktop dylibs and Avalonia behavior must be built and verified on macOS
before release. The current Windows environment cannot execute that gate.

The independent `.github/workflows/avalonia-macos.yml` uses matching macOS 15
ARM64 and Intel runners. Each builds and executes its own native slice, runs
the complete unfiltered .NET 8/10 test parity gate and the four real RAW camera
checks, then publishes the selected RID and checks its dylib hash. Test logs,
reports and binaries are retained as workflow artifacts. The workflow has not
yet been pushed or run remotely; its presence is not a successful macOS gate.

Android builds
--------------

Install Android NDK `26.1.10909125`, or set `ANDROID_NDK_ROOT` to that exact
version, then run:

```sh
native/scripts/build-native-android.sh
```

The builder checks `ANDROID_SDK_ROOT`, `ANDROID_HOME`, and the default macOS SDK
location. It produces API 24 `arm64-v8a` and `x86_64` shared libraries with the
C++ runtime and OCIO dependency graph statically linked. `build-libraw-android.sh`
is a compatibility entry.

Windows builds
--------------

On a Windows machine with Visual Studio C++ x64/ARM64 tools and CMake, run:

```powershell
powershell -ExecutionPolicy Bypass -File native/scripts/build-ocio-windows-all.ps1
```

This named entry point is the recommended command when enabling OpenColorIO.
OpenColorIO is statically linked into the final wrapper, so the command rebuilds
the complete ABI 4 native wrapper rather than producing a standalone OCIO DLL.
It reuses the same compatibility orchestrator as the historical LibRaw entry,
which verifies the locked offline archives, creates
isolated Visual Studio developer environments, invokes
`build-native-windows.ps1` for x64 and ARM64, runs tests where the host can
execute them, checks PE architecture and refreshes the manifest. It does not
bootstrap vcpkg or access the network.

`build-libraw-windows-all.ps1` remains available as a compatibility entry point
for the same build.

Offline preparation also handles a fresh checkout containing only the tracked
LibRaw licence files: the presence of that directory alone does not imply that
the source archive has been extracted. Source validation follows extraction.
Each child checks the actual ARM64 compiler path, so an unavailable target
toolchain cannot silently use the x64 compiler or replace the ARM64 artifact.

Windows file arguments use strict UTF-8 to UTF-16 conversion and extended paths
before LibRaw and LibTIFF calls; cancelled TIFF publication uses the same wide
path. The x64 binary has been rebuilt and passed five native tests, including
Unicode/long-path TIFF readback and cancellation, and real four-camera RAW
acceptance. The ARM64 binary has now been cross-built from the same current
sources using MSVC 19.51.36256, including the Unicode/long-path changes. Its 27
ABI exports match x64, and only KERNEL32/WS2_32 are imported. All five ARM64
native test executables compiled and linked; they were not executed on this
x64 host. The ARM64 Avalonia publication also passed native PE architecture
and imaging-library hash checks. See
[Windows ARM64 verification](../../docs/avalonia-windows-arm64.md).

Subsequent runs reuse the generated dependency build and stage directories. Use
`-Clean` after changing toolchains, compiler flags or locked dependency sources;
use `-SkipTests` for a faster local iteration.

For a configured MSVC cross environment, `-CMakeToolchainFile <file>` selects
Ninja and isolated `windows-<arch>-cross` build/stage directories. The explicit
`-SkipTestExecution` flag still builds the test executables; the compatibility
orchestrator uses it for ARM64 on x64. `-SkipTests` retains its older meaning of
not building tests. Both paths verify the produced PE machine before replacing
a packaged DLL. Application builds do not download compilers or dependencies.

The verified outputs are written to:

```text
native\artifacts\win-x64\Watermark.Imaging.Native.dll
native\artifacts\win-arm64\Watermark.Imaging.Native.dll
```

Artifact manifest
-----------------

Apple and Android builders update only their own platform ABI markers. Windows
updates its markers after both DLLs pass verification. Therefore a partial
rebuild cannot incorrectly mark another platform as ABI V4. To refresh hashes
without changing platform ABI markers, run:

```sh
native/scripts/update-native-manifest.sh
```

`native/artifacts/manifest.json` schema 3 records the source ABI, per-platform
artifact ABI, dependency lock hash, architectures, minimum API and binary
SHA-256 values. `artifactSetReady` is true only when Apple, Android and Windows
artifacts are all ABI V4.

Desktop slices use independent `macosArm64` / `macosX64` entries and minimum
macOS version 11.0. `desktopArtifactSetReady` requires both macOS and both
Windows binaries at ABI V4; rebuilding one slice does not promote another.
The shell updater parses JSON with CMake, including PowerShell-formatted
manifests. Both updaters retain untouched platform ABI markers.

The packaging contract can be tested without Xcode using PowerShell 7,
.NET 10, CMake and Bash (Git Bash on Windows):

```powershell
pwsh -File native/tests/verify-desktop-packaging.ps1
```

This uses isolated fixture bytes to check hashes, partial rebuild markers,
PowerShell/shell round trips, runtime selection and missing-library publishing
errors. It does not replace Mach-O checks or native execution tests.

CMake integration
-----------------

`WMI_LIBRAW_ROOT`, `WMI_OCIO_ROOT` and the normal CMake prefix path accept the
staged static dependency prefixes. A developer can still build an ABI-only stub
with imaging features disabled:

```sh
cmake -S native/Watermark.Imaging.Native -B native/build/wrapper/stub \
  -DWMI_ENABLE_LIBRAW=OFF -DWMI_ENABLE_TIFF=OFF -DWMI_ENABLE_OCIO=OFF
cmake --build native/build/wrapper/stub --config Release
```

Native verification
-------------------

The CMake suite covers ABI/capabilities, processor lifecycle, pixel formats,
alpha passthrough, cancellation and the existing alignment/WM16 functionality.
The managed suite additionally checks OCIO parameter semantics, session
migration and the shared preview/export pipeline. Validate the mobile UI on the
target platform's emulator, simulator or device.
