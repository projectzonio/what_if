#!/usr/bin/env python
"""Validator for nightracer.thirdparty-asset.v1 manifests (RG-147, ADR-037).

Doc: .planning/race-game/docs/thirdparty-assets-pipeline.md section 2.
Stdlib only. `validate(manifest, folder_name)` returns a list of error strings (empty = valid).
CLI: python -X utf8 tools/assets/manifest.py check <asset-folder> [--verify-files]   exit 0 valid, 1 invalid.
The structure is checked here; whether the asset is truthful is the reviewer's job (doc section 4.2).
"""
import hashlib
import json
import os
import re
import sys
from datetime import date
from urllib.parse import urlparse

SCHEMA = "nightracer.thirdparty-asset.v1"
KINDS = ("texture-material", "model")  # RG-191: kind "model" added to v1 (ADR-039); v1 texture records stay valid
SITES = {"polyhaven": ("polyhaven.com",), "ambientcg": ("ambientcg.com",)}
LICENCES = ("CC0-1.0",)
CAPTURE_METHODS = ("photogrammetry", "photometric-stereo", "photo", "multi-angle-lighting", "procedural", "approximation", "unknown")
METHOD_SOURCES = ("asset-page", "site-rule")
PHYSICAL_CAPTURE = ("photogrammetry", "photometric-stereo", "photo", "multi-angle-lighting")
AI_VALUES = ("no", "not-stated")  # "yes" is rejected on purpose
ROLES = ("albedo", "normal", "roughness", "ao", "height", "metallic", "opacity", "scattering")
COLOUR = {
    "albedo": "srgb", "normal": "linear", "roughness": "linear", "ao": "linear",
    "height": "linear", "metallic": "linear", "opacity": "linear", "scattering": "linear",
}
ATLAS_KINDS = ("cutout", "tile", "reference")
TAG_RE = re.compile(r"^[a-z0-9][a-z0-9_-]{0,39}$")
NORMAL_CONVENTIONS = ("opengl_y_up", "directx_y_down")
NORMAL_SOURCES = ("scan", "height", "unknown")  # "derived_from_albedo" is rejected
HEIGHT_ENCODINGS = ("displacement_m", "normalised", "none")
QA_RESULTS = ("pass", "flag")  # a manifest with qa.result "fail" is not usable
ID_RE = re.compile(r"^[a-z0-9][a-z0-9_-]*$")
HEX64 = re.compile(r"^[0-9a-f]{64}$")
DATE_RE = re.compile(r"^\d{4}-\d{2}-\d{2}$")
MAX_TITLE = 120
MAX_QUOTE_WORDS = 40
MAX_NOTES = 600


def _is_int(v):
    return isinstance(v, int) and not isinstance(v, bool)


def _is_num(v):
    return isinstance(v, (int, float)) and not isinstance(v, bool)


def _str(v):
    return isinstance(v, str) and v.strip() != ""


def _valid_date(v):
    if not isinstance(v, str) or not DATE_RE.match(v):
        return False
    try:
        date.fromisoformat(v)
        return True
    except ValueError:
        return False


def hash_problem(v):
    """None if v is a plausible real sha256, else the reason (placeholders are rejected)."""
    if not isinstance(v, str):
        return "not a string"
    if "<" in v or ">" in v:
        return "placeholder"
    if not HEX64.match(v):
        return "not 64 lowercase hex characters"
    if len(set(v)) <= 2:
        return "placeholder (zeros or a repeated pattern)"
    return None


def _rel_path_problem(p):
    if not _str(p):
        return "not a non-empty string"
    if p.startswith(("/", "\\")) or re.match(r"^[A-Za-z]:", p) or "\\" in p:
        return "must be a relative path with forward slashes"
    if ".." in p.split("/"):
        return "must not leave the asset folder"
    return None


def _obj(m, key, errs):
    v = m.get(key)
    if not isinstance(v, dict):
        errs.append("%s must be an object" % key)
        return {}
    return v


