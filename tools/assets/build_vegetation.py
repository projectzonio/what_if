#!/usr/bin/env python
"""One-command vegetation pipeline (RG-191, ADR-039): Poly Haven glTF -> Blender headless bake -> nightracer.mesh.v1 + atlases + previews.

  python -X utf8 tools/assets/build_vegetation.py --all                 every species below (fetch missing sources first)
  python -X utf8 tools/assets/build_vegetation.py --species fern_02     one species
  python -X utf8 tools/assets/build_vegetation.py --all --verify        rebuild into a scratch dir and compare sha256 with the manifests (determinism)

Per species: textures with Pillow (foliage = diffuse + alpha as RGBA, bark 512), Blender stage `bake` (decimate bark, cluster twigs into cards,
render cluster tiles), atlas composition with Pillow, Blender stage `impostor` (8 views) and `panels` (previews), sidecar json, manifest derivative.
Outputs: <asset-folder>/files/derivatives/ (git-ignored); previews: artifacts/rg191/previews/ (git-ignored). Work dir: artifacts/rg191/work/.
Blender caches/user data stay on D: (BLENDER_USER_RESOURCES). Species table = the reproducible settings recorded in each manifest derivative.
"""
import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import time
from datetime import date

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nrmesh  # noqa: E402
import manifest as mf  # noqa: E402
import store_paths  # noqa: E402  (ADR-018 shared asset store resolver)
from PIL import Image, ImageDraw, ImageFilter  # noqa: E402

ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
BLENDER = r"D:\Program Files\Blender Foundation\Blender 5.2\blender.exe"
BLENDER_DATA = r"D:\workspace\blender-data"
SCRIPT = os.path.join(HERE, "blender", "bake_vegetation.py")
MANIFEST_ROOT = os.path.join(ROOT, "assets", "thirdparty")  # provenance (manifest.json, qa.json, evidence/) is tracked in this repo; the bytes (files/) live in the store (ADR-018)
WORK = os.path.join(ROOT, "artifacts", "rg191", "work")
PREVIEWS = os.path.join(ROOT, "artifacts", "rg191", "previews")
SEED = 7
TILE_PX = 512

# kind tree: bark decimated, foliage -> alpha cards (cells = card count target); plant: decimate card mesh; grass: tuft atlas + crossed quads.
SPECIES = {
    "fir_tree_01": {"kind": "tree", "node": 0, "foliage_re": "twig", "bark_re": "trunk_a", "lod0_bark": 2400, "lod1_bark": 400, "cells0": 230, "cells1": 48,
                    "card_scale0": 1.4, "card_scale1": 1.4, "why": "tallest conifer that fits the 3 GB cap (pine_tree_01 is 958 MB / 17.4 M tris)"},
    "fir_sapling": {"kind": "tree", "node": 0, "foliage_re": "twigs", "bark_re": "branches", "lod0_bark": 600, "lod1_bark": 150, "cells0": 200, "cells1": 36,
                    "card_scale0": 1.4, "card_scale1": 1.4, "why": "young conifer for the forest understorey, 1.3 m"},
    "tree_small_02": {"kind": "tree", "node": 0, "foliage_re": "leaves", "bark_re": "trunk", "lod0_bark": 1800, "lod1_bark": 300, "cells0": 210, "cells1": 44,
                      "card_scale0": 1.4, "card_scale1": 1.4, "why": "broadleaf, 4.4 m tall"},
    "jacaranda_tree": {"kind": "tree", "node": 0, "foliage_re": "leaves", "bark_re": "trunk", "lod0_bark": 2000, "lod1_bark": 300, "cells0": 210, "cells1": 44,
                       "card_scale0": 1.4, "card_scale1": 1.4, "why": "second broadleaf, big crown"},
    "shrub_03": {"kind": "plant", "method": "drop", "node": "max", "foliage_re": "shrub", "lod0_tris": 1500, "lod1_tris": 400, "why": "shrub"},
    "shrub_sorrel_01": {"kind": "plant", "method": "drop", "node": "max", "foliage_re": "shrub", "lod0_tris": 1500, "lod1_tris": 400, "why": "low shrub"},
    "fern_02": {"kind": "plant", "node": "max", "foliage_re": "fern", "lod0_tris": 800, "lod1_tris": 250, "why": "fern"},
    "grass_medium_02": {"kind": "grass", "nodes": [0, 1, 2, 3, 4], "foliage_re": "grass", "why": "grass tufts (5 variants)"},
}
BUDGET = {"tree": (4000, 1000), "plant": None, "grass": None}
PLANT_BUDGET = {"shrub_03": (1500, 400), "shrub_sorrel_01": (1500, 400), "fern_02": (800, 250)}


