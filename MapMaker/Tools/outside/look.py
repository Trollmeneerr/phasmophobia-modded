"""Draws a house with its surroundings with the game's own models, to judge it by eye. In daylight; the game's nights are dark.

First: MAPMAKER_DUMP="<folder>>Small house|street|siding-white|gable shingles" dotnet test --filter OutsideTests.Dump   (more with ; between)
Then:  python -X utf8 -I look.py <that .json> [more] <folder>      two pictures of each: from above and as a player sees it
gen.py puts the models in the cache first. The ground shows for each square only the texture there is most of.
"""
import io, json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE + '/../catalog')
WORK = os.environ.get('MAPMAKER_WORK', 'C:/windows/TEMP/claude/s/556518386914/scratchpad'); os.environ.setdefault('MAPMAKER_CACHE', WORK + '/share/cache/pictures')
import numpy as np
from PIL import Image
import render, render_models as models

LAND = dict(lawn='Tanglewood Grass_BC', street='TanlewoodConcreteArea_BC', woods='Base Colour - EDGTerrain_EDG_BC', asphalt='BaseColour-RoadEDG_2_BC', dry='GrassSandWIL_BC', hillroad='ShingleSlateWIL_BC', field='Base Colour - EDGTerrain_EDG_BC', sand='DinerTerrainSandy_BaseColor_TA', highway='Diner_Road_And_Car_Park_BC')


def flat(texture, st=(1, 1, 0, 0)): return dict(name=texture, tex=dict(opaque=texture), st=st, color=[1, 1, 1, 1], blend=False, clip=False, smooth=.1, cull=2)


class Pictures:
    """The looks as small textures; those of the ground are cut out of the picture tex/<name>.png with four beside each other."""
    def __init__(s):
        s.data, s.at = open(HERE + '/../../Data/pictures.bin', 'rb').read(), {}
        at = 8
        for _ in range(struct.unpack_from('<i', s.data, 4)[0]):
            n = s.data[at]; s.at[s.data[at + 1:at + 1 + n].decode()] = struct.unpack_from('<ii', s.data, at + 1 + n); at += 9 + n

    def material(s, key, layer=0):
        name = 'out_' + key.replace(':', '_') + f'_{layer}.webp'
        path = f'{models.CACHE}/tex/{name}'
        if not os.path.exists(path):
            if key.startswith('land.'):
                sheet = Image.open(f'{WORK}/outwork/tex/{LAND[key[5:]]}.png').convert('RGB'); w = sheet.width // 4
                image = sheet.crop((layer * w, 0, layer * w + w, sheet.height)).resize((512, 512))
            else:
                start, size = s.at[key]; image = Image.open(io.BytesIO(s.data[start:start + size])).convert('RGB')
            image.transpose(Image.FLIP_TOP_BOTTOM).save(path, quality=90)
        return flat(name)


class Scene:
    def __init__(s): s.pos, s.nrm, s.uv, s.idx, s.count, s.parts = [], [], [], {}, 0, {}

    def add(s, pos, nrm, uv, faces, material):
        key = json.dumps(material, sort_keys=True); s.parts[key] = material
        s.idx.setdefault(key, []).append(np.asarray(faces, 'u4').ravel() + s.count)
        s.pos.append(np.asarray(pos, 'f4')); s.nrm.append(np.asarray(nrm, 'f4')); s.uv.append(np.asarray(uv, 'f4')); s.count += len(pos)

    def model(s):
        idx, parts, at = [], [], 0
        for key, m in s.parts.items():
            i = np.concatenate(s.idx[key]); idx.append(i); parts.append(dict(first=at, count=len(i), material=m)); at += len(i)
        return dict(pos=np.concatenate(s.pos), nrm=(np.concatenate(s.nrm) * 127).astype('i1'), uv=np.concatenate(s.uv), idx=np.concatenate(idx), parts=parts)


def box(s, b, material, scale):
    b = np.array(b, float); lo, hi = b[:3], b[3:]
    for axis in range(3):
        u, v = [(2, 1), (0, 2), (0, 1)][axis]
        for side in (0, 1):
            p = np.zeros((4, 3)); p[:, axis] = (lo, hi)[side][axis]
            p[:, u] = [lo[u], lo[u], hi[u], hi[u]]; p[:, v] = [lo[v], hi[v], hi[v], lo[v]]
            n = np.zeros(3); n[axis] = side * 2 - 1
            f = [0, 1, 2, 0, 2, 3] if np.cross(p[1] - p[0], p[2] - p[0]) @ n > 0 else [0, 2, 1, 0, 3, 2]
            s.add(p, [n] * 4, p[:, [u, v]] * scale, f, material)


