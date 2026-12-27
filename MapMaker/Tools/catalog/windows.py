"""Makes Data/windows.tsv: the windows of the game's maps. The mod hangs their look over a working window of Test_Level.

python -X utf8 -I windows.py              the table (scenes from index_read.py; other folders: index_paths.py)
python -X utf8 -I windows.py pictures     adds their pictures to Data/pictures.bin (MAPMAKER_CACHE: a folder for models)
Same columns as catalog.tsv. At angle 0 a window is along X, with the outside in the south. "hangs" is how high its underside is above
the floor. Flag d: hardly any light comes through; r: round; f: only glass, the mod makes a frame around it. Ids never change. The four of Willow are in Test_Level too, and need no other map.
"""
import json
import subprocess
import os
import re
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from doors import COLUMNS, number
from index_paths import HERE, LEVELS, SHARE
from index_scene import Scene, multiply, turned, yaw

OUT = os.path.normpath(HERE + '/../../Data/windows.tsv')
ASYLUM, PANE = 'Asylum Window', 'Window_panel'
WILLOW = 'Willow Structure_DONT_TOUCH_PLS/ROOM_'
# id, name, group, level, end of its path, height above the floor, flags, which side is outside when the furniture says it wrong, and the panes and planks that have to be on (and no others)
WINDOWS = [
    ('small', 'Small, Willow', 'Houses', 62, WILLOW + 'BathroomFancy_STRUCTURE/Window Small WIL', 1.37, '', 0),
    ('medium', 'Medium, Willow', 'Houses', 62, WILLOW + 'LivingRoomRework_STRUCTURE/Window Medium WIL', 1, '', 0),
    ('large', 'Large, Willow', 'Houses', 62, WILLOW + 'KitchenRework_STRUCTURE/Window Large WIL', 1, '', 0),
    ('wide', 'Extra large, Willow', 'Houses', 62, WILLOW + 'CouplesBedroom_STRUCTURE/Window XL WIL', .5, '', 0),
    ('tanglewood-double', 'Double, Tanglewood', 'Houses', 4, 'Double Window TGL', .75, '', 0),
    ('tanglewood-kitchen', 'Kitchen, Tanglewood', 'Houses', 4, 'Kitchen Window TGL', 1.03, '', 0),
    ('tanglewood-single', 'Single, Tanglewood', 'Houses', 4, 'Single Window TGL', 1.06, '', 0),
    ('basement', 'Narrow slit', 'Houses', 4, 'Basement Window TGL', 1.9, '', 0),
    ('edgefield-large', 'Large, Edgefield', 'Houses', 6, 'DiningRoom_Rework_STRUCTURE/Large Window1 EDG', .62, '', 0),
    ('edgefield-wide', 'Low and wide, Edgefield', 'Houses', 6, 'Large Window2 EDG', 1.14, '', 0),
    ('edgefield-bathroom', 'Bathroom, Edgefield', 'Houses', 6, 'Bathroom Window EDG', 1.02, '', 0),
    ('edgefield-front', 'Front, Edgefield', 'Houses', 6, 'Edgefield Front Facade EDG/Windows/Front Window EDG.6', .7, '', 0),
    ('ridgeview', 'Sliding, Ridgeview', 'Houses', 7, 'Window_narrow_static', .8, '', 0),
    ('ridgeview-small', 'Small sliding, Ridgeview', 'Houses', 7, 'Window_small', 1.3, '', 0),
    ('farmhouse', 'Farmhouse', 'Old houses', 9, 'Downstairs Bathroom/Walls/Farmhouse Single Window', .75, '', 0),
    ('attic', 'Attic', 'Old houses', 9, 'Bleasdale Attic Window', .45, 'r', 0),
    ('cabin', 'Log cabin', 'Old houses', 13, 'AREA_Reception/_Structure/Windows/Cabin Window_Frame.7', .95, '', 0),
    ('farmhouse-double', 'Double, farmhouse', 'Old houses', 10, 'Farmhouse Double Window', .7, '', 0),
    ('lighthouse', 'Lighthouse', 'Old houses', 15, 'Lighthouse/Windows/LH Ext Window.7', 1.2, '', 0),
    ('farmhouse-broken', 'Broken, farmhouse', 'Broken', 10, 'Farmhouse Broken Double Window', .7, '', 0),
    ('farmhouse-splintered', 'Broken frame, farmhouse', 'Broken', 10, 'Farmhouse Double Window Broken', .7, '', 0),
    ('farmhouse-newspaper', 'Covered with newspaper', 'Broken', 10, 'Farmhouse Double Window Newspaper', .7, 'd', 0),
    ('diner', 'Office, blinds open', 'With blinds', 45, 'Break Room_STRUCTURE/Windows/Backroom Window DIN', .92, '', 0),
    ('diner-half', 'Office, blinds half down', 'With blinds', 45, 'Break Room_STRUCTURE/Windows/Backroom Window DIN.1', .92, '', 0),
    ('diner-closed', 'Office, blinds closed', 'With blinds', 45, "Manager's Office_STRUCTURE/Windows/Backroom Window DIN.1", .92, 'd', 0),
    ('school-double', 'Double, school', 'Big buildings', 8, 'Glass_WindowDouble', .45, 'f', 0),
    ('school-single', 'Single, school', 'Big buildings', 8, 'Glass_WindowSingle', .45, 'f', 0),
    ('prison', 'Guard room, prison', 'Big buildings', 11, 'ROOM_Cafeteria Security/_Structure/Wall_Interior_Windows (3)/Wall_Interior_Windows', 1, 'f', 0),
    ('asylum', 'Tall, asylum', 'Big buildings', 5, ASYLUM, .21, '', 0, {PANE, PANE + '.1'}),
    ('asylum-pane', 'One pane, asylum', 'Big buildings', 5, ASYLUM + '/' + PANE, .95, '', 0),
    ('school-double-broken', 'Broken double, school', 'Broken', 8, 'Glass_WindowDouble_Broken', .45, 'f', 0),
    ('school-broken', 'Broken single, school', 'Broken', 8, 'Glass_WindowSingle_BrokenA', .45, 'f', 0),
    ('school-shards', 'Shards, school', 'Broken', 8, 'Glass_WindowSingle_BrokenB', .45, 'f', 0),
    ('asylum-broken', 'Broken, asylum', 'Broken', 5, ASYLUM, .21, '', 0, {PANE + '_broken', PANE + '_broken.1'}),
    ('asylum-pane-broken', 'Broken pane, asylum', 'Broken', 5, ASYLUM + '/' + PANE + '_broken.1', .95, '', 0),
    ('asylum-boarded', 'Boarded up, asylum', 'Broken', 5, ASYLUM, .21, 'd', 0, {'Boarded_Planks', 'Boarded_Planks.1'}),
    ('asylum-planks', 'Some planks, asylum', 'Broken', 5, ASYLUM, .21, '', 0, {'Boarded_Planks Half', 'Boarded_Planks Half.1'}),
]