def log(*a):
    print("[build]", *a, flush=True)


def sha256_file(p):
    h = hashlib.sha256()
    with open(p, "rb") as fh:
        for c in iter(lambda: fh.read(1 << 20), b""):
            h.update(c)
    return h.hexdigest()


def run_blender(cfg, label, work):
    os.makedirs(work, exist_ok=True)
    cp = os.path.join(work, "cfg_%s.json" % label)
    with open(cp, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(cfg, fh, indent=1)
    env = dict(os.environ)
    env["BLENDER_USER_RESOURCES"] = BLENDER_DATA
    env["TMP"] = env["TEMP"] = os.path.join(ROOT, "artifacts", "tmp")
    logp = os.path.join(work, "blender_%s.log" % label)
    t0 = time.time()
    with open(logp, "wb") as lf:
        rc = subprocess.call([BLENDER, "--background", "--factory-startup", "--threads", "2", "--python", SCRIPT, "--", cp], stdout=lf, stderr=subprocess.STDOUT, env=env)
    log("blender %s rc=%d %.0fs (log %s)" % (label, rc, time.time() - t0, logp))
    if rc != 0:
        raise SystemExit("blender stage %s failed, see %s" % (label, logp))


# ------------------------------------------------------------ Pillow textures
def bleed(img, iters=5):
    """Colour into transparent pixels (dilation) so mip/bilinear sampling shows no dark fringes; alpha untouched."""
    rgb = img.convert("RGB")
    a = img.getchannel("A")
    solid = a.point(lambda v: 255 if v > 8 else 0)
    filled = Image.composite(rgb, Image.new("RGB", rgb.size, (0, 0, 0)), solid)
    mask = solid
    for _ in range(iters):
        d = filled.filter(ImageFilter.MaxFilter(5))
        grown = mask.filter(ImageFilter.MaxFilter(5))
        filled = Image.composite(filled, d, mask)
        mask = grown
    out = filled.copy()
    out.putalpha(a)
    return out


def source_images(folder):
    """gltf -> {material name: texture file}"""
    gl = [f for f in os.listdir(os.path.join(folder, "files")) if f.endswith(".gltf")][0]
    with open(os.path.join(folder, "files", gl), "r", encoding="utf-8") as fh:
        g = json.load(fh)
    out = {}
    for m in g["materials"]:
        t = m["pbrMetallicRoughness"].get("baseColorTexture")
        if t:
            out[m["name"]] = g["images"][g["textures"][t["index"]]["source"]]["uri"]
    return os.path.join(folder, "files", gl), out


def prepare_textures(sp, cfg, folder, work):
    gltf, imgs = source_images(folder)
    cfg["gltf"] = gltf
    fol_name = next((n for n in imgs if any(k in n for k in cfg["foliage_re"].split("|"))), None)
    diff = os.path.join(folder, "files", imgs[fol_name])
    alpha = diff.replace("_diff_", "_alpha_").replace(".jpg", ".png")
    d = Image.open(diff).convert("RGB")
    a = Image.open(alpha).convert("L").resize(d.size, Image.LANCZOS)
    rgba = d.copy()
    rgba.putalpha(a)
    if max(rgba.size) > 1024:
        rgba = rgba.resize((1024, 1024 * rgba.size[1] // rgba.size[0]), Image.LANCZOS)
    rgba = bleed(rgba)
    cfg["foliage_rgba"] = os.path.join(work, "foliage_src_rgba.png")
    rgba.save(cfg["foliage_rgba"], optimize=False)
    info = {"foliage_source": [os.path.relpath(diff, folder).replace("\\", "/"), os.path.relpath(alpha, folder).replace("\\", "/")], "foliage_source_size": list(d.size)}
    if cfg["kind"] == "tree":
        bn = next(n for n in imgs if cfg["bark_re"] in n)
        bk = Image.open(os.path.join(folder, "files", imgs[bn])).convert("RGB").resize((512, 512), Image.LANCZOS)
        cfg["bark_png"] = os.path.join(cfg["out"], sp + "_bark.png")
        bk.save(cfg["bark_png"])
        info["bark_source"] = os.path.relpath(os.path.join(folder, "files", imgs[bn]), folder).replace("\\", "/")
    else:
        # lod_objects() always asks for a bark path; give plants/grass a 1x1 placeholder (never referenced by a mesh slot)
        Image.new("RGB", (4, 4), (90, 70, 50)).save(os.path.join(cfg["out"], sp + "_bark.png"))
    return info


def compose_atlas(tile_paths, cols, rows, out_path, w, h):
    atlas = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    tw, th = w // cols, h // rows
    for k, p in enumerate(tile_paths):
        r, c = divmod(k, cols)
        t = Image.open(p).convert("RGBA")
        if t.size != (tw, th):
            t = t.resize((tw, th), Image.LANCZOS)
        atlas.paste(t, (c * tw, r * th))
    atlas = bleed(atlas)
    atlas.save(out_path)
    return atlas.size


def impostor_quad_nrm(path, size_m, centre_y):
    """Unity convention quad facing +z (the shader/camera-facing billboard rotates it); uv covers the whole atlas, the view picks its tile."""
    s = size_m / 2.0
    pos = [-s, centre_y - s, 0, s, centre_y - s, 0, s, centre_y + s, 0, -s, centre_y + s, 0]
    nor = [0, 0, -1] * 4
    uv = [0, 0, 1, 0, 1, 1, 0, 1]
    col = [255, 255, 255, 0] * 4
    m = nrmesh.Mesh(pos, nor, uv, col, [0, 2, 1, 0, 3, 2], [(0, 6, nrmesh.SLOT_CARD)])
    nrmesh.write(path, m)
    return m


# ------------------------------------------------------------ previews
def font():
    from PIL import ImageFont
    try:
        return ImageFont.truetype("arial.ttf", 18)
    except OSError:
        return ImageFont.load_default()


def compose_preview(sp, tri, out_path, kinds):
    bg = (176, 184, 192)
    panels = []
    for what in kinds:
        p = os.path.join(PREVIEWS, "%s_panel_%s.png" % (sp, what))
        im = Image.open(p).convert("RGBA")
        canvas = Image.new("RGBA", im.size, bg + (255,))
        canvas.alpha_composite(im)
        d = ImageDraw.Draw(canvas)
        d.rectangle([0, 0, im.size[0], 26], fill=(30, 30, 30, 255))
        d.text((6, 3), "%s  %s" % (what, tri.get(what, "")), fill=(255, 255, 255, 255), font=font())
        panels.append(canvas)
    W = sum(p.size[0] for p in panels) + 4 * (len(panels) - 1)
    out = Image.new("RGB", (W, panels[0].size[1]), (20, 20, 20))
    x = 0
    for p in panels:
        out.paste(p.convert("RGB"), (x, 0))
        x += p.size[0] + 4
    out.save(out_path)


# ------------------------------------------------------------ per species
def store_folder(sp):
    """Store folder of polyhaven-<sp> (holds files/); AssetMissingError with the fetch command if its files are not in the store."""
    return os.path.dirname(str(store_paths.asset_files("polyhaven-" + sp)))


def manifest_folder(sp):
    """Repo folder of polyhaven-<sp> (manifest.json, qa.json, evidence/)."""
    return os.path.join(MANIFEST_ROOT, "polyhaven-" + sp)


def check_asset(sp):
    """Manifest + evidence structure (tracked in the repo) and sha256 of files/ and derivatives in the store. Returns an error list."""
    mfolder, sfolder = manifest_folder(sp), store_folder(sp)
    errs = mf.check_folder(mfolder, verify_files=False)
    with open(os.path.join(mfolder, "manifest.json"), "r", encoding="utf-8") as fh:
        m = json.load(fh)
    entries = list(m.get("files", [])) + [o for d in m.get("derivatives", []) for o in d.get("outputs", [])]
    for f in entries:
        p = os.path.join(sfolder, *f["path"].split("/"))
        if not os.path.isfile(p):
            errs.append("%s is missing in the store" % f["path"])
        elif sha256_file(p) != f.get("sha256"):
            errs.append("%s sha256 does not match the manifest" % f["path"])
    return errs


def build_species(sp, out_root, previews=True):
    cfg = dict(SPECIES[sp])
    folder = store_folder(sp)
    work = os.path.join(WORK, sp)
    out = os.path.join(out_root, sp)
    if os.path.isdir(out):
        shutil.rmtree(out)
    shutil.rmtree(work, ignore_errors=True)
    os.makedirs(out, exist_ok=True)
    os.makedirs(work, exist_ok=True)
    cfg.update({"species": sp, "out": out, "previews": PREVIEWS, "tile_px": TILE_PX})
    tex = prepare_textures(sp, cfg, folder, work)
    run_blender(dict(cfg, stage="bake"), sp + "_bake", work)
    with open(os.path.join(out, "bake_result.json"), "r", encoding="utf-8") as fh:
        res = json.load(fh)
    # foliage atlas
    kind = cfg["kind"]
    fol_png = os.path.join(out, sp + "_foliage.png")
    if kind == "tree":
        compose_atlas(res["tiles"], 4, 4, fol_png, 4 * TILE_PX, 4 * TILE_PX)
    elif kind == "grass":
        compose_atlas(res["tiles"], 4, 2, fol_png, 4 * TILE_PX, 2 * TILE_PX)
    else:
        shutil.copyfile(cfg["foliage_rgba"], fol_png)
    if kind == "tree":
        run_blender(dict(cfg, stage="impostor", bake=res), sp + "_impostor", work)
        with open(os.path.join(out, "impostor_result.json"), "r", encoding="utf-8") as fh:
            imp = json.load(fh)
        compose_atlas(imp["tiles"], 4, 2, os.path.join(out, sp + "_impostor.png"), 4 * TILE_PX, 2 * TILE_PX)
        impostor_quad_nrm(os.path.join(out, sp + "_impostor.nrm"), imp["size_m"], imp["centre_y"])
        res["impostor"] = imp
    for d in ("tiles", "impostor_tiles"):
        shutil.rmtree(os.path.join(out, d), ignore_errors=True)
    for f in ("bake_result.json", "impostor_result.json"):
        if os.path.isfile(os.path.join(out, f)):
            os.remove(os.path.join(out, f))
    res["tiles"] = []
    # preview panels (a separate Blender run: reads the OUTPUT files back through nrmesh.py)
    if previews:
        os.makedirs(PREVIEWS, exist_ok=True)
        run_blender(dict(cfg, stage="panels", bake=res), sp + "_panels", work)
        tri = {"original": "%d tris" % res["source_tris"]}
        names = {"lod0": "lod0" if kind != "grass" else "tuft0"}
        for w in ("lod0", "lod1"):
            f = os.path.join(out, "%s_%s.nrm" % (sp, w if kind != "grass" else "tuft0"))
            if os.path.isfile(f):
                tri[w] = "%d tris" % nrmesh.tri_count(f)
        kinds = ["original", "lod0"] + (["lod1"] if kind != "grass" else []) + (["impostor"] if kind == "tree" else [])
        compose_preview(sp, tri, os.path.join(PREVIEWS, sp + ".png"), kinds)
    sidecar = write_sidecar(sp, cfg, res, out, tex)
    return cfg, res, sidecar, tex


def switch_distances(kind, H):
    if kind == "tree":
        return {"lod0_max_m": round(max(15.0, 2.5 * H), 1), "lod1_max_m": round(max(45.0, 7.0 * H), 1), "impostor_beyond_m": round(max(45.0, 7.0 * H), 1)}
    return {"lod0_max_m": 12.0, "lod1_max_m": 30.0, "cull_m": 50.0}


def write_sidecar(sp, cfg, res, out, tex):
    files = {}
    for f in sorted(os.listdir(out)):
        if f == sp + ".json":
            continue
        p = os.path.join(out, f)
        files[f] = {"sha256": sha256_file(p), "bytes": os.path.getsize(p)}
        if f.endswith(".nrm"):
            files[f]["tris"] = nrmesh.tri_count(p)
        elif f.endswith(".png"):
            with Image.open(p) as im:
                files[f]["size"] = list(im.size)
    kind = cfg["kind"]
    sc = {"schema": "nightracer.mesh.v1.species", "species": sp, "kind": kind, "source_asset": "polyhaven-" + sp, "height_m": round(res["height"], 3),
          "radius_m": round(res["rmax"], 3), "coordinates": "Unity (left-handed, Y up), metres, pivot at the trunk base / ground, uv origin bottom-left",
          "wind": {"channel": "vertex colour alpha", "meaning": "0 at the base, 1 at leaf tips (bark: y^2 * 0.35)"},
          "materials": {"slot0_bark": {"texture": sp + "_bark.png", "alpha": False, "double_sided": False}, "slot1_foliage": {"texture": sp + "_foliage.png", "alpha": "cutout", "double_sided": True},
                        "slot2_card": {"texture": sp + "_foliage.png", "alpha": "cutout", "double_sided": True}},
          "lods": [], "switch_distances_suggested": switch_distances(kind, res["height"]), "files": files}
    if kind == "grass":
        sc["tufts"] = [dict(t, file="%s_tuft%d.nrm" % (sp, t["tuft"]), atlas_tile={"col": t["tuft"] % 4, "row": t["tuft"] // 4}) for t in res["tufts"]]
        sc["atlas"] = {"file": sp + "_foliage.png", "cols": 4, "rows": 2}
    else:
        sc["lods"] = [{"level": 0, "file": sp + "_lod0.nrm", "tris": files[sp + "_lod0.nrm"]["tris"]}, {"level": 1, "file": sp + "_lod1.nrm", "tris": files[sp + "_lod1.nrm"]["tris"]}]
    if kind == "tree":
        sc["impostor"] = {"file": sp + "_impostor.nrm", "texture": sp + "_impostor.png", "views": 8, "atlas": {"cols": 4, "rows": 2}, "view_azimuth_deg": "k * 45, camera looks along -(sin a, 0, cos a) in glTF space",
                          "size_m": round(res["impostor"]["size_m"], 3), "centre_y_m": round(res["impostor"]["centre_y"], 3), "albedo_only": True}
        sc["atlas_foliage"] = {"cols": 4, "rows": 4, "tile_px": TILE_PX}
    sc["textures_source"] = tex
    with open(os.path.join(out, sp + ".json"), "w", encoding="utf-8", newline="\n") as fh:
        json.dump(sc, fh, indent=1, sort_keys=True)
        fh.write("\n")
    return sc


# ------------------------------------------------------------ manifest
def update_manifest(sp, cfg, res, out):
    folder = store_folder(sp)
    mp = os.path.join(manifest_folder(sp), "manifest.json")
    with open(mp, "r", encoding="utf-8") as fh:
        m = json.load(fh)
    gl = next(f for f in m["files"] if f["role"] == "model")
    outs = []
    for f in sorted(os.listdir(out)):
        p = os.path.join(out, f)
        o = {"path": "files/derivatives/" + f, "sha256": sha256_file(p), "bytes": os.path.getsize(p)}
        if f.endswith(".nrm"):
            o["tris"] = nrmesh.tri_count(p)
        outs.append(o)
    der_dir = os.path.join(folder, "files", "derivatives")
    shutil.rmtree(der_dir, ignore_errors=True)
    os.makedirs(der_dir)
    for f in os.listdir(out):
        shutil.copyfile(os.path.join(out, f), os.path.join(der_dir, f))
    settings = {k: v for k, v in cfg.items() if k in ("kind", "node", "nodes", "foliage_re", "bark_re", "lod0_bark", "lod1_bark", "method", "cells0", "cells1", "card_scale0", "card_scale1", "lod0_tris", "lod1_tris")}
    settings.update({"seed": SEED, "tile_px": TILE_PX, "samples": 16, "engine": "CYCLES cpu", "atlas": res["atlas"], "decimate": "COLLAPSE delimit UV (seam-crossing fallback for plants)"})
    ver = subprocess.run([BLENDER, "--version"], capture_output=True, text=True).stdout.splitlines()[0].strip()
    m["model"]["height_m"] = round(res["height"], 3)
    m["model"]["bounds_m"] = [round(2 * res["rmax"], 3), round(res["height"], 3), round(2 * res["rmax"], 3)]
    m["derivatives"] = [{"id": sp + "-bake-v1", "parent_sha256": gl["sha256"], "blender": {"version": ver}, "script": {"path": "tools/assets/blender/bake_vegetation.py", "sha256": sha256_file(SCRIPT)},
                         "orchestrator": {"path": "tools/assets/build_vegetation.py", "sha256": sha256_file(os.path.abspath(__file__))},
                         "settings": settings, "outputs": outs}]
    chk = [c for c in m["qa"]["checks"] if not c["id"].startswith("budget_")]
    lod0 = next((o["tris"] for o in outs if o["path"].endswith("_lod0.nrm")), None)
    lod1 = next((o["tris"] for o in outs if o["path"].endswith("_lod1.nrm")), None)
    budget = BUDGET[cfg["kind"]] or PLANT_BUDGET.get(sp)
    if budget and lod0 is not None:
        chk.append({"id": "budget_lod0_tris", "value": lod0, "threshold": "<= %d" % budget[0], "status": "pass" if lod0 <= budget[0] else "fail"})
        chk.append({"id": "budget_lod1_tris", "value": lod1, "threshold": "<= %d" % budget[1], "status": "pass" if lod1 <= budget[1] else "fail"})
    m["qa"].update({"tool": "build_vegetation.py", "version": "1.0.0", "run_on": date.today().isoformat(), "checks": chk,
                    "result": "fail" if any(c["status"] == "fail" for c in chk) else "pass"})
    with open(mp, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(m, fh, indent=2)
        fh.write("\n")
    return check_asset(sp)


def flatten_over_grey(path):
    im = Image.open(path).convert("RGBA")
    bg = Image.new("RGBA", im.size, (176, 184, 192, 255))
    bg.alpha_composite(im)
    bg.convert("RGB").save(path)


def lineup(items_done):
    """Two lineup images (everything on one scale; the small plants with a closer scale), each with a 1.8 m human box."""
    os.makedirs(PREVIEWS, exist_ok=True)
    big = [dict(species=sp, out=out, kind=k, rmax=r["rmax"]) for sp, out, k, r in items_done]
    # order: by height descending for the full lineup
    big.sort(key=lambda i: -next(r["height"] for sp, o, k, r in items_done if sp == i["species"]))
    hmax = max(r["height"] for _, _, _, r in items_done)
    work = os.path.join(WORK, "_lineup")
    shutil.rmtree(work, ignore_errors=True)
    run_blender({"stage": "lineup", "items": big, "max_height": hmax, "size": [2400, 760], "path": os.path.join(PREVIEWS, "lineup_all.png")}, "lineup_all", work)
    small = [i for i in big if next(r["height"] for sp, o, k, r in items_done if sp == i["species"]) < 6.0]
    hs = max(next(r["height"] for sp, o, k, r in items_done if sp == i["species"]) for i in small)
    run_blender({"stage": "lineup", "items": small, "max_height": hs, "size": [2400, 760], "path": os.path.join(PREVIEWS, "lineup_small.png")}, "lineup_small", work)
    for n in ("lineup_all.png", "lineup_small.png"):
        flatten_over_grey(os.path.join(PREVIEWS, n))


def main(argv):
    ap = argparse.ArgumentParser()
    ap.add_argument("--all", action="store_true")
    ap.add_argument("--species", action="append")
    ap.add_argument("--no-previews", action="store_true")
    ap.add_argument("--verify", action="store_true", help="rebuild into artifacts/rg191/verify and compare sha256 with the manifests")
    args = ap.parse_args(argv)
    names = list(SPECIES) if args.all else (args.species or [])
    if not names:
        ap.error("--all or --species")
    done = []
    for sp in names:
        t0 = time.time()
        log("=== %s ===" % sp)
        folder = manifest_folder(sp)
        if not os.path.isfile(os.path.join(folder, "manifest.json")):
            raise SystemExit("%s: no manifest in %s; run fetch_model.py pin %s <root> first" % (sp, folder, sp))
        out_root = os.path.join(ROOT, "artifacts", "rg191", "verify" if args.verify else "out")
        cfg, res, sc, tex = build_species(sp, out_root, previews=not args.verify and not args.no_previews)
        out = os.path.join(out_root, sp)
        if args.verify:
            with open(os.path.join(folder, "manifest.json"), "r", encoding="utf-8") as fh:
                m = json.load(fh)
            want = {o["path"].rsplit("/", 1)[1]: o["sha256"] for d in m.get("derivatives", []) for o in d["outputs"]}
            diff = [f for f in sorted(os.listdir(out)) if want.get(f) != sha256_file(os.path.join(out, f))]
            log("VERIFY %s: %d files, %d differ %s" % (sp, len(os.listdir(out)), len(diff), diff))
        else:
            errs = update_manifest(sp, cfg, res, out)
            log("manifest check %s: %s" % (sp, "OK" if not errs else errs))
            done.append((sp, out, cfg["kind"], res))
            if errs:
                raise SystemExit(1)
        log("%s done in %.0fs" % (sp, time.time() - t0))
    if done and args.all and not args.no_previews:
        lineup(done)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
