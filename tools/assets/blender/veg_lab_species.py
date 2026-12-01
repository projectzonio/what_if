#!/usr/bin/env python
"""Deterministic headless Blender 5.2 vegetation generator for RG-231 (What If Veg Lab).

Generates 9 temperate Central European species (4 trees x 3 variants, 2 shrubs x 2 variants,
3 grasses x 2 variants = 22 species directories) in the nightracer.mesh.v1 / RG-191 derivatives format.

CLI (inside Blender 5.2 headless):
  "D:\\Program Files\\Blender Foundation\\Blender 5.2\\blender.exe" --factory-startup -b --python tools/assets/blender/veg_lab_species.py -- --all
  "D:\\Program Files\\Blender Foundation\\Blender 5.2\\blender.exe" --factory-startup -b --python tools/assets/blender/veg_lab_species.py -- --species oak_broadleaf
  "D:\\Program Files\\Blender Foundation\\Blender 5.2\\blender.exe" --factory-startup -b --python tools/assets/blender/veg_lab_species.py -- --verify

Also safe to import in standard Python (without bpy) for preset/schema inspection and unit tests.
"""
import argparse
import hashlib
import json
import math
import os
import shutil
import struct
import sys
import time
import zlib

try:
    import bpy  # type: ignore
    import bmesh  # type: ignore
    from mathutils import Matrix, Vector  # type: ignore
except ImportError:
    bpy = None
    bmesh = None
    Matrix = None
    Vector = None

try:
    import numpy as np  # type: ignore
except ImportError:
    np = None

HERE = os.path.dirname(os.path.abspath(__file__))
TOOLS_ASSETS = os.path.abspath(os.path.join(HERE, ".."))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
sys.path.insert(0, HERE)
sys.path.insert(0, TOOLS_ASSETS)

import nrmesh  # noqa: E402
import store_paths  # noqa: E402  (ADR-018 shared asset store resolver)

if bpy is not None:
    import bake_vegetation as bv  # noqa: E402
else:
    bv = None

GENERATOR_VERSION = "1.0.0"
PRESET_DIR = os.path.join(REPO_ROOT, "assets", "original", "whatif-veg-lab", "presets")
ART_ROOT = os.path.join(REPO_ROOT, "artifacts", "veg-lab")
SPECIES_OUT_DIR = os.path.join(ART_ROOT, "species")
PREVIEWS_DIR = os.path.join(ART_ROOT, "previews")
VERIFY_OUT_DIR = os.path.join(ART_ROOT, "verify")
WORK_DIR = os.path.join(ART_ROOT, "work")

SPECIES_ORDER = (
    "oak_broadleaf",
    "birch",
    "spruce",
    "pine",
    "hazel",
    "juniper_low",
    "grass_short",
    "grass_tall",
    "meadow_flowers",
)

TILE_PX = 256
IMPOSTOR_TILE_PX = 256
BARK_PX = 512
CYCLES_SAMPLES_TILE = 8
CYCLES_SAMPLES_IMPOSTOR = 8
CYCLES_SAMPLES_PREVIEW = 12
GREY_BG = (176, 184, 192)

_FONT_5X7 = {
    " ": (0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00),
    ".": (0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C),
    ",": (0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x08),
    ":": (0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00),
    "-": (0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00),
    "_": (0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1F),
    "/": (0x01, 0x02, 0x04, 0x04, 0x08, 0x10, 0x00),
    "(": (0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02),
    ")": (0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08),
    "=": (0x00, 0x00, 0x1F, 0x00, 0x1F, 0x00, 0x00),
    "+": (0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00),
    "|": (0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04),
    "0": (0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E),
    "1": (0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E),
    "2": (0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F),
    "3": (0x1E, 0x01, 0x01, 0x0E, 0x01, 0x01, 0x1E),
    "4": (0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02),
    "5": (0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E),
    "6": (0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E),
    "7": (0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08),
    "8": (0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E),
    "9": (0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C),
    "A": (0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11),
    "B": (0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E),
    "C": (0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E),
    "D": (0x1E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x1E),
    "E": (0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F),
    "F": (0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10),
    "G": (0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F),
    "H": (0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11),
    "I": (0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E),
    "J": (0x07, 0x02, 0x02, 0x02, 0x12, 0x12, 0x0C),
    "K": (0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11),
    "L": (0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F),
    "M": (0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11),
    "N": (0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11),
    "O": (0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E),
    "P": (0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10),
    "Q": (0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D),
    "R": (0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11),
    "S": (0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E),
    "T": (0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04),
    "U": (0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E),
    "V": (0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04),
    "W": (0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11),
    "X": (0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11),
    "Y": (0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04),
    "Z": (0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F),
}


def log(*a):
    print("[veg_lab]", *a, flush=True)


# ---------------------------------------------------------------------------
# Preset validation & pure-Python helpers (usable without bpy)
# ---------------------------------------------------------------------------
def validate_preset(data):
    """Validate one RG-231 species preset dict; raises ValueError on invalid fields."""
    if not isinstance(data, dict):
        raise ValueError("preset must be a JSON object")
    if data.get("schema") != "nightracer.veg-lab-preset.v1":
        raise ValueError("unsupported preset schema: %r" % (data.get("schema"),))
    sid = data.get("species_id")
    if not isinstance(sid, str) or not sid.strip():
        raise ValueError("species_id must be a non-empty string")
    kind = data.get("kind")
    if kind not in ("tree", "shrub", "grass"):
        raise ValueError("%s: invalid kind %r" % (sid, kind))
    variants = data.get("variants")
    expected_v = {"tree": ["A", "B", "C"], "shrub": ["A", "B"], "grass": ["A", "G"]}[kind]
    if variants != expected_v:
        raise ValueError("%s: variants must be %r, got %r" % (sid, expected_v, variants))
    if not isinstance(data.get("seed"), int):
        raise ValueError("%s: seed must be int" % sid)
    dims = data.get("dimensions") or {}
    h = float(dims.get("height_m", 0.0))
    hr = dims.get("height_range_m") or []
    if len(hr) != 2 or not (hr[0] <= h <= hr[1]):
        raise ValueError("%s: height_m %.3f outside height_range_m %r" % (sid, h, hr))
    if float(dims.get("crown_radius_m", 0.0)) <= 0.0:
        raise ValueError("%s: crown_radius_m must be > 0" % sid)
    budgets = data.get("budgets") or {}
    for v in variants:
        if v not in budgets or not isinstance(budgets[v], dict):
            raise ValueError("%s: missing budget for variant %s" % (sid, v))
    if kind == "tree":
        if budgets["A"].get("card_count_target", 0) < 1500:
            raise ValueError("%s: A card_count_target must be >= 1500" % sid)
        if not (0.2 <= budgets["A"].get("card_size_m", 0) <= 0.5):
            raise ValueError("%s: A card_size_m must be in [0.2, 0.5]" % sid)
        b_cards = budgets["B"].get("cells_lod0", 0) * 2
        if not (150 <= b_cards <= 300):
            raise ValueError("%s: B card count %d outside [150, 300]" % (sid, b_cards))
        if not (1.0 <= budgets["B"].get("card_size_m", 0) <= 2.0):
            raise ValueError("%s: B card_size_m must be in [1.0, 2.0]" % sid)
        if budgets["C"].get("fringe_cards_lod0", 999) > 100:
            raise ValueError("%s: C fringe_cards_lod0 must be <= 100" % sid)
    elif kind == "grass":
        if budgets["G"].get("tuft_max_tris", 999) > 60:
            raise ValueError("%s: G tuft_max_tris must be <= 60" % sid)
    return data


def load_preset(species_id, preset_dir=PRESET_DIR):
    p = os.path.join(preset_dir, "%s.json" % species_id)
    with open(p, "r", encoding="utf-8") as fh:
        return validate_preset(json.load(fh))


def load_all_presets(preset_dir=PRESET_DIR):
    return {sid: load_preset(sid, preset_dir=preset_dir) for sid in SPECIES_ORDER}


def find_thirdparty_root():
    """Shared asset store (ADR-018): WHATIF_ASSET_STORE -> NR_THIRDPARTY_ROOT -> D:/workspace/shared-assets/thirdparty."""
    root = store_paths.thirdparty_root()
    if not root.is_dir():
        raise store_paths.AssetMissingError("thirdparty store folder missing: %s (run tools/assets/link-store.ps1 or set WHATIF_ASSET_STORE)" % root)
    return str(root)


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def switch_distances(kind, height_m):
    if kind == "tree":
        lod0 = round(max(15.0, 2.5 * height_m), 1)
        lod1 = round(max(45.0, 6.5 * height_m), 1)
        return {"lod0_max_m": lod0, "lod1_max_m": lod1, "impostor_beyond_m": lod1}
    if kind == "shrub":
        lod0 = round(max(8.0, 4.0 * height_m), 1)
        lod1 = round(max(22.0, 10.0 * height_m), 1)
        return {"lod0_max_m": lod0, "lod1_max_m": lod1, "impostor_beyond_m": lod1, "cull_m": round(max(45.0, lod1 + 25.0), 1)}
    return {"lod0_max_m": 12.0, "lod1_max_m": 30.0, "cull_m": 50.0}


def write_png_rgba(path, rgba_u8):
    """Deterministic pure-Python RGBA8 PNG writer (top-down array shape HxWx4, uint8)."""
    h, w, c = rgba_u8.shape
    assert c == 4
    raw = b"".join(b"\x00" + rgba_u8[y].tobytes() for y in range(h))

    def _chunk(tag, data):
        crc = zlib.crc32(tag + data) & 0xFFFFFFFF
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", crc)

    ihdr = struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)
    idat = zlib.compress(raw, 6)
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    with open(path, "wb") as fh:
        fh.write(b"\x89PNG\r\n\x1a\n")
        fh.write(_chunk(b"IHDR", ihdr))
        fh.write(_chunk(b"IDAT", idat))
        fh.write(_chunk(b"IEND", b""))


# ---------------------------------------------------------------------------
# NumPy image processing inside Blender (PIL-free, deterministic)
# ---------------------------------------------------------------------------
def load_png_rgba_u8(path, raw_bytes=True):
    """Load an image via bpy.data.images into top-down (H, W, 4) uint8 numpy array."""
    img = bpy.data.images.load(os.path.abspath(path), check_existing=False)
    if raw_bytes:
        img.colorspace_settings.name = "Non-Color"
    w, h = img.size[0], img.size[1]
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.images.remove(img)
    arr = np.clip(np.round(buf.reshape(h, w, 4) * 255.0), 0, 255).astype(np.uint8)
    return arr[::-1].copy()  # Blender bottom-up -> top-down


def resize_rgba_u8(arr, new_w, new_h):
    """Deterministic area/bilinear resize of top-down (H, W, 4) uint8 array."""
    h, w, _ = arr.shape
    if (w, h) == (new_w, new_h):
        return arr.copy()
    if w >= 2 * new_w and h >= 2 * new_h and w % new_w == 0 and h % new_h == 0:
        fy, fx = h // new_h, w // new_w
        blk = arr.reshape(new_h, fy, new_w, fx, 4).astype(np.float32)
        return np.clip(np.round(blk.mean(axis=(1, 3))), 0, 255).astype(np.uint8)
    ys = (np.arange(new_h, dtype=np.float32) + 0.5) * (h / float(new_h)) - 0.5
    xs = (np.arange(new_w, dtype=np.float32) + 0.5) * (w / float(new_w)) - 0.5
    ys = np.clip(ys, 0.0, h - 1.0001)
    xs = np.clip(xs, 0.0, w - 1.0001)
    y0 = np.floor(ys).astype(np.int32)
    x0 = np.floor(xs).astype(np.int32)
    y1 = np.minimum(y0 + 1, h - 1)
    x1 = np.minimum(x0 + 1, w - 1)
    wy = (ys - y0)[:, None, None]
    wx = (xs - x0)[None, :, None]
    f = arr.astype(np.float32)
    top = f[y0][:, x0] * (1.0 - wx) + f[y0][:, x1] * wx
    bot = f[y1][:, x0] * (1.0 - wx) + f[y1][:, x1] * wx
    out = top * (1.0 - wy) + bot * wy
    return np.clip(np.round(out), 0, 255).astype(np.uint8)


def bleed_rgba_u8(arr, iters=6):
    """Dilate RGB into transparent pixels (alpha <= 8) to prevent dark mip fringes; alpha untouched."""
    out = arr.copy()
    rgb = out[:, :, :3].astype(np.int32)
    a = out[:, :, 3]
    mask = a > 8
    rgb[~mask] = 0
    for _ in range(iters):
        pad_rgb = np.pad(rgb, ((1, 1), (1, 1), (0, 0)), mode="edge")
        pad_m = np.pad(mask.astype(np.int32), ((1, 1), (1, 1)), mode="edge")
        acc = np.zeros_like(rgb)
        cnt = np.zeros(mask.shape, dtype=np.int32)
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                if dy == 0 and dx == 0:
                    continue
                sl_y = slice(1 + dy, 1 + dy + mask.shape[0])
                sl_x = slice(1 + dx, 1 + dx + mask.shape[1])
                m = pad_m[sl_y, sl_x]
                acc += pad_rgb[sl_y, sl_x] * m[:, :, None]
                cnt += m
        fill = (~mask) & (cnt > 0)
        if not np.any(fill):
            break
        rgb[fill] = acc[fill] // cnt[fill, None]
        mask = mask | fill
    out[:, :, :3] = np.clip(rgb, 0, 255).astype(np.uint8)
    return out


def alpha_coverage(rgba_u8, threshold=128):
    return float(np.mean(rgba_u8[:, :, 3] >= threshold))


def compose_atlas_u8(tile_paths, cols, rows, tile_px, bleed=True, tint=(1.0, 1.0, 1.0)):
    w, h = cols * tile_px, rows * tile_px
    atlas = np.zeros((h, w, 4), dtype=np.uint8)
    tr, tg, tb = tint
    for k, p in enumerate(tile_paths):
        r, c = divmod(k, cols)
        im = load_png_rgba_u8(p, raw_bytes=True)
        if im.shape[0] != tile_px or im.shape[1] != tile_px:
            im = resize_rgba_u8(im, tile_px, tile_px)
        atlas[r * tile_px:(r + 1) * tile_px, c * tile_px:(c + 1) * tile_px] = im
    if (tr, tg, tb) != (1.0, 1.0, 1.0):
        f = atlas[:, :, :3].astype(np.float32)
        f[:, :, 0] *= tr
        f[:, :, 1] *= tg
        f[:, :, 2] *= tb
        atlas[:, :, :3] = np.clip(np.round(f), 0, 255).astype(np.uint8)
    if bleed:
        atlas = bleed_rgba_u8(atlas, iters=6)
    return atlas