# Shutters beside the frame are no part of the hole; loose splinters say nothing about where the frame is.
WIDE = {'ridgeview': 1.3, 'ridgeview-small': .86}
MIDDLE = {'farmhouse-splintered': .0094}

# Planks stick out above and below the frame.
TALL = {'asylum-boarded': (2.1995, -1.0998)}


def middles(scene):
    if not hasattr(scene, 'middles'):
        found = [scene.shape(r)[0].mean(0) for r in scene.renderers if scene.visible(r) and scene.active(scene.renderers[r]['go']) and 'Exterior' not in scene.path(scene.renderers[r]['go'])]
        scene.middles = np.array(found)
    return scene.middles


def state(scene, go):
    """The panes and planks of an asylum window that are there."""
    return {scene.path(g).split('/')[-1] for g in scene.below(go) if scene.active(g) and g in scene.of and ('Window_panel' in scene.path(g).split('/')[-1] or 'Boarded_Planks' in scene.path(g).split('/')[-1])}


def matches(there, only):
    planks = {s for s in there if 'Boarded' in s}
    return (planks if 'Boarded' in min(only) else there) == only


def straight(scene, go):
    """How crooked an asylum window hangs, and whether it is clear which side is the inside; the smallest is the best."""
    at = scene.world(go)[:3, 3]
    model = np.concatenate([scene.shape(r)[0] for g in scene.below(go) if scene.active(g) for r in scene.of.get(g, []) if r not in scene.far]) - at
    wide, deep = sorted((np.ptp(model[:, 0]), np.ptp(model[:, 2])), reverse=True)
    across = 2 if np.ptp(model[:, 0]) > np.ptp(model[:, 2]) else 0
    near = middles(scene) - at
    near = near[(abs(near[:, 2 - across]) < 3) & (abs(near[:, 1]) < 2) & (abs(near[:, across]) < 5) & (abs(near[:, across]) > .4)]
    return wide < 1, round(float(deep), 1), -abs(int((near[:, across] > 0).sum()) - int((near[:, across] < 0).sum()))


