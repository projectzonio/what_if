#!/usr/bin/env python
"""Seasonal vegetation Cycles CPU baker CLI (RG-200).

Bridges the continuous Blender 5.2 Geometry Nodes rig (RG-199) and verified Class A
CC0 botanical inputs (RG-198) into:
  1. Runtime assets in artifacts/rg200/runtime/<species>/:
     - Synced 4x4 foliage atlases: _foliage_albedo.png, _foliage_normal.png, _foliage_pheno.png
     - Synced 8-view impostors (1024x512): _impostor_albedo.png, _impostor_pheno.png, _impostor.nrmesh
     - Multi-stage NRM1 meshes: _g0.._g3.nrmesh (+ _g3_lod1.nrmesh for trees), _bark.png
  2. Standalone 2K 5-season PBR packs in artifacts/rg200/pbr_packs/<species>/<season>/
  3. 4x5 multi-stage x 5-season preview contact sheets in artifacts/rg200/previews/

CLI:
  python -X utf8 tools/assets/build_seasonal_vegetation.py --all
  python -X utf8 tools/assets/build_seasonal_vegetation.py --species oak_deciduous
  python -X utf8 tools/assets/build_seasonal_vegetation.py --all --verify
"""
import argparse
import json
import os
import shutil
import subprocess
import sys
import time

from PIL import Image, ImageChops, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "blender"))

import build_vegetation as bv_cli  # noqa: E402
import nrmesh  # noqa: E402
import procedural_veg_rig as rig  # noqa: E402

BLENDER = bv_cli.BLENDER
BLENDER_DATA = bv_cli.BLENDER_DATA
BAKE_SCRIPT = os.path.join(HERE, "blender", "bake_seasonal_veg.py")
MANIFEST_DIR = os.path.join(ROOT, "assets", "original", "whatif-vegetation-rig", "seasonal_manifests")
THIRDPARTY_DIR = os.environ.get("NR_THIRDPARTY_ROOT", os.path.join(ROOT, "assets", "thirdparty"))
ART_ROOT = os.path.join(ROOT, "artifacts", "rg200")

SEASON_VALUES = {
    "bare": 0.30,
    "buds": 1.50,
    "blossoms": 2.35,
    "fruits": 3.60,
    "autumn": 4.45,
}
PBR_PACK_SIZE = 2048


def log(*a):
    print("[seasonal]", *a, flush=True)


def sha256_file(path):
    return bv_cli.sha256_file(path)


def list_manifests():
    if not os.path.isdir(MANIFEST_DIR):
        return []
    return sorted(f[:-5] for f in os.listdir(MANIFEST_DIR) if f.endswith(".json"))


def load_manifest(species):
    path = os.path.join(MANIFEST_DIR, f"{species}.json")
    with open(path, "r", encoding="utf-8") as fh:
        data = json.load(fh)
    if data.get("schema") != "nightracer.seasonal-veg-manifest.v1":
        raise ValueError(f"{species}: unsupported manifest schema {data.get('schema')!r}")
    return data


def _find_first(folder, candidates):
    for name in candidates:
        p = os.path.join(folder, name)
        if os.path.isfile(p):
            return p
    return None


def _decode_gamma_normal(im):
    """Decode gamma-encoded OpenGL normal maps (e.g. polyhaven winter_leaves / withered_grass)."""
    rgb = im.convert("RGB")
    gamma = im.info.get("gamma")
    if gamma is not None and 0.1 < float(gamma) < 0.9:
        inv_g = 1.0 / float(gamma)
        lut = [min(255, max(0, int(round(((i / 255.0) ** inv_g) * 255.0)))) for i in range(256)]
        rgb = rgb.point(lut * 3)
    return rgb


