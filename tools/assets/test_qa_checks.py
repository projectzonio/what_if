"""Tests for RG-198 alpha-cutout, opacity/scattering, and MultiAngle QA checks (synthetic images only).
Run: python -X utf8 tools/assets/test_qa_checks.py"""
import json
import math
import os
import random
import shutil
import subprocess
import sys
import tempfile
import unittest
import warnings

from PIL import Image

warnings.simplefilter("ignore", ResourceWarning)
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import qa_checks as q  # noqa: E402
import fetch_texture as ft  # noqa: E402

N = 256


def _height_field(size=N):
    return [
        0.5 + 0.2 * math.sin(2 * math.pi * 3 * c / size) * math.cos(2 * math.pi * 2 * r / size)
        + 0.12 * math.sin(2 * math.pi * 5 * (r + c) / size)
        for r in range(size) for c in range(size)
    ]


def _normals_from_height(h, size=N, convention="opengl_y_up", strength=6.0, mask_vals=None):
    px = bytearray()
    for r in range(size):
        for c in range(size):
            i = r * size + c
            if mask_vals is not None and mask_vals[i] < 128:
                # Black background outside cutout leaves: must NOT fail 4.3a when masked!
                px += b"\x00\x00\x00"
                continue
            dx = h[r * size + (c + 1) % size] - h[r * size + (c - 1) % size]
            dr = h[((r + 1) % size) * size + c] - h[((r - 1) % size) * size + c]
            nx, ny, nz = -dx * strength, dr * strength, 1.0
            if convention == "directx_y_down":
                ny = -ny
            ln = math.sqrt(nx * nx + ny * ny + nz * nz)
            px += bytes(int(round((v / ln * 0.5 + 0.5) * 255)) for v in (nx, ny, nz))
    return Image.frombytes("RGB", (size, size), bytes(px))


def _leaf_mask(size=N, radius_frac=0.32, soft_edge=True):
    """Centered circular/elliptical leaf silhouette with optional grey anti-aliased edge."""
    vals = bytearray()
    cx, cy = size / 2.0, size / 2.0
    rx, ry = size * radius_frac, size * (radius_frac * 0.85)
    for r in range(size):
        for c in range(size):
            d = math.sqrt(((c - cx) / rx) ** 2 + ((r - cy) / ry) ** 2)
            if d <= 0.85:
                v = 255
            elif soft_edge and d <= 1.08:
                t = max(0.0, min(1.0, (1.08 - d) / 0.23))
                v = int(round(t * 255))
            else:
                v = 0
            vals.append(v)
    return Image.frombytes("L", (size, size), bytes(vals)), vals


