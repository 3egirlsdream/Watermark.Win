import hashlib
import json
from pathlib import Path

root = Path('.')
reports = root / 'artifacts/test-results'
sources = [
    'Watermark.Razor/Components/Desktop/WMDesktopTemplateMarket.razor',
    'Watermark.Razor/Components/Desktop/WMDesktopTemplateMarket.razor.css',
    'Watermark.Razor/Components/Desktop/WMDesktopAuxiliaryShell.razor.css',
]
geometry = ['toolbar', 'tabs', 'category', 'field', 'input', 'searchIcon', 'clear', 'clearIcon', 'submit', 'refresh',
            'refreshIcon', 'refreshText', 'results', 'card', 'preview', 'placeholder', 'badge', 'downloaded', 'download',
            'recommend', 'name', 'creator', 'seal', 'count', 'countIcon', 'finish', 'empty', 'emptyIcon', 'emptyTitle', 'emptyText']
cases = []
for name, viewport in [('compact', 900), ('boundary', 1040), ('above', 1041), ('wide', 1280), ('empty', 900)]:
    raw = (reports / f'original-template-market-{name}.json').read_bytes()
    info = json.loads(raw)
    assert info['viewport'] == viewport and info['width'] - info['resultsClientWidth'] == 11
    cases.append({
        'name': name, 'viewport': viewport, 'width': info['width'], 'height': info['height'],
        'traceSha256': hashlib.sha256(raw).hexdigest().upper(),
        'rects': {key: [[item[axis] for axis in ('x', 'y', 'width', 'height')] for item in info['elements'][key]] for key in geometry},
    })
output = root / 'Watermark.Avalonia.Tests/Fixtures/DesktopTemplateMarketBrowserBaseline.json'
header = {'provenance': 'Original Razor template market in the auxiliary shell with synthetic records, captured in Windows WebView2.',
          'sourceHashes': {path: hashlib.sha256((root / path).read_bytes()).hexdigest().upper() for path in sources}}
lines = json.dumps(header, ensure_ascii=False, indent=2).splitlines()[:-1]
lines[-1] += ','
lines.append('  "cases": [')
for case in cases:
    lines.append('    {')
    for key in ['name', 'viewport', 'width', 'height', 'traceSha256']:
        lines.append(f'      {json.dumps(key)}: {json.dumps(case[key])},')
    lines.append('      "rects": {')
    lines.extend(f'        {json.dumps(key)}: {json.dumps(values)}' + (',' if key != geometry[-1] else '')
                 for key, values in case['rects'].items())
    lines.extend(['      }','    }' + (',' if case != cases[-1] else '')])
lines.extend(['  ]','}'])
output.write_text('\n'.join(lines) + '\n', encoding='utf-8')
