"""Draws the gun's side and top views (cm, SEModel raw units) with BO3 attachment models placed at candidate gun tags, to check where
each attachment's root goes. Usage: python -I attach_fit.py out_dir"""
import os
import struct
import sys

from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, 'source')


def isz(n):
    return 1 if n <= 0xFF else 2 if n <= 0xFFFF else 4


def load(path):
    """Bones {name: (x, y, z)} and meshes [(material, positions, faces)] of an SEModel, in cm (SEModel raw units)."""
    d = open(path, 'rb').read()
    p = 9
    hs = struct.unpack_from('<H', d, p)[0]
    bf, mf = d[p + 3], d[p + 4]
    nb, nm, nmat = struct.unpack_from('<III', d, p + 5)
    p = 9 + hs
    names = []
    for _ in range(nb):
        e = d.index(b'\0', p); names.append(d[p:e].decode()); p = e + 1
    bones = {}
    for i in range(nb):
        p += 5
        g = None
        if bf & 1: g = struct.unpack_from('<7f', d, p); p += 28
        if bf & 2: p += 28
        if bf & 4: p += 12
        bones[names[i]] = g[:3]
    meshes = []
    bsz = isz(nb)
    for _ in range(nm):
        p += 1
        layers, infl = d[p], d[p + 1]
        vc, fc = struct.unpack_from('<II', d, p + 2); p += 10
        if not mf & 1: layers = 0
        if not mf & 8: infl = 0
        pos = struct.unpack_from('<%df' % (vc * 3), d, p)
        p += vc * 12 + vc * 8 * layers
        if mf & 2: p += vc * 12
        if mf & 4: p += vc * 4
        p += vc * infl * (bsz + 4)
        fs = isz(vc)
        fmt = {1: 'B', 2: 'H', 4: 'I'}[fs]
        faces = struct.unpack_from('<%d%s' % (fc * 3, fmt), d, p); p += fc * 3 * fs
        mats = struct.unpack_from('<%di' % layers, d, p); p += 4 * layers
        meshes.append((mats[0] if mats else 0, pos, faces))
    return bones, meshes


def tris(meshes, at=(0, 0, 0), axes=(0, 2), skip=()):
    out = []
    for mat, pos, faces in meshes:
        if mat in skip:
            continue
        for f in range(0, len(faces), 3):
            out.append([(pos[faces[f + c] * 3 + axes[0]] + at[axes[0]], pos[faces[f + c] * 3 + axes[1]] + at[axes[1]]) for c in range(3)])
    return out


SCALE = 12  # pixels per cm


def panel(gtris, atris, gbones, at, axes, title):
    pts = [q for t in gtris + atris for q in t]
    x0 = min(q[0] for q in pts) - 2; x1 = max(q[0] for q in pts) + 2
    y0 = min(q[1] for q in pts) - 2; y1 = max(q[1] for q in pts) + 2
    w, h = int((x1 - x0) * SCALE), int((y1 - y0) * SCALE) + 20
    im = Image.new('RGB', (w, h), 'white')
    base = Image.new('L', (w, h), 0); over = Image.new('L', (w, h), 0)
    tf = lambda q: ((q[0] - x0) * SCALE, h - (q[1] - y0) * SCALE)
    db, do = ImageDraw.Draw(base), ImageDraw.Draw(over)
    for t in gtris: db.polygon([tf(q) for q in t], fill=255)
    for t in atris: do.polygon([tf(q) for q in t], fill=255)
    im.paste((150, 150, 150), mask=base)
    im.paste((255, 110, 0), mask=Image.eval(over, lambda v: v * 6 // 10))
    d = ImageDraw.Draw(im)
    for x in range(int(x0), int(x1) + 1):
        if x % 5 == 0:
            d.line([tf((x, y0)), tf((x, y1))], fill=(220, 220, 255))
    for bn, bp in gbones.items():
        c = tf((bp[axes[0]], bp[axes[1]])); d.ellipse([c[0] - 3, c[1] - 3, c[0] + 3, c[1] + 3], fill=(0, 0, 255))
    c = tf((at[axes[0]], at[axes[1]])); d.line([c[0] - 9, c[1], c[0] + 9, c[1]], fill=(255, 0, 0), width=2); d.line([c[0], c[1] - 9, c[0], c[1] + 9], fill=(255, 0, 0), width=2)
    d.text((4, 4), title, fill=(0, 0, 0))
    return im


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'logs', 'attach')
    os.makedirs(out, exist_ok=True)
    gun = 'wpn_t7_loot_ar_peacekeeper_view'
    gbones, gmesh = load(os.path.join(SRC, gun, gun + '_LOD0.semodel'))
    paint = {13, 14, 15}
    cases = [
        ('barrel', ['tag_barrel']), ('silencer', ['tag_flash', 'tag_barrel']), ('foregrip', ['tag_handstop', 'tag_handguard']),
        ('dbal', ['tag_handguard', 'tag_laser1', 'tag_barrel']), ('handguard', ['tag_handguard']), ('stock', ['tag_stock']),
        ('upper', ['tag_upper']), ('bolt', ['tag_bolt_animate']), ('grip', ['tag_grip']),
        ('ext_mag', ['clip']), ('fast_mag', ['clip']), ('ext_fast_mag', ['clip']), ('coupler', ['clip']),
    ]
    only = [a for a in sys.argv[2:]]
    clip = (14.5 / 2.54, 0, 4.5 / 2.54)
    for name, tags in cases:
        if only and name not in only:
            continue
        m = 'attach_t7_loot_ar_peacekeeper_%s_view' % name
        _, amesh = load(os.path.join(SRC, 'attachments', m, m + '_LOD0.semodel'))
        ims = []
        for tag in tags:
            at = clip if tag == 'clip' else gbones[tag]
            for axes, view in (((0, 2), 'side'), ((0, 1), 'top')):
                ims.append(panel(tris(gmesh, axes=axes, skip=paint), tris(amesh, at, axes), gbones, at, axes, '%s at %s (%s)' % (name, tag, view)))
        W = max(i.width for i in ims); H = sum(i.height for i in ims)
        sheet = Image.new('RGB', (W, H), 'white'); y = 0
        for i in ims:
            sheet.paste(i, (0, y)); y += i.height
        sheet.save(os.path.join(out, 'fit_%s.png' % name))
        print('wrote', name)


main()
