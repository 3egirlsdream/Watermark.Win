"""Read original fullscreen MDialog reports; no native measurements."""
import hashlib,json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
names=['mobile390','mobile768','mobile310','desktop-short']
sources=['Watermark.Razor/BlazorPages/Mobile/MobileTemplates.razor','Watermark.Razor/Components/WMNewPosterTemplateDialog.razor','Watermark.Razor/Components/WMNewPosterTemplateDialog.razor.css','Watermark.Razor/Components/Compatibility/WmSelect.razor.css','Watermark.Win/wwwroot/css/app.css']
data={'provenance':'Real original MDialog plus WMNewPosterTemplateDialog and Masa 1.11.9 JavaScript in Edge iframes. Source fullscreen/padding/persistent attributes come from the original mobile caller; desktop short state uses the actual desktop caller attributes. Original-only values. The mouse-browser768px case has32px select rows; native touch tablet has42px. The310px mouse browser reserves a15px scrollbar; it is evidence for whole-card scroll, not proof of coarse-pointer mobile scrollbar pixels.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper()for p in sources},'cases':[json.loads((root/f'artifacts/test-results/original-live-new-template-{name}-initial.json').read_text(encoding='utf-8-sig'))for name in names]}
(root/'Watermark.Avalonia.Tests/Fixtures/MobileNewTemplateOuterBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} original outer-dialog states.')
