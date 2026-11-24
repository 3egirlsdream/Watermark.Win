import hashlib,json
from pathlib import Path

repo=Path(__file__).resolve().parents[1]
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
names=['large','medium','short','boundary','narrow']
cases=[]
for name in names:
    path=repo/f'artifacts/test-results/original-text-content-{name}.json'
    case=json.loads(path.read_text(encoding='utf-8-sig'))
    assert case['name']==name and case['dialog']['rect']['width']>0
    assert case['fields']['.field-row'] and len(case['fields']['.field-categories button'])==6
    case['captureSha256']=sha(path);cases.append(case)
sources=['Watermark.Razor/Components/ExifConfig.razor','Watermark.Razor/Components/ExifConfig.razor.css','Watermark.Razor/Components/Compatibility/WmIcon.razor','Watermark.Win/wwwroot/css/app.css','Watermark.Win/wwwroot/css/google.css','Watermark.Win/wwwroot/css/windows.css']
data={'provenance':'Five live original ExifConfig/MDialog cases in a visible Windows WPF WebView2 host, isolated profile. Original Razor/CSS and Masa.Blazor 1.11.9; no native measurements.','sourceSha256':{p:sha(repo/p)for p in sources},'cases':cases}
target=repo/'Watermark.Avalonia.Tests/Fixtures/DesktopTextContentBrowserBaseline.json'
target.write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8');print(target)
