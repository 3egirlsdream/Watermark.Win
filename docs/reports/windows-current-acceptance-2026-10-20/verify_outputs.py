"""Independently read actual GUI exports. Never renders or changes application images.

Run with bundled/system Python that provides Pillow and numpy.
All paths resolve beside this script; no dependency on the original Temp folder.
"""
from pathlib import Path
import hashlib
import json
import struct
import zlib
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parent


def png16(path):
    data = path.read_bytes()
    assert data[:8] == b"\x89PNG\r\n\x1a\n"
    pos, compressed = 8, bytearray()
    while pos < len(data):
        length = struct.unpack_from(">I", data, pos)[0]
        kind, payload = data[pos + 4:pos + 8], data[pos + 8:pos + 8 + length]
        if kind == b"IHDR":
            w, h, depth, color, compression, filtering, interlace = struct.unpack(">IIBBBBB", payload)
            assert (depth, color, compression, filtering, interlace) == (16, 6, 0, 0, 0)
        elif kind == b"IDAT":
            compressed.extend(payload)
        pos += length + 12
    raw = zlib.decompress(compressed)
    stride, bpp = w * 8, 8
    rows = np.empty((h, stride), dtype=np.uint8)
    for y in range(h):
        offset = y * (stride + 1)
        mode = raw[offset]
        row = bytearray(raw[offset + 1:offset + 1 + stride])
        above = rows[y - 1] if y else bytes(stride)
        for x in range(stride):
            a = row[x - bpp] if x >= bpp else 0
            b = int(above[x])
            c = int(above[x - bpp]) if x >= bpp else 0
            if mode == 0:
                predictor = 0
            elif mode == 1:
                predictor = a
            elif mode == 2:
                predictor = b
            elif mode == 3:
                predictor = (a + b) // 2
            elif mode == 4:
                p = a + b - c
                distances = (abs(p - a), abs(p - b), abs(p - c))
                predictor = (a, b, c)[distances.index(min(distances))]
            else:
                raise AssertionError(f"Unknown PNG filter {mode}")
            row[x] = (row[x] + predictor) & 255
        rows[y] = np.frombuffer(row, dtype=np.uint8)
    return np.frombuffer(rows.tobytes(), dtype=">u2").reshape(h, w, 4).astype(np.uint16)


def tiff16(path):
    data = path.read_bytes()
    endian = "<" if data[:2] == b"II" else ">"
    with Image.open(path) as im:
        tags = dict(im.tag_v2)
        w, h = im.size
    assert tags[258] == (16, 16, 16, 16) and tags[284] == 1
    assert tags[259] in (1, 8) and tags.get(317, 1) in (1, 2)
    rows, remaining = [], h
    for offset, count in zip(tags[273], tags[279]):
        block = data[offset:offset + count]
        if tags[259] == 8:
            block = zlib.decompress(block)
        height = min(remaining, tags[278])
        samples = np.frombuffer(block, dtype=endian + "u2").reshape(height, w, 4)
        if tags.get(317, 1) == 2:
            samples = np.cumsum(samples, axis=1, dtype=np.uint32).astype(np.uint16)
        rows.append(samples)
        remaining -= height
    return np.concatenate(rows).astype(np.uint16)


def describe(path):
    with Image.open(path) as im:
        im.load()
        exif = im.getexif()
        bits = path.read_bytes()[24] if im.format == "PNG" else im.tag_v2.get(258) if im.format == "TIFF" else 8
        return dict(file=str(path.relative_to(ROOT)), bytes=path.stat().st_size,
                    sha256=hashlib.sha256(path.read_bytes()).hexdigest(), size=list(im.size),
                    format=im.format, bits=bits, iccBytes=len(im.info.get("icc_profile", b"")),
                    make=exif.get(271), model=exif.get(272), orientation=exif.get(274),
                    alpha8=im.convert("RGBA").getchannel("A").getextrema())


