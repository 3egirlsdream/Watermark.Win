"""Recheck actual Windows GUI outputs; does not invoke a product render path.

Usage: python verify_artifacts.py [WatermarkUserFlowAudit20261020 directory]
Requires Pillow. Copies a small evidence set next to this script.
"""
from pathlib import Path
import hashlib
import io
import json
import shutil
import sys
import xml.etree.ElementTree as ET

from PIL import Image, ImageChops, ImageCms

ROOT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path.home() / "AppData/Local/Temp/WatermarkUserFlowAudit20261020"
DEST = Path(__file__).resolve().parent
OUT = ROOT / "publish/Output"
FIRST = ROOT / "verified-output/02-tiff16"
SESSIONS = ROOT / "publish/Cache/editing-sessions"
SESSION = SESSIONS / "937493dfb01c494aa9ced3b070bafc06"


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def describe(path):
    with Image.open(path) as im:
        im.load()
        exif = im.getexif()
        result = {
            "path": str(path.relative_to(ROOT)), "sha256": sha(path),
            "bytes": path.stat().st_size, "format": im.format,
            "size": list(im.size), "decodedMode": im.mode,
            "iccBytes": len(im.info.get("icc_profile", b"")),
            "orientation": exif.get(274), "make": exif.get(271), "model": exif.get(272),
            "pixel_5_5_rgba8": list(im.convert("RGBA").getpixel((5, 5))),
        }
        if im.format == "PNG":
            result["encodedBitDepth"] = path.read_bytes()[24]
        elif im.format == "TIFF":
            result["encodedBitDepth"] = list(im.tag_v2.get(258, ()))
        if "A" in im.getbands():
            result["alphaExtrema8"] = list(im.getchannel("A").getextrema())
        return result


all_outputs = sorted(set((ROOT / "verified-output").rglob("*.jpg"))
                     | set((ROOT / "verified-output").rglob("*.png"))
                     | set((ROOT / "verified-output").rglob("*.tiff"))
                     | set(OUT.glob("*.jpg")) | set(OUT.glob("*.png")))
outputs = [describe(p) for p in all_outputs if p.name != "tiff-color-comparison.png"]

rotation = ROOT / "verified-output/01-rotation-jpeg/qa-grid.jpg"
tiff = FIRST / "qa-grid.tiff"
with Image.open(rotation) as jpg, Image.open(tiff) as tif:
    managed_tiff = ImageCms.profileToProfile(
        tif.convert("RGB"), ImageCms.ImageCmsProfile(io.BytesIO(tif.info["icc_profile"])),
        ImageCms.createProfile("sRGB"), outputMode="RGB")
    tiff_check = {"sameSize": jpg.size == tif.size,
                  "referenceJpegPixel60": list(jpg.convert("RGB").getpixel((60, 60))),
                  "tiffPixel60": list(tif.convert("RGB").getpixel((60, 60))),
                  "iccManagedTiffPixel60": list(managed_tiff.getpixel((60, 60)))}

with Image.open(OUT / "qa-bayer-srgb (2).png") as ref, Image.open(OUT / "qa-bayer-srgb (3).png") as crop:
    expected = ref.convert("RGB").crop((100, 0, 500, 400)).transpose(Image.Transpose.FLIP_LEFT_RIGHT)
    diff = ImageChops.difference(expected, crop.convert("RGB"))
    # Different operation order/16-bit resampling can cause small rounding changes.
    crop_check = {"size": list(crop.size), "expectedCenterCrop": [100, 0, 500, 400],
                  "expectedFlipHorizontal": True, "differenceExtrema8": list(diff.getextrema()),
                  "samples": [{"xy": [x, y], "expected": list(expected.getpixel((x, y))),
                               "actual": list(crop.convert("RGB").getpixel((x, y)))}
                              for x, y in [(80, 80), (320, 80), (80, 320), (320, 320)]]}

