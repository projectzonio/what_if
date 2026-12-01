#!/usr/bin/env python
"""RG-107 OSM extractor: tiled Overpass fetch (cached) -> road-geometry dataset nightracer.worldgen.road-dataset.v1 (stdlib only).

OSM is used to LEARN RULES only (ADR-032): the dataset stays outside Git (artifacts/, git-ignored), raw Overpass answers stay in the shared
asset store, opendata/ (ADR-018, tools/assets/store_paths.py; override: env WHATIF_ASSET_STORE or NR_OPENDATA_DIR). Licence: ODbL 1.0, credit "© OpenStreetMap contributors".

Commands (run from the repo root):
  python -X utf8 -I tools/worldgen/osm_extract.py all [--window ustinad]   fetch (cache) + build + validate + stats; re-runs need no network
  python -X utf8 -I tools/worldgen/osm_extract.py fetch                    only the Overpass tiles and the DEM tiles into the cache
  python -X utf8 -I tools/worldgen/osm_extract.py build                    cache -> artifacts/worldgen/osm-<window>/ (then validate_dataset.py, dataset_stats.py)
"""
import argparse
import hashlib
import json
import os
import socket
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dem  # noqa: E402
import graph  # noqa: E402

sys.path.append(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "assets"))  # appended, so no tools/assets module shadows a worldgen one
import store_paths  # noqa: E402

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
EXTRACTOR_VERSION = "rg107-1"
OVERPASS_URL = "https://overpass-api.de/api/interpreter"
OVERPASS_URLS = (OVERPASS_URL, "https://overpass.private.coffee/api/interpreter")
USER_AGENT = "NightRacer-worldgen/0.1 (personal noncommercial research; rules only, ADR-032)"
HIGHWAY_RE = "^(motorway|motorway_link|trunk|trunk_link|primary|primary_link|secondary|secondary_link|tertiary|tertiary_link|unclassified|residential|living_street|track)$"
OSM_LICENCE = ("ODbL 1.0 (https://opendatacommons.org/licenses/odbl/1-0/); credit: © OpenStreetMap contributors "
               "(https://www.openstreetmap.org/copyright). Used to learn rules only; the derived dataset is not redistributed.")
WINDOWS = {  # name -> (centre lat, centre lon, size km, default tiles_n)
    "ustinad": (50.66, 14.04, 60.0, 6),            # Usti nad Labem: D8 + tunnels (Ceske stredohori), city, villages, Krusne hory foothills
    "jp_mountains": (35.22, 139.02, 20.0, 2),      # Japan: Hakone / Mt. Fuji foothills winding touge
    "cn_mountains": (29.08, 110.48, 20.0, 2),      # China: Zhangjiajie / Tianmen karst mountain passes
    "cn_megacity": (31.23, 121.47, 10.0, 2),       # China: Shanghai core dense arterial + elevated expressways
    "us_megacity": (34.05, -118.24, 12.0, 2),      # USA: Los Angeles downtown grid + freeway interchanges
    "eu_metropolis": (48.86, 2.35, 12.0, 2),       # Europe: Paris historic center + Peripherique ring
    "eu_rural": (47.82, 11.75, 25.0, 2),           # Europe: Bavaria / Alps foothills countryside + villages
    "arab_city_desert": (25.15, 55.25, 20.0, 2),   # Arab world: Dubai coastal superhighways + desert edge
    "africa_mixed": (-33.96, 18.46, 20.0, 2),      # Africa: Cape Town urban + Table Mountain escarpment
    "island_roads": (28.32, -16.55, 20.0, 2),      # Island: Tenerife volcanic mountain + coastal roads
    "alps_passes": (46.53, 10.45, 20.0, 2),        # Alps: Stelvio / Ortler high mountain passes
    "himalayas_valleys": (28.60, 83.65, 20.0, 2),  # Himalayas: Kali Gandaki deep valley & mountain road
    "andes_cordillera": (-32.83, -70.08, 20.0, 2), # Andes: Paso Los Libertadores switchbacks
    "danube_gorge": (44.62, 22.28, 20.0, 2),       # Danube: Iron Gates river gorge
    "rhine_gorge": (50.15, 7.72, 20.0, 2),         # Rhine: Middle Rhine river gorge
    "grand_canyon": (36.08, -112.12, 20.0, 2),     # Grand Canyon: South/North Rim & Colorado gorge
    "sahara_erg_atlas": (31.15, -4.02, 20.0, 2),   # Sahara: Erg Chebbi desert dunes & oases
    "mojave_desert": (36.25, -116.82, 20.0, 2),    # Mojave: Death Valley desert basin
}
PAUSE_S = 8.0


