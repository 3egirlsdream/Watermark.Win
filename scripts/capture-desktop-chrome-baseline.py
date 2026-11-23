"""Generate rail/media geometry baselines solely from the original Razor browser reports."""
import hashlib
import json
from pathlib import Path

root = Path(__file__).resolve().parent.parent
names = ['rail-900', 'rail-1120', 'rail-1121', 'rail-1360', 'media-empty-274-126', 'media-empty-660-126', 'media-image-274-126', 'media-image-421-220', 'media-image-660-126', 'media-stars-274-220', 'media-missing-421-96']
sources = [f'Watermark.Razor/Components/Desktop/WMDesktop{name}.{ext}' for name in ['FeatureRail','MediaStrip'] for ext in ['razor','razor.css']]
result = {'provenance': 'Actual original Razor components, Masa theme and Windows CSS in Microsoft Edge; synthetic image, no photo pipeline.', 'sourceHashes': {p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper() for p in sources}, 'cases': []}
for name in names:
    sample = json.loads((root/f'artifacts/test-results/original-browser-chrome-{name}.json').read_text(encoding='utf-8-sig'))
    result['cases'].append({'name': name, 'viewport': sample['viewport'], 'rects': {selector: [item['rect'] for item in values] for selector,values in sample['elements'].items()}})
(root/'Watermark.Avalonia.Tests/Fixtures/DesktopChromeBrowserBaseline.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} original rail/media states, without native measurements.')
