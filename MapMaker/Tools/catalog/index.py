"""Makes Data/catalog.tsv from the evidence of all scenes.

Every kind (the same models with the same materials) becomes one asset. How it stands, which side is its front and how high it hangs
is taken from how the game's own rooms use that model. How to run everything: Tools/HANDOFF-index.md
"""
import csv
import glob
import hashlib
import json
import os
import pickle
import re
import shutil
import sys
from collections import Counter, defaultdict

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_evidence import tight, turn_points
from index_names import GROUPS, group, readable
from index_paths import CACHE, CATALOG, HERE, LEVELS, SHARE
from index_scene import Scene, multiply, turned, yaw
from index_shelves import shelves

ORDER = {level: n for n, level in enumerate(LEVELS)}
COLUMNS = 'id name group pack path px py pz rx ry rz rw w h d midx bottom midz front stands hangs views flags shelves'.split()
SMALL = {'Food', 'Books', 'Small things', 'Kitchen', 'Bathroom', 'Electronics', 'Decoration', 'Kids', 'Hobby', 'Garage', 'Medical', 'School', 'Lamps', 'Camping', 'Garden', 'Storage', 'Other', 'Prison'}
NO_SHELVES = {'Lamps', 'Food', 'Books', 'Building parts', 'Decoration'}
SOFT = re.compile(r'\bbed\b|mattress|sofa|couch|chair|\bseat|ottoman|pou+f|cushion|bean bag|crib|booth|sleeping|stool|\bbench', re.I)
FRONTS = re.compile(r'door|drawer|handle|knob|screen|button|dial|lock|flap|keyboard', re.I)
HELPERS = re.compile(r'help|collider|fingerprint|lod_?[1-9]|shadow|fog|occlu|navmesh|trigger|water|flush|^tr$|clone|uv', re.I)


def inverse(q):
    return np.array([-q[0], -q[1], -q[2], q[3]])


def between(a, b):
    """The smallest turn from direction a to direction b."""
    a, b = a / np.linalg.norm(a), b / np.linalg.norm(b)
    c = float(a @ b)
    if c < -0.999999:
        side = np.cross(a, [1, 0, 0]) if abs(a[0]) < 0.9 else np.cross(a, [0, 0, 1])
        return np.r_[side / np.linalg.norm(side), 0.0]
    q = np.r_[np.cross(a, b), 1 + c]
    return q / np.linalg.norm(q)


def angle(a, b):
    return float(np.degrees(np.arccos(np.clip(a @ b, -1, 1))))


def angle_of(q):
    return float(np.degrees(2 * np.arccos(min(1, abs(q[3])))))


def usual_up(standing):
    """Which way is up for a model, seen by the model itself: what most of its copies do. Gives (up, share of copies that agree)."""
    ups = np.array([turned(inverse(p['base']), [0, 1, 0]) for p in standing])
    weight = np.array([1.0 if p['gap'] < 0.05 or min([w for w in p['walls'] if w is not None], default=9) < 0.15 or p['ceiling'] < 0.1 else 0.3 for p in standing])
    near = ups @ ups.T > np.cos(np.radians(8))
    best = int((near @ weight).argmax())
    up = (ups[near[best]] * weight[near[best]][:, None]).sum(0)
    up /= np.linalg.norm(up)
    axis = np.zeros(3)
    axis[np.abs(up).argmax()] = np.sign(up[np.abs(up).argmax()])
    share = float(weight[near[best]].sum() / weight.sum())
    if angle(up, axis) < 12:
        up = axis
    return up, share


class Kind:
    def __init__(self, copies):
        self.copies = copies
        self.key = copies[0]['key']
        self.name = Counter(re.sub(r'(\.\d+|\s*\(\d+\)|\(Clone\))+$', '', p['name']).strip() for p in copies).most_common(1)[0][0]
        self.code = hashlib.md5(repr(self.key).encode()).hexdigest()[:12]


