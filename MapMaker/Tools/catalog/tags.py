"""Makes Data/tags.tsv: at most 10 tags for every asset, of 9 kinds, for the search and the filters of the browser.

python -X utf8 -I tags.py                       the table (needs only files of this repository)
python -X utf8 -I tags.py materials             first reads the materials of new assets out of the scenes (from index_read.py), into tags-materials.tsv
python -X utf8 -I tags.py sheets <folder> [kind=value ...] [group=Seats] [random=150]
                                                pictures with their tags, to look over: of these values, or of all
How it works and how to correct a tag: Tools/HOW-TAGS.md
"""
import colorsys
import csv
import io
import json
import os
import random
import re
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
DATA = os.path.normpath(HERE + '/../../Data')
MOST = 10
KINDS = ('type', 'category', 'colour', 'room', 'material', 'style', 'condition', 'place', 'use')
# The types and categories are those of tags-rules.txt.
VALUES = dict(
    colour='red orange yellow green blue purple pink brown beige black grey white gold clear'.split(),
    room=['kitchen', 'dining room', 'living room', 'bedroom', 'kids room', 'bathroom', 'laundry', 'hallway', 'office', 'library', 'hobby room', 'gym', 'attic', 'basement', 'garage',
          'garden', 'street', 'campsite', 'restaurant', 'classroom', 'hospital', 'prison', 'church'],
    material='wood metal glass fabric leather plastic ceramic stone paper cardboard wicker rubber wax concrete'.split(),
    style='modern antique retro rustic industrial seaside spooky'.split(),
    condition='clean worn dirty broken'.split(),
    place=['floor', 'on top', 'wall', 'ceiling'],
    use='opens seat light storage water sound hiding pickup'.split())
MOST_OF = dict(colour=2, room=2, use=2)


def table(path):
    with open(path, encoding='utf8') as f:
        return [dict(zip(head, line)) for rows in [[l.rstrip('\r\n').split('\t') for l in f if l.strip()]] for head in [rows[0]] for line in rows[1:]]


# ── What it is: tags-rules.txt ──────────────────────────────────────────────

def read_rules():
    rules, group = {}, None
    for line in open(HERE + '/tags-rules.txt', encoding='utf8'):
        line = line.strip()
        if line.startswith('## '):
            group = rules.setdefault(line[3:], [])
        elif line and not line.startswith('#'):
            words, says = line.split(' > ')
            kind, category, rooms, material = (p.strip() for p in says.split(';'))
            group.append((re.compile(rf'(?:{words})s?', re.I), re.compile(rf'(?:{words})s?\b.*', re.I), kind, category, [r.strip() for r in rooms.split(',') if r.strip() != '-'], '' if material == '-' else material))
    return rules


def rule_for(rules, row):
    name = re.sub(r' \((dirty|torn)\)$', '', row['name'])
    head = name.split(',')[0]
    # Exactly the words of a rule goes before a name that only starts with them.
    for part, whole in ((name, None), (head, True), (name, True), (head, False), (name, False)):
        for exact, starts, *says in rules.get(row['group'], []) + rules['*']:
            if whole is None and ', ' not in exact.pattern: continue  # rules that say something of behind the comma
            if (exact.fullmatch(part) if whole is not False else exact.pattern != '(?:.*)s?' and starts.fullmatch(part)):
                return says
    return None


# ── Colour ──────────────────────────────────────────────────────────────────

WORDS = [  # in a name; the longer ones first
    (r'red-brown|cherry wood|red wood|orange-brown', ['brown']), (r'blue-grey', ['blue', 'grey']), (r'green-brown', ['green', 'brown']), (r'green-blue', ['green', 'blue']), (r'red and white', ['red', 'white']),
    (r'white oak|white label|black label|brown label|green label|orange juice|white noise|red dragon|purple sea', []), (r'argan|cream jug|(?:of|face|ice|whipped) cream', []),
    (r'(?:pale|light) wood', ['beige']), (r'dark wood|brown', ['brown']), (r'(?:light |dark )?gr[ea]y|steel|silver', ['grey']),
    (r'red', ['red']), (r'orange', ['orange']), (r'yellow', ['yellow']), (r'green', ['green']), (r'blue|teal|cyan|turquoise', ['blue']), (r'purple', ['purple']), (r'pink', ['pink']),
    (r'black', ['black']), (r'bronze', ['brown']), (r'white', ['white']), (r'cream|beige', ['beige']), (r'brass|gold|copper', ['gold'])]
