#!/usr/bin/env python
"""Fetch the source files of ONE third-party texture asset into its git-ignored files/ folder (RG-147, ADR-037).

Doc: .planning/race-game/docs/thirdparty-assets-pipeline.md section 3.3. Rules enforced here:
  stdlib only; HTTPS only; fixed host allowlist (redirects too: every hop must be allowlisted);
  unique User-Agent; one asset per call, no crawling; every file is verified against the sha256 in manifest.json
  (a mismatch deletes the download and fails); a zip is only read member by member (the named member, size-capped),
  never extracted wholesale, never executed, no README is read.
CLI: python -X utf8 tools/assets/fetch_texture.py <asset-folder>        exit 0 all files present+verified, 1 otherwise.
Tests build a Policy for a local http.server stub; the CLI always uses DEFAULT_POLICY.
"""
import hashlib
import io
import json
import os
import re
import struct
import sys
import urllib.error
import urllib.request
import zipfile
from datetime import date
from urllib.parse import urlparse

USER_AGENT = "NightRacer-texture-fetch/1.0 (personal noncommercial project; single-asset fetch)"
# ambientCG redirects /get?file=... to a signed URL on its storage CDN (measured 2026-11-09), so that host is allowlisted too.
DEFAULT_HOSTS = (
    "polyhaven.com", "dl.polyhaven.org", "api.polyhaven.com",
    "ambientcg.com", "docs.ambientcg.com", "acg-download.struffelproductions.com",
)
FORBIDDEN_SOURCES = ("texturecan", "quaternius", "polypizza", "poly-pizza", "poly_pizza", "sketchfab")
ALLOWED_ACG_METHODS = {"PBRPhotogrammetry": "photogrammetry", "PBRMultiAngle": "multi-angle-lighting"}
ACG_ROLE_SUFFIX = (
    ("_Color.png", "albedo"),
    ("_NormalGL.png", "normal"),
    ("_Roughness.png", "roughness"),
    ("_AmbientOcclusion.png", "ao"),
    ("_Displacement.png", "height"),
    ("_Opacity.png", "opacity"),
    ("_Scattering.png", "scattering"),
    ("_Metalness.png", "metallic"),
)
PH_ROLE_MAP = (
    ("Diffuse", "albedo"),
    ("nor_gl", "normal"),
    ("Rough", "roughness"),
    ("AO", "ao"),
    ("Displacement", "height"),
    ("opacity", "opacity"),
    ("Opacity", "opacity"),
    ("translucency", "scattering"),
    ("Translucency", "scattering"),
)
MAX_REDIRECTS = 5
TIMEOUT_S = 60


class FetchError(Exception):
    pass


class Policy:
    def __init__(self, hosts=DEFAULT_HOSTS, https_only=True):
        self.hosts = tuple(hosts)
        self.https_only = https_only

    def check(self, url):
        u = urlparse(url)
        if self.https_only and u.scheme != "https":
            raise FetchError("only https URLs are allowed")
        if u.scheme not in ("https", "http"):
            raise FetchError("unsupported URL scheme")
        if not u.hostname or u.hostname not in self.hosts:
            raise FetchError("host %r is not on the allowlist" % (u.hostname,))


DEFAULT_POLICY = Policy()


class _CheckedRedirect(urllib.request.HTTPRedirectHandler):
    def __init__(self, policy):
        self.policy = policy
        self.max_redirections = MAX_REDIRECTS

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        self.policy.check(newurl)  # raises FetchError -> aborts the fetch
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def download(url, max_bytes, policy=DEFAULT_POLICY):
    """GET url into memory; aborts when more than max_bytes arrive. Returns bytes."""
    policy.check(url)
    opener = urllib.request.build_opener(_CheckedRedirect(policy))
    req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    try:
        with opener.open(req, timeout=TIMEOUT_S) as resp:
            buf = io.BytesIO()
            while True:
                chunk = resp.read(1 << 20)
                if not chunk:
                    break
                buf.write(chunk)
                if buf.tell() > max_bytes:
                    raise FetchError("download exceeds the expected size of %d bytes" % max_bytes)
            return buf.getvalue()
    except urllib.error.URLError as e:
        raise FetchError("request failed: %s" % type(e).__name__)


def sha256_bytes(b):
    return hashlib.sha256(b).hexdigest()


