"""Capture golden geometry from original-browser reports, never from the native UI."""
import hashlib
import json
from pathlib import Path

root = Path(__file__).resolve().parent.parent
names = ['default-340-1000', 'default-340-820', 'default-310-740', 'custom-340-820', 'png-340-820', 'directory-340-820', 'busy-340-820', 'results-340-820', 'pending-340-820', 'default-420-1000', 'scrolled-340-820', 'scrolled-310-600']
selectors = ['.export-block-heading', '.ghost-button', '.pending-export-note', '.wm-export-panel', '.wm-export-overview', '.wm-export-section', '.wm-export-choice', '.wm-export-choice-mark', '.wm-export-resolution', '.wm-export-number-input', '.wm-export-destination', '.wm-export-selected-directory', '.wm-retry', '.wm-export-progress', '.wm-export-results li', '.wm-export-actions', '.wm-export-run']
sources = ['Watermark.Razor/Components/Desktop/WMDesktopModeInspector.razor', 'Watermark.Razor/Components/Desktop/WMDesktopModeInspector.razor.css', 'Watermark.Razor/Workspace/Components/WMExportPanel.razor', 'Watermark.Razor/Workspace/Components/WMExportPanel.razor.css', 'Watermark.Win/wwwroot/index.html', 'Watermark.Win/wwwroot/css/app.css', 'Watermark.Win/wwwroot/css/windows.css']
baseline = {'provenance': 'Actual original Razor components, CSS isolation and Windows host CSS order in Microsoft Edge. Export directory binding corrected before capture. CSS pixels; native tests compare Avalonia DIP.', 'sourceHashes': {path: hashlib.sha256((root / path).read_bytes()).hexdigest().upper() for path in sources}, 'cases': []}
for name in names:
    data = json.loads((root / f'artifacts/test-results/original-browser-export-{name}.json').read_text(encoding='utf-8-sig'))
    scenario, width, height = name.split('-')
    assert data['viewport']['width'] == 1280 and data['viewport']['height'] == int(height)
    assert data['elements']['.mac-mode-inspector'][0]['rect']['width'] == int(width)
    baseline['cases'].append({'name': name, 'scenario': scenario, 'width': int(width), 'height': int(height), 'scroll': data['scroll'], 'rects': {selector: [element['rect'] for element in data['elements'][selector]] for selector in selectors}})
output = root / 'Watermark.Avalonia.Tests/Fixtures/DesktopExportBrowserBaseline.json'
output.parent.mkdir(parents=True, exist_ok=True)
output.write_text(json.dumps(baseline, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
print(f'Captured {len(names)} original-browser states; no native measurements were used.')
