"""Generate sidebar baselines from original Razor/browser reports only."""
import hashlib
import json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
names=['crop-260-600','crop-300-600','crop-300-300','color-empty-260-600','color-empty-300-600','color-presets-260-600','color-selected-300-600','color-reference-260-600','color-reference-300-400','multi-260-600','multi-300-260','multi-missing-300-600']
sources=['Watermark.Razor/Components/Desktop/WMDesktopModeSidebar.razor','Watermark.Razor/Components/Desktop/WMDesktopModeSidebar.razor.css','Watermark.Win/wwwroot/css/app.css']
data={'provenance':'Actual original WMDesktopModeSidebar, Masa theme and Windows host styles in Microsoft Edge; static synthetic reference/media only.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper() for p in sources},'cases':[]}
for name in names:
    sample=json.loads((root/f'artifacts/test-results/original-browser-sidebar-{name}.json').read_text(encoding='utf-8-sig'))
    data['cases'].append({'name':name,'rects':{selector:[item['rect'] for item in values] for selector,values in sample['elements'].items()}})
(root/'Watermark.Avalonia.Tests/Fixtures/DesktopSidebarBrowserBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} original sidebar states; native measurements were not used.')
