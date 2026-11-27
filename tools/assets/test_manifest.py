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

    def test_opacity_scattering_and_phenology_metadata(self):
        m = valid()
        m["atlas_kind"] = "cutout"
        m["phenology_tags"] = ["spring", "summer", "leaf", "oak"]
        m["files"].extend([
            {"path": "files/opacity_2k.png", "role": "opacity", "sha256": H4, "bytes": 900, "format": "png", "width": 2048, "height": 2048, "bit_depth": 8},
            {"path": "files/scattering_2k.png", "role": "scattering", "sha256": H5, "bytes": 950, "format": "png", "width": 2048, "height": 2048, "bit_depth": 8},
        ])
        m["material"]["maps"]["opacity"] = "files/opacity_2k.png"
        m["material"]["maps"]["scattering"] = "files/scattering_2k.png"
        m["material"]["colour_space"]["opacity"] = "linear"
        m["material"]["colour_space"]["scattering"] = "linear"
        self.assertEqual(manifest.validate(m, "fix-asset"), [])

        bad_cs = copy.deepcopy(m)
        bad_cs["material"]["colour_space"]["opacity"] = "srgb"
        self.assertTrue(manifest.validate(bad_cs, "fix-asset"))

        bad_sc = copy.deepcopy(m)
        bad_sc["material"]["colour_space"]["scattering"] = "srgb"
        self.assertTrue(manifest.validate(bad_sc, "fix-asset"))

        bad_ak = copy.deepcopy(m)
        bad_ak["atlas_kind"] = "sprite-sheet"
        self.assertTrue(manifest.validate(bad_ak, "fix-asset"))

        for bad_tags in ([], ["spring", "spring"], ["Bad Tag!"]):
            bt = copy.deepcopy(m)
            bt["phenology_tags"] = bad_tags
            self.assertTrue(manifest.validate(bt, "fix-asset"), str(bad_tags))


H4, H5, H6 = ("%064x" % (0xabcdef1234567890abcdef1234567890abcdef1234567890abcdef123456789 + i) for i in range(3))


def valid_model():
    """kind 'model' record (RG-191, ADR-039): sources under files/, derivatives under files/derivatives/."""
    m = valid()
    m["asset_id"] = "fix-model"
    m["kind"] = "model"
    m["source"] = {"site": "polyhaven", "asset_url": "https://polyhaven.com/a/fix_model", "author": "Fixture Studio", "retrieved_on": "2026-11-17"}
    m["licence"]["page_url"] = "https://polyhaven.com/license"
    m["declared"] = {"capture_method": "unknown", "method_source": "site-rule", "ai_generated": "not-stated", "native_resolution": 8192, "tileable": "not-stated"}
    m["files"] = [{"path": "files/fix_1k.gltf", "role": "model", "sha256": H1, "bytes": 9000, "format": "gltf", "url": "https://dl.polyhaven.org/file/x/fix_1k.gltf"},
                  {"path": "files/fix.bin", "role": "buffer", "sha256": H2, "bytes": 90000, "format": "bin"},
                  {"path": "files/textures/fix_diff_1k.jpg", "role": "albedo-tex", "sha256": H3, "bytes": 5000, "format": "jpg"}]
    del m["material"]
    m["model"] = {"source_tris": 3319, "height_m": 0.4, "bounds_m": [0.5, 0.4, 0.5], "import_format": "gltf", "resolution": "1k"}
    m["derivatives"] = [{"id": "fix-bake-v1", "parent_sha256": H1, "blender": {"version": "Blender 5.2.2 LTS"},
                         "script": {"path": "tools/assets/blender/bake_vegetation.py", "sha256": H4}, "settings": {"lod0_tris": 1500},
                         "outputs": [{"path": "files/derivatives/fix_lod0.nrm", "sha256": H5, "bytes": 1000, "tris": 990}]}]
    return m


