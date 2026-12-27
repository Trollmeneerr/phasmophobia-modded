"""Draws maps with the game's real models, to judge a room or a house by eye.

python -X utf8 -I house.py <map.json> [more maps] <out.png or folder> [--room name] [--view iso|top] [--size 1400x1000]
                           [--labels] [--yaw 25] [--pitch 50] [--catalog file.tsv] [--pieces pieces.json]
Several maps in one call are much faster than one call each (starting takes the time); then the last argument is a folder.
iso     seen from the south-west and above. Walls that have a room behind them are cut low, so that you can look inside
top     straight from above
--room  only that room (the name as in the map; "all" makes a picture of every room: <map>_<room>.png)
--labels  the asset's id at each item
Door gaps have a coloured sill: orange = door, green = door to outside, blue = open passage, purple = closet (with the
space it takes behind the wall). The yellow box on a wall is the breaker. An item that isn't in the catalogue is a red block.
The compass shows north. Models come from a cache; what isn't in it yet is taken out of the game first, which takes seconds.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import argparse, json, time
import numpy as np
from PIL import Image, ImageDraw, ImageFont
import pictures, render_models as models

HALF, HEIGHT, DOOR, LOW = .1, 2.5, 2.1, .3
WIDTH = dict(door=.98, passage=1.6, closet=.78, breaker=.6)
SILLS = dict(door=(.85, .4, .1), outside=(.2, .7, .25), passage=(.2, .45, .9), closet=(.55, .25, .75), breaker=(.95, .8, .1), unknown=(.9, .05, .05), cut=(.05, .05, .06), step=(.42, .27, .16))


# ── The building: the same as Layout.cs ──

def same(a, b): return abs(a - b) < .01


class Room:
    def __init__(s, d):
        s.name, s.x, s.z, s.w, s.d = d.get('name', 'Room'), d['x'], d['z'], d.get('width', 4), d.get('depth', 4)
        s.e, s.n = s.x + s.w, s.z + s.d
        s.wall, s.ground = d.get('wall', 'offwhite'), d.get('ground', 'wood')

        s.own = d.get('sides') or [None] * 4

    def side(s, along, out): return s.own[(1 if out > 0 else 3) if along else (0 if out > 0 else 2)] or s.wall
    def edges(s): return (True, s.x, s.z, s.n, -1), (True, s.e, s.z, s.n, 1), (False, s.z, s.x, s.e, -1), (False, s.n, s.x, s.e, 1)
    def contains(s, x, z): return s.x < x < s.e and s.z < z < s.n


def sides(rooms, p):
    """The rooms west or south, and east or north of a door."""
    at, line = (p['z'], p['x']) if p.get('alongZ') else (p['x'], p['z'])
    reach = WIDTH[p['kind']] / 2 + (0 if p['kind'] == 'breaker' else HALF)
    def side(high):
        for r in rooms:
            edge, a, b = ((r.x if high else r.e), r.z, r.n) if p.get('alongZ') else ((r.z if high else r.n), r.x, r.e)
            if same(edge, line) and a <= at - reach + .01 and b >= at + reach - .01: return r
    return side(False), side(True)


def blocks(rooms, parts):
    """(x0, y0, z0, x1, y1, z1, look) of every floor and wall."""
    made = []
    def taken(x0, z0, x1, z1): return any(r.x < x1 - .01 and x0 < r.e - .01 and r.z < z1 - .01 and z0 < r.n - .01 for r in rooms)
    def strip(look, along, line, side, start, end):
        l0 = line - HALF if side < 0 else line
        cuts, at = [], start
        for p in sorted((p for p in parts if p['kind'] != 'breaker' and bool(p.get('alongZ')) == along and same(p['x'] if along else p['z'], line) and any(sides(rooms, p))), key=lambda p: p['z'] if along else p['x']):
            middle = p['z'] if along else p['x']
            a, b = middle - WIDTH[p['kind']] / 2, middle + WIDTH[p['kind']] / 2
            if a < start - .01 or b > end + .01: continue
            cuts += [(at, a, 0), (a, b, DOOR)]
            at = b
        for a, b, low in cuts + [(at, end, 0)]:
            if b - a < .01: continue
            made.append((l0, low, a, l0 + HALF, HEIGHT, b, look) if along else (a, low, l0, b, HEIGHT, l0 + HALF, look))
    for r in rooms:
        made.append((r.x, -.1, r.z, r.e, 0, r.n, 'floor ' + r.ground))
        for along, line, a, b, out in r.edges():
            strip(r.side(along, out), along, line, -out, a, b)
            free = [(a, b)]  # the outer half, where no other room makes it
            for o in rooms:
                if not same((o.x if out > 0 else o.e) if along else (o.z if out > 0 else o.n), line): continue
                c, d = (o.z, o.n) if along else (o.x, o.e)
                free = [q for f in free for q in {(f[0], min(f[1], c)), (max(f[0], d), f[1])} if q[1] - q[0] > .01]
            for start, end in free:
                if not along:  # these fill the corners too
                    z0 = line - HALF if out < 0 else line
                    if not taken(start - HALF, z0, start, z0 + HALF): start -= HALF
                    if not taken(end, z0, end + HALF, z0 + HALF): end += HALF
                strip(r.side(along, out), along, line, out, start, end)
    return made


def cut(rooms, made, yaw, top):
    """Walls between the camera and a room only stay as a low edge."""
    look = np.sin(np.radians(yaw)), np.cos(np.radians(yaw))
    for b in made:
        if b[6].startswith('floor'): yield b; continue
        along = b[3] - b[0] < HALF + .001
        way = look[0] if along else look[1]
        x, z = (b[0] + b[3]) / 2 + (.3 * np.sign(way) if along else 0), (b[2] + b[5]) / 2 + (0 if along else .3 * np.sign(way))
        if top or abs(way) > .3 and any(r.contains(x, z) for r in rooms):
            if b[1] < LOW: yield (*b[:4], LOW, *b[5:])
        else: yield b


# ── More floors: they are laid out beside each other ──

STOREY = 2.7
HALFWAY = STOREY * 7 / 15
# As Stairs.cs: pieces (x0, z0, x1, z1, way, from, to, steps) and holes in the floor above
STAIRS = {
    'stairs-straight': ([(-.8, -1.91, .8, 2, 0, 0, STOREY, 15)], [(-.8, -1.4, .8, 2)]),
    'stairs-turn': ([(-1.8, -1.7, -.3, .2, 0, 0, HALFWAY, 7), (-1.8, .2, -.3, 1.7, 1, HALFWAY, HALFWAY, 0), (-.3, .2, 1.8, 1.7, 1, HALFWAY, STOREY, 8)], [(-1.8, -1.35, -.3, .2), (-1.8, .2, 1.8, 1.7)]),
    'stairs-half': ([(-1.6, -1.7, 0, .2, 0, 0, HALFWAY, 7), (-1.6, .2, 1.6, 1.7, 1, HALFWAY, HALFWAY, 0), (0, -1.7, 1.6, .2, 2, HALFWAY, STOREY, 8)], [(-1.6, -1.35, 0, 1.7), (0, -1.7, 1.6, 1.7)]),
}


def stair_boxes(item, up):
    """Boxes of the steps, or of the holes where they come up."""
    quarters, mirror = round((item.get('angle') or 0) / 90) % 4, item.get('mirror')
    def place(x0, z0, x1, z1):
        if mirror: x0, x1 = -x1, -x0
        x0, z0, x1, z1 = ((x0, z0, x1, z1), (z0, -x1, z1, -x0), (-x1, -z1, -x0, -z0), (-z1, x0, -z0, x1))[quarters]
        return item['x'] + x0, item['z'] + z0, item['x'] + x1, item['z'] + z1
    flights, holes = STAIRS[item['asset']]
    if up: return [(x0, .012, z0, x1, .02, z1) for x0, z0, x1, z1 in (place(*h) for h in holes)]
    made = []
    for x0, z0, x1, z1, way, low, high, steps in flights:
        for n in range(max(steps, 1)):
            a, b, y = n / max(steps, 1), (n + 1) / max(steps, 1), low + (n + 1) / max(steps, 1) * (high - low)
            piece = {0: (x0, z0 + (z1 - z0) * a, x1, z0 + (z1 - z0) * b), 1: (x0 + (x1 - x0) * a, z0, x0 + (x1 - x0) * b, z1), 2: (x0, z1 - (z1 - z0) * b, x1, z1 - (z1 - z0) * a)}[way]
            p = place(*piece)
            made.append((p[0], 0, p[1], p[2], y, p[3]))
    return made


def lay_out(map):
    """The same map with all floors on the ground, two in a row, the lowest at the front; and the boxes of the stairs."""
    on = lambda d: d.get('floor') or 0
    floors, rooms = sorted({on(r) for r in map['rooms']}), map['rooms']
    if len(floors) < 2: return map, []
    wide = max(r['x'] + r.get('width', 4) for r in rooms) - min(r['x'] for r in rooms) + 1.6
    deep = max(r['z'] + r.get('depth', 4) for r in rooms) - min(r['z'] for r in rooms) + 1.6
    moved = {f: ((n % 2) * wide, (n // 2) * deep) for n, f in enumerate(floors)}
    def put(d, floor): return {**d, 'x': d['x'] + moved[floor][0], 'z': d['z'] + moved[floor][1]}
    flat, stairs = {k: [put(d, on(d)) for d in map.get(k, []) if d.get('asset') not in STAIRS] for k in ('rooms', 'wallParts', 'items')}, []
    for i in map['items']:
        if i['asset'] not in STAIRS: continue
        stairs += [(b, False) for b in stair_boxes(put(i, on(i)), False)]
        if on(i) + 1 in moved: stairs += [(b, True) for b in stair_boxes(put(i, on(i) + 1), True)]
    return {**map, **flat}, stairs


# ── Drawing ──

def box_mesh(b, per_metre=.5):
    """As Boxes.cs: textured per metre, by its place in the world."""
    lo, hi = np.array(b[:3], float), np.array(b[3:6], float)
    size, middle = hi - lo, (hi + lo) / 2
    pos, nrm, uv, idx = [], [], [], []
    for n in np.array([(0, 1, 0), (0, -1, 0), (-1, 0, 0), (1, 0, 0), (0, 0, 1), (0, 0, -1)], float):
        up = np.array((0, 0, 1.) if n[1] else (0, 1., 0))
        right = np.cross(n, up)
        w, t = abs(right @ size), abs(up @ size)
        for x, y in ((-1, -1), (-1, 1), (1, 1), (1, -1)):
            point = middle + n * size / 2 + right * x * w / 2 + up * y * t / 2
            pos.append(point)
            nrm.append(n * 127)
            uv.append((right @ point * per_metre, up @ point * per_metre))
        k = len(pos) - 4
        idx += [k, k + 1, k + 2, k, k + 2, k + 3]
    return np.array(pos, 'f4'), np.array(nrm, 'i1'), np.array(uv, 'f4'), np.array(idx, 'u4')


def plain(color): return dict(color=[*color, 1], blend=False, clip=False, tex={}, st=[1, 1, 0, 0], smooth=.3, metal=0, plain=True)


def looks(wanted):
    """The game's materials for these walls and floors, (kind, id), by the names that blocks() gives them."""
    import looks as table
    mark, made = f'looks {models.VERSION}', {}
    for level in sorted({l[4] for l in table.LOOKS if l[:2] in wanted}):
        rows, name = [l for l in table.LOOKS if l[4] == level], f'_looks{level}'
        if models.load(name, True) != mark:
            scene = models.Scene(level)
            found = table.seen(scene, {l[5] for l in rows})
            parts = [dict(first=0, count=0, look=k, material=scene.read_material(o)) for k, o in found.items()]
            models.save(name, dict(pos=np.zeros((3, 3)), nrm=np.zeros((3, 3)), uv=np.zeros((3, 2)), idx=np.zeros(3), parts=parts), mark)
        found = {p['look']: p['material'] for p in models.load(name)['parts']}
        for kind, id, _, _, _, material, scale, _ in rows:
            if material in found and kind != 'ceiling': made['floor ' + id if kind == 'floor' else id] = {**found[material], 'blend': False, 'clip': False, 'scale': found[material].get('world') or scale}
    return made


