"""
The Peacekeeper magazine's witness holes cut through (user, 2026-12-13: "mag with hollowness and interior with or without
bullets"). The original's holes are only painted dimples: their shading is in the magazine's occlusion map (_o), clean
grey ellipses on white. This finds them there (the dimple grid on the body panel only, not the grip slots or the top),
fills each ring solid, drops specks, and writes the colour map again with alpha 0 in the holes:
  source/wpn_t7_loot_ar_peacekeeper_view/_images/mtl_wpn_t7_loot_ar_peacekeeper_mag_base/peacekeeper_mag_holes.png
The importer (PeacekeeperImporter.BuildMaterial) uses it as the magazine's colour map, cut out at alpha 0.5, and lines
the magazine inside (dark) so the real rounds (the client's PeacekeeperMagRounds) show through the holes, and an empty
magazine shows empty. Also logs/mag_holes.png to check the mask.
Run: C:\\Git\\.venv\\Scripts\\python.exe -I tools\\make_mag_holes.py
"""
import os

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
FOLDER = os.path.join(ROOT, 'source', 'wpn_t7_loot_ar_peacekeeper_view', '_images', 'mtl_wpn_t7_loot_ar_peacekeeper_mag_base')
PREFIX = 'mtl_wpn_t7_loot_ar_peacekeeper_mag_base'
# The dimple grid's panel, in fractions of the map (the occlusion map is 512 x 1024)
ROWS, COLS = (0.38, 0.93), (0.32, 0.73)
DARK = 0.86       # occlusion below this is a dimple
MIN_AREA = 60     # pixels: smaller bits are not holes
SHRINK = 1        # pixels taken off each hole's edge, so the rim of the dimple stays


def main():
    occ = np.asarray(Image.open(os.path.join(FOLDER, PREFIX + '_o.png')).convert('L'), np.float32) / 255.0
    colour = Image.open(os.path.join(FOLDER, PREFIX + '_c.png')).convert('RGBA')
    if colour.size != (occ.shape[1], occ.shape[0]):
        occ = np.asarray(Image.fromarray((occ * 255).astype(np.uint8)).resize(colour.size, Image.BILINEAR), np.float32) / 255.0
    h, w = occ.shape
    yy, xx = np.mgrid[0:h, 0:w]
    region = (yy > h * ROWS[0]) & (yy < h * ROWS[1]) & (xx > w * COLS[0]) & (xx < w * COLS[1])
    mask = (occ < DARK) & region

    # Fill the rings: everything the outside can't reach is inside a hole
    # (a copy: PIL fills nothing in an image still backed by the array)
    outside = Image.fromarray(np.where(mask, 0, 128).astype(np.uint8)).copy()
    ImageDraw.floodfill(outside, (0, 0), 255)
    holes = np.asarray(outside) != 255

    # Keep only hole-sized pieces (flood each piece once, count its pixels)
    label = np.zeros((h, w), np.int32)
    keep = np.zeros((h, w), bool)
    count = 0
    for y, x in zip(*np.nonzero(holes)):
        if label[y, x]:
            continue
        stack = [(y, x)]
        label[y, x] = 1
        pts = []
        while stack:
            cy, cx = stack.pop()
            pts.append((cy, cx))
            for ny, nx in ((cy + 1, cx), (cy - 1, cx), (cy, cx + 1), (cy, cx - 1)):
                if 0 <= ny < h and 0 <= nx < w and holes[ny, nx] and not label[ny, nx]:
                    label[ny, nx] = 1
                    stack.append((ny, nx))
        ys, xs = np.array(pts).T
        # A hole is about as wide as tall (a dimple), not a sliver along an edge
        bh, bw = ys.max() - ys.min() + 1, xs.max() - xs.min() + 1
        if len(pts) >= MIN_AREA and 0.4 < bh / bw < 2.5:
            keep[ys, xs] = True
            count += 1
    for _ in range(SHRINK):
        k = keep.copy()
        k[1:, :] &= keep[:-1, :]
        k[:-1, :] &= keep[1:, :]
        k[:, 1:] &= keep[:, :-1]
        k[:, :-1] &= keep[:, 1:]
        keep = k

    rgba = np.asarray(colour).copy()
    rgba[..., 3] = np.where(keep, 0, 255).astype(np.uint8)
    out = os.path.join(FOLDER, 'peacekeeper_mag_holes.png')
    Image.fromarray(rgba, 'RGBA').save(out)
    os.makedirs(os.path.join(ROOT, 'logs'), exist_ok=True)
    Image.fromarray((keep * 255).astype(np.uint8)).save(os.path.join(ROOT, 'logs', 'mag_holes.png'))
    print(f'{count} holes, {int(keep.sum())} pixels -> {out}')


if __name__ == '__main__':
    main()