WORD = re.compile('|'.join(rf'\b(?P<c{n}>{w})\b' for n, (w, _) in enumerate(WORDS)))
# Of a part of the thing: that comes second.
PART = re.compile(r',? (?:glass |leather |wooden )?(?:lid|cap|top|foot|feet|legs|rim|edge|handle|cloth|sheet|cushion|blanket|seat|stains|filling|benches|tape|print|label|stem|spokes)\b')
# What a picture or a book is about says nothing about its own colour, but the word can still be found in the name.
ALIKE = [{'white', 'grey'}, {'white', 'beige'}, {'grey', 'black'}, {'brown', 'black'}, {'brown', 'beige'}, {'brown', 'orange'}, {'brown', 'red'}, {'red', 'pink'}, {'grey', 'beige'}, {'gold', 'yellow'}, {'gold', 'brown'},
         {'gold', 'beige'}, {'gold', 'orange'}, {'blue', 'grey'}, {'red', 'orange'}, {'orange', 'yellow'}, {'yellow', 'beige'}, {'yellow', 'green'}, {'purple', 'pink'}, {'purple', 'blue'}, {'clear', 'grey'}, {'clear', 'white'},
         {'green', 'grey'}, {'brown', 'grey'}, {'pink', 'beige'}, {'blue', 'black'}, {'green', 'black'}, {'gold', 'black'}, {'gold', 'grey'}, {'orange', 'beige'}, {'yellow', 'orange'}, {'yellow', 'brown'}]


BRIGHT = {'red', 'orange', 'yellow', 'green', 'blue', 'purple', 'pink'}


def named_colours(name):
    whole, parts = [], []
    for m in WORD.finditer(name.lower()):
        (parts if PART.match(name.lower(), m.end()) else whole).extend(WORDS[int(m.lastgroup[1:])][1])
    return list(dict.fromkeys(whole)), list(dict.fromkeys(parts))


def pictures():
    data, found = open(DATA + '/pictures.bin', 'rb').read(), {}
    at = 8
    for _ in range(struct.unpack_from('<i', data, 4)[0]):
        n = data[at]
        start, length = struct.unpack_from('<ii', data, at + 1 + n)
        found[data[at + 1:at + 1 + n].decode()] = data[start:start + length]
        at += 9 + n
    return found


BACK = np.array([0x23, 0x28, 0x38], float)  # render.py


def colour_name(r, g, b):
    """The everyday name of one colour, 0 to 1."""
    h, s, v = colorsys.rgb_to_hsv(r, g, b)
    h *= 360
    if v < .17:
        return 'black'
    if s < .13 or v < .3 and s < .22:
        return 'white' if v > .76 else 'grey' if v > .3 else 'black'
    if 8 <= h < 20 and s > .6 and v > .8:
        return 'orange'
    if h < 14 or h >= 345:
        return 'pink' if s < .45 and v > .6 else 'brown' if s < .55 or v < .28 else 'red'
    if h < 45:
        if s < .34:
            return 'beige' if v > .55 else 'brown' if s > .2 else 'grey'
        return 'brown' if v < .72 else 'orange' if s > .55 else 'beige'
    if h < 68:
        return 'beige' if s < .4 and v > .5 else 'yellow' if v > .55 and s > .44 else 'beige' if v > .6 else 'green' if h > 56 else 'brown'
    if h < 165:
        return 'green' if s > (.16 if v > .45 else .24) else 'grey' if v > .3 else 'black'
    if h < 255:
        return 'blue' if s > .24 else 'grey' if v > .3 else 'black'
    if h < 295:
        return 'purple'
    return 'pink' if v > .55 else 'purple'


STEPS = 24
NAMES = None


