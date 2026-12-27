"""Makes Data/doors.tsv: the leaves of the game's doors. The mod hangs them in the working door of Test_Level.

python -X utf8 -I doors.py              the table (scenes from index_read.py; other folders: index_paths.py)
python -X utf8 -I doors.py pictures     adds their pictures to Data/pictures.bin (MAPMAKER_CACHE: a folder for models)
Same columns as catalog.tsv. At angle 0 a leaf is along X with its hinge in the west. The first two are Test_Level's own, inside and outside:
only their measures count. Ids never change.
"""
import json
import os
import struct
import subprocess
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_paths import HERE, LEVELS, SHARE
from index_scene import Scene, multiply, turned, yaw

OUT = os.path.normpath(HERE + '/../../Data/doors.tsv')
COLUMNS = 'id name group pack path px py pz rx ry rz rw w h d midx bottom midz front stands hangs views flags shelves'.split()
FRAME = 'Single Doorway(Frame Mounted Hinges) DIN/'
# id, name, group, level, end of its path, a material it must have
DOORS = [
    ('base-inside', 'White', 'Houses', 62, 'ROOM_Props_Building/Interior Door TGL/Mesh Manager/Hinges', ''),
    ('base-front', 'White front door', 'Front doors', 62, 'Front Door TGL/Mesh Manager/Hinges', ''),
    ('door-willow', 'Panelled, Willow', 'Houses', 12, 'Interior Door WIL/Mesh Manager/Door_PoolTable', ''),
    ('door-willow-glass', 'With glass, Willow', 'Houses', 12, 'Interior Double Door WIL/Mesh Manager/Door_Kitchen.1', 'Interior Double Door Glass'),
    ('door-edgefield', 'Painted, Edgefield', 'Houses', 6, 'Interior Door EDG/Mesh Manager/Hinges', ''),
    ('door-princess', 'Girl\'s room, princess', 'Houses', 6, 'Interior Door EDG.5/Mesh Manager/Hinges', 'PrincessDoorDecor EDG'),
    ('door-road-sign', 'Teenager\'s room, road sign', 'Houses', 6, 'Interior Door EDG.4/Mesh Manager/Hinges', 'Road Sign'),
    ('door-stars', 'Child\'s room, stars', 'Houses', 6, 'Interior Door EDG.7/Mesh Manager/Hinges', 'PlasticStar'),
    ('door-farm', 'Wood, farmhouse', 'Old houses', 9, 'Single Wooden Door (Interior) DOOR', 'Single Wooden Door (Interior)'),
    ('door-farm-glass', 'Wood with glass, farmhouse', 'Old houses', 9, 'Double Glass Hinged Door (Interior)/Double Door Right', ''),
    ('door-farm-old', 'Wood, worn', 'Old houses', 10, 'Single Wooden Door (Interior) DOOR', 'Grafton Single Wooden Door (Interior)'),
    ('door-lighthouse', 'Lighthouse, upstairs', 'Old houses', 15, '_Structure/Door Parent/LH Upstairs door', ''),
    ('door-lighthouse-2', 'Lighthouse, downstairs', 'Old houses', 15, 'Lighthouse-Entry-House-Living-Room-Door/LH Entry House Door.1', ''),
    ('door-front-tanglewood', 'Front door, Tanglewood', 'Front doors', 4, 'Front Door TGL/Mesh Manager/Door_Front', ''),
    ('door-front-edgefield', 'Front door, Edgefield', 'Front doors', 6, 'Front Door EDG/Mesh Manager/Hinges_FrontDoor', ''),
    ('door-front-willow', 'Front door, Willow', 'Front doors', 12, 'Front Door WIL/Mesh Manager/Door_Front', ''),
    ('door-front-farm', 'Front door, farmhouse', 'Front doors', 9, 'Single Wooden Hinged Door (Exterior)/Single Door', ''),
    ('door-front-farm-old', 'Front door, worn farmhouse', 'Front doors', 10, 'Single Wooden Hinged Door Grafton (Exterior)/Single Door', ''),
    ('door-front-lighthouse', 'Front door, lighthouse', 'Front doors', 15, 'Entry House/_Structure/LH Front Door', ''),
    ('door-front-asylum', 'Front door, asylum', 'Front doors', 5, '_Environment/Asylum Front Door', ''),
    ('door-front-diner', 'Glass door, diner', 'Front doors', 45, 'Double Front Door (Hinges) DIN/Double Front Door Left DIN', ''),
    ('door-camp-glass', 'Glass door, campsite', 'Front doors', 13, 'Door Indoor Glass Double (1).4/DoorLeft', ''),
    ('door-office', 'Office, with window', 'Public buildings', 45, FRAME + 'Single Office Door DIN', 'Common Doors Glass'),
    ('door-plain', 'Plain', 'Public buildings', 6, FRAME + 'Single Door DIN', ''),
    ('door-kitchen', 'Steel, restaurant kitchen', 'Public buildings', 45, FRAME + 'Single Kitchen Door DIN', ''),
    ('door-fire-exit', 'Fire exit', 'Public buildings', 45, FRAME + 'Fire Exit DIN', ''),
    ('door-school', 'School entrance', 'Public buildings', 8, '_Props/DoorMain/DoorMain_L', ''),
    ('door-prison', 'Prison, with glass', 'Public buildings', 11, 'Guardbooth_Door/Door_01/Door Hinge', ''),
    ('door-prison-office', 'Prison, office', 'Public buildings', 11, 'Door_Upper_WardensOffice/Door_Upper_WardensOffice Hinge', ''),
    ('door-prison-main', 'Prison, entrance', 'Public buildings', 11, 'Door_Entrance_MAIN/Door_Entrance_MAIN Hinge', ''),
    ('door-asylum-hallway', 'Asylum hallway', 'Asylum', 5, 'ROOM_Basement Corridor/Asylum Hallway Door.3/Door_Main', ''),
    ('door-asylum', 'Asylum cell', 'Asylum', 5, 'ROOM_Male Room 2/Asylum Door.3/Door_Main', ''),
    ('door-asylum-torture', 'Asylum cell, rusty', 'Asylum', 5, 'ROOM_Experimental Cell 3/Asylum Door.3/Door_Main', ''),
    ('door-asylum-bloody', 'Asylum cell, bloody', 'Asylum', 5, 'ROOM_Experimental Cell 2/Asylum Door.3/Door_Main', 'Bloody Door'),
    ('door-padded', 'Padded cell', 'Asylum', 5, 'ROOM_Padded Room Clean/Padded Asylum Door/Door_Main', ''),
    ('door-padded-bloody', 'Padded cell, bloody', 'Asylum', 5, 'ROOM_Padded Room Ruined/Padded Asylum Door.1/Door_Main', ''),
    # Two working doors in one frame, in Test_Level itself (Data/Doors.cs, Double).
    ('door-double-willow', 'Double, with glass', 'Houses', 62, 'ROOM_KitchenRework_STRUCTURE/Interior Double Door WIL', ''),
    # Never opens in the game; the mod hangs it on a hinge at its top (Build/GarageDoor.cs).
    ('door-garage-ridgeview', 'Garage door, Ridgeview', 'Garage', 7, 'ROOM_Garage/Structure/Door_Garage_3x', ''),
]


