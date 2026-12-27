"""Takes models (mesh, materials, textures) out of the game's scenes and keeps them small in a cache folder.

A model stands as in the catalogue: at angle 0, in metres, with the middle of its underside at 0,0,0. Unity's axes are kept.
cache/models/<id>.npz: pos, nrm, uv, idx and "parts" (json: first index, count, material)
cache/tex/*.webp: textures, at most 512 pixels, the bottom row first as the game has them
"""
import os, sys, io, json, tempfile, numpy as np
import UnityPy, texture2ddecoder
from UnityPy.classes import PPtr
from PIL import Image

GAME = os.environ.get('PHASMO', 'C:/Program Files (x86)/Steam/steamapps/common/Phasmophobia Modded') + '/Phasmophobia_Data'
HERE = os.path.dirname(os.path.abspath(__file__))
CACHE = os.environ.get('MAPMAKER_CACHE') or (HERE + '/../cache/pictures' if os.path.isdir(HERE + '/../cache/pictures') else tempfile.gettempdir() + '/mapmaker')
VERSION = 3  # one higher when the format of the cache changes
BIGGEST = {'base': 512, 'opaque': 512, 'normal': 256, 'gloss': 256, 'emit': 256, 'mask': 256}
KINDS = {0: ('f4', 1), 1: ('f2', 1), 2: ('u1', 255), 3: ('i1', 127), 4: ('u2', 65535), 5: ('i2', 32767), 6: ('u1', 1), 7: ('i1', 1), 8: ('u2', 1), 9: ('i2', 1), 10: ('u4', 1), 11: ('i4', 1)}
# Things that are only there for the game itself: markers, dirt that shows under UV light, rain on windows.
HIDDEN = ('Placement', 'UV_Light', 'UV Reveal', 'Raindrops', 'Volumetric', 'Ghost Fresnel', 'Intersection', 'TextMeshPro', 'Laser', 'SoundRecorder')


def rotation(q):
    x, y, z, w = np.array(q, float) / np.linalg.norm(q)
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def turn(degrees):
    a = np.radians(degrees)
    return np.array([[np.cos(a), 0, np.sin(a)], [0, 1, 0], [-np.sin(a), 0, np.cos(a)]])


def stream(info):
    """Bytes out of a .resS file, without reading all of its gigabytes."""
    with open(f"{GAME}/{os.path.basename(info['path'])}", 'rb') as f:
        f.seek(info['offset'])
        return f.read(info['size'])


