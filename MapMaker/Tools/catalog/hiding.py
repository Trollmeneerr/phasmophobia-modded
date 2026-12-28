"""Makes Data/hiding.tsv: hiding places of the game, whole, with their doors, trigger and blocked version. Read as a part of the catalogue.

python -X utf8 -I hiding.py              the table (scenes from index_read.py; other folders: index_paths.py)
python -X utf8 -I hiding.py pictures     adds their pictures to Data/pictures.bin (MAPMAKER_CACHE: a folder for models)
Same columns as catalog.tsv, flags h (a hiding place) and n (a niche: it needs a wall behind it), and: open, shut = the parts to switch off and on when it is blocked, for those whose BlockedZone stands elsewhere.
Ids never change.
"""
import json
import os
import subprocess
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_paths import HERE, LEVELS, SHARE
from index_scene import Scene, multiply, turned, yaw

OUT = os.path.normpath(HERE + '/../../Data/hiding.tsv')
COLUMNS = 'id name group pack path px py pz rx ry rz rw w h d midx bottom midz front stands hangs views flags shelves open shut'.split()
# id, name, level, end of its path, part of the place (None: there is only one), where the wall behind it is (degrees, 0 north, 90 east; None: opposite its doors), open, shut
PLACES = [
    ('hide-locker', 'Lockers, grey', 4, 'ROOM_Garage/_Static/Locker', None, None, '', ''),
    ('hide-locker-rusty', 'Lockers, rusty', 5, 'ROOM_Morgue/Props/Locker', None, None, '', ''),
    ('hide-locker-cream', 'Lockers, cream', 45, 'Gameplay/Hiding Spot/Locker', None, None, '', ''),
    ('hide-locker-green', 'Lockers, green', 15, 'Maintenance Room/_Props/Locker', None, None, '', ''),
    ('hide-wardrobe', 'Wardrobe, red wood', 9, 'ROOM_MasterBedroom/Static/Wardrobe.3', None, 180, '', ''),
    ('hide-wardrobe-dirty', 'Wardrobe, red wood, dirty', 10, 'ROOM_ChildBedoom/Static/Wardrobe Dirty', None, 90, '', ''),
    ('hide-wardrobe-white', "Kid's wardrobe, wood", 15, 'Child Room/_Props/Standard-Wooden-Wardrobe-No-Drawer', None, 332, 'Openable Doors', 'Locked Doors'),
    ('hide-spacecraft', 'Cardboard spacecraft', 6, '_Gameplay/Hidingspot Space', None, 225, '', ''),
    ('hide-tent', 'Small tent, orange', 14, '_Small Tents/Small Tent With Door', (-4.56, 12.75), None, '', ''),
    ('hide-storage-boxes', 'Behind storage boxes', 12, '_Gameplay/Hiding Spot White Goods', None, 0, '', ''),
    ('hide-moving-boxes', 'Behind moving boxes', 7, '_Gameplay/LIving Room Hiding Spot', None, 270, '', ''),
    ('hide-book-boxes', 'Behind boxes of books', 8, '_Gameplay/HidingSpot Library_1.8', None, 180, '', ''),
    ('hide-filing-cabinets', 'Behind filing cabinets', 8, '_Gameplay/HidingSpot Class 8_1.6', None, 270, '', ''),
    ('hide-filing-cabinets-2', 'Behind filing cabinets and books', 8, '_Gameplay/HidingSpot ScienceClass4_2.8West', None, 0, '', ''),
    ('hide-bookshelf', 'Behind a bookshelf', 5, 'Male Wing Hiding Zone 1', None, 0, '', ''),
    ('hide-antique-wardrobe', 'Behind an antique wardrobe', 5, 'Basement Matron Hiding Zone', None, 270, '', ''),
    ('hide-screens', 'Behind hospital screens, corner', 5, 'Basement Supply Hiding Zone', None, 180, '', ''),
    ('hide-screens-wide', 'Behind hospital screens, wide', 5, 'Restricted Hiding Zone.2', None, 180, '', ''),
    ('hide-folding-screen', 'Behind a folding screen, damaged', 10, 'ROOM_MasterBedroom/Gameplay/Hiding Spot', None, 270, '', ''),
    ('hide-mattresses', 'Behind old mattresses', 10, 'ROOM_UtilityRoom/Hiding Spot', None, 0, '', ''),
    ('hide-old-fridge', 'Behind an old fridge', 10, 'ROOM_Kitchen/Gameplay/Hiding Spot', None, 270, '', ''),
    ('hide-armchair', 'Behind a broken armchair', 10, 'ROOM_UpstairsHallway/Gameplay/Hiding Spot', None, 180, '', ''),
    ('hide-easel', 'Behind a painter\'s easel', 12, '_Gameplay/Hiding Spot Art', None, 0, '', ''),
    ('hide-drying-rack', 'Behind a drying rack', 6, 'Gameplay/Hidingspot Utility', None, 0, '', ''),
    ('hide-tray-trolley', 'Behind a kitchen trolley', 45, 'Cooler Room_ROOM/Gameplay/Hiding Spot', None, 270, '', ''),
    ('hide-bins', 'Behind rubbish bins', 11, 'ROOM_Cafeteria Security/Blocked Zone.1', None, 270, '', ''),
    ('hide-barrels', 'Behind barrels', 5, 'Boiler Hiding Zone', None, 180, '', ''),
    ('hide-sleeping-bags', 'Behind rolled sleeping bags', 14, 'Yellow tent Sleeping bags Hiding area', None, 90, '', ''),
    ('hide-tent-teal', 'Small tent, teal', 14, '_Small Tents/Small Tent With Door', (-4.54, 7.89), None, '', ''),
    ('hide-tent-pink', 'Small tent, pink', 13, 'ROOM_CampsiteA/_Structure/Small Tent With Door', None, None, '', ''),
    ('hide-tent-green', 'Small tent, green', 13, '_SmallTents/Small Tent With Door.3', None, None, '', ''),
    ('hide-fallen-bookcases', 'Behind fallen bookcases', 8, 'HidingSpot Class31_2.3', None, 51, '', ''),
    ('hide-bookcase', 'Behind a broken bookcase', 8, 'HidingSpot Class 15_1.4', None, 301, '', ''),
    ('hide-display-cupboard', 'Behind a broken display cupboard', 10, 'ROOM_DiningRoom/Hiding Spot', None, 0, '', ''),
    ('hide-closet-door', 'Behind a closet door and a plant', 12, '_Gameplay/Hiding Spot LivingRoom', None, 205, '', ''),
    ('hide-coolers', 'Behind cooler boxes', 14, '_Gameplay/Cooler boxes hiding zone', None, 56, '', ''),
    ('hide-stretcher', 'Behind a hospital stretcher', 5, 'Female Wing Hiding Zone 2', None, 270, '', ''),
    ('hide-screen-blue', 'Behind a hospital screen, blue', 5, 'Operating Room Hiding Zone', None, 270, '', ''),
    ('hide-rubbish-bags', 'Behind a trolley with rubbish bags', 5, 'Morgue Hiding Zone', None, 180, '', ''),
]


