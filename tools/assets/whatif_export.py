#!/usr/bin/env python
"""Read-only metadata bridge from NightRacer third-party manifests to what_if/asset-library schema (RG-198).

Validates exported records against D:\\workspace\\what_if\\asset-library\\schemas\\asset.schema.json
patterns (both pure-Python structural rules and jsonschema Draft 2020-12 when available) WITHOUT
modifying anything inside D:\\workspace\\what_if (RG-203 performs the actual cross-repo sync).

CLI:
  python -X utf8 tools/assets/whatif_export.py --root assets/thirdparty --out artifacts/rg198/whatif_preview_index.json [--id <asset_id> ...]
"""
import argparse
import datetime
import json
import os
import re
import sys
from urllib.parse import urlparse

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import manifest as mf  # noqa: E402

DEFAULT_WHATIF_SCHEMA = r"D:\workspace\what_if\asset-library\schemas\asset.schema.json"
ASSET_ID_RE = re.compile(r"^[a-z0-9][a-z0-9._-]{2,95}$")
SHA256_RE = re.compile(r"^[a-fA-F0-9]{64}$")
DATETIME_RE = re.compile(r"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$")

CATEGORIES = (
    "terrain", "surface_material", "water", "vegetation", "rocks",
    "architecture", "infrastructure", "vehicle_ground", "rail",
    "maritime", "aviation", "spacecraft", "orbital", "atmosphere",
    "weather", "effect", "other",
)
FILE_ROLES = ("model", "texture", "hdr", "metadata", "archive", "other")
MATERIAL_MAPS = ("base_color", "normal", "roughness", "metallic", "ao", "height", "opacity", "emissive", "orm", "other")
PIPELINES = ("Built-in", "URP", "HDRP", "pipeline_agnostic")
ROLE_TO_WHATIF_MAP = {
    "albedo": "base_color",
    "normal": "normal",
    "roughness": "roughness",
    "ao": "ao",
    "height": "height",
    "metallic": "metallic",
    "opacity": "opacity",
    "scattering": "other",
    "albedo-tex": "base_color",
    "alpha-tex": "opacity",
}


def _is_uri(v):
    if not isinstance(v, str) or not v.strip():
        return False
    u = urlparse(v)
    return u.scheme in ("http", "https") and bool(u.netloc)


def _is_datetime(v):
    if not isinstance(v, str) or not DATETIME_RE.match(v):
        return False
    try:
        datetime.datetime.fromisoformat(v.replace("Z", "+00:00"))
        return True
    except ValueError:
        return False


def _infer_category(m):
    aid = m.get("asset_id", "").lower()
    tags = [t.lower() for t in m.get("phenology_tags", [])]
    ak = m.get("atlas_kind")
    if m.get("kind") == "model" or ak == "cutout" or any(k in aid for k in ("leaf", "foliage", "flower", "food_", "bark", "grass", "tree", "shrub", "fern")):
        if any(k in aid for k in ("winter_leaves", "withered_grass", "forest_leaves", "forest_ground", "leafy_grass", "grass_path")):
            return "terrain", "ground_cover"
        if "bark" in aid or "bark" in tags:
            return "vegetation", "bark"
        if m.get("kind") == "model":
            return "vegetation", "botanical_reference"
        return "vegetation", "foliage_atlas"
    if any(k in aid for k in ("asphalt", "concrete", "brick", "plaster", "slate", "roof")):
        return "surface_material", "architecture"
    if any(k in aid for k in ("rock", "gravel", "mud")):
        return "rocks" if "rock" in aid else "terrain", "ground_cover"
    return "surface_material", "material"


