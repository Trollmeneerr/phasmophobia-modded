"""Makes Data/topview.bin: every asset seen straight from above, and the floors as tiles, for the truck's map (Data/TopView.cs).

python -X utf8 -I topview.py [--only id,id] [--sheet folder] [--again]        draws, and writes topview.bin (not with --only)
Models come from the cache of pictures.py (MAPMAKER_CACHE) and Tools/outside/gen.py; run those first when something is missing.

The file is one Brotli stream. In it, little endian: 'MMT1', int32 count, then per picture: byte length + ASCII id (assets
by their id, floors as floor.<id>, ground as land.<id>.<0-3>), uint16 width, uint16 height, float32 metres per pixel over
the width, float32 over the height, byte colours, 3 bytes for each colour; and after all of those the pixels of each, a
byte each, row by row from the north. 0 is empty, n is colour n - 1. An asset's picture has its middle on the asset's place.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import argparse, struct, time
import brotli, moderngl
import numpy as np
from PIL import Image
import pictures, looks, render, render_models as models

OUT, KEEP = f'{pictures.DATA}/topview.bin', f'{models.CACHE}/top'
WORK = os.environ.get('MAPMAKER_WORK', 'C:/windows/TEMP/claude/s/556518386914/scratchpad')
FINE, COLOURS, TILE = 48, 63, 256   # pixels per metre; colours per picture; most pixels of a floor
LAND = dict(lawn='Tanglewood Grass_BC', street='TanlewoodConcreteArea_BC', woods='Base Colour - EDGTerrain_EDG_BC', asphalt='BaseColour-RoadEDG_2_BC', dry='GrassSandWIL_BC', hillroad='ShingleSlateWIL_BC', field='Base Colour - EDGTerrain_EDG_BC', sand='DinerTerrainSandy_BaseColor_TA', highway='Diner_Road_And_Car_Park_BC')


def fine(size):
    """Big things need fewer pixels: the whole house has to be in one picture anyway."""
    most = max(size)
    return FINE if most < 3 else 32 if most < 6 else 20 if most < 12 else 10


def draw_top(draw, model, per):
    """Colours and how much is covered, the middle of the picture at 0,0; north is up."""
    pos = model['pos']
    reach = abs(pos).max(0)
    w, h = (max(2, 2 * int(np.ceil(reach[a] * per + .5))) for a in (0, 2))
    top, low = pos[:, 1].max() + .1, pos[:, 1].min() - .1
    view = render.boxed(np.array(render.axes((0, -1, 0))), np.array([-w / 2 / per, -h / 2 / per, -top]), np.array([w / 2 / per, h / 2 / per, -low]))
    if len(draw.targets) > 40:
        for pair in draw.targets.values():
            for t in pair:
                for a in (*t.color_attachments, t.depth_attachment):
                    if a is not None: a.release()
                t.release()
        draw.targets.clear()
    mesh = draw.mesh(model)
    draw.lights(mesh, np.array([.12, 1., .16]))
    dark, light = (np.asarray(draw.picture(mesh, view, (0, top, 0), (0, -1, 0), True, (w, h), back=(b, b, b)), float) for b in (0, 255))
    mesh.free()
    cover = 1 - (light - dark).mean(2) / 255
    return np.clip(dark / np.maximum(cover, .05)[..., None], 0, 255).astype('u1'), cover


def indexed(rgb, cover):
    """Pixels as numbers of a small palette, 0 where there is nothing."""
    solid = cover > .42
    if not solid.any(): return None
    seen = Image.fromarray(rgb[solid][None])
    small = seen.quantize(COLOURS, Image.Quantize.MEDIANCUT, kmeans=1)
    palette = np.array(small.getpalette()[:COLOURS * 3], 'u1').reshape(-1, 3)
    numbers = np.asarray(small)[0]
    used = np.unique(numbers)
    used = used[np.argsort(palette[used].astype(int) @ [2, 5, 1])]  # from dark to light: packs better
    place = np.zeros(256, 'u1'); place[used] = np.arange(len(used)) + 1
    pixels = np.zeros(solid.shape, 'u1'); pixels[solid] = place[numbers]
    return pixels, palette[used]


def floors():
    """key -> (colours, metres wide, metres high) of one repeat of the texture."""
    made = {}
    for level in sorted({l[4] for l in looks.LOOKS if l[0] == 'floor'}):
        mine = [l for l in looks.LOOKS if l[0] == 'floor' and l[4] == level]
        scene = models.Scene(level)
        found = looks.seen(scene, {l[5] for l in mine})
        for _, id, _, _, _, material, scale, _ in mine:
            if material not in found: print('  not there', material); continue
            o = found[material]
            d, m = o.read_typetree(), scene.read_material(o)
            slots = dict(d['m_SavedProperties']['m_TexEnvs'])
            texture = next(slots[n] for n in ('_BaseMap', '_Base_Map', '_Albedo', '_MainTex') if n in slots and slots[n]['m_Texture']['m_PathID'])
            image = scene.ref(texture['m_Texture'], o.assets_file).read().image.convert('RGB')
            scale = m.get('world') or scale
            wide, high = (1 / abs(scale * m['st'][k]) for k in (0, 1))
            size = tuple(max(8, min(TILE, round(v * FINE))) for v in (wide, high))
            linear = np.asarray(image.resize((size[0] * 2, size[1] * 2), Image.BOX), float) / 255
            shift = [int(round(-(m['st'][2] % 1) * size[0] * 2)), int(round((m['st'][3] % 1) * size[1] * 2))]
            linear = np.roll(linear, (shift[1], shift[0]), (0, 1)) ** 2.2 * np.array(m['color'][:3])
            small = np.clip(linear, 0, 1).reshape(size[1], 2, size[0], 2, 3).mean((1, 3)) ** (1 / 2.2)
            made['floor.' + id] = (small * 255).round().astype('u1'), wide, high
    for id, texture in LAND.items():
        sheet = Image.open(f'{WORK}/outwork/tex/{texture}.png').convert('RGB')
        w = sheet.width // 4
        for layer in range(4):
            made[f'land.{id}.{layer}'] = np.asarray(sheet.crop((layer * w, 0, layer * w + w, sheet.height)).resize((96, 96), Image.LANCZOS)), 2., 2.
    return made


def truck():
    """The game's truck as it stands in Test_Level, around its own zero point."""
    scene = models.Scene(62)
    go = scene.find('ROOM_TruckTestLvl', 'MediumTruck01_Anim')
    return scene.model(go, scene.visible(go), scene.turned(scene.transform[go]), np.zeros(3))


