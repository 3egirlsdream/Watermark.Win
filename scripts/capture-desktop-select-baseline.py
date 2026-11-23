"""Capture only original WmSelect DOM measurements, never native results."""
import hashlib,json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
names=['closed-240','open-240','selected-240','narrow-140','wide-340','dark-240','disabled-240','readonly-240','empty-240','many-240','touch-240','focus-240','content-240']
sources=['Watermark.Razor/Components/Compatibility/WmSelect.razor','Watermark.Razor/Components/Compatibility/WmSelect.razor.css','Watermark.Win/wwwroot/css/app.css']
data={'provenance':'Original WmSelect rendered in Edge with original scoped CSS and Masa theme; static SSR activator opens the original component. No native measurements or interaction claims. Content-box emulates the actual multi-frame inspector inheritance.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper() for p in sources},'cases':[]}
for name in names:
 d=json.loads((root/f'artifacts/test-results/original-browser-select-{name}.json').read_text(encoding='utf-8-sig'))
 data['cases'].append(d)
(root/'Watermark.Avalonia.Tests/Fixtures/DesktopSelectBrowserBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} original select states.')
