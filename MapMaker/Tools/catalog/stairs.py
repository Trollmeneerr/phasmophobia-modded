"""Draws the mod's own stairs (Data/StairModel.cs), to judge them by eye.
MAPMAKER_STAIRS=stairs.json dotnet test --filter Written_for_a_picture; then: python -X utf8 -I stairs.py stairs.json out.png"""
import sys, os, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from PIL import Image
import render, house, pictures, render_models as models

COLOURS = dict(steps=(.42, .27, .16), sides=(.75, .73, .68), rails=(.25, .15, .09))
draw, shots = render.Draw(), []
for stair in json.load(open(sys.argv[1])):
    arrays, batches, first, count = ([], [], [], []), [], 0, 0
    for part, colour in COLOURS.items():
        pos, nrm = (np.array(stair[part][k], 'f4').reshape(-1, 3) for k in ('points', 'normals'))
        idx = np.array(stair[part]['triangles'], 'u4')
        for a, v in zip(arrays, (pos, np.round(nrm * 127).astype('i1'), np.zeros((len(pos), 2), 'f4'), idx + count)): a.append(v)
        batches.append((first, len(idx), house.plain(colour), pos.mean(0)))
        first, count = first + len(idx), count + len(pos)
    mesh = render.Mesh(draw, *(np.concatenate(a) for a in arrays), batches)
    points = np.concatenate(arrays[0])
    for yaw in (30, 210):
        draw.lights(mesh, models.turn(yaw - 30) @ pictures.KEYLIGHT)
        matrix, eye, ahead = render.look(points, yaw, 25, .9, 24, 1)
        shots.append(draw.picture(mesh, matrix, eye, ahead, False, (500, 500), back=(0x5a, 0x66, 0x70), times=2))
sheet = Image.new('RGB', (1500, 1000))
for n, shot in enumerate(shots): sheet.paste(shot, (n // 2 * 500, n % 2 * 500))
sheet.save(sys.argv[2])
