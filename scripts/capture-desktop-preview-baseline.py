"""Capture preview geometry from the original Razor/browser reports only."""
import hashlib
import json
from pathlib import Path

root = Path(__file__).resolve().parent.parent
names = ['empty-274-390', 'empty-421-390', 'empty-580-673', 'empty-660-650', 'empty-1024-700', 'image-274-390', 'image-580-673', 'image-660-650', 'busy-660-650', 'original-660-650', 'color-660-650']
selectors = ['.preview-empty', '.preview-empty svg', '.preview-empty span', '.preview-toolbar', '.compare-hold', '.preview-action', '.preview-stage', '.preview-loading', '.original-badge']
sources = ['Watermark.Razor/Components/Desktop/WMDesktopPreviewWorkspace.razor', 'Watermark.Razor/Components/Desktop/WMDesktopPreviewWorkspace.razor.css', 'Watermark.Razor/Workspace/Components/WMWorkspacePreviewSurface.razor', 'Watermark.Razor/Workspace/Components/WMWorkspacePreviewSurface.razor.css']
data = {'provenance': 'Original desktop Razor component and Windows host CSS in Microsoft Edge. Synthetic 240x160 image; no image pipeline invocation. Native icons use Phosphor Regular as required by AGENTS.md; geometry retains the legacy icon sizes.', 'sourceHashes': {path: hashlib.sha256((root / path).read_bytes()).hexdigest().upper() for path in sources}, 'cases': []}
for name in names:
    sample = json.loads((root / f'artifacts/test-results/original-browser-preview-{name}.json').read_text(encoding='utf-8-sig'))
    scenario, width, height = name.split('-')
    assert sample['elements']['.mac-preview-workspace'][0]['rect']['width'] == int(width)
    data['cases'].append({'name': name, 'width': int(width), 'height': int(height), 'scenario': scenario, 'rects': {selector: [item['rect'] for item in sample['elements'][selector]] for selector in selectors}})
output = root / 'Watermark.Avalonia.Tests/Fixtures/DesktopPreviewBrowserBaseline.json'
output.parent.mkdir(parents=True, exist_ok=True)
output.write_text(json.dumps(data, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
print(f'Captured {len(names)} original preview states; native UI data was not used.')
