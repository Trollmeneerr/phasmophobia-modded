"""Makes Data/looks.tsv, the walls, floors and ceilings that can be chosen, and their pictures in Data/pictures.bin.

python -X utf8 -I looks.py             the table; says what is wrong with a material
python -X utf8 -I looks.py pictures    the pictures too
What the columns mean: Tools/HOW-LOOKS.md. An id never changes and is never used again: saved maps have it.
"""
import io, os, struct, sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_paths import HERE, LEVELS
import render_models as models

DATA = os.path.normpath(HERE + '/../../Data')
COLUMNS = 'kind id name group pack material scale tag rgb'.split()
SHADERS = ('Shader Graphs/Lit With UV Sets', 'Shader Graphs/Lit - Opaque No Clipping')  # these two work on own blocks
# kind, id, name, group, level, material, texture per metre, tag for footsteps
LOOKS = [
    ('wall', 'offwhite', 'Off white', 'Paint', 62, 'Painted Wall A - WIL OffWhite', .5, ''),
    ('wall', 'cream', 'Cream', 'Paint', 62, 'Painted Wall A - TGL UV0', .5, ''),
    ('wall', 'white', 'White', 'Paint', 62, 'Painted Wall A - EDG Off White', .5, ''),
    ('wall', 'green', 'Dark green', 'Paint', 62, 'Painted Wall A - WIL Dark Green B', .5, ''),
    ('wall', 'brick', 'Brick', 'Brick and stone', 62, 'Exposed Brick Wall WIL UV0', .5, ''),
    ('wall', 'panel', 'Wood panels', 'Wood', 62, 'Wood Panel WIL', .5, ''),
    ('wall', 'tiles', 'Bathroom tiles, green', 'Tiles', 62, 'Tiled Shower Wall - WIL', .5, ''),

    ('wall', 'paint-ice', 'Cool white', 'Paint', 6, 'Painted Wall A - EDG', .5, ''),
    ('wall', 'paint-grey', 'Pale grey', 'Paint', 6, 'Painted Wall A - EDG Pale Grey', .5, ''),
    ('wall', 'paint-beige', 'Beige', 'Paint', 45, 'Hallway Walls', .5, ''),
    ('wall', 'paint-yellow', 'Yellow', 'Paint', 6, 'Painted Wall A - EDG Yellow', .5, ''),
    ('wall', 'paint-blush', 'Blush', 'Paint', 4, 'Painted Wall A - TGL UV0 Pink', .5, ''),
    ('wall', 'paint-pink', 'Pink', 'Paint', 6, 'Painted Wall A - EDG Pink', .5, ''),
    ('wall', 'paint-red', 'Brick red', 'Paint', 6, 'Painted Wall A - EDG Red', .5, ''),
    ('wall', 'paint-dark-red', 'Diner red', 'Paint', 45, 'Painted Wall A', .5, ''),
    ('wall', 'paint-turquoise', 'Turquoise', 'Paint', 6, 'Painted Wall A - EDG Turquoise', .5, ''),
    ('wall', 'paint-teal', 'Dark teal', 'Paint', 6, 'Painted Wall A - EDG Dark Teal', .5, ''),
    ('wall', 'paint-blue', 'Dark blue', 'Paint', 6, 'Painted Wall A - EDG Dark Blue', .5, ''),
    ('wall', 'paint-office', 'White and grey', 'Paint', 11, 'Wall_Painted_Office', .25, ''),

    ('wall', 'paper-green', 'Green wallpaper', 'Wallpaper', 9, 'Bleasdale-Wallpaper-B', .5, ''),
    ('wall', 'paper-pink', 'Pink wallpaper', 'Wallpaper', 9, 'Bleasdale-Wallpaper-D', .5, ''),
    ('wall', 'paper-red', 'Dark red wallpaper', 'Wallpaper', 9, 'Wallpaper F', .5, ''),
    ('wall', 'paper-old-green', 'Old wallpaper, green', 'Wallpaper', 10, 'Wallpaper', 1, ''),
    ('wall', 'paper-old-red', 'Old wallpaper, brown', 'Wallpaper', 10, 'Wallpaper Red', 1, ''),

    ('wall', 'wood-wainscot', 'Dark wood, panelled', 'Wood', 9, 'Bleasdale-Wainscoting-A', .4, ''),
    ('wall', 'wood-wainscot-old', 'Old wood, panelled', 'Wood', 10, 'Grafton Wainscoting A', .4, ''),
    ('wall', 'wood-dark', 'Dark planks', 'Wood', 9, 'Attic Wall A', .5, ''),
    ('wall', 'wood-brown', 'Brown planks', 'Wood', 10, 'Attic Gable Wall A', .5, ''),
    ('wall', 'wood-old', 'Old planks', 'Wood', 10, 'Gable Attic Celling A', .5, ''),

    ('wall', 'brick-white', 'White brick', 'Brick and stone', 4, 'Basement Bricks UV0', .5, ''),
    ('wall', 'brick-old', 'Old brick', 'Brick and stone', 6, 'OldBasementBrick', .5, ''),
    ('wall', 'brick-red', 'Red brick', 'Brick and stone', 7, 'Wall_Brick', .333, ''),
    ('wall', 'stone-grey', 'Grey stone', 'Brick and stone', 7, 'In_Wall_Basement', .55, ''),

    ('wall', 'tiles-small', 'Small white tiles', 'Tiles', 45, 'Bathroom Wall', .5, ''),
    ('wall', 'tiles-rusty', 'White tiles, rusty', 'Tiles', 11, 'Tiles_Wall', .286, ''),
    ('wall', 'tiles-yellow', 'School tiles, yellow', 'Tiles', 8, 'WallWithTiles_mtl', .245, ''),
    ('wall', 'tiles-blue', 'School tiles, blue', 'Tiles', 8, 'WallWithTiles_04_mtl', .245, ''),
    ('wall', 'tiles-red', 'School tiles, red', 'Tiles', 8, 'WallWithTiles_02_mtl', .245, ''),

    ('wall', 'plaster-white', 'White plaster', 'Plaster and concrete', 11, 'Plaster_White_01', .15, ''),
    ('wall', 'plaster-old', 'Old plaster', 'Plaster and concrete', 10, 'World Space Plaster', .5, ''),
    ('wall', 'plaster-ochre', 'Stained plaster, ochre', 'Plaster and concrete', 8, 'Wall02_mtl', .25, ''),
    ('wall', 'plaster-grey', 'Stained plaster, grey', 'Plaster and concrete', 8, 'Wall03_mtl', .245, ''),
    ('wall', 'plaster-crumbling', 'Crumbling plaster', 'Plaster and concrete', 11, 'Plaster_White_02', .295, ''),
    ('wall', 'plaster-bare', 'Bare plaster', 'Plaster and concrete', 10, 'Grafton Wallpaper Plaster', .5, ''),
    ('wall', 'plaster-green', 'White and green, peeling', 'Plaster and concrete', 11, 'Plaster_Painted_Green', .285, ''),
    ('wall', 'concrete', 'Concrete', 'Plaster and concrete', 11, 'Concrete_01', .143, ''),
    ('wall', 'concrete-dark', 'Dark concrete', 'Plaster and concrete', 11, 'Concrete_02', .26, ''),
    ('wall', 'concrete-panels', 'Concrete panels', 'Plaster and concrete', 7, 'In_Wall_Basement_B', .667, ''),
    ('wall', 'concrete-stripe', 'Concrete, yellow stripes', 'Plaster and concrete', 11, 'Concrete_01_Stripe', .305, ''),

    ('wall', 'siding-white', 'White siding', 'Outside', 4, 'M_BackgroundHouses_Walls_TAN', .5, ''),
    ('wall', 'siding-beige', 'Beige siding', 'Outside', 7, 'Wall_HouseWoodPlank', .33, ''),
    ('wall', 'siding-worn', 'White siding, worn', 'Outside', 7, 'Wall_HouseWoodPlank_White', .35, ''),
    ('wall', 'siding-cream', 'Cream boards', 'Outside', 9, 'Wooden Cladding A', .25, ''),
    ('wall', 'render-white', 'White render', 'Outside', 12, 'Exterior Wall', .5, ''),
    ('wall', 'render-weathered', 'Weathered concrete', 'Outside', 11, 'Walls_Exterior', .153, ''),

    ('floor', 'wood', 'Wooden floor', 'Wood', 62, 'Hardwood Floor', .5, 'Wood'),
    ('floor', 'concrete', 'Concrete', 'Concrete', 62, 'ConcreteFloor', .5, 'Concrete'),
    ('floor', 'carpet', 'Carpet', 'Carpet', 62, 'Carpet', .5, 'Carpet'),

    ('floor', 'wood-parquet', 'Parquet', 'Wood', 11, 'Floor_Wood', .2, 'Wood'),
    ('floor', 'wood-gym', 'Sports hall floor', 'Wood', 8, 'ParquetGym_mtl', .245, 'Wood'),
    ('floor', 'wood-light', 'Light wood', 'Wood', 7, 'Fam_Floor_C', .333, 'Wood'),
    ('floor', 'wood-dark', 'Dark wood', 'Wood', 9, 'Wooden Floor Planks A', .5, 'Wood'),
    ('floor', 'wood-attic', 'Attic planks', 'Wood', 9, 'Attic Floor A', .5, 'OldWood'),
    ('floor', 'wood-old', 'Old planks', 'Wood', 10, 'Grafton Floor', .5, 'Wood'),
    ('floor', 'wood-porch', 'Porch planks', 'Wood', 7, 'Floor_PorchPlanks', .5, 'Wood'),

    ('floor', 'tiles-kitchen', 'Diamond tiles, brown', 'Tiles', 9, 'Kitchen Tiles B', .5, 'Concrete'),
    ('floor', 'tiles-brown', 'Small tiles, brown', 'Tiles', 45, 'Kitchen Floor', .5, 'Concrete'),
    ('floor', 'tiles-checker', 'Checkered tiles, worn', 'Tiles', 10, 'Bathroom Floor', .508, 'Concrete'),
    ('floor', 'tiles-marble', 'White marble tiles', 'Tiles', 11, 'Floor_Tiles_03', .143, 'Concrete'),
    ('floor', 'tiles-blue', 'Blue stone tiles', 'Tiles', 11, 'Floor_Tiles_02', .143, 'Concrete'),
    ('floor', 'tiles-grey', 'Grey stone tiles', 'Tiles', 11, 'Floor_Tiles_01', .148, 'Concrete'),
    ('floor', 'tiles-antislip', 'Ribbed tiles', 'Tiles', 11, 'Floor_Tiles_Antiskid', .143, 'Concrete'),
    ('floor', 'tiles-beige', 'Beige tiles', 'Tiles', 7, 'In_Floor_Tiles', .025, 'Concrete'),
    ('floor', 'mosaic-brown', 'Mosaic, brown', 'Tiles', 8, 'FloorMosaic_mtl', .25, 'Concrete'),
    ('floor', 'mosaic-red', 'Mosaic, red', 'Tiles', 8, 'FloorMosaic_02_mtl', .25, 'Concrete'),
    ('floor', 'mosaic-blue', 'Mosaic, blue', 'Tiles', 8, 'FloorMosaic_03_mtl', .25, 'Concrete'),
    ('floor', 'tiles-grimy', 'Grimy tiles', 'Tiles', 5, 'Asylum-2-Floor-Ceiling', .153, 'Concrete'),

    ('floor', 'lino-cross', 'Lino, crosses', 'Lino', 6, 'Floor Tiles', .5, 'Vinyl'),
    ('floor', 'lino-retro', 'Lino, brown pattern', 'Lino', 4, 'LinoA', .5, 'Vinyl'),
    ('floor', 'lino-red', 'Lino, red', 'Lino', 45, 'Dining Area Floor A', .5, 'Vinyl'),
    ('floor', 'lino-green', 'Lino, green', 'Lino', 11, 'Floor_Linoleum_01', .143, 'Vinyl'),

    ('floor', 'carpet-light', 'Light carpet', 'Carpet', 6, 'Carpet 1', .5, 'Carpet'),
    ('floor', 'carpet-orange', 'Terracotta carpet', 'Carpet', 6, 'Carpet 2', .5, 'Carpet'),
    ('floor', 'carpet-purple', 'Grey-purple carpet', 'Carpet', 6, 'Carpet 3', .5, 'Carpet'),
    ('floor', 'carpet-dark', 'Dark brown carpet', 'Carpet', 45, 'Old Carpet A', .5, 'Carpet'),
    ('floor', 'carpet-woven', 'Woven carpet', 'Carpet', 11, 'Floor_Carpet', .143, 'Carpet'),

    ('floor', 'concrete-smooth', 'Smooth concrete', 'Concrete', 7, 'In_Floor_Garage', .667, 'Concrete'),
    ('floor', 'concrete-brown', 'Rough concrete', 'Concrete', 6, 'ConcreteWIL', .5, 'Concrete'),
    ('floor', 'concrete-dark', 'Dark concrete', 'Concrete', 4, 'Concrete Floor A', .5, 'Concrete'),

    ('floor', 'grass', 'Grass', 'Outside', 7, 'Floor_Grass', .41, 'Grass'),
    ('floor', 'slabs-stone', 'Large flagstones', 'Outside', 9, 'Bleasdale Exterior Tiles A', .3, 'Concrete'),
    ('floor', 'slabs-patio', 'Patio tiles', 'Outside', 4, 'Tanglewood Patio A', .36, 'Concrete'),
    ('floor', 'slabs-concrete', 'Concrete slabs', 'Outside', 7, 'Floor_ConcretePlates', .51, 'Concrete'),
    ('floor', 'slabs-paving', 'Paving stones', 'Outside', 11, 'Floor_Concrete_Tiles', .143, 'Concrete'),
    ('floor', 'gravel-paving', 'Fine gravel', 'Outside', 12, 'Garden Slab', .36, 'Gravel'),

    ('ceiling', 'plaster', 'White plaster', 'Ceiling', 62, 'FlatenPopcornCellingA', .5, ''),
    ('ceiling', 'plaster-cream', 'Cream plaster', 'Ceiling', 4, 'PopcornCellingA', .5, ''),
    ('ceiling', 'plaster-rough', 'Rough brown plaster', 'Ceiling', 6, 'BasementCelling', .5, ''),
    ('ceiling', 'plaster-old', 'Old plaster', 'Ceiling', 10, 'World Space Plaster', .5, ''),
    ('ceiling', 'office', 'Office tiles', 'Ceiling', 45, 'Floating Ceiling', .5, ''),
    ('ceiling', 'school', 'School tiles, stained', 'Ceiling', 8, 'CeilingTiles_mtl', .25, ''),
    ('ceiling', 'planks-light', 'Light planks', 'Ceiling', 7, 'Roof_UnderPlanks', .5, ''),
    ('ceiling', 'planks-old', 'Old planks', 'Ceiling', 10, 'Gable Attic Celling A', .5, ''),
    ('ceiling', 'concrete', 'Dark concrete', 'Ceiling', 11, 'Concrete_02', .26, ''),

    ('roof', 'shingles', 'Blue-grey shingles', 'Roof', 4, 'M_BackgroundHouses_Roof_TAN', .488, ''),
    ('roof', 'slates', 'Grey slates', 'Roof', 6, 'Roof_HouseRoof', .47, ''),
    ('roof', 'dark', 'Dark tiles', 'Roof', 9, 'Roof Tiles A', .5, ''),
    ('roof', 'wood', 'Old wooden shingles', 'Roof', 10, 'Gable Roof_A', .5, ''),
    ('roof', 'terracotta', 'Terracotta tiles', 'Roof', 12, 'RoofTilesTerracotta WIL', .35, ''),

    # The ground outside: four textures mixed by the colours of the mesh, so no picture of it can be made here.
    ('land', 'lawn', 'Lawn', 'Land', 4, 'Grass World Space', .5, 'Grass'),
    ('land', 'street', 'Street', 'Land', 4, 'Concrete World Space 1', .5, 'Concrete'),
    ('land', 'woods', 'Forest floor', 'Land', 6, 'EDG_Terrain', .5, 'Grass'),
    ('land', 'asphalt', 'Asphalt', 'Land', 6, 'EDG_Road', .5, 'Concrete'),
    ('land', 'dry', 'Dry grass', 'Land', 12, 'GrassSand World Space WIL', .5, 'Grass'),
    ('land', 'hillroad', 'Road in the hills', 'Land', 12, 'Road World Space WIL', .5, 'Concrete'),
    ('land', 'field', 'Farm soil', 'Land', 10, 'Grafton Terrain', .5, 'Grass'),
    ('land', 'sand', 'Desert sand', 'Land', 45, 'Diner Terrain (Sandy)', .5, 'Grass'),
    ('land', 'highway', 'Desert road', 'Land', 45, 'Diner Road And Car Park', .5, 'Concrete'),
]


