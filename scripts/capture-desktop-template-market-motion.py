"""Build the motion and pixel baseline from the original WebView2 capture."""
import hashlib
import json
from pathlib import Path

from PIL import Image

root = Path(__file__).resolve().parent.parent
reports = root / 'artifacts/test-results'
trace = reports / 'original-template-market-motion.json'
reference = json.loads(trace.read_bytes())
sources = [
    root / 'Watermark.Razor/Components/Desktop/WMDesktopTemplateMarket.razor.css',
    trace,
    reports / 'original-template-market-motion-enter.png',
    reports / 'original-template-market-motion-leave.png',
]
data = {
    'sourceHashes': {source.relative_to(root).as_posix(): hashlib.sha256(source.read_bytes()).hexdigest().upper() for source in sources},
    'viewport': reference['viewport'],
    'previewWidth': reference['image']['width'],
    'blur': {key: reference['idle'][key]['filter'] for key in ('download', 'recommend')},
}
for state in ('enter', 'leave'):
    assert len(reference[state]) == 5 and 'opacity' in reference[state + 'Properties']
    data[state] = [{
        'time': step['time'], 'cardY': step['card']['translateY'], 'cardBorder': step['card']['border'],
        'cardShadow': step['card']['shadow'], 'downloadY': step['download']['translateY'], 'opacity': step['download']['opacity'],
    } for step in reference[state]]

scale = reference['dpr']
shown = reference['enter'][-1]
with Image.open(sources[2]) as hover, Image.open(sources[3]) as leave:
    assert hover.width == leave.width == round(reference['viewport'] * scale)
    data['pixels'] = {}
    for key in ('download', 'recommend'):
        rect = shown[key]
        samples = []
        for x in range(6, min(int(rect['width']) - 5, 50), 4):
            y = 5
            position = (int((rect['x'] + x) * scale), int((rect['y'] + y) * scale))
            samples.append({'x': x, 'y': y, 'hover': hover.getpixel(position)[0], 'leave': leave.getpixel(position)[0]})
        data['pixels'][key] = samples
        assert all(245 <= sample['hover'] <= 252 for sample in samples)

output = root / 'Watermark.Avalonia.Tests/Fixtures/DesktopTemplateMarketMotionBaseline.json'
output.write_text(json.dumps(data, indent=2) + '\n', encoding='utf-8')