def load():
    pieces = [p for level in LEVELS for p in pickle.load(open(f'{CACHE}/evidence_{level}.pkl', 'rb'))]
    for p in pieces:
        p['base'], p['turn'], p['at'] = np.array(p['base']), np.array(p['turn']), np.array(p['at'])
    return pieces


def same_look(a, b, looks):
    """The same models, and materials between which nobody sees a difference."""
    for (_, one), (_, two) in zip(a.key, b.key):
        for m, n in zip(one, two):
            if m == n:
                continue
            x, y = looks.get(m), looks.get(n)
            if not x or not y or np.abs(x['picture'].astype(int) - y['picture'].astype(int)).mean() > 9:
                return False
    return True


def kinds_of(pieces, looks):
    by = defaultdict(list)
    for p in pieces:
        if 0.01 <= max(p['size']) <= 15:
            by[p['key']].append(p)
    models = defaultdict(list)
    for copies in by.values():
        kind = Kind(copies)
        same = models[tuple(m for m, _ in kind.key)]
        twin = next((k for k in same if same_look(k, kind, looks)), None)
        if twin:
            twin.copies += copies
        else:
            same.append(kind)
    return [k for same in models.values() for k in same]


def original(kind, up):
    """The copy that is best to take: whole, switched on, upright, of the usual size, in the smallest map."""
    sizes = np.array([np.prod(np.abs(p['scale'])) ** (1 / 3) for p in kind.copies])
    usual = np.median(sizes)
    places = Counter((p['level'], p['name'], tuple(np.round(p['at'], 1))) for p in kind.copies)

    def bad(n):
        p = kind.copies[n]
        lean = angle(turned(inverse(p['base']), [0, 1, 0]), up)
        return (sum(not HELPERS.search(h) for h in p['hidden']), not p['on'], p['skew'] > 0.01, min(p['signs']) < 0, lean > 3 and round(lean / 30) + 1, abs(sizes[n] / usual - 1) > 0.05,
                places[(p['level'], p['name'], tuple(np.round(p['at'], 1)))] > 1, ORDER[p['level']], p['path'].count('/'), p['path'], p['go'])
    return kind.copies[min(range(len(kind.copies)), key=bad)]


def front_votes(copies, stand, up, thin):
    """For each side (south, east, north, west): how much says that this is the front. "stand" turns the model's own view to the world."""
    votes, heard = np.zeros(4), 0
    for p in copies:
        if angle(turned(inverse(p['base']), [0, 1, 0]), up) > 15:
            continue
        near = np.array([np.exp(-max(g, 0) / 0.1) if g is not None and g > -0.15 else 0 for g in p['walls']])
        if near.sum() < 0.25:
            continue
        near = near ** 2 / (near ** 2).sum() * min(near.max() * 1.2, 1)
        for side, n in zip(p['sides'], near):
            d = turned(stand, side)
            compass = np.array([-d[2], d[0], d[2], -d[0]])  # of a side: how much it looks south, east, north, west
            k = int(compass.argmax())
            if compass[k] > 0.8:
                votes[(k + 2) % 4] += n
        heard += 1
    if thin is not None:  # a flat thing on a wall
        votes[[1, 3] if thin == 0 else [0, 2]] *= 0.1
    return votes / max(1, heard) * min(1, 0.4 + heard / 8), heard


def shape_votes(points, parts, name, kind_group):
    """The same from the shape: a backrest is behind, doors and drawers are in front."""
    votes = np.zeros(4)
    lo, hi = points.min(0), points.max(0)
    mid, size = (lo + hi) / 2, np.maximum(hi - lo, 1e-6)
    if kind_group == 'Seats' or re.search(r'chair|sofa|toilet|\bbed\b|bath|sink|crib|throne', name, re.I):
        top = points[points[:, 1] > hi[1] - 0.18 * size[1]]
        off = ((top.min(0) + top.max(0)) / 2 - mid) / size
        strength = 1.6 if kind_group == 'Seats' else 0.7
        for k, v in enumerate([off[2], -off[0], -off[2], off[0]]):  # the high part is in the north: the front is south
            votes[k] += strength * max(0, v - 0.12) * 2.5
    at = 0
    front, rest = [], []
    for part, count in parts:
        (front if FRONTS.search(part) else rest).append(points[at:at + count])
        at += count
    if front and rest:
        f = np.concatenate(front)
        off = ((f.min(0) + f.max(0)) / 2 - mid) / size
        for k, v in enumerate([-off[2], off[0], off[2], -off[0]]):
            votes[k] += max(0, v - 0.08) * 2.5
    return votes


