#!/usr/bin/env python
"""Resolver for the shared asset store (ADR-018, D-047, WI-063). stdlib only.

One store per machine, outside both repositories: D:/workspace/shared-assets/
  thirdparty/<asset-id>/files/...   CC0 binaries (provenance - manifest.json, qa.json, evidence/ - stays in the repo)
  opendata/{osm-<window>,dem}       OSM (ODbL) and DEM cache
Phase 1: the entries are directory junctions onto the current data (tools/assets/link-store.ps1).

Resolution order (ADR-018 point 3):
  1. WHATIF_ASSET_STORE            -> <it>/thirdparty, <it>/opendata
  2. NR_THIRDPARTY_ROOT / NR_OPENDATA_DIR (backward compatibility; point at the folder itself)
  3. default D:/workspace/shared-assets
A missing asset is an error naming the asset id and the fetch command, never a silent fallback to another place.

CLI: python -X utf8 tools/assets/store_paths.py [--legacy-source | asset-id ...]   prints the resolved roots (and the files dir of each id).
"""
from __future__ import annotations

import os
import re
import sys
from pathlib import Path

ENV_STORE = "WHATIF_ASSET_STORE"
ENV_THIRDPARTY = "NR_THIRDPARTY_ROOT"
ENV_OPENDATA = "NR_OPENDATA_DIR"
DEFAULT_STORE = "D:/workspace/shared-assets"
# Phase 1 (ADR-018 point 4): the data still lives in the paused race_game checkout; the store entries are junctions onto it.
# This file is the only one in What If code allowed to name that path (hygiene rule); link-store.ps1 asks for it via --legacy-source.
LEGACY_SOURCE = "D:/workspace/race_game"
GPU_LOCK = "D:/workspace/.pool-monitor/gpu.lock"
ASSET_ID_RE = re.compile(r"^[a-z0-9][a-z0-9_-]*$")  # same as tools/assets/manifest.py ID_RE; also blocks path traversal


class AssetMissingError(FileNotFoundError):
    """The files of an asset (or the whole store) are not where the resolver looks."""


def _env(name: str) -> str | None:
    v = os.environ.get(name)
    return v if v and v.strip() else None


def store_root() -> Path:
    """Store root: $WHATIF_ASSET_STORE or D:/workspace/shared-assets (not checked for existence)."""
    return Path(_env(ENV_STORE) or DEFAULT_STORE)


def thirdparty_root() -> Path:
    """Folder that holds <asset-id>/files: store override, then $NR_THIRDPARTY_ROOT, then <default store>/thirdparty."""
    if _env(ENV_STORE):
        return store_root() / "thirdparty"
    return Path(_env(ENV_THIRDPARTY) or (DEFAULT_STORE + "/thirdparty"))


def opendata_root() -> Path:
    """Folder that holds osm-<window>/ and dem/: store override, then $NR_OPENDATA_DIR, then <default store>/opendata."""
    if _env(ENV_STORE):
        return store_root() / "opendata"
    return Path(_env(ENV_OPENDATA) or (DEFAULT_STORE + "/opendata"))


def fetch_hint(asset_id: str) -> str:
    return ("fetch the files from the manifest URLs: python -X utf8 tools/assets/fetch_texture.py <folder> (textures) or "
            "fetch_model.py fetch <folder> (polyhaven models); <folder> = %s/%s holding a copy of assets/thirdparty/%s/manifest.json "
            "(+ evidence/); the phase-1 junctions are made by tools/assets/link-store.ps1; verify with tools/assets/verify-store.py"
            % (thirdparty_root().as_posix(), asset_id, asset_id))


def asset_files(asset_id: str) -> Path:
    """<thirdparty root>/<asset-id>/files; AssetMissingError (with id and fetch command) if it is not a directory."""
    if not isinstance(asset_id, str) or not ASSET_ID_RE.match(asset_id):
        raise ValueError("invalid asset id %r (expected %s)" % (asset_id, ASSET_ID_RE.pattern))
    p = thirdparty_root() / asset_id / "files"
    if not p.is_dir():
        raise AssetMissingError("asset %s: %s is missing; %s" % (asset_id, p, fetch_hint(asset_id)))
    return p


def legacy_source_root() -> Path:
    """Checkout that physically holds the data in phase 1 (junction targets, legacy locks)."""
    return Path(LEGACY_SOURCE)


def machine_locks() -> list[Path]:
    """Machine-wide notebook/GPU locks: the pool-monitor lock, plus the legacy NightRacer locks (race_game/.git).

    ADR-018 point 6: this is the ONLY place in What If code that may name a race_game path (hygiene rule exempts this file);
    run_ab.py treats a present lock as "notebook busy".
    """
    legacy = [legacy_source_root() / ".git" / n for n in ("nightracer-slot.lock", "nightracer-measure.lock")]
    return [Path(GPU_LOCK)] + legacy


def main(argv: list[str]) -> int:
    if argv[:1] == ["--legacy-source"]:
        print(legacy_source_root().as_posix())
        return 0
    print("store_root      %s" % store_root())
    print("thirdparty_root %s" % thirdparty_root())
    print("opendata_root   %s" % opendata_root())
    rc = 0
    for aid in argv:
        try:
            print("%s -> %s" % (aid, asset_files(aid)))
        except (AssetMissingError, ValueError) as e:
            print("ERROR %s" % e)
            rc = 1
    return rc


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
