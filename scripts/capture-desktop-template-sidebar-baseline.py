"""Capture only original Razor/browser template sidebar measurements."""
import hashlib
import json
from pathlib import Path
root = Path(__file__).resolve().parent.parent
names = ['cards-260-600','cards-300-600','selected-300-600','empty-260-400','empty-300-600','missing-260-600','many-300-300','many-260-600']
sources = ['Watermark.Razor/Components/Desktop/WMDesktopModeSidebar.razor','Watermark.Razor/Components/Desktop/WMDesktopModeSidebar.razor.css','Watermark.Win/wwwroot/css/app.css']
data = {'provenance':'Actual original WMDesktopModeSidebar Template mode, Masa theme and Windows host CSS in Microsoft Edge; synthetic templates only.', 'sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper() for p in sources}, 'cases':[]}
for name in names:
    sample = json.loads((root/f'artifacts/test-results/original-browser-template-sidebar-{name}.json').read_text(encoding='utf-8-sig'))
    data['cases'].append({'name':name,'rects':{selector:[item['rect'] for item in values] for selector,values in sample['elements'].items()}})
(root/'Watermark.Avalonia.Tests/Fixtures/DesktopTemplateSidebarBrowserBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} original template sidebar states; native measurements were not read.')