def seen_colours(jpg):
    """[(colour, its part of the thing)], the most first. The background is one colour, with a shadow under the thing."""
    global NAMES
    if NAMES is None:
        grid = [(i + .5) / STEPS for i in range(STEPS)]
        NAMES = np.array([[[VALUES['colour'].index(colour_name(r, g, b)) for b in grid] for g in grid] for r in grid])
    a = np.asarray(Image.open(io.BytesIO(jpg)).convert('RGB'), float)
    part = (a @ BACK) / (BACK @ BACK)  # how bright the background would have to be here
    away = np.abs(a - part[..., None] * BACK).max(2)
    seen = (away > 9) | (part > 1.25)
    if seen.sum() < 150:  # nearly as dark as the background
        seen = np.abs(a - BACK).max(2) > 12
    # Without the edge, where thing and background are mixed.
    inner = seen.copy()
    for axis in (0, 1):
        for step in (-1, 1):
            inner &= np.roll(seen, step, axis)
    if inner.sum() > 120:
        seen = inner
    if not seen.any():
        return []
    p = np.minimum(a[seen] / 255 * STEPS, STEPS - 1).astype(int)
    count = np.bincount(NAMES[p[:, 0], p[:, 1], p[:, 2]], minlength=len(VALUES['colour']))
    return sorted(((VALUES['colour'][n], c / count.sum()) for n, c in enumerate(count) if c), key=lambda x: -x[1])


def alike(a, b):
    return a == b or {a, b} in ALIKE


def colours(row, kind, category, material, jpg):
    # "Photo, blue sea": those are colours of the picture and count; a colour of a small part doesn't come first.
    found, parts = named_colours(row['name'])
    seen, named = seen_colours(jpg) if jpg else [], bool(found or parts)
    if not found and (kind == 'drinking glass' or material == 'glass' and re.search(r'\bglass\b|\bclear\b', row['name'], re.I) and kind not in ('table', 'coffee table')):
        found = ['clear']
    if not found and category == 'nature' and kind in ('tree', 'bush', 'plant', 'grass', 'leaves', 'flower'):
        # Leaves in the shade are nearly grey, and seldom that in a garden.
        found = ['brown' if re.search(r'bare|dead|dry|brown|fallen|leaves$|stump', row['name'], re.I) else 'green']
    if not found and seen and re.search(r'\bcolours\b|\bbright\b', row['name']):
        found = [c for c, part in seen if c not in ('grey', 'black', 'white', 'beige', 'brown') and part > .05][:2]
    if not found and seen:
        main = seen[0][0]
        if main == 'orange' and material in ('wood', 'wicker') or main in ('beige', 'orange') and kind == 'box' and material == 'cardboard':
            main = 'brown'  # nobody calls that orange
        elif main == 'grey' and kind in ('toilet', 'sink', 'bath') and material == 'ceramic':
            main = 'white'  # in the shade
        found = [main]
    found += [c for c in parts if c not in found]
    if category == 'nature' and kind == 'plant' and 'green' not in found and not re.search(r'dead|dry|wilted|bare', row['name'], re.I):
        found = found[:1] + ['green']  # only the pot is in the name
    if not named and category != 'lighting' and len(found) == 1 and found[0] in ('grey', 'black', 'white', 'beige', 'brown'):
        # A bright colour stands out, also when most of it is grey.
        found += [c for c, part in seen if c in BRIGHT and part > .13 and not (c == 'orange' and material in ('wood', 'cardboard', 'wicker')) and {c, found[0]} not in ({'orange', 'brown'}, {'orange', 'beige'}, {'yellow', 'beige'}, {'pink', 'beige'}, {'pink', 'brown'}, {'purple', 'brown'}, {'red', 'brown'}, {'green', 'brown'}, {'yellow', 'brown'})][:1]
    for colour, part in seen:
        if len(found) < 2 and part > .27 and not (colour == 'orange' and material in ('wood', 'cardboard', 'wicker')) and not any(alike(colour, f) for f in found):
            found.append(colour)
    return found[:1] if found == ['clear', 'black'] else found[:2]  # the background shows through glass


# ── The other kinds ─────────────────────────────────────────────────────────

MATERIAL = [(r'cardboard', 'cardboard'), (r'wicker', 'wicker'), (r'leather', 'leather'), (r'plastic', 'plastic'), (r'concrete', 'concrete'), (r'stone|marble', 'stone'), (r'velvet|fur|knit(ted)?|cloth', 'fabric'), (r'porcelain', 'ceramic'),
            (r'steel|metal|iron|brass|silver|copper|bronze|wire', 'metal'), (r'wood(en)?|plywood|pine|oak|bamboo|log', 'wood'), (r'glass', 'glass'), (r'paper(?! clip)', 'paper')]
