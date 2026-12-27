"""Small pictures of the materials, to tell colours apart: material -> name, 64x64 of its main texture times its colour, see-through.

python index_looks.py
"""
import os
import pickle
import sys

import numpy as np
from PIL import Image
from UnityPy.export.Texture2DConverter import parse_image_data

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_paths import CACHE, LEVELS
from index_read import Files

MAIN = ['_BaseMap', '_Base_Map', '_Albedo', '_Albdeo', '_Basecolor', '_Base_Color', '_MainTex', '_Albedo_OpacityA', '_CandleSprite']
BLOCK = {10: 8, 12: 16, 25: 16, 26: 8, 27: 16, 24: 16, 28: 8, 29: 16}
PIXEL = {1: 1, 2: 2, 3: 3, 4: 4, 5: 4, 7: 2, 14: 4, 63: 1}


def small(files, key):
    """A texture at about 128 points wide, first row on top."""
    found = files.object(key)
    if not found or found.type.name != 'Texture2D':
        return None
    d = found.read_typetree()
    w, h, form = d['m_Width'], d['m_Height'], d['m_TextureFormat']

    def size(a, b):
        return max(1, (a + 3) // 4) * max(1, (b + 3) // 4) * BLOCK[form] if form in BLOCK else a * b * PIXEL[form]
    offset, left = 0, d['m_MipCount']
    while max(w, h) > 128 and left > 1:
        offset, w, h, left = offset + size(w, h), max(1, w // 2), max(1, h // 2), left - 1
    s = d['m_StreamData']
    raw = files.stream(s['path'], s['offset'] + offset, size(w, h)) if s['size'] else bytes(d['image data'])[offset:offset + size(w, h)]
    return parse_image_data(raw, w, h, form, (6000, 0, 71, 1), 19).convert('RGBA').transpose(Image.FLIP_TOP_BOTTOM)


if __name__ == '__main__':
    files, materials, seen = Files(), set(), {}
    for level in LEVELS:
        materials |= set(pickle.load(open(f'{CACHE}/scene_{level}.pkl', 'rb'))['materials'])
    looks = {}
    for m in sorted(materials):
        found = files.object(m)
        if not found:
            continue
        d = found.read_typetree()
        maps = {k: files.key(m[0], v['m_Texture']) for k, v in d['m_SavedProperties']['m_TexEnvs']}
        colours = dict(d['m_SavedProperties']['m_Colors'])
        numbers = dict(d['m_SavedProperties']['m_Floats'])
        main = next((maps[k] for k in MAIN if maps.get(k)), None)
        if main and main not in seen:
            try:
                seen[main] = small(files, main)
            except Exception as e:
                seen[main] = None
                print('no picture', m, d['m_Name'], repr(e)[:90])
        picture = seen.get(main) or Image.new('RGBA', (4, 4), (255, 255, 255, 255))
        colour = next((colours[k] for k in ('_BaseColor', '_Base_Color', '_Color', '_Tint') if k in colours), dict(r=1, g=1, b=1, a=1))
        look = np.asarray(picture.resize((64, 64))).astype(np.float32) * np.clip([colour['r'], colour['g'], colour['b'], colour['a']], 0, 1)
        looks[m] = dict(name=d['m_Name'], picture=look.astype(np.uint8), texture=main,
                        clear=numbers.get('_Surface', 0) > 0 or d.get('m_CustomRenderQueue', 0) >= 2900)
    pickle.dump(looks, open(f'{CACHE}/looks.pkl', 'wb'))
    print(len(looks), 'materials', len(seen), 'textures')
