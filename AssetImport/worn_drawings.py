"""Turns drawings of a hat or a cape into what the client mod puts on characters.

    python AssetImport/worn_drawings.py hat  <folder with hat-1*.png to hat-5*.png>   32001
    python AssetImport/worn_drawings.py cape <folder with cape-1*.png to cape-5*.png> 32002

It writes content/ascendia/worn/<skin>.png and .json; <skin> is the "skin" of the item in content/ascendia/items.json.

There are five drawings, in this order: side, front corner, front, back corner, back. The game mirrors them for the
other directions. Each is a see-through PNG as tall as 76 and as wide as 52 of the game's units (832 x 1216, at 16
pixels a unit). A cape is drawn whole and cut in two here, because the game swings its lower half by itself.
"""
import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image

LEFT, WIDTH, HEIGHT = -26, 52, 76
# Where the top of the picture is, over the point the game hangs the piece from.
TOP = {'hat': 44, 'cape': 14}
# The game's numbers for the five directions, in the order of the drawings.
VIEWS = (0, 1, 2, 5, 6)
# From where a cape's upper half hangs to where its lower half does, standing still. The same for every class within half a unit.
LOWER = {0: (-6.67, -19.92), 1: (-3.64, -13.52), 2: (0.07, -17.65), 5: (6.69, -19.05), 6: (0.43, -17.76)}
# How far the halves reach over the cut, so that no gap opens as they swing.
OVERLAP = 2.5
PIXELS = 12  # to a unit, in the finished picture
MARGIN = 6


def spread(pixels):
    """Gives the see-through pixels round a drawing its colours, or its edge would darken as it is made smaller."""
    colour, known = pixels[..., :3].astype(np.float32), pixels[..., 3] > 8
    for _ in range(MARGIN):
        total, count = np.zeros_like(colour), np.zeros(known.shape, np.float32)
        for down, across in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            near = np.roll(known, (down, across), (0, 1))
            total += np.roll(colour, (down, across), (0, 1)) * near[..., None]
            count += near
        new = ~known & (count > 0)
        colour[new] = total[new] / count[new][:, None]
        known |= new
    pixels[..., :3] = colour.round().astype(np.uint8)
    return pixels


def piece(name, drawing, top, moved=(0, 0)):
    """One drawing without its empty edges, and where it goes: left, bottom, right and top, in the game's units."""
    box = drawing.getchannel('A').point(lambda a: 255 if a > 8 else 0).getbbox()
    if box is None:
        return None
    scale = drawing.height / HEIGHT
    left, right = LEFT + box[0] / scale - moved[0], LEFT + box[2] / scale - moved[0]
    upper, lower = top - box[1] / scale - moved[1], top - box[3] / scale - moved[1]
    size = (max(1, round((right - left) * PIXELS)), max(1, round((upper - lower) * PIXELS)))
    # Resized with its colours weighted by how solid they are, as they would mix on the screen.
    small = drawing.crop(box).convert('RGBa').resize(size, Image.LANCZOS).convert('RGBA')
    return name, small, (left, lower, right, upper)


def pieces(kind, drawings):
    for view, drawing in zip(VIEWS, drawings, strict=True):
        if abs(drawing.width / drawing.height - WIDTH / HEIGHT) > 0.01:
            raise SystemExit(f'{kind} {VIEWS.index(view) + 1} is {drawing.width} x {drawing.height}: it has to keep the shape of 832 x 1216.')
        if drawing.getchannel('A').getextrema()[0] > 8:
            raise SystemExit(f'{kind} {VIEWS.index(view) + 1} has no see-through background.')
        if kind == 'hat':
            yield piece(f'Chapeau_{view}', drawing, TOP[kind])
            continue
        scale, lower = drawing.height / HEIGHT, LOWER[view]
        cut, reach = (TOP[kind] - lower[1]) * scale, OVERLAP * scale
        halves = np.array(drawing), np.array(drawing)
        halves[0][round(cut + reach):] = 0
        halves[1][:round(cut - reach)] = 0
        yield piece(f'Cape_{view}', Image.fromarray(halves[0]), TOP[kind])
        yield piece(f'CapeBas_{view}', Image.fromarray(halves[1]), TOP[kind], lower)


