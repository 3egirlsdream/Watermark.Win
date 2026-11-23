"""Capture original, live Blazor/Masa field states; never read native values."""
import hashlib,json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
names=[prefix+state for prefix in ['', 'blank-'] for state in ['initial','filled-focus','empty-focus','empty-blur','space-focus','space-blur','refilled-focus','refilled-blur']]
sources=['Watermark.Razor/Components/WMNewPosterTemplateDialog.razor','Watermark.Razor/Components/WMNewPosterTemplateDialog.razor.css','Watermark.Win/wwwroot/css/app.css','Watermark.Win/wwwroot/css/windows.css']
data={'provenance':'Original WMNewPosterTemplateDialog, actual Masa 1.11.9 JS modules and interactive Blazor server events in Edge. Initial state is seeded before component parameters; DOM focus/input/change/blur events drive the original production component. Measurements wait 900ms for its 600ms error-label animation and transitions to settle. No native measurements. This proves steady field state, not exact animated frames, WebView keyboard/IME or full application behavior.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper()for p in sources},'cases':[json.loads((root/f'artifacts/test-results/original-live-new-template-{name}.json').read_text(encoding='utf-8-sig'))for name in names]}
path=root/'Watermark.Avalonia.Tests/Fixtures/NewTemplateLiveFieldBaseline.json'
path.write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} live original field states.')
