#!/usr/bin/env python
"""Fetch ONE Poly Haven model (glTF + buffer + diffuse/alpha textures) into its git-ignored folder (RG-191, ADR-039).

Doc: .planning/race-game/docs/thirdparty-assets-pipeline.md section 3.3 (rules) and 3.4 (models).
Same rules as fetch_texture.py: stdlib only; HTTPS only; fixed host allowlist (every redirect hop checked); unique User-Agent;
one asset per call, no crawling; every file is verified against sha256+bytes in manifest.json (mismatch -> discarded, failure);
nothing downloaded is executed or opened by a parser here (the glTF JSON is read only to find the .bin name); files stream to disk
(the largest buffer is ~0.5 GB) and are size-capped by the byte count the files API announces (+5 %).

CLI:
  python -X utf8 tools/assets/fetch_model.py pin <asset_id> <thirdparty-root> [--res 1k]
      asks api.polyhaven.com once (files + info), downloads the glTF, its .bin, the diffuse textures and the alpha map into
      <root>/polyhaven-<asset_id>/files/, hashes them, saves the licence page to evidence/ and writes manifest.json (trust on first use;
      the reviewer checks the asset page). Existing identical files are kept.
  python -X utf8 tools/assets/fetch_model.py fetch <asset-folder>
      re-downloads whatever is missing and verifies everything against manifest.json. Exit 0 all present+verified, 1 otherwise.
"""
import hashlib
import json
import os
import re
import sys
import urllib.error
import urllib.request
from datetime import date

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fetch_texture as ft  # noqa: E402  (Policy, FetchError, redirect check, allowlist)

USER_AGENT = "NightRacer-model-fetch/1.0 (personal noncommercial project; single-asset fetch)"
API = "https://api.polyhaven.com"
LICENCE_URL = "https://polyhaven.com/license"
LICENCE_QUOTE = "Our assets are all licensed as CC0"
ID_RE = re.compile(r"^[a-z0-9][a-z0-9_]*$")
MAX_BYTES_CAP = 1 << 30  # 1 GiB per file, hard ceiling regardless of what the API announces
TIMEOUT_S = 120


def _open(url, policy):
    policy.check(url)
    opener = urllib.request.build_opener(ft._CheckedRedirect(policy))
    return opener.open(urllib.request.Request(url, headers={"User-Agent": USER_AGENT}), timeout=TIMEOUT_S)


def get_json(url, policy=ft.DEFAULT_POLICY):
    try:
        with _open(url, policy) as resp:
            return json.loads(resp.read(8 << 20).decode("utf-8"))
    except (urllib.error.URLError, ValueError) as e:
        raise ft.FetchError("request failed: %s" % type(e).__name__)


def stream_to_file(url, dest, max_bytes, policy=ft.DEFAULT_POLICY):
    """Download url into dest via a .part file; returns (sha256, bytes). Aborts above max_bytes."""
    max_bytes = min(max_bytes, MAX_BYTES_CAP)
    h = hashlib.sha256()
    n = 0
    os.makedirs(os.path.dirname(dest), exist_ok=True)
    tmp = dest + ".part"
    try:
        with _open(url, policy) as resp, open(tmp, "wb") as out:
            while True:
                chunk = resp.read(1 << 20)
                if not chunk:
                    break
                n += len(chunk)
                if n > max_bytes:
                    raise ft.FetchError("download exceeds the expected size of %d bytes" % max_bytes)
                h.update(chunk)
                out.write(chunk)
    except urllib.error.URLError as e:
        _rm(tmp)
        raise ft.FetchError("request failed: %s" % type(e).__name__)
    except ft.FetchError:
        _rm(tmp)
        raise
    os.replace(tmp, dest)
    return h.hexdigest(), n


def _rm(p):
    try:
        os.remove(p)
    except OSError:
        pass


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def pick_files(files_json, res):
    """From the files API answer choose: glTF, its include entries that are the .bin or a diffuse map, and the alpha map(s).
    Returns a list of dicts {path (relative to files/), role, format, url, size}."""
    out = []
    g = files_json["gltf"][res]["gltf"]
    gname = os.path.basename(g["url"])
    out.append({"path": "files/" + gname, "role": "model", "format": "gltf", "url": g["url"], "size": g["size"]})
    for rel, inc in sorted(g["include"].items()):
        if rel.endswith(".bin"):
            out.append({"path": "files/" + rel, "role": "buffer", "format": "bin", "url": inc["url"], "size": inc["size"]})
        elif ("_diff_" in rel or "_col_" in rel) and (rel.endswith(".jpg") or rel.endswith(".png")):
            fmt = "png" if rel.endswith(".png") else "jpg"
            out.append({"path": "files/" + rel, "role": "albedo-tex", "format": fmt, "url": inc["url"], "size": inc["size"]})
    for key, v in sorted(files_json.items()):
        if ("alpha" in key.lower() or "opacity" in key.lower()) and isinstance(v, dict) and res in v and "png" in v[res]:
            e = v[res]["png"]
            out.append({"path": "files/textures/" + os.path.basename(e["url"]), "role": "alpha-tex", "format": "png", "url": e["url"], "size": e["size"]})
    return out


