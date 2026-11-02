#!/usr/bin/env python
"""RG-110 debug view for agents: top-down PNG of a road-dataset v1 folder (Pillow). Classes coloured, junctions dotted, bridges marked.

  (Pillow lives in the user site-packages: no -I)
  python -X utf8 tools/worldgen/render_net.py --dir artifacts/worldgen/gen-1 [--out gen-1.png] [--px 1600] [--centre X,Z --span-m 3000]  (zoom, RG-116)

Colours: motorway red, primary orange, secondary yellow, local light grey, link magenta; bridge edges are drawn thicker with a blue outline;
junction nodes (degree >= 3) are white dots (interchange nodes green); ends of roads are small grey squares. Scale bar 1 km bottom left.
"""
import argparse
import json
import os
import sys

from PIL import Image, ImageDraw

COLOURS = {"motorway": (230, 60, 50), "primary": (240, 150, 40), "secondary": (235, 215, 70), "local": (170, 170, 180), "track": (120, 100, 80), "link": (220, 70, 220)}
WIDTH = {"motorway": 5, "primary": 4, "secondary": 3, "local": 2, "track": 1, "link": 3}


def load(d, name):
    with open(os.path.join(d, name + ".json"), encoding="utf-8") as f:
        return json.load(f)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--dir", required=True)
    ap.add_argument("--out")
    ap.add_argument("--px", type=int, default=1600)
    ap.add_argument("--centre", help="x,z of the view centre in metres (zoom); default the world centre")
    ap.add_argument("--span-m", type=float, help="side of the square view in metres; default the whole world")
    a = ap.parse_args(argv)
    prov = load(a.dir, "provenance")
    nodes = load(a.dir, "nodes")["items"]
    edges = load(a.dir, "edges")["items"]
    size = float(prov["window"]["size_km"]) * 1000.0
    half = (a.span_m / 2) if a.span_m else size / 2 + 100
    cx, cz = (float(v) for v in a.centre.split(",")) if a.centre else (0.0, 0.0)
    px = a.px
    sc = px / (2 * half)

    def tf(x, z):
        return ((x - cx + half) * sc, (cz + half - z) * sc)

    img = Image.new("RGB", (px, px), (24, 28, 34))
    dr = ImageDraw.Draw(img)
    # world frame
    x0, y0 = tf(-size / 2, size / 2)
    x1, y1 = tf(size / 2, -size / 2)
    dr.rectangle([x0, y0, x1, y1], outline=(70, 80, 90))
    order = ["track", "local", "secondary", "primary", "link", "motorway"]
    for cls in order:
        for e in edges:
            if e["class"] != cls:
                continue
            c = e["centreline"]
            pts = [tf(c[i], c[i + 2]) for i in range(0, len(c), 3)]
            if e["span"] == "bridge":
                dr.line(pts, fill=(60, 130, 255), width=WIDTH[cls] + 6)
            dr.line(pts, fill=COLOURS.get(cls, (255, 255, 255)), width=WIDTH[cls])
    for n in nodes:
        x, y = tf(n["pos"][0], n["pos"][2])
        if n["degree"] >= 3:
            r = 4 if n["kind"] == "interchange" else 2.5
            col = (80, 255, 120) if n["kind"] == "interchange" else (255, 255, 255)
            dr.ellipse([x - r, y - r, x + r, y + r], fill=col)
        elif n["degree"] == 1:
            dr.rectangle([x - 1.5, y - 1.5, x + 1.5, y + 1.5], fill=(150, 150, 150))
    bx, by = 20, px - 25
    bar = 1000 if half > 2000 else (500 if half > 600 else 100)
    dr.line([(bx, by), (bx + bar * sc, by)], fill=(255, 255, 255), width=3)
    dr.text((bx, by - 14), "1 km" if bar == 1000 else "%d m" % bar, fill=(255, 255, 255))
    out = a.out or os.path.join(a.dir, "net.png")
    img.save(out)
    print("render_net: wrote", out, "(%d edges, %d nodes)" % (len(edges), len(nodes)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
