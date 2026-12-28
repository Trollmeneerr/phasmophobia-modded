"""Makes Data/pictures.bin: a picture of every asset in the catalogue. Only what changed is made again.

python -X utf8 -I pictures.py [--catalog file.tsv] [--pieces pieces.json] [--out pictures.bin] [--only id,id] [--again] [--maps folder]
--pieces  optional, {id: {go: path id of the root, renderers: [path ids of the game objects to draw]}}
--again   draws everything again, also what didn't change
--maps    a folder with rooms/*.json and houses/*.json (from Tools/roomcheck): adds pictures room.<name> and house.<name>
Environment: PHASMO = the game's folder, MAPMAKER_CACHE = folder for models and textures.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import argparse, glob, hashlib, io, json, struct, time, traceback
from concurrent.futures import ProcessPoolExecutor
import numpy as np
import UnityPy
import render_models as models

DATA = os.path.join(models.HERE, '../../Data')
SIZE, LOOK = 160, 4  # LOOK: one higher when the drawing changes
OLD = 'Test_Level'


def rows(path):
    lines = open(path, encoding='utf-8').read().replace('\r', '').split('\n')
    head = lines[0].split('\t')
    return [dict(zip(head, l.split('\t'))) for l in lines[1:] if l]


def number(text): return float(text) if text else 0.0


def levels():
    """Scene name -> number of its level file."""
    env = UnityPy.load(f'{models.GAME}/globalgamemanagers')
    build = next(o for o in env.objects if o.type.name == 'BuildSettings').read_typetree()
    return {os.path.splitext(os.path.basename(p))[0]: n for n, p in enumerate(build['scenes'])}


def stamp(row, piece):
    keys = ('pack', 'path', 'px', 'py', 'pz', 'rx', 'ry', 'rz', 'rw', 'midx', 'bottom', 'midz')
    return hashlib.md5(json.dumps([models.VERSION, [row[k] for k in keys], piece]).encode()).hexdigest()


def locate(scene, row):
    """The original's game object, the same way as the mod finds it."""
    if not row['px']: return scene.find('ZONE_Interior', row['path'])
    at, name = np.array([number(row[k]) for k in ('px', 'py', 'pz')]), row['path'].split('/')[-1]
    away = {g: np.linalg.norm(scene.world(scene.transform[g])[:3, 3] - at) for g, d in scene.go.items() if d['m_Name'] == name and g in scene.transform}
    return min(away, key=away.get)


def upright(scene, go, row):
    if row['rw']: return models.rotation([number(row[k]) for k in ('rx', 'ry', 'rz', 'rw')])
    # Test_Level: as it is, but one of the houses there stands slightly askew.
    t = scene.transform[go]
    while True:
        up = scene.transforms[t]['m_Father']['m_PathID']
        if scene.go[scene.transforms[up]['m_GameObject']['m_PathID']]['m_Name'] == 'ZONE_Interior': break
        t = up
    r = scene.turned(t)
    lean = np.degrees(np.arccos(np.clip((np.trace(r) - 1) / 2, -1, 1)))
    return (r.T if lean < 3 else np.eye(3)) @ scene.turned(scene.transform[go])


def extract(level, jobs):
    """In a process of its own: all models of one scene. Gives what went wrong."""
    scene, wrong = models.Scene(level), []
    for row, piece, mark in jobs:
        try:
            go = piece.get('go') if piece.get('go') in scene.go else locate(scene, row)
            seen = piece.get('renderers') or scene.visible(go)
            seen = list(dict.fromkeys(g if g in scene.go else scene.tree(g)['m_GameObject']['m_PathID'] for g in seen))
            model = scene.model(go, seen, upright(scene, go, row), np.array([number(row[k]) for k in ('midx', 'bottom', 'midz')]))
            models.save(row['id'], model, mark)
            if model is None: wrong.append((row['id'], 'nothing to see'))
            else:
                size = np.ptp(model['pos'], 0)
                if abs(size - [number(row[k]) for k in 'whd']).max() > .03 + .04 * size.max(): wrong.append((row['id'], f'is {size.round(2)}, the catalogue says {row["w"]} {row["h"]} {row["d"]}'))
        except Exception:
            wrong.append((row['id'], traceback.format_exc(limit=-2).replace('\n', ' | ')[-300:]))
    return wrong


def fill_cache(todo, pieces, workers=5):
    """Takes the models that are missing or changed out of the game."""
    numbers, jobs = None, {}
    for row in todo:
        piece = pieces.get(row['id'], {})
        mark = stamp(row, piece)
        if models.load(row['id'], True) == mark: continue
        numbers = numbers or levels()
        jobs.setdefault(numbers[row['pack'] or OLD], []).append((row, piece, mark))
    wrong = []
    if jobs:
        with ProcessPoolExecutor(workers) as pool:
            work = [pool.submit(extract, level, part) for level, whole in jobs.items() for part in (whole[i:i + 400] for i in range(0, len(whole), 400))]
            for w in work: wrong += w.result()
    print(sum(map(len, jobs.values())), 'models taken out of', len(jobs), 'scenes')
    return wrong


KEYLIGHT = np.array([-.25, 1.1, -.75])


