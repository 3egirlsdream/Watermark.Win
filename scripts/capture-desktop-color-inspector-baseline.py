"""Capture only actual original Razor/browser color inspector measurements."""
import hashlib,json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
names=['basic-310-740','basic-340-820','basic-420-1000','closed-340-600','curves-310-740','red-340-820','green-340-820','blue-420-1000','hsl-310-740','hslblue-340-820','reference-310-740','reference-340-820','auto-340-820','noimage-340-820','disabled-340-820','modified-310-740','scrolled-310-400','short-340-400']
sources=['Watermark.Razor/Components/Desktop/WMDesktopModeInspector.razor','Watermark.Razor/Components/Desktop/WMDesktopModeInspector.razor.css','Watermark.Razor/Components/Mac/MacSlider.razor','Watermark.Razor/Components/Mac/MacSlider.razor.css','Watermark.Razor/Workspace/Components/WMMobileMasterCurve.razor','Watermark.Razor/Workspace/Components/WMMobileMasterCurve.razor.css','Watermark.Win/wwwroot/css/app.css']
data={'provenance':'Actual original color inspector, MacSlider and compact WMMobileMasterCurve, original host CSS and Masa theme in Edge. SSR fixture initializes original private selection state. No native geometry is used.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper() for p in sources},'cases':[]}
for name in names:
 d=json.loads((root/f'artifacts/test-results/original-browser-color-inspector-{name}.json').read_text(encoding='utf-8-sig'));data['cases'].append({'name':name,'rects':{k:[v['rect'] for v in values] for k,values in d['elements'].items()},'texts':{k:[v['text'] for v in values] for k,values in d['elements'].items()},'curveColors':{'background':d['elements']['.wm-curve-graph'][0]['backgroundColor'],'node':d['elements']['.wm-curve-node'][2]['fill']} if d['elements']['.wm-curve-graph'] else None})
(root/'Watermark.Avalonia.Tests/Fixtures/DesktopColorInspectorBrowserBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} original color inspector states.')