def _need(d, key, prefix, errs, pred, what):
    if key not in d:
        errs.append("%s%s is required" % (prefix, key))
        return False
    if not pred(d[key]):
        errs.append("%s%s must be %s" % (prefix, key, what))
        return False
    return True


def _texture_sections(m, errs):
    """files[] + material for kind texture-material (schema v1, unchanged since RG-147)."""
    # files
    files = m.get("files")
    paths = {}
    if not (isinstance(files, list) and files):
        errs.append("files must be a non-empty array")
        files = []
    for i, f in enumerate(files):
        pre = "files[%d]." % i
        if not isinstance(f, dict):
            errs.append("files[%d] must be an object" % i)
            continue
        pp = _rel_path_problem(f.get("path"))
        if pp:
            errs.append(pre + "path " + pp)
        elif f["path"] in paths:
            errs.append(pre + "path duplicates another entry")
        else:
            paths[f["path"]] = f
            if not f["path"].startswith("files/"):
                errs.append(pre + "path must be below files/")
        if f.get("role") not in ROLES:
            errs.append(pre + "role must be one of %s" % list(ROLES))
        hp = hash_problem(f.get("sha256"))
        if hp:
            errs.append(pre + "sha256: " + hp)
        if not (_is_int(f.get("bytes")) and f["bytes"] > 0):
            errs.append(pre + "bytes must be a positive integer")
        if f.get("format") != "png":
            errs.append(pre + "format must be 'png'")
        for k in ("width", "height"):
            if not (_is_int(f.get(k)) and f[k] > 0):
                errs.append(pre + k + " must be a positive integer")
        if f.get("bit_depth") not in (8, 16):
            errs.append(pre + "bit_depth must be 8 or 16")
        if "url" in f:
            fu = urlparse(f["url"]) if isinstance(f["url"], str) else None
            if not (fu and fu.scheme == "https" and fu.hostname):
                errs.append(pre + "url must be an https URL")
            if "archive_member" in f:
                if not (_str(f["archive_member"]) and "/" not in f["archive_member"] and "\\" not in f["archive_member"] and ".." not in f["archive_member"]):
                    errs.append(pre + "archive_member must be a plain member name")
                hp = hash_problem(f.get("archive_sha256"))
                if hp:
                    errs.append(pre + "archive_sha256: " + hp)
        elif "archive_member" in f:
            errs.append(pre + "archive_member needs url")

    # material
    mat = _obj(m, "material", errs)
    maps = mat.get("maps")
    if not (isinstance(maps, dict) and maps):
        errs.append("material.maps must be a non-empty object")
        maps = {}
    for role, p in maps.items():
        if role not in ROLES:
            errs.append("material.maps has unknown role %r" % role)
        elif p is None or p not in paths:
            errs.append("material.maps.%s must name a path listed in files[]" % role)
        elif paths[p].get("role") != role:
            errs.append("material.maps.%s points at a file with role %r" % (role, paths[p].get("role")))
    for role in ("albedo", "normal"):
        if role not in maps:
            errs.append("material.maps.%s is required" % role)
    cs = mat.get("colour_space")
    if not isinstance(cs, dict):
        errs.append("material.colour_space must be an object")
    else:
        for role in maps:
            if cs.get(role) != COLOUR.get(role):
                errs.append("material.colour_space.%s must be %r" % (role, COLOUR.get(role)))
    if mat.get("normal_convention") not in NORMAL_CONVENTIONS:
        errs.append("material.normal_convention must be one of %s" % list(NORMAL_CONVENTIONS))
    ns = mat.get("normal_source")
    if ns == "derived_from_albedo":
        errs.append("material.normal_source 'derived_from_albedo' is rejected")
    elif ns not in NORMAL_SOURCES:
        errs.append("material.normal_source must be one of %s" % list(NORMAL_SOURCES))
    if mat.get("height_encoding") not in HEIGHT_ENCODINGS:
        errs.append("material.height_encoding must be one of %s" % list(HEIGHT_ENCODINGS))
    elif (mat["height_encoding"] == "none") != ("height" not in maps):
        errs.append("material.height_encoding 'none' must match the absence of maps.height")
    ts = mat.get("tile_size_m")
    if not (isinstance(ts, list) and len(ts) == 2 and all(_is_num(x) and x > 0 for x in ts)):
        errs.append("material.tile_size_m must be [x, y] positive numbers")
        ts = None
    if mat.get("tile_size_basis") not in ("source-page", "estimate"):
        errs.append("material.tile_size_basis must be 'source-page' or 'estimate'")
    td = mat.get("texel_density_px_per_m")
    albedo_file = paths.get(maps.get("albedo")) if maps.get("albedo") else None
    if not _is_num(td) or td <= 0:
        errs.append("material.texel_density_px_per_m must be a positive number")
    elif ts and albedo_file and _is_int(albedo_file.get("width")):
        want = albedo_file["width"] / ts[0]
        if abs(td - want) > 0.01 * want:
            errs.append("material.texel_density_px_per_m %s != width/tile_size_m[0] = %.3f (computed, not typed)" % (td, want))