def number(x):
    text = f'{x:.4f}'.rstrip('0').rstrip('.')
    return '0' if text in ('-0', '') else text


def row(scene, one, name, group, end, material):
    for go in scene.objects:
        if not scene.path(go).endswith(end):
            continue
        seen = [r for g in scene.below(go) if scene.active(g) for r in scene.of.get(g, []) if scene.visible(r)]
        if not seen or material and not any(str(scene.materials.get(m)) == material for r in seen for m in scene.renderers[r]['materials']):
            continue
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
    # The object itself is on the hinge.
    if v[:, 0].min() + v[:, 0].max() < 0:
        angle += 180
        v = turned(yaw(angle), model)
    lo, hi = v.min(0), v.max(0)
    f = multiply(yaw(angle), scene.turn(go))
    f = f / np.linalg.norm(f)
    print(one, (hi - lo).round(2), 'hinge', lo[0].round(3), 'moves', round(float(angle), 1))
    if one.startswith('base'):
        for g in scene.below(go):
            print('   ', scene.path(g)[len(scene.path(go)):], scene.active(g), scene.objects[g].get('layer'), scene.parts(g)[1:], [bool(r in seen) for r in scene.of.get(g, [])])
    made = dict(id=one, name=name, group=group, pack='' if scene.level == 62 else LEVELS[scene.level], path=scene.path(go), px=number(at[0]), py=number(at[1]), pz=number(at[2]),
                rx=f'{f[0]:.6f}', ry=f'{f[1]:.6f}', rz=f'{f[2]:.6f}', rw=f'{f[3]:.6f}', w=number(hi[0] - lo[0]), h=number(hi[1] - lo[1]), d=number(hi[2] - lo[2]),
                midx=number((lo[0] + hi[0]) / 2), bottom=number(lo[1]), midz=number((lo[2] + hi[2]) / 2), front=180, stands='Floor', hangs=0, views=0, flags='', shelves='')
    return made, dict(go=go, renderers=sorted({scene.renderers[r]['go'] for r in seen}))


def pictures(table=OUT, pieces='doors-pieces', before=''):
    from pictures import write
    file, folder = HERE + '/../../Data/pictures.bin', os.environ['MAPMAKER_CACHE']
    out = f'{folder}/{pieces}.bin'
    subprocess.run([sys.executable, '-X', 'utf8', '-I', HERE + '/pictures.py', '--catalog', table, '--pieces', f'{SHARE}/{pieces}.json', '--out', out], check=True)
    both = {}
    for path in (file, out):
        data = open(path, 'rb').read()
        at = 8
        for _ in range(struct.unpack_from('<i', data, 4)[0]):
            n = data[at]
            start, length = struct.unpack_from('<ii', data, at + 1 + n)
            both[(before if path == out else '') + data[at + 1:at + 1 + n].decode()] = data[start:start + length]
            at += 9 + n
    write(file, both)


if __name__ == '__main__':
    if sys.argv[1:] == ['pictures']:
        pictures()
        sys.exit()
    rows, pieces, level = [], {}, None
    for one, name, group, number_of, *rest in sorted(DOORS, key=lambda p: p[3]):
        if level != number_of:
            scene, level = Scene(number_of), number_of
        made, pieces[one] = row(scene, one, name, group, *rest)
        rows.append(made)
    order = [p[0] for p in DOORS]
    rows.sort(key=lambda r: order.index(r['id']))
    with open(OUT, 'w', encoding='utf8', newline='\n') as f:
        f.write('\t'.join(COLUMNS) + '\n')
        f.writelines('\t'.join(str(r[c]) for c in COLUMNS) + '\n' for r in rows)
    json.dump(pieces, open(f'{SHARE}/doors-pieces.json', 'w'))
    print(len(rows), 'doors')