def write(path, all):
    head, body = b'MMT1' + struct.pack('<i', len(all)), []
    for id in sorted(all):
        pixels, palette, wide, high = all[id]
        head += struct.pack('B', len(id)) + id.encode('ascii') + struct.pack('<HHffB', pixels.shape[1], pixels.shape[0], wide, high, len(palette)) + palette.tobytes()
        body.append(pixels.tobytes())
    raw = head + b''.join(body)
    packed = brotli.compress(raw, quality=11, lgwin=24)
    with open(path, 'wb') as f: f.write(packed)
    print(path, len(all), 'pictures', f'{len(raw) / 1e6:.1f} MB, packed {len(packed) / 1e6:.1f} MB')


def main():
    a = argparse.ArgumentParser()
    a.add_argument('--only', default='')
    a.add_argument('--sheet')
    a.add_argument('--again', action='store_true')
    a = a.parse_args()
    start, all, wrong = time.time(), {}, []
    os.makedirs(KEEP, exist_ok=True)
    rows = pictures.rows(f'{pictures.DATA}/catalog.tsv') + pictures.rows(f'{pictures.DATA}/hiding.tsv') + [dict(r, outside=True) for r in pictures.rows(f'{pictures.DATA}/outside.tsv')]
    draw = None
    for row in rows:
        id = row['id']
        if a.only and id not in a.only.split(',') or id in all: continue
        if row.get('outside') and max(pictures.number(row['w']), pictures.number(row['d'])) > 30: continue  # mountains
        keep = f'{KEEP}/{id}.npz'
        mark = models.load(id, True) or models.load('outside.' + id, True)
        if os.path.exists(keep) and not a.again:
            k = np.load(keep)
            if str(k['mark']) == str(mark): all[id] = k['pixels'], k['palette'], float(k['wide']), float(k['high']); continue
        model = models.load(id) or models.load('outside.' + id)
        if model is None: wrong.append(id); continue
        draw = draw or render.Draw()
        per = fine(np.ptp(model['pos'], 0)[[0, 2]])
        made = indexed(*draw_top(draw, model, per))
        if made is None:  # thinner than a pixel
            made = np.ones((2, 2), 'u1'), np.array([[120, 110, 100]], 'u1')
        pixels, palette = made
        wide, high = pixels.shape[1] / per, pixels.shape[0] / per
        np.savez(keep, pixels=pixels, palette=palette, wide=wide, high=high, mark=str(mark))
        all[id] = pixels, palette, wide, high
    print(len(all), 'assets', f'{time.time() - start:.0f} s', 'no model:', wrong, flush=True)
    if a.sheet:
        os.makedirs(a.sheet, exist_ok=True)
        for id, (pixels, palette, *_) in all.items() if a.only else []:
            Image.fromarray(np.vstack([[[40, 40, 48]], palette]).astype('u1')[pixels]).save(f'{a.sheet}/{id}.png')
    if a.only: return
    model = truck()
    draw = draw or render.Draw()
    pixels, palette = indexed(*draw_top(draw, model, 24))
    all['truck'] = pixels, palette, pixels.shape[1] / 24, pixels.shape[0] / 24
    for id, (rgb, wide, high) in floors().items(): all[id] = *indexed(rgb, np.ones(rgb.shape[:2])), wide, high
    write(OUT, all)


if __name__ == '__main__': main()
