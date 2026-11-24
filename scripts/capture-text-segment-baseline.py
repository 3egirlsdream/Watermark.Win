import hashlib
import json
import sys
from pathlib import Path

repo = Path(__file__).resolve().parents[1]
fixtures = repo / "Watermark.Avalonia.Tests/Fixtures"
field_baseline = json.loads((fixtures / "DesktopTextContentBrowserBaseline.json").read_text(encoding="utf-8-sig"))
group = "source" if "--sources" in sys.argv[1:] else "segment"
names = ("default", "long", "missing", "single") if group == "source" else ("literal", "model", "break", "empty")
cases = {}
for name in names:
    capture = (repo / f"artifacts/test-results/original-text-content-{group}-{name}.json").read_bytes()
    data = json.loads(capture)
    assert data["name"] == f"{group}-{name}"
    if group == "source":
        assert len(data["segment"][".source-row"]) == (name != "single")
    else:
        assert len(data["segment"][".secondary-command"]) == 3
        assert len(data["segment"][".segment-settings"]) == (name != "empty")
    cases[name] = {
        "captureSha256": hashlib.sha256(capture).hexdigest(),
        "viewport": data["viewport"],
        "elements": data["segment"],
    }
baseline = {
    "provenance": "Original ExifConfig and persistent MDialog in the Windows WebView2 reference host.",
    "sourceSha256": field_baseline["sourceSha256"],
    "cases": cases,
}
(fixtures / f"DesktopText{group.capitalize()}BrowserBaseline.json").write_text(
    json.dumps(baseline, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
)