def seen(scene, wanted):
    """Name -> material. The mod looks for them in the same way: by name, on everything that has a model."""
    found, more = {}, {}
    for pid, o in scene.objects.items():
        if o.type.name != 'MeshRenderer': continue
        for ref in scene.tree(pid)['m_Materials']:
            key = ref['m_FileID'], ref['m_PathID']
            if not key[1] or key in more: continue
            made = scene.ref(ref)
            more[key] = made.peek_name() if made is not None else ''
            if more[key] in wanted:
                if more[key] in found: print('  double in the scene:', more[key])
                found[more[key]] = made
    return found


def picture(scene, o, scale, side=160, metres=2.5):
    """A flat piece of it, as big as a wall is high, and its colour."""
    d, m = o.read_typetree(), scene.read_material(o)
    if m['shader'] not in SHADERS: print('  shader', m['shader'], d['m_Name'])
    if m.get('set'): print('  wants other texture places', d['m_Name'])
    slots = dict(d['m_SavedProperties']['m_TexEnvs'])
    texture = next(slots[n] for n in ('_BaseMap', '_Base_Map', '_Albedo', '_MainTex') if n in slots and slots[n]['m_Texture']['m_PathID'])
    image = np.asarray(scene.ref(texture['m_Texture'], o.assets_file).read().image.convert('RGB').resize((1024, 1024), Image.LANCZOS), float) / 255
    if m.get('world'): scale = m['world']
    n = side * 4  # drawn bigger and made smaller again, so that thin lines stay
    y, x = np.mgrid[0:n, 0:n][:, ::-1] * metres / n
    u, v = (x * scale * m['st'][0] + m['st'][2]) % 1, (y * scale * m['st'][1] + m['st'][3]) % 1
    colour = image[((1 - v) * 1023).astype(int), (u * 1023).astype(int)] ** 2.2 * np.array(m['color'][:3])
    small = np.clip(colour, 0, 1).reshape(side, 4, side, 4, 3).mean((1, 3)) ** (1 / 2.2)
    return Image.fromarray((small * 255).round().astype('u1')), '%02X%02X%02X' % tuple((small.mean((0, 1)) * 255).astype(int))


