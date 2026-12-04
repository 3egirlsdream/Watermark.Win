"""Verify actual ELF segments, APK ZIP alignment, and the pinned native bytes."""
import argparse
import hashlib
import json
from pathlib import Path
import struct
import zipfile

ROOT = Path(__file__).resolve().parents[2]
PAGE = 16384
MACHINES = {'arm64-v8a': 183, 'x86_64': 62}
SKIA_LICENSES = ['SkiaSharp-2.88.9-LICENSE.txt', 'SkiaSharp-2.88.9-THIRD-PARTY-NOTICES.txt']


def inspect_elf(data, name, abi):
    if len(data) < 64 or data[:6] != b'\x7fELF\x02\x01':
        raise ValueError(f'{name}: expected a little-endian ELF64 library')
    if struct.unpack_from('<H', data, 18)[0] != MACHINES[abi]:
        raise ValueError(f'{name}: ELF machine does not match {abi}')
    table = struct.unpack_from('<Q', data, 32)[0]
    entry_size, count = struct.unpack_from('<HH', data, 54)
    if entry_size < 56 or not count or table + entry_size * count > len(data):
        raise ValueError(f'{name}: invalid ELF program header table')
    loads = []
    relro = []
    for index in range(count):
        kind, flags, offset, address, _, file_size, memory_size, alignment = struct.unpack_from('<IIQQQQQQ', data, table + index * entry_size)
        if offset + file_size > len(data) or memory_size < file_size:
            raise ValueError(f'{name}: invalid ELF segment size')
        if kind == 1:
            if alignment < PAGE or alignment & (alignment - 1) or (address - offset) % PAGE:
                raise ValueError(f'{name}: LOAD segment does not support 16KB pages')
            loads.append({'offset': offset, 'address': address, 'memorySize': memory_size, 'alignment': alignment, 'flags': flags})
        if kind == 0x6474e552:
            relro.append({'address': address, 'size': memory_size})
    if len(loads) < 2:
        raise ValueError(f'{name}: missing ELF LOAD segments')
    for segment in relro:
        end = segment['address'] + segment['size']
        if end % PAGE == 0:
            continue
        # Android also permits an unaligned RELRO end when it occupies the
        # remainder of its LOAD and subsequent writable data starts on a new page.
        # .NET's assembly-store ELF uses this valid layout.
        containing = [load for load in loads if load['address'] <= segment['address']
                      and load['address'] + load['memorySize'] >= end]
        rounded_end = (end + PAGE - 1) // PAGE * PAGE
        if (not containing or any(load['flags'] & 2 and load['address'] + load['memorySize'] != end for load in containing)
                or any(load['flags'] & 2 and end <= load['address'] < rounded_end for load in loads)):
            raise ValueError(f'{name}: GNU_RELRO would protect adjacent writable data on 16KB pages')
    return {'file': name, 'abi': abi, 'sha256': hashlib.sha256(data).hexdigest(), 'loads': loads, 'relro': relro}


def expected_libraries():
    imaging = json.loads((ROOT / 'native/artifacts/manifest.json').read_text(encoding='utf-8'))
    skia = json.loads((ROOT / 'native/artifacts/android/skia-manifest.json').read_text(encoding='utf-8'))
    lock_hash = hashlib.sha256((ROOT / 'native/skia-android.lock.json').read_bytes()).hexdigest()
    if skia['skiaSharpVersion'] != '2.88.9' or skia['nativeAbiVersion'] != '88.1' or skia['sourceLockSha256'] != lock_hash:
        raise ValueError('Skia source lock/version does not match the native artifact manifest')
    expected = {}
    for abi, key in [('arm64-v8a', 'androidArm64V8a'), ('x86_64', 'androidX86_64')]:
        expected[f'lib/{abi}/libWatermark.Imaging.Native.so'] = imaging['artifacts'][key]['binarySha256']
        expected[f'lib/{abi}/libSkiaSharp.so'] = skia['artifacts'][abi]['binarySha256']
    return expected


def inspect_apk(path, required_abis=None):
    required_abis = set(MACHINES if required_abis is None else required_abis)
    if not required_abis or not required_abis.issubset(MACHINES):
        raise ValueError('Unsupported APK ABI selection')
    expected = {name: digest for name, digest in expected_libraries().items()
                if name.split('/')[1] in required_abis}
    libraries = []
    seen = set()
    with zipfile.ZipFile(path) as archive, open(path, 'rb') as file:
        for entry in archive.infolist():
            if not entry.filename.startswith('lib/') or not entry.filename.endswith('.so'):
                continue
            if entry.filename in seen:
                raise ValueError(f'Duplicate APK native library: {entry.filename}')
            seen.add(entry.filename)
            abi = entry.filename.split('/')[1]
            if abi not in required_abis:
                raise ValueError(f'Unexpected APK ABI: {abi}')
            result = inspect_elf(archive.read(entry), entry.filename, abi)
            file.seek(entry.header_offset)
            header = file.read(30)
            name_length, extra_length = struct.unpack_from('<HH', header, 26)
            data_offset = entry.header_offset + 30 + name_length + extra_length
            if entry.compress_type == zipfile.ZIP_STORED and data_offset % PAGE:
                raise ValueError(f'{entry.filename}: uncompressed ZIP data is not 16KB aligned')
            if entry.filename in expected and result['sha256'] != expected[entry.filename]:
                raise ValueError(f'{entry.filename}: APK contains different native bytes than the pinned artifact')
            result.update({'zipDataOffset': data_offset, 'compressed': entry.compress_type != zipfile.ZIP_STORED})
            libraries.append(result)
        for name in SKIA_LICENSES:
            if archive.read(f'assets/licenses/{name}') != (ROOT / 'native/licenses' / name).read_bytes():
                raise ValueError(f'APK Skia license content differs: {name}')
        license_files = sorted(name for name in archive.namelist()
                               if name.startswith('assets/licenses/') or name == 'assets/THIRD-PARTY-NOTICES')
    if not set(expected).issubset(seen):
        raise ValueError('APK is missing a pinned Skia/imaging library or ABI')
    return {'success': True, 'apk': str(path.resolve()), 'apkSha256': hashlib.sha256(path.read_bytes()).hexdigest(),
            'pageSize': PAGE, 'libraryCount': len(libraries), 'libraries': libraries, 'licenseFiles': license_files}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--apk', type=Path, required=True)
    parser.add_argument('--report', type=Path, required=True)
    parser.add_argument('--abi', choices=MACHINES, action='append',
                        help='Require this ABI. Repeat for multiple ABIs. Defaults to both supported ABIs.')
    args = parser.parse_args()
    report = inspect_apk(args.apk, args.abi)
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(f"Verified {report['libraryCount']} APK libraries: 16KB ELF/RELRO, ZIP alignment and pinned bytes.")


if __name__ == '__main__':
    main()