def build(d, pictures):
    s, cache, missing = Scene(), {}, set()
    for q in d['ground']:
        x, z, a, b, c, e, road, *w = q
        layer = int(np.argmax([max(0, 1 - sum(w)), *w]))
        p = np.array([[x, a, z], [x, b, z + 2], [x + 2, c, z + 2], [x + 2, e, z]]) - [0, .02, 0]
        n = np.cross(p[1] - p[0], p[2] - p[0]); n /= np.linalg.norm(n)
        s.add(p, [n] * 4, p[:, [0, 2]] * .25, [0, 1, 2, 0, 2, 3], pictures.material('land.' + (d['road'] if road else d['land']), layer))
    for b in d['blocks']: box(s, b['box'], pictures.material(b['look']), .25 if b['look'].startswith('land') else .4)
    if 'truck' in d: box(s, d['truck'], pictures.material('look:wall.offwhite'), .4)
    for what in 'tiles', 'trim':
        if d[what] is None: continue
        v = np.array(d[what]).reshape(-1, 8)
        s.add(v[:, :3], v[:, 5:], v[:, 3:5] * .4, np.arange(len(v)), pictures.material(d[what + 'Look']))
    for m in d.get('more', []):
        v = np.array(m['of']).reshape(-1, 8); s.add(v[:, :3], v[:, 5:], v[:, 3:5] * .4, np.arange(len(v)), pictures.material(m['look']))
    for id, x, y, z, angle, size in d['pieces']:
        if id not in cache: cache[id] = models.load('outside.' + id)
        if cache[id] is None: missing.add(id); continue
        m, r = cache[id], models.turn(angle)
        i = len(s.pos)
        base = s.count
        s.pos.append((m['pos'] * size @ r.T + [x, y, z]).astype('f4')); s.uv.append(m['uv'].astype('f4'))
        s.nrm.append(((m['nrm'] / 127. if m['nrm'].dtype.kind == 'i' else m['nrm']) @ r.T).astype('f4')); s.count += len(m['pos'])
        for p in m['parts']:
            key = json.dumps(p['material'], sort_keys=True); s.parts[key] = p['material']
            s.idx.setdefault(key, []).append(m['idx'][p['first']:p['first'] + p['count']].astype('u4') + base)
    if missing: print('not in the cache, so left out:', *sorted(missing))
    return s.model()


def camera(eye, to, wide, aspect):
    eye, f = np.array(eye, float), 1 / np.tan(np.radians(wide) / 2)
    ahead = np.array(to, float) - eye
    rows = np.array(render.axes(ahead / np.linalg.norm(ahead)))
    near, far = .1, 600
    m = np.eye(4); m[:3, :3] = rows; m[:3, 3] = -rows @ eye
    return np.array([[f / aspect, 0, 0, 0], [0, f, 0, 0], [0, 0, (far + near) / (far - near), -2 * far * near / (far - near)], [0, 0, 1, 0]]) @ m, eye, rows[2]


if __name__ == '__main__':
    draw, pictures = render.Draw(), Pictures()
    for file in sys.argv[1:-1]:
        d = json.load(open(file, encoding='utf-8')); model = build(d, pictures)
        mesh = draw.mesh(model); draw.lights(mesh, (-.5, .7, -.45))
        x0, z0, x1, z1 = d['yard']; mx, mz = (x0 + x1) / 2 + 5, (z0 + z1) / 2
        name = os.path.splitext(os.path.basename(file))[0]
        views = dict(close=((1.5, 2, 3), (11, 2, 10.5), 62), above=((x0 - 25, 34, z0 - 22), (mx, 0, mz), 45), front=((-11, 1.7, 5), (14, 2, 13), 75), garden=((x1 - 2, 1.7, z0 + 2), (8, 1.5, 12), 75), back=((x1 - 4, 1.7, mz - 3), (x1 + 40, 0, mz + 8), 75), road=((-18, 1.7, 0), (-14, 2.5, 30), 75), top=((mx, 110, mz - 1), (mx, 0, mz), 45))
        for view, (eye, to, wide) in views.items():
            image = draw.picture(mesh, *camera(eye, to, wide, 1.6), False, (1120, 700), back=(110, 125, 150), times=1)
            image.save(f'{sys.argv[-1]}/{name} {view}.png')
        print(name, len(model['idx']) // 3, 'triangles', len(d['pieces']), 'pieces', len(d['solid']), 'solid'); mesh.free()
