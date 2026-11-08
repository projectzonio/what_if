#!/usr/bin/env python
"""RG-060 headless route preview: top-down PNG of a nightracer.race-route.v1 file (Pillow; no -I because Pillow lives in user site-packages).

  python -X utf8 tools/racing/preview.py route.json [--net <road-dataset dir>] --out route.png [--px 1400]

The net (tools/worldgen/render_net.py output of an exported road dataset) is drawn grey underneath; without --net the background is blank.
The route is coloured by reference speed (slow red -> fast green), white arrows every ~150 m give the direction, S = start (green square), F = finish (red square),
cyan ticks are checkpoint gates (their length = gate width), magenta bars are sector borders, orange dots mark where a braking zone starts.
"""
import argparse
import importlib.util
import json
import math
import os
import sys

from PIL import Image, ImageDraw


def load_render_net():
    here = os.path.dirname(os.path.abspath(__file__))
    path = os.path.join(here, "..", "worldgen", "render_net.py")
    spec = importlib.util.spec_from_file_location("render_net", path)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def speed_colour(v, vmin, vmax):
    t = max(0.0, min(1.0, (v - vmin) / (vmax - vmin) if vmax > vmin else 1.0))
    return (int(255 * (1 - t) + 40 * t), int(60 + 195 * t), int(60 * (1 - t) + 90 * t))


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("route")
    ap.add_argument("--net", help="road dataset folder (nodes.json, edges.json, provenance.json)")
    ap.add_argument("--out", required=True)
    ap.add_argument("--px", type=int, default=1400)
    a = ap.parse_args(argv)
    with open(a.route, encoding="utf-8") as f:
        r = json.load(f)
    if r.get("schema") != "nightracer.race-route.v1":
        print("preview: not a nightracer.race-route.v1 file", file=sys.stderr)
        return 2
    pts = r["points"]  # [x, z, y, s, curv, width, v, seg]
    xs = [p[0] for p in pts]
    zs = [p[1] for p in pts]
    cx, cz = (min(xs) + max(xs)) / 2, (min(zs) + max(zs)) / 2
    half = max(max(xs) - min(xs), max(zs) - min(zs), 200.0) / 2 * 1.12 + 40
    px = a.px
    if a.net:
        rn = load_render_net()
        tmp = os.path.abspath(a.out) + ".net.tmp.png"  # next to the output (D:), never the C: temp
        rn.main(["--dir", a.net, "--out", tmp, "--px", str(px), "--centre=%f,%f" % (cx, cz), "--span-m", str(half * 2)])
        base = Image.open(tmp).convert("L").point(lambda v: int(v * 0.45 + 20)).convert("RGB")
        os.remove(tmp)
    else:
        base = Image.new("RGB", (px, px), (24, 28, 34))
    sc = px / (2 * half)

    def tf(x, z):
        return ((x - cx + half) * sc, (cz + half - z) * sc)

    dr = ImageDraw.Draw(base)
    vmax = max(p[6] for p in pts) or 1.0
    vmin = min(p[6] for p in pts)
    for i in range(len(pts) - 1):
        dr.line([tf(pts[i][0], pts[i][1]), tf(pts[i + 1][0], pts[i + 1][1])], fill=speed_colour((pts[i][6] + pts[i + 1][6]) / 2, vmin, vmax), width=5)

    def at(s):
        lo, hi = 0, len(pts) - 1
        while hi - lo > 1:
            m = (lo + hi) // 2
            if pts[m][3] <= s:
                lo = m
            else:
                hi = m
        return pts[lo], pts[hi]

    # direction arrows
    s = 75.0
    length = r["length_m"]
    while s < length:
        p0, p1 = at(s)
        dx, dz = p1[0] - p0[0], p1[1] - p0[1]
        n = math.hypot(dx, dz)
        if n > 1e-6:
            dx, dz = dx / n, dz / n
            x, y = tf(p0[0], p0[1])
            ux, uy = dx, -dz  # screen direction
            L = 9
            tip = (x + ux * L, y + uy * L)
            l = (x - ux * L * 0.6 - uy * L * 0.6, y - uy * L * 0.6 + ux * L * 0.6)
            rr = (x - ux * L * 0.6 + uy * L * 0.6, y - uy * L * 0.6 - ux * L * 0.6)
            dr.polygon([tip, l, rr], fill=(255, 255, 255))
        s += max(150.0, length / 40)

    def gate(g, col, w=2):
        nx, nz = -g["dz"], g["dx"]  # left of the driving direction
        h = g["width_m"] / 2
        dr.line([tf(g["x"] - nx * h, g["z"] - nz * h), tf(g["x"] + nx * h, g["z"] + nz * h)], fill=col, width=w)

    for g in r["checkpoints"]:
        gate(g, (60, 220, 255))
    for sec in r["sectors"][:-1]:
        g = at(sec["s1"])[0]
        p0, p1 = at(sec["s1"])
        dx, dz = p1[0] - p0[0], p1[1] - p0[1]
        n = math.hypot(dx, dz) or 1.0
        hh = 22
        nx, nz = -dz / n, dx / n
        dr.line([tf(p0[0] - nx * hh, p0[1] - nz * hh), tf(p0[0] + nx * hh, p0[1] + nz * hh)], fill=(255, 60, 255), width=4)
    for b in r["brake_points"]:
        p0 = at(b["s"])[0]
        x, y = tf(p0[0], p0[1])
        dr.ellipse([x - 5, y - 5, x + 5, y + 5], fill=(255, 150, 0), outline=(0, 0, 0))
    for g, col, label in ((r["start"], (60, 255, 90), "S"), (r["finish"], (255, 60, 60), "F")):
        x, y = tf(g["x"], g["z"])
        off = -12 if label == "S" else 12
        dr.rectangle([x - 8 + off, y - 8, x + 8 + off, y + 8], fill=col, outline=(0, 0, 0))
        dr.text((x - 3 + off, y - 5), label, fill=(0, 0, 0))
    # legend
    dr.text((14, 12), "%s  %.0f m  laps %d  %s" % (r["type"], length, r["laps"], r["source"]["kind"]), fill=(255, 255, 255))
    dr.text((14, 26), "speed: red slow .. green fast (max %.0f km/h)   cyan ticks = checkpoint gates (%d)   magenta = sector borders   orange = brake zone starts (%d)"
            % (vmax * 3.6, len(r["checkpoints"]), len(r["brake_points"])), fill=(220, 220, 220))
    dr.text((14, 40), r["source"]["note"][:150], fill=(160, 160, 170))
    bar = 1000 if half > 2000 else (500 if half > 800 else (100 if half > 150 else 50))
    bx, by = 20, px - 25
    dr.line([(bx, by), (bx + bar * sc, by)], fill=(255, 255, 255), width=3)
    dr.text((bx, by - 14), "%d m" % bar, fill=(255, 255, 255))
    base.save(a.out)
    print("preview: wrote", a.out)
    return 0


if __name__ == "__main__":
    sys.exit(main())
