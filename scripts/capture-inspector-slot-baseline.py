"""Capture source-only Edge data after /inspector-slot-compare completes."""
import hashlib
import json
from pathlib import Path

root = Path(__file__).resolve().parent.parent
cases = []
for name in ('container-first', 'container-middle', 'container-last', 'primary-first', 'primary-middle', 'primary-last', 'logo-first', 'logo-last', 'locked'):
    source = json.loads((root / f'artifacts/test-results/original-inspector-slot-{name}.json').read_text(encoding='utf-8'))
    assert source['viewport']['width'] == 1280
    origin = source['row']['rect']
    assert len(source['buttons']) == len(source['icons']) == 2
    def item(e):
        r = e['rect']
        return {**e, 'rect': {**r, 'x': r['x']-origin['x'], 'y': r['y']-origin['y']}}
    cases.append({'name': name, 'row': {'width': origin['width'], 'height': origin['height']},
                  'caption': item(source['caption']), 'detail': item(source['detail']),
                  'buttons': [item(e) for e in source['buttons']], 'icons': [item(e) for e in source['icons']], 'headings': source['headings']})
paths = ['Watermark.Razor/Components/Mac/MacSelectionInspector.razor', 'Watermark.Razor/Components/Mac/MacSelectionInspector.razor.css', 'Watermark.Razor/Components/Compatibility/WmIcon.razor', 'Watermark.Win/wwwroot/css/app.css', 'Watermark.Win/wwwroot/css/windows.css']
output = root / 'Watermark.Avalonia.Tests/Fixtures/DesktopInspectorSlotBrowserBaseline.json'
output.write_text(json.dumps({'provenance': source['provenance'], 'viewport': source['viewport'], 'sourceSha256': {p: hashlib.sha256((root/p).read_bytes()).hexdigest() for p in paths}, 'cases': cases}, ensure_ascii=False, indent=2)+'\n', encoding='utf-8')
print(f'Captured {len(cases)} original desktop slot cases: {output}')