def place(copies, chosen, light):
    """Floor, Top, Wall or Ceiling, and how high it hangs."""
    count, heights = Counter(), []
    for p in copies:
        walls = [w for w in p['walls'] if w is not None]
        if p['gap'] < 0.05:
            under = [u for u in p['under'] if u is None or u not in light]
            count['Top' if under and sum(u is not None for u in under) * 2 > len(under) else 'Floor'] += 1
        elif p['ceiling'] < 0.08:
            count['Ceiling'] += 1
        elif min(walls, default=9) < 0.12:
            count['Wall'] += 1
            if p['floor'] is not None:
                heights.append(p['floor'])
        else:
            count['?'] += 0.2
    best = max(count, key=count.get) if count else '?'
    return best, count, round(float(np.median(heights)), 2) if heights else None


def number(x):
    text = f'{x:.4f}'.rstrip('0').rstrip('.')
    return '0' if text in ('-0', '') else text


def measure(scene, kind, p, up, share, siblings, light, old=None):
    """One row: the original turned upright with its front to the south, and everything about it."""
    renderers = [r for go in dict.fromkeys(p['renderers']) for r in scene.of[go] if scene.visible(r)]
    shapes = [scene.shape(r) for r in renderers]
    shapes = [x for x in shapes if len(x[1])]
    points = np.concatenate([v for v, t in shapes]) - p['at']
    faces, n = [], 0
    for v, t in shapes:
        faces.append(t + n)
        n += len(v)
    faces = np.concatenate(faces)
    parts = [(scene.name(scene.renderers[r]['go']), len(scene.shape(r)[0])) for r in renderers if len(scene.shape(r)[1])]
    name = kind.name
    label = readable(name)
    where = group(label)
    stands, count, hangs = place(kind.copies, p, light)
    if stands == '?' or sum(count.values()) < 1:
        stands, count, hangs = place(siblings, p, light)
    if old is not None:
        final = old
    else:
        stand = between(up, np.array([0, 1, 0.]))
        q = multiply(stand, multiply(inverse(p['base']), p['turn']))  # of the object itself, before it is turned around
        flat = turned(multiply(q, inverse(p['turn'])), points)
        axes = []
        for k in range(3):
            a = turned(stand, np.eye(3)[k])
            if abs(a[1]) < 0.3:
                axes.append(float(np.arctan2(a[2], a[0]) % (np.pi / 2)))
        square = tight(flat, [-a for a in axes])
        final = multiply(yaw(-np.degrees(square)), q)
    now = turned(multiply(final, inverse(p['turn'])), points)
    stand = multiply(final, multiply(inverse(p['turn']), p['base']))
    size = np.ptp(now, 0)
    thin = None if min(size[0], size[2]) > 0.35 * max(size[0], size[2]) or size[1] < 0.06 else 0 if size[2] < size[0] else 1
    walls, heard = front_votes(siblings, stand, up if old is None else turned(inverse(stand), [0, 1, 0]), thin if stands == 'Wall' else None)
    shape = shape_votes(now, parts, label, where)
    votes = walls + shape
    long_side = np.array([1.0, 0, 1.0, 0]) if size[0] >= size[2] else np.array([0, 1.0, 0, 1.0])
    if thin is not None:
        votes = votes + long_side * 0.25
    first = int((votes + long_side * 0.02 + np.array([0.004, 0, 0.002, 0])).argmax())
    ranked = np.sort(votes)[::-1]
    sure = float((ranked[0] - ranked[1]) / max(ranked[0], 0.3))
    front = [180, 90, 0, 270][first]
    if old is None:
        final = multiply(yaw(180 - front), final)
        now = turned(multiply(final, inverse(p['turn'])), points)
        front = 180
    lo, hi = now.min(0), now.max(0)
    size = hi - lo
    middle = np.array([(lo[0] + hi[0]) / 2, lo[1], (lo[2] + hi[2]) / 2])
    if stands == '?':
        stands = 'Floor'
    big = max(size) > 0.75 or size[0] * size[2] > 0.3
    if stands == 'Floor' and not big and where in SMALL and size[1] < 0.6:
        stands = 'Top'
    if stands == 'Top' and (size[1] > 1.1 or size[0] * size[2] > 0.6 or max(size) > 1.5):
        stands = 'Floor'
    mirrored = np.linalg.det(scene.world(p['go'])[:3, :3]) < 0
    boards = [] if where in NO_SHELVES or size[1] < 0.07 or stands in ('Ceiling',) else shelves(now - middle, faces, mirrored, bool(SOFT.search(label)))
    return dict(final=final, size=size, middle=middle, front=front, stands=stands, hangs=hangs if stands == 'Wall' and hangs is not None else 0, name=label, group=where, shelves=boards,
                sure=sure, votes=votes.round(2).tolist(), heard=heard, share=share, count=dict(count), points=now - middle, faces=faces, renderers=renderers, mirrored=mirrored)


