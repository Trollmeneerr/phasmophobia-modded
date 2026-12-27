"""A few straight boxes per thing, for what players and the ghost bump into: Data/boxes.tsv.

python -X utf8 -I index_boxes.py [--only id,id] [--sheet folder]
The game's own colliders follow every edge of a model, and a player gets stuck behind those. The boxes are solid down to the floor,
their outsides are in line, and only the places where things can stand (the shelves of the catalogue) stay open.
--sheet  draws them from above and from the front, over the model
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import argparse
import re
import numpy as np
from concurrent.futures import ProcessPoolExecutor

DATA = os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../Data')
CELL, MOST = 0.03, 16
LOW = 0.12       # lower than this nobody bumps into it
HANGING = 0.95   # what starts higher than this above the floor hangs over
LEAVES = 0.3     # and of a plant everything but its pot or trunk
PLANT = re.compile(r'\b(plant|palm|tree|bush|fern|ivy|flower|leaves|philodendron|cactus|shrub|branch)', re.I)
ROOMY = re.compile(r'\b(shower|tent|staircase|fence|fig)\b', re.I)  # somebody walks into these, or they are mostly air
PLAYER = 1.9     # higher up nobody comes


def samples(v, t, step):
    """Points all over the surface."""
    a, b, c = (v[t[:, i]] for i in range(3))
    area = np.linalg.norm(np.cross(b - a, c - a), axis=1) / 2
    many = np.minimum(np.ceil(area / step ** 2 * 2).astype(int) + 1, 4000)
    which = np.repeat(np.arange(len(t)), many)
    r = np.random.default_rng(1).random((len(which), 2))
    r[r.sum(1) > 1] = 1 - r[r.sum(1) > 1]
    return np.concatenate([v[np.unique(t)], a[which] + r[:, :1] * (b - a)[which] + r[:, 1:] * (c - a)[which]])


def steps_of(top, solid, axis, cell, least):
    """Where a whole row differs in height from the next: the front of a sofa's back, the side of its arm."""
    n = top.shape[axis]
    rows = np.moveaxis(np.where(solid, top, 0), axis, 0)
    change = np.array([np.abs(rows[i + 1] - rows[i]).mean() for i in range(n - 1)] or [0])
    found = []
    for i in np.argsort(-change):
        if change[i] < least or len(found) >= 4: break
        if min(i + 1, n - i - 1) * cell < 0.05 or any(abs(i + 1 - f) * cell < 0.07 for f in found): continue
        found.append(int(i + 1))
    return found


def levels_of(top, solid):
    """The heights most of it has."""
    values, found = np.sort(top[solid]), []
    while len(values) and len(found) < 4:
        counts = np.searchsorted(values, values + 0.06, 'right') - np.arange(len(values))
        low = values[counts.argmax()]
        if counts.max() < 0.06 * solid.sum() and found: break
        level = float(np.percentile(values[(values >= low) & (values <= low + 0.06)], 80))
        if all(abs(level - f) > 0.08 for f in found): found.append(level)
        values = values[(values < low - 0.03) | (values > low + 0.09)]
    return found


def merge(cells):
    """Fewest boxes that together are the solid cells: the biggest one each time."""
    left, boxes = cells.copy(), []
    while left.any() and len(boxes) < 40:
        best = None
        for i0, j0, k0 in np.argwhere(left):
            for i1 in range(i0 + 1, left.shape[0] + 1):
                if not left[i1 - 1, j0, k0]: break
                for j1 in range(j0 + 1, left.shape[1] + 1):
                    if not left[i0:i1, j1 - 1, k0].all(): break
                    k1 = k0
                    while k1 < left.shape[2] and left[i0:i1, j0:j1, k1].all(): k1 += 1
                    size = WEIGHT[0][i0:i1].sum() * WEIGHT[1][j0:j1].sum() * WEIGHT[2][k0:k1].sum()
                    if best is None or size > best[0] + 1e-9: best = (size, i0, j0, k0, i1, j1, k1)
        _, i0, j0, k0, i1, j1, k1 = best
        left[i0:i1, j0:j1, k0:k1] = False
        boxes.append((i0, j0, k0, i1, j1, k1))
    return boxes


