"""Capture only the original live browser states actually observed as collapsed."""
import hashlib
import json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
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