def draw_text_u8(canvas, x, y, text, color=(255, 255, 255, 255), scale=2):
    """Draw crisp bitmap label onto top-down RGBA8 canvas."""
    H, W, _ = canvas.shape
    cx = int(x)
    col = np.array(color, dtype=np.uint8)
    for ch in text.upper():
        rows = _FONT_5X7.get(ch, _FONT_5X7[" "])
        for ry, bits in enumerate(rows):
            py = int(y) + ry * scale
            if py < 0 or py + scale > H:
                continue
            for rx in range(5):
                if bits & (1 << (4 - rx)):
                    px = cx + rx * scale
                    if 0 <= px and px + scale <= W:
                        canvas[py:py + scale, px:px + scale] = col
        cx += 6 * scale


# ---------------------------------------------------------------------------
# Source texture preparation (Class A CC0 + procedural birch bark)
# ---------------------------------------------------------------------------
def _make_procedural_birch_bark(size=512, seed=23102):
    rng = np.random.default_rng(seed)
    y = np.linspace(0.0, 1.0, size, endpoint=False)[:, None]
    x = np.linspace(0.0, 1.0, size, endpoint=False)[None, :]
    # Subtle multi-frequency horizontal papery bands (tileable in both x and y)
    band = (
        0.55 * np.sin(2.0 * math.pi * (y * 9.0 + 0.08 * np.sin(2.0 * math.pi * x * 2.0)))
        + 0.30 * np.sin(2.0 * math.pi * (y * 23.0 + 0.31))
        + 0.15 * np.cos(2.0 * math.pi * (x * 4.0 + y * 5.0))
    )
    base_r = 220.0 + 18.0 * band
    base_g = 216.0 + 17.0 * band
    base_b = 206.0 + 16.0 * band
    noise = rng.normal(0.0, 6.0, (size, size))
    img = np.stack([base_r + noise, base_g + noise, base_b + noise], axis=2)

    # Dark horizontal birch lenticels (wrap across x seamlessly)
    for _ in range(150):
        cy = int(rng.integers(0, size))
        cx = int(rng.integers(0, size))
        hl = int(rng.integers(10, 48))
        hh = int(rng.integers(1, 4))
        dark = float(rng.uniform(0.28, 0.58))
        for dy in range(-hh, hh + 1):
            yy = (cy + dy) % size
            w_y = 1.0 - abs(dy) / float(hh + 1)
            xs = (cx + np.arange(-hl, hl + 1)) % size
            w_x = 1.0 - np.abs(np.linspace(-1.0, 1.0, 2 * hl + 1)) ** 2
            alpha = np.clip(w_y * w_x * dark, 0.0, 0.88)[:, None]
            img[yy, xs] = img[yy, xs] * (1.0 - alpha) + np.array([38.0, 34.0, 30.0]) * alpha

    # Subtle grey diamond knots
    for _ in range(18):
        cy = int(rng.integers(0, size))
        cx = int(rng.integers(0, size))
        rw, rh = int(rng.integers(6, 15)), int(rng.integers(4, 10))
        for dy in range(-rh, rh + 1):
            for dx in range(-rw, rw + 1):
                d = abs(dx) / float(rw) + abs(dy) / float(rh)
                if d < 1.0:
                    yy, xx = (cy + dy) % size, (cx + dx) % size
                    k = (1.0 - d) * 0.72
                    img[yy, xx] = img[yy, xx] * (1.0 - k) + np.array([54.0, 49.0, 44.0]) * k

    rgba = np.empty((size, size, 4), dtype=np.uint8)
    rgba[:, :, :3] = np.clip(np.round(img), 0, 255).astype(np.uint8)
    rgba[:, :, 3] = 255
    return rgba


def _extract_cutout_leaf_rects(rgba_u8, cols=3, rows=2):
    """Detect non-empty individual leaf sub-rectangles from an ambientCG cutout sheet."""
    a = rgba_u8[:, :, 3]
    h, w = a.shape
    rects = []
    # Check 3x2 cells first (standard ambientCG LeafSet layout), shrink to tight bbox
    cw, ch = w // cols, h // rows
    for r in range(rows):
        for c in range(cols):
            y0, y1 = r * ch, (r + 1) * ch
            x0, x1 = c * cw, (c + 1) * cw
            sub = a[y0:y1, x0:x1] > 24
            ys, xs = np.nonzero(sub)
            if len(ys) < 32:
                continue
            pad = 4
            bx0 = max(x0, x0 + int(xs.min()) - pad)
            bx1 = min(x1, x0 + int(xs.max()) + pad + 1)
            by0 = max(y0, y0 + int(ys.min()) - pad)
            by1 = min(y1, y0 + int(ys.max()) + pad + 1)
            # UV in glTF/Blender v-up: v = 1 - y/h
            u0, u1 = bx0 / float(w), bx1 / float(w)
            v0, v1 = 1.0 - by1 / float(h), 1.0 - by0 / float(h)
            rects.append((u0, v0, u1, v1, (bx1 - bx0) / float(max(by1 - by0, 1))))
    return rects or [(0.02, 0.02, 0.98, 0.98, 1.0)]


def prepare_species_sources(preset, work_dir, tp_root):
    """Prepare bark PNG + foliage source RGBA sheets (and leaf UV rects) in work_dir."""
    os.makedirs(work_dir, exist_ok=True)
    tex = preset["textures"]
    sid = preset["species_id"]
    bark_src = tex["bark_source"]
    btint = tex.get("bark_tint", [1.0, 1.0, 1.0])

    if bark_src == "procedural-birch-bark":
        bark_u8 = _make_procedural_birch_bark(BARK_PX, seed=preset["seed"])
    elif bark_src == "procedural":
        col = np.array(btint, dtype=np.float32) * 255.0
        bark_u8 = np.zeros((64, 64, 4), dtype=np.uint8)
        bark_u8[:, :, :3] = np.clip(np.round(col), 0, 255).astype(np.uint8)
        bark_u8[:, :, 3] = 255
    else:
        fdir = os.path.join(tp_root, bark_src, "files")
        cand = next((os.path.join(fdir, n) for n in ("albedo_2k.png", "albedo_1k.png") if os.path.isfile(os.path.join(fdir, n))), None)
        if not cand:
            raise FileNotFoundError("Missing bark albedo for %s in %s" % (bark_src, fdir))
        raw = load_png_rgba_u8(cand, raw_bytes=True)
        bark_u8 = resize_rgba_u8(raw, BARK_PX, BARK_PX)
        if tuple(btint) != (1.0, 1.0, 1.0):
            f = bark_u8[:, :, :3].astype(np.float32)
            f[:, :, 0] *= btint[0]
            f[:, :, 1] *= btint[1]
            f[:, :, 2] *= btint[2]
            bark_u8[:, :, :3] = np.clip(np.round(f), 0, 255).astype(np.uint8)
        bark_u8[:, :, 3] = 255

    bark_path = os.path.join(work_dir, "%s_bark_base.png" % sid)
    write_png_rgba(bark_path, bark_u8)

    fol_sheets = []
    for i, fsrc in enumerate(tex["foliage_source"]):
        if fsrc.startswith("procedural"):
            continue
        fdir = os.path.join(tp_root, fsrc, "files")
        alb_p = os.path.join(fdir, "albedo_2k.png")
        op_p = os.path.join(fdir, "opacity_2k.png")
        if not os.path.isfile(alb_p) or not os.path.isfile(op_p):
            raise FileNotFoundError("Missing foliage files for %s in %s" % (fsrc, fdir))
        alb = resize_rgba_u8(load_png_rgba_u8(alb_p, raw_bytes=True), 1024, 1024)
        op = resize_rgba_u8(load_png_rgba_u8(op_p, raw_bytes=True), 1024, 1024)
        rgba = alb.copy()
        rgba[:, :, 3] = op[:, :, 0]
        rgba = bleed_rgba_u8(rgba, iters=6)
        out_p = os.path.join(work_dir, "%s_fol_%d.png" % (sid, i))
        write_png_rgba(out_p, rgba)
        cols = 4 if "foliage" in fsrc else 3
        rows = 2
        rects = _extract_cutout_leaf_rects(rgba, cols=cols, rows=rows)
        fol_sheets.append({"id": fsrc, "path": out_p, "rects": rects})

    return {"bark_path": bark_path, "bark_u8": bark_u8, "fol_sheets": fol_sheets}


def build_variant_c_bark_atlas(bark_u8, fol_atlas_u8, core_bg_rgb, seed):
    """Pack 1024x512 opaque _bark.png for Variant C: left=bark [0,0.5], right=opaque foliage mosaic [0.5,1.0]."""
    rng = np.random.default_rng(seed + 77)
    w = BARK_PX
    out = np.empty((w, w * 2, 4), dtype=np.uint8)
    out[:, :w] = bark_u8 if bark_u8.shape[:2] == (w, w) else resize_rgba_u8(bark_u8, w, w)

    # Right half: dense opaque composite of 16 foliage tiles over core_bg_rgb (0 alpha holes!)
    bg = np.zeros((w, w, 3), dtype=np.float32)
    bg[:, :, 0] = core_bg_rgb[0] * 255.0
    bg[:, :, 1] = core_bg_rgb[1] * 255.0
    bg[:, :, 2] = core_bg_rgb[2] * 255.0

    # Add subtle organic leaf-depth mottling to background
    yy, xx = np.mgrid[0:w, 0:w]
    mottle = 0.86 + 0.14 * np.sin(2.0 * math.pi * xx / 64.0) * np.cos(2.0 * math.pi * yy / 64.0)
    bg *= mottle[:, :, None]

    aw, ah = fol_atlas_u8.shape[1], fol_atlas_u8.shape[0]
    tp = aw // 4
    tiles = []
    for k in range(16):
        r, c = divmod(k, 4)
        t = fol_atlas_u8[r * tp:(r + 1) * tp, c * tp:(c + 1) * tp]
        if tp != 256:
            t = resize_rgba_u8(t, 256, 256)
        tiles.append(t)

    # Stamp 24 jittered tile layers over the 512x512 canvas (tiled seamlessly)
    # Suppress dark woody twig pixels in the core texture so it reads as soft shaded foliage interior
    bg_mean = np.array(core_bg_rgb, dtype=np.float32) * 255.0
    for layer in range(24):
        t = tiles[int(rng.integers(0, len(tiles)))].copy()
        rot = int(rng.integers(0, 4))
        if rot:
            t = np.rot90(t, rot)
        ox = int(rng.integers(0, w))
        oy = int(rng.integers(0, w))
        # Tile 256x256 into 512x512 and roll
        full = np.tile(t, (2, 2, 1))
        full = np.roll(np.roll(full, oy, axis=0), ox, axis=1)
        fg = full[:, :, :3].astype(np.float32)
        # Replace dark brown twig pixels (low green, low luminance) with shaded foliage green
        luma = fg.mean(axis=2)
        is_twig = (luma < 85.0) & (fg[:, :, 1] <= fg[:, :, 0] * 1.15)
        fg[is_twig] = bg_mean * 1.15
        shade = 0.78 + 0.22 * (layer / 23.0)
        a = (full[:, :, 3:4].astype(np.float32) / 255.0)
        bg = fg * shade * a + bg * (1.0 - a)

    right = np.empty((w, w, 4), dtype=np.uint8)
    right[:, :, :3] = np.clip(np.round(bg), 0, 255).astype(np.uint8)
    right[:, :, 3] = 255
    out[:, w:] = right
    return out


# ---------------------------------------------------------------------------
# Cycles Tile Baking (3D twiglets, dense clusters, conifer shoots, grass/flowers)
# ---------------------------------------------------------------------------
def _make_twig_wood_mat(name, bark_path, tint=(0.65, 0.58, 0.50)):
    mat = bpy.data.materials.new(name)
    if mat.node_tree is None:
        mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    sh = nt.nodes.new("ShaderNodeEmission")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bv.load_image(bark_path, nc=False)
    mul = nt.nodes.new("ShaderNodeVectorMath")
    mul.operation = "MULTIPLY"
    nt.links.new(tex.outputs["Color"], mul.inputs[0])
    mul.inputs[1].default_value = tuple(tint)
    nt.links.new(mul.outputs[0], sh.inputs["Color"])
    nt.links.new(sh.outputs[0], out.inputs["Surface"])
    return mat


def _make_procedural_leaf_mat(name, base_rgb, tip_rgb, ao_dist=0.14):
    """Flat-lit + local AO + gradient material for 3D needles / flower petals / grass blades."""
    mat = bpy.data.materials.new(name)
    if mat.node_tree is None:
        mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    sh = nt.nodes.new("ShaderNodeEmission")

    attr = nt.nodes.new("ShaderNodeAttribute")
    attr.attribute_name = "grad"
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    mix.inputs[6].default_value = (*base_rgb, 1.0)
    mix.inputs[7].default_value = (*tip_rgb, 1.0)
    nt.links.new(attr.outputs["Fac"], mix.inputs[0])

    ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
    ao.samples = 4
    ao.only_local = True
    ao.inputs["Distance"].default_value = ao_dist
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.clamp = True
    mr.inputs[3].default_value = 0.52
    mr.inputs[4].default_value = 1.05
    nt.links.new(ao.outputs["AO"], mr.inputs[0])

    mul = nt.nodes.new("ShaderNodeVectorMath")
    mul.operation = "MULTIPLY"
    nt.links.new(mix.outputs[2], mul.inputs[0])
    nt.links.new(mr.outputs[0], mul.inputs[1])
    nt.links.new(mul.outputs[0], sh.inputs["Color"])
    nt.links.new(sh.outputs[0], out.inputs["Surface"])
    return mat


def _add_bmesh_object(name, bm, mat):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    if mat is not None:
        me.materials.append(mat)
    return ob


def _bm_add_tapered_segment(bm, uv_layer, p0, p1, r0, r1, sides=5, u0=0.05, u1=0.45):
    v0 = Vector(p0)
    v1 = Vector(p1)
    d = v1 - v0
    if d.length < 1e-6:
        return
    z_ax = d.normalized()
    ref = Vector((0, 0, 1)) if abs(z_ax.z) < 0.9 else Vector((1, 0, 0))
    x_ax = z_ax.cross(ref).normalized()
    y_ax = z_ax.cross(x_ax).normalized()
    ring0, ring1 = [], []
    for i in range(sides + 1):
        a = 2.0 * math.pi * (i % sides) / float(sides)
        off = x_ax * math.cos(a) + y_ax * math.sin(a)
        ring0.append(bm.verts.new(v0 + off * r0))
        ring1.append(bm.verts.new(v1 + off * r1))
    for i in range(sides):
        f = bm.faces.new((ring0[i], ring0[i + 1], ring1[i + 1], ring1[i]))
        ua = u0 + (u1 - u0) * (i / float(sides))
        ub = u0 + (u1 - u0) * ((i + 1) / float(sides))
        uvs = ((ua, 0.0), (ub, 0.0), (ub, 1.0), (ua, 1.0))
        for loop, uv in zip(f.loops, uvs):
            loop[uv_layer].uv = uv


