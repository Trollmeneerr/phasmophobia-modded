"""A read scene with world places and shapes. Used by the other index scripts."""
import os
import pickle
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_paths import CACHE
from index_read import matrix


class Scene:
    def __init__(self, level):
        d = pickle.load(open(os.path.join(CACHE, f'scene_{level}.pkl'), 'rb'))
        self.level = level
        self.objects, self.places, self.renderers, self.colliders = d['objects'], d['places'], d['renderers'], d['colliders']
        self.meshes, self.kinds, self.materials, self.groups = d['meshes'], d['kinds'], d['materials'], d['groups']
        self.place = {t['go']: n for n, t in self.places.items()}
        self.up = {g: self.places[self.places[t]['up']]['go'] if self.places[t]['up'] else None for g, t in self.place.items()}
        self.down = {g: [self.places[c]['go'] for c in self.places[t]['down']] for g, t in self.place.items()}
        self.roots = [g for g, u in self.up.items() if u is None]
        self._world, self._shape, self._on = {}, {}, {}
        self.of = {}  # object -> its renderers
        for n, r in self.renderers.items():
            self.of.setdefault(r['go'], []).append(n)
        self.solid = {}  # object -> its colliders
        for n, c in self.colliders.items():
            self.solid.setdefault(c['go'], []).append(n)
        first = {r for g in self.groups for r in (g['lods'][0] if g['lods'] else [])}
        self.far = {r for g in self.groups for lod in g['lods'][1:] for r in lod} - first

    def name(self, go):
        return self.objects[go]['name']

    def path(self, go):
        names = []
        while go is not None:
            names.append(self.name(go))
            go = self.up[go]
        return '/'.join(reversed(names))

    def parts(self, go):
        return [self.kinds.get(p, '?') for p in self.objects[go]['parts']]

    def active(self, go):
        """In the scene itself and everything above it."""
        if go not in self._on:
            self._on[go] = bool(self.objects[go]['on']) and (self.up[go] is None or self.active(self.up[go]))
        return self._on[go]

    def world(self, go):
        if go not in self._world:
            t = self.places[self.place[go]]
            m = matrix(t['p'], t['r'], t['s'])
            self._world[go] = m if self.up[go] is None else self.world(self.up[go]) @ m
        return self._world[go]

    def turn(self, go):
        """World rotation as the game gives it (transform.rotation): the local ones multiplied, scale left out."""
        t = self.places[self.place[go]]
        q = np.array(t['r'])
        up = self.up[go]
        return q if up is None else multiply(self.turn(up), q)

    def below(self, go):
        """The object and everything under it."""
        yield go
        for c in self.down[go]:
            yield from self.below(c)

    def visible(self, n):
        """Has something to show, and is the nearest LOD."""
        r = self.renderers[n]
        mesh = self.meshes.get(r['mesh'])
        return r['on'] and n not in self.far and r['shadow'] != 3 and mesh is not None and len(mesh['v']) > 0 and any(r['materials'])

    def shape(self, n):
        """World vertices and triangles of a renderer."""
        if n not in self._shape:
            r = self.renderers[n]
            mesh = self.meshes[r['mesh']]
            v = mesh['v'].astype(float)
            first, count = r['batch']
            parts = mesh['parts'][first:first + count] if count else mesh['parts']
            parts = [p for i, p in enumerate(parts) if i >= len(r['materials']) or r['materials'][i]] or parts
            t = np.concatenate(parts) if parts else np.zeros((0, 3), int)
            if count:
                m = self.world(self.places[r['root']]['go']) if r['root'] else np.eye(4)
                v = v @ m[:3, :3].T + m[:3, 3]
            elif 'bind' in mesh and 'weights' in mesh and r.get('bones') and mesh['weights'] is not None:
                bones = np.array([self.world(self.places[b]['go']) @ bind if b in self.places else np.zeros((4, 4))
                                  for b, bind in zip(r['bones'], mesh['bind'])])
                mixed = np.einsum('vb,vbij->vij', mesh['weights'], bones[np.clip(mesh['bones'].astype(int), 0, len(bones) - 1)])
                v = np.einsum('vij,vj->vi', mixed, np.c_[v, np.ones(len(v))])[:, :3]
            else:
                m = self.world(r['go'])
                v = v @ m[:3, :3].T + m[:3, 3]
            used, t = np.unique(t, return_inverse=True)
            self._shape[n] = v[used], t.reshape(-1, 3)
        return self._shape[n]


def multiply(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return np.array([aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
                     aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz])


def turned(q, v):
    return np.asarray(v) @ matrix((0, 0, 0), q, (1, 1, 1))[:3, :3].T


def yaw(degrees):
    a = np.radians(degrees) / 2
    return np.array([0, np.sin(a), 0, np.cos(a)])
