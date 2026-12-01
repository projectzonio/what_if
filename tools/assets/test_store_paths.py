"""Tests for store_paths.py and verify-store.py (WI-063, ADR-018). Run: python -X utf8 tools/assets/test_store_paths.py  (stdlib unittest, synthetic data only)."""
import hashlib
import importlib.util
import json
import os
import shutil
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import store_paths  # noqa: E402

_spec = importlib.util.spec_from_file_location("verify_store", HERE / "verify-store.py")
verify_store = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(verify_store)

ENV_KEYS = (store_paths.ENV_STORE, store_paths.ENV_THIRDPARTY, store_paths.ENV_OPENDATA)


def clean_env(**extra):
    env = {k: v for k, v in os.environ.items() if k not in ENV_KEYS}
    env.update(extra)
    return mock.patch.dict(os.environ, env, clear=True)


class ResolverOrder(unittest.TestCase):
    def test_default(self):
        with clean_env():
            self.assertEqual(store_paths.store_root(), Path("D:/workspace/shared-assets"))
            self.assertEqual(store_paths.thirdparty_root(), Path("D:/workspace/shared-assets/thirdparty"))
            self.assertEqual(store_paths.opendata_root(), Path("D:/workspace/shared-assets/opendata"))

    def test_legacy_env_is_used_when_store_env_absent(self):
        with clean_env(NR_THIRDPARTY_ROOT="X:/tp", NR_OPENDATA_DIR="X:/od"):
            self.assertEqual(store_paths.thirdparty_root(), Path("X:/tp"))
            self.assertEqual(store_paths.opendata_root(), Path("X:/od"))

    def test_store_env_wins_over_legacy(self):
        with clean_env(WHATIF_ASSET_STORE="S:/store", NR_THIRDPARTY_ROOT="X:/tp", NR_OPENDATA_DIR="X:/od"):
            self.assertEqual(store_paths.store_root(), Path("S:/store"))
            self.assertEqual(store_paths.thirdparty_root(), Path("S:/store/thirdparty"))
            self.assertEqual(store_paths.opendata_root(), Path("S:/store/opendata"))

    def test_blank_env_is_ignored(self):
        with clean_env(WHATIF_ASSET_STORE="  ", NR_THIRDPARTY_ROOT=""):
            self.assertEqual(store_paths.thirdparty_root(), Path("D:/workspace/shared-assets/thirdparty"))


class AssetFiles(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix="wi063-"))
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)

    def test_existing_asset(self):
        (self.tmp / "thirdparty" / "ambientcg-x1" / "files").mkdir(parents=True)
        with clean_env(WHATIF_ASSET_STORE=str(self.tmp)):
            self.assertEqual(store_paths.asset_files("ambientcg-x1"), self.tmp / "thirdparty" / "ambientcg-x1" / "files")

    def test_missing_asset_names_id_and_fetch_command(self):
        (self.tmp / "thirdparty").mkdir()
        with clean_env(WHATIF_ASSET_STORE=str(self.tmp)):
            with self.assertRaises(store_paths.AssetMissingError) as cm:
                store_paths.asset_files("polyhaven-nope_01")
        msg = str(cm.exception)
        self.assertIn("polyhaven-nope_01", msg)
        self.assertIn("fetch_model.py", msg)
        self.assertIn("fetch_texture.py", msg)
        self.assertIsInstance(cm.exception, FileNotFoundError)

    def test_missing_asset_does_not_fall_back_elsewhere(self):
        # store env set, but the asset only exists under the legacy variable: still an error (no silent fallback)
        legacy = self.tmp / "legacy"
        (legacy / "a1" / "files").mkdir(parents=True)
        (self.tmp / "store" / "thirdparty").mkdir(parents=True)
        with clean_env(WHATIF_ASSET_STORE=str(self.tmp / "store"), NR_THIRDPARTY_ROOT=str(legacy)):
            with self.assertRaises(store_paths.AssetMissingError):
                store_paths.asset_files("a1")

    def test_bad_id_rejected(self):
        for bad in ("", "../x", "a/b", "A_upper", "x y", None):
            with self.assertRaises(ValueError):
                store_paths.asset_files(bad)