def _bm_add_uv_quad(bm, uv_layer, center, right, up, w, h, uv_rect):
    c = Vector(center)
    rx = Vector(right) * (w * 0.5)
    ry = Vector(up) * (h * 0.5)
    pts = [c - rx - ry, c + rx - ry, c + rx + ry, c - rx + ry]
    verts = [bm.verts.new(p) for p in pts]
    f = bm.faces.new(verts)
    u0, v0, u1, v1 = uv_rect
    for loop, uv in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
        loop[uv_layer].uv = uv


def _build_broadleaf_twiglet_bm(twig_bm, twig_uv, leaf_bm, leaf_uv, leaf_rects, origin, forward, scale, n_leaves, rng):
    """Add a 3D woody twiglet with individual cropped cutout leaves along it (Blender space)."""
    fwd = Vector(forward).normalized()
    ref = Vector((0, 0, 1)) if abs(fwd.z) < 0.9 else Vector((1, 0, 0))
    side = fwd.cross(ref).normalized()
    up = side.cross(fwd).normalized()

    p_start = Vector(origin)
    p_mid = p_start + fwd * (scale * 0.45) + side * (scale * float(rng.uniform(-0.08, 0.08)))
    p_end = p_start + fwd * scale + up * (scale * float(rng.uniform(-0.06, 0.10)))
    _bm_add_tapered_segment(twig_bm, twig_uv, p_start, p_mid, scale * 0.022, scale * 0.015, sides=4)
    _bm_add_tapered_segment(twig_bm, twig_uv, p_mid, p_end, scale * 0.015, scale * 0.008, sides=4)

    for k in range(n_leaves):
        t = 0.22 + 0.78 * (k / max(n_leaves - 1, 1))
        base = p_start.lerp(p_mid, t * 2.0) if t < 0.5 else p_mid.lerp(p_end, (t - 0.5) * 2.0)
        ang = k * 2.39996 + float(rng.uniform(-0.35, 0.35))
        radial = (side * math.cos(ang) + up * math.sin(ang)).normalized()
        ldir = (fwd * 0.55 + radial * 0.85 + up * float(rng.uniform(-0.2, 0.25))).normalized()
        lu = ldir.cross(Vector((0, -1, 0)) if abs(ldir.y) < 0.9 else Vector((1, 0, 0)))
        if lu.length < 1e-4:
            lu = side
        lu.normalize()
        lv = ldir
        rect = leaf_rects[int(rng.integers(0, len(leaf_rects)))]
        aspect = rect[4]
        lh = scale * float(rng.uniform(0.42, 0.62))
        lw = lh * aspect
        lcen = base + ldir * (lh * 0.48)
        _bm_add_uv_quad(leaf_bm, leaf_uv, lcen, lu, lv, lw, lh, rect[:4])


def _build_conifer_shoot_bm(twig_bm, twig_uv, needle_bm, grad_layer, origin, forward, scale, style, rng):
    """Add 3D spruce/pine/juniper woody shoot + radiating 3D needles (Blender space)."""
    fwd = Vector(forward).normalized()
    ref = Vector((0, 0, 1)) if abs(fwd.z) < 0.9 else Vector((1, 0, 0))
    side = fwd.cross(ref).normalized()
    up = side.cross(fwd).normalized()

    p0 = Vector(origin)
    p1 = p0 + fwd * scale
    _bm_add_tapered_segment(twig_bm, twig_uv, p0, p1, scale * 0.028, scale * 0.012, sides=4)

    if style == "conifer_spruce":
        n_needles = 84
        n_len = scale * 0.27
        n_w = scale * 0.036
        cone_cos = 0.50
    elif style == "conifer_pine":
        n_needles = 56
        n_len = scale * 0.46
        n_w = scale * 0.028
        cone_cos = 0.65
    else:  # conifer_juniper
        n_needles = 72
        n_len = scale * 0.25
        n_w = scale * 0.038
        cone_cos = 0.46

    for k in range(n_needles):
        t = 0.12 + 0.88 * (k / max(n_needles - 1, 1)) if style != "conifer_pine" else 0.45 + 0.55 * (k / max(n_needles - 1, 1))
        base = p0.lerp(p1, t)
        ang = k * 2.39996 + float(rng.uniform(-0.2, 0.2))
        rad = (side * math.cos(ang) + up * math.sin(ang)).normalized()
        ndir = (fwd * cone_cos + rad * math.sqrt(max(0.05, 1.0 - cone_cos * cone_cos))).normalized()
        nperp = ndir.cross(Vector((0, -1, 0)) if abs(ndir.y) < 0.9 else Vector((1, 0, 0))).normalized()
        len_k = n_len * float(rng.uniform(0.78, 1.18))
        vb0 = needle_bm.verts.new(base - nperp * (n_w * 0.5))
        vb1 = needle_bm.verts.new(base + nperp * (n_w * 0.5))
        vt = needle_bm.verts.new(base + ndir * len_k)
        f = needle_bm.faces.new((vb0, vb1, vt))
        for i_v, v in enumerate(f.verts):
            f.loops[i_v][grad_layer] = 0.0 if i_v < 2 else 1.0


def _build_3d_grass_blade_bm(bm, grad_layer, base_pt, ang, height, width, bend, rng):
    """Add a 3-segment curved tapered 3D grass blade into bmesh."""
    bx, by, bz = base_pt
    ca, sa = math.cos(ang), math.sin(ang)
    rx, ry = -sa, ca  # blade width axis
    segs = 3
    prev_pair = None
    for s in range(segs + 1):
        t = s / float(segs)
        arch = (t * t) * bend * height
        z = bz + height * (t - 0.14 * (t ** 2.4) * bend)
        x = bx + ca * arch
        y = by + sa * arch
        w = width * (1.0 - 0.88 * (t ** 1.1))
        if s < segs:
            vL = bm.verts.new((x - rx * w * 0.5, y - ry * w * 0.5, z))
            vR = bm.verts.new((x + rx * w * 0.5, y + ry * w * 0.5, z))
            if prev_pair is not None:
                f = bm.faces.new((prev_pair[0], prev_pair[1], vR, vL))
                g0, g1 = (s - 1) / float(segs), t
                for lp, g in zip(f.loops, (g0, g0, g1, g1)):
                    lp[grad_layer] = g
            prev_pair = (vL, vR)
        else:
            vT = bm.verts.new((x, y, z))
            f = bm.faces.new((prev_pair[0], prev_pair[1], vT))
            g0 = (s - 1) / float(segs)
            for lp, g in zip(f.loops, (g0, g0, 1.0)):
                lp[grad_layer] = g


def _build_3d_flower_bm(stem_bm, stem_grad, petal_bm, petal_grad, center_bm, center_grad, base_pt, ang, height, rad, rng):
    """Add a 3D wildflower stalk + 5-petal head + center disc."""
    bx, by, bz = base_pt
    ca, sa = math.cos(ang), math.sin(ang)
    top = Vector((bx + ca * height * 0.18, by + sa * height * 0.18, bz + height))
    _build_3d_grass_blade_bm(stem_bm, stem_grad, base_pt, ang, height, rad * 0.22, 0.18, rng)
    n_petals = 5
    for p in range(n_petals):
        pa = 2.0 * math.pi * p / n_petals + float(rng.uniform(-0.1, 0.1))
        pdir = Vector((math.cos(pa), math.sin(pa), 0.22)).normalized()
        perp = Vector((-math.sin(pa), math.cos(pa), 0.0))
        v0 = petal_bm.verts.new(top + pdir * (rad * 0.18) - perp * (rad * 0.28))
        v1 = petal_bm.verts.new(top + pdir * (rad * 0.18) + perp * (rad * 0.28))
        v2 = petal_bm.verts.new(top + pdir * rad + perp * (rad * 0.34))
        v3 = petal_bm.verts.new(top + pdir * rad - perp * (rad * 0.34))
        f = petal_bm.faces.new((v0, v1, v2, v3))
        for lp, g in zip(f.loops, (0.0, 0.0, 1.0, 1.0)):
            lp[petal_grad] = g
    # Center bud/disc
    c0 = center_bm.verts.new(top + Vector((0, 0, rad * 0.16)))
    ring = []
    for k in range(6):
        ka = 2.0 * math.pi * k / 6.0
        ring.append(center_bm.verts.new(top + Vector((math.cos(ka) * rad * 0.32, math.sin(ka) * rad * 0.32, 0.04 * rad))))
    for k in range(6):
        f = center_bm.faces.new((ring[k], ring[(k + 1) % 6], c0))
        for lp, g in zip(f.loops, (0.2, 0.2, 1.0)):
            lp[center_grad] = g


def bake_tree_or_shrub_atlases(preset, prep, work_dir):
    """Render 16 twiglet tiles (Variant A) and 16 dense cluster tiles (Variant B/C) via Cycles CPU."""
    sid = preset["species_id"]
    style = preset["foliage_style"]
    ltype = style["leaf_type"]
    tint = tuple(style["tint"])
    seed = preset["seed"]
    rng = np.random.default_rng(seed + 11)

    bv.clear_objects()
    bv.reset_scene()
    sc = bpy.context.scene
    sc.cycles.samples = CYCLES_SAMPLES_TILE
    bv.setup_world(0.0)

    bark_mat = _make_twig_wood_mat("twig_bark", prep["bark_path"], tint=(0.62, 0.56, 0.50))
    leaf_mats = []
    for i, fs in enumerate(prep["fol_sheets"]):
        leaf_mats.append(bv.material("leaf_sheet_%d" % i, fs["path"], alpha=True, lit=False, ao_dist=0.18, ao_min=0.58))

    if ltype == "conifer_spruce":
        needle_mat = _make_procedural_leaf_mat("spruce_n", (0.06, 0.14, 0.05), (0.14, 0.28, 0.10), ao_dist=0.14)
    elif ltype == "conifer_pine":
        needle_mat = _make_procedural_leaf_mat("pine_n", (0.09, 0.17, 0.06), (0.22, 0.33, 0.12), ao_dist=0.16)
    elif ltype == "conifer_juniper":
        needle_mat = _make_procedural_leaf_mat("jun_n", (0.07, 0.16, 0.11), (0.17, 0.32, 0.22), ao_dist=0.14)
    else:
        needle_mat = None

    def _render_16_tiles(mode_label, n_twigs, ortho_scale):
        tdir = os.path.join(work_dir, "tiles_%s" % mode_label)
        os.makedirs(tdir, exist_ok=True)
        paths = []
        for k in range(16):
            bv.clear_objs_only()
            twig_bm = bmesh.new()
            twig_uv = twig_bm.loops.layers.uv.new("UV")

            if ltype == "broadleaf_cutout":
                fs_idx = k % len(prep["fol_sheets"])
                fs = prep["fol_sheets"][fs_idx]
                l_bm = bmesh.new()
                l_uv = l_bm.loops.layers.uv.new("UV")
                for tw in range(n_twigs):
                    if n_twigs == 1:
                        orig = (-0.22, 0.0, -0.16)
                        fwd = (0.76, float(rng.uniform(-0.15, 0.15)), 0.56)
                        sc_tw = 0.72
                        n_lf = style["twig_leaves_per_tile"]
                    else:
                        ox = float(rng.uniform(-0.34, 0.34))
                        oz = float(rng.uniform(-0.34, 0.34))
                        oy = float(rng.uniform(-0.12, 0.12))
                        ang = float(rng.uniform(0, 2.0 * math.pi))
                        orig = (ox - 0.16 * math.cos(ang), oy, oz - 0.16 * math.sin(ang))
                        fwd = (math.cos(ang), float(rng.uniform(-0.25, 0.25)), math.sin(ang))
                        sc_tw = float(rng.uniform(0.30, 0.44))
                        n_lf = max(4, style["twig_leaves_per_tile"] - 1)
                    _build_broadleaf_twiglet_bm(twig_bm, twig_uv, l_bm, l_uv, fs["rects"], orig, fwd, sc_tw, n_lf, rng)
                _add_bmesh_object("twigs_%d" % k, twig_bm, bark_mat)
                _add_bmesh_object("leaves_%d" % k, l_bm, leaf_mats[fs_idx])
            else:
                n_bm = bmesh.new()
                n_grad = n_bm.loops.layers.float.new("grad")
                for tw in range(n_twigs):
                    if n_twigs == 1:
                        orig = (-0.30, 0.0, -0.16)
                        fwd = (0.82, 0.0, 0.42)
                        sc_tw = 0.68
                    else:
                        ox = float(rng.uniform(-0.34, 0.34))
                        oz = float(rng.uniform(-0.34, 0.34))
                        oy = float(rng.uniform(-0.10, 0.10))
                        ang = float(rng.uniform(0, 2.0 * math.pi))
                        orig = (ox - 0.16 * math.cos(ang), oy, oz - 0.16 * math.sin(ang))
                        fwd = (math.cos(ang), float(rng.uniform(-0.2, 0.2)), math.sin(ang))
                        sc_tw = float(rng.uniform(0.32, 0.48))
                    _build_conifer_shoot_bm(twig_bm, twig_uv, n_bm, n_grad, orig, fwd, sc_tw, ltype, rng)
                _add_bmesh_object("twigs_%d" % k, twig_bm, bark_mat)
                _add_bmesh_object("needles_%d" % k, n_bm, needle_mat)

            cam = bv.ortho_camera((0.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0), ortho_scale, TILE_PX)
            tp = os.path.join(tdir, "tile_%02d.png" % k)
            bv.render_png(tp, TILE_PX, TILE_PX)
            bpy.data.objects.remove(cam, do_unlink=True)
            paths.append(tp)
        return compose_atlas_u8(paths, 4, 4, TILE_PX, bleed=True, tint=tint)

    atlas_a_u8 = _render_16_tiles("A", 1, 0.92)
    atlas_b_u8 = _render_16_tiles("B", style["cluster_twigs_per_tile"], 1.18)
    log(sid, "baked 4x4 atlases A (cov %.2f) and B (cov %.2f)" % (alpha_coverage(atlas_a_u8), alpha_coverage(atlas_b_u8)))
    return atlas_a_u8, atlas_b_u8


