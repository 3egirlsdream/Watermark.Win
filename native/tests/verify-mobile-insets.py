"""Read-only check of first-use choices against Android's actual system-bar frames."""
import argparse
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET


def bounds(node):
    values = tuple(map(int, re.findall(r'-?\d+', node.get('bounds', ''))))
    if len(values) != 4:
        raise ValueError('Accessibility node has no valid screen bounds')
    return values


def center(rect):
    return (rect[0] + rect[2]) / 2, (rect[1] + rect[3]) / 2


def intersects(a, b):
    return min(a[2], b[2]) > max(a[0], b[0]) and min(a[3], b[3]) > max(a[1], b[1])


def inspect(ui, display):
    root = ET.parse(ui).getroot()
    nodes = list(root.iter('node'))
    host = next(node for node in nodes if node.get('class') == 'MobileApplicationHost')
    viewport = bounds(host)
    bars = sorted(set((kind, tuple(map(int, (left, top, right, bottom))))
                      for kind, left, top, right, bottom in re.findall(
                          r'mSource=InsetsSource[^\n]*?type=(statusBars|navigationBars) frame=\[(-?\d+),(-?\d+)\]\[(-?\d+),(-?\d+)\] visible=true',
                          display.read_text(encoding='utf-8'))))
    navigation = [rect for kind, rect in bars if kind == 'navigationBars' and intersects(viewport, rect)]
    if not navigation:
        raise ValueError('No visible navigation-bar frame was captured from the device')
    logo = bounds(next(node for node in nodes if node.get('class') == 'Image'))
    if any(intersects(logo, rect) for kind, rect in bars if kind == 'statusBars'):
        raise ValueError('The first-use brand image overlaps the visible system status bar')
    choices = []
    maximum_center_error = 0.0
    for label in ['同意并开始使用', '暂不同意，先浏览应用']:
        choice_name = 'accept' if label == '同意并开始使用' else 'decline'
        button = next(node for node in nodes if node.get('class') == 'Button' and node.get('content-desc') == label)
        rect = bounds(button)
        if any(intersects(rect, bar) for bar in navigation):
            raise ValueError(f'{choice_name}: clickable bounds {rect} overlap system navigation {navigation}')
        if not (viewport[0] <= rect[0] < rect[2] <= viewport[2] and viewport[1] <= rect[1] < rect[3] <= viewport[3]):
            raise ValueError(f'{choice_name}: clickable bounds leave the app viewport')
        if label == '同意并开始使用':
            content = next(node for node in button.iter('node') if node.get('class') == 'StackPanel')
            icon = next(node for node in content.iter('node') if node.get('class') == 'PhosphorIcon')
            text = next(node for node in content.iter('node') if node.get('class') == 'TextBlock' and node.get('text') == label)
            content_rect = bounds(content)
            errors = [abs(a - b) for a, b in zip(center(rect), center(content_rect))]
            errors += [abs(center(bounds(child))[1] - center(content_rect)[1]) for child in [text, icon]]
        else:
            content = next(node for node in button.iter('node') if node.get('class') == 'TextBlock' and node.get('text') == label)
            content_rect = bounds(content)
            errors = [abs(a - b) for a, b in zip(center(rect), center(content_rect))]
        maximum_center_error = max(maximum_center_error, *errors)
        if max(errors) > 1:
            raise ValueError(f'{choice_name}: caption/icon centering differs by more than one physical pixel: {errors}')
        choices.append({'label': label, 'button': rect, 'content': content_rect, 'centerErrorsPixels': errors})
    return {'success': True, 'viewport': viewport, 'logo': logo, 'systemBars': [{'type': kind, 'frame': rect} for kind, rect in bars],
            'choices': choices, 'maximumCenterErrorPixels': maximum_center_error}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--ui', type=Path, required=True)
    parser.add_argument('--display', type=Path, required=True)
    parser.add_argument('--report', type=Path, required=True)
    args = parser.parse_args()
    report = inspect(args.ui, args.display)
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print(f"Mobile choices respect actual system bars; maximum caption/icon center error: {report['maximumCenterErrorPixels']}px.")


if __name__ == '__main__':
    main()
