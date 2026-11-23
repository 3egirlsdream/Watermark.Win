"""Capture crop inspector baselines from the actual original Razor/browser only."""
import hashlib
import json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
names=['default-310-740','default-340-820','default-420-1000','short-310-400','modified-340-820','open-340-820','open-310-600','open-420-600','no-source-340-820']
sources=['Watermark.Razor/Components/Desktop/WMDesktopModeInspector.razor','Watermark.Razor/Components/Desktop/WMDesktopModeInspector.razor.css','Watermark.Razor/Workspace/Components/WMCropControls.razor','Watermark.Razor/Workspace/Components/WMCropControls.razor.css','Watermark.Razor/Components/Mac/MacInspectorSlider.razor','Watermark.Razor/Components/Mac/MacInspectorSlider.razor.css','Watermark.Win/wwwroot/css/app.css']
data={'provenance':'Original crop inspector, WMCropControls, Windows host CSS, Masa 1.11.9 MAppThemeStylesheet in Microsoft Edge. Expanded cases initialize only the original private straightenOpen flag through the SSR fixture component activator. No native measurements used.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper() for p in sources},'cases':[]}
for name in names:
    sample=json.loads((root/f'artifacts/test-results/original-browser-crop-inspector-{name}.json').read_text(encoding='utf-8-sig'))
    data['cases'].append({'name':name,'rects':{selector:[v['rect'] for v in values] for selector,values in sample['elements'].items()},'texts':{selector:[v['text'] for v in values] for selector,values in sample['elements'].items()},'primaryBackground':sample['elements']['.primary-button'][0]['background']})
(root/'Watermark.Avalonia.Tests/Fixtures/DesktopCropInspectorBrowserBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} original crop inspector states.')