def window_spec(name):
    entry = WINDOWS[name]
    if len(entry) == 3:
        return entry[0], entry[1], entry[2], 6
    return entry


def opendata_dir():
    """OSM/DEM cache folder from the shared asset store (ADR-018): WHATIF_ASSET_STORE/opendata -> NR_OPENDATA_DIR -> D:/workspace/shared-assets/opendata."""
    return str(store_paths.opendata_root())


def make_query(bbox):
    s, w, n, e = bbox
    return ('[out:xml][timeout:300];\nway["highway"~"%s"](%.6f,%.6f,%.6f,%.6f)->.w;\n.w out body;\nnode(w.w);\nout skel qt;\n' % (HIGHWAY_RE, s, w, n, e))


def _ipv4_only():
    """overpass-api.de answers on IPv6 too, but the TLS handshake over it stalled on this notebook: resolve A records only."""
    real = socket.getaddrinfo

    def v4(host, port, family=0, type=0, proto=0, flags=0):
        return real(host, port, socket.AF_INET, type, proto, flags)
    socket.getaddrinfo = v4
    return real


def fetch_tile(bbox, path, log=print, attempts=7):
    """One Overpass request, cached: an existing file with its sidecar is returned without any network use."""
    side = path + ".meta.json"
    if os.path.exists(path) and os.path.exists(side):
        with open(side, encoding="utf-8") as f:
            return json.load(f)
    query = make_query(bbox)
    body = urllib.parse.urlencode({"data": query}).encode()
    url = OVERPASS_URL
    for attempt in range(1, attempts + 1):
        url = OVERPASS_URLS[(attempt - 1) % len(OVERPASS_URLS)]
        try:
            req = urllib.request.Request(url, data=body, headers={"User-Agent": USER_AGENT})
            with urllib.request.urlopen(req, timeout=400) as r:
                data = r.read()
            if b"</osm>" not in data[-200:] or b"<remark>" in data:
                raise RuntimeError("incomplete or error answer: %r" % data[-300:])
            break
        except (urllib.error.URLError, OSError, RuntimeError) as ex:
            log("overpass (%s): attempt %d/%d failed: %s" % (url, attempt, attempts, ex))
            if attempt == attempts:
                raise
            time.sleep(max(PAUSE_S, 15.0 * attempt if len(OVERPASS_URLS) > 1 else 60.0 * attempt))
    tmp = path + ".part"
    with open(tmp, "wb") as f:
        f.write(data)
    os.replace(tmp, path)
    osm_base = None
    head = data[:1500].decode("utf-8", "replace")
    k = head.find("osm_base=")
    if k >= 0:
        osm_base = head[k + 10:k + 10 + 20]
    meta = {"kind": "overpass-tile", "url": url, "query": query, "date": time.strftime("%Y-%m-%d", time.gmtime()), "bytes": len(data),
            "sha256": hashlib.sha256(data).hexdigest(), "licence": OSM_LICENCE, "osm_base": osm_base, "bbox": list(bbox), "file": os.path.basename(path)}
    with open(side, "w", encoding="utf-8") as f:
        json.dump(meta, f, indent=1)
    return meta


def fetch_all(window, tiles_n, osm_dir, log=print):
    os.makedirs(osm_dir, exist_ok=True)
    metas = []
    for i, bbox in enumerate(window.tiles(tiles_n)):
        path = os.path.join(osm_dir, "tile_%02d.osm" % i)
        cached = os.path.exists(path) and os.path.exists(path + ".meta.json")
        log("overpass tile %d/%d %s" % (i + 1, tiles_n * tiles_n, "(cache)" if cached else "(fetch)"))
        metas.append(fetch_tile(bbox, path, log))
        if not cached:
            time.sleep(PAUSE_S)
    return metas


