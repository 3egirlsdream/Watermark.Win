"""Extract source-only Edge measurements; run after /inspector-compare completes."""
import hashlib
import json
from pathlib import Path

root = Path(__file__).resolve().parent.parent
cases = []
for name in ("canvas-empty", "canvas-filled", "container-empty", "container-filled", "container-locked", "logo-empty", "logo-filled"):
    source = json.loads((root / f"artifacts/test-results/original-inspector-resource-{name}.json").read_text("utf-8"))
    assert source["viewport"]["width"] == 1280, "Desktop viewport required; narrow iframes activate touch CSS."
    elements = source["elements"]
    row = elements[".resource-field"][0]["rect"]
    def relative(element):
        rect = element["rect"]
        return {"x": rect["x"]-row["x"], "y": rect["y"]-row["y"], "width":rect["width"], "height":rect["height"]}
    def item(element):
        return {"text":element["text"], "rect":relative(element), **{key:element[key] for key in ("fontSize", "fontWeight", "lineHeight", "letterSpacing", "color", "background", "borderRadius", "padding", "opacity")}}
    cases.append({"name":name, "row":{"width":row["width"], "height":row["height"]},
        "caption":item(elements[".resource-field span"][0]), "detail":item(elements[".resource-field small"][0]),
        "buttons":[item(e) for e in elements[".resource-field button"]],
        "content":[item(e) for e in elements[".resource-field button .m-btn__content"]]})
target=root / "Watermark.Avalonia.Tests/Fixtures/DesktopInspectorResourceBrowserBaseline.json"
source_paths = ["Watermark.Razor/Components/Mac/MacSelectionInspector.razor", "Watermark.Razor/Components/Mac/MacSelectionInspector.razor.css", "Watermark.Win/wwwroot/css/app.css", "Watermark.Win/wwwroot/css/windows.css"]
hashes = {p:hashlib.sha256((root/p).read_bytes()).hexdigest() for p in source_paths}
target.write_text(json.dumps({"provenance":source["provenance"], "viewport":source["viewport"], "sourceSha256":hashes, "cases":cases},ensure_ascii=False,indent=2)+"\n",encoding="utf-8")
print(f"Captured {len(cases)} original desktop cases: {target}")
