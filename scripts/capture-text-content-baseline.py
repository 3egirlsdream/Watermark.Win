import hashlib,json,sys
from pathlib import Path

repo=Path(__file__).resolve().parents[1]
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
responsive='--responsive' in sys.argv[1:]
preview_wrap='--preview-wrap' in sys.argv[1:]
if preview_wrap:
    names = [f'preview-{name}' for name in ('single-final', 'double-final', 'triple-final', 'leading', 'interior', 'crlf', 'cr',
                                            'space-after-break', 'break-only', 'word-wrap', 'long-token', 'combined-narrow')]
else:
    names=['responsive-wide','responsive-boundary','responsive-narrow','responsive-library'] if responsive else ['large','medium','short','boundary','narrow']
cases=[]
for name in names:
    path=repo/f'artifacts/test-results/original-text-content-{name}.json'
    case=json.loads(path.read_text(encoding='utf-8-sig'))
    assert case['name']==name and case['dialog']['rect']['width']>0
    if preview_wrap:
        assert case['whiteSpace'] == 'pre-wrap' and case['overflowWrap'] == 'anywhere' and case['lineRects']
        copy = case['copy']
        case = {key: case[key] for key in ('name', 'viewport', 'devicePixelRatio', 'sourceText', 'copyText', 'preview', 'copy')}
        case['preview'] = case['preview']['rect']
        case['copy'] = {key: copy[key] for key in ('rect', 'fontSize', 'lineHeight', 'fontWeight')}
        case['lines'] = round(copy['rect']['height'] / float(copy['lineHeight'].removesuffix('px')))
    else:
        assert case['fields']['.field-row'] and len(case['fields']['.field-categories button'])==6
    if responsive and not preview_wrap:
        assert (case['header']['rect']['height']==58) == (name!='responsive-wide')
        assert (case['library']['rect']['width']>0) == (name in ['responsive-wide','responsive-library'])
        elements={selector:[element['rect'] for element in elements if element['visible']]
                  for selector,elements in case['responsive'].items()}
        for selector in ('.field-search input','.field-used','.field-add .wm-icon'):
            elements[selector]=[element['rect'] for element in case['fields'][selector] if element['rect']['width']>0]
        case={k:case[k] for k in ('name','viewport','dialog','header','compose','library','preview')}
        case['responsive']=elements
    case['captureSha256']=sha(path);cases.append(case)
sources=['Watermark.Razor/Components/ExifConfig.razor','Watermark.Razor/Components/ExifConfig.razor.css','Watermark.Razor/Components/Compatibility/WmIcon.razor','Watermark.Win/wwwroot/css/app.css','Watermark.Win/wwwroot/css/google.css','Watermark.Win/wwwroot/css/windows.css']
provenance='Live original ExifConfig/MDialog responsive states in a visible Windows WPF WebView2 host, isolated profile. Original Razor/CSS and Masa.Blazor 1.11.9; no native measurements.' if responsive else 'Five live original ExifConfig/MDialog cases in a visible Windows WPF WebView2 host, isolated profile. Original Razor/CSS and Masa.Blazor 1.11.9; no native measurements.'
if preview_wrap:
    provenance = 'Twelve original ExifConfig preview wrapping cases from a visible Windows WPF WebView2 host using the original Razor and CSS and an isolated profile.'
data={'provenance':provenance,'sourceSha256':{p:sha(repo/p)for p in sources},'cases':cases}
target=repo/'Watermark.Avalonia.Tests/Fixtures'/('DesktopTextPreviewWrapBrowserBaseline.json' if preview_wrap else 'DesktopTextResponsiveBrowserBaseline.json' if responsive else 'DesktopTextContentBrowserBaseline.json')
target.write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf-8');print(target)