def bake_grass_atlas_a(preset, prep, work_dir):
    """Render 8 lush orthographic grass/wildflower tuft tiles (4x2 = 1024x512) for Grass A."""
    sid = preset["species_id"]
    style = preset["foliage_style"]
    rng = np.random.default_rng(preset["seed"] + 31)

    bv.clear_objects()
    bv.reset_scene()
    sc = bpy.context.scene
    sc.cycles.samples = CYCLES_SAMPLES_TILE
    bv.setup_world(0.0)

    blade_mat = _make_procedural_leaf_mat("g_blade", style["base_rgb"], style["tip_rgb"], ao_dist=0.12)
    stem_mat = _make_procedural_leaf_mat("g_stem", (0.14, 0.25, 0.07), (0.28, 0.44, 0.14), ao_dist=0.10)
    has_flowers = style["leaf_type"] == "grass_flowers"
    petal_mats = []
    if has_flowers:
        for i, rgb in enumerate(style["flower_palette"]):
            dark = tuple(max(0.0, c * 0.72) for c in rgb)
            petal_mats.append(_make_procedural_leaf_mat("petal_%d" % i, dark, tuple(rgb), ao_dist=0.06))
        center_mat = _make_procedural_leaf_mat("f_center", (0.62, 0.42, 0.04), (0.94, 0.78, 0.12), ao_dist=0.05)

    tdir = os.path.join(work_dir, "grass_tiles_A")
    os.makedirs(tdir, exist_ok=True)
    paths = []
    n_blades = 34 if sid != "grass_short" else 42
    for k in range(8):
        bv.clear_objs_only()
        bm = bmesh.new()
        grad = bm.loops.layers.float.new("grad")
        for b in range(n_blades):
            bx = float(rng.uniform(-0.26, 0.26))
            by = float(rng.uniform(-0.14, 0.14))
            ang = 0.0 if bx >= 0 else math.pi
            ang += float(rng.uniform(-0.45, 0.45))
            bh = float(rng.uniform(0.55, 0.92))
            bw = 0.042 if sid == "grass_short" else 0.036
            bend = float(rng.uniform(0.18, 0.55)) if sid != "grass_short" else float(rng.uniform(0.08, 0.25))
            _build_3d_grass_blade_bm(bm, grad, (bx, by, 0.0), ang, bh, bw, bend, rng)
        _add_bmesh_object("grass_blades_%d" % k, bm, blade_mat)

        if has_flowers:
            s_bm = bmesh.new()
            s_grad = s_bm.loops.layers.float.new("grad")
            c_bm = bmesh.new()
            c_grad = c_bm.loops.layers.float.new("grad")
            p_bms = [(bmesh.new(), None) for _ in petal_mats]
            p_bms = [(pb, pb.loops.layers.float.new("grad")) for pb, _ in p_bms]
            for fl in range(5):
                fx = float(rng.uniform(-0.24, 0.24))
                fy = float(rng.uniform(-0.10, 0.10))
                fang = float(rng.uniform(-0.4, 0.4)) + (0.0 if fx >= 0 else math.pi)
                fh = float(rng.uniform(0.62, 0.96))
                fr = float(rng.uniform(0.055, 0.085))
                pi = (k + fl) % len(petal_mats)
                _build_3d_flower_bm(s_bm, s_grad, p_bms[pi][0], p_bms[pi][1], c_bm, c_grad, (fx, fy, 0.0), fang, fh, fr, rng)
            _add_bmesh_object("f_stems_%d" % k, s_bm, stem_mat)
            _add_bmesh_object("f_centers_%d" % k, c_bm, center_mat)
            for pi, (pb, _) in enumerate(p_bms):
                _add_bmesh_object("f_petals_%d_%d" % (k, pi), pb, petal_mats[pi])

        cam = bv.ortho_camera((0.0, 0.0, 0.48), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0), 1.04, TILE_PX)
        tp = os.path.join(tdir, "tile_%02d.png" % k)
        bv.render_png(tp, TILE_PX, TILE_PX)
        bpy.data.objects.remove(cam, do_unlink=True)
        paths.append(tp)

    atlas = compose_atlas_u8(paths, 4, 2, TILE_PX, bleed=True, tint=tuple(style["tint"]))
    log(sid, "grass A atlas cov=%.3f" % alpha_coverage(atlas))
    return atlas


def make_grass_atlas_g(preset):
    """Build 1024x512 100%-opaque (alpha=255) 4x2 blade+flower atlas for real-geometry Grass G."""
    style = preset["foliage_style"]
    tw, th = TILE_PX, TILE_PX
    w, h = 4 * tw, 2 * th
    atlas = np.empty((h, w, 4), dtype=np.uint8)
    base = np.array(style["base_rgb"], dtype=np.float32) * 255.0
    tip = np.array(style["tip_rgb"], dtype=np.float32) * 255.0
    tint = np.array(style["tint"], dtype=np.float32)
    base *= tint
    tip *= tint

    rng = np.random.default_rng(preset["seed"] + 43)
    for k in range(8):
        r, c = divmod(k, 4)
        # Vertical gradient bottom (root) -> top (tip) with fine longitudinal blade veins
        v = np.linspace(1.0, 0.0, th)[:, None]  # top row is v=1 (tip), bottom row is v=0 (root)
        u = np.linspace(0.0, 1.0, tw)[None, :]
        vein = 0.90 + 0.10 * np.sin(u * 2.0 * math.pi * 18.0 + k * 0.7)
        tile_rgb = (base[None, None, :] * (1.0 - v[:, :, None]) + tip[None, None, :] * v[:, :, None]) * vein[:, :, None]
        noise = rng.normal(0.0, 4.0, (th, tw, 1))
        tile_rgb = np.clip(np.round(tile_rgb + noise), 0, 255).astype(np.uint8)
        if style["leaf_type"] == "grass_flowers":
            # Right 25% of tile holds flower petal palette bands for 3D flower heads
            pal = style["flower_palette"]
            fx0 = int(tw * 0.75)
            band_h = th // len(pal)
            for pi, rgb in enumerate(pal):
                y0 = pi * band_h
                y1 = th if pi == len(pal) - 1 else (pi + 1) * band_h
                col = np.clip(np.round(np.array(rgb) * 255.0), 0, 255).astype(np.uint8)
                tile_rgb[y0:y1, fx0:] = col
        atlas[r * th:(r + 1) * th, c * tw:(c + 1) * tw, :3] = tile_rgb
        atlas[r * th:(r + 1) * th, c * tw:(c + 1) * tw, 3] = 255
    return atlas


# ---------------------------------------------------------------------------
# Procedural Tree & Shrub Skeleton + Crown Generator (glTF space: Y up)
# ---------------------------------------------------------------------------
def _append_tube(pos_l, nor_l, uv_l, idx_l, pts, radii, sides=7, u_range=(0.02, 0.48), v_scale=0.5):
    """Append a tapered smooth tubular branch in glTF space (CCW outward) with seam-split UVs inside u_range."""
    if len(pts) < 2:
        return
    base = len(pos_l)
    u0, u1 = u_range
    v_acc = 0.0
    prev_t = None
    prev_n = None
    for s, (p, r) in enumerate(zip(pts, radii)):
        if s == 0:
            t = pts[1] - pts[0]
        elif s == len(pts) - 1:
            t = pts[-1] - pts[-2]
        else:
            t = pts[s + 1] - pts[s - 1]
        tl = np.linalg.norm(t)
        t = t / tl if tl > 1e-6 else np.array([0.0, 1.0, 0.0])
        if s > 0:
            v_acc += float(np.linalg.norm(pts[s] - pts[s - 1])) * v_scale
        if prev_n is None:
            ref = np.array([1.0, 0.0, 0.0]) if abs(t[0]) < 0.8 else np.array([0.0, 0.0, 1.0])
            n1 = np.cross(t, ref)
            n1 /= np.linalg.norm(n1)
        else:
            # Parallel transport
            n1 = prev_n - t * np.dot(prev_n, t)
            nl = np.linalg.norm(n1)
            n1 = n1 / nl if nl > 1e-6 else prev_n
        n2 = np.cross(t, n1)
        prev_t, prev_n = t, n1
        for i in range(sides + 1):
            a = 2.0 * math.pi * (i % sides) / float(sides)
            normal = n1 * math.cos(a) + n2 * math.sin(a)
            pos_l.append((p + normal * r).astype(np.float32))
            nor_l.append(normal.astype(np.float32))
            u = u0 + (u1 - u0) * (i / float(sides))
            # glTF uv (v top-down -> make_nrm flips 1-v)
            uv_l.append(np.array([u, 1.0 - v_acc], dtype=np.float32))
    stride = sides + 1
    for s in range(len(pts) - 1):
        for i in range(sides):
            a0 = base + s * stride + i
            a1 = a0 + 1
            b0 = a0 + stride
            b1 = b0 + 1
            # CCW outward when t points upward (+Y) and n1 x n2 = -t? Wait: n2 = t x n1 -> (n1, n2, t) is right-handed!
            # Wait: around +t, from i to i+1 goes from n1 toward n2, so (a0 -> b0 -> a1) has (b0-a0)x(a1-a0) = t x (n2-n1) = outward!
            idx_l.append([a0, b0, a1])
            idx_l.append([a1, b0, b1])


def _sample_polyline(pts, n_out=6):
    arr = np.asarray(pts, dtype=np.float64)
    if len(arr) == n_out:
        return arr
    ts = np.linspace(0.0, 1.0, len(arr))
    to = np.linspace(0.0, 1.0, n_out)
    return np.stack([np.interp(to, ts, arr[:, c]) for c in range(3)], axis=1)


