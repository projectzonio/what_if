"""Draws a schematic SVG map of the RG-036 playground from the generated `world` test report (tables centre_line, boxes, road_sections + the markers section).
Usage: python -X utf8 tools/game-unity/playground-map.py <world.json> <out.svg>
Everything drawn comes from the report, which comes from PlaygroundSpec; nothing is hand-placed here."""
import json, sys

rep = json.load(open(sys.argv[1], encoding="utf-8"))
tables = {t["name"]: t for t in rep["tables"]}
cl = [[float(c) for c in r["cells"]] for r in tables["centre_line"]["rows"]]          # s, x, y, z, heading, slope
boxes = [r["cells"] for r in tables["boxes"]["rows"]]                                    # name, cx, cz, sx, sz, top, surface
secs = [r["cells"] for r in tables["road_sections"]["rows"]]
S = 1.6                                                                                  # px per metre
minx, maxx, minz, maxz = -110, 220, -260, 120
W, H = (maxx - minx) * S, (maxz - minz) * S
X = lambda x: (x - minx) * S
Z = lambda z: (maxz - z) * S
col = {"dry_asphalt": "#a0a0aa", "wet_asphalt": "#4d4f5e", "gravel": "#b89c78", "grass": "#8bbd85", "wall": "#6b5b4b", "-": "#999"}
o = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{W:.0f}" height="{H:.0f}" viewBox="0 0 {W:.0f} {H:.0f}" font-family="sans-serif" font-size="10">',
     f'<rect width="{W:.0f}" height="{H:.0f}" fill="{col["grass"]}"/>']
for n, cx, cz, sx, sz, top, surf in boxes:
    if n == "Slab_Grass":
        continue
    cx, cz, sx, sz = map(float, (cx, cz, sx, sz))
    o.append(f'<rect x="{X(cx - sx / 2):.1f}" y="{Z(cz + sz / 2):.1f}" width="{sx * S:.1f}" height="{sz * S:.1f}" fill="{col.get(surf, "#999")}" stroke="#555" stroke-width="0.5"><title>{n}</title></rect>')
    o.append(f'<text x="{X(cx - sx / 2) + 2:.1f}" y="{Z(cz + sz / 2) + 10:.1f}" fill="#222">{n}</text>')
pts = " ".join(f"{X(p[1]):.1f},{Z(p[3]):.1f}" for p in cl + [cl[0]])
o.append(f'<polyline points="{pts}" fill="none" stroke="{col["dry_asphalt"]}" stroke-width="{12 * S:.1f}" stroke-linejoin="round"/>')
for name, s0, s1, surf in secs:                                                          # wet / gravel sections on top
    if surf == "dry_asphalt":
        continue
    seg = [p for p in cl if float(s0) <= p[0] <= float(s1)]
    if len(seg) > 1:
        o.append(f'<polyline points="{" ".join(f"{X(p[1]):.1f},{Z(p[3]):.1f}" for p in seg)}" fill="none" stroke="{col[surf]}" stroke-width="{12 * S:.1f}"/>')
o.append(f'<polyline points="{pts}" fill="none" stroke="#fff" stroke-width="0.6" stroke-dasharray="4 4"/>')
for m in rep["markers"]:
    o.append(f'<circle cx="{X(m["x"]):.1f}" cy="{Z(m["z"]):.1f}" r="2.5" fill="#d33"/>')
    if m["element"] not in ("checkpoint",):
        o.append(f'<text x="{X(m["x"]) + 4:.1f}" y="{Z(m["z"]) - 3:.1f}" fill="#111">{m["name"].replace("Marker_", "")}</text>')
o.append(f'<text x="8" y="14" font-size="12" fill="#111">NightRacer playground, layout {rep["layoutHash"]} (x east, z north, 1 px = {1 / S:.2f} m)</text>')
o.append("</svg>")
open(sys.argv[2], "w", encoding="utf-8").write("\n".join(o))
print("wrote", sys.argv[2])
