#!/usr/bin/env python
"""Unit and contract tests for RG-200 seasonal vegetation baker & manifests."""
import json
import os
import tempfile
import unittest

from PIL import Image, PngImagePlugin

import build_seasonal_vegetation as bsv
import nrmesh

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
THIRDPARTY = os.path.join(ROOT, "assets", "thirdparty")
EXPECTED_SPECIES = ("berry_shrub", "cherry_blossom", "meadow_grass", "oak_deciduous", "pine_conifer")


class TestSeasonalManifests(unittest.TestCase):
    def test_all_five_starter_species_present(self):
        self.assertEqual(tuple(bsv.list_manifests()), EXPECTED_SPECIES)

    def test_manifests_valid_and_sources_exist(self):
        for sp in EXPECTED_SPECIES:
            m = bsv.load_manifest(sp)
            self.assertEqual(m["species"], sp)
            self.assertIn(m["kind"], ("tree", "shrub", "grass"))
            self.assertEqual(m["pbr_seasons"], ["bare", "buds", "blossoms", "fruits", "autumn"])
            for key, asset_id in m["sources"].items():
                mp = os.path.join(THIRDPARTY, asset_id, "manifest.json")
                self.assertTrue(os.path.isfile(mp), f"{sp}.{key}: missing {mp}")


class TestNrmeshSeasonalHelpers(unittest.TestCase):
    def test_rgba8_pack_unpack_roundtrip(self):
        packed = bsv.nrmesh.pack_rgba8_channels([0.0, 0.5, 1.0], [0.2, 0.4, 0.8], [1.0, 0.5, 0.0], [0.0, 0.75, 1.0])
        self.assertEqual(len(packed), 12)
        self.assertEqual(packed[0:4], [0, 51, 255, 0])
        self.assertEqual(packed[8:12], [255, 204, 0, 255])
        r, g, b, a = nrmesh.unpack_rgba8_channels(packed)
        self.assertAlmostEqual(r[1], 128 / 255.0, places=4)
        self.assertAlmostEqual(a[1], 191 / 255.0, places=4)

    def test_validate_file_roundtrip(self):
        with tempfile.TemporaryDirectory() as td:
            p = os.path.join(td, "s.nrmesh")
            m = nrmesh.Mesh(
                positions=[0, 0, 0, 1, 0, 0, 0, 1, 0],
                normals=[0, 0, 1] * 3,
                uvs=[0, 0, 1, 0, 0, 1],
                colors=nrmesh.pack_rgba8_channels([0.1, 0.5, 0.9], [0.2, 0.2, 0.2], [0.8, 0.9, 1.0], [0.0, 0.5, 1.0]),
                indices=[0, 1, 2],
                submeshes=[(0, 3, nrmesh.SLOT_BARK)],
            )
            nrmesh.write(p, m)
            info = nrmesh.validate_file(p)
            self.assertEqual(info["vertices"], 3)
            self.assertEqual(info["tris"], 1)


class TestImagePreprocess(unittest.TestCase):
    def test_decode_gamma_normal(self):
        with tempfile.TemporaryDirectory() as td:
            p = os.path.join(td, "g.png")
            im = Image.new("RGB", (4, 4), (128, 128, 255))
            info = PngImagePlugin.PngInfo()
            info.add_text("gAMA", "0.45455")
            im.save(p, pnginfo=info)
            opened = Image.open(p)
            opened.info["gamma"] = 0.45455
            dec = bsv._decode_gamma_normal(opened)
            px = dec.getpixel((0, 0))
            # (128/255)**2.2 * 255 ~= 56
            self.assertLess(px[0], 70)
            self.assertEqual(px[2], 255)

    def test_crop_and_densify_sparse_foliage(self):
        im = Image.new("RGBA", (64, 64), (0, 0, 0, 0))
        for y in range(28, 34):
            for x in range(28, 34):
                im.putpixel((x, y), (40, 120, 30, 255))
        orig_cov = sum(im.getchannel("A").histogram()[17:]) / float(64 * 64)
        dense, _, _ = bsv._crop_and_densify_foliage(im)
        cov = sum(dense.getchannel("A").histogram()[17:]) / float(64 * 64)
        self.assertGreater(cov, orig_cov * 5.0)


class TestBuiltRuntimeArtifacts(unittest.TestCase):
    def test_runtime_outputs_if_present(self):
        rt = os.path.join(bsv.ART_ROOT, "runtime")
        if not os.path.isdir(rt):
            self.skipTest("runtime artifacts not built yet")
        for sp in EXPECTED_SPECIES:
            sp_dir = os.path.join(rt, sp)
            self.assertTrue(os.path.isfile(os.path.join(sp_dir, f"{sp}.json")), f"missing sidecar for {sp}")
            errs = bsv.verify_species(sp, sp_dir, sp_dir)
            self.assertEqual(errs, [], f"{sp} verify errors: {errs}")
            for season in ("bare", "buds", "blossoms", "fruits", "autumn"):
                pdir = os.path.join(bsv.ART_ROOT, "pbr_packs", sp, season)
                for mname in ("albedo.png", "normal.png", "roughness.png", "ao.png", "opacity.png", "scattering.png"):
                    self.assertTrue(os.path.isfile(os.path.join(pdir, mname)), f"missing {pdir}/{mname}")


if __name__ == "__main__":
    unittest.main()