WEIGHT = None


def boxes(v, t, shelves, hanging=HANGING, roomy=False):
    """Fewer and simpler ones when it gets out of hand."""
    for least in (0.07, 0.2, None):
        found, boards = attempt(v, t, shelves, hanging, least)
        if len(found) <= (MOST if boards else 6): break
    return found[:MOST] if roomy or hanging == LEAVES else stands_out(v, t, found[:MOST])


def stands_out(v, t, found):
    """A post on a wide foot, a crate that is open on top, a glass wall on a tray: most of what is as high as a player is outside the
    boxes, because the biggest part of its outline is low. That part gets a box of its own."""
    if not found or np.ptp(v[:, 1]) < 0.4: return found  # low things are walked over
    p = samples(v, t, 0.04) - [0, v[:, 1].min(), 0]
    body = p[(p[:, 1] > LOW + 0.03) & (p[:, 1] < PLAYER)]
    if len(body) < 20: return found
    away = np.full(len(body), 9.0)
    for x0, y0, z0, x1, y1, z1 in found:
        if y1 < LOW: continue
        away = np.minimum(away, np.hypot(np.clip(np.maximum(x0 - body[:, 0], body[:, 0] - x1), 0, None), np.clip(np.maximum(z0 - body[:, 2], body[:, 2] - z1), 0, None)))
    out = body[away > 0.12]
    if len(out) < 0.25 * len(body): return found
    (x0, y0, z0), (x1, y1, z1) = np.percentile(out, 1, 0), np.percentile(out, 99, 0)
    wide, deep = x1 - x0, z1 - z0
    # Something long around a corner would close off all that is between its ends.
    if min(wide, deep) > 0.3 and wide * deep > 1.2:
        cells = {(int((a - x0) / 0.1), int((c - z0) / 0.1)) for a, _, c in out}
        rows, cols = {}, {}
        for a, c in cells: rows.setdefault(a, []).append(c); cols.setdefault(c, []).append(a)
        many = max(1, int(wide / 0.1)) * max(1, int(deep / 0.1))
        if len(cells) / many < 0.3 and min(sum(max(r) - min(r) + 1 for r in rows.values()), sum(max(r) - min(r) + 1 for r in cols.values())) / many < 0.7: return found
        if y0 > 0.5 or len(cells) / many < 0.12: return found
    box = (x0, 0.0 if y0 < 0.5 else y0, z0, max(x1, x0 + 0.03), y1, max(z1, z0 + 0.03))
    return [b for b in found if b[4] >= LOW] + [tuple(round(float(a), 3) for a in box)]