class Scene:
    def __init__(s, level):
        s.env = UnityPy.Environment()
        s.env.path = GAME
        s.env.load_file(f'{GAME}/level{level}')
        s.file = [f for f in s.env.files.values() if hasattr(f, 'objects')][0]
        s.level, s.objects = level, s.file.objects
        s.trees, s.meshes, s.materials, s.worlds, s.shaders = {}, {}, {}, {}, {}
        s.go = {p: o.read_typetree() for p, o in s.objects.items() if o.type.name == 'GameObject'}
        s.transform, s.transforms = {}, {}  # game object -> transform, transform -> its values
        s.later = set()  # renderers that are only for seen from far away
        near = set()
        for p, o in s.objects.items():
            if o.type.name in ('Transform', 'RectTransform'):
                d = s.transforms[p] = o.read_typetree()
                s.transform[d['m_GameObject']['m_PathID']] = p
            elif o.type.name == 'LODGroup':
                for n, lod in enumerate(o.read_typetree()['m_LODs']):
                    (s.later if n else near).update(r['renderer']['m_PathID'] for r in lod['renderers'])
        s.later -= near

    def tree(s, pid):
        if pid not in s.trees: s.trees[pid] = s.objects[pid].read_typetree()
        return s.trees[pid]

    def world(s, transform):
        """Local to world matrix."""
        if not transform: return np.eye(4)
        if transform not in s.worlds:
            d = s.transforms[transform]
            m = np.eye(4)
            m[:3, :3] = rotation([d['m_LocalRotation'][k] for k in 'xyzw']) * [d['m_LocalScale'][k] for k in 'xyz']
            m[:3, 3] = [d['m_LocalPosition'][k] for k in 'xyz']
            s.worlds[transform] = s.world(d['m_Father']['m_PathID']) @ m
        return s.worlds[transform]

    def turned(s, transform):
        """World rotation, without the scale."""
        r = np.eye(3)
        while transform:
            d = s.transforms[transform]
            r = rotation([d['m_LocalRotation'][k] for k in 'xyzw']) @ r
            transform = d['m_Father']['m_PathID']
        return r

    def children(s, go):
        return [s.transforms[c['m_PathID']]['m_GameObject']['m_PathID'] for c in s.transforms[s.transform[go]]['m_Children']]

    def find(s, root, path):
        """The same as Transform.Find: the first child with each name. "root" is the name of an object, wherever it is."""
        go = next(g for g, d in s.go.items() if d['m_Name'] == root)
        for name in path.split('/'):
            go = next(c for c in s.children(go) if s.go[c]['m_Name'] == name)
        return go

    def renderers(s, go):
        return [c['component']['m_PathID'] for c in s.go[go]['m_Component'] if c['component']['m_PathID'] in s.objects and s.objects[c['component']['m_PathID']].type.name in ('MeshRenderer', 'SkinnedMeshRenderer')]

    def visible(s, go, top=True):
        """Game objects under this one with something to see."""
        if not s.go[go]['m_IsActive'] and not top: return []
        found = [go] if any(r not in s.later and s.tree(r)['m_Enabled'] and s.tree(r)['m_CastShadows'] != 3 for r in s.renderers(go)) else []
        for c in s.children(go): found += s.visible(c, False)
        return found

    def ref(s, d, file=None):
        """The object a reference points to, in whichever file."""
        if not d['m_PathID']: return None
        file = file or s.file
        if d['m_FileID'] and 'unity default' in file.externals[d['m_FileID'] - 1].path.lower() or d['m_FileID'] and 'builtin' in file.externals[d['m_FileID'] - 1].path.lower():
            name = os.path.basename(file.externals[d['m_FileID'] - 1].path)
            if name not in s.env.files: s.env.load_file(f'{GAME}/Resources/{name}')
            found = next(f for k, f in s.env.files.items() if k.endswith(name))
            return found.objects.get(d['m_PathID'])
        try: return PPtr(m_FileID=d['m_FileID'], m_PathID=d['m_PathID'], assetsfile=file).deref()
        except Exception: return None

    # ── Meshes ──

    def mesh(s, d):
        o = s.ref(d)
        if o is None: return None
        key = (o.assets_file.name, o.path_id)
        if key not in s.meshes: s.meshes[key] = read_mesh(o.read_typetree(), o)
        return s.meshes[key]

    def pieces(s, go):
        """(positions, normals, uv, indices, material) of every submesh of an object, in the world."""
        for r in s.renderers(go):
            d = s.tree(r)
            if r in s.later or d['m_CastShadows'] == 3: continue
            t = s.transform[go]
            skinned = s.objects[r].type.name == 'SkinnedMeshRenderer'
            if skinned: mesh = s.mesh(d['m_Mesh'])
            else:
                filters = [c['component']['m_PathID'] for c in s.go[go]['m_Component'] if s.objects[c['component']['m_PathID']].type.name == 'MeshFilter']
                mesh = s.mesh(s.tree(filters[0])['m_Mesh']) if filters else None
            if mesh is None or not len(mesh['pos']): continue
            batch, subs = d['m_StaticBatchInfo'], mesh['subs']
            if batch['subMeshCount']:
                subs = subs[batch['firstSubMesh']:batch['firstSubMesh'] + batch['subMeshCount']]
                root = s.ref(d['m_StaticBatchRoot'])
                m = s.world(root.path_id) if root is not None else np.eye(4)
            else: m = s.world(t)
            pos, nrm = mesh['pos'], mesh['nrm']
            if skinned and d['m_Bones'] and mesh['weights'] is not None and len(mesh['bind']) == len(d['m_Bones']):
                bones = np.array([s.world(b['m_PathID']) @ bind if b['m_PathID'] in s.transforms else m for b, bind in zip(d['m_Bones'], mesh['bind'])])
                mix = np.einsum('vb,vbij->vij', mesh['weights'], bones[mesh['bones']])
                pos = np.einsum('vij,vj->vi', mix[:, :3, :3], pos) + mix[:, :3, 3]
                nrm = np.einsum('vij,vj->vi', mix[:, :3, :3], nrm)
                m = np.eye(4)
            mats = d['m_Materials']
            for n, (idx, base) in enumerate(subs):
                if not len(idx) or not mats: continue
                material = s.material(mats[min(n, len(mats) - 1)])
                if material is None: continue
                used, idx = np.unique(idx + base, return_inverse=True)
                if used[-1] >= len(pos): continue
                p = pos[used] @ m[:3, :3].T + m[:3, 3]
                normal = nrm[used] @ np.linalg.inv(m[:3, :3] + np.eye(3) * 1e-9)
                idx = idx.reshape(-1, 3)
                if np.linalg.det(m[:3, :3]) < 0: idx = idx[:, ::-1]
                yield p, normal, mesh['uv'][used], mesh['uv2'][used], idx, material

    # ── Materials ──

    def material(s, d):
        o = s.ref(d)
        if o is None: return dict(name='', color=[.6, .6, .6, 1])
        key = (o.assets_file.name, o.path_id)
        if key not in s.materials: s.materials[key] = s.read_material(o)
        return s.materials[key]

    def read_material(s, o):
        d = o.read_typetree()
        shader = s.ref(d['m_Shader'], o.assets_file)
        name, state, props = '', {}, set()
        if shader is not None:
            k = (shader.assets_file.name, shader.path_id)
            if k not in s.shaders:
                form = shader.read_typetree()['m_ParsedForm']
                s.shaders[k] = form['m_Name'], form['m_SubShaders'][0]['m_Passes'][0]['m_State'] if form['m_SubShaders'] and form['m_SubShaders'][0]['m_Passes'] else {}, {q['m_Name'] for q in form['m_PropInfo']['m_Props']}
            name, state, props = s.shaders[k]
        if any(h in name for h in HIDDEN): return None
        p = d['m_SavedProperties']
        # A material also remembers values of shaders it had before: those don't count.
        floats, colors = ({k: v for k, v in p[kind] if not props or k in props} for kind in ('m_Floats', 'm_Colors'))
        tex = {k: v for k, v in p['m_TexEnvs'] if v['m_Texture']['m_PathID'] and (not props or k in props)}
        def value(v, default):
            return floats.get(v['name'], default) if v['name'].startswith('_') else v['val']
        def pick(names):
            return next((n for n in names if n in tex), None)
        def color(names, default=(1, 1, 1, 1)):
            n = next((n for n in names if n in colors), None)
            return [round(float(colors[n][k]), 4) for k in 'rgba'] if n else list(default)
        m = dict(name=d['m_Name'], shader=name)
        blend = clip = False
        if state:
            src, to = value(state['rtBlend0']['srcBlend'], 1), value(state['rtBlend0']['destBlend'], 0)
            blend = to != 0
            m['cull'] = int(value(state['culling'], 2))
        if 'Lit - Transparency' in name or name.startswith('Universal'):
            blend, clip = floats.get('_Surface', 0) == 1, floats.get('_AlphaClip', 0) == 1
            m['cutoff'] = floats.get('_Alpha_Clip_Threshold' if 'Shader Graphs' in name else '_Cutoff', .5)
        elif 'with Clipping' in name: clip = True; m['cutoff'] = floats.get('_Cutoff', .5)
        elif floats.get('_Alpha_Clipping') or 'Foliage' in name or 'Vegetation' in name: clip = True; m['cutoff'] = floats.get('_Alpha_Clip_Threshold', floats.get('_Cutoff', .4))
        elif name in ('Colour Mask', 'Colour Mask Translucency', 'MK4/Translucency'): clip = True; m['cutoff'] = floats.get('_AlphaClippingThreshold', floats.get('_AlphaClip', .5))
        m['blend'], m['clip'] = bool(blend), bool(clip and not blend)
        base = pick(('_BaseMap', '_Base_Map', '_Albedo', '_Albdeo', '_Basecolor', '_Base_Color', '_BaseColorMap', '_Albedo1', '_Albedo_OpacityA', '_MainTex', '_CandleSprite', '_Texture', '_NumberAtlas'))
        m['color'] = color(('_BaseColor', '_Base_Color_Tint', '_AlbdeoColour', '_Color', '_Colour', '_Liquid_Colour', '_TintColour', '_ShalowColor', '_Color_1'))
        slots = dict(base=base, normal=pick(('_BumpMap', '_Normal_Map', '_Normal', '_NormalMap', '_Normal1')),
                     gloss=pick(('_MetallicGlossMap', '_Metallic_Map', '_MetallicGloss', '_Metallic', '_Metallic1', '_MetallicSmoothness', '_Metalic')),
                     mask=pick(('_ColourMask', '_ColorMask')))
        if floats.get('_EMISSION', floats.get('_Emission', 1)) and max(color(('_EmissionColor', '_EmissionColour'), (0, 0, 0, 0))[:3]) > .01 and 'Mask' not in name:
            slots['emit'] = pick(('_EmissionMap', '_Emission_Map', '_EmissionTex', '_Emission'))
            m['glow'] = color(('_EmissionColor', '_EmissionColour'))
        m['tint'] = color(('_Tint', '_Color01'))
        if slots['mask']: m['masks'] = {k: v for k, v in (('invert', floats.get('_Invertmask', 0)), ('add', floats.get('_AddMultiply', 0)))}
        m['metal'], m['smooth'] = floats.get('_Metallic', 0), floats.get('_Smoothness', .4)
        tiling = colors.get('_Tiling', dict(r=1, g=1))
        m['st'] = [1, 1, 0, 0]
        if base:
            e = tex[base]
            m['st'] = [e['m_Scale']['x'] * tiling['r'], e['m_Scale']['y'] * tiling['g'], e['m_Offset']['x'], e['m_Offset']['y']]
        if floats.get('_Use_World_UVs'): m['world'], m['st'] = .5, [1, 1, 0, 0]  # per metre, as Boxes.cs measured it
        if floats.get('_UV_Set'): m['set'] = int(floats['_UV_Set'])
        m['tex'] = {}
        for slot, prop in slots.items():
            if prop is None: continue
            if slot == 'base' and not (m['blend'] or m['clip']): slot = 'opaque'
            t = s.ref(tex[prop]['m_Texture'], o.assets_file)
            file = keep_texture(t, slot) if t is not None and t.type.name == 'Texture2D' else None
            if file: m['tex'][slot] = file
        return m

    # ── A whole thing ──

    def model(s, root, visible, upright, middle):
        """upright: rotation matrix it stands with at angle 0; middle: from its zero point to the middle of its underside."""
        at = s.world(s.transform[root])[:3, 3]
        r = np.eye(3) if upright is None else upright @ s.turned(s.transform[root]).T
        parts, arrays, first, vertices = [], ([], [], [], []), 0, 0
        found = {}
        for go in visible:
            for p, n, uv, uv2, idx, material in s.pieces(go):
                if material.get('world'): uv = flat_uv(p, n) * material['world']
                elif material.get('set'): uv = uv2
                found.setdefault(id(material), (material, []))[1].append(((p - at) @ r.T - middle, n @ r.T, uv, idx))
        for material, pieces in found.values():
            count = 0
            for p, n, uv, idx in pieces:
                n = n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
                for a, v in zip(arrays, (p.astype('f4'), np.round(np.nan_to_num(n) * 127).astype('i1'), np.nan_to_num(uv).astype('f4'), (idx + vertices).astype('u4').ravel())): a.append(v)
                vertices += len(p)
                count += idx.size
            parts.append(dict(first=first, count=count, material=material))
            first += count
        if not parts: return None
        pos, nrm, uv, idx = (np.concatenate(a) for a in arrays)
        return dict(pos=pos, nrm=nrm, uv=uv, idx=idx, parts=parts)