class House:
    def __init__(s, catalog, pieces):
        import render
        s.render = render
        s.draw = render.Draw()
        s.catalog, s.pieces = {r['id']: r for r in catalog}, pieces
        s.looks, s.models = {}, {}
        s.plain = {k: plain(c) for k, c in SILLS.items()}

    def fetch(s, maps):
        """Makes sure that every model is there."""
        maps = list(maps)
        rooms = [Room(r) for m in maps for r in m['rooms']]
        s.looks.update(looks({('wall', w) for r in rooms for w in (r.wall, *r.own) if w} | {('floor', r.ground) for r in rooms}))
        ids = {i['asset'] for m in maps for i in m['items']} - set(STAIRS) - set(s.models)
        rows = [s.catalog[i] for i in sorted(ids) if i in s.catalog]
        missing = [r for r in rows if models.load(r['id'], True) != pictures.stamp(r, s.pieces.get(r['id'], {}))]
        if missing: pictures.fill_cache(missing, s.pieces)
        for r in rows:
            model = s.models[r['id']] = models.load(r['id'])
            for p in model['parts'] if model else []: p['material'].setdefault('blend', False); p['material'].setdefault('clip', False)

    def picture(s, map, room=None, view='iso', size=(1400, 1000), labels=False, yaw=25, pitch=50, bare=False):
        """bare: for in the browser, without text and on its background."""
        map, stairs = lay_out(map)
        rooms, parts = [Room(r) for r in map['rooms']], [dict(p, kind=p['kind'].lower()) for p in map.get('wallParts', [])]
        items = map['items']
        if view == 'top': yaw, pitch = 0, 90
        shown = rooms if room is None else [next(r for r in rooms if r.name == room)]
        made = list(cut(shown, blocks(rooms, parts), yaw, view == 'top'))
        solid = []
        for b in made:
            solid.append((b, s.looks.get(b[6], s.plain['cut'])))
            if not b[6].startswith('floor'): solid.append(((b[0], b[4], b[2], b[3], b[4] + .004, b[5]), s.plain['cut']))
        for p in parts: solid += s.part(rooms, p)
        for b, hole in stairs: solid.append((b, s.plain['cut'] if hole else s.plain['step']))
        if room is not None:
            room = shown[0]
            near = lambda x, z: room.x - .15 < x < room.e + .15 and room.z - .15 < z < room.n + .15
            solid = [b for b in solid if near((b[0][0] + b[0][3]) / 2, (b[0][2] + b[0][5]) / 2) and (b[0][3] - b[0][0] < room.w + .3 and b[0][5] - b[0][2] < room.d + .3)]
            items = [i for i in items if near(i['x'], i['z'])]
        batches = {}
        def add(material, pos, nrm, uv, idx): batches.setdefault(id(material) if material.get('plain') or not material.get('name') else json.dumps(material, sort_keys=True), (material, []))[1].append((pos, nrm, uv, idx))
        for b, material in solid: add(material, *box_mesh(b, material.get('scale', .5)))
        tags = []
        for i in items:
            row, scale, y = s.catalog.get(i['asset']), i.get('size') or 1, i.get('y') or 0
            model = s.models.get(i['asset'])
            tags.append((i['asset'], np.array([i['x'], y + (pictures.number(row['h']) * scale if row else .5) / 2, i['z']])))
            if model is None:
                add(s.plain['unknown'], *box_mesh((i['x'] - .25, y, i['z'] - .25, i['x'] + .25, y + .5, i['z'] + .25)))
                continue
            r = models.turn(i.get('angle') or 0)
            pos = (model['pos'] * scale @ r.T + [i['x'], y, i['z']]).astype('f4')
            nrm = np.round(model['nrm'] @ r.T).astype('i1')
            for p in model['parts']:
                idx = model['idx'][p['first']:p['first'] + p['count']]
                a, b = idx.min(), idx.max() + 1
                add(p['material'], pos[a:b], nrm[a:b], model['uv'][a:b], idx - a)
        arrays, listed, first, vertices = ([], [], [], []), [], 0, 0
        for material, pieces in batches.values():
            groups = [[p] for p in pieces] if material['blend'] else [pieces]  # glass is drawn from far to near
            for group in groups:
                count, at = 0, group[0][0].mean(0)
                for pos, nrm, uv, idx in group:
                    for a, v in zip(arrays, (pos, nrm, uv, idx + vertices)): a.append(v)
                    vertices += len(pos); count += len(idx)
                listed.append((first, count, material, at))
                first += count
        mesh = s.render.Mesh(s.draw, *(np.concatenate(a) for a in arrays), listed)
        s.draw.lights(mesh, models.turn(yaw - 30) @ pictures.KEYLIGHT)
        points = np.array([(x, y, z) for r in shown for x in (r.x - .1, r.e + .1) for z in (r.z - .1, r.n + .1) for y in (0, HEIGHT)])
        aspect = size[0] / size[1]
        matrix, eye, ahead = s.render.look(points, yaw, pitch, .94, 24 if view == 'iso' else 10, aspect)
        image = s.draw.picture(mesh, matrix, eye, ahead, False, size, back=s.render.BACK if bare else (0x5a, 0x66, 0x70), times=4 if bare else 2)
        mesh.free()
        if bare: return image
        s.write(image, matrix, map, shown, tags if labels else [], yaw)
        return image

    def part(s, rooms, p):
        """What shows a door or another thing on a wall."""
        low, high = sides(rooms, p)
        along, w = p.get('alongZ'), WIDTH[p['kind']] / 2
        def block(a0, a1, l0, l1, y0, y1, look):
            x, z = p['x'], p['z']
            return (x + l0, y0, z + a0, x + l1, y1, z + a1) if along else (x + a0, y0, z + l0, x + a1, y1, z + l1), s.plain[look]
        if not low and not high: return [block(-w, w, -.12, .12, 0, 2, 'unknown')]
        if p['kind'] == 'breaker':
            side = 1 if p.get('flip') else -1
            return [block(-.2, .2, *sorted((side * .1, side * .22)), 1.4, 2, 'breaker')]
        kind = 'outside' if p['kind'] == 'door' and not (low and high) else p['kind']
        sill = [block(-w, w, -.12, .12, -.05, .015, kind)]
        if kind == 'closet':
            out = -1 if not low else 1
            sill.append(block(-.8, .8, *sorted((out * .1, out)), -.05, .015, kind))
        return sill

    def write(s, image, matrix, map, rooms, tags, yaw):
        d = ImageDraw.Draw(image, 'RGBA')
        big, small = (ImageFont.truetype('C:/Windows/Fonts/arial.ttf', n) for n in (17, 12))
        def at(p):
            q = matrix @ np.append(p, 1)
            return (q[0] / q[3] + 1) / 2 * image.width, (1 - q[1] / q[3]) / 2 * image.height
        def text(p, words, font, color):
            box = d.textbbox((0, 0), words, font)
            x, y = p[0] - box[2] / 2, p[1] - box[3] / 2
            d.rectangle((x - 2, y - 1, x + box[2] + 2, y + box[3] + 1), (0, 0, 0, 120))
            d.text((x, y), words, color, font)
        for r in rooms: text(at((r.x + r.w / 2, 0, r.z + .3)), f'{r.name} {r.w:g}x{r.d:g}', big, (255, 255, 160))
        for words, p in tags: text(at(p), words, small, (255, 255, 255))
        x, y, a = 40, 44, np.radians(yaw)
        d.line((x + np.sin(a) * 22, y + np.cos(a) * 22, x - np.sin(a) * 22, y - np.cos(a) * 22), (255, 255, 255), 3)
        d.text((x - np.sin(a) * 34 - 6, y - np.cos(a) * 34 - 9), 'N', (255, 120, 120), big)
        d.text((70, 8), map.get('name', ''), (255, 255, 255), big)


