import importlib.util
from pathlib import Path
import struct
import tempfile
import unittest
import zipfile

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location('android_page_sizes', ROOT / 'native/scripts/verify-android-page-sizes.py')
VERIFY = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(VERIFY)


def sample_elf():
    # The valid isolated-RELRO layout from Android's page-size guide.
    data = bytearray(0x4000)
    data[:6] = b'\x7fELF\x02\x01'
    struct.pack_into('<H', data, 18, 62)
    struct.pack_into('<Q', data, 32, 64)
    struct.pack_into('<HH', data, 54, 56, 4)
    headers = [(1, 5, 0, 0, 0, 0x200, 0x200, 0x4000),
               (1, 6, 0x680, 0x4680, 0x4680, 0x1d8, 0x980, 0x4000),
               (1, 6, 0x380, 0x8380, 0x8380, 1, 1, 0x4000),
               (0x6474e552, 4, 0x680, 0x4680, 0x4680, 0x1d8, 0x980, 1)]
    for index, header in enumerate(headers):
        struct.pack_into('<IIQQQQQQ', data, 64 + index * 56, *header)
    return data


class AndroidPageSizeTests(unittest.TestCase):
    def test_real_pinned_libraries_have_valid_architecture_loads_and_relro(self):
        for abi in ['arm64-v8a', 'x86_64']:
            for name in ['libSkiaSharp.so', 'libWatermark.Imaging.Native.so']:
                with self.subTest(abi=abi, name=name):
                    result = VERIFY.inspect_elf((ROOT / f'native/artifacts/android/{abi}/{name}').read_bytes(), name, abi)
                    self.assertGreaterEqual(len(result['loads']), 2)

    def test_rejects_4kb_load_alignment(self):
        data = sample_elf()
        struct.pack_into('<Q', data, 64 + 48, 4096)
        with self.assertRaisesRegex(ValueError, 'LOAD'):
            VERIFY.inspect_elf(data, '4kb.so', 'x86_64')

    def test_rejects_incongruent_virtual_and_file_offsets(self):
        data = sample_elf()
        struct.pack_into('<Q', data, 64 + 16, 0x1000)
        with self.assertRaisesRegex(ValueError, 'LOAD'):
            VERIFY.inspect_elf(data, 'misplaced.so', 'x86_64')

    def test_isolated_unaligned_relro_end_is_valid(self):
        self.assertEqual(1, len(VERIFY.inspect_elf(sample_elf(), 'isolated.so', 'x86_64')['relro']))

    def test_rejects_relro_with_following_writable_data_in_same_load(self):
        data = sample_elf()
        struct.pack_into('<Q', data, 64 + 56 + 40, 0x1980)
        with self.assertRaisesRegex(ValueError, 'RELRO'):
            VERIFY.inspect_elf(data, 'shared-relro.so', 'x86_64')

    def test_rejects_next_writable_load_inside_the_relro_trailing_page(self):
        data = sample_elf()
        struct.pack_into('<Q', data, 64 + 2 * 56 + 8, 0x1380)
        struct.pack_into('<Q', data, 64 + 2 * 56 + 16, 0x5380)
        with self.assertRaisesRegex(ValueError, 'RELRO'):
            VERIFY.inspect_elf(data, 'overlapping-relro.so', 'x86_64')

    def test_rejects_wrong_architecture_and_truncated_headers(self):
        with self.assertRaisesRegex(ValueError, 'machine'):
            VERIFY.inspect_elf(sample_elf(), 'wrong-abi.so', 'arm64-v8a')
        with self.assertRaisesRegex(ValueError, 'header table'):
            VERIFY.inspect_elf(sample_elf()[:80], 'truncated.so', 'x86_64')

    def test_rejects_unaligned_uncompressed_apk_library(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'artifacts/test-results') as temporary:
            apk = Path(temporary) / 'unaligned.apk'
            with zipfile.ZipFile(apk, 'w') as archive:
                archive.writestr('lib/x86_64/libtest.so', sample_elf())
            with self.assertRaisesRegex(ValueError, 'ZIP'):
                VERIFY.inspect_apk(apk)

    def test_apk_requires_the_pinned_native_bytes_and_both_abis(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'artifacts/test-results') as temporary:
            apk = Path(temporary) / 'pinned.apk'
            with zipfile.ZipFile(apk, 'w', zipfile.ZIP_DEFLATED, compresslevel=1) as archive:
                for name in VERIFY.expected_libraries():
                    archive.write(ROOT / 'native/artifacts/android' / name.removeprefix('lib/'), name)
                for name in VERIFY.SKIA_LICENSES:
                    archive.write(ROOT / 'native/licenses' / name, f'assets/licenses/{name}')
            self.assertEqual(4, VERIFY.inspect_apk(apk)['libraryCount'])
            wrong = Path(temporary) / 'different.apk'
            with zipfile.ZipFile(wrong, 'w', zipfile.ZIP_DEFLATED, compresslevel=1) as archive:
                name = 'lib/x86_64/libSkiaSharp.so'
                data = bytearray((ROOT / 'native/artifacts/android/x86_64/libSkiaSharp.so').read_bytes())
                data[-1] ^= 1
                archive.writestr(name, data)
            with self.assertRaisesRegex(ValueError, 'different native bytes'):
                VERIFY.inspect_apk(wrong)

    def test_arm64_only_apk_requires_explicit_abi_selection(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'artifacts/test-results') as temporary:
            apk = Path(temporary) / 'arm64.apk'
            with zipfile.ZipFile(apk, 'w', zipfile.ZIP_DEFLATED, compresslevel=1) as archive:
                for name in VERIFY.expected_libraries():
                    if name.startswith('lib/arm64-v8a/'):
                        archive.write(ROOT / 'native/artifacts/android' / name.removeprefix('lib/'), name)
                for name in VERIFY.SKIA_LICENSES:
                    archive.write(ROOT / 'native/licenses' / name, f'assets/licenses/{name}')
            self.assertEqual(2, VERIFY.inspect_apk(apk, ['arm64-v8a'])['libraryCount'])
            with self.assertRaisesRegex(ValueError, 'missing'):
                VERIFY.inspect_apk(apk)
            with self.assertRaisesRegex(ValueError, 'Unexpected APK ABI'):
                VERIFY.inspect_apk(apk, ['x86_64'])


if __name__ == '__main__':
    unittest.main()
