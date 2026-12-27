"""How every piece stands in its own scene: how it is turned, what is under it, which side has a wall.

python index_evidence.py <level number>...   -> evidence_<level>.pkl
"""
import os
import pickle
import sys
import time

import numpy as np
from embreex import rtcore_scene
from embreex.mesh_construction import TriangleMesh

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_paths import CACHE
from index_pieces import SKIP, Pieces
from index_scene import Scene, turned

FAR = 1e6


class Soup:
    """Triangles with an owner each; finds what a ray meets first, leaving out one owner."""

    def __init__(self, shapes):
        points, faces, owners, n = [], [], [], 0
        for v, t, owner in shapes:
            points.append(v)
            faces.append(t + n)
            owners.append(np.full(len(t), owner))
            n += len(v)
        self.v, self.t, self.owner = np.concatenate(points).astype(np.float32), np.concatenate(faces).astype(np.int32), np.concatenate(owners)
        a, b, c = (self.v[self.t[:, i]] for i in range(3))
        self.normal = np.cross(b - a, c - a)
        self.normal /= np.maximum(np.linalg.norm(self.normal, axis=1, keepdims=True), 1e-12)
        self.scene = rtcore_scene.EmbreeScene()
        TriangleMesh(self.scene, self.v, self.t)

    def shoot(self, start, way, skip, facing=None):
        """Distance and owner for each ray. With "facing" only surfaces that look back at the ray (or away: both sides count) by that much."""
        start, way = np.asarray(start, np.float32).copy(), np.asarray(way, np.float32)
        gone, distance, owner = np.zeros(len(start)), np.full(len(start), FAR), np.full(len(start), -2)
        left = np.arange(len(start))
        for _ in range(40):
            hit = self.scene.run(start[left], way[left], output=1)
            met = hit['primID'] >= 0
            left, prim, far = left[met], hit['primID'][met], hit['tfar'][met]
            if not len(left):
                break
            ok = self.owner[prim] != skip[left]
            if facing:
                ok &= np.abs((self.normal[prim] * way[left]).sum(1)) > facing
            distance[left[ok]], owner[left[ok]] = gone[left[ok]] + far[ok], self.owner[prim[ok]]
            again = left[~ok]
            step = far[~ok] + 5e-4
            gone[again] += step
            start[again] += way[again] * step[:, None].astype(np.float32)
            left = again
        return distance, owner


def tight(points, axes):
    """How much the footprint has to turn (radians, world yaw) to be square to the axes: the direction the object has itself, unless another box is clearly smaller."""
    xz = points[:, [0, 2]]
    if len(xz) > 400:  # the outline is enough
        a = np.linspace(0, 2 * np.pi, 180, endpoint=False)
        xz = xz[np.unique((xz @ np.array([np.cos(a), np.sin(a)])).argmax(0))]

    def area(angle):
        c, s = np.cos(angle), np.sin(angle)
        x, z = xz[:, 0] * c - xz[:, 1] * s, xz[:, 0] * s + xz[:, 1] * c
        return (np.ptp(x) + 1e-3) * (np.ptp(z) + 1e-3)
    tries = np.radians(np.arange(0, 90, 1.0))
    best = tries[np.argmin([area(a) for a in tries])]
    fine = best + np.radians(np.arange(-1, 1.01, 0.1))
    best = fine[np.argmin([area(a) for a in fine])]
    own = min(axes, key=area) if axes else best
    return own if area(own) <= area(best) * 1.06 else best


def turn_points(points, angle):
    """Turns so that a direction at "angle" becomes straight."""
    c, s = np.cos(angle), np.sin(angle)
    return np.c_[points[:, 0] * c - points[:, 2] * s, points[:, 1], points[:, 0] * s + points[:, 2] * c]


def box_shape(m, center, size):
    corners = np.array([[x, y, z] for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]) * np.array(size) / 2 + np.array(center)
    faces = np.array([[0, 1, 3], [0, 3, 2], [4, 6, 7], [4, 7, 5], [0, 4, 5], [0, 5, 1], [2, 3, 7], [2, 7, 6], [0, 2, 6], [0, 6, 4], [1, 5, 7], [1, 7, 3]])
    return corners @ m[:3, :3].T + m[:3, 3], faces