def number(x):
    text = f'{x:.4f}'.rstrip('0').rstrip('.')
    return '0' if text in ('-0', '') else text


def shown(scene, go):
    """What is seen of it, also below; the blocked version is switched off."""
    if scene.objects[go]['on']:
        yield go
        for c in scene.down[go]:
            yield from shown(scene, c)


def corners(scene, c):
    d = scene.colliders[c]
    p = np.array([[x, y, z] for x in (-.5, .5) for y in (-.5, .5) for z in (-.5, .5)]) * d['size'] + d['center']
    m = scene.world(d['go'])
    return p @ m[:3, :3].T + m[:3, 3], m


def row(scene, one, name, end, place, wall, opens, shuts):
    found = [g for g in scene.objects if scene.path(g).endswith('/' + end)]
    if place:
        found.sort(key=lambda g: np.hypot(*(scene.world(g)[[0, 2], 3] - place)))
    if not found or len(found) > 1 and not place:
        raise SystemExit(f'{one}: {len(found)} with this path')
    go = found[0]
    below = list(scene.below(go))
    scripts = [k for g in below for k in scene.parts(g)]
    for bad in ('Prop', 'InteractEffects2', '?'):
        if bad in scripts:
            raise SystemExit(f'{one}: has {bad}')
    zone = next(g for g in below if set(scene.parts(g)) & {'ClosetZone', 'HidingSpot'})
    doors = 'ClosetZone' in scene.parts(zone)
    inside, m = zip(*[corners(scene, c) for c in scene.solid[zone] if scene.colliders[c]['trigger']])
    if wall is None:
        gap = np.mean(inside[0], 0) - np.mean([scene.world(g)[:3, 3] for g in below if set(scene.parts(g)) & {'HingeDoor', 'ClothDoor'}], 0)
        wall = np.degrees(np.arctan2(gap[0], gap[2]))
    # The trigger lies along the walls: the wall behind is one of its four sides.
    ahead = m[0][:3, 2]
    side = np.degrees(np.arctan2(ahead[0], ahead[2])) % 90
    back = min((side + 90 * k for k in range(4)), key=lambda a: abs((a - wall + 180) % 360 - 180))
    at = scene.world(go)[:3, 3]
    final = multiply(yaw(-back), scene.turn(go))
    seen = [r for g in shown(scene, go) for r in scene.of.get(g, []) if scene.visible(r)]
    model = np.concatenate([scene.shape(r)[0] for r in seen]) - at
    floor = (model if doors else np.concatenate([model, np.concatenate(inside) - at])) @ np.eye(3)
    turn = yaw(-back)
    now, ground = turned(turn, model), turned(turn, floor)
    lo, hi = ground.min(0), ground.max(0)
    low = now[:, 1].min()
    f = final / np.linalg.norm(final)
    print(one, 'back', round(back), 'size', (hi - lo).round(2), 'views', scripts.count('PhotonView'), 'zones', scripts.count('BlockedZone'),
          'mesh colliders', scripts.count('MeshCollider'), sorted(set(scripts) - {'Transform', 'MeshFilter', 'MeshRenderer', 'BoxCollider'}))
    if opens and not {opens, shuts} <= {scene.name(g) for g in below}:
        raise SystemExit(f'{one}: no {opens} or {shuts}')
    if not opens and 'BlockedZone' not in scripts:
        raise SystemExit(f'{one}: nothing blocks it')
    made = dict(id=one, name=name, group='Hiding places', pack=LEVELS[scene.level], path=scene.path(go), px=number(at[0]), py=number(at[1]), pz=number(at[2]),
                rx=f'{f[0]:.6f}', ry=f'{f[1]:.6f}', rz=f'{f[2]:.6f}', rw=f'{f[3]:.6f}', w=number(hi[0] - lo[0]), h=number(now[:, 1].max() - low), d=number(hi[2] - lo[2]),
                midx=number((lo[0] + hi[0]) / 2), bottom=number(low), midz=number((lo[2] + hi[2]) / 2), front=180, stands='Floor', hangs=0,
                views=scripts.count('PhotonView'), flags='ch' if doors else 'chn', shelves='', open=opens, shut=shuts)
    return made, dict(go=go, renderers=sorted({scene.renderers[r]['go'] for r in seen}))


