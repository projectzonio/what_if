"""Tests for manifest.py (RG-147). Run: python -X utf8 tools/assets/test_manifest.py  (stdlib unittest, synthetic data only)."""
import copy
import hashlib
import json
import os
import shutil
import sys
import tempfile
import unittest
import warnings

warnings.simplefilter("ignore", ResourceWarning)

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import manifest  # noqa: E402

EVIDENCE = b"<html>licence page fixture</html>"
H1, H2, H3 = ("%064x" % (0x1234567890abcdef1234567890abcdef1234567890abcdef1234567890abcde + i) for i in range(3))


def valid():
    def f(role, h):
        return {"path": "files/%s_2k.png" % role, "role": role, "sha256": h, "bytes": 1000, "format": "png", "width": 2048, "height": 2048, "bit_depth": 8}
    return {
        "schema": manifest.SCHEMA, "asset_id": "fix-asset", "title": "Fixture", "kind": "texture-material",
        "source": {"site": "ambientcg", "asset_url": "https://ambientcg.com/view?id=Fix", "author": "Fixture Studio", "retrieved_on": "2026-11-09"},
        "licence": {"id": "CC0-1.0", "page_url": "https://docs.ambientcg.com/license/", "quote": "All assets are CC0.",
                    "page_sha256": hashlib.sha256(EVIDENCE).hexdigest()},
        "declared": {"capture_method": "photogrammetry", "method_source": "asset-page", "ai_generated": "no", "native_resolution": 8192, "tileable": True},
        "files": [f("albedo", H1), f("normal", H2), f("height", H3)],
        "material": {"maps": {"albedo": "files/albedo_2k.png", "normal": "files/normal_2k.png", "height": "files/height_2k.png"},
                     "colour_space": {"albedo": "srgb", "normal": "linear", "height": "linear"}, "normal_convention": "opengl_y_up",
                     "normal_source": "scan", "height_encoding": "normalised", "tile_size_m": [2.0, 2.0], "tile_size_basis": "estimate",
                     "texel_density_px_per_m": 1024.0},
        "qa": {"tool": "texture-qa.py", "version": "1.0.0", "run_on": "2026-11-10", "result": "pass",
               "checks": [{"id": "4.1_albedo_range", "value": 1, "threshold": "x", "status": "pass"}]},
        "review": {"visual_by": "pending", "notes": ""},
    }


def put(m, dotted, value):
    node = m
    parts = dotted.split(".")
    for p in parts[:-1]:
        node = node[int(p)] if isinstance(node, list) else node[p]
    node[parts[-1]] = value


def drop(m, dotted):
    node = m
    parts = dotted.split(".")
    for p in parts[:-1]:
        node = node[int(p)] if isinstance(node, list) else node[p]
    del node[parts[-1]]


