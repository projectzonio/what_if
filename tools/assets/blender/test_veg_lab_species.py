"""Unit and artifact verification tests for veg_lab_species.py (RG-231)."""
import json
import os
import subprocess
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
TOOLS_ASSETS = os.path.abspath(os.path.join(HERE, ".."))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
sys.path.insert(0, HERE)
sys.path.insert(0, TOOLS_ASSETS)

import nrmesh  # noqa: E402
import veg_lab_species as vls  # noqa: E402

LAB_ASSET_DIR = os.path.join(REPO_ROOT, "assets", "original", "whatif-veg-lab")
SPECIES_DIR = vls.SPECIES_OUT_DIR
VERIFY_DIR = vls.VERIFY_OUT_DIR
PREVIEWS_DIR = vls.PREVIEWS_DIR


class VegLabPresetTests(unittest.TestCase):
    def test_provenance_valid_and_complete(self):
        prov_path = os.path.join(LAB_ASSET_DIR, "PROVENANCE.json")
        self.assertTrue(os.path.isfile(prov_path), "missing PROVENANCE.json")
        with open(prov_path, "r", encoding="utf-8") as fh:
            prov = json.load(fh)
        self.assertEqual(prov["schema_version"], 1)
        self.assertEqual(prov["asset_id"], "whatif-veg-lab")
        self.assertEqual(prov["origin"], "original")
        self.assertEqual(prov["third_party_inputs"], [])
        self.assertEqual(prov["generator"], "tools/assets/blender/veg_lab_species.py")
        for sf in prov["source_files"]:
            self.assertTrue(os.path.isfile(os.path.join(LAB_ASSET_DIR, sf)), f"missing source_file {sf}")
        sp_map = prov.get("species") or {}
        self.assertEqual(set(sp_map.keys()), set(vls.SPECIES_ORDER))
        for sid, entry in sp_map.items():
            self.assertEqual(entry.get("origin"), "original", sid)
            self.assertTrue(entry.get("generator_version"), sid)
            self.assertIsInstance(entry.get("texture_inputs"), list, sid)
            self.assertGreater(len(entry["texture_inputs"]), 0, sid)

    def test_all_presets_valid_and_deterministic_reject_bad(self):
        presets = vls.load_all_presets()
        self.assertEqual(set(presets.keys()), set(vls.SPECIES_ORDER))
        self.assertEqual(presets["oak_broadleaf"]["kind"], "tree")
        self.assertEqual(presets["hazel"]["kind"], "shrub")
        self.assertEqual(presets["meadow_flowers"]["kind"], "grass")

        # Validation rejects bad presets
        bad_schema = dict(presets["oak_broadleaf"], schema="wrong")
        with self.assertRaises(ValueError):
            vls.validate_preset(bad_schema)

        bad_h = json.loads(json.dumps(presets["birch"]))
        bad_h["dimensions"]["height_m"] = 99.0
        with self.assertRaises(ValueError):
            vls.validate_preset(bad_h)

        bad_c = json.loads(json.dumps(presets["pine"]))
        bad_c["budgets"]["C"]["fringe_cards_lod0"] = 150
        with self.assertRaises(ValueError):
            vls.validate_preset(bad_c)

        bad_g = json.loads(json.dumps(presets["grass_tall"]))
        bad_g["budgets"]["G"]["tuft_max_tris"] = 80
        with self.assertRaises(ValueError):
            vls.validate_preset(bad_g)

    def test_pure_python_cli_without_bpy(self):
        r = subprocess.run(
            [sys.executable, "-X", "utf8", os.path.join(HERE, "veg_lab_species.py"), "--all"],
            capture_output=True,
            text=True,
            check=False,
        )
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("validated 9 presets", r.stdout)