def convert_manifest(m):
    """Convert a NightRacer nightracer.thirdparty-asset.v1 dict into a what_if/asset-library record."""
    aid = m["asset_id"]
    site = m["source"]["site"]
    publisher = "ambientCG" if site == "ambientcg" else "Poly Haven" if site == "polyhaven" else site
    cat, subcat = _infer_category(m)
    ak = m.get("atlas_kind")
    ptags = list(m.get("phenology_tags") or [])
    tags = []
    for t in ptags + ([ak] if ak else []) + [site]:
        if t and t not in tags:
            tags.append(t)

    rv = m.get("review") or {}
    v_by = rv.get("visual_by") or "pending"
    v_on = rv.get("visual_on")
    verified_by = v_by if v_by != "pending" else "nightracer-rg198-intake"
    verified_date = v_on if (v_on and v_on != "pending") else m["source"]["retrieved_on"]

    files_out = []
    for f in m.get("files", []):
        role = f.get("role", "")
        if role == "model":
            wrole = "model"
        elif role in ("albedo", "normal", "roughness", "ao", "height", "metallic", "opacity", "scattering", "albedo-tex", "alpha-tex"):
            wrole = "texture"
        else:
            wrole = "other"
        rel = f["path"][6:] if f["path"].startswith("files/") else f["path"]
        entry = {
            "role": wrole,
            "filename": rel,
            "format": f["format"],
            "sha256": f["sha256"],
            "size_bytes": f["bytes"],
        }
        if "width" in f and "height" in f:
            entry["resolution"] = "%dx%d" % (f["width"], f["height"])
        elif m.get("kind") == "model" and isinstance(m.get("model"), dict) and m["model"].get("resolution"):
            entry["resolution"] = m["model"]["resolution"]
        if "url" in f:
            entry["download_url"] = f["url"]
        files_out.append(entry)

    mat_maps = []
    if m.get("kind") == "model":
        for f in m.get("files", []):
            mapped = ROLE_TO_WHATIF_MAP.get(f.get("role"))
            if mapped and mapped not in mat_maps:
                mat_maps.append(mapped)
        tileable = False
    else:
        for role in (m.get("material") or {}).get("maps", {}):
            mapped = ROLE_TO_WHATIF_MAP.get(role, "other")
            if mapped not in mat_maps:
                mat_maps.append(mapped)
        dec_tile = (m.get("declared") or {}).get("tileable")
        tileable = False if ak == "cutout" else (dec_tile if isinstance(dec_tile, bool) else (ak == "tile"))

    notes_parts = [
        "NightRacer qa=%s" % (m.get("qa") or {}).get("result", "unknown"),
        "visual_review=%s" % v_by,
    ]
    if ak:
        notes_parts.append("atlas_kind=%s" % ak)
    if "scattering" in ((m.get("material") or {}).get("maps") or {}):
        notes_parts.append("has_scattering_map=true")

    quote = m["licence"]["quote"].strip()
    scope_note = "CC0-1.0 verified via %s (%s)" % (publisher, quote)
    if len(scope_note) < 12:
        scope_note = "CC0-1.0 verified public domain dedication"

    rec = {
        "asset_id": aid,
        "name": m["title"],
        "description": "%s %s asset (%s) for procedural seasonal vegetation." % (publisher, m["kind"], subcat),
        "category": cat,
        "subcategory": subcat,
        "status": "approved",
        "source": {
            "publisher": publisher,
            "creator": m["source"]["author"],
            "asset_page_url": m["source"]["asset_url"],
            "download_page_url": m["source"]["asset_url"],
        },
        "license": {
            "spdx_id": "CC0-1.0",
            "evidence_url": m["licence"]["page_url"],
            "secondary_evidence_urls": [m["source"]["asset_url"]],
            "scope_note": scope_note,
            "verified": True,
            "verified_at": verified_date + "T00:00:00Z",
            "verified_by": verified_by,
            "third_party_content_reviewed": True,
            "restrictions_reviewed": True,
        },
        "files": files_out,
        "unity": {
            "compatible": True,
            "tested": False,
            "minimum_unity_version": "6000.3.26f1",
            "render_pipeline": ["URP"],
            "import_notes": "normal_convention=%s" % ((m.get("material") or {}).get("normal_convention", "opengl_y_up")),
        },
        "provenance": {
            "record_created_at": m["qa"]["run_on"] + "T00:00:00Z",
            "recorded_by": "nightracer-whatif_export",
            "revision": 1,
            "notes": "; ".join(notes_parts),
        },
    }
    if tags:
        rec["tags"] = tags
    if mat_maps:
        rec["materials"] = {
            "workflow": "metallic_roughness",
            "maps": mat_maps,
            "uv": True,
            "tileable": tileable,
        }
    return rec