manifest = read_json(SESSION / "manifest.json")
stack_path = next(SESSION.glob("artifacts/multi-frame/*.stack.json"))
stack = read_json(stack_path)
stack_artifact = next(a for a in manifest["artifacts"] if a.get("sourceOperation") == "MultiFrameStack")
stack_png = Path(stack_artifact["filePath"])
with Image.open(stack_png) as im:
    alpha = im.convert("RGBA").getpixel((5, 5))[3]
    stack_check = {"sourceJpegsAreOpaque": all("A" not in Image.open(ROOT / "fixtures" / f"qa-stars-{i}.jpg").getbands() for i in [1, 2, 3]),
                   "actualPixelAlpha8": alpha, "expectedInteriorAlpha8": 255,
                   "crop": stack["OutputCrop"],
                   "transforms": [f["Transform"] for f in stack["Frames"]],
                   "exposureMultipliers": [f["ExposureMultiplier"] for f in stack["Frames"]],
                   "rejected": [f["Rejected"] for f in stack["Frames"]],
                   "timingsMs": stack["StageDurationsMs"]}

with Image.open(FIRST / "QA-Windows-20261020-01.png") as im:
    poster = {"size": list(im.size), "nonWhiteBounds": ImageChops.difference(im.convert("RGB"), Image.new("RGB", im.size, "white")).getbbox()}

source_copies = []
for session_path in SESSIONS.glob("*/manifest.json"):
    for media in read_json(session_path).get("media", []):
        fixture = ROOT / "fixtures" / media["displayName"]
        staged = Path(media["artifact"]["filePath"])
        if fixture.exists() and staged.exists():
            source_copies.append({"name": fixture.name, "fixtureSha256": sha(fixture),
                                  "stagedSha256": sha(staged), "identical": sha(fixture) == sha(staged)})

ns = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
tests = {}
for filename in ["razor-current.trx", "shared-current.trx", "all-current-x64-final.trx"]:
    counters = ET.parse(ROOT / filename).find("t:ResultSummary/t:Counters", ns)
    tests[filename] = counters.attrib

result = {"evidenceRoot": str(ROOT), "outputCount": len(outputs), "outputs": outputs,
          "checks": {"tiffColor": tiff_check, "squareFlip": crop_check,
                     "staticSky": stack_check, "poster": poster, "sourceCopies": source_copies},
          "testCounters": tests,
          "note": "GUI outputs decoded independently. Alpha, TIFF transfer function and EXIF retention failures are intentional observations, not accepted behavior. This is not a full macOS or online-account acceptance test."}

copies = {
    rotation: "rotation-jpeg.jpg", tiff: "rotation-tiff16.tiff",
    FIRST / "qa-orientation6.png": "orientation6-png16.png",
    FIRST / "QA-Windows-20261020-01.png": "poster-320-png16.png",
    OUT / "qa-bayer-srgb.png": "raw-dng-png16.png",
    OUT / "qa-bayer-srgb (1).png": "manual-curve-hsl-png16.png",
    OUT / "qa-bayer-srgb (2).png": "reference-grade-png16.png",
    OUT / "qa-bayer-srgb (3).png": "square-flip-png16.png",
    OUT / "qa-stars-1.png": "static-sky-png16.png",
    ROOT / "verified-output/tiff-color-comparison.png": "tiff-color-comparison.png",
    ROOT / "fixtures/qa-grid.tiff": "input-rgb8.tiff",
    ROOT / "fixtures/qa-bayer-srgb.dng": "input-bayer-srgb.dng",
    stack_path: "static-sky.stack.json",
    ROOT / "generate-dng.py": "generate-dng.py",
    ROOT / "publish/Templates/0FECA508393A4587A9296F2DD977E24A/config.json": "designer-config.json",
    ROOT / "razor-current.trx": "razor-current.trx",
    ROOT / "shared-current.trx": "shared-current.trx",
    ROOT / "all-current-x64-final.trx": "all-current-x64-final.trx",
}
for source, name in copies.items():
    shutil.copyfile(source, DEST / name)
(DEST / "artifact-verification.json").write_text(json.dumps(result, indent=2, ensure_ascii=False), encoding="utf-8")
print(json.dumps({"outputCount": len(outputs), "tiffColor": tiff_check, "squareFlip": crop_check,
                  "staticSky": stack_check, "poster": poster, "testCounters": tests}, indent=2, ensure_ascii=False))
