"""Preserve earlier bounds and the live eight-case original Edge layout capture."""
import hashlib
import json
from pathlib import Path
root=Path(__file__).resolve().parent.parent
previous=json.loads((root/'Watermark.Avalonia.Tests/Fixtures/DesktopInspectorResourceBrowserBaseline.json').read_text(encoding='utf-8'))
for path,expected in previous['sourceSha256'].items():assert hashlib.sha256((root/path).read_bytes()).hexdigest()==expected
cases=[]
for name in ('container-empty','container-filled','container-locked','logo-empty','logo-filled'):
 p=root/f'artifacts/test-results/original-inspector-resource-{name}.json'
 d=json.loads(p.read_text(encoding='utf-8'));groups=d['elements']['.inspector-group']
 style=next(g for g in groups if g['text'].startswith('尺寸'))
 transform=next(g for g in groups if g['text'].startswith('变换'))
 cases.append({'name':name,'style':{'width':style['rect']['width'],'height':style['rect']['height']},'transform':{'width':transform['rect']['width'],'height':transform['rect']['height']},'padding':style['padding'],'gap':style['gap'],'rawCaptureSha256':hashlib.sha256(p.read_bytes()).hexdigest()})
paths=[*previous['sourceSha256'],'Watermark.Razor/Components/Mac/MacNodeStyleInspector.razor','Watermark.Razor/Components/Mac/MacTransformInspector.razor']
live=[]
for name in ('container-percent','container-auto','container-anchored','flow','logo-wide','text','line','locked'):
 p=root/f'artifacts/test-results/original-inspector-layout-{name}.json';data=json.loads(p.read_text(encoding='utf-8'));assert data['viewport']['width']==1280
 def block(value):
  if value is None:return None
  origin=value['row']['rect']
  def rect(r):return {**r,'x':r['x']-origin['x'],'y':r['y']-origin['y']}
  return {'rect':{'width':origin['width'],'height':origin['height']},'headings':[{'text':h['text'],'rect':rect(h['rect']),'fontSize':h['fontSize'],'fontWeight':h['fontWeight'],'lineHeight':h['lineHeight']} for h in value['headings']], 'children':[{'classes':c['classes'],'rect':rect(c['rect'])} for c in value['children']], 'sizeRows':[rect(r['rect']) for r in value['sizeRows']], 'reset':None if value['reset'] is None else {'text':value['reset']['text'],'rect':rect(value['reset']['rect'])},'numbers':[{'label':n['input'].get('text',''),'rect':rect(n['row']['rect']),'range':rect(n['range']['rect']),'readout':rect(n['readout']['rect'])} for n in value['numbers']]}
 live.append({'name':name,'style':block(data['style']),'transform':block(data['transform']),'groups':[g['headings'] for g in data['groups']],'rawCaptureSha256':hashlib.sha256(p.read_bytes()).hexdigest()})
output=root/'Watermark.Avalonia.Tests/Fixtures/DesktopInspectorLayoutBrowserBaseline.json'
output.write_text(json.dumps({'provenance':'Unmodified original Edge components/CSS only: five earlier section bounds and eight new detailed live layout cases; no native measurements.', 'viewport':data['viewport'],'sourceSha256':{p:hashlib.sha256((root/p).read_bytes()).hexdigest() for p in paths},'cases':cases,'liveCases':live},ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Preserved {len(cases)} earlier and {len(live)} live source browser measurements: {output}')
