"""Makes Data/breakers.tsv: the fuse boxes of the game's other maps. The mod hangs their look at its own working fuse box.

python -X utf8 -I breakers.py              the table (scenes from index_read.py; other folders: index_paths.py)
python -X utf8 -I breakers.py pictures     adds their pictures to Data/pictures.bin (MAPMAKER_CACHE: a folder for models)
Same columns as catalog.tsv. At angle 0 a box looks south, with its back flat against the wall. How high it hangs, and its handle, is in
Data/BreakerStyles.cs, which also uses two boxes of the catalogue itself. Ids never change.
"""
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from doors import COLUMNS, pictures
from index_paths import HERE, SHARE
from index_scene import Scene
from switches import row

OUT = os.path.normpath(HERE + '/../../Data/breakers.tsv')
# id, name, level, end of its path, the way it looks along its own z, parts that are left out
BREAKERS = [
    ('breaker-usual', 'Usual', 62, 'House Fuse box/House fuse box', 1, ('Fingerprint',)),
    ('breaker-asylum', 'Asylum', 5, 'Asylum Fuse box/Fuse_Box', 1, ('Fuse_Box_Door',)),  # its door is always open, half a metre into the room
    ('breaker-board', 'School and prison', 11, 'Fuse Box/Distribution_Board_LOD0', 1, ()),
]

if __name__ == '__main__':
    if sys.argv[1:] == ['pictures']:
        pictures(OUT, 'breakers-pieces')
        sys.exit()
    rows, pieces = [], {}
    for one, name, level, end, looks, without in BREAKERS:
        made, pieces[one] = row(Scene(level), one, name, end, looks, 'Fuse boxes', without)
        rows.append(made)
    with open(OUT, 'w', encoding='utf8', newline='\n') as f:
        f.write('\t'.join(COLUMNS) + '\n')
        f.writelines('\t'.join(str(r[c]) for c in COLUMNS) + '\n' for r in rows)
    json.dump(pieces, open(f'{SHARE}/breakers-pieces.json', 'w'))