def main():
    a = argparse.ArgumentParser(usage=__doc__)
    a.add_argument('files', nargs='+')
    a.add_argument('--room')
    a.add_argument('--view', default='iso', choices=('iso', 'top'))
    a.add_argument('--size', default='1400x1000')
    a.add_argument('--labels', action='store_true')
    a.add_argument('--yaw', type=float, default=25)
    a.add_argument('--pitch', type=float, default=50)
    a.add_argument('--catalog', default=default_file('catalog.tsv') or f'{pictures.DATA}/catalog.tsv')
    a.add_argument('--pieces', default=default_file('pieces.json'))
    a = a.parse_args()
    *files, out = a.files
    if not files: sys.exit(__doc__)
    start = time.time()
    maps = [json.load(open(f, encoding='utf-8-sig')) for f in files]
    for m in maps: m.setdefault('items', []); m.setdefault('rooms', [])
    house = House(pictures.rows(a.catalog), pictures.read_pieces(a.pieces))
    house.fetch(maps)
    folder = not out.lower().endswith('.png')
    if folder: os.makedirs(out, exist_ok=True)
    size = tuple(int(v) for v in a.size.split('x'))
    for f, m in zip(files, maps):
        for room in [r.get('name', 'Room') for r in m['rooms']] if a.room == 'all' else [a.room]:
            name = os.path.splitext(os.path.basename(f))[0] + (f'_{room}'.replace(' ', '_').replace("'", '') if a.room == 'all' else '')
            path = f'{out}/{name}.png' if folder else out
            house.picture(m, room, a.view, size, a.labels, a.yaw, a.pitch).save(path)
            print(path)
    print(f'{time.time() - start:.1f} s')


def default_file(name):
    """In the shared folder the index is next to the tools' folder; until it is there, an older copy between them."""
    return next((p for p in (f'{models.HERE}/../{name}', f'{models.HERE}/{name}') if os.path.exists(p)), None)


if __name__ == '__main__': main()