def generate_wood_and_crown(preset):
    """Build detailed wood skeleton mesh + twig cloud + crown lobe descriptors in glTF space."""
    rng = np.random.default_rng(preset["seed"])
    dims = preset["dimensions"]
    H = float(dims["height_m"])
    R = float(dims["crown_radius_m"])
    cbase = float(dims["crown_base_m"])
    shape = preset["crown_shape"]
    sk = preset["skeleton"]

    pos_l, nor_l, uv_l, idx_l = [], [], [], []
    twig_pts = []
    twig_dirs = []
    crown_lobes = []  # (center_xyz, rx, ry, rz) for Variant C opaque core

    def _add_branch(pts, r0, r1, sides, n_segs=6):
        p = _sample_polyline(pts, n_segs)
        rs = np.linspace(r0, r1, n_segs)
        _append_tube(pos_l, nor_l, uv_l, idx_l, p, rs, sides=sides)
        return p

    if shape == "broad_dome":
        # Oak: stout trunk splitting at ~0.28H into 6 gnarled wide limbs + forks
        r_tr = sk["trunk_radius_m"]
        split_y = cbase * 1.05
        trunk_pts = [
            [0.0, 0.0, 0.0],
            [float(rng.uniform(-0.15, 0.15)), split_y * 0.35, float(rng.uniform(-0.15, 0.15))],
            [float(rng.uniform(-0.22, 0.22)), split_y * 0.72, float(rng.uniform(-0.22, 0.22))],
            [0.0, split_y, 0.0],
        ]
        _add_branch(trunk_pts, r_tr, r_tr * 0.58, sides=8, n_segs=7)
        n_limbs = sk["primary_limbs"]
        for li in range(n_limbs):
            az = 2.0 * math.pi * li / n_limbs + float(rng.uniform(-0.22, 0.22))
            elev = 0.55 if li % 2 == 0 else 0.85
            if li == 0:
                elev = 1.15
            dx, dz = math.cos(az), math.sin(az)
            len_l = R * float(rng.uniform(0.75, 0.98))
            p0 = np.array([0.0, split_y * float(rng.uniform(0.88, 1.0)), 0.0])
            p1 = p0 + np.array([dx * len_l * 0.45, len_l * 0.45 * elev, dz * len_l * 0.45])
            p2 = p0 + np.array([dx * len_l * 0.88, len_l * 0.78 * elev + 1.2, dz * len_l * 0.88])
            p2[1] = min(p2[1], H * 0.88)
            _add_branch([p0, p1, p2], r_tr * 0.42, r_tr * 0.12, sides=6, n_segs=6)
            crown_lobes.append((p2.copy(), R * 0.42, (H - cbase) * 0.32, R * 0.42))
            # Secondary branches + twig cloud around limb
            for si in range(sk["secondary_per_limb"]):
                t_at = 0.38 + 0.55 * (si / max(sk["secondary_per_limb"] - 1, 1))
                sp0 = p0 * (1 - t_at) + p2 * t_at
                saz = az + float(rng.uniform(-1.05, 1.05))
                s_len = R * float(rng.uniform(0.28, 0.48))
                sp1 = sp0 + np.array([math.cos(saz) * s_len, float(rng.uniform(0.6, 2.2)), math.sin(saz) * s_len])
                sp1[1] = min(sp1[1], H - 0.6)
                _add_branch([sp0, sp1], r_tr * 0.14, r_tr * 0.04, sides=4, n_segs=4)
                for _ in range(72):
                    off = rng.normal(0.0, 1.0, 3)
                    off = off / max(np.linalg.norm(off), 1e-4) * (float(rng.uniform(0.2, 1.8)))
                    tp = sp1 + off
                    tp[1] = max(cbase, min(H, tp[1]))
                    twig_pts.append(tp)
                    twig_dirs.append((tp - p0) / max(np.linalg.norm(tp - p0), 1e-4))
        # Central crown dome lobe
        crown_lobes.append((np.array([0.0, cbase + (H - cbase) * 0.58, 0.0]), R * 0.64, (H - cbase) * 0.44, R * 0.64))

    elif shape == "slender_oval":
        # Birch: slender sinuous trunk to ~0.92H with drooping airy side branches
        r_tr = sk["trunk_radius_m"]
        trunk_pts = []
        for s in range(9):
            t = s / 8.0
            sx = 0.38 * math.sin(t * 3.8 + 0.4) * (1.0 - 0.4 * t)
            sz = 0.30 * math.cos(t * 3.1) * (1.0 - 0.4 * t)
            trunk_pts.append([sx, t * H * 0.94, sz])
        t_arr = _add_branch(trunk_pts, r_tr, r_tr * 0.10, sides=7, n_segs=9)
        n_limbs = sk["primary_limbs"]
        for li in range(n_limbs):
            frac = 0.32 + 0.60 * (li / max(n_limbs - 1, 1))
            idx_t = min(len(t_arr) - 1, int(frac * (len(t_arr) - 1)))
            p0 = t_arr[idx_t]
            az = li * 2.39996 + float(rng.uniform(-0.25, 0.25))
            # Oval crown envelope width
            env = math.sin(math.pi * ((frac - 0.25) / 0.72))
            len_l = R * max(0.35, env) * float(rng.uniform(0.75, 1.05))
            dx, dz = math.cos(az), math.sin(az)
            p1 = p0 + np.array([dx * len_l * 0.55, len_l * 0.42, dz * len_l * 0.55])
            p2 = p0 + np.array([dx * len_l, len_l * 0.15 - 0.45 * sk["droop"] * len_l, dz * len_l])
            _add_branch([p0, p1, p2], r_tr * 0.32 * (1.1 - 0.5 * frac), r_tr * 0.06, sides=5, n_segs=5)
            crown_lobes.append((p1 * 0.5 + p2 * 0.5, R * 0.45, 2.2, R * 0.45))
            for si in range(sk["secondary_per_limb"]):
                t_at = 0.35 + 0.62 * (si / max(sk["secondary_per_limb"] - 1, 1))
                sp0 = p0 * (1 - t_at) + p2 * t_at
                saz = az + float(rng.uniform(-0.9, 0.9))
                sp1 = sp0 + np.array([math.cos(saz) * 0.9, -0.75, math.sin(saz) * 0.9])
                _add_branch([sp0, sp1], r_tr * 0.09, r_tr * 0.025, sides=4, n_segs=3)
                for _ in range(52):
                    tp = sp1 + rng.normal(0.0, [0.65, 0.85, 0.65])
                    tp[1] = max(cbase, min(H, tp[1]))
                    twig_pts.append(tp)
                    twig_dirs.append(np.array([dx, -0.35, dz]))
        # Spire/top cluster
        for _ in range(180):
            tp = np.array([float(rng.normal(0, R * 0.35)), float(rng.uniform(H * 0.78, H)), float(rng.normal(0, R * 0.35))])
            twig_pts.append(tp)
            twig_dirs.append(np.array([0.0, 1.0, 0.0]))
        crown_lobes.append((np.array([0.0, H * 0.70, 0.0]), R * 0.52, H * 0.25, R * 0.52))

    elif shape == "dense_cone":
        # Spruce: straight spire trunk + 13 whorled branch tiers tapering linearly to top
        r_tr = sk["trunk_radius_m"]
        trunk_pts = [[0.0, t * H, 0.0] for t in np.linspace(0.0, 0.98, 10)]
        _add_branch(trunk_pts, r_tr, r_tr * 0.06, sides=7, n_segs=10)
        tiers = sk["whorl_tiers"]
        for ti in range(tiers):
            frac = ti / max(tiers - 1, 1)
            y = cbase + frac * (H - cbase - 1.2)
            tier_r = R * (1.0 - 0.86 * frac) * float(rng.uniform(0.92, 1.08))
            nb = max(3, int(round(sk["branches_per_whorl"] * (1.0 - 0.35 * frac))))
            for bi in range(nb):
                az = 2.0 * math.pi * bi / nb + ti * 0.65 + float(rng.uniform(-0.18, 0.18))
                dx, dz = math.cos(az), math.sin(az)
                p0 = np.array([0.0, y, 0.0])
                p1 = np.array([dx * tier_r * 0.55, y - tier_r * 0.16, dz * tier_r * 0.55])
                p2 = np.array([dx * tier_r, y - tier_r * 0.22 + 0.18, dz * tier_r])
                _add_branch([p0, p1, p2], r_tr * 0.24 * (1.0 - 0.6 * frac), r_tr * 0.04, sides=4, n_segs=4)
                n_tw = max(14, int(round(36 * (1.0 - 0.65 * frac))))
                for tw in range(n_tw):
                    tt = float(rng.uniform(0.25, 1.05))
                    spread = 0.28 * tier_r * tt
                    tp = p0.lerp(p2, min(tt, 1.0)) if hasattr(p0, "lerp") else (p0 * (1 - tt) + p2 * tt)
                    tp = tp + np.array([float(rng.normal(0, spread * 0.45)), float(rng.uniform(-0.45, 0.38)), float(rng.normal(0, spread * 0.45))])
                    tp[1] = max(cbase * 0.85, min(H, tp[1]))
                    twig_pts.append(tp)
                    twig_dirs.append(np.array([dx, -0.1, dz]))
        # Spire tip
        for _ in range(90):
            h_top = float(rng.uniform(H - 2.4, H))
            rr = max(0.08, (H - h_top) / 2.4 * 0.65)
            ang = float(rng.uniform(0, 2.0 * math.pi))
            twig_pts.append(np.array([rr * math.cos(ang), h_top, rr * math.sin(ang)]))
            twig_dirs.append(np.array([math.cos(ang), 0.4, math.sin(ang)]))
        # Conical overlapping tiered lobes for Variant C
        n_cl = preset["budgets"]["C"]["core_lobe_count"]
        for lc in range(n_cl):
            f0 = lc / float(n_cl)
            yc = cbase + f0 * (H - cbase) * 0.78 + (H - cbase) * 0.20
            rc = R * (1.0 - 0.62 * f0) * 0.92
            crown_lobes.append((np.array([0.0, yc, 0.0]), rc, (H - cbase) * 0.36, rc))

    elif shape == "flat_umbrella":
        # Scots pine: tall bare slightly sinuous trunk -> flat upper umbrella crown
        r_tr = sk["trunk_radius_m"]
        trunk_pts = []
        for s in range(8):
            t = s / 7.0
            trunk_pts.append([0.32 * math.sin(t * 2.5), t * cbase * 1.12, 0.24 * math.cos(t * 2.0)])
        t_arr = _add_branch(trunk_pts, r_tr, r_tr * 0.56, sides=8, n_segs=8)
        top_tr = t_arr[-1]
        n_limbs = sk["primary_limbs"]
        for li in range(n_limbs):
            az = 2.0 * math.pi * li / n_limbs + float(rng.uniform(-0.2, 0.2))
            dx, dz = math.cos(az), math.sin(az)
            len_l = R * float(rng.uniform(0.72, 0.98))
            p0 = top_tr - np.array([0.0, float(rng.uniform(0.0, 1.2)), 0.0])
            p1 = p0 + np.array([dx * len_l * 0.5, (H - cbase) * 0.45, dz * len_l * 0.5])
            p2 = p0 + np.array([dx * len_l, (H - cbase) * float(rng.uniform(0.62, 0.85)), dz * len_l])
            _add_branch([p0, p1, p2], r_tr * 0.36, r_tr * 0.11, sides=6, n_segs=5)
            crown_lobes.append((p2 + np.array([0.0, 0.4, 0.0]), R * 0.44, (H - cbase) * 0.26, R * 0.44))
            for si in range(sk["secondary_per_limb"]):
                t_at = 0.45 + 0.52 * (si / max(sk["secondary_per_limb"] - 1, 1))
                sp0 = p0 * (1 - t_at) + p2 * t_at
                saz = az + float(rng.uniform(-0.9, 0.9))
                sp1 = sp0 + np.array([math.cos(saz) * 1.1, float(rng.uniform(0.5, 1.4)), math.sin(saz) * 1.1])
                sp1[1] = min(sp1[1], H - 0.4)
                _add_branch([sp0, sp1], r_tr * 0.12, r_tr * 0.04, sides=4, n_segs=3)
                for _ in range(72):
                    tp = sp1 + np.array([float(rng.normal(0, 0.95)), float(rng.uniform(-0.8, 1.1)), float(rng.normal(0, 0.95))])
                    tp[1] = max(cbase, min(H, tp[1]))
                    twig_pts.append(tp)
                    twig_dirs.append(np.array([dx, 0.45, dz]))
        crown_lobes.append((np.array([0.0, H - (H - cbase) * 0.34, 0.0]), R * 0.72, (H - cbase) * 0.30, R * 0.72))

    elif shape == "rounded_multistem":
        # Hazel: 6 diverging stems from base + branching dome
        r_tr = sk["trunk_radius_m"]
        n_stems = sk["stem_count"]
        for si in range(n_stems):
            az = 2.0 * math.pi * si / n_stems + float(rng.uniform(-0.25, 0.25))
            dx, dz = math.cos(az), math.sin(az)
            lean = R * float(rng.uniform(0.45, 0.78))
            h_s = H * float(rng.uniform(0.75, 0.96))
            p0 = np.array([dx * 0.06, 0.0, dz * 0.06])
            p1 = np.array([dx * lean * 0.52, h_s * 0.52, dz * lean * 0.52])
            p2 = np.array([dx * lean, h_s, dz * lean])
            _add_branch([p0, p1, p2], r_tr, r_tr * 0.28, sides=5, n_segs=5)
            for bi in range(4):
                bt = 0.35 + 0.55 * (bi / 3.0)
                bp0 = p0 * (1 - bt) + p2 * bt
                baz = az + float(rng.uniform(-1.0, 1.0))
                bp1 = bp0 + np.array([math.cos(baz) * R * 0.42, H * 0.22, math.sin(baz) * R * 0.42])
                bp1[1] = min(bp1[1], H - 0.1)
                _add_branch([bp0, bp1], r_tr * 0.45, r_tr * 0.14, sides=4, n_segs=3)
                for _ in range(30):
                    tp = bp1 + rng.normal(0.0, [0.32, 0.26, 0.32])
                    tp[1] = max(cbase, min(H, tp[1]))
                    twig_pts.append(tp)
                    twig_dirs.append(tp / max(np.linalg.norm(tp), 1e-4))

    elif shape == "low_mound":
        # Low spreading juniper shrub
        r_tr = sk["trunk_radius_m"]
        n_stems = sk["stem_count"]
        for si in range(n_stems):
            az = 2.0 * math.pi * si / n_stems + float(rng.uniform(-0.25, 0.25))
            dx, dz = math.cos(az), math.sin(az)
            lean = R * float(rng.uniform(0.72, 0.98))
            h_s = H * float(rng.uniform(0.45, 0.85))
            p0 = np.array([0.0, 0.02, 0.0])
            p1 = np.array([dx * lean * 0.5, h_s * 0.72, dz * lean * 0.5])
            p2 = np.array([dx * lean, h_s * 0.65, dz * lean])
            _add_branch([p0, p1, p2], r_tr, r_tr * 0.25, sides=4, n_segs=4)
            for bi in range(4):
                bt = 0.25 + 0.65 * (bi / 3.0)
                bp0 = p0 * (1 - bt) + p2 * bt
                baz = az + float(rng.uniform(-0.9, 0.9))
                bp1 = bp0 + np.array([math.cos(baz) * 0.35, float(rng.uniform(0.08, 0.28)), math.sin(baz) * 0.35])
                bp1[1] = min(bp1[1], H - 0.05)
                _add_branch([bp0, bp1], r_tr * 0.4, r_tr * 0.12, sides=4, n_segs=3)
                for _ in range(25):
                    tp = bp1 + rng.normal(0.0, [0.22, 0.14, 0.22])
                    tp[1] = max(cbase, min(H, tp[1]))
                    twig_pts.append(tp)
                    twig_dirs.append(np.array([dx, 0.6, dz]))

    bpos = np.array(pos_l, dtype=np.float32)
    bnor = np.array(nor_l, dtype=np.float32)
    buv = np.array(uv_l, dtype=np.float32)
    bidx = np.array(idx_l, dtype=np.uint32)
    tpts = np.array(twig_pts, dtype=np.float32)
    tdirs = np.array(twig_dirs, dtype=np.float32)
    return (bpos, bnor, buv, bidx), tpts, tdirs, crown_lobes


# ---------------------------------------------------------------------------
# Variant A / B / C Tree & Shrub Builders
# ---------------------------------------------------------------------------
def _cards_from_centers(centers, dirs, card_size, atlas_px, rng, two_crossed=False):
    quads = []
    inset = 2.0 * atlas_px / 1024.0
    for k, (cen, dr) in enumerate(zip(centers, dirs)):
        slot = k % 16
        sz = float(card_size * rng.uniform(0.85, 1.15))
        n = np.asarray(dr, dtype=np.float64)
        n += rng.normal(0.0, 0.35, 3)
        nl = np.linalg.norm(n)
        n = n / nl if nl > 1e-6 else np.array([0.0, 1.0, 0.0])
        u, v, n = bv.card_frame(n, np.array([0.0, 1.0, 0.0]))
        quads.append(bv.quad(cen, u, v, n, sz, sz, bv.atlas_uv_rect(slot, 4, 4, inset, atlas_px, atlas_px)))
        if two_crossed:
            u2, v2, n2 = bv.frame_b(n, u)
            quads.append(bv.quad(cen, u2, v2, n2, sz, sz, bv.atlas_uv_rect((slot + 1) % 16, 4, 4, inset, atlas_px, atlas_px)))
    return bv.cat_quads(quads)


def _twig_cloud_mesh(tpts):
    """Create tiny 2-tri per twig diamond cloud so bake_vegetation.cluster_cells works out of the box."""
    pts = []
    idx = []
    for k, c in enumerate(tpts):
        b = 4 * k
        pts.extend([
            c + np.array([-0.05, 0.0, 0.0], np.float32),
            c + np.array([0.05, 0.0, 0.0], np.float32),
            c + np.array([0.0, 0.08, 0.0], np.float32),
            c + np.array([0.0, 0.0, 0.05], np.float32),
        ])
        idx.extend([[b, b + 1, b + 2], [b, b + 2, b + 3]])
    return np.array(pts, dtype=np.float32), np.array(idx, dtype=np.uint32)


def _decimate_bark_preserve_uv_half(bpos, buv, bidx, target_tris):
    p, u, i = bv.decimate(bpos, buv, bidx, target_tris, name="bark_dec", delimit=frozenset({"UV"}))
    # Clamp u into [0.02, 0.48] in case seam-crossing fallback was triggered
    u[:, 0] = np.clip(u[:, 0], 0.02, 0.48)
    return p, bv.vertex_normals(p, i), u, i


def _build_opaque_crown_core(lobes, target_tris, rng, is_cone=False, is_lod1=False):
    """Build closed outward-facing organic low-poly lobes mapped to right half [0.52, 0.98] of _bark.png."""
    all_p, all_n, all_u, all_i = [], [], [], []
    base_v = 0
    # Blender icosphere: subdivisions=1 -> 20 tris, subdivisions=2 -> 80 tris.
    # Use subd=2 (80 tris/lobe) so lobes are smooth & organic; on LOD1 use 1-2 representative lobes (~25% tris).
    if is_lod1:
        if is_cone:
            cen_mid = lobes[len(lobes) // 2][0]
            h_span = max(l[2] for l in lobes)
            r_max = max(l[1] for l in lobes)
            use_lobes = [(np.array([0.0, cen_mid[1], 0.0]), r_max * 0.95, h_span * 1.9, r_max * 0.95)]
        else:
            use_lobes = [lobes[-1], lobes[0]] if len(lobes) >= 2 else lobes
        subd = 2
        lod1_lobe_boost = 1.10
    else:
        use_lobes = lobes[-6:] if len(lobes) > 6 else lobes
        subd = 2
        lod1_lobe_boost = 1.0
    shrink = (0.72 if not is_cone else 0.78) * lod1_lobe_boost

    for li, (cen, rx, ry, rz) in enumerate(use_lobes):
        bm = bmesh.new()
        if is_cone:
            bmesh.ops.create_icosphere(bm, subdivisions=subd, radius=1.0)
            for v in bm.verts:
                if v.co.z > 0:
                    t = v.co.z
                    v.co.x *= (1.0 - 0.58 * t)
                    v.co.y *= (1.0 - 0.58 * t)
                else:
                    v.co.z *= 0.42
        else:
            bmesh.ops.create_icosphere(bm, subdivisions=subd, radius=1.0)
        bmesh.ops.triangulate(bm, faces=bm.faces)

        p_phase = float(rng.uniform(0, 6.28))
        amp = 0.08 if is_lod1 else 0.12
        for v in bm.verts:
            d = v.co.normalized()
            bump = 1.0 + amp * math.sin(d.x * 3.8 + p_phase) * math.cos(d.y * 3.4 - p_phase) + 0.06 * math.cos(d.z * 4.5 + li)
            v.co.x *= rx * shrink * bump
            v.co.y *= rz * shrink * bump
            v.co.z *= ry * shrink * bump
        for f in bm.faces:
            vs = f.verts
            pts_gl = [np.array([v.co.x + cen[0], v.co.z + cen[1], -v.co.y + cen[2]], dtype=np.float32) for v in vs]
            fn = np.cross(pts_gl[1] - pts_gl[0], pts_gl[2] - pts_gl[0])
            fnl = np.linalg.norm(fn)
            fn = (fn / fnl if fnl > 1e-6 else np.array([0.0, 1.0, 0.0])).astype(np.float32)
            mid = (pts_gl[0] + pts_gl[1] + pts_gl[2]) / 3.0 - cen
            if np.dot(fn, mid) < 0:
                pts_gl = [pts_gl[0], pts_gl[2], pts_gl[1]]
                fn = -fn
            for p_gl in pts_gl:
                rel = p_gl - cen
                ang = (math.atan2(rel[2], rel[0]) / (2.0 * math.pi)) % 1.0
                uu = 0.53 + 0.44 * abs(math.sin(ang * math.pi * 2.0))
                vv = 0.04 + 0.92 * np.clip(0.5 + 0.5 * (rel[1] / max(ry * shrink, 1e-3)), 0.0, 1.0)
                all_p.append(p_gl)
                all_n.append(fn)
                all_u.append(np.array([uu, 1.0 - vv], dtype=np.float32))
            all_i.append([base_v, base_v + 1, base_v + 2])
            base_v += 3
        bm.free()

    p = np.array(all_p, dtype=np.float32)
    n = np.array(all_n, dtype=np.float32)
    u = np.array(all_u, dtype=np.float32)
    ix = np.array(all_i, dtype=np.uint32)
    n = bv.vertex_normals(p, ix)
    return p, n, u, ix


def _card_area_m2(pos, idx):
    tri = pos[idx].astype(np.float64)
    return float(0.5 * np.linalg.norm(np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]), axis=1).sum())