class ManifestTests(unittest.TestCase):
    def test_valid_passes(self):
        self.assertEqual(manifest.validate(valid(), "fix-asset"), [])

    def test_each_required_field_missing_fails(self):
        for path in ("schema", "asset_id", "title", "kind", "source", "source.site", "source.asset_url", "source.author", "source.retrieved_on",
                     "licence.id", "licence.page_url", "licence.quote", "licence.page_sha256", "declared.capture_method", "declared.method_source",
                     "declared.ai_generated", "declared.native_resolution", "declared.tileable", "files", "files.0.path", "files.0.sha256", "files.0.bytes",
                     "files.0.width", "files.0.bit_depth", "material", "material.maps", "material.colour_space", "material.normal_convention",
                     "material.normal_source", "material.height_encoding", "material.tile_size_m", "material.tile_size_basis",
                     "material.texel_density_px_per_m", "qa", "qa.tool", "qa.version", "qa.run_on", "qa.result", "qa.checks", "review", "review.visual_by"):
            m = valid()
            drop(m, path)
            self.assertTrue(manifest.validate(m, "fix-asset"), "no error for missing " + path)

    def test_rejections(self):
        cases = {
            "ai yes": ("declared.ai_generated", "yes"),
            "derived from albedo": ("material.normal_source", "derived_from_albedo"), "zero hash": ("files.0.sha256", "0" * 64),
            "placeholder hash": ("files.1.sha256", "<64 hex>"), "licence page placeholder": ("licence.page_sha256", "0" * 64),
            "other licence": ("licence.id", "CC-BY-4.0"), "unknown author": ("source.author", "Unknown"), "unknown site": ("source.site", "evilsite"),
            "http url": ("source.asset_url", "http://ambientcg.com/view"), "foreign host": ("source.asset_url", "https://evil.example/ambientcg.com"),
            "qa fail": ("qa.result", "fail"), "bad capture": ("declared.capture_method", "magic"), "id mismatch": ("asset_id", "other"),
            "traversal path": ("files.0.path", "files/../../x.png"), "absolute path": ("files.0.path", "/etc/x.png"), "wrong convention": ("material.normal_convention", "dx"),
            "density typed wrong": ("material.texel_density_px_per_m", 999.0), "long title": ("title", "x" * 121),
            "quote too long": ("licence.quote", "word " * 41), "bad date": ("source.retrieved_on", "09.11.2026"), "pending without review date ok but bad on": ("review.visual_on", "2026-11-10"),
        }
        for name, (path, val) in cases.items():
            m = valid()
            put(m, path, val)
            self.assertTrue(manifest.validate(m, "fix-asset"), "accepted: " + name)

    def test_not_stated_ai_needs_site_rule_or_physical_capture(self):
        m = valid()
        put(m, "declared.ai_generated", "not-stated")
        self.assertEqual(manifest.validate(m, "fix-asset"), [])  # photogrammetry stated on the asset page
        put(m, "declared.capture_method", "unknown")
        self.assertTrue(manifest.validate(m, "fix-asset"))
        put(m, "declared.method_source", "site-rule")
        self.assertEqual(manifest.validate(m, "fix-asset"), [])  # Poly Haven style: the site rule bans generative AI
        put(m, "declared.tileable", "not-stated")
        self.assertEqual(manifest.validate(m, "fix-asset"), [])

    def test_pending_review_needs_qa_result(self):
        m = valid()
        drop(m, "qa.result")
        errs = manifest.validate(m, "fix-asset")
        self.assertTrue(any("pending" in e for e in errs))

    def test_reviewed_needs_date_and_flag_needs_notes(self):
        m = valid()
        put(m, "review.visual_by", "reviewer")
        self.assertTrue(manifest.validate(m, "fix-asset"))  # no visual_on
        put(m, "review.visual_on", "2026-11-10")
        self.assertEqual(manifest.validate(m, "fix-asset"), [])
        put(m, "qa.result", "flag")
        self.assertTrue(manifest.validate(m, "fix-asset"))  # flag without notes
        put(m, "review.notes", "false positive explained")
        self.assertEqual(manifest.validate(m, "fix-asset"), [])

    def test_map_must_point_at_listed_file_with_same_role(self):
        m = valid()
        put(m, "material.maps.albedo", "files/missing.png")
        self.assertTrue(manifest.validate(m, "fix-asset"))
        m = valid()
        put(m, "material.maps.albedo", "files/normal_2k.png")
        self.assertTrue(manifest.validate(m, "fix-asset"))

    def test_archive_member_rules(self):
        m = valid()
        m["files"][0].update({"url": "https://ambientcg.com/get?file=x.zip", "archive_member": "a.png", "archive_sha256": H1})
        self.assertEqual(manifest.validate(m, "fix-asset"), [])
        m["files"][0]["archive_member"] = "../a.png"
        self.assertTrue(manifest.validate(m, "fix-asset"))

    def test_folder_check_evidence_and_files(self):
        tmp = tempfile.mkdtemp()
        try:
            d = os.path.join(tmp, "fix-asset")
            os.makedirs(os.path.join(d, "evidence"))
            self.assertEqual(manifest.check_folder(d), ["missing manifest.json"])
            m = valid()
            json.dump(m, open(os.path.join(d, "manifest.json"), "w"))
            self.assertTrue(any("evidence" in e for e in manifest.check_folder(d)))
            open(os.path.join(d, "evidence", "licence.html"), "wb").write(EVIDENCE)
            self.assertEqual(manifest.check_folder(d), [])
            self.assertTrue(any("missing" in e for e in manifest.check_folder(d, verify_files=True)))
            os.makedirs(os.path.join(d, "files"))
            for f in m["files"]:
                open(os.path.join(d, *f["path"].split("/")), "wb").write(b"x")
            self.assertTrue(any("sha256" in e for e in manifest.check_folder(d, verify_files=True)))
            open(os.path.join(d, "evidence", "licence.html"), "wb").write(b"changed")
            self.assertTrue(any("matches no file" in e for e in manifest.check_folder(d)))
        finally:
            shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    unittest.main()
