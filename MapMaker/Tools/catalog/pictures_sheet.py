"""Sheets of pictures to look over.

python -X utf8 -I pictures_sheet.py <folder> [--catalog file.tsv] [--group Seats] [--only id,id] [--around]
Under each picture: id, name, group, how it stands and its size. The green line at the bottom marks the front (south).
--around  draws each thing from four sides (front, left, back, right), to find out what its front is
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import argparse
from PIL import Image, ImageDraw, ImageFont
import pictures, render_models as models

COLUMNS, ROWS, STEP, TEXT = 8, 6, 166, 46


def main():
    a = argparse.ArgumentParser()
    a.add_argument('folder')
    a.add_argument('--catalog', default=f'{pictures.DATA}/catalog.tsv')
    a.add_argument('--group')
    a.add_argument('--only', default='')
    a.add_argument('--around', action='store_true')
    a = a.parse_args()
    todo = [r for r in pictures.rows(a.catalog) if (not a.group or r['group'] == a.group) and (not a.only or r['id'] in a.only.split(','))]
    todo.sort(key=lambda r: r['group'])
    font = ImageFont.truetype('C:/Windows/Fonts/arial.ttf', 12)
    draw = None
    if a.around:
        import render
        draw = render.Draw()
        todo = [(r, turn) for r in todo for turn in (0, 90, 180, 270)]
    else: todo = [(r, 0) for r in todo]
    os.makedirs(a.folder, exist_ok=True)
    for page in range(0, len(todo), COLUMNS * ROWS):
        part = todo[page:page + COLUMNS * ROWS]
        sheet = Image.new('RGB', (COLUMNS * STEP, (len(part) + COLUMNS - 1) // COLUMNS * (STEP + TEXT)), (12, 13, 18))
        d = ImageDraw.Draw(sheet)
        for n, (r, turn) in enumerate(part):
            x, y = n % COLUMNS * STEP, n // COLUMNS * (STEP + TEXT)
            if draw:
                model = models.load(r['id'])
                image = pictures.draw_one(draw, model, r, turn) if model else None
            else:
                file = f"{models.CACHE}/pictures/{r['id']}.jpg"
                image = Image.open(file) if os.path.exists(file) else None
            if image: sheet.paste(image, (x, y))
            else: d.text((x + 50, y + 70), 'NO PICTURE', (255, 80, 80), font)
            d.line((x + 40, y + 161, x + 120, y + 161), (90, 220, 90) if not turn else (200, 60, 60), 2)
            size = 'x'.join(f'{pictures.number(r[k]):.2f}' for k in 'whd')
            for k, text in enumerate((r['id'], r['name'], f"{r['group'][:9]} {r['stands']} {size}" if not turn else ('', 'from its left', 'back', 'from its right')[turn // 90])):
                d.text((x + 2, y + 164 + k * 14), text[:29], (255, 255, 160) if not k else (200, 200, 210), font)
        name = f"{a.folder}/{(a.group or 'all').replace(' ', '_')}{'_around' if a.around else ''}_{page // (COLUMNS * ROWS) + 1:02}.png"
        sheet.save(name)
        print(name)


if __name__ == '__main__': main()