def build_tree_or_shrub_variant(preset, variant, bark_u8, fol_atlas_u8, skel_data, out_dir):
    sid = preset["species_id"]
    kind = preset["kind"]
    name = "%s_%s" % (sid, variant)
    vdir = os.path.join(out_dir, name)
    os.makedirs(vdir, exist_ok=True)
    rng = np.random.default_rng(preset["seed"] + ord(variant) * 13)
    atlas_px = 4 * TILE_PX
    (bpos, bnor, buv, bidx), tpts, tdirs, lobes = skel_data
    bud = preset["budgets"][variant]
    ratio = float(bud["lod1_ratio"])

    fol_png = os.path.join(vdir, "%s_foliage.png" % name)
    write_png_rgba(fol_png, fol_atlas_u8)

    bark_png = os.path.join(vdir, "%s_bark.png" % name)
    if variant == "C":
        c_bark = build_variant_c_bark_atlas(bark_u8, fol_atlas_u8, preset["foliage_style"]["core_bg_rgb"], preset["seed"])
        write_png_rgba(bark_png, c_bark)
    else:
        write_png_rgba(bark_png, bark_u8)

    H = float(max(bpos[:, 1].max(), tpts[:, 1].max()))
    rmax = float(np.hypot(tpts[:, 0], tpts[:, 2]).max())

    parts_by_lod = {}
    meta_lod = {}
    for lod_name, scale_f in (("lod0", 1.0), ("lod1", ratio)):
        bp, bn, bu, bi = _decimate_bark_preserve_uv_half(bpos, buv, bidx, max(40, int(round(bud["bark_lod0_tris"] * scale_f))))
        if variant == "A":
            n_cards = int(round(bud["card_count_target"] * scale_f))
            # For LOD1, increase card size slightly so crown coverage stays consistent
            csz = float(bud["card_size_m"]) * (1.0 if lod_name == "lod0" else 1.75)
            sel = rng.choice(len(tpts), size=n_cards, replace=(len(tpts) < n_cards))
            cp, cn, cu, ci = _cards_from_centers(tpts[sel], tdirs[sel], csz, atlas_px, rng, two_crossed=False)
            slot0_tris = len(bi)
            core_tris = 0
            card_cnt = len(ci) // 2
            parts_by_lod[lod_name] = [
                (nrmesh.SLOT_BARK, bp, bn, bu, bi, bv.wind_weight(bp, H, rmax, False)),
                (nrmesh.SLOT_FOLIAGE, cp, cn, cu, ci, bv.wind_weight(cp, H, rmax, True)),
            ]
        elif variant == "B":
            c_pts, c_idx = _twig_cloud_mesh(tpts)
            starts = bv.twig_components(c_idx)
            n_cells = max(6, int(round(bud["cells_lod0"] * scale_f)))
            cl = bv.cluster_cells(c_pts, c_idx, starts, n_cells)
            actual_cells = len(cl["counts"])
            csz = float(bud["card_size_m"]) * (1.0 if lod_name == "lod0" else 1.65)
            rank = np.empty(actual_cells, dtype=np.int64)
            rank[np.argsort(cl["counts"])] = np.arange(actual_cells)
            NB = 8
            tile_of = np.minimum(NB - 1, rank * NB // max(len(rank), 1))
            cp, cn, cu, ci = bv.build_cards(cl, range(actual_cells), csz, tile_of, atlas_px)
            slot0_tris = len(bi)
            core_tris = 0
            card_cnt = len(ci) // 2
            parts_by_lod[lod_name] = [
                (nrmesh.SLOT_BARK, bp, bn, bu, bi, bv.wind_weight(bp, H, rmax, False)),
                (nrmesh.SLOT_FOLIAGE, cp, cn, cu, ci, bv.wind_weight(cp, H, rmax, True)),
            ]
        else:  # variant == "C"
            core_tgt = max(48, int(round(bud["core_tris_lod0"] * scale_f)))
            kp, kn, ku, ki = _build_opaque_crown_core(lobes, core_tgt, rng, is_cone=(preset["crown_shape"] == "dense_cone"), is_lod1=(lod_name == "lod1"))
            # Merge bark + opaque crown core into SLOT_BARK (0)
            m_pos = np.concatenate([bp, kp], axis=0)
            m_nor = np.concatenate([bn, kn], axis=0)
            m_uv = np.concatenate([bu, ku], axis=0)
            m_idx = np.concatenate([bi, ki + len(bp)], axis=0)
            m_wnd = np.concatenate([bv.wind_weight(bp, H, rmax, False), bv.wind_weight(kp, H, rmax, True) * 0.55], axis=0)
            # Silhouette fringe cards (<= 100): pick outermost twig points by radial distance from crown center
            ccen = np.mean([l[0] for l in lobes], axis=0)
            dists = np.linalg.norm(tpts - ccen, axis=1)
            outer_pool = np.argsort(-dists)[:max(len(tpts) // 3, 120)]
            n_fringe = max(8, int(round(bud["fringe_cards_lod0"] * scale_f)))
            sel = rng.choice(outer_pool, size=min(n_fringe, len(outer_pool)), replace=False)
            fsz = float(bud["fringe_size_m"]) * (1.0 if lod_name == "lod0" else 1.5)
            cp, cn, cu, ci = _cards_from_centers(tpts[sel], tdirs[sel], fsz, atlas_px, rng, two_crossed=False)
            slot0_tris = len(bi)
            core_tris = len(ki)
            card_cnt = len(ci) // 2
            parts_by_lod[lod_name] = [
                (nrmesh.SLOT_BARK, m_pos, m_nor, m_uv, m_idx, m_wnd),
                (nrmesh.SLOT_FOLIAGE, cp, cn, cu, ci, bv.wind_weight(cp, H, rmax, True)),
            ]

        nrm_path = os.path.join(vdir, "%s_%s.nrm" % (name, lod_name))
        mesh = bv.make_nrm(parts_by_lod[lod_name])
        nrmesh.write(nrm_path, mesh)
        meta_lod[lod_name] = {
            "file": os.path.basename(nrm_path),
            "tris": mesh.tri_count,
            "bark_tris": slot0_tris,
            "core_tris": core_tris,
            "foliage_tris": len(ci),
            "card_count": card_cnt,
            "card_area_m2": round(_card_area_m2(cp, ci), 2),
        }

    # Recompute exact bounds from LOD0 NRM1
    lod0_m = nrmesh.read(os.path.join(vdir, "%s_lod0.nrm" % name))
    b = lod0_m.bounds()
    H_real = float(b[4] - min(0.0, b[1]))
    R_real = float(max(abs(b[0]), abs(b[3]), abs(b[2]), abs(b[5])))

    # 8-view impostor (for BOTH trees and shrubs)
    imp_tiles_dir = os.path.join(WORK_DIR, name, "impostor_tiles")
    os.makedirs(imp_tiles_dir, exist_ok=True)
    S = max(H_real * 1.06, 2.0 * R_real * 1.06)
    bv.clear_objects()
    bv.reset_scene()
    bpy.context.scene.cycles.samples = CYCLES_SAMPLES_IMPOSTOR
    bv.setup_world(0.0)
    bv.lod_objects(os.path.join(vdir, "%s_lod0.nrm" % name), bark_png, fol_png, False, crown_ao_min=0.48)
    imp_paths = []
    for k in range(8):
        a = math.radians(k * 45.0)
        d = bv.to_bl(np.array([[-math.sin(a), 0.0, -math.cos(a)]], dtype=np.float32))[0]
        centre = bv.to_bl(np.array([[0.0, H_real * 0.5, 0.0]], dtype=np.float32))[0]
        cam = bv.ortho_camera(centre, d, (0, 0, 1), S, IMPOSTOR_TILE_PX)
        tp = os.path.join(imp_tiles_dir, "view_%d.png" % k)
        bv.render_png(tp, IMPOSTOR_TILE_PX, IMPOSTOR_TILE_PX)
        bpy.data.objects.remove(cam, do_unlink=True)
        imp_paths.append(tp)

    imp_atlas = compose_atlas_u8(imp_paths, 4, 2, IMPOSTOR_TILE_PX, bleed=True)
    imp_png = os.path.join(vdir, "%s_impostor.png" % name)
    write_png_rgba(imp_png, imp_atlas)
    imp_nrm = os.path.join(vdir, "%s_impostor.nrm" % name)
    _write_impostor_quad_nrm(imp_nrm, S, H_real * 0.5)

    stats = {
        "species": name,
        "species_id": sid,
        "kind": kind,
        "variant": variant,
        "tris_lod0": meta_lod["lod0"]["tris"],
        "tris_lod1": meta_lod["lod1"]["tris"],
        "lod1_ratio": round(meta_lod["lod1"]["tris"] / float(max(meta_lod["lod0"]["tris"], 1)), 4),
        "bark_tris_lod0": meta_lod["lod0"]["bark_tris"],
        "core_tris_lod0": meta_lod["lod0"]["core_tris"],
        "foliage_tris_lod0": meta_lod["lod0"]["foliage_tris"],
        "card_count_lod0": meta_lod["lod0"]["card_count"],
        "card_count_lod1": meta_lod["lod1"]["card_count"],
        "card_area_m2_lod0": meta_lod["lod0"]["card_area_m2"],
        "foliage_alpha_coverage": round(alpha_coverage(fol_atlas_u8), 4),
        "atlas_size": [atlas_px, atlas_px],
    }

    sidecar = _build_sidecar(
        name=name,
        sid=sid,
        kind=kind,
        variant=variant,
        height_m=H_real,
        radius_m=R_real,
        vdir=vdir,
        textures_source=preset["textures"],
        lods=[
            {"level": 0, "file": "%s_lod0.nrm" % name, "tris": meta_lod["lod0"]["tris"]},
            {"level": 1, "file": "%s_lod1.nrm" % name, "tris": meta_lod["lod1"]["tris"]},
        ],
        impostor={
            "albedo_only": True,
            "atlas": {"cols": 4, "rows": 2},
            "centre_y_m": round(H_real * 0.5, 3),
            "file": "%s_impostor.nrm" % name,
            "size_m": round(S, 3),
            "texture": "%s_impostor.png" % name,
            "view_azimuth_deg": "k * 45, camera looks along -(sin a, 0, cos a) in glTF space",
            "views": 8,
        },
        atlas_foliage={"cols": 4, "rows": 4, "tile_px": TILE_PX},
        stats=stats,
    )
    return sidecar, stats


def _write_impostor_quad_nrm(path, size_m, centre_y):
    s = size_m * 0.5
    pos = [-s, centre_y - s, 0, s, centre_y - s, 0, s, centre_y + s, 0, -s, centre_y + s, 0]
    nor = [0, 0, -1] * 4
    uv = [0, 0, 1, 0, 1, 1, 0, 1]
    col = [255, 255, 255, 0] * 4
    m = nrmesh.Mesh(pos, nor, uv, col, [0, 2, 1, 0, 3, 2], [(0, 6, nrmesh.SLOT_CARD)])
    nrmesh.write(path, m)


# ---------------------------------------------------------------------------
# Grass Variant A (alpha cards) & Variant G (real 3D blade geometry, no alpha)
# ---------------------------------------------------------------------------
def _real_grass_tuft_geom(preset, tuft_idx, w_m, h_m, rng, simplified=False):
    """Build real 3D curved grass blades (+ 3D flowers for meadow_flowers) in glTF space (<= 60 tris)."""
    bud = preset["budgets"]["G"]
    style = preset["foliage_style"]
    has_flowers = style["leaf_type"] == "grass_flowers"
    n_blades = bud["blades_per_tuft"] if not simplified else (7 if not has_flowers else 7)
    segs = 2 if not simplified else 1
    if bud.get("tris_per_blade", 3) >= 4 and not simplified and not has_flowers:
        segs = 2  # 3 tris if tip tri + 1 quad = 3 tris, or 2 quads = 4 tris? Wait: 1 quad (2 tris) + 1 tip tri = 3 tris!
    # 1 quad + 1 tip tri = 3 tris/blade; 2 quads + 0? Let's make segs=2 -> 1 quad + 1 tip = 3 tris, or 2 quads? 14*4 = 56 tris!
    tris_per_blade = 3 if (has_flowers or preset["species_id"] == "grass_short") else 4
    segs = tris_per_blade - 1  # segs=2 -> base quad (2) + tip tri (1) = 3 tris? Wait: (segs-1)*2 + 1!
    # Wait: if segs=2 -> (2-1)*2 + 1 = 3 tris; if segs=2.5? No: segs_quads=1 + tip=1 -> 3 tris; segs_quads=1 + tip=1 = 3; or 2 quads -> 4 tris (two stacked quads + degenerate/tip -> let's use 1 quad + 1 tri = 3 tris, or 1 base quad + 1 mid quad? No, tapered tip = 3 tris or 2-segment split + tip = 5 tris! Better: 3 tris per blade (base quad + tapered tip) = 14*3 = 42 tris or 18*3 = 54 tris!).

    pos_l, nor_l, uv_l, col_l, idx_l = [], [], [], [], []
    base_rgb = np.array(style["base_rgb"], dtype=np.float32) * np.array(style["tint"], dtype=np.float32)
    tip_rgb = np.array(style["tip_rgb"], dtype=np.float32) * np.array(style["tint"], dtype=np.float32)

    r, c = divmod(tuft_idx, 4)
    u0, v0, u1, v1 = bv.atlas_uv_rect(tuft_idx, 4, 2, inset_px=2.0, atlas_w=4 * TILE_PX, atlas_h=2 * TILE_PX)
    u_blade_max = u0 + (u1 - u0) * (0.72 if has_flowers else 0.96)

    for b in range(n_blades):
        az = 2.0 * math.pi * b / n_blades + float(rng.uniform(-0.25, 0.25))
        rad = float(rng.uniform(0.02, w_m * 0.44))
        bx, bz = rad * math.cos(az), rad * math.sin(az)
        bh = h_m * float(rng.uniform(0.68, 1.05))
        bw = max(0.008, w_m * 0.085)
        bend = float(rng.uniform(0.15, 0.48))
        ca, sa = math.cos(az), math.sin(az)
        rx, ry = -sa, ca  # horizontal width axis in glTF XZ

        # Base pair, mid pair (arch), tip vertex -> 3 tris per blade (or 5 if 2 quads + tip)
        p_bL = np.array([bx - rx * bw * 0.5, 0.0, bz - ry * bw * 0.5], np.float32)
        p_bR = np.array([bx + rx * bw * 0.5, 0.0, bz + ry * bw * 0.5], np.float32)
        arch1 = 0.28 * bend * bh
        p_mL = np.array([bx + ca * arch1 - rx * bw * 0.34, bh * 0.52, bz + sa * arch1 - ry * bw * 0.34], np.float32)
        p_mR = np.array([bx + ca * arch1 + rx * bw * 0.34, bh * 0.52, bz + sa * arch1 + ry * bw * 0.34], np.float32)
        arch2 = bend * bh
        p_t = np.array([bx + ca * arch2, bh * (1.0 - 0.10 * bend), bz + sa * arch2], np.float32)

        nrm = np.array([ca * 0.4, 0.9, sa * 0.4], np.float32)
        nrm /= np.linalg.norm(nrm)
        vb = len(pos_l)
        pos_l.extend([p_bL, p_bR, p_mL, p_mR, p_t])
        nor_l.extend([nrm] * 5)
        ua = u0 + (u_blade_max - u0) * (b / max(n_blades, 1))
        ub = u0 + (u_blade_max - u0) * ((b + 0.8) / max(n_blades, 1))
        um = 0.5 * (ua + ub)
        # glTF v top-down (1-v)
        uv_l.extend([
            [ua, 1.0 - v0], [ub, 1.0 - v0],
            [ua, 1.0 - (v0 + 0.5 * (v1 - v0))], [ub, 1.0 - (v0 + 0.5 * (v1 - v0))],
            [um, 1.0 - v1],
        ])
        c_base = list(np.clip(base_rgb, 0, 1)) + [0.02]
        c_mid = list(np.clip(0.5 * (base_rgb + tip_rgb), 0, 1)) + [0.45]
        c_tip = list(np.clip(tip_rgb, 0, 1)) + [1.0]
        col_l.extend([c_base, c_base, c_mid, c_mid, c_tip])
        idx_l.extend([[vb, vb + 1, vb + 3], [vb, vb + 3, vb + 2], [vb + 2, vb + 3, vb + 4]])

    if has_flowers:
        n_fl = bud.get("flowers_per_tuft", 4) if not simplified else 1
        pal = style["flower_palette"]
        uf0 = u0 + (u1 - u0) * 0.80
        uf1 = u0 + (u1 - u0) * 0.96
        for fl in range(n_fl):
            az = 2.0 * math.pi * fl / max(n_fl, 1) + float(rng.uniform(-0.3, 0.3))
            rad = float(rng.uniform(0.03, w_m * 0.36))
            fx, fz = rad * math.cos(az), rad * math.sin(az)
            fh = h_m * float(rng.uniform(0.74, 1.02))
            fr = h_m * 0.095
            # 2-tri slender stalk + 4-tri pyramid/cupped flower head = 6 tris total
            sw = 0.008
            rx, ry = -math.sin(az), math.cos(az)
            vb = len(pos_l)
            top = np.array([fx + math.cos(az) * 0.04, fh, fz + math.sin(az) * 0.04], np.float32)
            pos_l.extend([
                np.array([fx - rx * sw, 0.0, fz - ry * sw], np.float32),
                np.array([fx + rx * sw, 0.0, fz + ry * sw], np.float32),
                top + np.array([0, -0.01, 0], np.float32),
            ])
            nor_l.extend([[0, 1, 0]] * 3)
            uv_l.extend([[u0 + 0.02, 1.0 - v0], [u0 + 0.05, 1.0 - v0], [u0 + 0.035, 1.0 - (v0 + 0.5 * (v1 - v0))]])
            col_l.extend([list(np.clip(base_rgb, 0, 1)) + [0.02], list(np.clip(base_rgb, 0, 1)) + [0.02], list(np.clip(tip_rgb, 0, 1)) + [0.85]])
            idx_l.append([vb, vb + 1, vb + 2])

            pi = (tuft_idx + fl) % len(pal)
            p_rgb = list(pal[pi]) + [1.0]
            vf_band = v0 + (v1 - v0) * (1.0 - (pi + 0.5) / float(len(pal)))
            vc = len(pos_l)
            pos_l.append(top + np.array([0.0, -fr * 0.18, 0.0], np.float32))
            for k in range(5):
                ka = 2.0 * math.pi * k / 5.0
                pos_l.append(top + np.array([math.cos(ka) * fr, fr * 0.28, math.sin(ka) * fr], np.float32))
            nor_l.extend([[0, 1, 0]] * 6)
            uv_l.extend([[0.5 * (uf0 + uf1), 1.0 - vf_band]] * 6)
            col_l.extend([p_rgb] * 6)
            for k in range(5):
                idx_l.append([vc, vc + 1 + k, vc + 1 + ((k + 1) % 5)])

    return (
        np.array(pos_l, dtype=np.float32),
        np.array(nor_l, dtype=np.float32),
        np.array(uv_l, dtype=np.float32),
        np.array(idx_l, dtype=np.uint32),
        np.array(col_l, dtype=np.float32),
    )


def build_grass_variant(preset, variant, bark_u8, fol_atlas_u8, out_dir):
    sid = preset["species_id"]
    name = "%s_%s" % (sid, variant)
    vdir = os.path.join(out_dir, name)
    os.makedirs(vdir, exist_ok=True)
    rng = np.random.default_rng(preset["seed"] + ord(variant) * 19)

    fol_png = os.path.join(vdir, "%s_foliage.png" % name)
    write_png_rgba(fol_png, fol_atlas_u8)
    bark_png = os.path.join(vdir, "%s_bark.png" % name)
    write_png_rgba(bark_png, bark_u8)

    H_target = float(preset["dimensions"]["height_m"])
    R_target = float(preset["dimensions"]["crown_radius_m"])
    aw, ah = 4 * TILE_PX, 2 * TILE_PX
    inset = 2.0 * TILE_PX / 256.0
    tufts_meta = []
    tuft_meshes = []

    for k in range(5):
        scale_t = 0.78 + 0.10 * k
        h_k = H_target * scale_t
        w_k = R_target * 2.0 * scale_t
        side_k = max(w_k, h_k) * 1.06
        if variant == "A":
            rect = bv.atlas_uv_rect(k, 4, 2, inset_px=inset, atlas_w=aw, atlas_h=ah)
            quads = []
            for a in (0.0, 60.0, 120.0):
                r = math.radians(a)
                u = np.array([math.cos(r), 0.0, -math.sin(r)], np.float32)
                n = np.array([math.sin(r), 0.0, math.cos(r)], np.float32)
                quads.append(bv.quad([0.0, side_k * 0.5, 0.0], u, np.array([0.0, 1.0, 0.0], np.float32), n, side_k, side_k, rect))
            cp, cn, cu, ci = bv.cat_quads(quads)
            wnd = np.clip(cp[:, 1] / max(side_k, 1e-4), 0.0, 1.0) ** 1.5
            m = bv.make_nrm([(nrmesh.SLOT_CARD, cp, cn, cu, ci, wnd)])
            area_k = _card_area_m2(cp, ci)
        else:  # variant == "G": real 3D blade geometry without alpha (<= 60 tris)
            gp, gn, gu, gi, gc = _real_grass_tuft_geom(preset, k, w_k, h_k, rng, simplified=False)
            m = bv.make_nrm([(nrmesh.SLOT_CARD, gp, gn, gu, gi, gc)])
            area_k = _card_area_m2(gp, gi)

        tfile = "%s_tuft%d.nrm" % (name, k)
        nrmesh.write(os.path.join(vdir, tfile), m)
        tuft_meshes.append((k, m, side_k, w_k, h_k, area_k))
        tufts_meta.append({
            "atlas_tile": {"col": k % 4, "row": k // 4},
            "card_side_m": round(side_k, 4),
            "file": tfile,
            "height_m": round(h_k, 4),
            "tris": m.tri_count,
            "tuft": k,
            "width_m": round(w_k, 4),
        })

    # Also build _lod0.nrm (representative multi-tuft patch) and _lod1.nrm (~25% tris)
    bud = preset["budgets"][variant]
    if variant == "A":
        offsets = [(-R_target * 0.6, -R_target * 0.6), (R_target * 0.6, -R_target * 0.5), (-R_target * 0.5, R_target * 0.6), (R_target * 0.6, R_target * 0.6)]
        parts0 = []
        for idx_o, (ox, oz) in enumerate(offsets):
            tk = idx_o % 5
            side_k = tuft_meshes[tk][2]
            rect = bv.atlas_uv_rect(tk, 4, 2, inset_px=inset, atlas_w=aw, atlas_h=ah)
            quads = []
            for a in (0.0, 60.0, 120.0):
                r = math.radians(a)
                u = np.array([math.cos(r), 0.0, -math.sin(r)], np.float32)
                n = np.array([math.sin(r), 0.0, math.cos(r)], np.float32)
                quads.append(bv.quad([ox, side_k * 0.5, oz], u, np.array([0.0, 1.0, 0.0], np.float32), n, side_k, side_k, rect))
            cp, cn, cu, ci = bv.cat_quads(quads)
            parts0.append((nrmesh.SLOT_CARD, cp, cn, cu, ci, np.clip(cp[:, 1] / max(side_k, 1e-4), 0.0, 1.0) ** 1.5))
        m_lod0 = bv.make_nrm(parts0)
        # LOD1: 1 tuft with 3 crossed quads = 6 tris (6 / 24 = 25%)
        rect = bv.atlas_uv_rect(2, 4, 2, inset_px=inset, atlas_w=aw, atlas_h=ah)
        side_l1 = tuft_meshes[2][2] * 1.45
        quads1 = []
        for a in (0.0, 60.0, 120.0):
            r = math.radians(a)
            u = np.array([math.cos(r), 0.0, -math.sin(r)], np.float32)
            n = np.array([math.sin(r), 0.0, math.cos(r)], np.float32)
            quads1.append(bv.quad([0.0, side_l1 * 0.5, 0.0], u, np.array([0.0, 1.0, 0.0], np.float32), n, side_l1, side_l1, rect))
        cp1, cn1, cu1, ci1 = bv.cat_quads(quads1)
        m_lod1 = bv.make_nrm([(nrmesh.SLOT_CARD, cp1, cn1, cu1, ci1, np.clip(cp1[:, 1] / max(side_l1, 1e-4), 0.0, 1.0) ** 1.5)])
        card_cnt0 = 12
        card_cnt1 = 3
        area_lod0 = sum(t[5] for t in tuft_meshes[:4])
    else:
        offsets = [(-R_target * 0.45, 0.0), (R_target * 0.45, 0.0)]
        parts0 = []
        area_lod0 = 0.0
        for idx_o, (ox, oz) in enumerate(offsets):
            gp, gn, gu, gi, gc = _real_grass_tuft_geom(preset, 2 + idx_o, R_target * 2.0, H_target, rng, simplified=False)
            gp[:, 0] += ox
            gp[:, 2] += oz
            parts0.append((nrmesh.SLOT_CARD, gp, gn, gu, gi, gc))
            area_lod0 += _card_area_m2(gp, gi)
        m_lod0 = bv.make_nrm(parts0)
        gp1, gn1, gu1, gi1, gc1 = _real_grass_tuft_geom(preset, 2, R_target * 2.3, H_target, rng, simplified=True)
        m_lod1 = bv.make_nrm([(nrmesh.SLOT_CARD, gp1, gn1, gu1, gi1, gc1)])
        card_cnt0 = 0
        card_cnt1 = 0

    nrmesh.write(os.path.join(vdir, "%s_lod0.nrm" % name), m_lod0)
    nrmesh.write(os.path.join(vdir, "%s_lod1.nrm" % name), m_lod1)

    H_real = max(t["height_m"] for t in tufts_meta)
    R_real = max(t["width_m"] for t in tufts_meta) * 0.5
    stats = {
        "species": name,
        "species_id": sid,
        "kind": "grass",
        "variant": variant,
        "tris_lod0": m_lod0.tri_count,
        "tris_lod1": m_lod1.tri_count,
        "tuft_tris_mean": round(sum(t["tris"] for t in tufts_meta) / 5.0, 1),
        "tuft_tris_max": max(t["tris"] for t in tufts_meta),
        "lod1_ratio": round(m_lod1.tri_count / float(max(m_lod0.tri_count, 1)), 4),
        "bark_tris_lod0": 0,
        "core_tris_lod0": 0,
        "foliage_tris_lod0": m_lod0.tri_count,
        "card_count_lod0": card_cnt0,
        "card_count_lod1": card_cnt1,
        "card_area_m2_lod0": round(area_lod0, 3),
        "foliage_alpha_coverage": round(alpha_coverage(fol_atlas_u8), 4),
        "atlas_size": [aw, ah],
    }
    sidecar = _build_sidecar(
        name=name,
        sid=sid,
        kind="grass",
        variant=variant,
        height_m=H_real,
        radius_m=R_real,
        vdir=vdir,
        textures_source=preset["textures"],
        lods=[
            {"level": 0, "file": "%s_lod0.nrm" % name, "tris": m_lod0.tri_count},
            {"level": 1, "file": "%s_lod1.nrm" % name, "tris": m_lod1.tri_count},
        ],
        tufts=tufts_meta,
        atlas={"file": "%s_foliage.png" % name, "cols": 4, "rows": 2},
        alpha_card=(False if variant == "G" else "cutout"),
        stats=stats,
    )
    return sidecar, stats


def _build_sidecar(name, sid, kind, variant, height_m, radius_m, vdir, textures_source, lods,
                   impostor=None, atlas_foliage=None, tufts=None, atlas=None, alpha_card="cutout", stats=None):
    files = {}
    for f in sorted(os.listdir(vdir)):
        if f == name + ".json":
            continue
        p = os.path.join(vdir, f)
        files[f] = {"sha256": sha256_file(p), "bytes": os.path.getsize(p)}
        if f.endswith(".nrm"):
            files[f]["tris"] = nrmesh.tri_count(p)
        elif f.endswith(".png"):
            im = load_png_rgba_u8(p, raw_bytes=True)
            files[f]["size"] = [int(im.shape[1]), int(im.shape[0])]
    sc = {
        "schema": "nightracer.mesh.v1.species",
        "species": name,
        "species_id": sid,
        "variant": variant,
        "kind": kind,
        "source_asset": "whatif-veg-lab",
        "height_m": round(height_m, 3),
        "radius_m": round(radius_m, 3),
        "coordinates": "Unity (left-handed, Y up), metres, pivot at the trunk base / ground, uv origin bottom-left",
        "wind": {"channel": "vertex colour alpha", "meaning": "0 at the base, 1 at leaf tips (bark: y^2 * 0.35)"},
        "materials": {
            "slot0_bark": {"texture": "%s_bark.png" % name, "alpha": False, "double_sided": False},
            "slot1_foliage": {"texture": "%s_foliage.png" % name, "alpha": alpha_card, "double_sided": True},
            "slot2_card": {"texture": "%s_foliage.png" % name, "alpha": alpha_card, "double_sided": True},
        },
        "lods": lods,
        "switch_distances_suggested": switch_distances(kind, height_m),
        "files": files,
        "textures_source": textures_source,
    }
    if impostor is not None:
        sc["impostor"] = impostor
    if atlas_foliage is not None:
        sc["atlas_foliage"] = atlas_foliage
    if tufts is not None:
        sc["tufts"] = tufts
    if atlas is not None:
        sc["atlas"] = atlas
    if stats is not None:
        sc["stats"] = stats
    out_json = os.path.join(vdir, "%s.json" % name)
    with open(out_json, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(sc, fh, indent=1, sort_keys=True)
        fh.write("\n")
    return sc


# ---------------------------------------------------------------------------
# Preview Sheet Renderer (variants side by side at 5m, 25m, 80m + impostor)
# ---------------------------------------------------------------------------
def _persp_camera(loc_bl, target_bl, lens_mm, sensor_w=36.0):
    cam = bpy.data.cameras.new("pcam")
    cam.type = "PERSP"
    cam.lens = lens_mm
    cam.sensor_width = sensor_w
    cam.clip_start = 0.05
    cam.clip_end = 400.0
    ob = bpy.data.objects.new("pcam", cam)
    bpy.context.scene.collection.objects.link(ob)
    ob.location = Vector(loc_bl)
    direction = (Vector(target_bl) - Vector(loc_bl)).normalized()
    ob.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.camera = ob
    return ob


def _spawn_grass_patch_for_preview(vdir, name, radius_m, height_m):
    """Spawn a 3x3 cluster of tufts around origin so grass is clearly readable at 5m, 25m, 80m."""
    fol_png = os.path.join(vdir, "%s_foliage.png" % name)
    bark_png = os.path.join(vdir, "%s_bark.png" % name)
    step = max(radius_m * 1.4, 0.12 if height_m < 0.2 else 0.36)
    for gx in (-1, 0, 1):
        for gz in (-1, 0, 1):
            tk = ((gx + 1) * 3 + (gz + 1)) % 5
            bv.lod_objects(os.path.join(vdir, "%s_tuft%d.nrm" % (name, tk)), bark_png, fol_png, True, x_gl=gx * step)
            # offset Y depth in Blender space (which is -Z in glTF)
            for ob in bpy.context.scene.collection.objects:
                if ob.type == "MESH" and ob.location.y == 0.0 and abs(ob.location.x - gx * step) < 1e-4:
                    ob.location.y = gz * step


def render_species_preview(preset, species_root, previews_dir):
    """Render side-by-side variants at 5m, 25m, 80m (+ impostor row for trees/shrubs) over neutral grey."""
    sid = preset["species_id"]
    kind = preset["kind"]
    variants = preset["variants"]
    os.makedirs(previews_dir, exist_ok=True)
    pw, ph = 380, 340
    az = math.radians(22.0)

    if kind == "grass":
        rows_spec = [
            ("5M TUFTS", "tufts", 5.0, 65.0 if sid == "grass_short" else 38.0),
            ("25M PATCH", "tufts", 25.0, 160.0 if sid == "grass_short" else 110.0),
            ("80M PATCH", "tufts", 80.0, 300.0 if sid == "grass_short" else 220.0),
        ]
    else:
        rows_spec = [
            ("5M LOD0", "lod0", 5.0, 20.0 if kind == "tree" else 28.0),
            ("25M LOD0", "lod0", 25.0, 36.0 if kind == "tree" else 110.0),
            ("80M LOD1", "lod1", 80.0, 110.0 if kind == "tree" else 240.0),
            ("80M IMPOSTOR", "impostor", 80.0, 110.0 if kind == "tree" else 240.0),
        ]

    pad_l, pad_t, gap = 150, 54, 6
    n_cols, n_rows = len(variants), len(rows_spec)
    W = pad_l + n_cols * pw + (n_cols - 1) * gap + 10
    H = pad_t + n_rows * ph + (n_rows - 1) * gap + 10
    sheet = np.empty((H, W, 4), dtype=np.uint8)
    sheet[:, :, :3] = GREY_BG
    sheet[:, :, 3] = 255
    sheet[:38, :] = (28, 30, 34, 255)
    draw_text_u8(sheet, 12, 10, "RG-231: %s (%s)" % (sid, kind), color=(245, 245, 245, 255), scale=2)

    tmp_panel = os.path.join(WORK_DIR, "_preview_%s.png" % sid)
    os.makedirs(os.path.dirname(tmp_panel), exist_ok=True)

    for ci, var in enumerate(variants):
        name = "%s_%s" % (sid, var)
        vdir = os.path.join(species_root, name)
        with open(os.path.join(vdir, "%s.json" % name), "r", encoding="utf-8") as fh:
            sc_json = json.load(fh)
        h_m = float(sc_json["height_m"])
        r_m = float(sc_json["radius_m"])
        cx = pad_l + ci * (pw + gap)
        hdr = "%s: %dT" % (var, sc_json["stats"]["tris_lod0"])
        if kind != "grass":
            hdr += " %dC" % sc_json["stats"]["card_count_lod0"]
        else:
            hdr += " T%d" % sc_json["tufts"][0]["tris"]
        draw_text_u8(sheet, cx + 8, 40, hdr, color=(20, 24, 28, 255), scale=2)

        for ri, (rlabel, mode, dist_m, lens_mm) in enumerate(rows_spec):
            cy = pad_t + ri * (ph + gap)
            if ci == 0:
                draw_text_u8(sheet, 10, cy + ph // 2 - 8, rlabel, color=(20, 24, 28, 255), scale=2)
            bv.clear_objects()
            bv.reset_scene()
            bpy.context.scene.cycles.samples = CYCLES_SAMPLES_PREVIEW
            bv.setup_world(0.85, (0.72, 0.78, 0.88))
            bv.add_sun()
            if mode == "tufts":
                _spawn_grass_patch_for_preview(vdir, name, r_m, h_m)
                target_h = max(0.03, h_m * 0.45)
            elif mode == "impostor":
                imp = sc_json["impostor"]
                cfg_imp = {
                    "species": name,
                    "out": vdir,
                    "impostor": {
                        "size_m": imp["size_m"],
                        "centre_y": imp["centre_y_m"],
                        "cols": imp["atlas"]["cols"],
                        "rows": imp["atlas"]["rows"],
                    },
                }
                bv.impostor_billboard(cfg_imp, {"impostor": cfg_imp["impostor"]}, 22.0)
                target_h = h_m * 0.50
            else:
                bv.lod_objects(os.path.join(vdir, "%s_%s.nrm" % (name, mode)), os.path.join(vdir, "%s_bark.png" % name), os.path.join(vdir, "%s_foliage.png" % name), True)
                target_h = h_m * (0.62 if dist_m < 10.0 and kind == "tree" else 0.50)

            cam_loc = (math.sin(az) * dist_m, -math.cos(az) * dist_m, max(0.25 if kind == "grass" and dist_m > 10 else 0.12, target_h * (1.3 if dist_m < 10 and kind == "grass" else 1.0)))
            if kind == "grass":
                cam_loc = (math.sin(az) * dist_m, -math.cos(az) * dist_m, dist_m * 0.28)
            elif kind == "tree" and dist_m < 10.0:
                # Stand 5m from trunk base at eye level looking up into lower crown (avoids being inside crown)
                cam_loc = (math.sin(az) * dist_m, -math.cos(az) * dist_m, 1.8)
                target_h = h_m * 0.44
            _persp_camera(cam_loc, (0.0, 0.0, target_h), lens_mm)
            bv.render_png(tmp_panel, pw, ph)

            panel = load_png_rgba_u8(tmp_panel, raw_bytes=True)
            bg_rgba = np.empty_like(panel)
            bg_rgba[:, :, :3] = GREY_BG
            bg_rgba[:, :, 3] = 255
            a = panel[:, :, 3:4].astype(np.float32) / 255.0
            comp = np.clip(np.round(panel[:, :, :3].astype(np.float32) * a + bg_rgba[:, :, :3].astype(np.float32) * (1.0 - a)), 0, 255).astype(np.uint8)
            sheet[cy:cy + ph, cx:cx + pw, :3] = comp
            sheet[cy:cy + ph, cx:cx + pw, 3] = 255

    if os.path.isfile(tmp_panel):
        os.remove(tmp_panel)
    out_path = os.path.join(previews_dir, "%s.png" % sid)
    write_png_rgba(out_path, sheet)
    log(sid, "saved preview", out_path)
    return out_path


# ---------------------------------------------------------------------------
# Pipeline runner & --verify determinism check
# ---------------------------------------------------------------------------
def build_species_list(species_ids, out_root, previews=True):
    tp_root = find_thirdparty_root()
    os.makedirs(out_root, exist_ok=True)
    index_entries = []
    all_stats = []

    for sid in species_ids:
        t0 = time.time()
        preset = load_preset(sid)
        work = os.path.join(WORK_DIR, sid)
        shutil.rmtree(work, ignore_errors=True)
        prep = prepare_species_sources(preset, work, tp_root)
        kind = preset["kind"]

        if kind in ("tree", "shrub"):
            atlas_a, atlas_b = bake_tree_or_shrub_atlases(preset, prep, work)
            skel_data = generate_wood_and_crown(preset)
            for var in preset["variants"]:
                atlas_u8 = atlas_a if var == "A" else atlas_b
                sc, st = build_tree_or_shrub_variant(preset, var, prep["bark_u8"], atlas_u8, skel_data, out_root)
                index_entries.append({"id": sid, "kind": kind, "variant": var, "dir": "%s_%s" % (sid, var)})
                all_stats.append(st)
        else:
            atlas_a = bake_grass_atlas_a(preset, prep, work)
            atlas_g = make_grass_atlas_g(preset)
            for var in preset["variants"]:
                atlas_u8 = atlas_a if var == "A" else atlas_g
                sc, st = build_grass_variant(preset, var, prep["bark_u8"], atlas_u8, out_root)
                index_entries.append({"id": sid, "kind": kind, "variant": var, "dir": "%s_%s" % (sid, var)})
                all_stats.append(st)

        if previews:
            render_species_preview(preset, out_root, PREVIEWS_DIR)
        log("%s completed in %.1fs" % (sid, time.time() - t0))

    # Merge with existing index.json if building a single --species subset
    idx_path = os.path.join(out_root, "index.json")
    if set(species_ids) != set(SPECIES_ORDER) and os.path.isfile(idx_path):
        with open(idx_path, "r", encoding="utf-8") as fh:
            old = json.load(fh)
        kept = [e for e in old if e["id"] not in set(species_ids)]
        index_entries = kept + index_entries
        order_map = {s: i for i, s in enumerate(SPECIES_ORDER)}
        index_entries.sort(key=lambda e: (order_map.get(e["id"], 99), e["variant"]))

    with open(idx_path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(index_entries, fh, indent=2)
        fh.write("\n")

    stats_path = os.path.join(os.path.dirname(out_root), "stats.json")
    with open(stats_path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(all_stats, fh, indent=2)
        fh.write("\n")
    return index_entries, all_stats


def _hash_tree(root_dir):
    hashes = {}
    for dp, _, fns in os.walk(root_dir):
        for fn in sorted(fns):
            p = os.path.join(dp, fn)
            rel = os.path.relpath(p, root_dir).replace("\\", "/")
            hashes[rel] = sha256_file(p)
    return hashes


def verify_determinism(species_ids):
    """Run two independent builds and verify 0 SHA-256 differences across all files."""
    log("=== VERIFY PASS 1 -> %s ===" % SPECIES_OUT_DIR)
    shutil.rmtree(SPECIES_OUT_DIR, ignore_errors=True)
    build_species_list(species_ids, SPECIES_OUT_DIR, previews=False)

    log("=== VERIFY PASS 2 -> %s ===" % VERIFY_OUT_DIR)
    shutil.rmtree(VERIFY_OUT_DIR, ignore_errors=True)
    build_species_list(species_ids, VERIFY_OUT_DIR, previews=False)

    h1 = _hash_tree(SPECIES_OUT_DIR)
    h2 = _hash_tree(VERIFY_OUT_DIR)
    only1 = set(h1) - set(h2)
    only2 = set(h2) - set(h1)
    diff = [k for k in sorted(set(h1) & set(h2)) if h1[k] != h2[k]]
    log("VERIFY: %d files compared, only1=%d, only2=%d, diff=%d" % (len(h1), len(only1), len(only2), len(diff)))
    if only1 or only2 or diff:
        for k in diff[:10]:
            log("  DIFF:", k, h1[k], h2[k])
        return 1
    return 0


def parse_args(argv):
    ap = argparse.ArgumentParser()
    ap.add_argument("--all", action="store_true", help="build all 9 species (22 variant dirs)")
    ap.add_argument("--species", action="append", help="build specific species id(s)")
    ap.add_argument("--verify", action="store_true", help="build twice and compare SHA-256 (0 diffs required)")
    ap.add_argument("--no-previews", action="store_true", help="skip preview sheet rendering")
    return ap.parse_args(argv)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    args = parse_args(argv)
    if args.all or (args.verify and not args.species):
        ids = list(SPECIES_ORDER)
    elif args.species:
        ids = args.species
    else:
        raise SystemExit("Pass --all, --species <id>, or --verify")

    for sid in ids:
        if sid not in SPECIES_ORDER:
            raise SystemExit("Unknown species %r (expected one of %r)" % (sid, SPECIES_ORDER))

    if bpy is None:
        # Pure-Python preset validation mode
        for sid in ids:
            load_preset(sid)
        log("validated %d presets (no bpy)" % len(ids))
        return 0

    t0 = time.time()
    if args.verify:
        rc = verify_determinism(ids)
        if rc != 0:
            return rc
        if not args.no_previews:
            for sid in ids:
                render_species_preview(load_preset(sid), SPECIES_OUT_DIR, PREVIEWS_DIR)
        log("ALL VERIFY PASSED in %.1fs" % (time.time() - t0))
        return 0

    _, stats = build_species_list(ids, SPECIES_OUT_DIR, previews=not args.no_previews)
    log("Built %d variant dirs in %.1fs" % (len(stats), time.time() - t0))
    return 0


if __name__ == "__main__":
    sys.exit(main())