def camera(row, size):
    """Yaw and pitch it is seen from."""
    yaw = 30 + number(row['front']) - 180
    if row['stands'] == 'Ceiling': return yaw, -12
    if row['stands'] == 'Wall': return yaw, 20
    flat = size[1] / max(min(size[0], size[2]), 1e-3)
    return yaw, 58 if flat < .12 else 38 if flat < .3 else 25


def draw_one(draw, model, row, around=0, size=SIZE):
    import render
    mesh = draw.mesh(model)
    box = np.ptp(model['pos'], 0)
    yaw, pitch = camera(row, box)
    yaw += around
    draw.lights(mesh, models.turn(yaw - 30) @ KEYLIGHT)
    view, eye, ahead = render.look(model['pos'], yaw, pitch, .88)
    ground, reach = None, np.linalg.norm(box) * .9
    if row['stands'] in ('Floor', 'Top'):
        low = np.array([0, model['pos'][:, 1].min(), 0])
        ground = low, np.array([0, 1., 0]), low, reach
    elif row['stands'] == 'Wall' and not around:
        front = models.turn(number(row['front'])) @ [0, 0, 1.]
        back = (model['pos'] @ front).min() * front + [0, box[1] / 2, 0]
        ground = back, front, back, reach
    image = draw.picture(mesh, view, eye, ahead, False, (size, size), ground)
    seen = np.asarray(image.convert('L'), float)
    seen = seen[abs(np.asarray(image, int) - render.BACK).max(2) > 12]
    light = np.percentile(seen, 60) if len(seen) else 255
    if light < 88:  # dark things: more light, or they drown in the dark background
        image = draw.picture(mesh, view, eye, ahead, False, (size, size), ground, gain=min((88 / max(light, 1)) ** 1.4, 2.0))
    mesh.free()
    return image


def main():
    a = argparse.ArgumentParser()
    a.add_argument('--catalog', default=f'{DATA}/catalog.tsv')
    a.add_argument('--pieces')
    a.add_argument('--out', default=f'{DATA}/pictures.bin')
    a.add_argument('--only', default='')
    a.add_argument('--again', action='store_true')
    a.add_argument('--maps')
    a = a.parse_args()
    start = time.time()
    catalog = rows(a.catalog)
    if a.only: catalog = [r for r in catalog if r['id'] in a.only.split(',')]
    pieces = read_pieces(a.pieces)
    wrong = fill_cache(catalog, pieces)
    folder = f'{models.CACHE}/pictures'
    os.makedirs(folder, exist_ok=True)
    known = json.load(open(f'{folder}/marks.json')) if os.path.exists(f'{folder}/marks.json') else {}
    draw, made = None, 0
    for row in catalog:
        mark, file = [LOOK, stamp(row, pieces.get(row['id'], {})), row['front'], row['stands']], f"{folder}/{row['id']}.jpg"
        if known.get(row['id']) == mark and os.path.exists(file) and not a.again: continue
        model = models.load(row['id'])
        if model is None: continue
        if draw is None:
            import render
            draw = render.Draw()
        try: draw_one(draw, model, row).save(file, 'JPEG', quality=88, subsampling=0, optimize=True)
        except Exception: wrong.append((row['id'], traceback.format_exc(limit=-2).replace('\n', ' | ')[-300:])); continue
        known[row['id']] = mark
        made += 1
        if made % 200 == 0: json.dump(known, open(f'{folder}/marks.json', 'w'))  # a run that is stopped goes on from here
    json.dump(known, open(f'{folder}/marks.json', 'w'))
    print(made, 'pictures drawn', f'{time.time() - start:.0f} s')
    for id, text in wrong: print('  ', id, text)
    if a.only: return
    found = {r['id']: open(f"{folder}/{r['id']}.jpg", 'rb').read() for r in catalog if r['id'] in known and os.path.exists(f"{folder}/{r['id']}.jpg")}
    if a.maps: found.update(map_pictures(a.maps, catalog, pieces))
    write(a.out, found)


def map_pictures(folder, catalog, pieces):
    from house import House
    maps = {}
    for kind in ('room', 'house'):
        for f in sorted(glob.glob(f'{folder}/{kind}s/*.json')):
            m = json.load(open(f, encoding='utf-8-sig'))
            maps[f"{kind}.{m['name']}"] = m
    house, out = House(catalog, pieces), {}
    house.fetch(maps.values())
    for id, m in maps.items():
        data = io.BytesIO()
        house.picture(m, size=(SIZE, SIZE), bare=True).save(data, 'JPEG', quality=88, subsampling=0, optimize=True)
        out[id] = data.getvalue()
    return out


def read_pieces(path):
    if not path: return {}
    return {id: dict(go=p.get('go'), renderers=sorted(p['renderers'])) for id, p in json.load(open(path, encoding='utf-8')).items()}


def write(path, pictures):
    """MMP1, number of pictures, per picture its id, place and length; then the pictures."""
    ids = sorted(pictures)
    at = 8 + sum(1 + len(i.encode()) + 8 for i in ids)
    head = b'MMP1' + struct.pack('<i', len(ids))
    for i in ids:
        head += struct.pack('B', len(i.encode())) + i.encode() + struct.pack('<ii', at, len(pictures[i]))
        at += len(pictures[i])
    with open(path, 'wb') as f: f.write(head + b''.join(pictures[i] for i in ids))
    print(path, len(ids), 'pictures', f'{at / 1e6:.1f} MB')


if __name__ == '__main__': main()
