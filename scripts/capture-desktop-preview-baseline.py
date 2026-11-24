"""Capture preview geometry from the original Razor/browser reports only."""
import hashlib
import json
from pathlib import Path

root = Path(__file__).resolve().parent.parent
names = [
    'empty-274-390', 'empty-421-390', 'empty-580-673', 'empty-660-650', 'empty-1024-700',
    'image-274-390', 'image-300-390', 'image-320-390', 'image-334-390', 'image-348-390',
    'image-369-390', 'image-370-390', 'image-580-673', 'image-660-650',
    'busy-660-650', 'original-660-650', 'color-660-650',
]
selectors = ['.preview-empty', '.preview-empty svg', '.preview-empty span', '.preview-toolbar', '.mode-pill', '.compare-hold', '.preview-action', '.preview-stage', '.preview-loading', '.original-badge']
sources = ['Watermark.Razor/Components/Desktop/WMDesktopPreviewWorkspace.razor', 'Watermark.Razor/Components/Desktop/WMDesktopPreviewWorkspace.razor.css', 'Watermark.Razor/Workspace/Components/WMWorkspacePreviewSurface.razor', 'Watermark.Razor/Workspace/Components/WMWorkspacePreviewSurface.razor.css']
data = {'provenance': 'Original desktop Razor component and Windows host CSS in WebView2. Synthetic 240x160 image; no image pipeline invocation. Native icons use Phosphor Regular as required by AGENTS.md; geometry retains the legacy icon sizes.', 'sourceHashes': {path: hashlib.sha256((root / path).read_bytes()).hexdigest().upper() for path in sources}, 'cases': []}
interaction = {}
for state in ['hold-focus', 'exif-idle', 'exif-focus', 'exif-hover']:
    trace = (root / f'artifacts/test-results/original-browser-preview-toolbar-{state}.json').read_bytes()
    snapshot = json.loads(trace)
    interaction[state] = {key: snapshot[key] for key in ['focusVisible', 'hovered', 'outline', 'overlayOpacity', 'overlayColor']}
    interaction[state]['traceSha256'] = hashlib.sha256(trace).hexdigest().upper()
assert interaction['hold-focus']['focusVisible'] and interaction['exif-focus']['focusVisible']
assert interaction['exif-hover']['hovered'] and not interaction['exif-idle']['hovered']
data['toolbarInteraction'] = interaction
for name in names:
    sample = json.loads((root / f'artifacts/test-results/original-browser-preview-{name}.json').read_text(encoding='utf-8-sig'))
    scenario, width, height = name.split('-')
    assert sample['elements']['.mac-preview-workspace'][0]['rect']['width'] == int(width)
    rects = {selector: [item['rect'] for item in sample['elements'][selector]] for selector in selectors}
    rects['.preview-action svg'] = [sample['exifIcon']['rect']] if sample['exifIcon'] else []
    data['cases'].append({
        'name': name, 'width': int(width), 'height': int(height), 'scenario': scenario, 'rects': rects,
        'toolbarLineCounts': {selector: len(lines) for selector, lines in sample['toolbarTextLines'].items()},
    })
output = root / 'Watermark.Avalonia.Tests/Fixtures/DesktopPreviewBrowserBaseline.json'
output.parent.mkdir(parents=True, exist_ok=True)
output.write_text(json.dumps(data, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
print(f'Captured {len(names)} original preview states; native UI data was not used.')