def row(scene, one, name, group, end, sill, flags, other, only=None):
    objects = scene.objects
    if ASYLUM in end:
        objects = [go for go in objects if '/' + ASYLUM in scene.path(go) and scene.active(go) and re.sub(r'(Asylum Window)\.\d+', r'\1', scene.path(go)).endswith('/' + end) and (not only or matches(state(scene, go), only))]
        end = scene.path(min(objects, key=lambda go: straight(scene, go))).split('/_Environment/')[-1].split('/Courtyard/')[-1]
    for go in objects:
        if not scene.path(go).endswith('/' + end) or not scene.active(go):
            continue
        # Grafton's walls were melted together and the loose ones switched off, but they are still there.
        seen = [r for g in scene.below(go) if scene.active(g) for r in scene.of.get(g, []) if r not in scene.far and scene.meshes.get(scene.renderers[r]['mesh']) is not None
                and len(scene.meshes[scene.renderers[r]['mesh']]['v'] if scene.meshes[scene.renderers[r]['mesh']]['v'] is not None else ()) and any(scene.renderers[r]['materials']) and 'Shutter' not in scene.path(g)]
        if seen and not scene.path(go).endswith('/'.join([end.split('/')[-1]] * 2)):
            break
    else:
        raise SystemExit(f'{one}: not found')
    at = scene.world(go)[:3, 3]
    model = np.concatenate([scene.shape(r)[0] for r in seen]) - at
    angle = min((np.ptp(v[:, 0]) * np.ptp(v[:, 2]), a) for a in np.arange(0, 90, .5) for v in [turned(yaw(a), model)])[1]
    v = turned(yaw(angle), model)
    if np.ptp(v[:, 0]) < np.ptp(v[:, 2]):
        angle += 90
        v = turned(yaw(angle), model)
    # The house is on the side with the most things; that has to be the north.
    near = turned(yaw(angle), middles(scene) - at)
    near = near[(abs(near[:, 0]) < 3) & (abs(near[:, 1]) < 1.6) & (abs(near[:, 2]) < 5) & (abs(near[:, 2]) > .4)]
    north, south = int((near[:, 2] > 0).sum()), int((near[:, 2] < 0).sum())
    if (south > north) != bool(other):
        angle += 180
        v = turned(yaw(angle), model)
    lo, hi = v.min(0), v.max(0)
    f = multiply(yaw(angle), scene.turn(go))
    f = f / np.linalg.norm(f)
    print(one, (hi - lo).round(2), 'things', max(north, south), 'against', min(north, south), 'deep', lo[2].round(2), hi[2].round(2), 'turned', angle, len(seen), scene.path(go)[-60:])
    made = dict(id=one, name=name, group=group, pack='' if scene.level == 62 else LEVELS[scene.level], path=scene.path(go), px=number(at[0]), py=number(at[1]), pz=number(at[2]),
                rx=f'{f[0]:.6f}', ry=f'{f[1]:.6f}', rz=f'{f[2]:.6f}', rw=f'{f[3]:.6f}', w=number(WIDE.get(one, hi[0] - lo[0])), h=number(TALL.get(one, (hi[1] - lo[1],))[0]), d=number(hi[2] - lo[2]),
                midx=number((lo[0] + hi[0]) / 2), bottom=number(TALL.get(one, (0, lo[1]))[1]), midz=number(MIDDLE.get(one, (lo[2] + hi[2]) / 2)), front=180, stands='Wall', hangs=number(sill), views=0, flags=flags, shelves='')
    return made, dict(go=go, renderers=sorted({scene.renderers[r]['go'] for r in seen}))


def of_level(level):
    scene = Scene(level)
    return [row(scene, one, name, group, *rest) for one, name, group, number_of, *rest in WINDOWS if number_of == level]


