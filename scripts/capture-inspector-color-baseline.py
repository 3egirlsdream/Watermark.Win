"""Save measured geometry from the original browser color controls."""
import hashlib
import json
import sys
from pathlib import Path
root=Path(__file__).resolve().parent.parent
expanded="--expanded" in sys.argv[1:]
if expanded:
    entries={}
    for name in ("open-alpha","open-wide","open-locked","open-zero"):
        capture=(root/f"artifacts/test-results/original-inspector-color-{name}.json").read_bytes()
        sample=json.loads(capture)
        original=sample["elements"]
        assert sample["name"]==name and sample["viewport"]["width"]==1280
        assert len(original[".color-palette"])==1 and len(original[".quick-color"])==16
        locked=name=="open-locked"
        assert original[".color-expand-button"][0]["disabled"]==locked
        assert original[".mac-slider-control"][0]["disabled"]==locked
        origin=original[".mac-color-input"][0]["rect"]
        elements={}
        for selector, items in original.items():
            elements[selector]=[]
            for item in items:
                rect=item["rect"]
                measured={"rect":[rect["x"]-origin["x"],rect["y"]-origin["y"],rect["width"],rect["height"]]}
                for prop in ("value","opacity","disabled"):
                    if prop in item:
                        measured[prop]=item[prop]
                if selector in (".color-label",".palette-copy strong",".palette-copy span",".mac-slider-label",".mac-slider-value"):
                    for prop in ("text","fontSize","fontWeight","lineHeight","color"):
                        measured[prop]=item[prop]
                elements[selector].append(measured)
        entries[name]={"captureSha256":hashlib.sha256(capture).hexdigest(),"elements":elements}
    result={"provenance":"Windows WebView2 measurements of original MacColorInput, MacSlider and host CSS, with open state seeded by the reference harness.","cases":entries}
    path=root/"Watermark.Avalonia.Tests/Fixtures/DesktopInspectorExpandedColorBrowserBaseline.json"
    path.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")
    print(path)
    sys.exit(0)
cases=[]
for name in ("closed-alpha","closed-rgb","empty","invalid"):
    source=json.loads((root/f"artifacts/test-results/original-inspector-color-{name}.json").read_text("utf-8"))
    assert source["viewport"]["width"]==1280
    assert not source["elements"][".color-palette"], "This fixture only covers live collapsed states."
    rect=source["elements"][".mac-color-input"][0]["rect"]
    elements={}
    for selector in (".mac-color-input",".color-label",".color-control-row",".color-preview",".color-text-input",".color-expand-button",".color-expand-button svg"):
        element=source["elements"][selector][0].copy();box=element["rect"].copy();box["x"]-=rect["x"];box["y"]-=rect["y"];element["rect"]=box;elements[selector]=element
    cases.append({"name":name,"elements":elements})
paths=["Watermark.Razor/Components/Mac/MacColorInput.razor","Watermark.Razor/Components/Mac/MacColorInput.razor.css","Watermark.Razor/Components/Mac/MacSlider.razor","Watermark.Razor/Components/Mac/MacSlider.razor.css"]
result={"provenance":source["provenance"],"scope":"Four collapsed states only; expanded palette browser geometry remains unverified because Windows capture timed out.","viewport":source["viewport"],"sourceSha256":{p:hashlib.sha256((root/p).read_bytes()).hexdigest() for p in paths},"cases":cases}
(root/"Watermark.Avalonia.Tests/Fixtures/DesktopInspectorColorBrowserBaseline.json").write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")
print("Captured four original collapsed color states; expanded states are not claimed.")
