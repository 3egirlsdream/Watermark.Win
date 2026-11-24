import hashlib
import json
from pathlib import Path

repo = Path(__file__).resolve().parents[1]
fixtures = repo / "Watermark.Avalonia.Tests/Fixtures"
field_baseline = json.loads((fixtures / "DesktopTextContentBrowserBaseline.json").read_text(encoding="utf-8-sig"))
cases = {}
for name in ("literal", "model", "break", "empty"):
    capture = (repo / f"artifacts/test-results/original-text-content-segment-{name}.json").read_bytes()
    data = json.loads(capture)
    assert data["name"] == f"segment-{name}"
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
(fixtures / "DesktopTextSegmentBrowserBaseline.json").write_text(
    json.dumps(baseline, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
)
