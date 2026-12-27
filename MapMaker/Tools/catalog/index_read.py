"""Reads one scene of the game into a pickle: objects, places, meshes, renderers and colliders.

python index_read.py <level number>...      (settings: index_paths.py)
"""
import os
import pickle
import sys
import time

import numpy as np
import UnityPy
from UnityPy.classes import Mesh
from UnityPy.helpers.MeshHelper import MeshHandler

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_paths import CACHE, DATA, SCRIPTS

FORMATS = {0: ('<f4', 1), 1: ('<f2', 1), 2: ('u1', 255), 3: ('i1', 127), 4: ('<u2', 65535), 5: ('<i2', 32767),
           6: ('u1', 1), 7: ('i1', 1), 8: ('<u2', 1), 9: ('<i2', 1), 10: ('<u4', 1), 11: ('<i4', 1)}


def matrix(position, rotation, scale):
    x, y, z, w = rotation
    m = np.eye(4)
    m[:3, :3] = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                          [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                          [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]]) * np.array(scale)
    m[:3, 3] = position
    return m


class Files:
    """The game's files, each opened once. An object is found by the file's name and its number in it."""

    def __init__(self):
        self.open, self.names, self.streams = {}, {}, {}
        self.scripts = pickle.load(open(SCRIPTS, 'rb'))

    def file(self, name):
        if name not in self.open:
            path = os.path.join(DATA, name)
            if not os.path.isfile(path):
                self.open[name] = None
            else:
                env = UnityPy.Environment()
                env.load_file(path)
                self.open[name] = [f for f in env.files.values() if hasattr(f, 'objects')][0]
        return self.open[name]

    def key(self, name, pointer):
        """(file, number) of what a pointer in the file "name" points at; None for nothing."""
        if not pointer['m_PathID']:
            return None
        if pointer['m_FileID']:
            name = os.path.basename(self.file(name).externals[pointer['m_FileID'] - 1].path)
        return name, pointer['m_PathID']

    def object(self, key):
        file = self.file(key[0])
        return file.objects.get(key[1]) if file else None

    def name(self, key):
        if key not in self.names:
            found = self.object(key)
            self.names[key] = found.peek_name() if found else 'builtin'
        return self.names[key]

    def stream(self, name, offset, size):
        name = os.path.basename(name)
        if name not in self.streams:
            self.streams[name] = open(os.path.join(DATA, name), 'rb')
        self.streams[name].seek(offset)
        return self.streams[name].read(size)

    def mesh(self, key):
        """dict: name, v (vertices), parts (triangles per submesh), and for skinned ones bones/weights/bind."""
        found = self.object(key)
        if not found:
            return None
        d = found.read_typetree()
        data = d['m_VertexData']
        raw = bytes(data['m_DataSize'])
        if d['m_StreamData']['size']:
            raw = self.stream(d['m_StreamData']['path'], d['m_StreamData']['offset'], d['m_StreamData']['size'])
        count = data['m_VertexCount']
        made = dict(name=d['m_Name'], v=np.zeros((0, 3), np.float32), parts=[])
        if count and raw:
            channel = self.channels(data['m_Channels'], count, raw)
            made['v'] = channel(0)[:, :3].astype(np.float32)
            if channel(4) is not None:
                made['uv'] = channel(4)[:, :2].astype(np.float32)
            if len(d['m_BindPose']):
                made['weights'], made['bones'] = channel(12), channel(13)
        elif d['m_CompressedMesh']['m_Vertices']['m_NumItems']:
            handler = MeshHandler(found.read())
            handler.process()
            made['v'] = np.array(handler.m_Vertices, np.float32)
            made['parts'] = [np.array(t, np.int32).reshape(-1, 3) for t in handler.get_triangles()]
            return made
        if len(d['m_BindPose']):
            made['bind'] = np.array([[[b[f'e{r}{c}'] for c in range(4)] for r in range(4)] for b in d['m_BindPose']])
        index = np.frombuffer(bytes(d['m_IndexBuffer']), '<u2' if d['m_IndexFormat'] == 0 else '<u4')
        for part in d['m_SubMeshes']:
            first = part['firstByte'] // index.itemsize
            t = index[first:first + part['indexCount']].astype(np.int32) + part['baseVertex']
            if part['topology'] == 0:
                t = t[:len(t) // 3 * 3].reshape(-1, 3)
            elif part['topology'] == 2:
                q = t[:len(t) // 4 * 4].reshape(-1, 4)
                t = np.concatenate([q[:, [0, 1, 2]], q[:, [0, 2, 3]]])
            else:
                t = np.zeros((0, 3), np.int32)
            made['parts'].append(t)
        return made

    @staticmethod
    def channels(channels, count, raw):
        size = lambda c: (c['dimension'] & 15) * np.dtype(FORMATS[c['format']][0]).itemsize
        starts, offset = {}, 0
        for s in range(1 + max(c['stream'] for c in channels)):
            stride = sum(size(c) for c in channels if c['stream'] == s)
            starts[s] = (offset, stride)
            offset = (offset + count * stride + 15) & ~15

        def read(n):
            c = channels[n] if n < len(channels) else None
            if not c or not c['dimension']:
                return None
            kind, divide = FORMATS[c['format']]
            start, stride = starts[c['stream']]
            values = np.ndarray((count, c['dimension'] & 15), kind, raw, start + c['offset'], (stride, np.dtype(kind).itemsize))
            return values / divide if divide > 1 else values.copy()
        return read


def read_scene(files, level):
    name = f'level{level}'
    file = files.file(name)
    ids = lambda pointer: pointer['m_PathID']
    vec = lambda v: tuple(v[k] for k in ('xyzw' if 'w' in v else 'xyz'))
    objects, places, renderers, filters, colliders, groups, meshes, scripts = {}, {}, {}, {}, {}, [], {}, {}

    def mesh(pointer):
        key = files.key(name, pointer)
        if key and key not in meshes:
            meshes[key] = files.mesh(key)
        return key

    for number, o in file.objects.items():
        kind = o.type.name
        if kind == 'GameObject':
            d = o.read_typetree()
            objects[number] = dict(name=d['m_Name'], on=d['m_IsActive'], layer=d['m_Layer'], tag=d['m_Tag'],
                                   parts=[ids(c['component']) for c in d['m_Component']])
        elif kind in ('Transform', 'RectTransform'):
            d = o.read_typetree()
            places[number] = dict(go=ids(d['m_GameObject']), up=ids(d['m_Father']), down=[ids(c) for c in d['m_Children']],
                                  p=vec(d['m_LocalPosition']), r=vec(d['m_LocalRotation']), s=vec(d['m_LocalScale']))
        elif kind == 'MonoBehaviour':
            head = o.parse_monobehaviour_head()
            scripts[number] = files.scripts.get(head.m_Script.path_id, ('', '', '?'))[2]
        elif kind == 'MeshFilter':
            d = o.read_typetree()
            filters[ids(d['m_GameObject'])] = mesh(d['m_Mesh'])
        elif kind in ('MeshRenderer', 'SkinnedMeshRenderer'):
            d = o.read_typetree()
            r = renderers[number] = dict(go=ids(d['m_GameObject']), on=bool(d['m_Enabled']), shadow=d['m_CastShadows'],
                                         materials=[files.key(name, m) for m in d['m_Materials']],
                                         batch=(d['m_StaticBatchInfo']['firstSubMesh'], d['m_StaticBatchInfo']['subMeshCount']),
                                         root=ids(d['m_StaticBatchRoot']))
            if kind == 'SkinnedMeshRenderer':
                r['mesh'] = mesh(d['m_Mesh'])
                r['bones'] = [ids(b) for b in d['m_Bones']]
        elif kind.endswith('Collider') and kind != 'WheelCollider':
            d = o.read_typetree()
            c = colliders[number] = dict(kind=kind, go=ids(d['m_GameObject']), on=bool(d.get('m_Enabled', 1)), trigger=bool(d.get('m_IsTrigger', 0)))
            if kind == 'BoxCollider':
                c.update(center=vec(d['m_Center']), size=vec(d['m_Size']))
            elif kind in ('SphereCollider', 'CapsuleCollider'):
                c.update(center=vec(d['m_Center']), radius=d['m_Radius'], height=d.get('m_Height', 0), axis=d.get('m_Direction', 1))
            elif kind == 'MeshCollider':
                c['mesh'] = mesh(d['m_Mesh'])
        elif kind == 'LODGroup':
            d = o.read_typetree()
            groups.append(dict(go=ids(d['m_GameObject']), lods=[[ids(r['renderer']) for r in lod['renderers']] for lod in d['m_LODs']]))
    for r in renderers.values():
        r.setdefault('mesh', filters.get(r['go']))
    kinds = {n: scripts.get(n, file.objects[n].type.name) for o in objects.values() for n in o['parts'] if n in file.objects}
    materials = {m: files.name(m) for r in renderers.values() for m in r['materials'] if m}
    return dict(level=level, objects=objects, places=places, renderers=renderers, colliders=colliders, groups=groups,
                meshes=meshes, kinds=kinds, materials=materials)


if __name__ == '__main__':
    os.makedirs(CACHE, exist_ok=True)
    files = Files()
    for level in sys.argv[1:]:
        started = time.time()
        scene = read_scene(files, int(level))
        pickle.dump(scene, open(os.path.join(CACHE, f'scene_{level}.pkl'), 'wb'), protocol=4)
        print(level, len(scene['objects']), 'objects', len(scene['renderers']), 'renderers', len(scene['meshes']), 'meshes',
              sum(len(m['v']) for m in scene['meshes'].values() if m), 'vertices', f'{time.time() - started:.0f}s', flush=True)
