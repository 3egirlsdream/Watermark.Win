"""Read back actual Windows UI exports. Requires Pillow; never renders application output."""
import hashlib
import json
import struct
from pathlib import Path

from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parent


def inspect(path):
    with Image.open(path) as image:
        image.load()
        exif = image.getexif()
        data = path.read_bytes()
        bits = struct.unpack_from(">IIBBBBB", data, 16)[2] if image.format == "PNG" else image.tag_v2.get(258)
        return {
            "file": path.name, "sha256": hashlib.sha256(data).hexdigest(),
            "bytes": len(data), "size": image.size, "format": image.format,
            "bits": bits, "icc_bytes": len(image.info.get("icc_profile", b"")),
            "make": exif.get(271), "model": exif.get(272), "orientation": exif.get(274),
            "alpha_extrema": image.convert("RGBA").getchannel("A").getextrema(),
        }


def verify():
    records = [inspect(p) for p in sorted(ROOT.iterdir()) if p.suffix.lower() in {".png", ".tiff"}]
    by_name = {r["file"]: r for r in records}
    for name in ("color-png16.png", "color-tiff16.tiff"):
        item = by_name[name]
        assert item["make"] == "Audit Camera" and item["model"] == "Parity 600x400", item
        assert item["orientation"] == 1 and item["icc_bytes"] > 0, item
        assert item["bits"] == 16 or set(item["bits"]) == {16}, item
    with Image.open(ROOT / "color-png16.png") as png, Image.open(ROOT / "color-tiff16.tiff") as tiff:
        delta = ImageChops.difference(png.convert("RGB"), tiff.convert("RGB")).getextrema()
        assert delta == ((0, 0), (0, 0), (0, 0)), delta
    for name, size in (("static-sky-png16.png", (597, 398)), ("star-trail-png16.png", (600, 400))):
        item = by_name[name]
        assert tuple(item["size"]) == size and item["alpha_extrema"] == (255, 255), item
    assert tuple(by_name["poster-correct-png16.png"]["size"]) == (600, 400)
    config = json.loads((ROOT / "designer-config.json").read_text(encoding="utf-8-sig"))
    assert config["LayoutSchemaVersion"] == 2
    assert config["Texts"][0]["FontSize"] == 4
    assert "Windows 修复验收" in json.dumps(config, ensure_ascii=False)
    return {"files": records, "png_tiff_rgb_difference_extrema": delta,
            "note": "Correct poster was also visually read: Windows 修复验收; no X-T5 sample. rejected-poster is retained failure evidence, not an accepted output."}


if __name__ == "__main__":
    result = verify()
    (ROOT / "artifact-verification.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print("PASS: 5 accepted UI output samples verified; 1 rejected baseline recorded separately. Color, EXIF, bit depth, alpha and dimensions checked.")