class MachineLocks(unittest.TestCase):
    def test_locks(self):
        locks = [p.as_posix() for p in store_paths.machine_locks()]
        self.assertEqual(locks[0], "D:/workspace/.pool-monitor/gpu.lock")
        legacy = store_paths.legacy_source_root().as_posix()
        self.assertIn(legacy + "/.git/nightracer-slot.lock", locks)
        self.assertIn(legacy + "/.git/nightracer-measure.lock", locks)
        self.assertEqual(len(locks), 3)


class VerifyStore(unittest.TestCase):
    """verify-store.py against a fixture with its own root (never the real store)."""

    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix="wi063v-"))
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.manifests = self.tmp / "manifests"
        self.store = self.tmp / "store"
        self.data = {"files/albedo.png": b"A" * 100, "files/normal.png": b"N" * 50}
        for aid in ("fix-one", "fix-two"):
            (self.manifests / aid).mkdir(parents=True)
            (self.store / aid / "files").mkdir(parents=True)
            files = []
            for rel, blob in self.data.items():
                (self.store / aid / rel).write_bytes(blob)
                files.append({"path": rel, "sha256": hashlib.sha256(blob).hexdigest(), "bytes": len(blob)})
            (self.manifests / aid / "manifest.json").write_text(json.dumps({"asset_id": aid, "files": files}), encoding="utf-8")

    def run_verify(self, **kw):
        return verify_store.verify_store(self.manifests, self.store, **kw)

    def test_pass(self):
        rep = self.run_verify()
        self.assertEqual(rep["verdict"], "PASS")
        self.assertEqual(rep["counts"], {"PASS": 2, "FAIL": 0, "MISSING": 0})

    def test_changed_byte_is_fail(self):
        p = self.store / "fix-two" / "files" / "albedo.png"
        blob = bytearray(p.read_bytes())
        blob[10] ^= 0x01  # same size, one bit
        p.write_bytes(bytes(blob))
        rep = self.run_verify()
        self.assertEqual(rep["verdict"], "FAIL")
        bad = {a["asset_id"]: a for a in rep["assets"]}
        self.assertEqual(bad["fix-one"]["status"], "PASS")
        self.assertEqual(bad["fix-two"]["status"], "FAIL")
        self.assertIn("sha256", bad["fix-two"]["problems"][0])
        # sizes-only mode cannot see a same-size change
        self.assertEqual(self.run_verify(hashing=False)["verdict"], "PASS")

    def test_wrong_size_is_fail_even_without_hash(self):
        (self.store / "fix-one" / "files" / "normal.png").write_bytes(b"N" * 49)
        self.assertEqual(self.run_verify(hashing=False)["verdict"], "FAIL")

    def test_missing_file_and_missing_folder(self):
        (self.store / "fix-one" / "files" / "normal.png").unlink()
        shutil.rmtree(self.store / "fix-two" / "files")
        rep = self.run_verify()
        self.assertEqual(rep["verdict"], "MISSING")
        st = {a["asset_id"]: a["status"] for a in rep["assets"]}
        self.assertEqual(st, {"fix-one": "MISSING", "fix-two": "MISSING"})

    def test_fail_outranks_missing(self):
        (self.store / "fix-one" / "files" / "normal.png").unlink()
        (self.store / "fix-two" / "files" / "albedo.png").write_bytes(b"B" * 100)
        self.assertEqual(self.run_verify()["verdict"], "FAIL")

    def test_cli_exit_codes_and_json(self):
        base = ["--manifests", str(self.manifests), "--thirdparty", str(self.store)]
        self.assertEqual(verify_store.main(base + ["--json"]), 0)
        (self.store / "fix-one" / "files" / "normal.png").unlink()
        self.assertEqual(verify_store.main(base), 2)
        (self.store / "fix-two" / "files" / "albedo.png").write_bytes(b"B" * 100)
        self.assertEqual(verify_store.main(base), 1)
        self.assertEqual(verify_store.main(["--manifests", str(self.tmp / "nope"), "--thirdparty", str(self.store)]), 2)


if __name__ == "__main__":
    unittest.main()