def read_zip_member(zip_bytes, member, max_bytes):
    """Return the bytes of exactly one named member; nothing else in the archive is read or written."""
    try:
        zf = zipfile.ZipFile(io.BytesIO(zip_bytes))
    except zipfile.BadZipFile:
        raise FetchError("archive is not a valid zip")
    info = next((i for i in zf.infolist() if i.filename == member), None)
    if info is None:
        raise FetchError("archive has no member %r" % member)
    if info.file_size > max_bytes:
        raise FetchError("archive member is larger than expected")
    with zf.open(info) as fh:
        data = fh.read(max_bytes + 1)
    if len(data) > max_bytes:
        raise FetchError("archive member is larger than expected")
    return data


def _dest(folder, rel):
    files_dir = os.path.realpath(os.path.join(folder, "files"))
    dest = os.path.realpath(os.path.join(folder, *rel.split("/")))
    if not dest.startswith(files_dir + os.sep):
        raise FetchError("path %r escapes the files/ folder" % rel)
    return dest


def fetch_asset(folder, policy=DEFAULT_POLICY, log=print):
    """Fetch+verify every files[] entry of <folder>/manifest.json. Returns (ok, failures list)."""
    folder = os.path.abspath(folder)
    with open(os.path.join(folder, "manifest.json"), "r", encoding="utf-8") as fh:
        m = json.load(fh)
    failures = []
    zips = {}  # archive url -> bytes, one download per archive
    for f in m["files"]:
        rel = f["path"]
        try:
            dest = _dest(folder, rel)
            if os.path.isfile(dest):
                with open(dest, "rb") as fh:
                    have = sha256_bytes(fh.read())
                if have == f["sha256"]:
                    log("have  %s" % rel)
                    continue
                raise FetchError("exists but sha256 differs from the manifest; not overwritten")
            if "url" not in f:
                raise FetchError("missing locally and the manifest gives no url")
            if "archive_member" in f:
                if f["url"] not in zips:
                    zips[f["url"]] = download(f["url"], 1 << 30, policy)
                    if sha256_bytes(zips[f["url"]]) != f["archive_sha256"]:
                        del zips[f["url"]]
                        raise FetchError("archive sha256 differs from the manifest")
                data = read_zip_member(zips[f["url"]], f["archive_member"], f["bytes"] * 2)
            else:
                data = download(f["url"], f["bytes"] * 2, policy)
            if sha256_bytes(data) != f["sha256"] or len(data) != f["bytes"]:
                raise FetchError("downloaded bytes do not match sha256/bytes in the manifest; discarded")
            os.makedirs(os.path.dirname(dest), exist_ok=True)
            tmp = dest + ".part"
            with open(tmp, "wb") as fh:
                fh.write(data)
            os.replace(tmp, dest)
            log("fetched %s (%d bytes)" % (rel, len(data)))
        except FetchError as e:
            failures.append((rel, str(e)))
            log("FAIL  %s: %s" % (rel, e))
    return (not failures), failures


def _png_ihdr_bytes(data):
    """Read (width, height, bit_depth) from PNG bytes without decoding IDAT."""
    if data[:8] != b"\x89PNG\r\n\x1a\n" or len(data) < 26 or data[12:16] != b"IHDR":
        raise FetchError("downloaded file is not a valid PNG")
    w, h, depth = struct.unpack(">IIB", data[16:25])
    return w, h, depth


def _ensure_not_forbidden(site_or_id):
    low = site_or_id.lower()
    for bad in FORBIDDEN_SOURCES:
        if bad in low:
            raise FetchError("source %r is forbidden by ADR-037 / RG-198 policy" % site_or_id)


def _get_json(url, policy=DEFAULT_POLICY):
    raw = download(url, 8 << 20, policy)
    try:
        return json.loads(raw.decode("utf-8"))
    except ValueError:
        raise FetchError("invalid JSON from %s" % url)


def _save_evidence(ev_dir, filename, url, policy):
    os.makedirs(ev_dir, exist_ok=True)
    p = os.path.join(ev_dir, filename)
    if os.path.isfile(p):
        with open(p, "rb") as fh:
            return sha256_bytes(fh.read())
    data = download(url, 4 << 20, policy)
    tmp = p + ".part"
    with open(tmp, "wb") as fh:
        fh.write(data)
    os.replace(tmp, p)
    return sha256_bytes(data)