def attempt(v, t, shelves, hanging, least):
    """v: with the middle of the underside at zero, angle 0. Gives [(x0, y0, z0, x1, y1, z1)], the biggest first."""
    global WEIGHT
    lo, hi = v.min(0), v.max(0)
    size = hi - lo
    if size[1] < LOW: return [], 0
    cell = max(CELL, max(size[0], size[2]) / 90)
    nx, nz = max(1, round(size[0] / cell)), max(1, round(size[2] / cell))
    cx, cz = size[0] / nx, size[2] / nz
    p = samples(v, t, cell / 1.5)
    i = np.clip(((p[:, 0] - lo[0]) / cx).astype(int), 0, nx - 1)
    k = np.clip(((p[:, 2] - lo[2]) / cz).astype(int), 0, nz - 1)
    y = p[:, 1] - lo[1]
    top, low = np.zeros((nx, nz)), np.full((nx, nz), np.inf)
    np.maximum.at(top, (i, k), y)
    np.minimum.at(low, (i, k), y)
    solid = np.isfinite(low)
    # What only hangs over (a lamp's shade, leaves, an arch) is walked under, or along.
    base = solid & (low < hanging)
    if not base.any(): return [], 0
    over = solid & ~base
    solid = base
    on = np.argwhere(solid)
    (i0, k0), (i1, k1) = on.min(0), on.max(0) + 1
    # Little crumbs at the edges, such as a leaf or a cable, don't make it bigger.
    while i1 - i0 > 3 and solid[i0, k0:k1].mean() < 0.06: i0 += 1
    while i1 - i0 > 3 and solid[i1 - 1, k0:k1].mean() < 0.06: i1 -= 1
    while k1 - k0 > 3 and solid[i0:i1, k0].mean() < 0.06: k0 += 1
    while k1 - k0 > 3 and solid[i0:i1, k1 - 1].mean() < 0.06: k1 -= 1
    top, solid = top[i0:i1, k0:k1], solid[i0:i1, k0:k1]
    x0, z0 = lo[0] + i0 * cx, lo[2] + k0 * cz
    x1, z1 = lo[0] + i1 * cx, lo[2] + k1 * cz
    high = float(np.percentile(top[solid], 98))
    if high < LOW: return [], 0
    whole = [tuple(round(float(a), 3) for a in (x0, 0, z0, x1, high, z1))]
    if least is None: return whole, 0
    # Holes: a row of chair legs stands under a seat, a table is closed below. Inside its outline everything counts as filled.
    row = np.array([(np.maximum.accumulate(r) & np.maximum.accumulate(r[::-1])[::-1]) for r in solid])
    col = np.array([(np.maximum.accumulate(c) & np.maximum.accumulate(c[::-1])[::-1]) for c in solid.T]).T
    full = row | col
    height = np.where(solid, top, 0)
    height = np.where(full & ~solid, np.median(top[solid]), height)

    boards = [s for s in shelves if s[1] < x1 and s[3] > x0 and s[2] < z1 and s[4] > z0 and s[0] < high - 0.1 and s[0] < PLAYER + 0.4]
    # Open air above a board, up to the next one or to the top of what is over it.
    planes_x = [x0, x1] + [x0 + a * cx for a in steps_of(height, full, 0, cx, least)]
    planes_z = [z0, z1] + [z0 + a * cz for a in steps_of(height, full, 1, cz, least)]
    heights = [0.0] + levels_of(height, full)
    if abs(max(heights) - high) > 0.08: heights.append(high)
    if not shelves and max(x1 - x0, z1 - z0) < 0.65: return rounded(whole, full), 0
    air, walls_x, walls_z = [], [], []
    q = p[(p[:, 0] > x0) & (p[:, 0] < x1) & (p[:, 2] > z0) & (p[:, 2] < z1)]

    def covered(axis, at, a, b, y0, y1):
        """How much of an upright side of a space has something in it: doors, a back."""
        other = 2 - axis
        near = q[(np.abs(q[:, axis] - at) < 0.045) & (q[:, other] > a) & (q[:, other] < b) & (q[:, 1] - lo[1] > y0 + 0.02) & (q[:, 1] - lo[1] < y1 - 0.02)]
        step = 0.05
        many = max(1, int((b - a) / step)) * max(1, int((y1 - y0 - 0.04) / step))
        return len({(int((n[other] - a) / step), int((n[1] - lo[1] - y0 - 0.02) / step)) for n in near}) / many
    for s in boards:
        above = [b[0] for b in boards if b[0] > s[0] + 0.1 and min(b[3], s[3]) - max(b[1], s[1]) > 0.05 and min(b[4], s[4]) - max(b[2], s[2]) > 0.05]
        roof = min(above) - 0.03 if above else None
        a0, b0, a1, b1 = s[1], s[2], s[3], s[4]
        b0 = z0 if b0 - z0 < 0.12 else b0
        ia, ib = int((a0 - x0) / cx), max(int((a0 - x0) / cx) + 1, int((a1 - x0) / cx))
        ka, kb = int((b0 - z0) / cz), max(int((b0 - z0) / cz) + 1, int((b1 - z0) / cz))
        there = height[ia:ib, ka:kb]
        if roof is None:
            if there.size and np.median(there) < s[0] + 0.1: continue  # nothing over it: the height map does this one
            roof = float(np.median(there)) - 0.04 if there.size else high
        if roof - s[0] < 0.1: continue
        if max(covered(2, front, a0, a1, s[0], roof) for front in (z0 + 0.02, s[2], z0 + 0.06)) > 0.6: continue  # behind a door
        if covered(2, z1 - 0.02, a0, a1, s[0], roof) > 0.5 or covered(2, b1, a0, a1, s[0], roof) > 0.5: b1 = min(b1, z1 - 0.02)
        if covered(0, x0 + 0.02, b0, b1, s[0], roof) > 0.5 or covered(0, a0, b0, b1, s[0], roof) > 0.5: a0 = max(a0, x0 + 0.02)
        if covered(0, x1 - 0.02, b0, b1, s[0], roof) > 0.5 or covered(0, a1, b0, b1, s[0], roof) > 0.5: a1 = min(a1, x1 - 0.02)
        air.append((a0, s[0], b0, a1, roof, b1))
        walls_x += [a0, a1]; walls_z += [b0, b1]; heights += [s[0], roof]

    def tidy(values, near, keep):
        out = sorted(set(keep))
        for value in values:
            if all(abs(value - o) >= near for o in out): out.append(value)
        return sorted(out)
    # Notches of a few centimetres in the outline are what one gets stuck behind.
    def edges(walls, ends):  # of the open spaces; these may be close to the outside
        out = list(ends)
        for w in walls:
            if all(abs(w - o) > (0.012 if o in ends else 0.04) for o in out): out.append(w)
        return out
    X, Z = tidy(planes_x, 0.075, edges(walls_x, (x0, x1))), tidy(planes_z, 0.075, edges(walls_z, (z0, z1)))
    # The exact height of a top is that of the board things stand on.
    Y = sorted(set([0.0] + [s[0] for s in shelves if s[0] <= high + 0.05] + [q[4] for q in air]))
    for y in heights:
        if all(abs(y - o) >= 0.06 for o in Y): Y.append(y)
    Y = sorted(y for n, y in enumerate(sorted(Y)) if n == 0 or y - sorted(Y)[n - 1] > 0.008)
    if len(X) < 2 or len(Y) < 2 or len(Z) < 2: return whole, 0
    cells = np.zeros((len(X) - 1, len(Y) - 1, len(Z) - 1), bool)
    gx, gz = x0 + (np.arange(height.shape[0]) + 0.5) * cx, z0 + (np.arange(height.shape[1]) + 0.5) * cz
    for a in range(len(X) - 1):
        for c in range(len(Z) - 1):
            ga, gc = (gx > X[a]) & (gx < X[a + 1]), (gz > Z[c]) & (gz < Z[c + 1])
            if not ga.any(): ga[np.abs(gx - (X[a] + X[a + 1]) / 2).argmin()] = True
            if not gc.any(): gc[np.abs(gz - (Z[c] + Z[c + 1]) / 2).argmin()] = True
            part, inside = height[np.ix_(ga, gc)], full[np.ix_(ga, gc)]
            if inside.mean() < 0.4: continue
            tall = float(np.percentile(part[inside], 60))
            for b in range(len(Y) - 1):
                middle = (Y[b] + Y[b + 1]) / 2
                if middle >= tall: continue
                at = ((X[a] + X[a + 1]) / 2, middle, (Z[c] + Z[c + 1]) / 2)
                cells[a, b, c] = not any(q[0] - 0.005 < at[0] < q[3] + 0.005 and q[1] < at[1] < q[4] and q[2] - 0.005 < at[2] < q[5] + 0.005 for q in air)
    if not cells.any(): return whole, 0
    WEIGHT = np.diff(X), np.diff(Y), np.diff(Z)
    found = [(X[a], Y[b], Z[c], X[d], Y[e], Z[f]) for a, b, c, d, e, f in merge(cells)]
    if len(found) <= 3: found = rounded(found, full)
    found.sort(key=lambda b: -(b[3] - b[0]) * (b[4] - b[1]) * (b[5] - b[2]))
    return [tuple(round(float(a), 3) for a in b) for b in found if min(b[3] - b[0], b[5] - b[2]) > 0.01], len(air)


