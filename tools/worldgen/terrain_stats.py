#!/usr/bin/env python3
"""RG-118: grade p50/p95 per road class of generated worlds against the fitted rule p50/p99 and Sierra.
RG-123: smallest vertical radius per class (crest / sag, from profiles.json) with the lowest lift-off speed sqrt(g R) and the design minimum.

Stdlib only. Reads edges.json centrelines (flat x,y,z triples) from one or more CLI output
directories, weights each segment grade by its horizontal length and prints one table.
The km shares of cut/fill/tunnel/viaduct and max cut/fill come from the CLI (--terrain-stats,
terrain-stats.json) and are not repeated here.

usage: terrain_stats.py --rules artifacts/worldgen/world-rules.json <out-dir> [<out-dir> ...]
"""
import argparse
import json
import math
import os

SIERRA = (4.6, 12.4)  # Sierra reference grade p50/p95 in %: measured in race_game on a private NightRacer map (D-045), a reference number only, no data from it here
ORDER = ["motorway", "link", "primary", "secondary", "local"]


def weighted_pct(pairs, q):
    """pairs = [(value, weight)], q in 0..1 -> weighted quantile."""
    if not pairs:
        return None
    pairs = sorted(pairs)
    total = sum(w for _, w in pairs)
    acc = 0.0
    for v, w in pairs:
        acc += w
        if acc >= q * total:
            return v
    return pairs[-1][0]


def grades(out_dir):
    with open(os.path.join(out_dir, "edges.json"), encoding="utf-8") as f:
        items = json.load(f)["items"]
    by_cls = {}
    for e in items:
        c = e["centreline"]
        lst = by_cls.setdefault(e["class"], [])
        for i in range(0, len(c) - 3, 3):
            dx, dy, dz = c[i + 3] - c[i], c[i + 4] - c[i + 1], c[i + 5] - c[i + 2]
            h = math.hypot(dx, dz)
            if h > 1e-6:
                lst.append((abs(dy) / h * 100.0, h))
    return by_cls


VRADIUS_MIN = {"motorway": (6000, 3000), "link": (1000, 600), "primary": (2500, 1500), "secondary": (1200, 800), "local": (400, 300), "track": (200, 150)}


def vradii(out_dir):
    """class -> [min crest radius, min sag radius] over the edges of one dataset (None when the dataset has no vradius fields)."""
    try:
        with open(os.path.join(out_dir, "edges.json"), encoding="utf-8") as f:
            cls = {e["id"]: e["class"] for e in json.load(f)["items"]}
        with open(os.path.join(out_dir, "profiles.json"), encoding="utf-8") as f:
            profs = json.load(f)["items"]
    except OSError:
        return {}
    out = {}
    for p in profs:
        for j, k in enumerate(("vradius_crest_min_m", "vradius_sag_min_m")):
            v = p.get(k)
            if v is not None:
                cur = out.setdefault(cls[p["edge"]], [None, None])
                cur[j] = v if cur[j] is None else min(cur[j], v)
    return out


def liftoff_kmh(r):
    return None if r is None else math.sqrt(9.81 * r) * 3.6


def fmt(v):
    return "  -  " if v is None else "%5.1f" % v


def _quantile(sorted_vals, q):
    if not sorted_vals:
        return None
    idx = min(len(sorted_vals) - 1, max(0, int(round(q * (len(sorted_vals) - 1)))))
    return sorted_vals[idx]


def dem_geomorphology(window, demset, grid_n=101):
    """Compute DEM elevation & slope quantiles on a uniform grid_n x grid_n over window."""
    half = window.size_km * 500.0
    step = (window.size_km * 1000.0) / max(1, grid_n - 1)
    grid = []
    elevs = []
    for j in range(grid_n):
        z = -half + j * step
        row = []
        for i in range(grid_n):
            x = -half + i * step
            lat, lon = window.unproject(x, z)
            h = demset.height(lat, lon)
            row.append(h)
            elevs.append(h)
        grid.append(row)
    slopes_pct = []
    for j in range(1, grid_n - 1):
        for i in range(1, grid_n - 1):
            dz_dx = (grid[j][i + 1] - grid[j][i - 1]) / (2.0 * step)
            dz_dz = (grid[j + 1][i] - grid[j - 1][i]) / (2.0 * step)
            slopes_pct.append(math.hypot(dz_dx, dz_dz) * 100.0)
    elevs.sort()
    slopes_pct.sort()
    slopes_deg = [math.degrees(math.atan(s / 100.0)) for s in slopes_pct]
    e_min, e_p05, e_p50, e_p95, e_max = elevs[0], _quantile(elevs, 0.05), _quantile(elevs, 0.50), _quantile(elevs, 0.95), elevs[-1]
    return {
        "window": window.name,
        "size_km": window.size_km,
        "grid_n": grid_n,
        "step_m": round(step, 2),
        "samples": len(elevs),
        "voids": demset.voids,
        "elevation_m": {
            "min": round(e_min, 2),
            "p05": round(e_p05, 2),
            "p50": round(e_p50, 2),
            "p95": round(e_p95, 2),
            "max": round(e_max, 2),
            "relief_span_m": round(e_max - e_min, 2),
            "relief_p95_p05_m": round(e_p95 - e_p05, 2),
        },
        "slope_pct": {
            "p50": round(_quantile(slopes_pct, 0.50), 2),
            "p95": round(_quantile(slopes_pct, 0.95), 2),
            "p99": round(_quantile(slopes_pct, 0.99), 2),
            "max": round(slopes_pct[-1], 2),
        },
        "slope_deg": {
            "p50": round(_quantile(slopes_deg, 0.50), 2),
            "p95": round(_quantile(slopes_deg, 0.95), 2),
            "p99": round(_quantile(slopes_deg, 0.99), 2),
        },
    }


