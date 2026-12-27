"""Makes Data/switches.tsv: the light switches of the game's other maps. The mod hangs their look over its own working switch.

python -X utf8 -I switches.py              the table (scenes from index_read.py; other folders: index_paths.py)
python -X utf8 -I switches.py pictures     adds their pictures to Data/pictures.bin (MAPMAKER_CACHE: a folder for models)
Same columns as catalog.tsv. At angle 0 a switch looks south, with its back flat against the wall. Which part is the lever and how it
turns is in Data/SwitchStyles.cs. Ids never change.
"""
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from doors import COLUMNS, number, pictures
from index_paths import HERE, LEVELS, SHARE
from index_scene import Scene, multiply, turned, yaw

OUT = os.path.normpath(HERE + '/../../Data/switches.tsv')
# id, name, level, end of its path, the way its plate looks along its own z
SWITCHES = [
    ('switch-usual', 'Usual', 62, 'ROOM_Props_Building/Lighting/LightSwitch', 1),
    ('switch-house', 'House', 4, 'ROOM_LivingRoom/_Lighting/LightSwitch.2', -1),
    ('switch-single', 'Brass', 9, 'ROOM_WalkinWardrobe/Lighting/LightSwitch.3', 1),
    ('switch-single-dirty', 'Brass, worn', 10, 'ROOM_Attic/Lighting/LightSwitch Dirty.4', 1),
    ('switch-dirty', 'Dirty', 11, 'ROOM_Reception/_Lighting/LightSwitchDirty', -1),
    ('switch-lighthouse', 'Toggle', 15, 'Child Room/_Lighting/Toggle-LightSwitch.5', 1),
]

SKINNED = 'switch-house', 'switch-dirty'


def row(scene, one, name, end, looks, group='Switches', without=()):
    go = next(g for g in scene.objects if scene.path(g).endswith(end))
    if one in SKINNED:
        # Its model is made to go with two bones, and stands somewhere else by itself.
        for g in scene.below(go):
            for r in scene.of.get(g, []):
                if scene.renderers[r].get('bones'):
                    scene.renderers[r] = scene.renderers[r] | dict(bones=None)
                    scene._world[g] = scene.world(go)
    seen = [r for g in scene.below(go) if scene.active(g) and not any('/' + w in scene.path(g) for w in without) for r in scene.of.get(g, []) if scene.visible(r)]
    at = scene.world(go)[:3, 3]
    model = np.concatenate([scene.shape(r)[0] for r in seen]) - at
    q = scene.turn(go)
    face = turned(q, np.array([[0., 0., looks]]))[0]
    angle = np.degrees(np.arctan2(face[0], face[2]))  # of where it looks, from north to east
    angle = 180 - angle
    v = turned(yaw(angle), model)
    lo, hi = v.min(0), v.max(0)
    # The plate lies on the wall; a lever may go through it.
    plate = [r for r in seen if scene.name(scene.renderers[r]['go']) != 'Switch_lever']
    hi[2] = turned(yaw(angle), np.concatenate([scene.shape(r)[0] for r in plate]) - at)[:, 2].max()
    f = multiply(yaw(angle), q)
    f = f / np.linalg.norm(f)
    print(one, scene.path(go), (hi - lo).round(3), 'face', face.round(3), 'now', turned(f, np.array([[0., 0., looks]]))[0].round(3))
    for g in scene.below(go):
        print('   ', scene.path(g)[len(scene.path(go)):], scene.active(g), 'layer', scene.objects[g].get('layer'), scene.parts(g)[1:], (turned(yaw(angle), (scene.world(g)[:3, 3] - at)[None])[0]).round(4), [r in seen for r in scene.of.get(g, [])])
    return dict(id=one, name=name, group=group, pack='' if scene.level == 62 else LEVELS[scene.level], path=scene.path(go), px=number(at[0]), py=number(at[1]), pz=number(at[2]),
                rx=f'{f[0]:.6f}', ry=f'{f[1]:.6f}', rz=f'{f[2]:.6f}', rw=f'{f[3]:.6f}', w=number(hi[0] - lo[0]), h=number(hi[1] - lo[1]), d=number(hi[2] - lo[2]),
                midx=number((lo[0] + hi[0]) / 2), bottom=number(lo[1]), midz=number((lo[2] + hi[2]) / 2), front=180, stands='Wall', hangs=0, views=0, flags='',
                shelves=''), dict(go=go, renderers=sorted({scene.renderers[r]['go'] for r in seen}))


if __name__ == '__main__':
    if sys.argv[1:] == ['pictures']:
        pictures(OUT, 'switches-pieces')
        sys.exit()
    rows, pieces = [], {}
    for one, name, level, end, looks in SWITCHES:
        made, pieces[one] = row(Scene(level), one, name, end, looks)
        rows.append(made)
    with open(OUT, 'w', encoding='utf8', newline='\n') as f:
        f.write('\t'.join(COLUMNS) + '\n')
        f.writelines('\t'.join(str(r[c]) for c in COLUMNS) + '\n' for r in rows)
    json.dump(pieces, open(f'{SHARE}/switches-pieces.json', 'w'))