def write(rows):
    with open(CATALOG, 'w', encoding='utf8', newline='\n') as f:
        f.write('\t'.join(COLUMNS) + '\n')
        for r in rows:
            f.write('\t'.join(str(r[c]) for c in COLUMNS) + '\n')
    shutil.copy(CATALOG, f'{SHARE}/catalog.tsv')


def table(path):
    if not os.path.exists(path):
        return []
    with open(path, encoding='utf8') as f:
        return [line.rstrip('\n').split('\t') for line in f if line.strip() and not line.startswith('#')]


def main():
    looks = pickle.load(open(f'{CACHE}/looks.pkl', 'rb'))
    pieces = load()
    light = {p['key'] for p in pieces if p['size'][1] < 0.06}  # rugs and mats: what stands on them stands on the floor
    kinds = kinds_of(pieces, looks)
    models = defaultdict(list)
    for p in pieces:
        models[(p['mesh'], p['signs'])].append(p)
    fixes = defaultdict(dict)
    for file in sorted(glob.glob(HERE + '/fixes*.tsv')):
        for one, column, value in table(file):
            fixes[one][column] = value
    ids = dict(table(HERE + '/ids.tsv'))
    old = {r['id']: r for r in csv.DictReader(open(HERE + '/old.tsv', encoding='utf8'), delimiter='\t')}
    taken = set(old) | set(ids.values())
    jobs = defaultdict(list)
    for kind in kinds:
        first = kind.copies[0]
        siblings = models[(first['mesh'], Counter(p['signs'] for p in kind.copies).most_common(1)[0][0])]
        own_up, own_share = usual_up([p for p in kind.copies if p['signs'] == siblings[0]['signs']])
        up, share = usual_up(siblings) if len(kind.copies) < 3 or own_share < 0.5 else (own_up, own_share)
        chosen = original(kind, up)
        if chosen['signs'] != siblings[0]['signs']:
            siblings = models[(first['mesh'], chosen['signs'])]
            up, share = usual_up(siblings)
        jobs[chosen['level']].append((kind, chosen, up, share, siblings))
    made = []
    for level in LEVELS:
        scene = Scene(level)
        for kind, chosen, up, share, siblings in jobs[level]:
            row = measure(scene, kind, chosen, up, share, siblings, light)
            row.update(kind=kind, chosen=chosen, old=None)
            made.append(row)
        if level == 62:
            made = old_ones(scene, old, pieces, models, light) + [r for r in made if not is_old(r, scene, old)]
        print(LEVELS[level], len(made), flush=True)
    order = {g: n for n, g in enumerate(GROUPS)}
    rows, shown, names = [], {}, Counter()
    for r in made:
        if not r['old']:
            code = r['kind'].code
            if code not in ids:
                slug = re.sub(r'[^a-z0-9]+', '-', r['name'].lower()).strip('-')[:34].strip('-')
                new, n = slug, 1
                while new in taken:
                    n += 1
                    new = f'{slug}-{n}'
                ids[code] = new
                taken.add(new)
            r['id'] = ids[code]
        fix = fixes.get(r['id'], {})
        if fix.get('junk'):
            continue
        p = r['chosen']
        name, where = fix.get('name', r['name']), fix.get('group', r['group'])
        moves = (fix.get('tilt', '') + ' y ' + fix.get('turn', '0')).split()  # pairs of an axis and degrees: first on its feet, then its front to the south
        q = np.array([0, 0, 0, 1.0])
        for axis, by in zip(moves[::2], moves[1::2]):
            half = np.radians(float(by)) / 2
            q = multiply(np.r_[np.sin(half) * np.eye(3)['xyz'.index(axis)], np.cos(half)], q)
        if angle_of(q) > 0.01 and not r['old']:
            r['final'] = multiply(q, r['final'])
            r['points'] = turned(q, r['points'])
            a, b = r['points'].min(0), r['points'].max(0)
            shift = np.array([(a[0] + b[0]) / 2, a[1], (a[2] + b[2]) / 2])
            r['middle'] = turned(q, r['middle']) + shift
            r['points'] = r['points'] - shift
            r['size'] = b - a
        if not r['old'] and (r['shelves'] or 'tilt' in fix or name != r['name'] or where != r['group']):
            no = where in NO_SHELVES or r['size'][1] < 0.07 or fix.get('stands', r['stands']) == 'Ceiling'
            r['shelves'] = [] if no else shelves(r['points'], r['faces'], r['mirrored'], bool(SOFT.search(name)))
        f = r['final'] / np.linalg.norm(r['final'])
        row = dict(id=r['id'], name=r['name'], group=r['group'], pack='' if p['level'] == 62 else LEVELS[p['level']], path=r['old']['path'] if r['old'] else p['path'],
                   px=number(p['at'][0]), py=number(p['at'][1]), pz=number(p['at'][2]), rx=f'{f[0]:.6f}', ry=f'{f[1]:.6f}', rz=f'{f[2]:.6f}', rw=f'{f[3]:.6f}',
                   w=number(r['size'][0]), h=number(r['size'][1]), d=number(r['size'][2]), midx=number(r['middle'][0]), bottom=number(r['middle'][1]), midz=number(r['middle'][2]),
                   front=int(r['front']), stands=r['stands'], hangs=number(r['hangs']), views=p['views'], flags=('c' if p['solid'] else '') + ('p' if p['prop'] else ''),
                   shelves=';'.join(':'.join(f'{x:.2f}' for x in s) for s in r['shelves']))
        if r['old']:
            row['name'] = r['old']['name']
        row.update({k: v for k, v in fix.items() if k in COLUMNS})
        names[row['name'].lower()] += 1
        if not r['old'] and 'name' not in fix:
            if names[row['name'].lower()] > 1:
                row['name'] = f"{row['name']} {names[row['name'].lower()]}"
        row['name'] = row['name'][:40]
        r['row'] = row
        rows.append(row)
        shown[row['id']] = dict(level=p['level'], scene=LEVELS[p['level']], go=p['go'], renderers=sorted({scene_go for scene_go in p['renderers']}), upright=[float(x) for x in f],
                                w=float(r['size'][0]), h=float(r['size'][1]), d=float(r['size'][2]), midx=float(r['middle'][0]), bottom=float(r['middle'][1]), midz=float(r['middle'][2]))
    kept = [r for r in made if 'row' in r]
    kept.sort(key=lambda r: (order[r['row']['group']], not r['old'], r['row']['name'].lower(), r['row']['id']))
    rows = [r['row'] for r in kept]
    write(rows)
    json.dump(shown, open(f'{SHARE}/pieces.json.new', 'w'))
    os.replace(f'{SHARE}/pieces.json.new', f'{SHARE}/pieces.json')
    with open(HERE + '/ids.tsv', 'w', encoding='utf8', newline='\n') as f:
        f.write('# the models and materials of a kind (as a code) and its id: ids never change once given\n')
        f.writelines(f'{code}\t{one}\n' for code, one in sorted(ids.items(), key=lambda x: x[1]))
    pickle.dump([{k: v for k, v in r.items() if k not in ('kind',)} | dict(names=sorted({p['name'] for p in r['kind'].copies})[:6] if r.get('kind') else [], copies=len(r['kind'].copies) if r.get('kind') else 1)
                 for r in kept], open(f'{CACHE}/made.pkl', 'wb'))
    with open(f'{SHARE}/doubtful.txt', 'w', encoding='utf8', newline='\n') as f:
        f.write('id\tname\tgroup\tfront sure (0-1)\tvotes south east north west\tcopies agreeing on up\tcopies with a wall\thow the copies stand\n')
        for r in kept:
            if not r['old'] and (r['sure'] < 0.3 or r['share'] < 0.6):
                f.write('\t'.join(map(str, [r['id'], r['row']['name'], r['row']['group'], round(r['sure'], 2), r['votes'], round(r['share'], 2), r['heard'], r['count']])) + '\n')
    print(len(rows), 'assets', dict(Counter(r['group'] for r in rows)))
    print(dict(Counter(r['pack'] or 'Test_Level' for r in rows)))