def verify():
    original = ROOT / "app-output"
    chosen = ROOT / "chinese-output"
    neutral_png = png16(original / "qa-grid.png")
    neutral_tiff = tiff16(chosen / "qa-grid.tiff")
    assert neutral_png.shape == neutral_tiff.shape == (600, 400, 4)
    delta16 = np.abs(neutral_png.astype(np.int32) - neutral_tiff.astype(np.int32))
    assert int(delta16.max()) <= 1
    for path in (original / "qa-grid.png", chosen / "qa-grid.tiff"):
        item = describe(path)
        assert item["make"] == "Audit Camera" and item["model"] == "Parity 600x400"
        assert item["orientation"] == 1 and item["iccBytes"] > 0
    with Image.open(ROOT / "inputs/qa-grid.jpg") as source, Image.open(original / "qa-grid.png") as output:
        rotated = source.convert("RGB").transpose(Image.Transpose.ROTATE_270)
        rotation_delta = ImageChops.difference(rotated, output.convert("RGB")).getextrema()
        assert max(x[1] for x in rotation_delta) <= 2
    color = png16(chosen / "qa-grid.png")
    srgb = neutral_png[:, :, :3].astype(np.float64) / 65535
    linear = np.where(srgb <= .04045, srgb / 12.92, ((srgb + .055) / 1.055) ** 2.4)
    exposed = np.minimum(linear * 2, 1)
    expected = np.where(exposed <= .0031308, exposed * 12.92, 1.055 * exposed ** (1 / 2.4) - .055)
    exposure_delta = np.abs(np.rint(expected * 65535).astype(np.int32) - color[:, :, :3].astype(np.int32))
    # Acceptance tolerance: < 1/4 of one 8-bit code value. The independent
    # analytical transfer does not reproduce the application's OCIO LUT.
    assert int(exposure_delta.max()) <= 64, int(exposure_delta.max())
    for name, size in (("qa-stars-1.png", (600, 400)), ("qa-stars-1 (1).png", (597, 398))):
        pixels = png16(original / name)
        assert (pixels.shape[1], pixels.shape[0]) == size
        assert np.all(pixels[:, :, 3] == 65535)
    galaxy = json.loads((ROOT / "galaxy.stack.json").read_text(encoding="utf-8"))
    assert all(not frame["Rejected"] for frame in galaxy["Frames"])
    assert galaxy["OutputCrop"] == dict(X=3, Y=1, Width=597, Height=398)
    for frame, expected in zip(galaxy["Frames"], ((2, 1), (0, 0), (3, -1))):
        assert abs(frame["Transform"]["Tx"] - expected[0]) < .2
        assert abs(frame["Transform"]["Ty"] - expected[1]) < .2
    for name, size in (("qa-bayer-srgb.png", (600, 400)), ("qa-orientation6.png", (400, 600))):
        assert tuple(describe(chosen / name)["size"]) == size
    poster = original / "Windows 当前验收-01.png"
    assert tuple(describe(poster)["size"]) == (600, 400)
    with Image.open(poster) as im:
        pixels = np.asarray(im.convert("RGB"))
        line = np.any(pixels[80] < 128, axis=1)
        assert np.flatnonzero(line).tolist() == list(range(60, 300))
    config = json.loads((ROOT / "designer-config.json").read_text(encoding="utf-8-sig"))
    assert config["LayoutSchemaVersion"] == 2
    assert config["Texts"][0]["FontSize"] == 4
    assert config["Texts"][0]["Exifs"][0]["Prefix"] == "Windows 当前验收"
    assert config["Texts"][0]["Exifs"][1]["Key"] == "Model"
    assert config["Lines"][0]["Style"]["Width"]["Value"] == 40
    tests = {}
    for name in ("razor.trx", "shared.trx", "x64-final.trx"):
        root = ET.parse(ROOT / name).getroot()
        counters = next(e for e in root.iter() if e.tag.endswith("Counters"))
        tests[name] = counters.attrib
        assert counters.attrib["failed"] == "0"
    files = [describe(p) for folder in (original, chosen) for p in sorted(folder.iterdir())]
    return dict(files=files, pngTiffMaximumDifference16=int(delta16.max()),
                rotationDifference8=rotation_delta, exposurePlusOneMaximumDifference16=int(exposure_delta.max()),
                posterLine=dict(row=80, first=60, lastExclusive=300, pixels=240),
                galaxyTransforms=[frame["Transform"] for frame in galaxy["Frames"]], tests=tests,
                note="Poster Chinese text was visually inspected; Model sample X-T5 is absent in runtime output. Editor missing-glyph screenshot is a failed preview case, not an accepted rendering.")


if __name__ == "__main__":
    result = verify()
    (ROOT / "verification.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"PASS: {len(result['files'])} actual GUI output files read; 16-bit PNG/TIFF maximum difference={result['pngTiffMaximumDifference16']}; exposure difference={result['exposurePlusOneMaximumDifference16']}.")