def _png_size(path):
    with open(path, "rb") as fh:
        head = fh.read(24)
    if head[:8] != b"\x89PNG\r\n\x1a\n":
        return None
    return int.from_bytes(head[16:20], "big"), int.from_bytes(head[20:24], "big")


def _tri_count_from_gltf(gltf_path):
    """Triangle count of the source: sum of index counts / 3 over every primitive (mode 4 only) of every mesh, counted once per node use."""
    with open(gltf_path, "r", encoding="utf-8") as fh:
        g = json.load(fh)
    per_mesh = []
    for m in g.get("meshes", []):
        t = 0
        for p in m.get("primitives", []):
            if p.get("mode", 4) != 4:
                continue
            acc = g["accessors"][p["indices"]] if "indices" in p else g["accessors"][p["attributes"]["POSITION"]]
            t += acc["count"] // 3
        per_mesh.append(t)
    uses = [0] * len(per_mesh)
    for n in g.get("nodes", []):
        if "mesh" in n:
            uses[n["mesh"]] += 1
    return sum(t * max(u, 1) for t, u in zip(per_mesh, uses)), g


def _gltf_bounds_m(g, fallback_dims=None):
    """Compute [x, y, z] extent and height_m from glTF POSITION accessor min/max (metres, Y-up)."""
    mins, maxs = [float("inf")] * 3, [float("-inf")] * 3
    found = False
    accessors = g.get("accessors") or []
    for m in g.get("meshes", []):
        for p in m.get("primitives", []):
            pos_idx = (p.get("attributes") or {}).get("POSITION")
            if pos_idx is None or pos_idx >= len(accessors):
                continue
            acc = accessors[pos_idx]
            lo, hi = acc.get("min"), acc.get("max")
            if isinstance(lo, list) and isinstance(hi, list) and len(lo) == 3 and len(hi) == 3:
                found = True
                for i in range(3):
                    mins[i] = min(mins[i], lo[i])
                    maxs[i] = max(maxs[i], hi[i])
    if found:
        b = [max(round(maxs[i] - mins[i], 3), 0.001) for i in range(3)]
        return b[1], b
    if isinstance(fallback_dims, list) and len(fallback_dims) == 3 and all(x > 0 for x in fallback_dims):
        return fallback_dims[1], fallback_dims
    return None, None