def _norm_tags(tags):
    if not tags:
        return []
    out = []
    for t in tags:
        s = re.sub(r"[^a-z0-9_-]+", "-", str(t).strip().lower()).strip("-")
        if s and s not in out:
            out.append(s[:40])
    return out


def _write_pinned_manifest(folder, m):
    os.makedirs(folder, exist_ok=True)
    mp = os.path.join(folder, "manifest.json")
    with open(mp, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(m, fh, indent=2, ensure_ascii=True)
        fh.write("\n")


def pin_ambientcg(asset_id, root, res="2K-PNG", policy=DEFAULT_POLICY, log=print, tags=None, atlas_kind=None, tile_size_m=None):
    """Query ambientCG API v2 for one Class A asset, verify method, extract PBR PNGs into files/ and write manifest.json."""
    _ensure_not_forbidden(asset_id)
    if not re.match(r"^[A-Za-z0-9_-]+$", asset_id):
        raise FetchError("invalid ambientCG asset_id %r" % asset_id)
    api_url = "https://ambientcg.com/api/v2/full_json?id=%s&include=downloadData,tagData" % asset_id
    doc = _get_json(api_url, policy)
    found = doc.get("foundAssets") or []
    if not found:
        raise FetchError("ambientCG asset %r not found" % asset_id)
    asset = found[0]
    method = asset.get("creationMethod") or ""
    if method not in ALLOWED_ACG_METHODS:
        raise FetchError("ambientCG %s has creationMethod %r (forbidden or unverified; only %s allowed)" % (asset_id, method, sorted(ALLOWED_ACG_METHODS)))
    cats = ((asset.get("downloadFolders") or {}).get("default") or {}).get("downloadFiletypeCategories") or {}
    zips = (cats.get("zip") or {}).get("downloads") or []
    pick = next((x for x in zips if x.get("attribute") == res), None)
    if pick is None:
        raise FetchError("ambientCG %s has no %s zip download" % (asset_id, res))
    zip_url = pick["downloadLink"]
    zip_bytes = download(zip_url, 1 << 30, policy)
    arch_sha = sha256_bytes(zip_bytes)
    try:
        zf = zipfile.ZipFile(io.BytesIO(zip_bytes))
    except zipfile.BadZipFile:
        raise FetchError("ambientCG download is not a valid zip")
    members = zf.namelist()
    res_tag = res.split("-")[0].lower()
    folder = os.path.join(os.path.abspath(root), "ambientcg-" + asset_id.lower())
    files_dir = os.path.join(folder, "files")
    os.makedirs(files_dir, exist_ok=True)
    files_rec, maps_rec, cs_rec = [], {}, {}
    for suffix, role in ACG_ROLE_SUFFIX:
        member = next((n for n in members if n.endswith(suffix) and "/" not in n and "\\" not in n), None)
        if member is None:
            continue
        data = read_zip_member(zip_bytes, member, 256 << 20)
        w, h, depth = _png_ihdr_bytes(data)
        rel = "files/%s_%s.png" % (role, res_tag)
        dest = _dest(folder, rel)
        tmp = dest + ".part"
        with open(tmp, "wb") as fh:
            fh.write(data)
        os.replace(tmp, dest)
        files_rec.append({
            "path": rel, "role": role, "sha256": sha256_bytes(data), "bytes": len(data),
            "format": "png", "width": w, "height": h, "bit_depth": depth,
            "url": zip_url, "archive_member": member, "archive_sha256": arch_sha,
        })
        maps_rec[role] = rel
        cs_rec[role] = "srgb" if role == "albedo" else "linear"
        log("pinned  %s <- %s (%dx%d, %d-bit)" % (rel, member, w, h, depth))
    if "albedo" not in maps_rec or "normal" not in maps_rec:
        raise FetchError("ambientCG %s lacks albedo or normal GL map" % asset_id)
    ev_sha = _save_evidence(os.path.join(folder, "evidence"), "ambientcg-license.html", "https://docs.ambientcg.com/license/", policy)
    aw = next(f["width"] for f in files_rec if f["role"] == "albedo")
    ah = next(f["height"] for f in files_rec if f["role"] == "albedo")
    ts = list(tile_size_m) if tile_size_m else ([round(2.0 * aw / max(aw, ah), 3), round(2.0 * ah / max(aw, ah), 3)] if aw != ah else [2.0, 2.0])
    ak = atlas_kind or ("cutout" if ("opacity" in maps_rec or asset.get("dataType") == "Atlas") else "tile")
    ptags = _norm_tags(tags if tags is not None else asset.get("tags"))
    max_res = int(asset.get("maxSize") or aw)
    m = {
        "schema": "nightracer.thirdparty-asset.v1",
        "asset_id": "ambientcg-" + asset_id.lower(),
        "title": "%s (ambientCG, %s)" % (asset_id, ALLOWED_ACG_METHODS[method]),
        "kind": "texture-material",
        "atlas_kind": ak,
        "source": {
            "site": "ambientcg",
            "asset_url": "https://ambientcg.com/view?id=" + asset_id,
            "author": "ambientCG (single operator, no per-asset author)",
            "retrieved_on": date.today().isoformat(),
        },
        "licence": {
            "id": "CC0-1.0",
            "page_url": "https://docs.ambientcg.com/license/",
            "quote": "All ambientCG assets are provided under the Creative Commons CC0 1.0 Universal License.",
            "page_sha256": ev_sha,
        },
        "declared": {
            "capture_method": ALLOWED_ACG_METHODS[method],
            "method_source": "asset-page",
            "ai_generated": "not-stated",
            "native_resolution": max_res,
            "tileable": False if ak == "cutout" else "not-stated",
        },
        "files": files_rec,
        "material": {
            "maps": maps_rec,
            "colour_space": cs_rec,
            "normal_convention": "opengl_y_up",
            "normal_source": "scan",
            "height_encoding": "normalised" if "height" in maps_rec else "none",
            "tile_size_m": ts,
            "tile_size_basis": "estimate",
            "texel_density_px_per_m": round(aw / ts[0], 3),
        },
        "qa": {
            "tool": "fetch_texture.py",
            "version": "1.0.0",
            "run_on": date.today().isoformat(),
            "result": "flag",
            "checks": [{"id": "pin_pending_qa", "value": True, "threshold": "run texture-qa.py", "status": "n/a"}],
        },
        "review": {"visual_by": "pending", "notes": ""},
    }
    if ptags:
        m["phenology_tags"] = ptags
    _write_pinned_manifest(folder, m)
    return folder


def pin_polyhaven(asset_id, root, res="2k", policy=DEFAULT_POLICY, log=print, tags=None, atlas_kind=None):
    """Query Poly Haven API for one texture asset, download PNG maps into files/ and write manifest.json."""
    _ensure_not_forbidden(asset_id)
    if not re.match(r"^[a-z0-9][a-z0-9_]*$", asset_id):
        raise FetchError("invalid Poly Haven asset_id %r" % asset_id)
    files_json = _get_json("https://api.polyhaven.com/files/" + asset_id, policy)
    info = _get_json("https://api.polyhaven.com/info/" + asset_id, policy)
    folder = os.path.join(os.path.abspath(root), "polyhaven-" + asset_id)
    os.makedirs(os.path.join(folder, "files"), exist_ok=True)
    files_rec, maps_rec, cs_rec = [], {}, {}
    seen_roles = set()
    for ph_key, role in PH_ROLE_MAP:
        if role in seen_roles:
            continue
        entry = files_json.get(ph_key)
        if not (isinstance(entry, dict) and res in entry and "png" in entry[res]):
            continue
        seen_roles.add(role)
        info_png = entry[res]["png"]
        url = info_png["url"]
        max_b = max(int(info_png.get("size", 0) * 1.2) + 4096, 64 << 20)
        data = download(url, max_b, policy)
        w, h, depth = _png_ihdr_bytes(data)
        rel = "files/%s_%s.png" % (role, res.lower())
        dest = _dest(folder, rel)
        tmp = dest + ".part"
        with open(tmp, "wb") as fh:
            fh.write(data)
        os.replace(tmp, dest)
        files_rec.append({
            "path": rel, "role": role, "sha256": sha256_bytes(data), "bytes": len(data),
            "format": "png", "width": w, "height": h, "bit_depth": depth, "url": url,
        })
        maps_rec[role] = rel
        cs_rec[role] = "srgb" if role == "albedo" else "linear"
        log("pinned  %s (%dx%d, %d-bit, %d bytes)" % (rel, w, h, depth, len(data)))
    if "albedo" not in maps_rec or "normal" not in maps_rec:
        raise FetchError("Poly Haven %s lacks albedo or normal GL PNG at %s" % (asset_id, res))
    ev_sha = _save_evidence(os.path.join(folder, "evidence"), "polyhaven-license.html", "https://polyhaven.com/license", policy)
    authors = info.get("authors") or {}
    author = ", ".join("%s (%s)" % (k, v) for k, v in sorted(authors.items())) or "Poly Haven"
    dims = info.get("dimensions") or []
    aw = next(f["width"] for f in files_rec if f["role"] == "albedo")
    if isinstance(dims, list) and len(dims) >= 2 and all(isinstance(x, (int, float)) and x > 0 for x in dims[:2]):
        ts = [round(dims[0] / 1000.0, 3), round(dims[1] / 1000.0, 3)]
        basis = "source-page"
    else:
        ts = [2.0, 2.0]
        basis = "estimate"
    ak = atlas_kind or ("cutout" if "opacity" in maps_rec else "tile")
    ptags = _norm_tags(tags if tags is not None else info.get("tags"))
    max_res = int((info.get("max_resolution") or [aw])[0]) or aw
    m = {
        "schema": "nightracer.thirdparty-asset.v1",
        "asset_id": "polyhaven-" + asset_id,
        "title": "%s (Poly Haven)" % info.get("name", asset_id),
        "kind": "texture-material",
        "atlas_kind": ak,
        "source": {
            "site": "polyhaven",
            "asset_url": "https://polyhaven.com/a/" + asset_id,
            "author": author,
            "retrieved_on": date.today().isoformat(),
        },
        "licence": {
            "id": "CC0-1.0",
            "page_url": "https://polyhaven.com/license",
            "quote": "Our assets are all licensed as CC0",
            "page_sha256": ev_sha,
        },
        "declared": {
            "capture_method": "unknown",
            "method_source": "site-rule",
            "ai_generated": "not-stated",
            "native_resolution": max_res,
            "tileable": False if ak == "cutout" else "not-stated",
        },
        "files": files_rec,
        "material": {
            "maps": maps_rec,
            "colour_space": cs_rec,
            "normal_convention": "opengl_y_up",
            "normal_source": "scan",
            "height_encoding": "normalised" if "height" in maps_rec else "none",
            "tile_size_m": ts,
            "tile_size_basis": basis,
            "texel_density_px_per_m": round(aw / ts[0], 3),
        },
        "qa": {
            "tool": "fetch_texture.py",
            "version": "1.0.0",
            "run_on": date.today().isoformat(),
            "result": "flag",
            "checks": [{"id": "pin_pending_qa", "value": True, "threshold": "run texture-qa.py", "status": "n/a"}],
        },
        "review": {"visual_by": "pending", "notes": ""},
    }
    if ptags:
        m["phenology_tags"] = ptags
    _write_pinned_manifest(folder, m)
    return folder


def main(argv):
    try:
        if len(argv) >= 5 and argv[1] == "pin":
            site, asset_id, root = argv[2].lower(), argv[3], argv[4]
            _ensure_not_forbidden(site)
            res = argv[argv.index("--res") + 1] if "--res" in argv else None
            if site == "ambientcg":
                pin_ambientcg(asset_id, root, res=res or "2K-PNG")
                return 0
            if site == "polyhaven":
                pin_polyhaven(asset_id, root, res=res or "2k")
                return 0
            raise FetchError("unsupported site %r (only ambientcg or polyhaven)" % site)
        if len(argv) == 3 and argv[1] == "fetch":
            ok, _ = fetch_asset(argv[2])
            return 0 if ok else 1
        if len(argv) == 2 and not argv[1].startswith("-"):
            ok, _ = fetch_asset(argv[1])
            return 0 if ok else 1
    except FetchError as e:
        print("FAIL: %s" % e, file=sys.stderr)
        return 1
    print("usage: fetch_texture.py <asset-folder> | pin <ambientcg|polyhaven> <asset_id> <thirdparty-root> [--res ...]", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
