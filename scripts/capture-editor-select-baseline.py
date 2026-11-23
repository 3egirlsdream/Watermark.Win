"""Capture actual original editor controls; native measurements are never read."""
import hashlib,json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
names=['mac-font-340','mac-missing-340','mac-bind-340','content-980','style-240','style-missing-240','touch-mac-font-390','touch-mac-missing-390','touch-mac-bind-390','touch-content-390','touch-style-240','touch-style-missing-240']
sources=['Watermark.Razor/Components/Mac/MacSelectionInspector.razor','Watermark.Razor/Components/Mac/MacSelectionInspector.razor.css','Watermark.Razor/Components/ExifConfig.razor','Watermark.Razor/Components/ExifConfig.razor.css','Watermark.Razor/Components/CompactFontStyleEditor.razor','Watermark.Razor/Components/CompactFontStyleEditor.razor.css','Watermark.Razor/Components/Compatibility/WmSelect.razor','Watermark.Razor/Components/Compatibility/WmSelect.razor.css','Watermark.Win/wwwroot/css/app.css']
data={'provenance':'Actual MacSelectionInspector, ExifConfig and CompactFontStyleEditor in Edge, original CSS/Masa theme; opened by SSR activator. Deterministic empty reference font directory. No native measurements. Only shared control internals are compared; outer editor layouts are not normalized into claimed parity.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper()for p in sources},'cases':[json.loads((root/f'artifacts/test-results/original-browser-editor-select-{name}.json').read_text(encoding='utf-8-sig'))for name in names]}
(root/'Watermark.Avalonia.Tests/Fixtures/EditorSelectBrowserBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(names)} original editor select states.')