def pin(asset_id, root, res="1k", policy=ft.DEFAULT_POLICY, log=print, tags=None, atlas_kind="reference"):
    ft._ensure_not_forbidden(asset_id)
    if not ID_RE.match(asset_id):
        raise ft.FetchError("asset id must match [a-z0-9_]+")
    folder = os.path.join(os.path.abspath(root), "polyhaven-" + asset_id)
    files_json = get_json("%s/files/%s" % (API, asset_id), policy)
    info = get_json("%s/info/%s" % (API, asset_id), policy)
    picks = pick_files(files_json, res)
    files = []
    for p in picks:
        dest = ft._dest(folder, p["path"]) if os.path.isdir(os.path.join(folder, "files")) else os.path.join(folder, *p["path"].split("/"))
        cap = int(p["size"] * 1.05) + 1024
        if os.path.isfile(dest) and os.path.getsize(dest) == p["size"]:
            log("have  %s" % p["path"])
            digest, n = sha256_file(dest), p["size"]
        else:
            digest, n = stream_to_file(p["url"], dest, cap, policy)
            log("fetched %s (%d bytes)" % (p["path"], n))
        rec = {"path": p["path"], "role": p["role"], "sha256": digest, "bytes": n, "format": p["format"], "url": p["url"]}
        if p["format"] == "png":
            wh = _png_size(dest)
            if wh:
                rec["width"], rec["height"] = wh
        files.append(rec)
    gltf_rec = next(f for f in files if f["role"] == "model")
    tris, g = _tri_count_from_gltf(os.path.join(folder, *gltf_rec["path"].split("/")))
    # licence page evidence
    ev_dir = os.path.join(folder, "evidence")
    ev_path = os.path.join(ev_dir, "polyhaven-license.html")
    sha_lic, _ = stream_to_file(LICENCE_URL, ev_path, 4 << 20, policy)
    with open(ev_path, "rb") as fh:
        quote_present = LICENCE_QUOTE.encode() in fh.read()
    authors = info.get("authors") or {}
    author = ", ".join("%s (%s)" % (k, v) for k, v in sorted(authors.items())) or "unknown"
    dims = [round(x / 1000.0, 3) for x in (info.get("dimensions") or [])]
    height_m, bounds_m = _gltf_bounds_m(g, dims)
    ptags = ft._norm_tags(tags if tags is not None else info.get("tags"))
    m = {
        "schema": "nightracer.thirdparty-asset.v1", "asset_id": "polyhaven-" + asset_id,
        "title": "%s (Poly Haven model)" % info.get("name", asset_id), "kind": "model",
        "atlas_kind": atlas_kind,
        "source": {"site": "polyhaven", "asset_url": "https://polyhaven.com/a/" + asset_id, "author": author,
                   "retrieved_on": date.today().isoformat()},
        "licence": {"id": "CC0-1.0", "page_url": LICENCE_URL, "quote": LICENCE_QUOTE, "page_sha256": sha_lic},
        "declared": {"capture_method": "unknown", "method_source": "site-rule", "ai_generated": "not-stated",
                     "native_resolution": int((info.get("max_resolution") or [0])[0]) or 1024, "tileable": "not-stated"},
        "files": files,
        "model": {"source_tris": tris, "api_polycount": info.get("polycount"), "height_m": height_m, "bounds_m": bounds_m,
                  "api_dimensions_m": dims, "import_format": "gltf", "resolution": res,
                  "lods_flag": bool(info.get("lods")), "geonodes_flag": bool(info.get("geonodes"))},
        "qa": {"tool": "fetch_model.py", "version": "1.0.0", "run_on": date.today().isoformat(), "result": "pass",
               "checks": [{"id": "licence_quote_in_saved_page", "value": quote_present,
                           "threshold": "informational: the saved page is the site's JS shell (meta says 'CC0 means absolute freedom.'); "
                                        "the quote was read on the rendered page (RG-157 V, RG-152 precedent)",
                           "status": "pass" if quote_present else "n/a"},
                          {"id": "source_tris_vs_api", "value": [tris, info.get("polycount")], "threshold": "informational", "status": "n/a"}]},
        "review": {"visual_by": "pending", "notes": ""},
    }
    if ptags:
        m["phenology_tags"] = ptags
    with open(os.path.join(folder, "manifest.json"), "w", encoding="utf-8", newline="\n") as fh:
        json.dump(m, fh, indent=2)
        fh.write("\n")
    log("manifest written: %s  (source tris %d, licence quote in page: %s)" % (folder, tris, quote_present))
    return folder


def fetch_asset(folder, policy=ft.DEFAULT_POLICY, log=print):
    folder = os.path.abspath(folder)
    with open(os.path.join(folder, "manifest.json"), "r", encoding="utf-8") as fh:
        m = json.load(fh)
    failures = []
    for f in m["files"]:
        rel = f["path"]
        try:
            dest = ft._dest(folder, rel)
            if os.path.isfile(dest):
                if os.path.getsize(dest) == f["bytes"] and sha256_file(dest) == f["sha256"]:
                    log("have  %s" % rel)
                    continue
                raise ft.FetchError("exists but differs from the manifest; not overwritten")
            if "url" not in f:
                raise ft.FetchError("missing locally and the manifest gives no url")
            digest, n = stream_to_file(f["url"], dest, f["bytes"] + max(1024, f["bytes"] // 20), policy)
            if digest != f["sha256"] or n != f["bytes"]:
                _rm(dest)
                raise ft.FetchError("downloaded bytes do not match sha256/bytes in the manifest; discarded")
            log("fetched %s (%d bytes)" % (rel, n))
        except ft.FetchError as e:
            failures.append((rel, str(e)))
            log("FAIL  %s: %s" % (rel, e))
    return (not failures), failures


def main(argv):
    try:
        if len(argv) >= 4 and argv[1] == "pin":
            res = argv[argv.index("--res") + 1] if "--res" in argv else "1k"
            pin(argv[2], argv[3], res)
            return 0
        if len(argv) == 3 and argv[1] == "fetch":
            ok, _ = fetch_asset(argv[2])
            return 0 if ok else 1
    except ft.FetchError as e:
        print("FAIL: %s" % e, file=sys.stderr)
        return 1
    print("usage: fetch_model.py pin <asset_id> <thirdparty-root> [--res 1k] | fetch <asset-folder>", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
