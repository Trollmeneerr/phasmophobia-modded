"""Adds Edgefield's four cassette tapes to Data/catalog.tsv and share/pieces.json. Run it after every index.py, which leaves out all gear ("Equipment").

python -X utf8 -I tapes.py               the rows (scenes from index_read.py; other folders: index_paths.py), then works.py
python -X utf8 -I tapes.py pictures      adds them to Data/pictures.bin and Data/topview.bin (MAPMAKER_CACHE: a folder for models), then tags.py materials and tags.py
Ids never change.
"""
import csv
import json
import os
import shutil
import struct
import subprocess
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_paths import CATALOG, LEVELS, SHARE
from index_scene import Scene, multiply, turned

LEVEL = 6
# id, name (the song on it), the object
TAPES = [('cassette-tape', 'Cassette tape, Silence is Golden', 'EDG_Cassette_01'), ('cassette-tape-2', 'Cassette tape, Blue Moon Above', 'EDG_Cassette_02'),
         ('cassette-tape-3', 'Cassette tape, Savasana Spectrum', 'EDG_Cassette_03'), ('cassette-tape-4', 'Cassette tape, Eyelash Dollface', 'EDG_Cassette_05')]


def number(x):
    text = f'{x:.4f}'.rstrip('0').rstrip('.')
    return '0' if text in ('-0', '') else text


def main():
    scene = Scene(LEVEL)
    with open(CATALOG, encoding='utf8', newline='') as f:
        text = f.read()
    end = '\r\n' if '\r\n' in text else '\n'
    lines = text.split(end)
    columns = lines[0].split('\t')
    pieces = json.load(open(f'{SHARE}/pieces.json'))
    lines = [l for l in lines if l.split('\t')[0] not in {t[0] for t in TAPES}]
    after = next(n for n, l in enumerate(lines) if l.startswith('4-track\t')) + 1
    rows = []
    for one, name, thing in TAPES:
        go = next(g for g in scene.place if scene.name(g) == thing and 'Equipment' in scene.parts(g))
        at, turn = scene.world(go)[:3, 3], scene.turn(go)
        seen = [r for b in scene.below(go) for r in scene.of.get(b, []) if scene.visible(r)]
        points = np.concatenate([scene.shape(r)[0] for r in seen]) - at
        # They lie flat and are only turned around: straight again.
        points = turned(np.array([-turn[0], -turn[1], -turn[2], turn[3]]), points)
        lo, hi = points.min(0), points.max(0)
        assert abs(turned(turn, [0, 1, 0])[1]) > 0.999 and hi[1] - lo[1] < 0.03, one
        row = dict(id=one, name=name, group='Hobby', pack=LEVELS[LEVEL], path=scene.path(go), px=number(at[0]), py=number(at[1]), pz=number(at[2]), rx='0.000000', ry='0.000000', rz='0.000000', rw='1.000000',
                   w=number(hi[0] - lo[0]), h=number(hi[1] - lo[1]), d=number(hi[2] - lo[2]), midx=number((lo[0] + hi[0]) / 2), bottom=number(lo[1]), midz=number((lo[2] + hi[2]) / 2),
                   front=180, stands='Top', hangs=0, views=sum(x == 'PhotonView' for b in scene.below(go) for x in scene.parts(b)), flags='cp', shelves='')
        rows.append('\t'.join(str(row[c]) for c in columns))
        pieces[one] = dict(level=LEVEL, scene=LEVELS[LEVEL], go=go, renderers=sorted({scene.renderers[r]['go'] for r in seen}), upright=[0.0, 0.0, 0.0, 1.0],
                           **{c: float(row[c]) for c in ('w', 'h', 'd', 'midx', 'bottom', 'midz')})
        print(rows[-1])
    lines[after:after] = rows
    with open(CATALOG, 'w', encoding='utf8', newline='') as f:
        f.write(end.join(lines))
    shutil.copy(CATALOG, f'{SHARE}/catalog.tsv')
    json.dump(pieces, open(f'{SHARE}/pieces.json.new', 'w'))
    os.replace(f'{SHARE}/pieces.json.new', f'{SHARE}/pieces.json')


def unpacked(path):
    """What is in a pictures.bin."""
    data, all, at = open(path, 'rb').read(), {}, 8
    for _ in range(struct.unpack_from('<i', data, 4)[0]):
        n = data[at]
        start, length = struct.unpack_from('<ii', data, at + 1 + n)
        all[data[at + 1:at + 1 + n].decode()] = data[start:start + length]
        at += 9 + n
    return all


def tops(path):
    """What is in a topview.bin, as topview.write wants it."""
    import brotli
    raw, heads, all, at = brotli.decompress(open(path, 'rb').read()), [], {}, 8
    for _ in range(struct.unpack_from('<i', raw, 4)[0]):
        n = raw[at]
        one = raw[at + 1:at + 1 + n].decode('ascii')
        w, h, wide, high, colours = struct.unpack_from('<HHffB', raw, at + 1 + n)
        at += 14 + n
        heads.append((one, w, h, wide, high, np.frombuffer(raw, 'u1', 3 * colours, at).reshape(-1, 3)))
        at += 3 * colours
    for one, w, h, wide, high, palette in heads:
        all[one] = np.frombuffer(raw, 'u1', w * h, at).reshape(h, w), palette, wide, high
        at += w * h
    assert at == len(raw)
    return all


def pictures():
    here, folder = os.path.dirname(os.path.abspath(__file__)), os.environ['MAPMAKER_CACHE']
    data, only = here + '/../../Data', ','.join(t[0] for t in TAPES)
    subprocess.run([sys.executable, '-X', 'utf8', '-I', here + '/pictures.py', '--pieces', f'{SHARE}/pieces.json', '--only', only], check=True)
    subprocess.run([sys.executable, '-X', 'utf8', '-I', here + '/topview.py', '--only', only], check=True)
    import pictures as cards
    import topview
    all, above = unpacked(data + '/pictures.bin'), tops(data + '/topview.bin')
    for one, *_ in TAPES:
        all[one] = open(f'{folder}/pictures/{one}.jpg', 'rb').read()
        k = np.load(f'{topview.KEEP}/{one}.npz')
        above[one] = k['pixels'], k['palette'], float(k['wide']), float(k['high'])
    cards.write(data + '/pictures.bin', all)
    topview.write(data + '/topview.bin', above)


if __name__ == '__main__':
    pictures() if sys.argv[1:] == ['pictures'] else main()
