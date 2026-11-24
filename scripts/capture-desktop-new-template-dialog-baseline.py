"""Original-only live browser rectangles plus unmodified Masa SSR/CSS scrim defaults."""
import hashlib,json,re
from pathlib import Path
root=Path(__file__).resolve().parent.parent
read=lambda path:json.loads(path.read_text(encoding='utf-8-sig'))
sources=['Watermark.Razor/BlazorPages/MainViewOSX.razor','Watermark.Razor/BlazorPages/WMDesktopAuxiliaryPage.razor','Watermark.Razor/Components/WMNewPosterTemplateDialog.razor','Watermark.Razor/Components/WMNewPosterTemplateDialog.razor.css']
assert all('ContentStyle="padding:0;background:transparent;box-shadow:none;overflow:visible;"' in (root/p).read_text(encoding='utf-8-sig')for p in sources[:2])
defaults=read(root/'artifacts/test-results/original-desktop-overlay-defaults.json')
assert 'background-color: #000000' in defaults['markup']
css=Path.home()/'.nuget/packages/masa.blazor/1.11.9/staticwebassets/css/masa-blazor.min.css'
rule=re.search(r'\.m-overlay__scrim\{opacity:[^}]+\}',css.read_text(encoding='utf-8-sig')).group()
assert rule=='.m-overlay__scrim{opacity:var(--m-overlay-opacity,.32)}'
cases=[]
for name in ['desktop-initial','desktop-short-initial']:
    report=read(root/f'artifacts/test-results/original-live-new-template-{name}.json')
    cases.append({'name':name,'viewport':report['viewport'],'dialog':report['elements']['.m-dialog'][0]['rect'],'card':report['elements']['.new-template-dialog'][0]['rect']})
data={'provenance':'Original live Edge MDialog rectangles previously captured; no native values. Scrim color is from unmodified Masa.Blazor 1.11.9 server-rendered MOverlay; opacity from the shipped CSS. No new browser screenshot was available in this scope.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper()for p in sources},'scrim':{'color':'#000000','opacity':.32,'cssRule':rule,'packageCssSha256':hashlib.sha256(css.read_bytes()).hexdigest().upper(),'serverRender':defaults},'cases':cases}
(root/'Watermark.Avalonia.Tests/Fixtures/DesktopNewTemplateDialogBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print('Captured 2 original dialog rectangles and package scrim defaults; no native values.')