PLACE = dict(Floor='floor', Top='on top', Wall='wall', Ceiling='ceiling')
# Small, but nobody puts them on a table.
ON_FLOOR = {'shoes', 'mat', 'rug', 'bucket', 'pet bowl', 'litter box', 'cleaning tool', 'leaves', 'rock', 'log', 'grass', 'puddle', 'rubble', 'bin bag', 'bin', 'pet food', 'wheel', 'weights', 'ladder', 'planks', 'campfire', 'trap', 'paving', 'toilet brush',
            'umbrella stand', 'dust sheet', 'firewood', 'crate', 'barrel', 'gym equipment', 'pest control', 'fence', 'sleeping bag', 'garden tool', 'fireplace tool', 'pipe', 'umbrella', 'walking stick', 'tree', 'bush'}
SEATS = {'chair', 'armchair', 'sofa', 'stool', 'bench', 'footstool'}
STORAGE = {'shelf', 'cabinet', 'wall cabinet', 'display cabinet', 'bookcase', 'wardrobe', 'drawers', 'dresser', 'sideboard', 'chest', 'locker', 'box', 'storage box', 'crate', 'basket', 'suitcase', 'bag', 'tv stand', 'wine rack', 'kitchen counter', 'fridge',
           'toolbox', 'food box', 'safe', 'clothes rail', 'bedside table', 'jewellery box', 'trolley', 'cool box'}
WATER = {'sink', 'toilet', 'bath', 'shower', 'tap', 'fountain', 'water cooler'}
NATURE = {'nature', 'food', 'pet'}
SPOOKY = re.compile(r'creepy|blood|\bwitch|tarot|crystal ball|\bskull\b|bear trap|old mask|dead man|tarantula|mannequin|morgue|embalming|restraint|demon|deogen|bone saw|red stains|dressmaker|canopic|halberd|cross, very|devil|smashed|wooden hand$', re.I)
ANTIQUE = re.compile(r'antique|carved|chesterfield|four-poster|grandfather|candelabr|candlestick|chandelier|persian|copper kettle|brass|banker|ornate|\burn\b|typewriter|travel trunk|doctor.s bag|high cistern|bath on feet|spyglass|library card|wax seal|with crest|tiled stove|brick oven'
                     r'|sculpture|marble head|wing chair|leather books|old book|teapot, cream|old painting|old photo|gold frame|old framed|fringe|canopic|relic|zither|bust|mantel clock', re.I)