def _crop_and_densify_foliage(rgba_im, norm_im=None, scat_im=None):
    """For sparse Foliage007 (2.13% coverage), crop to non-empty bbox and tile 2x2 for card density."""
    alpha = rgba_im.getchannel("A")
    hist = alpha.histogram()
    cov = sum(hist[17:]) / float(alpha.width * alpha.height)
    bbox = alpha.point(lambda v: 255 if v > 16 else 0).getbbox()
    if bbox is None or cov > 0.12:
        return rgba_im, norm_im, scat_im
    x0 = max(0, bbox[0] - 8)
    y0 = max(0, bbox[1] - 8)
    x1 = min(rgba_im.width, bbox[2] + 8)
    y1 = min(rgba_im.height, bbox[3] + 8)
    w, h = rgba_im.size

    def _tile2x2(im):
        if im is None:
            return None
        crop = im.crop((x0, y0, x1, y1)).resize((w // 2, h // 2), Image.LANCZOS)
        fill = (0, 0, 0, 0) if im.mode == "RGBA" else ((128, 128, 255) if im.mode == "RGB" else 0)
        canvas = Image.new(im.mode, (w, h), fill)
        for ry in (0, h // 2):
            for rx in (0, w // 2):
                canvas.paste(crop, (rx, ry))
        return canvas

    return _tile2x2(rgba_im), _tile2x2(norm_im), _tile2x2(scat_im)


def prepare_sources(manifest, work_dir, out_dir):
    """Prepare RG-198 CC0 textures (RGBA bleed, gamma-decoded normals, dense grass) for Blender."""
    sp = manifest["species"]
    os.makedirs(work_dir, exist_ok=True)
    os.makedirs(out_dir, exist_ok=True)
    prep = {}
    used_sources = {}

    for key, asset_id in manifest["sources"].items():
        files_dir = os.path.join(THIRDPARTY_DIR, asset_id, "files")
        if not os.path.isdir(files_dir):
            raise FileNotFoundError(f"Missing RG-198 asset files for {sp}.{key}: {files_dir}")

        albedo_p = _find_first(files_dir, ["albedo_2k.png", "albedo_1k.png"])
        if not albedo_p:
            tex_dir = os.path.join(files_dir, "textures")
            if os.path.isdir(tex_dir):
                imgs = sorted(os.listdir(tex_dir))
                albedo_p = next((os.path.join(tex_dir, f) for f in imgs if "_diff_" in f), None)
        if not albedo_p:
            continue

        norm_p = _find_first(files_dir, ["normal_2k.png", "normal_1k.png"])
        op_p = _find_first(files_dir, ["opacity_2k.png", "opacity_1k.png"])
        if not op_p and os.path.isdir(os.path.join(files_dir, "textures")):
            tex_dir = os.path.join(files_dir, "textures")
            imgs = sorted(os.listdir(tex_dir))
            op_p = next((os.path.join(tex_dir, f) for f in imgs if ("_alpha_" in f or "_opacity_" in f)), None)
        scat_p = _find_first(files_dir, ["scattering_2k.png", "scattering_1k.png"])
        rough_p = _find_first(files_dir, ["roughness_2k.png", "roughness_1k.png"])
        ao_p = _find_first(files_dir, ["ao_2k.png", "ao_1k.png"])

        im_a = Image.open(albedo_p).convert("RGB")
        if max(im_a.size) > 1024:
            im_a = im_a.resize((1024, 1024 * im_a.height // im_a.width), Image.LANCZOS)
        if op_p:
            im_op = Image.open(op_p).convert("L").resize(im_a.size, Image.LANCZOS)
        else:
            im_op = Image.new("L", im_a.size, 255)
        rgba = im_a.copy()
        rgba.putalpha(im_op)

        im_n = None
        if norm_p:
            raw_n = Image.open(norm_p)
            im_n = _decode_gamma_normal(raw_n).resize(im_a.size, Image.LANCZOS)

        im_s = None
        if scat_p:
            im_s = Image.open(scat_p).convert("L").resize(im_a.size, Image.LANCZOS)

        if asset_id == "ambientcg-foliage007":
            rgba, im_n, im_s = _crop_and_densify_foliage(rgba, im_n, im_s)

        rgba = bv_cli.bleed(rgba, iters=4)
        out_rgba = os.path.join(work_dir, f"src_{key}_rgba.png")
        rgba.save(out_rgba, optimize=False)

        entry = {"albedo": out_rgba}
        if im_n is not None:
            out_n = os.path.join(work_dir, f"src_{key}_norm.png")
            im_n.save(out_n, optimize=False)
            entry["normal"] = out_n
        if im_s is not None:
            out_s = os.path.join(work_dir, f"src_{key}_scat.png")
            im_s.save(out_s, optimize=False)
            entry["scattering"] = out_s
        if rough_p:
            entry["roughness"] = rough_p
        if ao_p:
            entry["ao"] = ao_p
        prep[key] = entry
        used_sources[key] = asset_id

    bark_src = prep["bark"]["albedo"]
    bark_512 = Image.open(bark_src).convert("RGB").resize((512, 512), Image.LANCZOS)
    bark_512.save(os.path.join(out_dir, f"{sp}_bark.png"), optimize=False)
    return prep, used_sources


def run_blender_stage(cfg, label, work_dir):
    os.makedirs(work_dir, exist_ok=True)
    cp = os.path.join(work_dir, f"cfg_{label}.json")
    with open(cp, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(cfg, fh, indent=1)
    env = dict(os.environ)
    env["BLENDER_USER_RESOURCES"] = BLENDER_DATA
    env["TMP"] = env["TEMP"] = os.path.join(ROOT, "artifacts", "tmp")
    os.makedirs(env["TMP"], exist_ok=True)
    logp = os.path.join(work_dir, f"blender_{label}.log")
    t0 = time.time()
    with open(logp, "wb") as lf:
        rc = subprocess.call(
            [BLENDER, "--background", "--factory-startup", "--python-exit-code", "1", "--threads", "2", "--python", BAKE_SCRIPT, "--", cp],
            stdout=lf, stderr=subprocess.STDOUT, env=env,
        )
    log(f"blender {label} rc={rc} ({time.time() - t0:.1f}s)")
    if rc != 0:
        raise SystemExit(f"Blender stage {label} failed; see {logp}")


def _compose_grid(tile_paths, cols, rows, out_path, w, h, bleed_rgb=False, fill_rgb=None, soft_sdf_alpha=False):
    canvas = Image.new("RGBA", (w, h), (0, 0, 0, 0) if fill_rgb is None else (*fill_rgb, 0))
    tw, th = w // cols, h // rows
    for k, p in enumerate(tile_paths):
        r, c = divmod(k, cols)
        t = Image.open(p).convert("RGBA")
        if t.size != (tw, th):
            t = t.resize((tw, th), Image.LANCZOS)
        canvas.paste(t, (c * tw, r * th))
    if bleed_rgb:
        canvas = bv_cli.bleed(canvas, iters=4)
    elif fill_rgb is not None:
        a = canvas.getchannel("A")
        solid = a.point(lambda v: 255 if v >= 8 else 0)
        bg = Image.new("RGB", (w, h), fill_rgb)
        rgb = Image.composite(canvas.convert("RGB"), bg, solid)
        rgb.putalpha(a)
        canvas = rgb
    if soft_sdf_alpha:
        a = canvas.getchannel("A")
        soft = a.filter(ImageFilter.GaussianBlur(radius=1.5))
        canvas.putalpha(Image.blend(a, soft, 0.35))
    canvas.save(out_path, optimize=False)
    return canvas.size


def _eval_season_rgba_and_masks(alb_im, ph_im, tint, species, season_name):
    """Evaluate seasonal visibility & autumn tinting on any RGBA+pheno image pair using Pillow LUTs."""
    s_val = SEASON_VALUES[season_name]
    ev_ret = 0.85 if species == "pine_conifer" else 0.0
    c_mid = rig.phenology_curves(s_val, 0.5, evergreen_retention=ev_ret)

    organ_r, phase_g, ao_b, ph_a = ph_im.split()
    cov_a = ImageChops.darker(alb_im.getchannel("A"), ph_a)

    # Organ masks (0 or 255)
    m_wood = organ_r.point(lambda v: 255 if v < 64 else 0)
    m_leaf = organ_r.point(lambda v: 255 if 64 <= v < 128 else 0)
    m_bud = organ_r.point(lambda v: 255 if 128 <= v < 156 else 0)
    m_blossom = organ_r.point(lambda v: 255 if 156 <= v < 191 else 0)
    m_fruit = organ_r.point(lambda v: 255 if v >= 191 else 0)

    # Per-phase leaf visibility LUT
    leaf_vis_lut = []
    for p8 in range(256):
        c = rig.phenology_curves(s_val, p8 / 255.0, evergreen_retention=ev_ret)
        leaf_vis_lut.append(min(255, int(round(min(1.0, c["leaf_scale"] * 1.35) * 255.0))))
    leaf_vis = phase_g.point(leaf_vis_lut)

    vis = Image.new("L", alb_im.size, 0)
    vis = Image.composite(Image.new("L", alb_im.size, 255), vis, m_wood)
    vis = Image.composite(leaf_vis, vis, m_leaf)
    vis = Image.composite(Image.new("L", alb_im.size, min(255, int(round(c_mid["bud_scale"] * 1.35 * 255)))), vis, m_bud)
    vis = Image.composite(Image.new("L", alb_im.size, min(255, int(round(c_mid["blossom_weight"] * 1.35 * 255)))), vis, m_blossom)
    vis = Image.composite(Image.new("L", alb_im.size, min(255, int(round(c_mid["fruit_weight"] * 1.35 * 255)))), vis, m_fruit)

    opacity = ImageChops.multiply(cov_a, vis)
    rgb = alb_im.convert("RGB")
    if season_name == "autumn":
        stops = tint["autumn_stops"]
        lut_r, lut_g, lut_b, shift_lut = [], [], [], []
        for p8 in range(256):
            ph = p8 / 255.0
            if ev_ret > 0.0 and ph < ev_ret:
                lut_r.append(0)
                lut_g.append(0)
                lut_b.append(0)
                shift_lut.append(0)
            else:
                s_local = (s_val - 4.0) * 1.45 - ph * 0.40
                t = max(0.0, min(1.0, s_local / 0.90))
                fidx = t * (len(stops) - 1)
                i0 = min(len(stops) - 2, int(fidx))
                fr = fidx - i0
                c0, c1 = stops[i0], stops[i0 + 1]
                lut_r.append(min(255, int(round((c0[0] * (1.0 - fr) + c1[0] * fr) * 255.0))))
                lut_g.append(min(255, int(round((c0[1] * (1.0 - fr) + c1[1] * fr) * 255.0))))
                lut_b.append(min(255, int(round((c0[2] * (1.0 - fr) + c1[2] * fr) * 255.0))))
                shift_lut.append(255)
        aut_rgb = Image.merge("RGB", (phase_g.point(lut_r), phase_g.point(lut_g), phase_g.point(lut_b)))
        blended_leaf = Image.blend(rgb, aut_rgb, 0.65)
        m_leaf_shift = ImageChops.darker(m_leaf, phase_g.point(shift_lut))
        rgb = Image.composite(blended_leaf, rgb, m_leaf_shift)

    rgba_out = rgb.copy()
    rgba_out.putalpha(opacity)
    return rgba_out, opacity, ao_b, m_wood, m_fruit


def generate_pbr_packs(manifest, out_dir, pbr_root):
    """Generate 2K 5-season PBR texture packs (bare, buds, blossoms, fruits, autumn) for what_if/asset-library."""
    sp = manifest["species"]
    sz = (PBR_PACK_SIZE, PBR_PACK_SIZE)
    albedo_im = Image.open(os.path.join(out_dir, f"{sp}_foliage_albedo.png")).convert("RGBA").resize(sz, Image.LANCZOS)
    norm_im = Image.open(os.path.join(out_dir, f"{sp}_foliage_normal.png")).convert("RGB").resize(sz, Image.LANCZOS)
    pheno_im = Image.open(os.path.join(out_dir, f"{sp}_foliage_pheno.png")).convert("RGBA").resize(sz, Image.LANCZOS)

    for season_name in manifest["pbr_seasons"]:
        s_dir = os.path.join(pbr_root, sp, season_name)
        os.makedirs(s_dir, exist_ok=True)
        rgba_out, opacity, ao_b, m_wood, m_fruit = _eval_season_rgba_and_masks(albedo_im, pheno_im, manifest["tint"], sp, season_name)

        rgba_out.save(os.path.join(s_dir, "albedo.png"), optimize=False)
        norm_im.save(os.path.join(s_dir, "normal.png"), optimize=False)

        rough = Image.new("L", sz, 122)
        rough = Image.composite(Image.new("L", sz, 217), rough, m_wood)
        rough = Image.composite(Image.new("L", sz, 82), rough, m_fruit)
        rough.save(os.path.join(s_dir, "roughness.png"), optimize=False)

        ao_b.save(os.path.join(s_dir, "ao.png"), optimize=False)
        opacity.save(os.path.join(s_dir, "opacity.png"), optimize=False)

        non_wood = ImageChops.invert(m_wood)
        solid_mask = opacity.point(lambda v: 255 if v > 12 else 0)
        scat = ImageChops.multiply(ao_b.point(lambda v: int(v * 0.85)), ImageChops.darker(non_wood, solid_mask))
        scat.save(os.path.join(s_dir, "scattering.png"), optimize=False)


def _render_mesh_season_thumb(mesh_path, alb_px, ph_px, atlas_size, bark_rgb, tint, species, season_name, size=(220, 220)):
    """Orthographic software projection of an NRM1 growth stage at a given season with alpha-masked UVs."""
    W, Hpx = size
    m = nrmesh.read(mesh_path)
    pos = m.positions
    uv = m.uvs
    idx = m.indices
    b = m.bounds()
    span = max(b[3] - b[0], b[4] - b[1], b[5] - b[2], 0.25)
    cx, cy = (b[0] + b[3]) * 0.5, (b[1] + b[4]) * 0.5
    s_val = SEASON_VALUES[season_name]
    ev_ret = 0.85 if species == "pine_conifer" else 0.0
    c_mid = rig.phenology_curves(s_val, 0.5, evergreen_retention=ev_ret)
    stops = tint["autumn_stops"]

    nt = m.tri_count
    tri_slot = [0] * nt
    for s_start, s_count, slot in m.submeshes:
        for ti in range(s_start // 3, (s_start + s_count) // 3):
            tri_slot[ti] = slot

    nv = len(pos) // 3
    inv_span = 1.0 / (span * 1.15)
    sx = [((pos[3 * k] - cx) * inv_span + 0.5) * W for k in range(nv)]
    sy = [(0.5 - (pos[3 * k + 1] - cy) * inv_span) * Hpx for k in range(nv)]

    z_order = sorted(range(nt), key=lambda ti: (pos[idx[3 * ti] * 3 + 2] + pos[idx[3 * ti + 1] * 3 + 2] + pos[idx[3 * ti + 2] * 3 + 2]))
    im = Image.new("RGB", size, (210, 214, 220))
    draw = ImageDraw.Draw(im)
    aw, ah = atlas_size
    bark_col = tuple(int(c * 255) for c in bark_rgb)

    for ti in z_order:
        if tri_slot[ti] != nrmesh.SLOT_BARK:
            continue
        i0, i1, i2 = idx[3 * ti], idx[3 * ti + 1], idx[3 * ti + 2]
        draw.polygon([(sx[i0], sy[i0]), (sx[i1], sy[i1]), (sx[i2], sy[i2])], fill=bark_col)

    px_out = im.load()
    n_stops = len(stops)
    for ti in z_order:
        if tri_slot[ti] == nrmesh.SLOT_BARK:
            continue
        i0, i1, i2 = idx[3 * ti], idx[3 * ti + 1], idx[3 * ti + 2]
        x0, y0 = sx[i0], sy[i0]
        x1, y1 = sx[i1], sy[i1]
        x2, y2 = sx[i2], sy[i2]
        minx = max(0, int(min(x0, x1, x2)))
        maxx = min(W - 1, int(max(x0, x1, x2)) + 1)
        miny = max(0, int(min(y0, y1, y2)))
        maxy = min(Hpx - 1, int(max(y0, y1, y2)) + 1)
        if minx > maxx or miny > maxy:
            continue
        denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
        if abs(denom) < 1e-4:
            continue
        inv_d = 1.0 / denom
        u0, v0 = uv[2 * i0], uv[2 * i0 + 1]
        u1, v1 = uv[2 * i1], uv[2 * i1 + 1]
        u2, v2 = uv[2 * i2], uv[2 * i2 + 1]
        for py_i in range(miny, maxy + 1):
            py_f = py_i + 0.5
            for px_i in range(minx, maxx + 1):
                px_f = px_i + 0.5
                w0 = ((y1 - y2) * (px_f - x2) + (x2 - x1) * (py_f - y2)) * inv_d
                w1 = ((y2 - y0) * (px_f - x2) + (x0 - x2) * (py_f - y2)) * inv_d
                w2 = 1.0 - w0 - w1
                if w0 < -0.02 or w1 < -0.02 or w2 < -0.02:
                    continue
                u_p = max(0.0, min(0.999, w0 * u0 + w1 * u1 + w2 * u2))
                v_p = max(0.0, min(0.999, 1.0 - (w0 * v0 + w1 * v1 + w2 * v2)))
                al = alb_px[int(u_p * (aw - 1)), int(v_p * (ah - 1))]
                if al[3] < 32:
                    continue
                ph = ph_px[int(u_p * (aw - 1)), int(v_p * (ah - 1))]
                org = ph[0] / 255.0
                vis = 1.0
                if 0.25 <= org < 0.50:
                    vis = c_mid["leaf_scale"]
                elif 0.50 <= org < 0.61:
                    vis = c_mid["bud_scale"]
                elif 0.61 <= org < 0.75:
                    vis = c_mid["blossom_weight"]
                elif org >= 0.75:
                    vis = c_mid["fruit_weight"]
                if vis < 0.20:
                    continue
                r, g, bl = al[0] / 255.0, al[1] / 255.0, al[2] / 255.0
                if season_name == "autumn" and 0.25 <= org < 0.50 and not (ev_ret > 0.0 and (ph[1] / 255.0) < ev_ret):
                    st = stops[min(n_stops - 1, int((ph[1] / 255.0) * n_stops))]
                    r = r * 0.35 + st[0] * 0.65
                    g = g * 0.35 + st[1] * 0.65
                    bl = bl * 0.35 + st[2] * 0.65
                px_out[px_i, py_i] = (int(min(1.0, r) * 255), int(min(1.0, g) * 255), int(min(1.0, bl) * 255))
    return im


def generate_contact_sheet(manifest, out_dir, preview_dir):
    """Build 4x5 (stages x 5 seasons) + impostor seasonal contact sheet."""
    os.makedirs(preview_dir, exist_ok=True)
    sp = manifest["species"]
    seasons = manifest["pbr_seasons"]
    stages = [s["name"] for s in manifest["stages"]]

    alb_im = Image.open(os.path.join(out_dir, f"{sp}_foliage_albedo.png")).convert("RGBA")
    ph_im = Image.open(os.path.join(out_dir, f"{sp}_foliage_pheno.png")).convert("RGBA")
    alb_px, ph_px = alb_im.load(), ph_im.load()

    imp_alb = Image.open(os.path.join(out_dir, f"{sp}_impostor_albedo.png")).convert("RGBA")
    imp_ph = Image.open(os.path.join(out_dir, f"{sp}_impostor_pheno.png")).convert("RGBA")
    iw, ih = imp_alb.width // 4, imp_alb.height // 2
    imp_alb_v0 = imp_alb.crop((0, 0, iw, ih))
    imp_ph_v0 = imp_ph.crop((0, 0, iw, ih))

    bark_im = Image.open(os.path.join(out_dir, f"{sp}_bark.png")).convert("RGB").resize((16, 16), Image.BILINEAR)
    bpx = list(bark_im.getdata())
    bark_rgb = (
        sum(c[0] for c in bpx) / (len(bpx) * 255.0),
        sum(c[1] for c in bpx) / (len(bpx) * 255.0),
        sum(c[2] for c in bpx) / (len(bpx) * 255.0),
    )

    rows = stages + ["impostor"]
    cw, ch = 220, 220
    sheet = Image.new("RGB", (len(seasons) * cw, len(rows) * ch + 32), (32, 34, 38))
    draw = ImageDraw.Draw(sheet)
    draw.text((8, 6), f"{sp} ({manifest['kind']})  |  " + "  |  ".join(seasons), fill=(240, 240, 240))

    for ri, rname in enumerate(rows):
        for ci, sname in enumerate(seasons):
            if rname == "impostor":
                ev_rgba, _, _, _, _ = _eval_season_rgba_and_masks(imp_alb_v0, imp_ph_v0, manifest["tint"], sp, sname)
                bg = Image.new("RGBA", ev_rgba.size, (210, 214, 220, 255))
                bg.alpha_composite(ev_rgba)
                tile = bg.convert("RGB").resize((cw, ch), Image.LANCZOS)
            else:
                mp = os.path.join(out_dir, f"{sp}_{rname}.nrmesh")
                tile = _render_mesh_season_thumb(mp, alb_px, ph_px, alb_im.size, bark_rgb, manifest["tint"], sp, sname, (cw, ch))
            d = ImageDraw.Draw(tile)
            d.rectangle([0, 0, cw, 20], fill=(24, 24, 28))
            d.text((6, 3), f"{rname} / {sname}", fill=(245, 245, 245))
            sheet.paste(tile, (ci * cw, 32 + ri * ch))

    out_p = os.path.join(preview_dir, f"{sp}_contact_sheet.png")
    sheet.save(out_p, optimize=False)
    return out_p


def write_sidecar(manifest, bake_res, imp_res, used_sources, out_dir):
    sp = manifest["species"]
    files = {}
    for f in sorted(os.listdir(out_dir)):
        if f == f"{sp}.json":
            continue
        p = os.path.join(out_dir, f)
        if not os.path.isfile(p):
            continue
        entry = {"sha256": sha256_file(p), "bytes": os.path.getsize(p)}
        if f.endswith(".nrmesh"):
            entry["tris"] = nrmesh.tri_count(p)
        elif f.endswith(".png"):
            with Image.open(p) as im:
                entry["size"] = list(im.size)
        files[f] = entry

    sc = {
        "schema": "nightracer.seasonal-veg-runtime.v1",
        "species": sp,
        "kind": manifest["kind"],
        "rig_preset": manifest["rig_preset"],
        "poly_budgets": manifest["poly_budgets"],
        "height_m": round(float(bake_res["height"]), 3),
        "radius_m": round(float(bake_res["rmax"]), 3),
        "atlas": manifest["atlas"],
        "impostor": {
            "file": f"{sp}_impostor.nrmesh",
            "albedo": f"{sp}_impostor_albedo.png",
            "pheno": f"{sp}_impostor_pheno.png",
            "cols": imp_res["cols"],
            "rows": imp_res["rows"],
            "views": 8,
            "size_m": round(float(imp_res["size_m"]), 3),
            "centre_y_m": round(float(imp_res["centre_y"]), 3),
        },
        "stages": bake_res["meshes"],
        "sources": used_sources,
        "files": files,
    }
    with open(os.path.join(out_dir, f"{sp}.json"), "w", encoding="utf-8", newline="\n") as fh:
        json.dump(sc, fh, indent=2, sort_keys=True)
        fh.write("\n")
    return sc


def build_species(species, out_root, work_root, make_pbr=True, make_previews=True):
    manifest = load_manifest(species)
    out_dir = os.path.join(out_root, species)
    work_dir = os.path.join(work_root, species)
    shutil.rmtree(work_dir, ignore_errors=True)
    os.makedirs(out_dir, exist_ok=True)
    os.makedirs(work_dir, exist_ok=True)

    prep, used_sources = prepare_sources(manifest, work_dir, out_dir)
    atlas_px = int(manifest["atlas"]["size_px"])
    tile_px = atlas_px // int(manifest["atlas"]["cols"])

    cfg_bake = {
        "stage": "bake",
        "species": species,
        "kind": manifest["kind"],
        "rig_preset": manifest["rig_preset"],
        "seed": manifest["seed"],
        "stages": manifest["stages"],
        "poly_budgets": manifest["poly_budgets"],
        "atlas": manifest["atlas"],
        "tile_px": tile_px,
        "tint": manifest["tint"],
        "prepared": prep,
        "out": out_dir,
        "work": work_dir,
    }
    run_blender_stage(cfg_bake, f"{species}_bake", work_dir)
    with open(os.path.join(work_dir, "bake_result.json"), "r", encoding="utf-8") as fh:
        bake_res = json.load(fh)

    tiles = bake_res["atlas_tiles"]
    _compose_grid(tiles["albedo"], 4, 4, os.path.join(out_dir, f"{species}_foliage_albedo.png"), atlas_px, atlas_px, bleed_rgb=True)
    _compose_grid(tiles["normal"], 4, 4, os.path.join(out_dir, f"{species}_foliage_normal.png"), atlas_px, atlas_px, fill_rgb=(128, 128, 255))
    _compose_grid(tiles["pheno"], 4, 4, os.path.join(out_dir, f"{species}_foliage_pheno.png"), atlas_px, atlas_px, bleed_rgb=True, soft_sdf_alpha=True)

    cfg_imp = {
        "stage": "impostor",
        "species": species,
        "kind": manifest["kind"],
        "height": bake_res["height"],
        "rmax": bake_res["rmax"],
        "out": out_dir,
        "work": work_dir,
    }
    run_blender_stage(cfg_imp, f"{species}_impostor", work_dir)
    with open(os.path.join(work_dir, "impostor_result.json"), "r", encoding="utf-8") as fh:
        imp_res = json.load(fh)

    bv_cli.impostor_quad_nrm(os.path.join(out_dir, f"{species}_impostor.nrmesh"), imp_res["size_m"], imp_res["centre_y"])
    iw, ih = manifest["impostor"]["size_px"]
    _compose_grid(imp_res["albedo_tiles"], 4, 2, os.path.join(out_dir, f"{species}_impostor_albedo.png"), iw, ih, bleed_rgb=True)
    _compose_grid(imp_res["pheno_tiles"], 4, 2, os.path.join(out_dir, f"{species}_impostor_pheno.png"), iw, ih, bleed_rgb=True)

    sidecar = write_sidecar(manifest, bake_res, imp_res, used_sources, out_dir)
    if make_pbr:
        generate_pbr_packs(manifest, out_dir, os.path.join(ART_ROOT, "pbr_packs"))
    if make_previews:
        generate_contact_sheet(manifest, out_dir, os.path.join(ART_ROOT, "previews"))
    return sidecar


def verify_species(species, runtime_dir, verify_dir):
    """Validate budgets, NRM1 headers, _pheno.png maps, and SHA-256 determinism against runtime_dir."""
    manifest = load_manifest(species)
    budgets = manifest["poly_budgets"]
    errors = []

    for fname in sorted(os.listdir(verify_dir)):
        vp = os.path.join(verify_dir, fname)
        rp = os.path.join(runtime_dir, fname)
        if not os.path.isfile(vp):
            continue
        if not os.path.isfile(rp):
            errors.append(f"missing baseline file: {fname}")
        elif sha256_file(vp) != sha256_file(rp):
            errors.append(f"sha256 mismatch: {fname}")

        if fname.endswith(".nrmesh"):
            try:
                info = nrmesh.validate_file(vp)
            except nrmesh.FormatError as exc:
                errors.append(f"{fname}: invalid NRM1 ({exc})")
                continue
            if fname.endswith("_impostor.nrmesh"):
                if info["tris"] != 2:
                    errors.append(f"{fname}: impostor tris {info['tris']} != 2")
            elif fname.endswith("_lod1.nrmesh"):
                if info["tris"] > budgets["lod1_max_tris"]:
                    errors.append(f"{fname}: tris {info['tris']} > {budgets['lod1_max_tris']}")
            else:
                if info["tris"] > budgets["lod0_max_tris"]:
                    errors.append(f"{fname}: tris {info['tris']} > {budgets['lod0_max_tris']}")

    for pkey, expected_size in ((f"{species}_foliage_pheno.png", (manifest["atlas"]["size_px"], manifest["atlas"]["size_px"])),
                                (f"{species}_impostor_pheno.png", tuple(manifest["impostor"]["size_px"]))):
        pp = os.path.join(verify_dir, pkey)
        if not os.path.isfile(pp):
            errors.append(f"missing {pkey}")
            continue
        with Image.open(pp) as im:
            if im.mode != "RGBA" or im.size != expected_size:
                errors.append(f"{pkey}: expected RGBA {expected_size}, got {im.mode} {im.size}")
            if im.getchannel("A").getextrema()[1] == 0:
                errors.append(f"{pkey}: empty alpha channel")

    return errors


def main(argv=None):
    ap = argparse.ArgumentParser(description="RG-200 seasonal vegetation Cycles CPU baker")
    ap.add_argument("--all", action="store_true", help="Build/verify all seasonal species manifests")
    ap.add_argument("--species", action="append", help="Species ID to build/verify")
    ap.add_argument("--verify", action="store_true", help="Rebuild into verify/ and check SHA-256 + budgets + headers")
    ap.add_argument("--no-pbr-packs", action="store_true", help="Skip 2K 5-season PBR pack export")
    ap.add_argument("--no-previews", action="store_true", help="Skip 4x5 contact sheet preview export")
    args = ap.parse_args(argv)

    names = list_manifests() if args.all else (args.species or [])
    if not names:
        ap.error("Specify --all or --species <id>")

    out_root = os.path.join(ART_ROOT, "verify" if args.verify else "runtime")
    work_root = os.path.join(ART_ROOT, "work_verify" if args.verify else "work")

    all_errors = []
    for sp in names:
        t0 = time.time()
        log(f"=== {sp} ({'verify' if args.verify else 'build'}) ===")
        build_species(
            sp,
            out_root=out_root,
            work_root=work_root,
            make_pbr=(not args.verify and not args.no_pbr_packs),
            make_previews=(not args.verify and not args.no_previews),
        )
        if args.verify:
            errs = verify_species(sp, os.path.join(ART_ROOT, "runtime", sp), os.path.join(out_root, sp))
            if errs:
                log(f"VERIFY FAIL {sp}: {errs}")
                all_errors.extend(f"{sp}: {e}" for e in errs)
            else:
                log(f"VERIFY OK {sp} (0 sha256 diffs, budgets & headers valid)")
        log(f"{sp} finished in {time.time() - t0:.1f}s")

    if all_errors:
        raise SystemExit("Verification failed:\n  " + "\n  ".join(all_errors))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