MODEL_ROLES = ("model", "buffer", "albedo-tex", "alpha-tex")
MODEL_FORMATS = ("gltf", "bin", "jpg", "png")
IMPORT_RESOLUTIONS = ("1k", "2k")
KIND_PREFIXES = ("polyhaven-",)


def _out_path_problem(p, prefix):
    pp = _rel_path_problem(p)
    if pp:
        return pp
    if not p.startswith(prefix):
        return "must be below %s" % prefix
    return None


def _model_sections(m, errs):
    """files[] + model + derivatives[] for kind model (RG-191, ADR-039). Sources stay under files/, derived outputs under files/derivatives/ (git-ignored with the rest of files/)."""
    files = m.get("files")
    paths = {}
    if not (isinstance(files, list) and files):
        errs.append("files must be a non-empty array")
        files = []
    for i, f in enumerate(files):
        pre = "files[%d]." % i
        if not isinstance(f, dict):
            errs.append("files[%d] must be an object" % i)
            continue
        pp = _out_path_problem(f.get("path"), "files/")
        if pp:
            errs.append(pre + "path " + pp)
        elif f["path"] in paths:
            errs.append(pre + "path duplicates another entry")
        else:
            paths[f["path"]] = f
        if f.get("role") not in MODEL_ROLES:
            errs.append(pre + "role must be one of %s" % list(MODEL_ROLES))
        hp = hash_problem(f.get("sha256"))
        if hp:
            errs.append(pre + "sha256: " + hp)
        if not (_is_int(f.get("bytes")) and f["bytes"] > 0):
            errs.append(pre + "bytes must be a positive integer")
        if f.get("format") not in MODEL_FORMATS:
            errs.append(pre + "format must be one of %s" % list(MODEL_FORMATS))
        if "url" in f:
            fu = urlparse(f["url"]) if isinstance(f["url"], str) else None
            if not (fu and fu.scheme == "https" and fu.hostname):
                errs.append(pre + "url must be an https URL")
    roles = [f.get("role") for f in paths.values()]
    if roles.count("model") != 1:
        errs.append("files[] needs exactly one role 'model' (the glTF)")
    model = m.get("model")
    if not isinstance(model, dict):
        errs.append("model must be an object")
        model = {}
    if not (_is_int(model.get("source_tris")) and model["source_tris"] > 0):
        errs.append("model.source_tris must be a positive integer (triangles of the source file)")
    if not (_is_num(model.get("height_m")) and model["height_m"] > 0):
        errs.append("model.height_m must be a positive number (metres)")
    b = model.get("bounds_m")
    if not (isinstance(b, list) and len(b) == 3 and all(_is_num(x) and x > 0 for x in b)):
        errs.append("model.bounds_m must be [x, y, z] positive numbers (metres)")
    if model.get("import_format") != "gltf":
        errs.append("model.import_format must be 'gltf'")
    if model.get("resolution") not in IMPORT_RESOLUTIONS:
        errs.append("model.resolution must be one of %s" % list(IMPORT_RESOLUTIONS))
    ders = m.get("derivatives", [])
    if not isinstance(ders, list):
        errs.append("derivatives must be an array")
        ders = []
    src_hashes = {f.get("sha256") for f in paths.values()}
    seen_ids = set()
    for i, d in enumerate(ders):
        pre = "derivatives[%d]." % i
        if not isinstance(d, dict):
            errs.append("derivatives[%d] must be an object" % i)
            continue
        if not (isinstance(d.get("id"), str) and ID_RE.match(d["id"])) or d["id"] in seen_ids:
            errs.append(pre + "id must be a unique [a-z0-9][a-z0-9_-]* string")
        else:
            seen_ids.add(d["id"])
        hp = hash_problem(d.get("parent_sha256"))
        if hp:
            errs.append(pre + "parent_sha256: " + hp)
        elif d["parent_sha256"] not in src_hashes:
            errs.append(pre + "parent_sha256 matches no file in files[]")
        bl = d.get("blender")
        if not (isinstance(bl, dict) and _str(bl.get("version"))):
            errs.append(pre + "blender.version must be a non-empty string")
        sc = d.get("script")
        if not isinstance(sc, dict):
            errs.append(pre + "script must be an object {path, sha256}")
        else:
            pp = _rel_path_problem(sc.get("path"))
            if pp:
                errs.append(pre + "script.path " + pp)
            hp = hash_problem(sc.get("sha256"))
            if hp:
                errs.append(pre + "script.sha256: " + hp)
        if not (isinstance(d.get("settings"), dict) and d["settings"]):
            errs.append(pre + "settings must be a non-empty object")
        outs = d.get("outputs")
        if not (isinstance(outs, list) and outs):
            errs.append(pre + "outputs must be a non-empty array")
            outs = []
        for j, o in enumerate(outs):
            op = "%soutputs[%d]." % (pre, j)
            if not isinstance(o, dict):
                errs.append(op[:-1] + " must be an object")
                continue
            pp = _out_path_problem(o.get("path"), "files/derivatives/")
            if pp:
                errs.append(op + "path " + pp)
            hp = hash_problem(o.get("sha256"))
            if hp:
                errs.append(op + "sha256: " + hp)
            if not (_is_int(o.get("bytes")) and o["bytes"] > 0):
                errs.append(op + "bytes must be a positive integer")
            if "tris" in o and not (_is_int(o["tris"]) and o["tris"] >= 0):
                errs.append(op + "tris must be a non-negative integer")