RETRO = re.compile(r'retro|jukebox|arcade|diner|\bold (tv|computer|monitor|telephone|fridge|pc)\b|telephone|video (tape|recorder)|lava lamp|four-track|cassette|record\b|records|radio|mr sprinkle|cosmic|milkshake|dictaphone|soda crate|, old, beige|computer tower, old|old, beige|computer case, beige', re.I)
SEASIDE = re.compile(r'\bsea\b|\bshell\b(?! chair)|anchor|lighthouse|\bship|fishing|life ring|canoe|\boar\b|\bboat|pirate|beach|sail|glass float|mussel|\bwaves\b|net with ropes', re.I)
RUSTIC = re.compile(r'^log\b|\blogs?\b.*\b(bed|sofa|armchair|table|stool)|rough wood|rustic|firewood|deer head|wood burner|wicker|butter churn|farm|pitchfork|wooden crate|pallet|stoneware|string of (garlic|onion|chil)|dried (mint|rosemary)|jar of (apri|beans|carrots|peach|pepper|tomat|beet)|slatted|fur rug|lodge', re.I)
MODERN = re.compile(r'flat tv|laptop|tablet computer|smartphone|mobile phone|computer monitor|modern|gaming|game con|air fryer|american, 2|robot|all-in-one|computer, black|wireless|electric toothbrush|espresso|glass hob|headphones', re.I)
INDUSTRIAL = re.compile(r'\bsteel\b|oil drum|gas (bottle|cylinder)|fluorescent|storage rack|metal desk|filing cabinet|air duct|pipe|boiler|caged|cog|workshop|pigeonhole|electricity|barbed|siren|filing|locker|dumpster', re.I)
BROKEN = re.compile(r'\bbroken\b|damaged|\btorn\b|cracked|smashed|shards|missing|fence with a hole|crushed|dented|(?<!coca )fallen (off|over)|falling apart|crooked shade|boarded|door off|no doors?\b|crooked doors|rubble|hangs down|without glass|shade (fallen|beside)|no hands', re.I)
DIRTY = re.compile(r'dirty|mould|stain|rotten|dusty|blood|rust|mossy|bloody|splatter|spill|paint\b.*cloth|left on it|food on it|used, open|rubbish bag', re.I)
WORN = re.compile(r'\bold\b|worn|faded|curled|\bdead\b|burnt|wavy|wilted|bent|scratche[ds]|used|dry\b|crumpled|untidy|messy', re.I)
PLAIN = {'nature'}  # clean or not says nothing here
# Where the maps of the game are: what a house has there belongs to that place.
WHERE = {'Nells_Diner': 'restaurant', 'Prison': 'prison', 'Sunny_Meadows': 'hospital', 'Brownstone_High_School': 'classroom'}
# The room in the path of the original; only for what stands in any room.
ROOMS = [(r'Kid|Child|Nursery|Princess|SpaceRoom|Boys Bedroom|Girls Bedroom|TwinBedroom', 'kids room'), (r'Bathroom|Toilet|EnSuite', 'bathroom'), (r'Kitchen|TeaRoom|Scullery|Bakehouse|Dairy|Food Store', 'kitchen'), (r'Dining', 'dining room'),
         (r'Attic', 'attic'), (r'Bedroom', 'bedroom'), (r'Living|TrophyRoom|BasementTV', 'living room'), (r'Garage|Maintenance', 'garage'), (r'Office|Study', 'office'), (r'Library', 'library'), (r'Foyer|Hallway|Entrance|Corridor', 'hallway'),
         (r'ArtistStudio|HobbyRoom|GamerRoom|Games|Seamstress', 'hobby room'), (r'Gym|Basketball', 'gym'), (r'Utility|Laundry|Whitegoods', 'laundry'), (r'Basement', 'basement'), (r'Garden|Exterior|Porch|Courtyard', 'garden')]
ANYWHERE = {'cushion', 'curtain', 'rug', 'lamp', 'floor lamp', 'ceiling light', 'wall lamp', 'picture', 'painting', 'photo', 'poster', 'side table', 'chair', 'armchair', 'sofa', 'stool', 'shelf', 'box', 'storage box', 'basket', 'mirror', 'vase', 'plant', 'clock', 'radiator',
            'window', 'cabinet', 'books', 'book', 'footstool', 'blind', 'bench', 'bedding', 'bin', 'drawers', 'desk', 'table', 'pillar', 'bookcase', 'ornament', 'sculpture', 'candle', 'tv', 'crate', 'fan', 'tissues'}


def lent():
    """The things that work with the scripts of another one."""
    text = open(DATA + '/Works.cs', encoding='utf8').read()
    does = {i: d for _, d, ids in re.findall(r'Add\("([\w-]+)", "(\w+)", ([^)]*)\)', text) for i in re.findall(r'"([\w-]+)"', ids)}
    return {**does, **{i: 'sink' for i in ('bath', 'bath-3', 'bath-4', 'bath-5', 'bathroom-sink-3', 'metal-table-2')}, **{i: 'screen' for i in re.findall(r'"([\w-]+)"', re.search(r'Screens = new[^{]*\{(.*?)\};', text, re.S).group(1))}}


def first(tests, text):
    return next((v for w, v in tests if re.search(rf'\b(?:{w})\b', text, re.I)), None)