def pictures():
    from pictures import write
    import struct
    file, folder = HERE + '/../../Data/pictures.bin', os.environ['MAPMAKER_CACHE']
    out = folder + '/hiding.bin'
    subprocess.run([sys.executable, '-X', 'utf8', '-I', HERE + '/pictures.py', '--catalog', OUT, '--pieces', f'{SHARE}/hiding-pieces.json', '--out', out], check=True)
    both = {}
    for path in (file, out):
        data = open(path, 'rb').read()
        at = 8
        for _ in range(struct.unpack_from('<i', data, 4)[0]):
            n = data[at]
            start, length = struct.unpack_from('<ii', data, at + 1 + n)
            both[data[at + 1:at + 1 + n].decode()] = data[start:start + length]
            at += 9 + n
    write(file, both)


if __name__ == '__main__':
    if sys.argv[1:] == ['pictures']:
        pictures()
        sys.exit()
    rows, pieces, level = [], {}, None
    for one, name, number_of, *rest in sorted(PLACES, key=lambda p: p[2]):
        if level != number_of:
            scene, level = Scene(number_of), number_of
        made, pieces[one] = row(scene, one, name, *rest)
        rows.append(made)
    order = [p[0] for p in PLACES]
    rows.sort(key=lambda r: order.index(r['id']))
    with open(OUT, 'w', encoding='utf8', newline='\n') as f:
        f.write('\t'.join(COLUMNS) + '\n')
        f.writelines('\t'.join(str(r[c]) for c in COLUMNS) + '\n' for r in rows)
    json.dump(pieces, open(f'{SHARE}/hiding-pieces.json', 'w'))
    print(len(rows), 'hiding places')