def flat_uv(p, n):
    """Texture by place, along the axis the surface faces."""
    axis = np.abs(n).argmax(1)
    return np.where((axis == 0)[:, None], p[:, [2, 1]], np.where((axis == 1)[:, None], p[:, [0, 2]], p[:, [0, 1]]))


def read_mesh(d, o):
    v = d['m_VertexData']
    count = v['m_VertexCount']
    data = v['m_DataSize'] if not d['m_StreamData']['path'] else stream(d['m_StreamData'])
    if not count or not len(data): return packed_mesh(o)
    data = np.frombuffer(bytes(data), 'u1')
    strides = {}
    for c in v['m_Channels']:
        if c['dimension'] & 15: strides[c['stream']] = max(strides.get(c['stream'], 0), c['offset'] + (c['dimension'] & 15) * np.dtype(KINDS[c['format']][0]).itemsize)
    starts, at = {}, 0
    for n in sorted(strides):
        strides[n] = strides[n] + 3 & ~3
        starts[n] = at
        at = at + strides[n] * count + 15 & ~15
    def channel(n):
        c = v['m_Channels'][n] if n < len(v['m_Channels']) else None
        if not c or not c['dimension'] & 15: return None
        kind, scale = KINDS[c['format']]
        size = np.dtype(kind).itemsize * (c['dimension'] & 15)
        rows = np.lib.stride_tricks.as_strided(data[starts[c['stream']] + c['offset']:], (count, size), (strides[c['stream']], 1))
        a = np.frombuffer(rows.tobytes(), kind).reshape(count, -1)
        return a if scale == 1 and kind[0] in 'ui' else a.astype('f8') / scale
    index = np.frombuffer(bytes(d['m_IndexBuffer']), 'u4' if d['m_IndexFormat'] else 'u2').astype('i8')
    wide = 4 if d['m_IndexFormat'] else 2
    subs = []
    for sub in d['m_SubMeshes']:
        i = index[sub['firstByte'] // wide:sub['firstByte'] // wide + sub['indexCount']]
        if sub['topology'] == 2: i = i.reshape(-1, 4)[:, [0, 1, 2, 0, 2, 3]].ravel()
        elif sub['topology']: i = i[:0]
        subs.append((i, sub['baseVertex']))
    pos, nrm, uv, uv2 = channel(0)[:, :3], channel(1), channel(4), channel(5)
    if nrm is None: nrm = face_normals(pos, subs)
    if uv is None: uv = np.zeros((count, 2))
    weights, bones = channel(12), channel(13)
    if bones is not None and weights is None: weights = np.ones((count, 1))
    if bones is not None and bones.shape[1] != weights.shape[1]: weights = bones = None
    bind = np.array([[[b[f'e{r}{c}'] for c in range(4)] for r in range(4)] for b in d['m_BindPose']]) if d['m_BindPose'] else []
    return dict(pos=pos, nrm=nrm[:, :3], uv=uv[:, :2], uv2=uv2[:, :2] if uv2 is not None else uv[:, :2], subs=subs, weights=weights if bones is not None else None, bones=bones, bind=bind)


def packed_mesh(o):
    """For the few meshes that Unity itself has squeezed."""
    from UnityPy.helpers.MeshHelper import MeshHandler
    h = MeshHandler(o.read())
    h.process()
    if not h.m_VertexCount: return None
    pos = np.array(h.m_Vertices, float).reshape(h.m_VertexCount, -1)[:, :3]
    subs = [(np.array(t, 'i8').ravel(), 0) for t in h.get_triangles()]
    nrm = np.array(h.m_Normals, float).reshape(h.m_VertexCount, -1)[:, :3] if h.m_Normals else face_normals(pos, subs)
    uv = np.array(h.m_UV0, float).reshape(h.m_VertexCount, -1)[:, :2] if h.m_UV0 else np.zeros((len(pos), 2))
    return dict(pos=pos, nrm=nrm, uv=uv, uv2=uv, subs=subs, weights=None, bones=None, bind=[])


def face_normals(pos, subs):
    n = np.zeros_like(pos, dtype='f8')
    for idx, base in subs:
        t = (idx + base).reshape(-1, 3)
        f = np.cross(pos[t[:, 1]] - pos[t[:, 0]], pos[t[:, 2]] - pos[t[:, 0]])
        for k in range(3): np.add.at(n, t[:, k], f)
    return n


# ── Textures ──

BLOCKS = {10: (8, texture2ddecoder.decode_bc1), 12: (16, texture2ddecoder.decode_bc3), 26: (8, texture2ddecoder.decode_bc4), 27: (16, texture2ddecoder.decode_bc5), 25: (16, texture2ddecoder.decode_bc7)}
PLAIN = {1: (1, 'A'), 3: (3, 'RGB'), 4: (4, 'RGBA'), 5: (4, 'ARGB'), 14: (4, 'BGRA'), 63: (1, 'R'), 62: (2, 'RG')}


def keep_texture(o, slot):
    """Writes it to the cache if it isn't there yet, and gives its file name."""
    name = f"{o.assets_file.name.split('.')[0]}_{o.path_id}_{slot}.webp"
    path = f'{CACHE}/tex/{name}'
    if os.path.exists(path): return name
    d = o.read_typetree()
    w, h, kind = d['m_Width'], d['m_Height'], d['m_TextureFormat']
    if not w or not h: return None
    limit, skip, mips = BIGGEST[slot], 0, max(1, d['m_MipCount'])
    info = d['m_StreamData']
    if kind in BLOCKS or kind in PLAIN:
        # Straight to the mip level that is needed.
        size = lambda w, h: max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * BLOCKS[kind][0] if kind in BLOCKS else w * h * PLAIN[kind][0]
        while max(w, h) > limit and mips > 1:
            skip += size(w, h); w = max(1, w // 2); h = max(1, h // 2); mips -= 1
        data = stream(dict(path=info['path'], offset=info['offset'] + skip, size=size(w, h))) if info['path'] else bytes(d['image data'])[skip:skip + size(w, h)]
        if kind in BLOCKS: a = np.frombuffer(BLOCKS[kind][1](data, w, h), 'u1').reshape(h, w, 4)[:, :, [2, 1, 0, 3]]
        else:
            raw, a = np.frombuffer(data, 'u1').reshape(h, w, -1), np.full((h, w, 4), 255, 'u1')
            for n, c in enumerate(PLAIN[kind][1]): a[:, :, 'RGBA'.index(c)] = raw[:, :, n]
            if kind == 1: a[:, :, :3] = 255
    else:
        try: a = np.array(o.read().image.convert('RGBA'))[::-1]
        except Exception as e:
            print('texture', d['m_Name'], kind, repr(e)[:80]); return None
    if slot == 'gloss': a = np.dstack([a[:, :, 0], a[:, :, 3], a[:, :, 1]])
    elif slot == 'normal': a = np.dstack([(a[:, :, 0].astype('u2') * a[:, :, 3] // 255).astype('u1'), a[:, :, 1], a[:, :, 2]])
    elif slot not in ('base', 'mask'): a = a[:, :, :3]
    image = Image.fromarray(np.ascontiguousarray(a))
    if max(image.size) > limit: image = image.resize([max(1, x * limit // max(image.size)) for x in image.size], Image.BOX)
    os.makedirs(f'{CACHE}/tex', exist_ok=True)
    part = f'{path}.{os.getpid()}'
    image.save(part, 'WEBP', quality=88, method=2, exact=True)
    os.replace(part, path)
    return name


# ── The cache ──

def model_file(id): return f'{CACHE}/models/{id}.npz'


def save(id, model, stamp):
    os.makedirs(f'{CACHE}/models', exist_ok=True)
    text = json.dumps(dict(stamp=stamp, parts=model['parts'] if model else []))
    part = f'{model_file(id)}.{os.getpid()}.npz'
    np.savez(part, info=np.frombuffer(text.encode(), 'u1'), **{k: model[k] for k in ('pos', 'nrm', 'uv', 'idx')} if model else {})
    os.replace(part, model_file(id))


def load(id, only_stamp=False):
    """None when it isn't in the cache or has nothing to see."""
    if not os.path.exists(model_file(id)): return None
    with np.load(model_file(id)) as z:
        info = json.loads(z['info'].tobytes())
        if only_stamp: return info['stamp']
        if not info['parts']: return None
        return dict(parts=info['parts'], **{k: z[k] for k in ('pos', 'nrm', 'uv', 'idx')})