def tags_of(row, rules, works, materials, jpg):
    name, pack, group = row['name'], row['pack'], row['group']
    kind, category, rooms, material = rule_for(rules, row)
    stuff = ' '.join(materials)
    t = dict(type=[kind], category=[category])

    # A material in the name counts, unless it says what is on it ("with glass door") or in it.
    if category not in ('nature', 'food') and kind not in ('paint', 'pen', 'glass bottle', 'medicine', 'photo', 'painting', 'picture', 'poster', 'jar', 'sauce', 'books', 'book', 'curtain', 'body', 'animal'):
        said = first(MATERIAL, re.sub(r'\bwith (?!wood|steel)[^,]*|\b(steel|wood(en)?|glass) (feet|foot|legs|top|grip|lid|handle|posts|frame|shelf|sugar)\b|, for .*|sheet of paper|(paper|toilet|plywood) (towel|roll|weight).*|glass (float|cake|dome)(?=x)', ' ', name))
        material = said or ('wicker' if re.search('wicker', stuff, re.I) else material)
    if material:
        t['material'] = [material]
    t['colour'] = colours(row, kind, category, material, jpg)

    rooms = list(rooms)
    if rooms and category in ('furniture', 'textile', 'lighting', 'decoration', 'reading', 'container', 'building', 'appliance') and group not in ('Garden', 'Outside', 'Camping'):
        there = first([(rf'[^/]*(?:{w})[^/]*', r) for w, r in ROOMS], row['path'].rsplit('/', 1)[0])
        if pack in WHERE and category in ('furniture', 'lighting', 'building') and WHERE[pack] not in rooms and kind not in ('sink', 'toilet', 'shower', 'fireplace', 'towel rail', 'wall cabinet', 'cooker', 'step stool'):
            rooms = [WHERE[pack], rooms[0]] if rooms[0] in ('living room', 'dining room', 'bedroom', 'hallway') and kind != 'bed' else [rooms[0], WHERE[pack]]
        elif there and kind in ANYWHERE and there not in rooms and there not in ('garden', 'bathroom', 'gym', 'basement') and pack not in WHERE:
            rooms = [there, rooms[0]] if there == 'kids room' else [rooms[0], there]
    t['room'] = rooms[:2]

    about = category in ('furniture', 'lighting', 'decoration', 'textile')
    style = 'spooky' if SPOOKY.search(name) else 'seaside' if SEASIDE.search(name) else 'antique' if ANTIQUE.search(name) else 'retro' if RETRO.search(name) else 'rustic' if RUSTIC.search(name) else 'modern' if MODERN.search(name) else 'industrial' if INDUSTRIAL.search(name) and category not in ('kitchenware', 'food') else None
    if style is None and about:
        if pack in ('Bleasdale_Farmhouse', 'Grafton_Farmhouse') and category != 'textile' and kind not in ('photo', 'picture'):
            style = 'antique'
        elif pack == 'Nells_Diner' and category == 'furniture' and rooms[:1] == ['restaurant']:
            style = 'industrial' if INDUSTRIAL.search(name) or kind in ('trolley', 'tv stand') else 'retro'
        elif pack == 'Maple_Lodge_Campsite' and category == 'furniture' and material == 'wood':
            style = 'rustic'
        elif pack == 'Edgefield_Street_House' and category in ('furniture', 'lighting') and not WORN.search(name):
            style = 'modern'
        elif pack in ('Prison', 'Sunny_Meadows') and category == 'furniture' and material == 'metal':
            style = 'industrial'
    if style and category != 'nature':
        t['style'] = [style]

    t['condition'] = ['broken' if BROKEN.search(name) else 'dirty' if DIRTY.search(name) else 'worn' if WORN.search(name) else 'dirty' if category != 'outdoor' and re.search(r'(?<!Vase2)(?<!Ruler )Dirty\b(?! Water)', stuff) else
                      'worn' if pack in ('Grafton_Farmhouse', 'Sunny_Meadows') and category in ('furniture', 'lighting', 'textile', 'building') and kind != 'candle' or kind == 'fence' and re.search('Dirty', stuff) else 'clean']
    if category in PLAIN and t['condition'] == ['clean']:
        del t['condition']
    t['place'] = ['floor' if row['stands'] == 'Top' and kind in ON_FLOOR else PLACE[row['stands']]]

    does, use = works.get(row['id']), []
    if 'h' in row['flags']: use.append('hiding')
    if kind in SEATS and 'folded' not in name: use.append('seat')
    if category == 'lighting' and kind != 'sign' or does == 'candle' or kind == 'lamp' or re.search('with lamp', name): use.append('light')
    if does == 'open': use.append('opens')
    if kind in WATER and (does or kind in ('tap', 'fountain', 'water cooler')) or does in ('sink', 'flush'): use.append('water')
    if does in ('use', 'screen', 'hum', 'robot') and 'water' not in use: use.append('sound')
    if kind in STORAGE: use.append('storage')
    if 'p' in row['flags'] or does == 'take': use.append('pickup')
    if does == 'switch' and 'light' not in use and category in ('electronics', 'appliance'): use.append('sound')
    if use: t['use'] = use[:2]
    return t