def barred():
    """The pictures of the windows in window-bars.tsv: what the game has, with the frame and bars that the mod adds."""
    import csv
    import io
    import pictures as drawing
    import render
    import render_models as models
    known = {r['id']: r for r in csv.DictReader(open(OUT, encoding='utf8'), delimiter='\t')}
    draw, made = render.Draw(), {}
    for bar in csv.DictReader(open(os.path.dirname(OUT) + '/window-bars.tsv', encoding='utf8'), delimiter='\t'):
        line = known[bar['of'] or bar['id']]
        model, wide, high, edge, deep = models.load(line['id']), float(line['w']), float(line['h']), float(bar['border']), float(bar['depth'])
        boxes = [(x, high / 2, w, high) for x, w in (map(float, c.split(':')) for c in bar['upright'].split(';') if c)]
        boxes += [(0, y, wide, h) for y, h in (map(float, c.split(':')) for c in bar['level'].split(';') if c)]
        if edge:
            boxes += [(s * (wide + edge) / 2, high / 2, edge, high + 2 * edge) for s in (-1, 1)] + [(0, high / 2 + s * (high + edge) / 2, wide, edge) for s in (-1, 1)]
        pos, nrm, idx = [], [], []
        for x, y, w, h in boxes:
            for axis in range(3):
                for side in (-1, 1):
                    n = np.zeros(3); n[axis] = side
                    u = np.roll(np.array([1., 0, 0]), axis + 1); v = np.cross(n, u)
                    first = len(pos)
                    for a, b in ((-1, -1), (-1, 1), (1, 1), (1, -1)):
                        pos.append(np.array([x, y, 0]) + (n + a * u + b * v) * [w / 2, h / 2, deep / 2]); nrm.append(n)
                    idx += [first, first + 1, first + 2, first, first + 2, first + 3]
        colour = [.05, .05, .055, 1] if bar['iron'] else [.8, .79, .76, 1]
        part = dict(first=len(model['idx']), count=len(idx), material=dict(model['parts'][0]['material'], name='bars', shader='Universal Render Pipeline/Lit', cull=0, blend=False, clip=False, color=colour, tint=[1, 1, 1, 1], metal=0., smooth=.2, tex={}))
        model = dict(parts=[part] + model['parts'], pos=np.concatenate([model['pos'], np.array(pos, model['pos'].dtype)]), nrm=np.concatenate([model['nrm'], np.array(nrm, model['nrm'].dtype)]),
                     uv=np.concatenate([model['uv'], np.zeros((len(pos), 2), model['uv'].dtype)]), idx=np.concatenate([model['idx'], np.array(idx, model['idx'].dtype) + len(model['pos'])]))
        data = io.BytesIO()
        drawing.draw_one(draw, model, line).save(data, 'JPEG', quality=88, subsampling=0, optimize=True)
        made['window.' + bar['id']] = data.getvalue()
    return made


def pictures():
    import struct
    import doors
    from pictures import write
    doors.pictures(OUT, 'windows-pieces', 'window.')
    file, all_of_them, at = HERE + '/../../Data/pictures.bin', {}, 8
    data = open(file, 'rb').read()
    for _ in range(struct.unpack_from('<i', data, 4)[0]):
        n = data[at]
        start, length = struct.unpack_from('<ii', data, at + 1 + n)
        all_of_them[data[at + 1:at + 1 + n].decode()] = data[start:start + length]
        at += 9 + n
    all_of_them.update(barred())
    ids = {p[0] for p in WINDOWS} | {line.split('\t')[0] for line in open(os.path.dirname(OUT) + '/window-bars.tsv', encoding='utf8')}
    write(file, {k: v for k, v in all_of_them.items() if not k.startswith('window.') or k[7:] in ids})


if __name__ == '__main__':
    if sys.argv[1:] == ['pictures']:
        pictures()
        sys.exit()
    rows, pieces = [], {}
    with ProcessPoolExecutor(3) as pool: # a map each; more at once takes too much memory
        for found in pool.map(of_level, sorted({p[3] for p in WINDOWS})):
            for made, piece in found:
                rows.append(made)
                pieces[made['id']] = piece
    order = [p[0] for p in WINDOWS]
    rows.sort(key=lambda r: order.index(r['id']))
    with open(OUT, 'w', encoding='utf8', newline='\n') as f:
        f.write('\t'.join(COLUMNS) + '\n')
        f.writelines('\t'.join(str(r[c]) for c in COLUMNS) + '\n' for r in rows)
    json.dump(pieces, open(f'{SHARE}/windows-pieces.json', 'w'))
    print(len(rows), 'windows')