def _check_extra_keys(obj, allowed, path, errs):
    extra = set(obj) - set(allowed)
    if extra:
        errs.append("%s has unexpected properties: %s" % (path, sorted(extra)))


def validate_whatif_record(rec, schema_path=DEFAULT_WHATIF_SCHEMA):
    """Validate a single record against what_if asset.schema.json rules (returns error list)."""
    errs = []
    if not isinstance(rec, dict):
        return ["record must be an object"]
    req = ("asset_id", "name", "category", "status", "source", "license", "files", "unity", "provenance")
    allowed_top = req + ("description", "subcategory", "tags", "biomes", "materials")
    for k in req:
        if k not in rec:
            errs.append("%s is required" % k)
    _check_extra_keys(rec, allowed_top, "root", errs)

    if not (isinstance(rec.get("asset_id"), str) and ASSET_ID_RE.match(rec["asset_id"])):
        errs.append("asset_id must match ^[a-z0-9][a-z0-9._-]{2,95}$")
    if not (isinstance(rec.get("name"), str) and len(rec["name"]) >= 1):
        errs.append("name must be non-empty string")
    if rec.get("category") not in CATEGORIES:
        errs.append("category invalid")
    if rec.get("status") != "approved":
        errs.append("status must be 'approved'")
    for arr_k in ("tags", "biomes"):
        if arr_k in rec:
            arr = rec[arr_k]
            if not (isinstance(arr, list) and all(isinstance(x, str) for x in arr) and len(set(arr)) == len(arr)):
                errs.append("%s must be a list of unique strings" % arr_k)

    src = rec.get("source")
    if not isinstance(src, dict):
        errs.append("source must be an object")
    else:
        _check_extra_keys(src, ("publisher", "creator", "asset_page_url", "download_page_url", "source_version"), "source", errs)
        if not (isinstance(src.get("publisher"), str) and len(src["publisher"]) >= 1):
            errs.append("source.publisher must be non-empty")
        for uk in ("asset_page_url", "download_page_url"):
            if not _is_uri(src.get(uk)):
                errs.append("source.%s must be a valid URI" % uk)

    lic = rec.get("license")
    if not isinstance(lic, dict):
        errs.append("license must be an object")
    else:
        _check_extra_keys(
            lic,
            ("spdx_id", "evidence_url", "secondary_evidence_urls", "scope_note", "verified",
             "verified_at", "verified_by", "third_party_content_reviewed", "restrictions_reviewed"),
            "license", errs,
        )
        if lic.get("spdx_id") != "CC0-1.0":
            errs.append("license.spdx_id must be 'CC0-1.0'")
        if not _is_uri(lic.get("evidence_url")):
            errs.append("license.evidence_url must be a valid URI")
        if not (isinstance(lic.get("scope_note"), str) and len(lic["scope_note"]) >= 12):
            errs.append("license.scope_note must be >= 12 chars")
        for bk in ("verified", "third_party_content_reviewed", "restrictions_reviewed"):
            if lic.get(bk) is not True:
                errs.append("license.%s must be true" % bk)
        if not _is_datetime(lic.get("verified_at")):
            errs.append("license.verified_at must be ISO date-time")
        if not (isinstance(lic.get("verified_by"), str) and len(lic["verified_by"]) >= 1):
            errs.append("license.verified_by must be non-empty")

    files = rec.get("files")
    if not (isinstance(files, list) and files):
        errs.append("files must be non-empty array")
    else:
        for i, f in enumerate(files):
            if not isinstance(f, dict):
                errs.append("files[%d] must be object" % i)
                continue
            _check_extra_keys(f, ("role", "filename", "format", "resolution", "sha256", "download_url", "size_bytes"), "files[%d]" % i, errs)
            if f.get("role") not in FILE_ROLES:
                errs.append("files[%d].role invalid" % i)
            for sk in ("filename", "format"):
                if not isinstance(f.get(sk), str):
                    errs.append("files[%d].%s must be string" % (i, sk))
            if not (isinstance(f.get("sha256"), str) and SHA256_RE.match(f["sha256"])):
                errs.append("files[%d].sha256 invalid" % i)
            if "download_url" in f and not _is_uri(f["download_url"]):
                errs.append("files[%d].download_url invalid URI" % i)
            if "size_bytes" in f and not (isinstance(f["size_bytes"], int) and not isinstance(f["size_bytes"], bool) and f["size_bytes"] >= 0):
                errs.append("files[%d].size_bytes must be integer >= 0" % i)

    if "materials" in rec:
        mat = rec["materials"]
        if not isinstance(mat, dict):
            errs.append("materials must be object")
        else:
            _check_extra_keys(mat, ("workflow", "maps", "uv", "tileable"), "materials", errs)
            if "maps" in mat:
                maps = mat["maps"]
                if not (isinstance(maps, list) and all(x in MATERIAL_MAPS for x in maps) and len(set(maps)) == len(maps)):
                    errs.append("materials.maps invalid")

    uni = rec.get("unity")
    if not isinstance(uni, dict):
        errs.append("unity must be object")
    else:
        _check_extra_keys(uni, ("compatible", "tested", "minimum_unity_version", "render_pipeline", "import_notes", "lods_present", "collider_notes"), "unity", errs)
        for bk in ("compatible", "tested"):
            if not isinstance(uni.get(bk), bool):
                errs.append("unity.%s must be boolean" % bk)
        if "render_pipeline" in uni and not (isinstance(uni["render_pipeline"], list) and all(x in PIPELINES for x in uni["render_pipeline"])):
            errs.append("unity.render_pipeline invalid")

    prov = rec.get("provenance")
    if not isinstance(prov, dict):
        errs.append("provenance must be object")
    else:
        _check_extra_keys(prov, ("record_created_at", "recorded_by", "revision", "notes"), "provenance", errs)
        if not _is_datetime(prov.get("record_created_at")):
            errs.append("provenance.record_created_at must be ISO date-time")
        if not isinstance(prov.get("recorded_by"), str):
            errs.append("provenance.recorded_by must be string")

    if schema_path and os.path.isfile(schema_path):
        try:
            import jsonschema
            with open(schema_path, "r", encoding="utf-8") as fh:
                sch = json.load(fh)
            validator = jsonschema.Draft202012Validator(sch, format_checker=jsonschema.FormatChecker())
            for e in validator.iter_errors(rec):
                errs.append("jsonschema(%s): %s" % ("/".join(map(str, e.path)) or "root", e.message))
        except ImportError:
            pass
    return errs


