#!/usr/bin/env python
"""RG-232: look comparison sheets from the matrix shots. Usage: python -X utf8 tools/veg-lab/matrix/sheet.py
Writes artifacts/veg-lab/runs/sheet-trees-max.jpg (rows = poses, columns = A/B/C) and sheet-grass.jpg (rows = poses, columns = A d2 / G d2), git-ignored."""
import os
from PIL import Image, ImageDraw
R = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..', 'artifacts', 'veg-lab', 'runs'))
W, H = 640, 360
def sheet(cols, poses, out):
    im = Image.new('RGB', (W * len(cols), (H + 18) * len(poses)), (20, 20, 20)); d = ImageDraw.Draw(im)
    for r, pose in enumerate(poses):
        for c, (label, run) in enumerate(cols):
            p = os.path.join(R, run, 'shots-veglab-bench-max', 'veglab-%s.jpg' % pose)
            x, y = c * W, r * (H + 18)
            im.paste(Image.open(p).convert('RGB').resize((W, H), Image.LANCZOS), (x, y + 18))
            d.text((x + 6, y + 3), '%s  %s' % (label, pose), fill=(255, 255, 255))
    im.save(os.path.join(R, out), quality=88); print(out, im.size)
sheet([('A', 'm-tree-A-max'), ('B', 'm-tree-B-max'), ('C (not equal look)', 'm-tree-C-max')],
      ['forest_in', 'forest_off', 'arb_oak', 'arb_birch', 'arb_spruce', 'arb_pine'], 'sheet-trees-max.jpg')
sheet([('A', 'm-shots-A-max'), ('B', 'm-shots-B-max'), ('C (not equal look)', 'm-shots-C-max')], ['arb_pine_wide', 'arb_spruce_wide'], 'sheet-conifers-wide.jpg')
sheet([('grass A d2', 'm-grass-A-d2-medium'), ('grass G d2', 'm-grass-G-d2-medium')], ['meadow', 'meadow_down'], 'sheet-grass.jpg')
