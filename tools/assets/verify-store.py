#!/usr/bin/env python
"""Verify the shared asset store against the manifests in the repo (ADR-018, WI-063). stdlib only.

For every assets/thirdparty/<id>/manifest.json compare each files[] entry (path, bytes, sha256) with the bytes the resolver
(store_paths.py) finds under <thirdparty root>/<id>/. Derivative outputs (files/derivatives/) are not checked here.

Per asset:  PASS    every listed file is present with the right size and sha256
            FAIL    a file is present but size or sha256 differs (corrupt or changed copy)
            MISSING the asset's files/ folder or a listed file is absent (the store cannot serve it; fetch it again)
Exit code:  0 = all PASS;  1 = at least one FAIL;  2 = no FAIL but at least one MISSING, or invalid run (manifests/store folder not found).
The store is cache: FAIL/MISSING are fixed by re-fetching (tools/assets/fetch_texture.py, fetch_model.py), never by editing a manifest.

CLI: python -X utf8 tools/assets/verify-store.py [--json] [--no-hash] [--manifests DIR] [--thirdparty DIR]
  --no-hash       compare sizes only (fast, finds missing/truncated files, not same-size corruption)
  --manifests DIR manifest folder (default <repo>/assets/thirdparty)
  --thirdparty DIR  store folder holding <id>/files (default store_paths.thirdparty_root(), i.e. WHATIF_ASSET_STORE / NR_THIRDPARTY_ROOT / shared-assets)
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import store_paths  # noqa: E402

REPO = HERE.parents[1]
CHUNK = 1 << 20


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(CHUNK), b""):
            h.update(chunk)
    return h.hexdigest()


def verify_asset(asset_id: str, manifest: dict, thirdparty: Path, hashing: bool = True) -> dict:
    """Return {"asset_id", "status", "files": n, "bytes": total, "problems": [...]}."""
    res = {"asset_id": asset_id, "status": "PASS", "files": 0, "bytes": 0, "problems": []}
    base = thirdparty / asset_id
    fail = missing = False
    if not (base / "files").is_dir():
        res["status"] = "MISSING"
        res["problems"].append("files/ folder missing: %s" % (base / "files"))
        res["files"] = len(manifest.get("files") or [])
        return res
    for f in manifest.get("files") or []:
        rel = f.get("path")
        if not isinstance(rel, str) or rel.startswith("/") or ".." in rel.split("/"):
            res["problems"].append("unusable path in manifest: %r" % (rel,))
            fail = True
            continue
        res["files"] += 1
        p = base.joinpath(*rel.split("/"))
        if not p.is_file():
            res["problems"].append("%s missing" % rel)
            missing = True
            continue
        size = p.stat().st_size
        res["bytes"] += size
        if size != f.get("bytes"):
            res["problems"].append("%s bytes %d != manifest %s" % (rel, size, f.get("bytes")))
            fail = True
        elif hashing and sha256_file(p) != f.get("sha256"):
            res["problems"].append("%s sha256 differs from manifest" % rel)
            fail = True
    res["status"] = "FAIL" if fail else ("MISSING" if missing else "PASS")
    return res


def verify_store(manifests: Path, thirdparty: Path, hashing: bool = True) -> dict:
    results = []
    for d in sorted(p for p in manifests.iterdir() if p.is_dir()):
        mp = d / "manifest.json"
        if not mp.is_file():
            continue
        try:
            m = json.loads(mp.read_text(encoding="utf-8"))
        except (OSError, ValueError) as e:
            results.append({"asset_id": d.name, "status": "FAIL", "files": 0, "bytes": 0, "problems": ["manifest.json unreadable (%s)" % type(e).__name__]})
            continue
        results.append(verify_asset(d.name, m, thirdparty, hashing))
    counts = {s: sum(1 for r in results if r["status"] == s) for s in ("PASS", "FAIL", "MISSING")}
    verdict = "FAIL" if counts["FAIL"] else ("MISSING" if counts["MISSING"] else "PASS")
    return {"verdict": verdict, "hashed": hashing, "thirdparty": str(thirdparty), "manifests": str(manifests), "counts": counts, "assets": results}


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--json", action="store_true", help="machine-readable report")
    ap.add_argument("--no-hash", action="store_true", help="compare sizes only")
    ap.add_argument("--manifests", default=str(REPO / "assets" / "thirdparty"))
    ap.add_argument("--thirdparty", default=None)
    a = ap.parse_args(argv)
    manifests = Path(a.manifests)
    thirdparty = Path(a.thirdparty) if a.thirdparty else store_paths.thirdparty_root()
    for label, p in (("manifests", manifests), ("thirdparty store", thirdparty)):
        if not p.is_dir():
            print("INVALID RUN: %s folder not found: %s" % (label, p), file=sys.stderr)
            return 2
    rep = verify_store(manifests, thirdparty, hashing=not a.no_hash)
    if a.json:
        print(json.dumps(rep, indent=2))
    else:
        for r in rep["assets"]:
            print("%-8s %-40s %3d files %12d bytes" % (r["status"], r["asset_id"], r["files"], r["bytes"]))
            for pr in r["problems"]:
                print("           - %s" % pr)
        c = rep["counts"]
        print("verify-store: %s (PASS %d, FAIL %d, MISSING %d; %s) store=%s" % (rep["verdict"], c["PASS"], c["FAIL"], c["MISSING"], "sha256" if rep["hashed"] else "sizes only", rep["thirdparty"]))
    return {"PASS": 0, "FAIL": 1, "MISSING": 2}[rep["verdict"]]


if __name__ == "__main__":
    sys.exit(main())