def rounded(found, full):
    """Round things: a bit smaller than the square around them."""
    fill = float(full.mean())
    if fill >= 0.88: return found
    s = max(0.86, np.sqrt(fill))
    x0, x1, z0, z1 = min(b[0] for b in found), max(b[3] for b in found), min(b[2] for b in found), max(b[5] for b in found)
    mx, mz = (x0 + x1) / 2, (z0 + z1) / 2
    return [tuple(round(float(q), 3) for q in (mx + (a - mx) * s, b, mz + (c - mz) * s, mx + (d - mx) * s, e, mz + (f - mz) * s)) for a, b, c, d, e, f in found]


def work(row):
    import render_models as models
    model = models.load(row['id'])
    if model is None: return row['id'], None
    v = np.asarray(model['pos'], float)
    v = v - [(v[:, 0].min() + v[:, 0].max()) / 2, v[:, 1].min(), (v[:, 2].min() + v[:, 2].max()) / 2]
    try: return row['id'], boxes(v, np.asarray(model['idx']).reshape(-1, 3), row['boards'], LEAVES if PLANT.search(row['name']) else HANGING, bool(ROOMY.search(row['name'])))
    except Exception as e: return row['id'], repr(e)


def sheet(rows, found, folder):
    import render_models as models
    from PIL import Image, ImageDraw
    os.makedirs(folder, exist_ok=True)
    A = 190
    for page in range(0, len(rows), 40):
        im = Image.new('RGB', (8 * A, 5 * (2 * A + 14)), (30, 33, 48)); d = ImageDraw.Draw(im)
        for n, r in enumerate(rows[page:page + 40]):
            model = models.load(r['id'])
            if model is None: continue
            v = np.asarray(model['pos'], float); v = v - [(v[:, 0].min() + v[:, 0].max()) / 2, v[:, 1].min(), (v[:, 2].min() + v[:, 2].max()) / 2]
            p = samples(v, np.asarray(model['idx']).reshape(-1, 3), max(np.ptp(v, 0)) / 80)
            s = (A - 16) / max(np.ptp(v, 0)); X, Y = n % 8 * A, n // 8 * (2 * A + 14)
            for view, (u, w) in enumerate(((0, 2), (0 if r.get('side') is None else 2, 1))):
                cx, cy = X + A / 2, Y + (A / 2 if view == 0 else 2 * A - 6)
                d.point([(cx + a * s, cy - b * s) for a, b in p[:, [u, w]][:: max(1, len(p) // 2500)]], (110, 120, 150))
                for b in found[r['id']] or []:
                    d.rectangle([cx + b[u] * s, cy - b[w + 3] * s, cx + b[u + 3] * s, cy - b[w] * s], outline=(240, 180, 70) if view == 0 else (110, 220, 130))
            d.text((X + 3, Y + 2 * A), f"{r['id'][:22]} {len(found[r['id']] or [])}", (230, 230, 230))
        im.save(f'{folder}/boxes_{page // 40:02}.png')


def main():
    a = argparse.ArgumentParser(); a.add_argument('--only'); a.add_argument('--sheet'); a = a.parse_args()
    lines = [l.split('\t') for l in open(f'{DATA}/catalog.tsv', encoding='utf8').read().split('\n') if l]
    rows = [dict(zip(lines[0], l)) for l in lines[1:]]
    rows = [r for r in rows if r['stands'] in ('Floor', 'Wall') and 'p' not in r['flags'] and (not a.only or r['id'] in a.only.split(','))]
    for r in rows: r['boards'] = [tuple(float(x) for x in s.split(':')) for s in r.get('shelves', '').split(';') if s]
    with ProcessPoolExecutor(10) as pool: found = dict(pool.map(work, rows, chunksize=8))
    wrong = {k: v for k, v in found.items() if v is None or isinstance(v, str)}
    for k, v in wrong.items(): print(k, v or 'no model'); found[k] = None
    if a.sheet: sheet(rows, found, a.sheet)
    if not a.only:
        with open(f'{DATA}/boxes.tsv', 'w', encoding='utf8', newline='\n') as f:
            f.write('id\tboxes\n')
            for r in rows:
                if found[r['id']] is not None: f.write(r['id'] + '\t' + ';'.join(':'.join(f'{x:g}' for x in b) for b in found[r['id']]) + '\n')
    many = [len(v) for v in found.values() if v is not None]
    print(len(rows), 'things,', sum(many), 'boxes,', sum(n == 0 for n in many), 'without,', len(wrong), 'failed; most', max(many))


if __name__ == '__main__': main()
