"""Flat places on a thing where other things can stand."""
import numpy as np
from embreex import rtcore_scene
from embreex.mesh_construction import TriangleMesh

FREE = 0.12  # metres of air above it
SMALLEST = 0.02  # square metres


def biggest(mask):
    """The biggest rectangle of only True: (area, x0, z0, x1, z1), in cells."""
    best, heights = (0, 0, 0, 0, 0), np.zeros(mask.shape[1] + 1, int)
    for row in range(mask.shape[0]):
        heights[:-1] = np.where(mask[row], heights[:-1] + 1, 0)
        stack = []
        for col, h in enumerate(heights):
            start = col
            while stack and stack[-1][1] >= h:
                start, high = stack.pop()
                area = high * (col - start)
                if area > best[0]:
                    best = (area, row - high + 1, start, row + 1, col)
            stack.append((start, h))
    return best


def filled(mask, gap):
    """Closes gaps of at most so many cells: slats and gratings carry things too."""
    for m in (mask, mask.T):
        for line in m:
            on = np.flatnonzero(line)
            for a, b in zip(on[:-1], on[1:]):
                if 1 < b - a <= gap + 1:
                    line[a:b] = True


def shelves(v, t, mirrored, soft):
    """v: vertices with the middle of the underside at zero. Gives [(height, x0, z0, x1, z1)], biggest first."""
    if soft:
        return seat(flats(v, t, mirrored, True, 0.08), float(np.ptp(v[:, 1])))
    return flats(v, t, mirrored, False, 0.05) or flats(v, t, mirrored, False, 0.1) or flats(v, t, not mirrored, False, 0.05)  # the last: a part of it is mirrored


def seat(found, high):
    """Of a chair, sofa or bed only the seat or mattress: not the narrow tops of its back and arms."""
    if not found:
        return []
    area = lambda s: (s[3] - s[1]) * (s[4] - s[2])
    main = next((s for s in found if s[0] < 0.85 * high and area(s) > 0.3 * area(found[0])), found[0])
    return [main] + [s for s in found if s is not main and abs(s[0] - main[0]) < 0.12 and min(s[3] - s[1], s[4] - s[2]) > 0.25]


def flats(v, t, mirrored, soft, gap):
    """gap: the widest gap between slats, in metres. soft: a cushion or mattress; only what is seen from above counts, not the frame under it."""
    lo, hi = v.min(0), v.max(0)
    size = hi - lo
    cell = max(0.015, max(size[0], size[2]) / 70)
    nx, nz = max(1, int(size[0] / cell)), max(1, int(size[2] / cell))
    cx, cz = size[0] / nx, size[2] / nz
    if size[0] * size[2] < SMALLEST:
        return []
    x, z = np.meshgrid(lo[0] + (np.arange(nx) + 0.5) * cx, lo[2] + (np.arange(nz) + 0.5) * cz, indexing='ij')
    a, b, c = (v[t[:, i]] for i in range(3))
    normal = np.cross(b - a, c - a)
    up = normal[:, 1] / np.maximum(np.linalg.norm(normal, axis=1), 1e-12) * (-1 if mirrored else 1)
    scene = rtcore_scene.EmbreeScene()
    TriangleMesh(scene, v.astype(np.float32), t.astype(np.int32))
    start = np.c_[x.ravel(), np.full(nx * nz, hi[1] + 1), z.ravel()].astype(np.float32)
    down = np.tile(np.array([0, -1, 0], np.float32), (len(start), 1))
    last, left = np.full(len(start), np.inf), np.arange(len(start))
    places = []  # (cell, height)
    for _ in range(40):
        hit = scene.run(start[left], down[left], output=1)
        met = hit['primID'] >= 0
        left, prim, y = left[met], hit['primID'][met], (start[left, 1] - hit['tfar'])[met]
        if not len(left):
            break
        flat = (up[prim] > (0.75 if soft else 0.97)) & (last[left] - y >= FREE)
        if soft:  # what is under something else only counts under the roof of a four-poster bed
            flat &= last[left] > 1.9
        places.append(np.c_[left[flat], y[flat]])
        last[left] = y
        start[left, 1] = y - 5e-4
    places = np.concatenate(places) if places else np.zeros((0, 2))
    reach, found = 0.07 if soft else 0.012, []
    used = np.zeros(len(places), bool)
    for _ in range(14):
        rest = places[~used]
        if len(rest) * cx * cz < SMALLEST:
            break
        steps = np.sort(rest[:, 1])
        counts = np.searchsorted(steps, steps + 2 * reach, 'right') - np.arange(len(steps))
        low = steps[counts.argmax()]
        level = (~used) & (places[:, 1] >= low - 1e-6) & (places[:, 1] <= low + 2 * reach)
        mask = np.zeros(nx * nz, bool)
        heights = np.full(nx * nz, np.nan)
        mask[places[level, 0].astype(int)] = True
        heights[places[level, 0].astype(int)] = places[level, 1]
        mask, heights = mask.reshape(nx, nz), heights.reshape(nx, nz)
        if gap:
            filled(mask, int(gap / min(cx, cz)))
        area, i0, k0, i1, k1 = biggest(mask)
        if area * cx * cz < SMALLEST or (i1 - i0) * cx < 0.08 or (k1 - k0) * cz < 0.08:
            used |= level
            continue
        inside = heights[i0:i1, k0:k1]
        found.append((float(np.nanpercentile(inside, 60 if soft else 90)), float(lo[0] + i0 * cx), float(lo[2] + k0 * cz), float(lo[0] + i1 * cx), float(lo[2] + k1 * cz)))
        cells = places[:, 0].astype(int)
        i, k = cells // nz, cells % nz
        used |= level & (i >= i0) & (i < i1) & (k >= k0) & (k < k1)
    if soft and any(s[0] < 1.9 for s in found):
        found = [s for s in found if s[0] < 1.9]
    found.sort(key=lambda s: -(s[3] - s[1]) * (s[4] - s[2]))
    return found[:8]
