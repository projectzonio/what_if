"""Unit and package verification tests for kart_model.py (Python stdlib only, no bpy required)."""
import json
import subprocess
import sys
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
CAR_ASSET_DIR = REPO / "tools" / "car-asset"
KART_DIR = REPO / "assets" / "original" / "whatif-kart"

sys.path.insert(0, str(HERE))
sys.path.insert(0, str(CAR_ASSET_DIR))

import kart_model as K  # noqa: E402
import vehicle_data as V  # noqa: E402


class KartModelPurePythonTests(unittest.TestCase):
    def test_importable_without_bpy_and_cli_no_args(self):
        K.validate_params()
        proc = subprocess.run(
            [sys.executable, "-X", "utf8", str(HERE / "kart_model.py")],
            capture_output=True,
            text=True,
            check=False,
        )
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertIn("parameters valid", proc.stdout)

    def test_dimensional_constraints_and_wheels(self):
        length = K.NOSE_Z_TIP - K.REAR_BUMPER_Z_BACK
        width = K.REAR_BUMPER_HALF_W * 2.0
        self.assertGreaterEqual(length, 1.7)
        self.assertLessEqual(length, 1.9)
        self.assertLessEqual(width, 1.4)
        self.assertGreaterEqual(K.WHEELBASE, 1.0)
        self.assertLessEqual(K.WHEELBASE, 1.1)
        self.assertGreaterEqual(K.WHEEL_RADIUS, 0.12)
        self.assertLessEqual(K.WHEEL_RADIUS, 0.15)

        sdk = K.wheel_centres_sdk()
        gltf = K.wheel_centres_gltf()
        self.assertEqual(set(sdk), {"FL", "FR", "RL", "RR"})
        for w in K.WHEEL_ORDER:
            self.assertEqual(gltf[w], (K.r6(-sdk[w][0]), K.r6(sdk[w][1]), K.r6(sdk[w][2])))

    def test_generated_metadata_matches_sdk_contract(self):
        dummy_stats = {
            f"body_LOD{i}": {"triangles": 1000 // (i + 1), "vertices": 500, "bounds_gltf_local": {"min": [0, 0, 0], "max": [1, 1, 1]}}
            for i in range(3)
        }
        vehicle = K.build_vehicle(dummy_stats)
        self.assertEqual(V.check_vehicle(vehicle), [])
        self.assertEqual(vehicle["spec"]["id"], "whatif-kart")
        self.assertAlmostEqual(vehicle["spec"]["massKg"], 160.0)
        self.assertEqual([w["steered"] for w in vehicle["spec"]["wheels"]], [True, True, False, False])
        self.assertEqual([w["driven"] for w in vehicle["spec"]["wheels"]], [False, False, True, True])
        self.assertEqual(vehicle["model"]["steeringWheelNode"], "steering_wheel")

        mod = K.build_mod()
        self.assertEqual(mod["id"], "whatif-kart")
        self.assertEqual(mod["license"]["origin"], "original")

        prov = K.build_provenance()
        self.assertEqual(prov["origin"], "original")
        self.assertEqual(prov["third_party_inputs"], [])
        self.assertEqual(prov["asset_id"], "whatif-kart")

    def test_required_materials_present(self):
        names = {m["name"] for m in K.MATERIALS}
        self.assertTrue({"body_paint", "trim_dark", "tire", "rim", "seat"}.issubset(names))
        paint = next(m for m in K.MATERIALS if m["name"] == "body_paint")
        self.assertAlmostEqual(paint["roughness"], 0.45, places=2)


class KartPackageTests(unittest.TestCase):
    @unittest.skipUnless((KART_DIR / "whatif-kart.glb").is_file(), "whatif-kart package not built")
    def test_committed_package_files_and_glb_normalizer_idempotent(self):
        for fn in ("whatif-kart.glb", "vehicle.json", "handling.default.json", "mod.json", "model-stats.json", "PROVENANCE.json"):
            self.assertTrue((KART_DIR / fn).is_file(), f"missing {fn}")

        glb = (KART_DIR / "whatif-kart.glb").read_bytes()
        self.assertEqual(K.normalize_glb_bytes(glb), glb, "committed GLB must already be canonically normalized")

        vehicle = json.loads((KART_DIR / "vehicle.json").read_text(encoding="utf-8"))
        self.assertEqual(V.check_vehicle(vehicle), [])

        handling = json.loads((KART_DIR / "handling.default.json").read_text(encoding="utf-8"))
        self.assertEqual(handling["brakes"]["maxTorqueNmFront"], 0.0)
        self.assertGreater(handling["brakes"]["maxTorqueNmRear"], 0.0)
        self.assertIn("not measured", handling["note"].lower())

        stats = json.loads((KART_DIR / "model-stats.json").read_text(encoding="utf-8"))["meshes"]
        self.assertLessEqual(stats["body_LOD0"]["triangles"], 20000)
        self.assertGreater(stats["body_LOD0"]["triangles"], stats["body_LOD1"]["triangles"])
        self.assertGreater(stats["body_LOD1"]["triangles"], stats["body_LOD2"]["triangles"])
        self.assertGreater(stats["body_LOD2"]["triangles"], 0)
        self.assertLessEqual(stats["COL_body"]["triangles"], 255)


if __name__ == "__main__":
    unittest.main()
