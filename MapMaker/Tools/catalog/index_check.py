"""Looks for impossible things in Data/catalog.tsv. python index_check.py"""
import csv
import json
import math
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from index_names import GROUPS
from index_paths import CATALOG, HERE, LEVELS, SHARE

rows = list(csv.DictReader(open(CATALOG, encoding='utf8'), delimiter='\t'))
old = {r['id']: r for r in csv.DictReader(open(HERE + '/old.tsv', encoding='utf8'), delimiter='\t')}
shown = json.load(open(SHARE + '/pieces.json'))
wrong = []
ids = [r['id'] for r in rows]
if len(set(ids)) != len(ids) or set(old) - set(ids) or set(shown) != set(ids):
    wrong.append('ids: double, an old one missing, or pieces.json is of another run')
for r in rows:
    def bad(what):
        wrong.append(f"{r['id']}: {what}")
    if not re.fullmatch(r'[a-z0-9.-]{1,40}', r['id']) or not 0 < len(r['name']) <= 40:
        bad('id or name')
    if r['group'] not in GROUPS or r['stands'] not in ('Floor', 'Top', 'Wall', 'Ceiling') or r['pack'] not in set(LEVELS.values()) | {''} or not r['path']:
        bad('group, stands, pack or path')
    n = {c: float(r[c]) for c in 'px py pz rx ry rz rw w h d midx bottom midz front hangs views'.split()}
    if not all(map(math.isfinite, n.values())) or abs(sum(n[c] ** 2 for c in ('rx', 'ry', 'rz', 'rw')) - 1) > 1e-3:
        bad('numbers or turn')
    if not 0.01 <= max(n['w'], n['h'], n['d']) <= 15:
        bad('size')
    if r['id'] not in old and n['front'] != 180:
        bad('front')
    if r['id'] in old and r['path'] != old[r['id']]['path']:
        bad('path of an old one')
    # what was wrong before the corrections by eye
    furniture = r['stands'] == 'Floor' and r['id'] not in old
    if r['stands'] == 'Wall' and (n['h'] < 1.5 and n['hangs'] <= 0 or n['hangs'] > 0 and n['hangs'] + n['h'] > 2.55):
        bad(f"hangs at {r['hangs']}, {r['h']} high: on the floor or through the ceiling")
    if r['stands'] == 'Ceiling' and n['h'] > 2.4:
        bad('hangs down to the floor')
    if r['stands'] == 'Top' and r['group'] in ('Seats', 'Tables', 'Beds', 'Storage', 'Kitchen', 'Bathroom', 'Lamps', 'Electronics') and (max(n['w'], n['d']) > 1.6 or n['h'] > 1.1):
        bad('too big to stand on furniture')
    if furniture and r['group'] == 'Beds' and (n['h'] > 1.1 * max(n['w'], n['d']) or n['w'] > 1.1 * n['d'] and n['h'] < 1.7):
        bad('a bed on its side, or with a long side in front')
    if furniture and r['group'] in ('Seats', 'Tables', 'Beds') and not r['shelves'] and 'folded' not in r['name']:
        bad('no seat, mattress or table top')
    if furniture and r['group'] in ('Seats', 'Tables', 'Storage', 'Kitchen') and 'deck' not in r['id'] and n['h'] > 0.4 and n['d'] > max(1.2, 1.7 * n['w']):
        bad('its short side is in front')
    for s in filter(None, r['shelves'].split(';')):
        y, x0, z0, x1, z1 = map(float, s.split(':'))
        if not (-0.02 <= y <= n['h'] + 0.02 and -n['w'] / 2 - 0.02 <= x0 < x1 <= n['w'] / 2 + 0.02 and -n['d'] / 2 - 0.02 <= z0 < z1 <= n['d'] / 2 + 0.02):
            bad('shelf outside the box')
print(len(rows), 'assets;', len(wrong), 'faults', *wrong[:40], sep='\n')
sys.exit(bool(wrong))
