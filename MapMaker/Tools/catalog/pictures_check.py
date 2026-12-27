"""Reads Data/pictures.bin back: every asset must have a picture with something in it.

python -X utf8 -I pictures_check.py [--catalog file.tsv] [--bin pictures.bin]
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import argparse, io, struct
import numpy as np
from PIL import Image
import pictures

a = argparse.ArgumentParser()
a.add_argument('--catalog', default=f'{pictures.DATA}/catalog.tsv')
a.add_argument('--bin', default=f'{pictures.DATA}/pictures.bin')
a = a.parse_args()
data = open(a.bin, 'rb').read()
assert data[:4] == b'MMP1', 'not a pictures file'
count, at, found = struct.unpack_from('<i', data, 4)[0], 8, {}
for _ in range(count):
    n = data[at]
    id = data[at + 1:at + 1 + n].decode()
    found[id] = struct.unpack_from('<ii', data, at + 1 + n)
    at += 9 + n
faults = []
for id, (start, length) in found.items():
    image = Image.open(io.BytesIO(data[start:start + length]))
    pixels = np.asarray(image.convert('RGB')).astype(int)
    covered = (abs(pixels - (0x23, 0x28, 0x38)).max(2) > 24).mean()
    pink = ((pixels[:, :, 0] > 200) & (pixels[:, :, 1] < 60) & (pixels[:, :, 2] > 200)).mean()
    if image.size != (pictures.SIZE, pictures.SIZE): faults.append((id, f'is {image.size}'))
    elif covered < .02: faults.append((id, f'nearly empty: {covered:.1%}'))
    elif pink > .2: faults.append((id, 'pink'))
ids = [r['id'] for r in pictures.rows(a.catalog)]
faults += [(i, 'no picture') for i in ids if i not in found] + [(i, 'not in the catalogue') for i in found if i not in set(ids) and not i.startswith(('room.', 'house.'))]
for f in faults: print('  ', *f)
sizes = [length for _, length in found.values()]
print(f'{count} pictures for {len(ids)} assets, {len(faults)} faults, {len(data) / 1e6:.1f} MB, {np.mean(sizes) / 1e3:.1f} KB each')
sys.exit(1 if faults else 0)
