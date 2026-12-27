"""Makes Data/works.tsv: the pieces of the catalogue that keep working in a match, with how many network IDs they take and what they do.

python -X utf8 -I works.py      (scenes from index_read.py; other folders: index_paths.py)
Which scripts may stay is written in one place, the list "Scripts" in Data/Works.cs. A piece works when one of those that do something is on it.
"""
import csv
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_paths import CATALOG, HERE, LEVELS, SHARE
from index_scene import Scene

source = open(HERE + '/../../Data/Works.cs', encoding='utf8').read()
KEPT = set(re.findall(r'"(\w+)"', re.search(r'Scripts = new[^{]*\{(.*?)\};', source, re.S).group(1)))
SIMPLE = {'PhotonView', 'PhotonTransformView', 'Prop', 'VRGrabbable', 'PhotonObjectInteract', 'ChildPhotonInteract', 'DisallowSmallMeshCulling'}
# What a piece does, by its scripts; the first that fits.
DOES = [('sink', {'Sink'}), ('flush', {'Toilet'}), ('screen', {'LightSource'}), ('switch', {'LightSwitch'}), ('robot', {'Locomotive'}), ('doll', {'Mannequin'}),
        ('use', {'InteractEffects2', 'AutoInteractEffects2', 'CassettePlayer', 'VendingMachine', 'WashingMachine', 'ProjectorToyController'}),
        ('open', {'HingeDoor', 'SlideDoor', 'ClothDoor', 'Drawer'}), ('fall', {'Painting'}), ('use', {'InteractEffects'}), ('candle', {'Candle'}), ('take', {'Equipment', 'PropHelmet', 'Prop'}),
        ('clock', {'AnalogueClock', 'AnalogClockScript'}), ('print', {'Window'}), ('hum', {'ReactToFuseboxState', 'AudioEffects'})]
# A light of its own that no switch belongs to in the game: only decoration, as before. The last two carry parts of a menu or of a quest.
NEVER = {'drinks-fridge', 'fire-exit-sign', 'kitchen-extractor', 'fan-2', 'igniter', 'whiteboard', 'chapel-crucifix'}
# Only a thing with a screen is switched by a remote or a keyboard.
SCREENS = set(re.findall(r'"([\w-]+)"', re.search(r'Screens = new[^{]*\{(.*?)\};', source, re.S).group(1)))

if __name__ == '__main__':
    pieces = json.load(open(SHARE + '/pieces.json'))
    lamps = set(re.findall(r'"([a-z0-9-]+)"', open(HERE + '/../../Data/Wiring.cs', encoding='utf8').read())) | {'floorlamp'}
    rows, scenes = [], {}
    numbers = {name: number for number, name in LEVELS.items()}
    for r in csv.DictReader(open(CATALOG, encoding='utf8'), delimiter='\t'):
        one = r['id']
        if one in NEVER or one in lamps:
            continue
        level = numbers[r['pack'] or 'Test_Level']
        scene = scenes.get(level)
        if scene is None:
            scene = scenes[level] = Scene(level)
        scripts = [k for g in scene.below(pieces[one]['go']) for k in scene.parts(g)]
        found = set(scripts) & KEPT
        # Test_Level's own first things keep all they have and are counted in the catalogue.
        first = r['pack'] == '' and r['px'] == ''
        if first or not found - SIMPLE and 'p' in r['flags']:
            continue
        does = next((name for name, those in DOES if found & those and (name != 'screen' or one in SCREENS)), None)
        if does is None:
            continue
        rows.append((one, does, scripts.count('PhotonView')))
    with open(HERE + '/../../Data/works.tsv', 'w', encoding='utf8', newline='') as f:
        f.write('id\tdoes\tviews\n' + ''.join(f'{a}\t{b}\t{c}\n' for a, b, c in rows))
    count = {}
    for _, does, views in rows:
        n = count.setdefault(does, [0, 0])
        n[0] += 1
        n[1] += views
    print(len(rows), 'pieces work:', ', '.join(f'{k} {n} ({v} ids)' for k, (n, v) in count.items()))
