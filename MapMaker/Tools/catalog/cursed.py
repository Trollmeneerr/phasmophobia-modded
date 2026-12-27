"""The seven cursed items: adds their pictures "cursed.<id>" to Data/pictures.bin, and prints how big they are as they lie in a match.

They are objects of Test_Level itself, not of the catalogue. Usage: cursed.py [FOLDER], which also saves the pictures there.
Heights are from the zero point of the item, which the game puts on its spawn spot (Data/Cursed.cs, "Rest").
"""
import io
import os
import struct
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pictures
import render
import render_models as models

ITEMS = {'ouija': ('Ouija board', 'Ouija Board Spawn'), 'music': ('Music Box', 'Music Box Spawn'), 'tarot': ('Tarot cards', 'Tarot Spawn'), 'circle': ('Summoning Circle', 'Summoning Circle Spawn'),
         'mirror': ('Haunted Mirror', 'Mirror Spawn'), 'voodoo': ('Haunted Voodoo Doll', 'Voodoo Spawn'), 'paw': ('Monkeys paw', 'Monkey paw spawn')}
FRONT = {'music': 180, 'voodoo': 180}

if __name__ == '__main__':
    scene, draw, made = models.Scene(62), render.Draw(), {}
    group = next(g for g, d in scene.go.items() if d['m_Name'] == 'Cursed Possessions')
    for id, (item, spawn) in ITEMS.items():
        go = next(c for c in scene.children(group) if scene.go[c]['m_Name'] == item)
        spot = next(g for g, d in scene.go.items() if d['m_Name'] == spawn)
        model = scene.model(go, scene.visible(go), scene.turned(scene.transform[spot]), np.zeros(3))
        lo, hi = model['pos'].min(0), model['pos'].max(0)
        print(f'{id:8}', 'from', lo.round(3), 'to', hi.round(3))
        model['pos'] = model['pos'] - np.array([(lo[0] + hi[0]) / 2, lo[1], (lo[2] + hi[2]) / 2], 'f4')
        models.save('cursed.' + id, model, 'cursed')
        made['cursed.' + id] = pictures.draw_one(draw, models.load('cursed.' + id), dict(front=str(FRONT.get(id, 180)), stands='Top'))
    file, every, at = pictures.DATA + '/pictures.bin', {}, 8
    data = open(file, 'rb').read()
    for _ in range(struct.unpack_from('<i', data, 4)[0]):
        n = data[at]
        start, length = struct.unpack_from('<ii', data, at + 1 + n)
        every[data[at + 1:at + 1 + n].decode()] = data[start:start + length]
        at += 9 + n
    for name, image in made.items():
        f = io.BytesIO()
        image.save(f, 'JPEG', quality=88, subsampling=0, optimize=True)
        every[name] = f.getvalue()
        if len(sys.argv) > 1: image.save(f'{sys.argv[1]}/{name}.png')
    pictures.write(file, every)
