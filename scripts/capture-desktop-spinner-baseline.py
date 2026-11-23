"""Capture original browser circle/CSS frames, without reading native UI data."""
import hashlib,json,os
from pathlib import Path
root=Path(__file__).resolve().parent.parent
times=[0,175,350,525,700,875,1050,1225,1399,1400,1575,2800]
sources=['Watermark.Razor/Components/Desktop/WMDesktopPreviewWorkspace.razor','Watermark.Razor/Components/Desktop/WMDesktopPreviewWorkspace.razor.css','Watermark.Win/wwwroot/css/app.css']
masa=Path(os.environ['USERPROFILE'])/'.nuget/packages/masa.blazor/1.11.9/staticwebassets/css/masa-blazor.min.css'
data={'provenance':'Actual original MProgressCircular in WMDesktopPreviewWorkspace, complete Masa theme and original CSS. Browser animations are paused at explicit currentTime values; browser-rendered PNGs serialize the original circle plus computed SVG/CSS transforms into a standalone vector artifact. These are not full-page screenshots. No native measurements are used.','sourceHashes':{p:hashlib.sha256((root/p).read_bytes()).hexdigest().upper() for p in sources},'masaVersion':'1.11.9','masaStylesheetSha256':hashlib.sha256(masa.read_bytes()).hexdigest().upper(),'cases':[]}
for time in times:
 sample=json.loads((root/f'artifacts/test-results/original-browser-spinner-{time}.json').read_text(encoding='utf-8-sig'))
 assert sample['milliseconds']==time and len(sample['animations'])==2 and all(a['duration']==1400 for a in sample['animations'])
 data['cases'].append(sample)
(root/'Watermark.Avalonia.Tests/Fixtures/DesktopSpinnerBrowserBaseline.json').write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(f'Captured {len(times)} original animation times at two raster scales.')