def pack(made):
    """All of them on one picture whose sides are powers of two, and where each is on it: left, bottom, right and top, from 0 to 1."""
    width, height = 256, 256
    while True:
        places, x, y, row = {}, MARGIN, MARGIN, 0
        for name, image, _ in sorted(made, key=lambda m: -m[1].height):
            if x + image.width + MARGIN > width:
                x, y, row = MARGIN, y + row + 2 * MARGIN, 0
            places[name] = x, y
            x, row = x + image.width + 2 * MARGIN, max(row, image.height)
        if y + row + MARGIN <= height and all(places[name][0] + image.width + MARGIN <= width for name, image, _ in made):
            break
        width, height = (width * 2, height) if width == height else (width, height * 2)
    sheet = Image.new('RGBA', (width, height))
    parts = []
    for name, image, where in made:
        x, y = places[name]
        sheet.paste(image, (x, y))
        parts.append({'name': name, 'at': [round(v, 3) for v in where],
                      'on': [round(v, 6) for v in (x / width, 1 - (y + image.height) / height, (x + image.width) / width, 1 - y / height)]})
    return Image.fromarray(spread(np.array(sheet))), parts


# Every part a head is made of, by the names all the classes share.
HEAD = ['ChapeauB', 'Crane', 'cheveux', 'cheveuxCrane', 'Frange', 'Natte', 'NatteB', 'Natte_Basse', 'NatteHaute', 'Patte', 'Patte_g', 'Patte_d',
        'Oreille', 'Oreille_g', 'Oreille_d', 'Oreille_b', 'Oreille_B', 'Oreille_G', 'Oreille_D', 'Oreille_haute', 'Barbe', 'Custo',
        'Bandeau', 'BandeauB', 'Masque', 'MasqueB'] + ['visage' + mood for mood in (
        '', '_aim', '_base', '_blink', '_course', '_enerver', '_furieux', '_hit', '_hurlement', '_hurt', '_IdleCombat', '_ivre', '_KO', '_mdr',
        '_moqueur', '_peur', '_sourire')]


def main():
    ask = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ask.add_argument('kind', choices=TOP)
    ask.add_argument('folder', type=Path)
    ask.add_argument('skin', type=int)
    ask.add_argument('--hide-hair', action='store_true', help="for a hat that closes round the head: the hair outside it, as an Iop's crest, is not drawn, nor the head from behind")
    ask.add_argument('--whole-head', action='store_true', help="for a mask with a face of its own: nothing of the wearer's head is drawn. The item needs wholeHead in items.json too")
    ask.add_argument('--to', type=Path, default=Path(__file__).resolve().parent.parent / 'content' / 'ascendia' / 'worn')
    given = ask.parse_args()
    drawings = []
    for number in range(1, 6):
        files = sorted(given.folder.glob(f'{given.kind}-{number}*.png'))
        if len(files) != 1:
            raise SystemExit(f'There has to be one {given.kind}-{number}*.png in {given.folder}, and there are {len(files)}.')
        drawings.append(Image.open(files[0]).convert('RGBA'))
    sheet, parts = pack([p for p in pieces(given.kind, drawings) if p])
    # A hood's back is drawn by itself: without these, a class's own would stay behind the hat.
    empty = [f'ChapeauB_{view}' for view in VIEWS] if given.kind == 'hat' else []
    if given.hide_hair:
        empty += [f'{name}_{view}' for name in ('cheveux', 'cheveuxCrane') for view in VIEWS]
        # Seen from behind, the bare head as well: from the front it carries the face.
        empty += [f'Crane_{view}' for view in VIEWS[3:]]
    if given.whole_head:
        empty = [f'{name}_{view}' for name in HEAD for view in VIEWS]
    have = {p['name'] for p in parts}
    empty += [f'{name}_{view}' for name in (['Chapeau'] if given.kind == 'hat' else ['Cape', 'CapeBas']) for view in VIEWS if f'{name}_{view}' not in have]
    given.to.mkdir(parents=True, exist_ok=True)
    sheet.save(given.to / f'{given.skin}.png', optimize=True)
    rows = ',\n'.join('    ' + json.dumps(p) for p in parts)
    (given.to / f'{given.skin}.json').write_text(f'{{\n  "parts": [\n{rows}\n  ],\n  "empty": {json.dumps(empty)}\n}}\n', encoding='utf-8')
    print(f'{given.skin}: {len(parts)} parts on {sheet.width} x {sheet.height}.')


if __name__ == '__main__':
    main()
