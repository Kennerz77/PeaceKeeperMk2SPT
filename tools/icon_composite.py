"""Stacks the gun's icon layers (icons/layers/<look>/) as the client does (PeacekeeperIcons.Composite), to check the
pictures of fitted sets offline. Writes logs/icon_<name>.png for each set below, and logs/icon_sets.png with them all.

    python tools/icon_composite.py
"""
import os
import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LAYERS = os.path.join(ROOT, 'icons', 'layers')
LOGS = os.path.join(ROOT, 'logs')

BASE = ['base_barrel', 'base_handguard', 'base_stock', 'base_grip', 'base_bolt', 'base_handstop']
REPLACES = {'base_barrel': 'barrel', 'base_handguard': 'handguard', 'base_stock': 'stock', 'base_grip': 'grip',
            'base_bolt': 'bolt', 'base_handstop': 'foregrip'}


def layers_for(fitted, magazine='clip'):
    """As PeacekeeperParts.IconLayers."""
    out = ['core'] + [b for b in BASE if REPLACES[b] not in fitted]
    for name in fitted:
        out.append('att_silencer_long' if name == 'silencer' and 'barrel' in fitted else 'att_' + name)
    if magazine:
        out += ['clip_inside', 'clip' if magazine == 'clip' else 'att_' + magazine]
    return out


def composite(look, layers):
    colours, depths = [], []
    for layer in layers:
        c = os.path.join(LAYERS, look, layer + '.png')
        d = os.path.join(LAYERS, look, layer + '_depth.png')
        if not (os.path.exists(c) and os.path.exists(d)):
            print('missing layer', look, layer)
            continue
        colours.append(np.asarray(Image.open(c).convert('RGBA')).astype(np.float32))
        dd = np.asarray(Image.open(d).convert('RGBA')).astype(np.float32)
        z = dd[..., 0] / 255 + dd[..., 1] / 65025
        z[dd[..., 3] == 0] = 2.0
        depths.append(z)
    col = np.stack(colours)            # n,h,w,4
    z = np.stack(depths)               # n,h,w
    z[col[..., 3] == 0] = 9.0          # nothing there
    order = np.argsort(z, axis=0)
    out = np.zeros(col.shape[1:], np.float32)
    acc = np.zeros(col.shape[1:3], np.float32)
    for k in range(col.shape[0]):
        idx = order[k]
        c = np.take_along_axis(col, idx[None, ..., None], axis=0)[0]
        left = 1 - acc
        out[..., :3] += left[..., None] * c[..., :3]
        acc += left * c[..., 3] / 255
    out[..., 3] = acc * 255
    img = Image.fromarray(np.clip(out, 0, 255).astype(np.uint8))
    return img.crop(img.getbbox())


SETS = {
    'bare_ext': ([], 'ext_mag'),
    'full': (['barrel', 'silencer', 'handguard', 'dbal', 'foregrip', 'stock', 'grip', 'upper', 'bolt'], 'ext_mag'),
    'long_ext': (['barrel'], 'ext_mag'),
    'handguard_dbal': (['handguard', 'dbal', 'stock'], 'clip'),
    'silencer_upper_bolt_nomag': (['silencer', 'upper', 'bolt', 'grip'], None),
}

if __name__ == '__main__':
    shots = []
    for look in ('plain', 'pap'):
        if not os.path.isdir(os.path.join(LAYERS, look)):
            continue
        for name, (fitted, mag) in SETS.items():
            img = composite(look, layers_for(fitted, mag))
            img.save(os.path.join(LOGS, 'icon_%s_%s.png' % (look, name)))
            shots.append(img)
    w = max(s.width for s in shots)
    sheet = Image.new('RGBA', (w, sum(s.height + 10 for s in shots)), (60, 60, 64, 255))
    y = 0
    for s in shots:
        sheet.alpha_composite(s, (0, y))
        y += s.height + 10
    sheet.save(os.path.join(LOGS, 'icon_sets.png'))
    print('wrote', len(shots), 'icons')
