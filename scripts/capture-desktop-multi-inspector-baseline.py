"""Generate multi-frame inspector fixtures from the original browser only."""
import hashlib,json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
names=['default-310-740','default-340-820','default-420-1000','empty-310-600','empty-340-820','sky-340-820','unavailable-340-820','busy-340-820','many-310-600','advanced-340-820','advanced-310-1000','scrolled-310-400']
sources=['Watermark.Razor/Components/Desktop/WMDesktopModeInspector.razor','Watermark.Razor/Components/Desktop/WMDesktopModeInspector.razor.css','Watermark.Razor/Components/Compatibility/WmSelect.razor','Watermark.Razor/Components/Compatibility/WmSelect.razor.css','Watermark.Win/wwwroot/css/app.css']
data={'provenance':'Original WMDesktopModeInspector MultiFrame, actual CSS and Masa theme in Edge. Expanded details use original DOM open attribute. No native measurements.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper() for p in sources},'cases':[]}
for name in names:
 d=json.loads((root/f'artifacts/test-results/original-browser-multi-inspector-{name}.json').read_text(encoding='utf-8-sig'))
 data['cases'].append({'name':name,'rects':{k:[v['rect'] for v in values] for k,values in d['elements'].items()},'texts':{k:[v['text'] for v in values] for k,values in d['elements'].items()}})
(root/'Watermark.Avalonia.Tests/Fixtures/DesktopMultiInspectorBrowserBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} original multi-frame inspector states.')