def validate(m, folder_name):
    errs = []
    if not isinstance(m, dict):
        return ["manifest must be a JSON object"]
    if m.get("schema") != SCHEMA:
        errs.append("schema must be exactly %r" % SCHEMA)
    if not (isinstance(m.get("asset_id"), str) and ID_RE.match(m["asset_id"])):
        errs.append("asset_id must match [a-z0-9][a-z0-9_-]*")
    elif m["asset_id"] != folder_name:
        errs.append("asset_id %r does not match folder %r" % (m["asset_id"], folder_name))
    if not (_str(m.get("title")) and len(m["title"]) <= MAX_TITLE):
        errs.append("title must be a non-empty string of at most %d chars" % MAX_TITLE)
    if m.get("kind") not in KINDS:
        errs.append("kind must be one of %s" % list(KINDS))
    if "atlas_kind" in m and m["atlas_kind"] not in ATLAS_KINDS:
        errs.append("atlas_kind must be one of %s" % list(ATLAS_KINDS))
    if "phenology_tags" in m:
        tags = m["phenology_tags"]
        if not isinstance(tags, list) or not tags:
            errs.append("phenology_tags must be a non-empty array of strings")
        else:
            seen_tags = set()
            for idx, tag in enumerate(tags):
                if not (isinstance(tag, str) and TAG_RE.match(tag)):
                    errs.append("phenology_tags[%d] must match [a-z0-9][a-z0-9_-]{0,39}" % idx)
                elif tag in seen_tags:
                    errs.append("phenology_tags[%d] duplicates %r" % (idx, tag))
                else:
                    seen_tags.add(tag)

    # source
    src = _obj(m, "source", errs)
    site = src.get("site")
    if site not in SITES:
        errs.append("source.site must be one of %s" % sorted(SITES))
    url = src.get("asset_url")
    pu = urlparse(url) if isinstance(url, str) else None
    if not (pu and pu.scheme == "https" and pu.hostname and site in SITES and
            any(pu.hostname == h or pu.hostname.endswith("." + h) for h in SITES[site])):
        errs.append("source.asset_url must be an https page on the host of source.site")
    if not _str(src.get("author")) or src["author"].strip().lower() == "unknown":
        errs.append("source.author must name a person or studio ('unknown' is rejected)")
    if not _valid_date(src.get("retrieved_on")):
        errs.append("source.retrieved_on must be a valid date YYYY-MM-DD")

    # licence
    lic = _obj(m, "licence", errs)
    if lic.get("id") not in LICENCES:
        errs.append("licence.id must be one of %s" % list(LICENCES))
    lu = urlparse(lic["page_url"]) if isinstance(lic.get("page_url"), str) else None
    if not (lu and lu.scheme == "https" and lu.hostname):
        errs.append("licence.page_url must be an https URL")
    q = lic.get("quote")
    if not _str(q) or len(q.split()) > MAX_QUOTE_WORDS:
        errs.append("licence.quote must be a non-empty verbatim quote of at most %d words" % MAX_QUOTE_WORDS)
    hp = hash_problem(lic.get("page_sha256"))
    if hp:
        errs.append("licence.page_sha256: %s" % hp)

    # declared
    d = _obj(m, "declared", errs)
    if d.get("capture_method") not in CAPTURE_METHODS:
        errs.append("declared.capture_method must be one of %s" % list(CAPTURE_METHODS))
    if d.get("method_source") not in METHOD_SOURCES:
        errs.append("declared.method_source must be one of %s" % list(METHOD_SOURCES))
    if d.get("ai_generated") == "yes":
        errs.append("declared.ai_generated is 'yes': AI-generated textures are rejected")
    elif d.get("ai_generated") not in AI_VALUES:
        errs.append("declared.ai_generated must be 'no' or 'not-stated'")
    elif d["ai_generated"] == "not-stated" and not (d.get("method_source") == "site-rule" or
                                                    (d.get("method_source") == "asset-page" and d.get("capture_method") in PHYSICAL_CAPTURE)):
        errs.append("declared.ai_generated 'not-stated' needs a site rule (method_source 'site-rule') or a physical capture method stated on the asset page")
    if not (_is_int(d.get("native_resolution")) and d["native_resolution"] > 0):
        errs.append("declared.native_resolution must be a positive integer")
    if not (isinstance(d.get("tileable"), bool) or d.get("tileable") == "not-stated"):
        errs.append("declared.tileable must be a boolean or 'not-stated' (as the source declares)")

    if m.get("kind") == "model":
        _model_sections(m, errs)
    else:
        _texture_sections(m, errs)

    # qa
    qa = _obj(m, "qa", errs)
    for k in ("tool", "version"):
        if not _str(qa.get(k)):
            errs.append("qa.%s must be a non-empty string" % k)
    if not _valid_date(qa.get("run_on")):
        errs.append("qa.run_on must be a valid date YYYY-MM-DD")
    if qa.get("result") not in QA_RESULTS:
        errs.append("qa.result must be 'pass' or 'flag' ('fail' is not usable, absent is not allowed)")
    checks = qa.get("checks")
    if not (isinstance(checks, list) and checks):
        errs.append("qa.checks must be a non-empty array")
    else:
        for i, c in enumerate(checks):
            if not (isinstance(c, dict) and _str(c.get("id")) and "value" in c and "threshold" in c and c.get("status") in ("pass", "flag", "fail", "n/a")):
                errs.append("qa.checks[%d] needs id, value, threshold and status pass|flag|fail|n/a" % i)

    # review: 'pending' is accepted only with a qa.result (checked above); the asset is not usable until a human/reviewer replaces it
    rv = _obj(m, "review", errs)
    if not _str(rv.get("visual_by")):
        errs.append("review.visual_by must be a non-empty string ('pending' until reviewed)")
    elif rv["visual_by"] == "pending":
        if qa.get("result") not in QA_RESULTS:
            errs.append("review.visual_by 'pending' is accepted only together with qa.result")
        if rv.get("visual_on") not in (None, "pending"):
            errs.append("review.visual_on must be absent or 'pending' while visual_by is 'pending'")
    elif not _valid_date(rv.get("visual_on")):
        errs.append("review.visual_on must be a valid date YYYY-MM-DD once reviewed")
    notes = rv.get("notes", "")
    if not isinstance(notes, str) or len(notes) > MAX_NOTES:
        errs.append("review.notes must be a string of at most %d chars" % MAX_NOTES)
    elif qa.get("result") == "flag" and rv.get("visual_by") != "pending" and not notes.strip():
        errs.append("qa.result 'flag' needs reviewer notes in review.notes")
    return errs


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def check_folder(folder, verify_files=False):
    """Validate <folder>/manifest.json plus the evidence file; optionally hash the files/ copies. Returns error list."""
    folder = os.path.abspath(folder)
    mp = os.path.join(folder, "manifest.json")
    if not os.path.isfile(mp):
        return ["missing manifest.json"]
    try:
        with open(mp, "r", encoding="utf-8") as fh:
            m = json.load(fh)
    except (OSError, ValueError) as e:
        return ["manifest.json is not valid JSON (%s)" % type(e).__name__]
    errs = validate(m, os.path.basename(folder))
    ev = os.path.join(folder, "evidence")
    hashes = [sha256_file(os.path.join(ev, n)) for n in sorted(os.listdir(ev))] if os.path.isdir(ev) else []
    if not hashes:
        errs.append("evidence/ must hold the saved licence page")
    elif isinstance(m, dict) and isinstance(m.get("licence"), dict) and m["licence"].get("page_sha256") not in hashes:
        errs.append("licence.page_sha256 matches no file in evidence/")
    if verify_files and isinstance(m, dict) and isinstance(m.get("files"), list):
        for f in m["files"]:
            if not (isinstance(f, dict) and isinstance(f.get("path"), str) and not _rel_path_problem(f["path"])):
                continue
            p = os.path.join(folder, *f["path"].split("/"))
            if not os.path.isfile(p):
                errs.append("%s is missing (run fetch-texture.py)" % f["path"])
            elif sha256_file(p) != f.get("sha256"):
                errs.append("%s sha256 does not match the manifest" % f["path"])
    if verify_files and isinstance(m, dict) and isinstance(m.get("derivatives"), list):
        for d in m["derivatives"]:
            for o in (d.get("outputs") if isinstance(d, dict) and isinstance(d.get("outputs"), list) else []):
                if not (isinstance(o, dict) and isinstance(o.get("path"), str) and not _rel_path_problem(o["path"])):
                    continue
                p = os.path.join(folder, *o["path"].split("/"))
                if not os.path.isfile(p):
                    errs.append("%s is missing (run build_vegetation.py)" % o["path"])
                elif sha256_file(p) != o.get("sha256"):
                    errs.append("%s sha256 does not match the manifest" % o["path"])
    return errs


def main(argv):
    if len(argv) < 3 or argv[1] != "check":
        print("usage: manifest.py check <asset-folder> [--verify-files]", file=sys.stderr)
        return 1
    errs = check_folder(argv[2], "--verify-files" in argv[3:])
    name = os.path.basename(os.path.abspath(argv[2]))
    if errs:
        print("INVALID %s" % name)
        for e in errs:
            print("  - " + e)
        return 1
    print("OK %s" % name)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
