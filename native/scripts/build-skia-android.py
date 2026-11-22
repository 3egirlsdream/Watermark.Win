"""Rebuild the original SkiaSharp 2.88.9 Android engine with 16KB alignment.

Windows cross build; requires Python 3.12+, Ninja and the pinned Android NDK.
Only the NDK toolchain configuration changes. Rendering sources, codec revisions,
feature switches and the managed/native ABI remain pinned to the original build.
"""
import argparse
import ctypes
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import urllib.request
import zipfile


ROOT = Path(__file__).resolve().parents[2]
LOCK = json.loads((ROOT / "native/skia-android.lock.json").read_text())
CACHE = ROOT / "native/downloads/skia-android"


def download(url, path, expected):
    path.parent.mkdir(parents=True, exist_ok=True)
    if not path.exists():
        temporary = path.with_suffix(".download")
        urllib.request.urlretrieve(url, temporary)
        if hashlib.sha256(temporary.read_bytes()).hexdigest() != expected:
            raise RuntimeError(f"Download checksum mismatch: {url}")
        temporary.replace(path)
    if hashlib.sha256(path.read_bytes()).hexdigest() != expected:
        raise RuntimeError(f"Cached checksum mismatch: {path}")
    return path


def short_path(path):
    # The upstream GN template puts compiler paths directly on the command line.
    # Use filesystem short names for the standard Windows SDK path with spaces.
    value = str(path.resolve())
    buffer = ctypes.create_unicode_buffer(32768)
    if not ctypes.windll.kernel32.GetShortPathNameW(value, buffer, len(buffer)):
        raise ctypes.WinError()
    if " " in buffer.value:
        raise RuntimeError("NDK path needs a short name or a path without spaces.")
    return buffer.value.replace("\\", "/")


def prepare_source():
    revision = LOCK["source"]["revision"]
    source = ROOT / f"native/third_party/skia-{revision}"
    archive = download(LOCK["source"]["url"], ROOT / f"native/downloads/skia-{revision}.zip", LOCK["source"]["sha256"])
    with zipfile.ZipFile(archive) as zipped:
        zipped.extractall(source.parent)
    for dependency in LOCK["dependencies"]:
        name = dependency["path"].rsplit("/", 1)[-1]
        archive = download(dependency["url"], CACHE / f"{name}-{dependency['revision']}.tar.gz", dependency["sha256"])
        target = source / dependency["path"]
        target.mkdir(parents=True, exist_ok=True)
        with tarfile.open(archive) as tar:
            members = tar.getmembers()
            if dependency["stripRoot"]:
                for member in members:
                    member.name = "/".join(member.name.split("/")[1:])
                members = [member for member in members if member.name]
            tar.extractall(target, members=members, filter="data")
    gn_archive = download(LOCK["gn"]["url"], CACHE / "gn-windows-amd64.zip", LOCK["gn"]["sha256"])
    with zipfile.ZipFile(gn_archive) as zipped:
        zipped.extract("gn.exe", source / "bin")

    # Adapt only upstream build configuration to the unified NDK r26 layout.
    config_path = source / "gn/BUILD.gn"
    config = config_path.read_text()
    begin = config.index('  if (is_android) {\n    asmflags += [ "--target=$ndk_target" ]')
    end = config.index("\n  if (is_tizen)", begin)
    config = config[:begin] + '''  if (is_android) {
    _sysroot = "$ndk/toolchains/llvm/prebuilt/$ndk_host/sysroot"
    asmflags += [ "--target=${ndk_target}${ndk_api}" ]
    cflags += [
      "--sysroot=$_sysroot",
      "-isystem$_sysroot/usr/include/$ndk_target",
      "-D__ANDROID_API__=$ndk_api",
      "--target=${ndk_target}${ndk_api}",
    ]
    cflags_cc += [ "-isystem$_sysroot/usr/include/c++/v1" ]
    ldflags += [
      "--sysroot=$_sysroot",
      "--target=${ndk_target}${ndk_api}",
      "-static-libstdc++",
      "-Wl,-z,max-page-size=16384",
      "-Wl,-z,common-page-size=16384",
    ]
    lib_dirs = [
      "$_sysroot/usr/lib/$ndk_target/$ndk_api",
      "$_sysroot/usr/lib/$ndk_target",
    ]
    libs += [ "c++_static", "c++abi" ]
  }
''' + config[end:]
    config_path.write_text(config)
    toolchain_path = source / "gn/toolchain/BUILD.gn"
    toolchain = toolchain_path.read_text()
    old = '$ndk/toolchains/$ndk_gccdir-4.9/prebuilt/$ndk_host/$ndk_target/bin/ar.exe'
    if toolchain.count(old) != 1:
        raise RuntimeError("Unexpected upstream Android archiver configuration.")
    toolchain_path.write_text(toolchain.replace(old, '$ndk/toolchains/llvm/prebuilt/$ndk_host/bin/llvm-ar.exe'))
    return source