def parse_osm_xml(paths, nodes=None, ways=None):
    """Streams Overpass XML files into nodes {id: (lat, lon)} and ways {id: {id, nds, tags}} (duplicates from tile overlap collapse by id)."""
    nodes = {} if nodes is None else nodes
    ways = {} if ways is None else ways
    for p in paths:
        src = p if hasattr(p, "read") else open(p, "rb")
        try:
            for _, el in ET.iterparse(src, events=("end",)):
                if el.tag == "node":
                    nodes[int(el.get("id"))] = (float(el.get("lat")), float(el.get("lon")))
                    el.clear()
                elif el.tag == "way":
                    wid = int(el.get("id"))
                    if wid not in ways:
                        ways[wid] = {"id": wid, "nds": [int(c.get("ref")) for c in el.findall("nd")],
                                     "tags": {c.get("k"): c.get("v") for c in el.findall("tag")}}
                    el.clear()
        finally:
            if not hasattr(p, "read"):
                src.close()
    return nodes, ways


def _dump(path, obj):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(obj, f, separators=(",", ":"), allow_nan=False)


def build_dataset(window, osm_metas, dem_metas, osm_dir, dem_dir, out_dir, tiles_n, log=print):
    t0 = time.time()
    nodes_ll, ways = parse_osm_xml([os.path.join(osm_dir, m["file"]) for m in osm_metas])
    log("parsed %d nodes, %d ways in %.0f s" % (len(nodes_ll), len(ways), time.time() - t0))
    nodes, edges = graph.build_graph(nodes_ll, list(ways.values()), window)
    n_osm_nodes = len(nodes_ll)
    del nodes_ll
    log("graph: %d nodes, %d edges" % (len(nodes), len(edges)))
    land_dem = [m for m in dem_metas if not m.get("ocean_404")]
    ocean_dem = [m for m in dem_metas if m.get("ocean_404")]
    ocean_cells = [(m["lat"], m["lon"]) for m in ocean_dem if "lat" in m and "lon" in m]
    demset = dem.DemSet([os.path.join(dem_dir, m["file"]) for m in land_dem], ocean_cells=ocean_cells)

    def height_fn(x, z):
        lat, lon = window.unproject(x, z)
        return demset.height(lat, lon)

    graph.apply_heights(edges, height_fn)
    graph.finish_nodes(nodes, edges)
    profs = graph.profiles(edges)
    juncs = graph.junction_records(nodes, edges)
    spans = graph.span_records(nodes, edges)
    log("dem: %d height queries, %d voids; %d junctions, %d spans (%.0f s)" % (demset.queries, demset.voids, len(juncs), len(spans), time.time() - t0))
    for e in edges:
        for k in ("pts", "_xz", "_s", "_y", "_dem"):
            del e[k]
    os.makedirs(out_dir, exist_ok=True)
    sch = graph.SCHEMA
    _dump(os.path.join(out_dir, "nodes.json"), {"schema": sch, "items": nodes})
    _dump(os.path.join(out_dir, "edges.json"), {"schema": sch, "items": edges})
    _dump(os.path.join(out_dir, "profiles.json"), {"schema": sch, "items": profs})
    _dump(os.path.join(out_dir, "junctions.json"), {"schema": sch, "items": juncs})
    _dump(os.path.join(out_dir, "spans.json"), {"schema": sch, "items": spans})
    bases = sorted(m["osm_base"] for m in osm_metas if m.get("osm_base"))
    s, w, n, e = window.bbox
    dem_credit = (land_dem[0] if land_dem else dem_metas[0])["credit"]
    dem_info = {"licence": dem.DEM_LICENCE, "credit": dem_credit, "voids": demset.voids, "queries": demset.queries}
    if ocean_dem:
        dem_info["ocean_missing_tiles"] = [m["file"] for m in ocean_dem]
    prov = {"schema": sch, "adr": "ADR-030/031/032 (accepted 2026-10-29)", "extractor": {"script": "tools/worldgen/osm_extract.py", "version": EXTRACTOR_VERSION},
            "date": time.strftime("%Y-%m-%d", time.gmtime()), "purpose": "learn road rules only; no real road shape goes into the game (ADR-032)",
            "window": {"name": window.name, "centre_lat": window.lat0, "centre_lon": window.lon0, "size_km": window.size_km,
                       "bbox_south_west_north_east": [round(v, 6) for v in (s, w, n, e)],
                       "frame": "local equirectangular, metres, x east, y up, z north, origin at the centre (not the ADR-015 KN5 mapping)"},
            "parameters": {"overpass_tiles": "%dx%d" % (tiles_n, tiles_n), "highway_filter": HIGHWAY_RE, "service_roads_fetched": False, "step_m": graph.STEP_M,
                           "curvature_baseline_m": graph.CURV_HALF_M, "grade_baseline_m": graph.GRADE_HALF_M},
            "osm": {"licence": OSM_LICENCE, "osm_base_first": bases[0] if bases else None, "osm_base_last": bases[-1] if bases else None},
            "dem": dem_info,
            "counts": {"nodes": len(nodes), "edges": len(edges), "junctions": len(juncs), "spans": len(spans), "osm_nodes_read": n_osm_nodes, "osm_ways_read": len(ways)},
            "sources": [{k: m[k] for k in ("kind", "url", "date", "bytes", "sha256", "licence", "file") if k in m} | ({"credit": m["credit"]} if "credit" in m else {})
                        | ({"osm_base": m.get("osm_base"), "bbox": m["bbox"]} if m["kind"] == "overpass-tile" else {}) for m in list(osm_metas) + list(land_dem)]}
    _dump(os.path.join(out_dir, "provenance.json"), prov)
    return prov