def study(level):
    s = Scene(level)
    pieces = Pieces(s)
    found, belongs, looks = [], {}, []
    for go in pieces.found:
        rs = pieces.renderers(go)
        shapes = [s.shape(r) for r in rs]
        keep = [i for i, (v, t) in enumerate(shapes) if len(t)]
        rs, shapes = [rs[i] for i in keep], [shapes[i] for i in keep]
        if not rs:
            continue
        n = len(found)
        for r in rs:
            belongs[r] = n
        big = max(rs, key=lambda r: (len(s.meshes[s.renderers[r]['mesh']]['v']), str(s.renderers[r]['mesh'])))
        base = s.renderers[big]['go'] if 'bones' not in s.renderers[big] else go
        m, q = s.world(go)[:3, :3], s.turn(go)
        straight = turned(-q * [1, 1, 1, -1], m.T)  # rows: the object's own axes, seen without its turn: scale on the diagonal
        scale = np.diag(straight)
        base_scale = np.diag(turned(-s.turn(base) * [1, 1, 1, -1], s.world(base)[:3, :3].T))
        hidden = [s.name(s.renderers[r]['go']) for b in s.below(go) for r in s.of.get(b, []) if not s.renderers[r]['on'] and s.active(b) and s.renderers[r]['mesh']]
        found.append(dict(level=level, go=go, name=s.name(go), path=s.path(go), on=s.active(go), at=s.world(go)[:3, 3], turn=q, scale=scale,
                          skew=float(np.abs(straight - np.diag(scale)).max() / max(np.abs(scale).max(), 1e-9)), base=s.turn(base), signs=tuple(np.sign(base_scale)),
                          renderers=[s.renderers[r]['go'] for r in rs], hidden=hidden, scripts=sorted({p for b in s.below(go) for p in s.parts(b)}),
                          views=sum(p == 'PhotonView' for b in s.below(go) for p in s.parts(b)), prop='Prop' in s.parts(go),
                          solid=any(not s.colliders[c]['trigger'] and s.colliders[c]['on'] for b in s.below(go) if s.objects[b]['on'] or b == go for c in s.solid.get(b, [])),
                          mesh=s.renderers[big]['mesh'], key=tuple(sorted((s.renderers[r]['mesh'], tuple(m or ('', 0) for m in s.renderers[r]['materials'])) for r in rs)),
                          parts=[(s.name(s.renderers[r]['go']), len(shape[0])) for r, shape in zip(rs, shapes)]))
        looks.append(shapes)
    active = [i for i, p in enumerate(found) if p['on']]
    walls = [(*s.shape(r), -1) for r in s.renderers if s.visible(r) and r not in belongs and s.active(s.renderers[r]['go'])
             and not SKIP.search(s.path(s.renderers[r]['go']).replace('Meshcombine', '').replace('MeshCombine', '').replace('Cell (', ''))]
    walls = [w for w in walls if len(w[1])]
    boxes = [(*box_shape(s.world(c['go']), c['center'], c['size']), -1) for n, c in s.colliders.items()
             if c['kind'] == 'BoxCollider' and c['on'] and not c['trigger'] and s.active(c['go']) and s.name(c['go']) != 'Player'
             and not any(p in ('Prop', 'Rigidbody') for p in s.parts(c['go']))]
    house = Soup(walls)
    ground = Soup(walls + boxes)
    everything = Soup(walls + [(v, t, i) for i in active for v, t in looks[i]])

    starts, ways, skip, spans = [], [], [], []
    down, up = np.array([0, -1, 0.]), np.array([0, 1, 0.])
    support, above, floor, sides = [], [], [], []
    for i, p in enumerate(found):
        points = np.concatenate([v for v, t in looks[i]])
        p['low'], p['high'] = float(points[:, 1].min()), float(points[:, 1].max())
        axes = []
        for k in range(3):  # what the object itself calls its sides
            a = turned(p['base'], np.eye(3)[k])
            if abs(a[1]) < 0.3:
                axes.append(float(np.arctan2(a[2], a[0]) % (np.pi / 2)))
        angle = tight(points, [-(a) for a in axes])
        flat = turn_points(points, angle)
        lo, hi = flat.min(0), flat.max(0)
        mid, half = (lo + hi) / 2, (hi - lo) / 2
        p['size'] = (hi - lo).tolist()
        back = lambda q: turn_points(np.atleast_2d(q), -angle)
        h = hi[1] - lo[1]
        lift = min(0.35 * h, 0.15) + 0.01
        grid = np.array([[x, z] for x in (-0.8, 0, 0.8) for z in (-0.8, 0, 0.8)])
        lowest = points[points[:, 1] < lo[1] + 0.01 + 0.02 * h]
        lowest = lowest[np.linspace(0, len(lowest) - 1, 6).astype(int)]
        support.append(np.concatenate([back(np.c_[mid[0] + grid[:, 0] * half[0], np.full(9, lo[1] + lift), mid[2] + grid[:, 1] * half[2]]), lowest + [0, lift, 0]]))
        above.append(back(np.c_[mid[0] + grid[:, 0] * half[0], np.full(9, hi[1] - lift), mid[2] + grid[:, 1] * half[2]]))
        out = [np.array(d, float) for d in ((0, 0, -1), (1, 0, 0), (0, 0, 1), (-1, 0, 0))]
        floor.append(back(np.array([mid] + [mid + d * (half + 0.25) for d in out]) * [1, 0, 1] + [0, lo[1] + lift, 0]))
        rays = []
        for d in out:
            across = np.array([d[2], 0, -d[0]])
            for y in (0.25, 0.5, 0.75):
                for k in (-0.6, 0, 0.6):
                    rays.append([mid[0] + across[0] * k * half[0], lo[1] + y * h, mid[2] + across[2] * k * half[2]])
        sides.append((back(np.array(rays)), back(np.repeat(out, 9, 0)), np.repeat([half[2], half[0], half[2], half[0]], 9)))
        # The four sides in the base's own view, so that all pieces with this model can be compared.
        p['sides'] = turned(-p['base'] * [1, 1, 1, -1], back(np.array(out))).tolist()
        p['lift'] = lift
    ids = lambda n: np.repeat(np.arange(len(found)), n)
    d, who = everything.shoot(np.concatenate(support), np.tile(down, (15 * len(found), 1)), ids(15))
    d2, _ = ground.shoot(np.concatenate(support), np.tile(down, (15 * len(found), 1)), ids(15))
    who = np.where(d2 < d - 0.02, -1, who)
    d = np.minimum(d, d2)
    a, _ = house.shoot(np.concatenate(above), np.tile(up, (9 * len(found), 1)), ids(9))
    f, _ = ground.shoot(np.concatenate(floor), np.tile(down, (5 * len(found), 1)), ids(5), 0.7)
    w, _ = house.shoot(np.concatenate([x[0] for x in sides]), np.concatenate([x[1] for x in sides]), ids(36), 0.8)
    w = (w - np.concatenate([x[2] for x in sides])).reshape(-1, 4, 9)
    for i, p in enumerate(found):
        gap = d[i * 15:i * 15 + 15] - p['lift']
        on = gap < 0.05
        p['under'] = [found[k]['key'] if k >= 0 else None for k in who[i * 15:i * 15 + 15][on]]
        p['gap'] = float(gap.min())
        p['ceiling'] = float(a[i * 9:i * 9 + 9].min() - p['lift'])
        fl = f[i * 5:i * 5 + 5] - p['lift']
        fl = fl[fl < 6]
        p['floor'] = float(np.median(fl)) if len(fl) else None
        p['walls'] = [float(np.median(x)) if (x < FAR / 2).sum() >= 5 else None for x in w[i]]
    return found


if __name__ == '__main__':
    for level in sys.argv[1:]:
        started = time.time()
        found = study(int(level))
        pickle.dump(found, open(f'{CACHE}/evidence_{level}.pkl', 'wb'))
        print(level, len(found), 'pieces', f'{time.time() - started:.0f}s', flush=True)
