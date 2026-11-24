"""Capture the original Edge toolbar DOM; never reads native control measurements."""
import hashlib
import json
from pathlib import Path

root = Path(__file__).resolve().parent.parent
names = ['desktop-clean', 'desktop-dirty', 'desktop-short', 'desktop-maximum', 'desktop-long', 'desktop-saving', 'desktop-instance']
cases = []
for name in names:
    path = root / f'artifacts/test-results/original-designer-toolbar-{name}.json'
    data = json.loads(path.read_text(encoding='utf-8'))
    assert data['elements']['.template-name'][0]['text'] and data['elements']['.zoom-readout'][0]['text'] != '0%'
    for button in data['buttons']:
        button.pop('html', None)
    cases.append({'name': name, **data, 'rawCaptureSha256': hashlib.sha256(path.read_bytes()).hexdigest()})
sources = ['Watermark.Razor/Components/Mac/MacDesignerToolbar.razor', 'Watermark.Razor/Components/Mac/MacDesignerToolbar.razor.css',
           'Watermark.Razor/Components/Compatibility/WmIcon.razor', 'Watermark.Win/wwwroot/css/app.css',
           'Watermark.Win/wwwroot/css/google.css', 'Watermark.Win/wwwroot/css/windows.css']
result = {'provenance': 'Seven live original Edge MacDesignerToolbar cases with unmodified original Razor/CSS and Masa.Blazor 1.11.9. No native measurements.',
          'sourceSha256': {p: hashlib.sha256((root/p).read_bytes()).hexdigest() for p in sources}, 'cases': cases}
output = root / 'Watermark.Avalonia.Tests/Fixtures/DesktopDesignerToolbarBrowserBaseline.json'
output.write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
print(output)