def run_window(name, cmd, tiles_override=None, out_override=None):
    lat0, lon0, size, default_tiles = window_spec(name)
    tiles_n = tiles_override if tiles_override is not None else default_tiles
    window = graph.Window(name, lat0, lon0, size)
    base = opendata_dir()
    osm_dir = os.path.join(base, "osm-%s" % name)
    dem_dir = os.path.join(base, "dem")
    out_dir = out_override or os.path.join(REPO, "artifacts", "worldgen", "osm-%s" % name)
    print("=== window %s (%.4f, %.4f, %.1f km, %dx%d tiles) ===" % (name, lat0, lon0, size, tiles_n, tiles_n), flush=True)
    if cmd in ("fetch", "all", "build"):
        osm_metas = fetch_all(window, tiles_n, osm_dir)  # cached tiles do not touch the network
        dem_metas = dem.fetch_tiles(window.bbox, dem_dir)
    if cmd in ("build", "all"):
        build_dataset(window, osm_metas, dem_metas, osm_dir, dem_dir, out_dir, tiles_n)
    if cmd == "all":
        import dataset_stats
        import validate_dataset
        rc = validate_dataset.main(["--dir", out_dir])
        if rc != 0:
            return rc
        return dataset_stats.main(["--dir", out_dir])
    return 0


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("cmd", choices=["fetch", "build", "all"])
    ap.add_argument("--window", default="ustinad", choices=sorted(WINDOWS) + ["all"])
    ap.add_argument("--tiles", type=int, default=None, help="Overpass tiles per side (default per window: 6 for ustinad, 2 for sample windows)")
    ap.add_argument("--out", default=None, help="output folder (default artifacts/worldgen/osm-<window>; invalid with --window all)")
    a = ap.parse_args(argv)
    if a.window == "all" and a.out is not None:
        ap.error("--out cannot be combined with --window all")
    _ipv4_only()
    names = list(WINDOWS) if a.window == "all" else [a.window]
    rc = 0
    for name in names:
        r = run_window(name, a.cmd, a.tiles, a.out)
        if r != 0:
            rc = r
    return rc


if __name__ == "__main__":
    sys.exit(main())