def clear_style(row, t):
    """A style for what had none, only where the map or room says it plainly. It never takes the place of another tag."""
    if t.get('style') or sum(map(len, t.values())) >= MOST: return
    pack, path, category = row['pack'], row['path'], t['category'][0]
    material, condition = t.get('material', [''])[0], t.get('condition', [''])[0]
    if pack == 'Sunny_Meadows' and condition in ('dirty', 'broken') and category in ('furniture', 'medical', 'textile', 'lighting', 'decoration', 'building', 'container', 'appliance', 'cleaning'):
        t['style'] = ['spooky']  # an asylum that was left
    elif pack == 'Prison' and material in ('metal', 'concrete') and category in ('furniture', 'lighting', 'building', 'container'):
        t['style'] = ['industrial']
    elif pack in ('Bleasdale_Farmhouse', 'Grafton_Farmhouse') and material in ('wood', 'wicker', 'stone') and category in ('kitchenware', 'container', 'building', 'outdoor') and not re.search('plywood|shavings', row['name'], re.I):
        t['style'] = ['rustic']
    elif pack in ('Maple_Lodge_Campsite', 'Camp_Woodwind') and material == 'wood' and category in ('building', 'outdoor', 'decoration', 'camping', 'container'):
        t['style'] = ['rustic']
    elif pack == 'Nells_Diner' and 'Dining Area' in path and re.search(r'^framed|^road sign|^number plate|dispenser|drinking straw|cake|cream jug|ashtray', row['name'], re.I):
        t['style'] = ['retro']


def capped(t):
    """No more than 10: what is missed least goes first."""
    for kind in ('colour', 'style', 'use', 'room'):
        if sum(map(len, t.values())) > MOST and len(t.get(kind, [])) > (kind != 'style'):
            t[kind] = t[kind][:-1]
    return t


def assets():
    rows = [r for f in ('catalog', 'hiding', 'outside') for r in table(f'{DATA}/{f}.tsv')]
    # Made by the mod itself: Data/Stairs.cs and Data/Barrier.cs.
    for one, name in (('stairs-straight', 'Stairs, straight'), ('stairs-turn', 'Stairs with a turn'), ('stairs-half', 'Stairs that turn back'), ('barrier', 'Invisible wall')):
        rows.append(dict(id=one, name=name, group='Building parts', pack='', path='', flags='', stands='Floor', views='0'))
    return rows


def make():
    rules, pics = read_rules(), pictures()
    works = {r['id']: r['does'] for r in table(DATA + '/works.tsv')} | lent()
    materials = {r['id']: r['materials'].split('|') for r in table(HERE + '/tags-materials.tsv')}
    fixes = {}
    for r in table(HERE + '/tags-fixes.tsv'):
        fixes.setdefault(r['id'], []).append((r['kind'], [v for v in r['tags'].split(',') if v]))
    types = {k for g in rules.values() for _, _, k, *_ in g}
    known = dict(VALUES, type=types, category={c for g in rules.values() for _, _, _, c, *_ in g})
    rows, out, fixed = assets(), {}, {(i, kind) for i, all_ in fixes.items() for kind, _ in all_}
    strange = [f"{r['id']}: {r['name']} ({r['group']})" for r in rows if rule_for(rules, r) is None]
    if strange: raise SystemExit('no rule in tags-rules.txt for:\n' + '\n'.join(strange))
    for r in rows:
        t = tags_of(r, rules, works, materials.get(r['id'], []), pics.get(r['id']))
        for kind, tags in fixes.pop(r['id'], []):
            t[kind] = tags
        t = capped({k: v for k, v in t.items() if v})
        if (r['id'], 'style') not in fixed: clear_style(r, t)
        for k, v in t.items():
            if not set(v) <= set(known[k]): raise SystemExit(f"{r['id']}: unknown {k} {v}")
        if sum(map(len, t.values())) > MOST: raise SystemExit(f"{r['id']}: more than {MOST} tags")
        out[r['id']] = t
    if fixes: raise SystemExit(f'in tags-fixes.tsv but not an asset: {sorted(fixes)}')
    twice = [(a, b, set(known[a]) & set(known[b])) for n, a in enumerate(KINDS) for b in KINDS[n + 1:] if set(known[a]) & set(known[b])]
    if twice: raise SystemExit(f'the same word in two kinds: {twice}')
    return rows, out, pics