def find(scene, path):
    names = path.split('/')
    for go in scene.place:
        if scene.name(go) == names[-1] and scene.path(go).endswith('ZONE_Interior/' + path):
            return go
    raise KeyError(path)


def is_old(r, scene, old):
    if not hasattr(is_old, 'gos'):
        is_old.gos = {find(scene, o['path']) for o in old.values()}
    return any(p['level'] == 62 and p['go'] in is_old.gos for p in r['kind'].copies)


def old_ones(scene, old, pieces, models, light):
    """The 82 of the first versions: angle 0 stays as it was, their numbers are measured again."""
    from index_pieces import Pieces
    finder, rows = Pieces(scene), []
    here = {p['go']: p for p in pieces if p['level'] == 62}
    for one, o in old.items():
        go = find(scene, o['path'])
        house = go
        while scene.name(scene.up[house]) != 'ZONE_Interior':
            house = scene.up[house]
        # One of the houses stands slightly askew, also forward and sideways: Cloner.Straight in the mod does the same.
        lean = scene.turn(house)
        if angle_of(lean) >= 3:
            lean = np.array([0, 0, 0, 1.0])
        p = dict(here.get(go) or {})
        rs = finder.renderers(go) or [r for b in scene.below(go) for r in scene.of.get(b, []) if scene.visible(r)]  # a holder of two shoes
        big = max(rs, key=lambda r: (len(scene.meshes[scene.renderers[r]['mesh']]['v']), str(scene.renderers[r]['mesh'])))
        q = scene.turn(go)
        base = scene.turn(scene.renderers[big]['go'])
        signs = next((p2['signs'] for p2 in pieces if p2['mesh'] == scene.renderers[big]['mesh']), (1., 1., 1.))
        p.update(level=62, go=go, name=scene.name(go), path=scene.path(go), at=scene.world(go)[:3, 3], turn=q, base=base, renderers=[scene.renderers[r]['go'] for r in rs],
                 views=sum(x == 'PhotonView' for b in scene.below(go) for x in scene.parts(b)), prop='Prop' in scene.parts(go), scale=np.ones(3), signs=signs,
                 solid=any(not scene.colliders[c]['trigger'] and scene.colliders[c]['on'] for b in scene.below(go) for c in scene.solid.get(b, [])))
        siblings = models.get((scene.renderers[big]['mesh'], signs), [])
        kind = Kind([dict(p, key=p.get('key', ()))])
        kind.copies = siblings
        row = measure(scene, kind, p, None, 1, siblings, light, old=multiply(inverse(lean), q))
        row.update(kind=kind, chosen=p, old=o, id=one)
        rows.append(row)
    return rows


if __name__ == '__main__':
    main()