def main():
    rows, pictures = {}, {}
    for level in sorted({l[4] for l in LOOKS}):
        scene, mine = models.Scene(level), [l for l in LOOKS if l[4] == level]
        found = seen(scene, {l[5] for l in mine})
        for kind, id, name, group, _, material, scale, tag in mine:
            if material not in found: print('  not there:', level, material); continue
            if kind == 'land': rows[kind, id] = [kind, id, name, group, LEVELS[level], material, f'{scale:g}', tag, '4A4A32']; continue
            image, rgb = picture(scene, found[material], scale)
            data = io.BytesIO()
            image.save(data, 'JPEG', quality=88, subsampling=0, optimize=True)
            pictures[f'look:{kind}.{id}'] = data.getvalue()
            rows[kind, id] = [kind, id, name, group, '' if level == 62 else LEVELS[level], material, f'{scale:g}', tag, rgb]
        print(level, len(mine), flush=True)
    with open(DATA + '/looks.tsv', 'w', encoding='utf8', newline='\n') as f:
        f.write('\t'.join(COLUMNS) + '\n')
        f.writelines('\t'.join(rows[l[0], l[1]]) + '\n' for l in LOOKS if (l[0], l[1]) in rows)
    if 'pictures' in sys.argv: join(DATA + '/pictures.bin', pictures)
    return pictures


def join(path, new):
    from pictures import write
    data, both, at = open(path, 'rb').read(), {}, 8
    for _ in range(struct.unpack_from('<i', data, 4)[0]):
        n = data[at]
        start, length = struct.unpack_from('<ii', data, at + 1 + n)
        both[data[at + 1:at + 1 + n].decode()] = data[start:start + length]
        at += 9 + n
    write(path, {k: v for k, v in both.items() if not k.startswith('look:')} | new)


if __name__ == '__main__': main()
