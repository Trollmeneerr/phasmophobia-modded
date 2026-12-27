"""Measures the pieces of pieces.txt in the game's scenes and writes Data/outside.tsv (same columns as catalog.tsv, see Tools/BRIEF.md).
Also keeps their models in the pictures cache, for look.py. Run: python -X utf8 -I gen.py [level ...]"""
import os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE + '/../catalog')
WORK = os.environ.get('MAPMAKER_WORK', 'C:/windows/TEMP/claude/s/556518386914/scratchpad'); os.environ.setdefault('MAPMAKER_CACHE', WORK + '/share/cache/pictures')
from concurrent.futures import ProcessPoolExecutor
import numpy as np
import render_models as models
PACK = {4: 'Tanglewood_Street_House', 6: 'Edgefield_Street_House', 9: 'Bleasdale_Farmhouse', 10: 'Grafton_Farmhouse', 12: 'Willow_Street_House', 13: 'Maple_Lodge_Campsite', 14: 'Camp_Woodwind', 7: 'Ridgeview_Road_House', 15: 'Point_Hope', 45: 'Nells_Diner'}
OUT = HERE + '/../../Data/outside.tsv'
HEAD = 'id name group pack path px py pz rx ry rz rw w h d midx bottom midz front stands hangs views flags shelves'.split()


def rows():
    for line in open(HERE + '/pieces.txt', encoding='utf-8'):
        if line.strip() and not line.startswith('#'):
            id, name, level, what, foot, turn = (c.strip() for c in line.split('|'))
            yield id, name, int(level), what, foot, float(turn)


def quaternion(m):
    w = np.sqrt(max(0, 1 + m[0, 0] + m[1, 1] + m[2, 2])) / 2
    if w > 1e-3: return [(m[2, 1] - m[1, 2]) / 4 / w, (m[0, 2] - m[2, 0]) / 4 / w, (m[1, 0] - m[0, 1]) / 4 / w, w]
    v = np.linalg.eigh(m + m.T)[1][:, -1]
    return [*v, 0]


def path(s, go):
    names, t = [], s.transform[go]
    while t:
        names.append(s.go[s.transforms[t]['m_GameObject']['m_PathID']]['m_Name']); t = s.transforms[t]['m_Father']['m_PathID']
    return '/'.join(reversed(names))


def on(s, go):
    t = s.transform[go]
    while t:
        if not s.go[s.transforms[t]['m_GameObject']['m_PathID']]['m_IsActive']: return False
        t = s.transforms[t]['m_Father']['m_PathID']
    return True


def level(number, wanted):
    s, made = models.Scene(number), []
    outside = re.compile('exterior|ZONE_Truck|AREA_Truck|_Nature|AREA_Front', re.I)
    for id, name, _, what, foot, turn in wanted:
        clean = lambda n: re.sub(r'( \(\d+\)|\.\d+)$', '', n)
        found = [g for g, d in s.go.items() if d['m_Name'] == what and on(s, g)] or [g for g, d in s.go.items() if clean(d['m_Name']) == what and on(s, g)]
        found = [g for g in found if s.visible(g)] or found
        if not found: made.append((id, 'NOT FOUND ' + what)); continue
        go = sorted(found, key=lambda g: (not outside.search(path(s, g)), g))[0]
        t = s.transform[go]; r = models.turn(turn) @ s.turned(t)
        seen = s.visible(go)
        model = s.model(go, seen, r, np.zeros(3))
        if model is None: made.append((id, 'NOTHING TO SEE ' + what)); continue
        lo, hi = model['pos'].min(0), model['pos'].max(0)
        mid = np.array([0, 0, 0.]) if foot == 'pivot' else np.array([(lo[0] + hi[0]) / 2, lo[1], (lo[2] + hi[2]) / 2])
        model['pos'] = (model['pos'] - mid).astype('f4')
        models.save('outside.' + id, model, '')
        batch = any(s.tree(q)['m_StaticBatchInfo']['subMeshCount'] for g in seen for q in s.renderers(g))
        solid = any(s.objects[c['component']['m_PathID']].type.name.endswith('Collider') for g in s_below(s, go) for c in s.go[g]['m_Component'] if c['component']['m_PathID'] in s.objects)
        at, q = s.world(t)[:3, 3], quaternion(r)
        n = lambda v: f'{v:.4f}'.rstrip('0').rstrip('.').replace('-0', '-0') if abs(v) > 5e-5 else '0'
        size = hi - lo
        made.append((id, [id, name, 'Environment', PACK[number], path(s, go), *map(n, at), *(f'{v:.6f}' for v in q), *map(n, size), *map(n, mid), '180', 'Floor', '0', '0', 'c' if solid else '', ''],
                     f'{size.round(1)} low {lo[1]:.2f} tris {len(model["idx"]) // 3} objects {len(seen)} at y {at[1]:.2f} {"STATIC BATCH" if batch else ""} {[p["material"]["name"] for p in model["parts"]][:5]}'))
    return made


def s_below(s, go):
    yield go
    for c in s.children(go): yield from s_below(s, c)


if __name__ == '__main__':
    only = {int(a) for a in sys.argv[1:]}
    todo = {}
    for r in rows(): todo.setdefault(r[2], []).append(r)
    old = {}
    if only and os.path.exists(OUT): old = {l.split('\t')[0]: l.rstrip('\n').split('\t') for l in list(open(OUT, encoding='utf-8'))[1:]}
    with ProcessPoolExecutor(6) as pool:
        for part in [pool.submit(level, k, v) for k, v in todo.items() if not only or k in only]:
            for m in part.result():
                if len(m) == 2: print('!!', *m); continue
                old[m[0]] = m[1]; print(m[0], m[2])
    with open(OUT, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\t'.join(HEAD) + '\n')
        for r in rows():
            if r[0] in old: f.write('\t'.join(old[r[0]]) + '\n')