def write_materials():
    from index_paths import SHARE
    from index_scene import Scene
    file = HERE + '/tags-materials.tsv'
    have = {r['id']: r['materials'] for r in table(file)} if os.path.exists(file) else {}
    todo = {}
    for one, piece in json.load(open(SHARE + '/pieces.json', encoding='utf8')).items():
        if one not in have: todo.setdefault(piece['level'], {})[one] = piece
    for level, pieces in sorted(todo.items()):
        scene = Scene(level)
        for one, piece in pieces.items():
            names = {}
            for n in piece.get('renderers', []):
                for r in [n] if n in scene.renderers else scene.of.get(n, []):
                    names.update((str(scene.materials.get(m)), 1) for m in scene.renderers[r]['materials'] if m)
            have[one] = '|'.join(names)
    with open(file, 'w', encoding='utf8', newline='') as f:
        f.write('id\tmaterials\n' + ''.join(f'{k}\t{v}\n' for k, v in sorted(have.items())))
    print(sum(map(len, todo.values())), 'read')


# ── To look at ──────────────────────────────────────────────────────────────

def sheets(folder, wanted):
    rows, out, pics = make()
    os.makedirs(folder, exist_ok=True)
    font = ImageFont.truetype('C:/Windows/Fonts/arial.ttf', 11)
    def sheet(name, some, every):
        across, w, h = (14, 112, 112) if not every else (8, 176, 200)
        for page in range(0, len(some), across * (9 if not every else 6)):
            part = some[page:page + across * (9 if not every else 6)]
            image = Image.new('RGB', (across * w, (len(part) + across - 1) // across * h), (12, 13, 18))
            d = ImageDraw.Draw(image)
            for n, r in enumerate(part):
                x, y = n % across * w, n // across * h
                if r['id'] in pics: image.paste(Image.open(io.BytesIO(pics[r['id']])).resize((96, 96)), (x, y))
                if not every: d.text((x, y + 97), r['id'][:20], (255, 255, 160), font); continue
                t = out[r['id']]
                lines = [r['id'], r['name'][:32], ', '.join(t['type'] + t['category']), 'c: ' + ', '.join(t.get('colour', [])), 'r: ' + ', '.join(t.get('room', [])), ', '.join(t.get('material', []) + t.get('style', []) + t.get('condition', [])), ', '.join(t['place'] + t.get('use', []))]
                for k, line in enumerate(lines): d.text((x, y + 97 + k * 14), line[:32], (255, 255, 160) if not k else (210, 210, 220), font)
            file = f"{folder}/{name.replace(' ', '_')}_{page // (across * (9 if not every else 6)) + 1:02}.png"
            image.save(file)
            print(file, len(part))
    for w in wanted:
        kind, value = w.split('=')
        if kind == 'random':
            pool = sorted(rows, key=lambda r: (r['group'], r['id']))
            sheet('random', sorted(random.Random(int(value) * 7 + 1).sample(pool, int(value)), key=lambda r: r['group']), True)
        elif kind in ('group', 'pack'): sheet(value, [r for r in rows if r[kind] == value], True)
        else: sheet(f'{kind}_{value}', [r for r in rows if value in out[r['id']].get(kind, [])], False)


if __name__ == '__main__':
    if sys.argv[1:2] == ['materials']:
        sys.path.insert(0, HERE)
        write_materials()
    if sys.argv[1:2] == ['sheets']:
        sheets(sys.argv[2], sys.argv[3:])
        raise SystemExit
    rows, out, _ = make()
    with open(DATA + '/tags.tsv', 'w', encoding='utf8', newline='') as f:
        f.write('\t'.join(('id',) + KINDS) + '\n')
        for r in rows:
            f.write('\t'.join([r['id']] + [','.join(out[r['id']].get(k, [])) for k in KINDS]) + '\n')
    print(len(rows), 'assets,', sum(len(v) for t in out.values() for v in t.values()), 'tags')
    for k in KINDS:
        count = {}
        for t in out.values():
            for v in t.get(k, ['(none)']): count[v] = count.get(v, 0) + 1
        print(f'{k} ({len(count)}):', ', '.join(f'{v} {n}' for v, n in sorted(count.items(), key=lambda x: -x[1])))
