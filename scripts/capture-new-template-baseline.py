"""Read only original WMNewPosterTemplateDialog browser measurements."""
import hashlib,json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
names=['follow-400','fixed-400','fixed-no-primary-400','fixed-portrait-400','picked-follow-400','picked-fixed-400','error-fixed-400','busy-fixed-400','blank-follow-400','touch-follow-390','touch-fixed-390','touch-picked-fixed-390','touch-error-fixed-310','touch-busy-fixed-390']
sources=['Watermark.Razor/Components/WMNewPosterTemplateDialog.razor','Watermark.Razor/Components/WMNewPosterTemplateDialog.razor.css','Watermark.Razor/Components/Compatibility/WmSelect.razor','Watermark.Razor/Components/Compatibility/WmSelect.razor.css','Watermark.Win/wwwroot/css/app.css']
data={'provenance':'Actual original WMNewPosterTemplateDialog with Masa 1.11.9 and original host/scoped CSS in Edge. SSR activator seeds original private state. Original button/card component styles, including CSS isolation boundaries, are measured as rendered. No native values. MTextField JS-driven input value/glyphs, legend gap/focus and dynamic validation are not proven by static SSR. Native input binding is verified separately, not compared with the empty SSR DOM value.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper()for p in sources},'cases':[json.loads((root/f'artifacts/test-results/original-browser-new-template-{name}.json').read_text(encoding='utf-8-sig'))for name in names]}
(root/'Watermark.Avalonia.Tests/Fixtures/NewTemplateBrowserBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} original new-template states.')