def record_artifact(abi, artifact, source):
    path = ROOT / 'native/artifacts/android/skia-manifest.json'
    manifest = json.loads(path.read_text(encoding='utf-8')) if path.exists() else {}
    manifest.update({
        'schemaVersion': 1, 'skiaSharpVersion': LOCK['skiaSharpVersion'], 'nativeAbiVersion': '88.1',
        'sourceRevision': LOCK['source']['revision'], 'ndkVersion': '26.1.10909125', 'minimumApi': 21,
        'sourceLockSha256': hashlib.sha256((ROOT / 'native/skia-android.lock.json').read_bytes()).hexdigest(),
        'buildConfigurationSha256': {name: hashlib.sha256((source / name).read_bytes()).hexdigest()
                                    for name in ['gn/BUILD.gn', 'gn/toolchain/BUILD.gn']},
    })
    manifest.setdefault('artifacts', {})[abi] = {
        'path': f'{abi}/libSkiaSharp.so', 'binarySha256': hashlib.sha256(artifact.read_bytes()).hexdigest(),
        'elfPageAlignment': 16384,
    }
    temporary = path.with_suffix('.tmp')
    temporary.write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf-8')
    temporary.replace(path)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ndk", type=Path, default=Path("C:/Program Files (x86)/Android/android-sdk/ndk/26.1.10909125"))
    parser.add_argument("--ninja", type=Path)
    parser.add_argument("--abi", nargs="+", choices=["arm64-v8a", "x86_64"], default=["arm64-v8a", "x86_64"])
    parser.add_argument("--jobs", type=int, default=4)
    args = parser.parse_args()
    if sys.platform != "win32" or sys.version_info < (3, 12):
        raise RuntimeError("This cross build requires Windows and Python 3.12 or newer.")
    if "Pkg.Revision = 26.1.10909125" not in (args.ndk / "source.properties").read_text():
        raise RuntimeError("Expected Android NDK 26.1.10909125.")
    ninja = args.ninja or shutil.which("ninja")
    if not ninja:
        ninja = next((Path(os.environ["ProgramFiles"]) / "Microsoft Visual Studio").rglob("ninja.exe"))
    source = prepare_source()
    ndk = short_path(args.ndk)
    llvm = args.ndk / "toolchains/llvm/prebuilt/windows-x86_64/bin"
    for abi in args.abi:
        cpu = "arm64" if abi == "arm64-v8a" else "x64"
        output = f"out/android16kb/{abi}"
        gn_args = f'''target_cpu="{cpu}" target_os="android" skia_use_icu=false skia_use_piex=true
skia_use_sfntly=false skia_use_system_expat=false skia_use_system_freetype2=false
skia_use_system_libjpeg_turbo=false skia_use_system_libpng=false skia_use_system_libwebp=false
skia_use_system_zlib=false skia_use_vulkan=true skia_enable_skottie=true skia_enable_tools=false
is_official_build=true extra_cflags=["-DSKIA_C_DLL","-DHAVE_SYSCALL_GETRANDOM","-DXML_DEV_URANDOM"]
ndk="{ndk}" ndk_api=21'''
        subprocess.run([str(source / "bin/gn.exe"), "gen", output, f"--script-executable={sys.executable}", f"--args={gn_args}"], cwd=source, check=True)
        subprocess.run([str(ninja), "-C", output, f"-j{args.jobs}", "SkiaSharp"], cwd=source, check=True)
        library = source / output / "libSkiaSharp.so"
        subprocess.run([str(llvm / "llvm-strip.exe"), "--strip-unneeded", str(library)], check=True)
        headers = subprocess.check_output([str(llvm / "llvm-readelf.exe"), "-lW", str(library)], text=True)
        loads = [line for line in headers.splitlines() if line.lstrip().startswith("LOAD ")]
        if len(loads) < 2 or any(line.split()[-1] != "0x4000" for line in loads):
            raise RuntimeError(f"{abi}: Skia ELF LOAD alignment is not 16KB.")
        artifact = ROOT / f"native/artifacts/android/{abi}/libSkiaSharp.so"
        shutil.copyfile(library, artifact)
        record_artifact(abi, artifact, source)
        print(f"Built original SkiaSharp {LOCK['skiaSharpVersion']} for {abi} with 16KB alignment.", flush=True)


if __name__ == "__main__":
    main()