class VegLabArtifactsTests(unittest.TestCase):
    @unittest.skipUnless(os.path.isfile(os.path.join(SPECIES_DIR, "index.json")), "artifacts/veg-lab/species/index.json not built")
    def test_index_sidecars_nrm_and_variant_constraints(self):
        idx_path = os.path.join(SPECIES_DIR, "index.json")
        with open(idx_path, "r", encoding="utf-8") as fh:
            index = json.load(fh)
        self.assertEqual(len(index), 22, "expected 4*3 + 2*2 + 3*2 = 22 entries")

        seen = set()
        for entry in index:
            self.assertEqual(set(entry.keys()), {"id", "kind", "variant", "dir"})
            sid, kind, var, rel = entry["id"], entry["kind"], entry["variant"], entry["dir"]
            self.assertIn(kind, ("tree", "shrub", "grass"))
            seen.add((sid, var))
            vdir = os.path.join(SPECIES_DIR, rel)
            self.assertTrue(os.path.isdir(vdir), f"missing dir {vdir}")
            sc_path = os.path.join(vdir, f"{rel}.json")
            self.assertTrue(os.path.isfile(sc_path), f"missing sidecar {sc_path}")
            with open(sc_path, "r", encoding="utf-8") as fh:
                sc = json.load(fh)

            self.assertEqual(sc["schema"], "nightracer.mesh.v1.species")
            self.assertEqual(sc["species"], rel)
            self.assertEqual(sc["kind"], kind)
            self.assertGreater(sc["height_m"], 0.0)
            self.assertGreater(sc["radius_m"], 0.0)
            self.assertIn("switch_distances_suggested", sc)
            self.assertEqual(len(sc["lods"]), 2, rel)

            # Verify every referenced file + SHA-256 + nrmesh.read()
            files = sc["files"]
            for fn, fmeta in files.items():
                fp = os.path.join(vdir, fn)
                self.assertTrue(os.path.isfile(fp), f"missing file {fp}")
                self.assertEqual(os.path.getsize(fp), fmeta["bytes"], fn)
                self.assertEqual(vls.sha256_file(fp), fmeta["sha256"], fn)
                if fn.endswith(".nrm"):
                    m = nrmesh.read(fp)
                    self.assertEqual(m.tri_count, fmeta["tris"], fn)
                    self.assertGreater(m.tri_count, 0, fn)

            # Check LOD0 / LOD1 ratio (~20-30%)
            t0 = sc["lods"][0]["tris"]
            t1 = sc["lods"][1]["tris"]
            ratio = t1 / float(t0)
            self.assertTrue(0.18 <= ratio <= 0.32, f"{rel}: lod1 ratio {ratio:.3f} outside [0.18, 0.32]")

            st = sc["stats"]
            if kind == "tree":
                self.assertIn("impostor", sc)
                self.assertEqual(sc["impostor"]["views"], 8)
                if var == "A":
                    self.assertGreaterEqual(st["card_count_lod0"], 1500, rel)
                elif var == "B":
                    self.assertTrue(150 <= st["card_count_lod0"] <= 300, f"{rel}: {st['card_count_lod0']}")
                elif var == "C":
                    self.assertLessEqual(st["card_count_lod0"], 100, rel)
                    self.assertGreater(st["core_tris_lod0"], 0, rel)
            elif kind == "shrub":
                self.assertIn("impostor", sc)
                self.assertEqual(sc["impostor"]["views"], 8)
            else:
                self.assertEqual(len(sc["tufts"]), 5, rel)
                for tf in sc["tufts"]:
                    tp = os.path.join(vdir, tf["file"])
                    tm = nrmesh.read(tp)
                    if var == "G":
                        self.assertLessEqual(tm.tri_count, 60, f"{rel} {tf['file']}: {tm.tri_count} > 60")
                if var == "G":
                    self.assertEqual(st["foliage_alpha_coverage"], 1.0, rel)

        self.assertEqual(len(seen), 22)
        for sid in vls.SPECIES_ORDER:
            self.assertTrue(os.path.isfile(os.path.join(PREVIEWS_DIR, f"{sid}.png")), f"missing preview {sid}.png")

    @unittest.skipUnless(os.path.isdir(VERIFY_DIR), "artifacts/veg-lab/verify not built")
    def test_verify_dir_matches_species_sha256(self):
        h1 = vls._hash_tree(SPECIES_DIR)
        h2 = vls._hash_tree(VERIFY_DIR)
        self.assertEqual(set(h1.keys()), set(h2.keys()))
        diffs = [k for k in h1 if h1[k] != h2[k]]
        self.assertEqual(diffs, [], f"SHA-256 diffs between builds: {diffs[:5]}")


if __name__ == "__main__":
    unittest.main()
