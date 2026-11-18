"""Unit and headless Blender 5.2 verification tests for procedural_veg_rig.py (RG-199)."""
import json
import os
import shutil
import subprocess
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
sys.path.insert(0, HERE)
import procedural_veg_rig as rig  # noqa: E402

BLENDER_EXE = os.environ.get(
    "BLENDER_EXE",
    r"D:\Program Files\Blender Foundation\Blender 5.2\blender.exe",
)
RIG_ASSET_DIR = os.path.join(REPO_ROOT, "assets", "original", "whatif-vegetation-rig")


class VegRigPresetTests(unittest.TestCase):
    def test_provenance_and_all_presets_valid(self):
        prov_path = os.path.join(RIG_ASSET_DIR, "PROVENANCE.json")
        self.assertTrue(os.path.isfile(prov_path), "missing PROVENANCE.json")
        with open(prov_path, "r", encoding="utf-8") as fh:
            prov = json.load(fh)
        self.assertEqual(prov["schema_version"], 1)
        self.assertEqual(prov["asset_id"], "whatif-vegetation-rig")
        self.assertEqual(prov["origin"], "original")
        self.assertEqual(prov["third_party_inputs"], [])
        self.assertEqual(prov["generator"], "tools/assets/blender/procedural_veg_rig.py")
        for sf in prov["source_files"]:
            self.assertTrue(os.path.isfile(os.path.join(RIG_ASSET_DIR, sf)), f"missing source_file {sf}")

        presets = rig.load_all_presets()
        self.assertEqual(set(presets.keys()), set(rig.PRESET_IDS))
        self.assertEqual(presets["meadow_grass"]["archetype"], "grass")
        self.assertGreater(presets["conifer_tree"]["organs"]["leaf"]["evergreen_retention"], 0.5)
        self.assertEqual(presets["deciduous_tree"]["organs"]["leaf"]["evergreen_retention"], 0.0)

    def test_validation_rejects_bad_presets(self):
        base = rig.load_preset("deciduous_tree")
        bad_schema = dict(base, schema="wrong")
        with self.assertRaises(ValueError):
            rig.validate_preset(bad_schema)

        bad_thresh = json.loads(json.dumps(base))
        bad_thresh["branching"]["order_thresholds"] = [0.5, 0.3, 0.8]
        with self.assertRaises(ValueError):
            rig.validate_preset(bad_thresh)

        bad_rgba = json.loads(json.dumps(base))
        bad_rgba["colors"]["leaf_summer"] = [1.5, 0.0, 0.0, 1.0]
        with self.assertRaises(ValueError):
            rig.validate_preset(bad_rgba)

    def test_phenology_reference_curves_cyclic_and_monotonic(self):
        # Blossoms peak around 2.35 and vanish at bare (0.5) and autumn (4.5)
        self.assertAlmostEqual(rig.phenology_curves(0.5)["blossom_weight"], 0.0)
        self.assertGreater(rig.phenology_curves(2.35)["blossom_weight"], 0.95)
        self.assertAlmostEqual(rig.phenology_curves(4.5)["blossom_weight"], 0.0)

        # Fruits peak around 3.6 and vanish at bare/buds/blossom/autumn
        self.assertAlmostEqual(rig.phenology_curves(0.5)["fruit_weight"], 0.0)
        self.assertAlmostEqual(rig.phenology_curves(2.35)["fruit_weight"], 0.0)
        self.assertGreater(rig.phenology_curves(3.6)["fruit_weight"], 0.95)
        self.assertAlmostEqual(rig.phenology_curves(4.5)["fruit_weight"], 0.0)

        # Buds swell at 1.5
        self.assertGreater(rig.phenology_curves(1.5)["bud_scale"], 0.75)

        # Deciduous leaf abscission is monotonically non-increasing across 4.1 -> 4.95
        for phase in (0.0, 0.5, 1.0):
            vals = [rig.phenology_curves(s, cluster_phase=phase)["leaf_scale"] for s in rig.AUTUMN_DECAY_SEASONS]
            self.assertEqual(vals, sorted(vals, reverse=True))
            self.assertAlmostEqual(vals[-1], 0.0)

        # Evergreen conifer cluster retains needles while seasonal cluster drops
        self.assertGreaterEqual(rig.phenology_curves(4.95, cluster_phase=0.2, evergreen_retention=0.68)["leaf_scale"], 0.8)
        self.assertAlmostEqual(rig.phenology_curves(4.95, cluster_phase=0.9, evergreen_retention=0.68)["leaf_scale"], 0.0)

        # Exact cyclic wrap: Season 0.0 == Season 5.0
        for phase in (0.0, 0.4, 0.9):
            self.assertEqual(
                rig.phenology_curves(0.0, cluster_phase=phase, evergreen_retention=0.68),
                rig.phenology_curves(5.0, cluster_phase=phase, evergreen_retention=0.68),
            )

    def test_pure_python_cli_without_bpy(self):
        r = subprocess.run(
            [sys.executable, "-X", "utf8", os.path.join(HERE, "procedural_veg_rig.py"), "--preset", "deciduous_tree"],
            capture_output=True,
            text=True,
            check=False,
        )
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("validated", r.stdout)


class VegRigBlenderTests(unittest.TestCase):
    def setUp(self):
        self.tmp_dir = os.path.join(REPO_ROOT, "artifacts", "tmp", "test_veg_rig")
        shutil.rmtree(self.tmp_dir, ignore_errors=True)
        os.makedirs(self.tmp_dir, exist_ok=True)

    def tearDown(self):
        shutil.rmtree(self.tmp_dir, ignore_errors=True)

    @unittest.skipUnless(os.path.isfile(BLENDER_EXE), f"Blender 5.2 not found at {BLENDER_EXE}")
    def test_blender_headless_verify_and_attribute_export(self):
        report_path = os.path.join(self.tmp_dir, "verify_report.json")
        attrs_dir = os.path.join(self.tmp_dir, "attrs")
        cmd = [
            BLENDER_EXE,
            "--factory-startup",
            "-b",
            "--python-exit-code",
            "1",
            "--python",
            os.path.join(HERE, "procedural_veg_rig.py"),
            "--",
            "--verify",
            "--verify-report",
            report_path,
            "--export-attrs",
            attrs_dir,
        ]
        r = subprocess.run(cmd, capture_output=True, text=True, check=False, timeout=240)
        self.assertEqual(r.returncode, 0, f"Blender failed:\nSTDOUT:\n{r.stdout}\nSTDERR:\n{r.stderr}")
        self.assertTrue(os.path.isfile(report_path))
        with open(report_path, "r", encoding="utf-8") as fh:
            rep = json.load(fh)
        self.assertTrue(rep["passed"], f"Verify failures: {rep.get('failures')}")
        for pid in rig.PRESET_IDS:
            p_rep = rep["presets"][pid]
            self.assertTrue(p_rep["growth_monotonic"], pid)
            self.assertTrue(p_rep["attrs_valid"], pid)
            self.assertTrue(p_rep["organ_phases"], pid)
            self.assertTrue(p_rep["autumn_decay"], pid)
            self.assertTrue(p_rep["cyclic_0_eq_5"], pid)
            npz_path = os.path.join(attrs_dir, f"{pid}_g1_00_s2_35_attrs.npz")
            sum_path = os.path.join(attrs_dir, f"{pid}_g1_00_s2_35_summary.json")
            self.assertTrue(os.path.isfile(npz_path), npz_path)
            self.assertTrue(os.path.isfile(sum_path), sum_path)


if __name__ == "__main__":
    unittest.main()
