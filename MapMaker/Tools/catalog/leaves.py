"""Finds the loose doors, drawers and lids of furniture that has no working ones in the game: Data/leaves.tsv, see Data/Leaves.cs.

python -X utf8 -I leaves.py [show]     show: print every loose part, and what is made of it
Measures are in metres, seen from the middle of the thing's underside at angle 0; the front is in the south. "hinge" is the side where
a door turns: w or e. A part is found in the game by its name and its own zero point (px, py, pz).
Kind "works": opens in the game already; the editor only hides it to show the inside. The first two rows are the working door and drawer that lend their scripts.
"""
import csv
import json
import os
import re
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_paths import CATALOG, LEVELS, SHARE, HERE
from index_scene import Scene

OUT = os.path.normpath(HERE + '/../../Data/leaves.tsv')
WORKING = ('HingeDoor', 'SlideDoor', 'ClothDoor', 'Drawer')
LEND = {('kitchen-cabinet-3', 'Door 1 EDG'): 'lend-door', ('hallway-dresser', 'Drawer_C'): 'lend-drawer'}
# Cars, taps and what has another working thing in it already; doors to walk through; what hangs loose or stands open in the model.
SKIP = re.compile(r'^(car|kiri.*|prius-car|washing-machine|kitchen-oven|toilet-2|cubicle|shower.*|fire-hose-reel|safe.*|bin|suitcase.*|jar.*|display-cupboard-broken.*|display-cupboard-dirty-7|wardrobe-dirty-2|cupboard-3)$')
OPEN = {('display-cupboard-dirty-8', 'Drawer'), ('display-cupboard-dirty-2', 'Display Cabinet Door Glass L'), ('dresser-dirty-2', 'DresserDoor_CL')}
LOOSE = re.compile(r'door|draw|lid|cupboard|flip', re.I)


def matrix(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)], [2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)], [2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)]])


def frame(scene, row, go):
    """From the scene to how the thing is seen from the middle of its underside, at angle 0."""
    place = scene.world(go)
    turn = place[:3, :3] / np.linalg.norm(place[:3, :3], axis=0)
    upright = matrix([float(row[k]) for k in ('rx', 'ry', 'rz', 'rw')]) if row['rw'] else np.eye(3) @ turn
    middle = np.array([float(row[k]) for k in ('midx', 'bottom', 'midz')])
    return lambda v: (v - place[:3, 3]) @ (upright @ turn.T).T - middle


def measure(scene, row, go, part):
    own = frame(scene, row, go)
    points = np.concatenate([own(scene.shape(r)[0]) for b in scene.below(part) for r in scene.of.get(b, []) if scene.visible(r) and scene.meshes.get(scene.renderers[r]['mesh'], {}).get('v') is not None])
    return points.min(0), points.max(0), own(scene.world(part)[:3, 3])


def parts(scene, row, go, working_too):
    """Every loose part: its path in the thing, its box and its pivot."""
    top, found = scene.path(go), []
    working = [] if working_too else [g for g in scene.below(go) if set(scene.parts(g)) & set(WORKING)]
    for g in scene.below(go):
        if g == go or not scene.active(g) or any(scene.path(g).startswith(scene.path(w)) for w in working):
            continue
        name = scene.path(g).split('/')[-1]
        if not LOOSE.search(name) or not [r for r in scene.of.get(g, []) if scene.visible(r)]:
            continue
        found.append((scene.path(g)[len(top) + 1:], *measure(scene, row, go, g)))
    return found


def line(one, kind, hinge, path, pivot, lo, hi):
    return [one, kind, hinge, re.sub(r'\.\d+$', '', path.split('/')[-1])] + [f'{v:.3f}'.rstrip('0').rstrip('.') for v in (*pivot, *lo, *hi)]


def kind_of(lo, hi, pivot, row):
    """What a loose part is, and the side of its hinge."""
    w, h, d = hi - lo
    if h < .25 and lo[1] > .2 and hi[1] > float(row['h']) - .02 and d > .15 and re.search('lid', row['part'], re.I):
        return 'lid', ''
    if min(w, h) < .08 or w > float(row['w']) * .97 and h > float(row['h']) * .6 and d > .2:
        return None, ''
    if d < .14 and h > .25:
        # Its model turns where its hinge is.
        near = min(abs(pivot[0] - lo[0]), abs(pivot[0] - hi[0]))
        return ('door', 'w' if pivot[0] < (lo[0] + hi[0]) / 2 else 'e') if near < .06 else (None, '')
    return ('drawer', '') if d > .3 and h < .4 else (None, '')


if __name__ == '__main__':
    rows = [r for r in csv.DictReader(open(CATALOG, encoding='utf8'), delimiter='\t') if r['group'] in ('Storage', 'Kitchen', 'Bathroom', 'Tables', 'Electronics', 'Garage')]
    pieces = json.load(open(SHARE + '/pieces.json'))
    number = {v: k for k, v in LEVELS.items()}
    made, lend = [], []
    for level in sorted({number[r['pack'] or 'Test_Level'] for r in rows}):
        scene = Scene(level)
        for r in rows:
            if number[r['pack'] or 'Test_Level'] != level or r['id'] not in pieces or float(r['h']) < .2 or SKIP.match(r['id']):
                continue
            go, seen = pieces[r['id']]['go'], set()
            for part in scene.below(go):
                if part != go and scene.active(part) and set(scene.parts(part)) & {'HingeDoor', 'SlideDoor', 'Drawer'} and any(scene.visible(q) for g in scene.below(part) for q in scene.of.get(g, [])):
                    lo, hi, pivot = measure(scene, r, go, part)
                    if min(sorted(hi - lo)[1:]) > .1:
                        made.append(line(r['id'], 'works', '', scene.path(part), pivot, lo, hi))
            lends = {name: kind for (one, name), kind in LEND.items() if one == r['id']}
            for path, lo, hi, pivot in parts(scene, r, go, bool(lends)):
                names = path.split('/')
                if names[-1].endswith(('_LOD0', 'Glass')) and len(names) > 1 and LOOSE.search(names[-2]):
                    names.pop() # the whole door: its models and its glass
                path = '/'.join(names)
                if path in seen:
                    continue
                seen.add(path)
                r['part'] = names[-1]
                if lends:
                    kind, hinge = lends.get(names[-1]), 'w' if lends.get(names[-1]) == 'lend-door' else ''
                else:
                    group = next(g for g in scene.below(go) if scene.path(g) == scene.path(go) + '/' + path)
                    lo, hi, pivot = measure(scene, r, go, group)
                    kind, hinge = kind_of(lo, hi, pivot, r)
                if sys.argv[1:] == ['show']:
                    print(r['id'], [float(r[k]) for k in 'whd'], '|', path, lo.round(2), hi.round(2), 'pivot', pivot.round(2), kind, hinge)
                if kind is None or (r['id'], names[-1]) in OPEN:
                    continue
                (lend if lends else made).append(line(r['id'], kind, hinge, names[-1], pivot, lo, hi))
    with open(OUT, 'w', encoding='utf8', newline='\n') as f:
        f.write('\t'.join(['id', 'kind', 'hinge', 'part', 'px', 'py', 'pz', 'x0', 'y0', 'z0', 'x1', 'y1', 'z1']) + '\n')
        f.writelines('\t'.join(r) + '\n' for r in sorted(lend, key=lambda r: r[1]) + made)
    loose = [r for r in made if r[1] != 'works']
    print(len(loose), 'doors, drawers and lids of', len({r[0] for r in loose}), 'things;', len(lend), 'lend;', len(made) - len(loose), 'work already')
