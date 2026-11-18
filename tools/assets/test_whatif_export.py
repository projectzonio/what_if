"""Tests for whatif_export.py (RG-198). Run: python -X utf8 tools/assets/test_whatif_export.py"""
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
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import whatif_export as we  # noqa: E402
import test_manifest as tm  # noqa: E402


class WhatIfExportTests(unittest.TestCase):
    def test_convert_texture_cutout_with_opacity_and_scattering(self):
        m = tm.valid()
        m["asset_id"] = "ambientcg-leafset023"
        m["title"] = "LeafSet023 (ambientCG, photogrammetry)"
        m["atlas_kind"] = "cutout"
        m["declared"]["tileable"] = False
        m["phenology_tags"] = ["spring", "summer", "leaf"]
        m["files"].extend([
            {"path": "files/opacity_2k.png", "role": "opacity", "sha256": tm.H4, "bytes": 500, "format": "png", "width": 2048, "height": 2048, "bit_depth": 8,
             "url": "https://ambientcg.com/get?file=LeafSet023_2K-PNG.zip", "archive_member": "LeafSet023_2K-PNG_Opacity.png", "archive_sha256": tm.H1},
            {"path": "files/scattering_2k.png", "role": "scattering", "sha256": tm.H5, "bytes": 600, "format": "png", "width": 2048, "height": 2048, "bit_depth": 8,
             "url": "https://ambientcg.com/get?file=LeafSet023_2K-PNG.zip", "archive_member": "LeafSet023_2K-PNG_Scattering.png", "archive_sha256": tm.H1},
        ])
        m["material"]["maps"]["opacity"] = "files/opacity_2k.png"
        m["material"]["maps"]["scattering"] = "files/scattering_2k.png"
        m["material"]["colour_space"]["opacity"] = "linear"
        m["material"]["colour_space"]["scattering"] = "linear"

        rec = we.convert_manifest(m)
        self.assertEqual(rec["category"], "vegetation")
        self.assertEqual(rec["subcategory"], "foliage_atlas")
        self.assertEqual(rec["license"]["spdx_id"], "CC0-1.0")
        self.assertIn("opacity", rec["materials"]["maps"])
        self.assertIn("other", rec["materials"]["maps"])  # scattering mapped to schema enum 'other'
        self.assertFalse(rec["materials"]["tileable"])
        self.assertEqual(we.validate_whatif_record(rec), [])

    def test_convert_model_manifest_validates(self):
        m = tm.valid_model()
        m["asset_id"] = "polyhaven-flower_gazania"
        m["atlas_kind"] = "reference"
        m["phenology_tags"] = ["blossom", "flower", "spring"]
        rec = we.convert_manifest(m)
        self.assertEqual(rec["category"], "vegetation")
        self.assertEqual(rec["subcategory"], "botanical_reference")
        self.assertEqual(we.validate_whatif_record(rec), [])

    def test_validator_rejects_schema_violations(self):
        rec = we.convert_manifest(tm.valid())
        self.assertEqual(we.validate_whatif_record(rec), [])

        bad = copy.deepcopy(rec)
        bad["license"]["spdx_id"] = "CC-BY-4.0"
        self.assertTrue(we.validate_whatif_record(bad))

        extra = copy.deepcopy(rec)
        extra["unexpected_field"] = 123
        self.assertTrue(we.validate_whatif_record(extra))

        bad_status = copy.deepcopy(rec)
        bad_status["status"] = "candidate"
        self.assertTrue(we.validate_whatif_record(bad_status))

    def test_export_directory_writes_preview_index(self):
        tmp = tempfile.mkdtemp()
        try:
            tp = os.path.join(tmp, "thirdparty")
            ad = os.path.join(tp, "fix-asset")
            os.makedirs(os.path.join(ad, "evidence"))
            with open(os.path.join(ad, "evidence", "licence.html"), "wb") as fh:
                fh.write(tm.EVIDENCE)
            with open(os.path.join(ad, "manifest.json"), "w", encoding="utf-8") as fh:
                json.dump(tm.valid(), fh)
            out = os.path.join(tmp, "out", "whatif_preview_index.json")
            recs, errs = we.export_directory(tp, out)
            self.assertEqual(errs, {})
            self.assertEqual(len(recs), 1)
            self.assertTrue(os.path.isfile(out))
            with open(out, encoding="utf-8") as fh:
                idx = json.load(fh)
            self.assertEqual(idx["asset_count"], 1)
            self.assertEqual(idx["assets"][0]["asset_id"], "fix-asset")
        finally:
            shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    unittest.main()