class CutoutAndScatteringQaTests(unittest.TestCase):
    def test_cutout_silhouette_coverage_and_translucent_edges(self):
        op, _ = _leaf_mask(radius_frac=0.35, soft_edge=True)
        res = q.check_cutout_silhouette(op)
        self.assertEqual(res["status"], "pass", res)
        self.assertGreater(res["value"]["coverage"], 0.20)
        self.assertLess(res["value"]["coverage"], 0.50)
        self.assertGreater(res["value"]["translucent_edge_share"], 0.01)
        self.assertIn("grey/translucent", res["note"])

        # Empty (< 1%) and solid (> 98%) cutouts fail; sparse (~2%) flags
        empty, _ = _leaf_mask(radius_frac=0.05, soft_edge=False)
        self.assertEqual(q.check_cutout_silhouette(empty)["status"], "fail")
        sparse, _ = _leaf_mask(radius_frac=0.10, soft_edge=False)
        self.assertEqual(q.check_cutout_silhouette(sparse)["status"], "flag")
        solid = Image.new("L", (N, N), 255)
        self.assertEqual(q.check_cutout_silhouette(solid)["status"], "fail")

    def test_solid_rgba_albedo_is_not_treated_as_cutout(self):
        solid_rgba = Image.new("RGBA", (64, 64), (100, 110, 90, 255))
        self.assertFalse(q.has_cutout_alpha(solid_rgba))
        self.assertIsNone(q.cutout_mask_image(None, solid_rgba))

        cutout_rgba = solid_rgba.copy()
        cutout_rgba.putpixel((0, 0), (0, 0, 0, 0))
        self.assertTrue(q.has_cutout_alpha(cutout_rgba))
        self.assertIsNotNone(q.cutout_mask_image(None, cutout_rgba))

    def test_cutout_end_to_end_masks_black_bg_and_checks_scattering(self):
        d = tempfile.mkdtemp()
        try:
            op, mvals = _leaf_mask(radius_frac=0.38, soft_edge=True)
            h = _height_field()
            nrm = _normals_from_height(h, convention="opengl_y_up", mask_vals=mvals)
            hgt = Image.frombytes("L", (N, N), bytes(int(v * 255) for v in h))
            rnd = random.Random(11)
            alb_px = bytearray()
            rgh_px = bytearray()
            sca_px = bytearray()
            for i in range(N * N):
                if mvals[i] >= 128:
                    g = rnd.randint(90, 150)
                    alb_px += bytes((int(g * 0.68), g, int(g * 0.58)))
                    rgh_px.append(rnd.randint(145, 210))
                    sca_px += bytes((int(g * 0.4), int(g * 0.8), int(g * 0.2)))
                else:
                    alb_px += b"\x00\x00\x00"  # black background outside leaves
                    rgh_px.append(0)
                    sca_px += b"\x00\x00\x00"
            alb = Image.frombytes("RGB", (N, N), bytes(alb_px))
            rgh = Image.frombytes("L", (N, N), bytes(rgh_px))
            sca = Image.frombytes("RGB", (N, N), bytes(sca_px))

            paths = {}
            for name, im in (("albedo", alb), ("normal", nrm), ("roughness", rgh), ("height", hgt), ("opacity", op), ("scattering", sca)):
                p = os.path.join(d, name + ".png")
                im.save(p)
                paths[name] = p

            checks = q.run_checks(paths, declared_convention="opengl_y_up", atlas_kind="cutout")
            by_id = {c["id"]: c for c in checks}
            self.assertEqual(by_id["4.1_albedo_range"]["status"], "pass", by_id["4.1_albedo_range"])
            self.assertEqual(by_id["4.3a_normal_unit"]["status"], "pass", by_id["4.3a_normal_unit"])
            self.assertEqual(by_id["4.3b_normal_convention"]["status"], "pass", by_id["4.3b_normal_convention"])
            self.assertEqual(by_id["4.4_roughness"]["status"], "pass", by_id["4.4_roughness"])
            self.assertEqual(by_id["4.5_tiling_seam"]["status"], "n/a", by_id["4.5_tiling_seam"])
            self.assertEqual(by_id["4.6_dimensions_format"]["status"], "pass", by_id["4.6_dimensions_format"])
            self.assertEqual(by_id["4.9_cutout_silhouette"]["status"], "pass", by_id["4.9_cutout_silhouette"])
            self.assertEqual(by_id["4.10_scattering"]["status"], "pass", by_id["4.10_scattering"])

            # Black scattering map gets flagged
            black_sca = Image.new("RGB", (N, N), (0, 0, 0))
            self.assertEqual(q.check_scattering(black_sca)["status"], "flag")

            # CLI texture-qa.py end-to-end exit 0
            out = os.path.join(d, "qa.json")
            cmd = [
                sys.executable, "-X", "utf8", os.path.join(HERE, "texture-qa.py"), d,
                "--map", "albedo=" + paths["albedo"], "--map", "normal=" + paths["normal"],
                "--map", "roughness=" + paths["roughness"], "--map", "height=" + paths["height"],
                "--map", "opacity=" + paths["opacity"], "--map", "scattering=" + paths["scattering"],
                "--convention", "opengl_y_up", "--out", out,
            ]
            r = subprocess.run(cmd, capture_output=True, text=True)
            self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
            with open(out, encoding="utf-8") as fh:
                doc = json.load(fh)
            self.assertIn("opacity", doc["maps"])
            self.assertIn("scattering", doc["maps"])
        finally:
            shutil.rmtree(d, ignore_errors=True)

    def test_fetch_forbids_excluded_sources_and_procedural_methods(self):
        for bad in ("TextureCan", "Quaternius_Pack", "PolyPizza", "Sketchfab"):
            with self.assertRaises(ft.FetchError):
                ft._ensure_not_forbidden(bad)
        self.assertNotIn("PBRProcedural", ft.ALLOWED_ACG_METHODS)


if __name__ == "__main__":
    unittest.main()