def run_dem_geomorphology(window_names, out_path, grid_n=101):
    import sys
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import dem
    import graph
    import osm_extract

    dem_dir = os.path.join(osm_extract.opendata_dir(), "dem")
    results = {}
    for name in window_names:
        lat0, lon0, size_km, _ = osm_extract.window_spec(name)
        win = graph.Window(name, lat0, lon0, size_km)
        files = [os.path.join(dem_dir, dem.tile_file(lat, lon)) for lat, lon in dem.tile_names(win.bbox)]
        existing = [p for p in files if os.path.exists(p)]
        demset = dem.DemSet(existing)
        results[name] = dem_geomorphology(win, demset, grid_n=grid_n)
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"schema": "nightracer.worldgen.geomorphology.v1", "windows": results}, f, indent=2)
    print("wrote geomorphology for %d window(s) to %s" % (len(results), out_path))


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--rules", default=None)
    ap.add_argument("--dem-geomorphology", action="store_true")
    ap.add_argument("--windows", default=None, help="comma-separated window names for --dem-geomorphology")
    ap.add_argument("--out", default=None, help="output JSON path for --dem-geomorphology")
    ap.add_argument("--grid-n", type=int, default=101)
    ap.add_argument("dirs", nargs="*")
    a = ap.parse_args()
    if a.dem_geomorphology:
        if not a.windows or not a.out:
            ap.error("--dem-geomorphology requires --windows and --out")
        run_dem_geomorphology([w.strip() for w in a.windows.split(",") if w.strip()], a.out, grid_n=a.grid_n)
        return
    if not a.rules or not a.dirs:
        ap.error("--rules and <dirs> are required unless --dem-geomorphology is set")
    with open(a.rules, encoding="utf-8") as f:
        rules = json.load(f)["classes"]
    pooled = {}
    for d in a.dirs:
        for cls, lst in grades(d).items():
            pooled.setdefault(cls, []).extend(lst)
    print("grade %% (length-weighted, %d world(s)); rule = fitted p50/p99; Sierra = %.1f/%.1f" % ((len(a.dirs),) + SIERRA))
    print("%-10s %7s %6s %6s | %8s %8s" % ("class", "km", "p50", "p95", "rule p50", "rule p99"))
    for cls in ORDER + sorted(set(pooled) - set(ORDER)):
        lst = pooled.get(cls)
        if not lst:
            continue
        g = rules.get(cls, {}).get("grade", {})
        km = sum(w for _, w in lst) / 1000.0
        print("%-10s %7.1f %6s %6s | %8s %8s" % (cls, km, fmt(weighted_pct(lst, 0.5)), fmt(weighted_pct(lst, 0.95)),
                                                fmt(g.get("p50")), fmt(g.get("p99"))))
    vr = {}
    for d in a.dirs:
        for cls, (c, s) in vradii(d).items():
            cur = vr.setdefault(cls, [None, None])
            for j, v in enumerate((c, s)):
                if v is not None:
                    cur[j] = v if cur[j] is None else min(cur[j], v)
    if vr:
        print()
        print("vertical radius (min over %d world(s)); lift-off = sqrt(g R) of the crest" % len(a.dirs))
        print("%-10s %9s %9s %12s | %9s %9s" % ("class", "crest m", "sag m", "lift-off km/h", "min crest", "min sag"))
        for cls in ORDER + sorted(set(vr) - set(ORDER)):
            if cls in vr:
                c, s = vr[cls]
                m = VRADIUS_MIN.get(cls, (None, None))
                print("%-10s %9s %9s %12s | %9s %9s" % (cls, "-" if c is None else "%.0f" % c, "-" if s is None else "%.0f" % s,
                                                       fmt(liftoff_kmh(c)), m[0], m[1]))
    allg = [p for lst in pooled.values() for p in lst]
    print("%-10s %7.1f %6s %6s | Sierra   %5.1f %5.1f (p50/p95)" % (("all", sum(w for _, w in allg) / 1000.0,
                                                                    fmt(weighted_pct(allg, 0.5)), fmt(weighted_pct(allg, 0.95))) + SIERRA))


if __name__ == "__main__":
    main()