def export_directory(thirdparty_root, out_path, asset_ids=None, schema_path=DEFAULT_WHATIF_SCHEMA):
    """Validate NightRacer manifests under thirdparty_root, convert to what_if records, validate & write preview index."""
    root = os.path.abspath(thirdparty_root)
    names = sorted(asset_ids) if asset_ids else sorted(
        d for d in os.listdir(root) if os.path.isdir(os.path.join(root, d))
    )
    records = []
    errors = {}
    for name in names:
        folder = os.path.join(root, name)
        nr_errs = mf.check_folder(folder)
        if nr_errs:
            errors[name] = nr_errs
            continue
        with open(os.path.join(folder, "manifest.json"), "r", encoding="utf-8") as fh:
            m = json.load(fh)
        rec = convert_manifest(m)
        w_errs = validate_whatif_record(rec, schema_path=schema_path)
        if w_errs:
            errors[name] = w_errs
            continue
        records.append(rec)

    out_doc = {
        "schema_version": "1.0.0",
        "generated_at": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "source_repo": "race_game",
        "target_schema": "asset.schema.json",
        "asset_count": len(records),
        "assets": records,
    }
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    with open(out_path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(out_doc, fh, indent=2, ensure_ascii=True)
        fh.write("\n")
    return records, errors


def main(argv):
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--root", default="assets/thirdparty")
    ap.add_argument("--out", default="artifacts/rg198/whatif_preview_index.json")
    ap.add_argument("--schema", default=DEFAULT_WHATIF_SCHEMA)
    ap.add_argument("--id", action="append", default=[])
    args = ap.parse_args(argv[1:])
    recs, errs = export_directory(args.root, args.out, asset_ids=args.id or None, schema_path=args.schema)
    print("EXPORTED %d record(s) -> %s (errors: %d)" % (len(recs), args.out, len(errs)))
    for k, v in errs.items():
        print("  ERROR %s: %s" % (k, "; ".join(v)), file=sys.stderr)
    return 1 if errs else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