class ModelManifestTests(unittest.TestCase):
    def test_valid_model_passes_and_texture_still_passes(self):
        self.assertEqual(manifest.validate(valid_model(), "fix-model"), [])
        self.assertEqual(manifest.validate(valid(), "fix-asset"), [])

    def test_model_without_derivatives_is_valid(self):
        m = valid_model()
        del m["derivatives"]
        self.assertEqual(manifest.validate(m, "fix-model"), [])

    def test_model_rejections(self):
        cases = {
            "unknown kind": ("kind", "mesh"), "no source tris": ("model.source_tris", 0), "bad height": ("model.height_m", -1),
            "bad bounds": ("model.bounds_m", [1, 2]), "fbx import": ("model.import_format", "fbx"), "resolution 8k": ("model.resolution", "8k"),
            "file role texture": ("files.1.role", "albedo"), "file format png-less": ("files.2.format", "exe"), "file outside files": ("files.1.path", "other/fix.bin"),
            "parent hash not in files": ("derivatives.0.parent_sha256", H6), "derivative output outside": ("derivatives.0.outputs.0.path", "files/fix_lod0.nrm"),
            "derivative traversal": ("derivatives.0.outputs.0.path", "files/derivatives/../x.nrm"), "no blender version": ("derivatives.0.blender", {}),
            "script hash zero": ("derivatives.0.script.sha256", "0" * 64), "empty settings": ("derivatives.0.settings", {}),
            "output hash placeholder": ("derivatives.0.outputs.0.sha256", "<sha>"), "negative tris": ("derivatives.0.outputs.0.tris", -1),
        }
        for name, (path, val) in cases.items():
            m = valid_model()
            put(m, path, val)
            self.assertTrue(manifest.validate(m, "fix-model"), "accepted: " + name)

    def test_model_needs_exactly_one_gltf(self):
        m = valid_model()
        m["files"][1]["role"] = "model"
        self.assertTrue(manifest.validate(m, "fix-model"))
        m = valid_model()
        del m["files"][0]
        self.assertTrue(manifest.validate(m, "fix-model"))

    def test_verify_checks_derivative_outputs(self):
        tmp = tempfile.mkdtemp()
        try:
            d = os.path.join(tmp, "fix-model")
            os.makedirs(os.path.join(d, "evidence"))
            m = valid_model()
            open(os.path.join(d, "evidence", "licence.html"), "wb").write(EVIDENCE)
            os.makedirs(os.path.join(d, "files", "textures"))
            os.makedirs(os.path.join(d, "files", "derivatives"))
            for f in m["files"]:
                open(os.path.join(d, *f["path"].split("/")), "wb").write(b"x")
                f["sha256"] = hashlib.sha256(b"x").hexdigest()
            m["derivatives"][0]["parent_sha256"] = m["files"][0]["sha256"]
            m["files"][1]["sha256"] = m["files"][2]["sha256"] = m["files"][0]["sha256"]
            json.dump(m, open(os.path.join(d, "manifest.json"), "w"))
            errs = manifest.check_folder(d, verify_files=True)
            self.assertTrue(any("fix_lod0.nrm is missing" in e for e in errs), errs)
            open(os.path.join(d, "files", "derivatives", "fix_lod0.nrm"), "wb").write(b"y")
            errs = manifest.check_folder(d, verify_files=True)
            self.assertTrue(any("fix_lod0.nrm sha256" in e for e in errs), errs)
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    def test_opacity_scattering_and_phenology_metadata(self):
        m = valid()
        m["atlas_kind"] = "cutout"
        m["phenology_tags"] = ["spring", "summer", "leaf", "oak"]
        m["files"].extend([
            {"path": "files/opacity_2k.png", "role": "opacity", "sha256": H4, "bytes": 900, "format": "png", "width": 2048, "height": 2048, "bit_depth": 8},
            {"path": "files/scattering_2k.png", "role": "scattering", "sha256": H5, "bytes": 950, "format": "png", "width": 2048, "height": 2048, "bit_depth": 8},
        ])
        m["material"]["maps"]["opacity"] = "files/opacity_2k.png"
        m["material"]["maps"]["scattering"] = "files/scattering_2k.png"
        m["material"]["colour_space"]["opacity"] = "linear"
        m["material"]["colour_space"]["scattering"] = "linear"
        self.assertEqual(manifest.validate(m, "fix-asset"), [])

        bad_cs = copy.deepcopy(m)
        bad_cs["material"]["colour_space"]["opacity"] = "srgb"
        self.assertTrue(manifest.validate(bad_cs, "fix-asset"))

        bad_sc = copy.deepcopy(m)
        bad_sc["material"]["colour_space"]["scattering"] = "srgb"
        self.assertTrue(manifest.validate(bad_sc, "fix-asset"))

        bad_ak = copy.deepcopy(m)
        bad_ak["atlas_kind"] = "sprite-sheet"
        self.assertTrue(manifest.validate(bad_ak, "fix-asset"))

        for bad_tags in ([], ["spring", "spring"], ["Bad Tag!"]):
            bt = copy.deepcopy(m)
            bt["phenology_tags"] = bad_tags
            self.assertTrue(manifest.validate(bt, "fix-asset"), str(bad_tags))


if __name__ == "__main__":
    unittest.main()
