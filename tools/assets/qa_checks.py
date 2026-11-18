#!/usr/bin/env python
"""Pure-Python (Pillow + stdlib, no numpy) QA checks 4.1..4.8 for third-party PBR textures (RG-147, ADR-037).

Doc: .planning/race-game/docs/thirdparty-assets-pipeline.md section 4. Every check returns
{"id", "value", "threshold", "status": pass|flag|fail|n/a, "note"}. The checks never print or return raw metadata text:
metadata fields are reported as length / flag / short sha256 only. Analysis copies are at most ANALYSIS_MAX px.
Thresholds live in TH so that calibration is one dict; their labels (M = measured on 3 assets) are in the doc.
"""
import array
import hashlib
import math
import re
import struct
import sys
import zlib
from operator import mul, sub

from PIL import Image, ImageChops, ImageStat

ANALYSIS_MAX = 1024
CORR_SIZE = 512      # normal/height/albedo correlation planes
BAKE_SIZE = 256      # large-scale gradient plane

TH = {
    "albedo_p1_min": 0.015, "albedo_p99_max": 0.90, "albedo_sat_max": 0.60,                 # 4.1
    "half_ratio": (0.85, 1.18), "plane_fraction_max": 0.15,                                  # 4.2
    "normal_median_ok": (0.93, 1.07), "normal_median_fail": (0.70, 1.40), "normal_len_tol": 0.15, "normal_off_max": 0.15,   # 4.3a
    "conv_conf_min": 0.30,                                                                    # 4.3b (min(|corr X|,|corr Y|))
    "height_corr_min": 0.50, "albedo_corr_over_height": True,                               # 4.3c
    "rough_std_min": 0.01, "rough_sat_max": 0.25, "rough_mean": (0.50, 0.98),               # 4.4
    "seam_ratio_max": 2.0,                                                                    # 4.5
    "eff_res_flag": 0.70, "eff_res_fail": 0.25,                                               # 4.7
    "meta_field_max": 256, "meta_known_max": 8192,                                            # 4.8
    "cutout_cov_range": (0.03, 0.95), "cutout_cov_fail": (0.01, 0.98),                        # 4.9
    "scattering_nonzero_min": 0.01,                                                           # 4.10
}
ROLE_COLORTYPES = {
    "albedo": (2, 6), "normal": (2, 6), "roughness": (0, 2), "ao": (0, 2),
    "height": (0, 2, 4, 6), "metallic": (0, 2), "opacity": (0, 2), "scattering": (0, 2, 6),
}
COLORTYPE_NAME = {0: "gray", 2: "RGB", 3: "palette", 4: "gray+alpha", 6: "RGBA"}


def _r(x, n=4):
    return round(x, n) if isinstance(x, float) else x


def result(cid, value, threshold, status, note=""):
    return {"id": cid, "value": value, "threshold": threshold, "status": status, "note": note}


# ---------------------------------------------------------------- image helpers
def srgb_to_linear(v):
    return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4


def open_image(path):
    im = Image.open(path)
    im.load()
    return im


def center_crop(im, size):
    w, h = im.size
    s = min(size, w, h)
    l, t = (w - s) // 2, (h - s) // 2
    return im.crop((l, t, l + s, t + s))


def plane(im, size, channel=0):
    """One channel as array('f') in 0..1, resized (BOX) to size x size. 8-bit -> /255, 16-bit -> /65535."""
    mode = im.mode
    if mode in ("RGB", "RGBA", "LA", "P"):
        if mode == "P":
            im = im.convert("RGB")
        im = im.split()[channel]
        scale = 255.0
    elif mode == "L":
        scale = 255.0
    elif mode in ("I;16", "I"):
        scale = 65535.0
    else:
        scale = 1.0
    f = im.convert("F")
    if f.size != (size, size):
        f = f.resize((size, size), Image.BOX)
    a = array.array("f")
    a.frombytes(f.tobytes())
    if sys.byteorder == "big":
        a.byteswap()
    if scale != 1.0:
        a = array.array("f", [v / scale for v in a])
    return a


def luma_image(im):
    """8-bit sRGB-encoded luma of an RGB(A) image."""
    return im.convert("RGB").convert("L")


def grads(a, n):
    """Central differences on the interior: (dx = d/dcolumn, dy = d/drow), each (n-2)^2 long."""
    dx, dy = [], []
    for r in range(1, n - 1):
        row = a[r * n:(r + 1) * n]
        dx.extend(map(sub, row[2:], row[:-2]))
        up = a[(r - 1) * n:r * n]
        dn = a[(r + 1) * n:(r + 2) * n]
        dy.extend(map(sub, dn[1:-1], up[1:-1]))
    return dx, dy


def interior(a, n):
    out = []
    for r in range(1, n - 1):
        out.extend(a[r * n + 1:(r + 1) * n - 1])
    return out


def pearson(a, b):
    n = len(a)
    ma, mb = sum(a) / n, sum(b) / n
    sab = sum(map(mul, a, b)) / n - ma * mb
    va = sum(map(mul, a, a)) / n - ma * ma
    vb = sum(map(mul, b, b)) / n - mb * mb
    if va <= 1e-12 or vb <= 1e-12:
        return 0.0
    return sab / math.sqrt(va * vb)


def hist_percentile(hist, q):
    total = sum(hist)
    acc = 0
    for i, c in enumerate(hist):
        acc += c
        if acc >= q * total:
            return i
    return len(hist) - 1


def has_cutout_alpha(albedo_im):
    """True when albedo has an alpha channel with actual transparency (not solid 255)."""
    return "A" in albedo_im.getbands() and albedo_im.getchannel("A").getextrema()[0] < 250


def cutout_mask_image(opacity_im, albedo_im):
    """Return single-band mask image for alpha-cutout atlases, or None for opaque textures."""
    if opacity_im is not None:
        return opacity_im
    if albedo_im is not None and has_cutout_alpha(albedo_im):
        return albedo_im.getchannel("A")
    return None


def _fg_indices(mask_im, size, threshold=0.5):
    m = plane(mask_im, size, 0)
    return [i for i, v in enumerate(m) if v >= threshold]


# ---------------------------------------------------------------- PNG container reading (never decodes IDAT)
def png_chunks(path, max_text=1 << 20):
    """Yield (type, length, payload_or_None). IDAT payload is skipped; other payloads are read up to 8 MiB."""
    with open(path, "rb") as fh:
        if fh.read(8) != b"\x89PNG\r\n\x1a\n":
            raise ValueError("not a PNG")
        while True:
            head = fh.read(8)
            if len(head) < 8:
                return
            length, ctype = struct.unpack(">I4s", head)
            if ctype == b"IDAT" or length > (8 << 20):
                fh.seek(length + 4, 1)
                yield ctype, length, None
            else:
                payload = fh.read(length)
                fh.seek(4, 1)
                yield ctype, length, payload
            if ctype == b"IEND":
                return


def png_ihdr(path):
    for ctype, _, payload in png_chunks(path):
        if ctype == b"IHDR":
            w, h, depth, ctype_, _c, _f, _i = struct.unpack(">IIBBBBB", payload)
            return {"width": w, "height": h, "bit_depth": depth, "color_type": ctype_}
    raise ValueError("no IHDR")


def _bounded_inflate(data, limit):
    d = zlib.decompressobj()
    out = d.decompress(data, limit)
    return out


def text_fields(path):
    """List of (key_bytes, value_bytes) from tEXt/zTXt/iTXt chunks. Internal use: the values are never printed."""
    out = []
    for ctype, _, p in png_chunks(path):
        if p is None:
            continue
        try:
            if ctype == b"tEXt":
                k, _, v = p.partition(b"\0")
                out.append((k, v))
            elif ctype == b"zTXt":
                k, _, rest = p.partition(b"\0")
                out.append((k, _bounded_inflate(rest[1:], 1 << 20)))
            elif ctype == b"iTXt":
                k, _, rest = p.partition(b"\0")
                comp, rest = rest[0], rest[2:]
                _lang, _, rest = rest.partition(b"\0")
                _tr, _, text = rest.partition(b"\0")
                out.append((k, _bounded_inflate(text, 1 << 20) if comp else text))
        except (zlib.error, IndexError):
            out.append((b"<undecodable>", b""))
    return out


# ---------------------------------------------------------------- 4.1
def check_albedo_range(im, mask_im=None):
    rgb = im.convert("RGB")
    fg_masked = False
    if mask_im is not None:
        sz = min(ANALYSIS_MAX, rgb.size[0], rgb.size[1])
        r_s = rgb.resize((sz, sz), Image.BOX)
        idx = _fg_indices(mask_im, sz)
        if idx:
            fg_masked = True
            luma_bytes = r_s.convert("L").tobytes()
            sat_bytes = r_s.convert("HSV").split()[1].tobytes()
            hist = [0] * 256
            sat_sum = 0
            for i in idx:
                hist[luma_bytes[i]] += 1
                sat_sum += sat_bytes[i]
            sat = (sat_sum / len(idx)) / 255.0
        else:
            hist = rgb.convert("L").histogram()
            sat = ImageStat.Stat(rgb.convert("HSV").split()[1]).mean[0] / 255.0
    else:
        hist = rgb.convert("L").histogram()
        sat = ImageStat.Stat(rgb.convert("HSV").split()[1]).mean[0] / 255.0
    p1 = srgb_to_linear(hist_percentile(hist, 0.01) / 255.0)
    p99 = srgb_to_linear(hist_percentile(hist, 0.99) / 255.0)
    mean_lin = sum(srgb_to_linear(i / 255.0) * c for i, c in enumerate(hist)) / sum(hist)
    bad = []
    if p1 < TH["albedo_p1_min"]:
        bad.append("p1 below %.2f" % TH["albedo_p1_min"])
    if p99 > TH["albedo_p99_max"]:
        bad.append("p99 above %.2f" % TH["albedo_p99_max"])
    if sat > TH["albedo_sat_max"]:
        bad.append("mean saturation above %.2f" % TH["albedo_sat_max"])
    note = "; ".join(bad)
    if fg_masked:
        note = (note + "; " if note else "") + "foreground-masked via cutout alpha/opacity"
    return result("4.1_albedo_range", {"lin_luma_p1": _r(p1), "lin_luma_p99": _r(p99), "lin_luma_mean": _r(mean_lin), "mean_saturation": _r(sat)},
                  "p1>=%.2f, p99<=%.2f, sat<=%.2f" % (TH["albedo_p1_min"], TH["albedo_p99_max"], TH["albedo_sat_max"]),
                  "flag" if bad else "pass", note)


# ---------------------------------------------------------------- 4.2
def check_baked_lighting(im, mask_im=None):
    n = BAKE_SIZE
    L = luma_image(im).resize((n, n), Image.BOX)
    a = [srgb_to_linear(v / 255.0) for v in L.tobytes()]
    if mask_im is not None:
        m = plane(mask_im, n, 0)
        fg = [i for i, mv in enumerate(m) if mv >= 0.5]
        if len(fg) < 64:
            return result("4.2_baked_lighting", "n/a", "needs >= 64 foreground texels", "n/a", "cutout foreground too sparse")
        left_fg = [a[i] for i in fg if (i % n) < n // 2]
        right_fg = [a[i] for i in fg if (i % n) >= n // 2]
        top_fg = [a[i] for i in fg if (i // n) < n // 2]
        bot_fg = [a[i] for i in fg if (i // n) >= n // 2]
        if not left_fg or not right_fg or not top_fg or not bot_fg:
            return result("4.2_baked_lighting", "n/a", "needs foreground in all halves", "n/a", "cutout atlas occupies one side only")
        lr = (sum(left_fg) / len(left_fg)) / max(sum(right_fg) / len(right_fg), 1e-9)
        tb = (sum(top_fg) / len(top_fg)) / max(sum(bot_fg) / len(bot_fg), 1e-9)
        vals = [a[i] for i in fg]
        mean = sum(vals) / len(vals)
        var = sum(v * v for v in vals) / len(vals) - mean * mean
        # Fit linear plane over foreground coordinates
        xs = [(i % n) - (n - 1) / 2.0 for i in fg]
        ys = [(i // n) - (n - 1) / 2.0 for i in fg]
        sxx = sum(x * x for x in xs) or 1.0
        syy = sum(y * y for y in ys) or 1.0
        sx = sum((v - mean) * x for v, x in zip(vals, xs)) / sxx
        sy = sum((v - mean) * y for v, y in zip(vals, ys)) / syy
        plane_var = sum((sx * x + sy * y) ** 2 for x, y in zip(xs, ys)) / len(fg)
        frac = plane_var / var if var > 1e-12 else 0.0
    else:
        N = n * n
        mean = sum(a) / N
        var = sum(v * v for v in a) / N - mean * mean
        cm = [sum(a[c::n]) / n for c in range(n)]
        rm = [sum(a[r * n:(r + 1) * n]) / n for r in range(n)]
        cbar = (n - 1) / 2.0
        sxx = sum((c - cbar) ** 2 for c in range(n))
        sx = sum(cm[c] * (c - cbar) for c in range(n)) / sxx
        sy = sum(rm[r] * (r - cbar) for r in range(n)) / sxx
        plane_var = (sx * sx + sy * sy) * sxx / n
        frac = plane_var / var if var > 1e-12 else 0.0
        lr = (sum(cm[:n // 2]) / (n // 2)) / max(sum(cm[n // 2:]) / (n // 2), 1e-9)
        tb = (sum(rm[:n // 2]) / (n // 2)) / max(sum(rm[n // 2:]) / (n // 2), 1e-9)
    lo, hi = TH["half_ratio"]
    bad = []
    if not (lo <= lr <= hi):
        bad.append("left/right mean ratio outside [%.2f,%.2f]" % (lo, hi))
    if not (lo <= tb <= hi):
        bad.append("top/bottom mean ratio outside [%.2f,%.2f]" % (lo, hi))
    if frac > TH["plane_fraction_max"]:
        bad.append("plane gradient explains more than %.0f%% of variance" % (TH["plane_fraction_max"] * 100))
    return result("4.2_baked_lighting", {"half_ratio_lr": _r(lr), "half_ratio_tb": _r(tb), "plane_variance_fraction": _r(frac)},
                  "ratios in [%.2f,%.2f], plane fraction<=%.2f" % (lo, hi, TH["plane_fraction_max"]), "flag" if bad else "pass", "; ".join(bad))


# ---------------------------------------------------------------- 4.3
def png_gamma(path):
    """gAMA chunk as a float (0.45455 = 1/2.2), or None."""
    for ctype, _, p in png_chunks(path):
        if ctype == b"gAMA" and p and len(p) == 4:
            return struct.unpack(">I", p)[0] / 100000.0
    return None


def _length_stats(planes, gamma_exp=1.0):
    lens = []
    zneg = 0
    for x, y, z in zip(*planes):
        x, y, z = 2 * (x ** gamma_exp) - 1, 2 * (y ** gamma_exp) - 1, 2 * (z ** gamma_exp) - 1
        lens.append(math.sqrt(x * x + y * y + z * z))
        if z < 0:
            zneg += 1
    lens.sort()
    n = len(lens)
    off = sum(1 for v in lens if abs(v - 1) > TH["normal_len_tol"]) / n
    return {"median_len": lens[n // 2], "p5_len": lens[n // 20], "off_share": off, "z_negative_share": zneg / n}


def check_normal_unit(im, gamma=None, mask_im=None):
    notes = []
    if mask_im is not None:
        # Native pixels via nearest-neighbour stride (never average normals), masked to cutout foreground.
        step = max(1, max(im.size) // 512)
        nw, nh = max(1, im.size[0] // step), max(1, im.size[1] // step)
        nsamp = im.resize((nw, nh), Image.NEAREST) if step > 1 else im
        msamp = mask_im.resize((nw, nh), Image.NEAREST) if mask_im.size != (nw, nh) else mask_im
        mplane = plane(msamp, nw, 0) if nw == nh else [v / 255.0 for v in msamp.convert("L").tobytes()]
        fg = [i for i, mv in enumerate(mplane) if mv >= 0.5]
        raw_planes = [[v / 255.0 for v in nsamp.convert("RGB").split()[c].tobytes()] for c in range(3)]
        if fg:
            planes = [[p[i] for i in fg] for p in raw_planes]
            notes.append("foreground-masked (%d texels)" % len(fg))
        else:
            planes = raw_planes
    else:
        crop = center_crop(im, 512)  # native pixels: resampling would shorten averaged vectors
        s = crop.size[0]
        planes = [plane(crop, s, c) for c in range(3)]
    st = _length_stats(planes)
    mlo, mhi = TH["normal_median_ok"]
    flo, fhi = TH["normal_median_fail"]
    thr = "median in [%.2f,%.2f] and off-share(>%.2f)<=%.2f (flag); median outside [%.2f,%.2f] or z<0 >1%% (fail)" % (
        mlo, mhi, TH["normal_len_tol"], TH["normal_off_max"], flo, fhi)
    val = {k: _r(v) for k, v in st.items()}
    status = "pass"
    if st["median_len"] < flo or st["median_len"] > fhi or st["z_negative_share"] > 0.01:
        status = "fail"
        notes.append("not a unit-length tangent-space normal map")
    elif not (mlo <= st["median_len"] <= mhi) or st["off_share"] > TH["normal_off_max"]:
        status = "flag"
        notes.append("vectors are not unit length")
    if gamma is not None and abs(gamma - 1.0) > 0.01:
        val["png_gamma"] = _r(gamma)
        alt = _length_stats(planes, 1.0 / gamma)
        val["median_len_if_gamma_decoded"] = _r(alt["median_len"])
        if status == "pass":
            status = "flag"
        notes.append("PNG gAMA chunk %.5f on a data map: raw bytes (read by any importer that ignores gAMA, as Pillow does) differ from the gamma-decoded values" % gamma)
        # RG-150: separate "tag present" from "data gamma-encoded": the raw bytes are the data when they are nearer to unit length
        # than the decoded ones (Poly Haven nor_gl: raw 0.92-0.998, decoded 1.12-1.25 -> linear data, the chunk is only a tag).
        encoded = abs(alt["median_len"] - 1.0) < abs(st["median_len"] - 1.0)
        val["gamma_verdict"] = "data gamma-encoded" if encoded else "tag only, data linear"
        notes.append("verdict: " + val["gamma_verdict"])
    return result("4.3a_normal_unit", val, thr, status, "; ".join(notes))


def normal_vs_height(normal_im, height_im, mask_im=None):
    """Correlations of normal X/Y with the height gradient on a CORR_SIZE plane: (corr_x, corr_y)."""
    n = CORR_SIZE
    nx, ny = interior(plane(normal_im, n, 0), n), interior(plane(normal_im, n, 1), n)
    dx, dy = grads(plane(height_im, n, 0), n)
    if mask_im is not None:
        m = plane(mask_im, n, 0)
        keep = [
            idx for idx, (r, c) in enumerate((r, c) for r in range(1, n - 1) for c in range(1, n - 1))
            if m[r * n + c] >= 0.5 and m[r * n + c - 1] >= 0.5 and m[r * n + c + 1] >= 0.5
            and m[(r - 1) * n + c] >= 0.5 and m[(r + 1) * n + c] >= 0.5
        ]
        if len(keep) >= 500:
            return pearson([nx[i] for i in keep], [dx[i] for i in keep]), pearson([ny[i] for i in keep], [dy[i] for i in keep])
    return pearson(nx, dx), pearson(ny, dy)


def estimate_convention(cx, cy):
    """nX ~ -dh/dcolumn in both conventions; nY ~ +dh/drow (OpenGL, +Y up) or -dh/drow (DirectX). Product of the signs decides."""
    conv = "opengl_y_up" if cx * cy < 0 else "directx_y_down"
    return conv, min(abs(cx), abs(cy))


def check_normal_convention(normal_im, height_im, declared, mask_im=None):
    if height_im is None:
        return result("4.3b_normal_convention", "declared only", "needs a height map", "n/a",
                      "no height map: convention stays declared-only (%s); reviewer checks lighting direction" % declared)
    cx, cy = normal_vs_height(normal_im, height_im, mask_im=mask_im)
    conv, conf = estimate_convention(cx, cy)
    val = {"estimated": conv, "confidence": _r(conf), "corr_x": _r(cx), "corr_y": _r(cy), "declared": declared}
    thr = "estimate == declared, confidence>=%.2f" % TH["conv_conf_min"]
    if conf < TH["conv_conf_min"]:
        return result("4.3b_normal_convention", val, thr, "flag", "confidence too low to name the convention; declared-only")
    if declared and conv != declared:
        return result("4.3b_normal_convention", val, thr, "fail", "measured convention differs from the declared one")
    return result("4.3b_normal_convention", val, thr, "pass")


def check_normal_consistency(normal_im, height_im, albedo_im, mask_im=None):
    if height_im is None:
        return result("4.3c_normal_consistency", "n/a", "needs a height map", "n/a", "no height map: normal_source cannot be tested, declared-only")
    n = CORR_SIZE
    cx, cy = normal_vs_height(normal_im, height_im, mask_im=mask_im)
    ch = (abs(cx) + abs(cy)) / 2
    ax, ay = grads(plane(luma_image(albedo_im), n, 0), n)
    nx, ny = interior(plane(normal_im, n, 0), n), interior(plane(normal_im, n, 1), n)
    if mask_im is not None:
        m = plane(mask_im, n, 0)
        keep = [
            idx for idx, (r, c) in enumerate((r, c) for r in range(1, n - 1) for c in range(1, n - 1))
            if m[r * n + c] >= 0.5 and m[r * n + c - 1] >= 0.5 and m[r * n + c + 1] >= 0.5
            and m[(r - 1) * n + c] >= 0.5 and m[(r + 1) * n + c] >= 0.5
        ]
        if len(keep) >= 500:
            nx, ny = [nx[i] for i in keep], [ny[i] for i in keep]
            ax, ay = [ax[i] for i in keep], [ay[i] for i in keep]
    ca = (abs(pearson(nx, ax)) + abs(pearson(ny, ay))) / 2
    bad = []
    if ch < TH["height_corr_min"]:
        bad.append("normal follows the height gradient weakly")
    if TH["albedo_corr_over_height"] and ca > ch:
        bad.append("normal follows albedo edges at least as much as height (derived_from_albedo suspicion)")
    return result("4.3c_normal_consistency", {"corr_height_gradient": _r(ch), "corr_albedo_gradient": _r(ca)},
                  "corr_height>=%.2f and corr_albedo<corr_height" % TH["height_corr_min"], "flag" if bad else "pass", "; ".join(bad))


# ---------------------------------------------------------------- 4.4
def check_roughness(im, mask_im=None):
    sz = ANALYSIS_MAX if im.size[0] >= ANALYSIS_MAX else im.size[0]
    a = plane(im, sz, 0)
    fg_masked = False
    if mask_im is not None:
        idx = _fg_indices(mask_im, sz)
        if idx:
            a = [a[i] for i in idx]
            fg_masked = True
    n = len(a)
    mean = sum(a) / n
    std = math.sqrt(max(sum(v * v for v in a) / n - mean * mean, 0.0))
    # RG-150 (M): only clipping at the glossy end (<= 0.02) counts as a defect. Roughness 1.0 is a real value for matte
    # ground (grass_path_3: 41% of texels at 1.0, std 0.157, normal map and albedo fine); it is reported, not flagged.
    sat = sum(1 for v in a if v <= 0.02) / n
    sat_high = sum(1 for v in a if v >= 0.98) / n
    bad = []
    if std < TH["rough_std_min"]:
        bad.append("flat map (std below %.2f)" % TH["rough_std_min"])
    if sat > TH["rough_sat_max"]:
        bad.append("more than %.0f%% clipped values" % (TH["rough_sat_max"] * 100))
    lo, hi = TH["rough_mean"]
    if not (lo <= mean <= hi):
        bad.append("mean outside [%.2f,%.2f] (inverted glossiness map or not a rough surface?)" % (lo, hi))
    note = "; ".join(bad)
    if fg_masked:
        note = (note + "; " if note else "") + "foreground-masked"
    return result("4.4_roughness", {"mean": _r(mean), "std": _r(std), "saturated_share": _r(sat), "max_rough_share": _r(sat_high)},
                  "std>=%.2f, glossy-clipped(<=0.02)<=%.2f, mean in [%.2f,%.2f]" % (TH["rough_std_min"], TH["rough_sat_max"], lo, hi), "flag" if bad else "pass", note)


# ---------------------------------------------------------------- 4.5
def _mean_abs_diff(cols_a, cols_b):
    tot = 0.0
    cnt = 0
    for ca, cb in zip(cols_a, cols_b):
        tot += sum(map(abs, map(sub, ca, cb)))
        cnt += len(ca)
    return tot / cnt


def check_tiling_seam(im, is_cutout=False):
    if is_cutout:
        return result("4.5_tiling_seam", "n/a", "not applicable to alpha-cutout atlas", "n/a",
                      "alpha-cutout atlas does not tile across borders")
    n = min(ANALYSIS_MAX, im.size[0])
    a = plane(luma_image(im), n, 0)
    cols = [a[c::n] for c in range(n)]
    rows = [a[r * n:(r + 1) * n] for r in range(n)]
    out = {}
    worst = 0.0
    for name, lines in (("x", cols), ("y", rows)):
        seam = _mean_abs_diff([lines[-1]], [lines[0]])
        step = max(1, n // 128)
        idx = list(range(0, n - 1, step))
        interior_d = _mean_abs_diff([lines[i] for i in idx], [lines[i + 1] for i in idx])
        ratio = seam / interior_d if interior_d > 1e-9 else 1.0
        out["seam_ratio_" + name] = _r(ratio)
        worst = max(worst, ratio)
    return result("4.5_tiling_seam", out, "ratio<=%.1f" % TH["seam_ratio_max"], "flag" if worst > TH["seam_ratio_max"] else "pass",
                  "wrap-around step is %.1fx an interior step" % worst if worst > TH["seam_ratio_max"] else "")


# ---------------------------------------------------------------- 4.6
def check_dimensions(entries):
    """entries: list of dicts {role, path, ihdr, mode, declared (files[] entry or None)}."""
    bad, notes, flags = [], [], []
    sizes = {(e["ihdr"]["width"], e["ihdr"]["height"]) for e in entries}
    if len(sizes) > 1:
        bad.append("maps differ in size: %s" % sorted(sizes))
    for e in entries:
        w, h, d, ct = e["ihdr"]["width"], e["ihdr"]["height"], e["ihdr"]["bit_depth"], e["ihdr"]["color_type"]
        tag = e["role"]
        # RG-150 (M): non-square power-of-two maps (<= 2:1) are a flag, not a fail: Unity tiles them, tile_size_m = [x, y]
        # keeps the density uniform. Rock063 (ambientCG) ships 2048x1024.
        if w != h and not (max(w, h) <= 2 * min(w, h)) :
            bad.append("%s aspect %dx%d is beyond 2:1" % (tag, w, h))
        elif w != h and not flags:
            flags.append("maps are not square (%dx%d): set tile_size_m to the real [x, y] aspect" % (w, h))
        if w & (w - 1) or h & (h - 1):
            bad.append("%s side %dx%d is not a power of two" % (tag, w, h))
        if ct not in ROLE_COLORTYPES.get(e["role"], (0, 2, 6)):
            bad.append("%s colour type %s unexpected for this role" % (tag, COLORTYPE_NAME.get(ct, ct)))
        dec = e.get("declared")
        if dec:
            if (dec.get("width"), dec.get("height")) != (w, h):
                bad.append("%s size differs from files[]" % tag)
            if dec.get("bit_depth") != d:
                bad.append("%s bit depth %d differs from files[] (%s)" % (tag, d, dec.get("bit_depth")))
        g = e.get("gamma")
        if g is not None and abs(g - 1.0) > 0.01 and e["role"] != "albedo":
            notes.append("%s has a PNG gAMA chunk %.5f (data map: an importer that ignores gAMA reads the raw bytes)" % (tag, g))
        # RG-152 (M): Poly Haven leafy_grass ships roughness as 16-bit RGB (R == G == B, verified): a scalar map stored in three channels is harmless
        if ct == 2 and e["role"] in ("roughness", "ao", "metallic", "opacity"):
            notes.append("%s is stored as RGB (a scalar map in three channels: the first channel is read)" % tag)
        if d == 16 and ct in (2, 6):
            notes.append("%s is 16-bit %s: Pillow reads it as 8-bit, analysis uses 8-bit precision" % (tag, COLORTYPE_NAME[ct]))
    val = [{"role": e["role"], "size": "%dx%d" % (e["ihdr"]["width"], e["ihdr"]["height"]), "bit_depth": e["ihdr"]["bit_depth"],
            "colour": COLORTYPE_NAME.get(e["ihdr"]["color_type"], "?"), "pillow_mode": e["mode"]} for e in entries]
    return result("4.6_dimensions_format", val, "power-of-two sides, equal size for all maps, aspect <= 2:1 (square preferred: flag), mode per role, matches files[]",
                  "fail" if bad else ("flag" if flags else "pass"), "; ".join(bad + flags + notes))


# ---------------------------------------------------------------- 4.7
def _hf_energy(im):
    return (ImageStat.Stat(ImageChops.difference(im, ImageChops.offset(im, 1, 0))).mean[0] +
            ImageStat.Stat(ImageChops.difference(im, ImageChops.offset(im, 0, 1))).mean[0])


def sharpness_loss(im):
    """Fraction of first-difference energy removed by a 2x down/up round trip: ~0 for an image upsampled from half size."""
    w = im.size[0]
    e0 = _hf_energy(im)
    if e0 < 1e-6:
        return None
    lowpass = im.resize((w // 2, w // 2), Image.BOX).resize((w, w), Image.BILINEAR)
    return max(0.0, 1.0 - _hf_energy(lowpass) / e0)


def check_effective_resolution(albedo_im):
    c = luma_image(center_crop(albedo_im, ANALYSIS_MAX))
    s1 = sharpness_loss(c)
    s2 = sharpness_loss(c.resize((c.size[0] // 2, c.size[0] // 2), Image.BOX))
    thr = "ratio>=%.2f (flag below, fail below %.2f)" % (TH["eff_res_flag"], TH["eff_res_fail"])
    if not s1 or not s2:
        return result("4.7_effective_resolution", "image too smooth to measure", thr, "n/a", "no high-frequency energy at all; reviewer judges")
    ratio = min(s1 / s2, 1.5)
    st = "fail" if ratio < TH["eff_res_fail"] else ("flag" if ratio < TH["eff_res_flag"] else "pass")
    return result("4.7_effective_resolution", {"native_crop_loss": _r(s1), "half_scale_loss": _r(s2), "ratio": _r(ratio)}, thr, st,
                  "top octave carries much less detail than the scale below it (upscaled?)" if st != "pass" else "")


# ---------------------------------------------------------------- 4.8
INSTRUCTION_PATTERNS = [re.compile(p, re.I) for p in (
    r"\bignore (all |any |the |previous|prior|above)", r"\bdisregard\b", r"\byou (must|should|are now|will)\b", r"\bsystem prompt\b",
    r"\b(run|execute|eval|invoke)\b.{0,24}\b(command|script|code|powershell|bash|curl|shell)\b", r"<script", r"\bassistant\b", r"\bplease (run|send|delete|open|download)\b")]
AI_TOOL = re.compile(r"midjourney|stable ?diffusion|dall[- ]?e|firefly|comfyui|automatic1111|openai|\bsora\b|\bflux\b|ai[- ]generated|generative ai|trainedalgorithmicmedia", re.I)
URL = re.compile(r"https?://([A-Za-z0-9.-]+)", re.I)
URL_OK = ("polyhaven.com", "dl.polyhaven.org", "ambientcg.com", "ns.adobe.com", "www.w3.org", "purl.org", "ns.useplus.org", "www.iptc.org", "iptc.org", "cipa.jp", "ns.microsoft.com")


def _decoded_variants(key, value):
    yield value
    if key.lower().startswith(b"raw profile type"):  # hex-encoded profile text (ImageMagick): scan the decoded text too
        hexpart = re.sub(rb"[^0-9a-fA-F]", b"", value.partition(b"\n")[2].partition(b"\n")[2] if value.count(b"\n") >= 2 else value)
        try:
            yield bytes.fromhex(hexpart.decode("ascii")[: len(hexpart) // 2 * 2])
        except ValueError:
            pass


def scan_metadata(path):
    """Per-file summary of PNG ancillary text. Returns dict with counts and flags only: no raw text."""
    fields = text_fields(path)
    types = [t for t, _, _ in png_chunks(path)]
    digest = hashlib.sha256()
    flagged = 0
    longest = 0
    instruction = ai = False
    for k, v in fields:
        digest.update(hashlib.sha256(k + b"\0" + v).digest())
        longest = max(longest, len(v))
        known = k.lower().startswith((b"raw profile", b"date:", b"tiff:", b"xmp:", b"exif:", b"oiio:", b"gamma", b"chromaticity", b"dpi", b"software"))
        cap = TH["meta_known_max"] if known else TH["meta_field_max"]
        hit = len(v) > cap
        for variant in _decoded_variants(k, v):
            try:
                text = variant.decode("utf-8", "replace")
            except Exception:
                continue
            if any(p.search(text) for p in INSTRUCTION_PATTERNS):
                instruction = hit = True
            for host in URL.findall(text):
                if not host.lower().endswith(URL_OK):
                    instruction = hit = True
            if AI_TOOL.search(text):
                ai = True
        flagged += 1 if hit else 0
    c2pa = any(t in (b"caBX", b"jumb") for t in types)
    if not c2pa:
        for k, v in fields:
            if b"c2pa" in v.lower() or b"jumbf" in v.lower():
                c2pa = True
    return {"text_fields": len(fields), "max_field_len": longest, "flagged_fields": flagged, "instruction_like": instruction,
            "ai_tag": ai, "c2pa_marker": c2pa, "fields_sha256_12": digest.hexdigest()[:12]}


def check_metadata(paths_by_role):
    per = {role: scan_metadata(p) for role, p in paths_by_role.items()}
    ai = any(m["ai_tag"] for m in per.values())
    flag = any(m["flagged_fields"] or m["instruction_like"] or m["c2pa_marker"] for m in per.values())
    status = "fail" if ai else ("flag" if flag else "pass")
    note = "an AI tool is named in metadata" if ai else ("see flagged fields / C2PA marker; a clean scan proves nothing (metadata is easily stripped)" if flag else "no flags; absence of C2PA is no information")
    return result("4.8_metadata", per, "no AI tool named (fail); fields<=%d chars, no instruction-like text, no C2PA (flag)" % TH["meta_field_max"], status, note)


# ---------------------------------------------------------------- 4.9 & 4.10 (RG-198: cutout & scattering)
def check_cutout_silhouette(opacity_im, albedo_im=None):
    """Verify alpha-cutout mask coverage in [3% .. 95%] without misclassifying intentional grey/translucent edges."""
    src_im = opacity_im
    source = "opacity"
    if src_im is None and albedo_im is not None and has_cutout_alpha(albedo_im):
        src_im = albedo_im.getchannel("A")
        source = "albedo_alpha"
    if src_im is None:
        return result("4.9_cutout_silhouette", "n/a", "needs opacity map or cutout RGBA albedo", "n/a", "opaque material")
    sz = min(ANALYSIS_MAX, src_im.size[0], src_im.size[1])
    m = plane(src_im, sz, 0)
    n = len(m)
    cov = sum(1 for v in m if v >= 0.5) / n
    translucent = sum(1 for v in m if 0.02 < v < 0.98) / n
    transparent = sum(1 for v in m if v <= 0.02) / n
    lo, hi = TH["cutout_cov_range"]
    flo, fhi = TH["cutout_cov_fail"]
    val = {
        "source": source,
        "coverage": _r(cov),
        "translucent_edge_share": _r(translucent),
        "transparent_share": _r(transparent),
    }
    if opacity_im is not None and albedo_im is not None:
        val["albedo_has_alpha"] = has_cutout_alpha(albedo_im)
    thr = "coverage in [%.2f, %.2f] (flag below %.2f/above %.2f; fail outside [%.2f, %.2f])" % (lo, hi, lo, hi, flo, fhi)
    if cov < flo or cov > fhi:
        return result("4.9_cutout_silhouette", val, thr, "fail",
                      "cutout silhouette coverage %.1f%% outside [%.0f%%..%.0f%%]" % (cov * 100, flo * 100, fhi * 100))
    if cov < lo or cov > hi:
        return result("4.9_cutout_silhouette", val, thr, "flag",
                      "sparse/dense cutout coverage %.1f%% outside nominal [%.0f%%..%.0f%%]; verify thin stems visually" % (cov * 100, lo * 100, hi * 100))
    note = "grey/translucent edges accepted (%.1f%%)" % (translucent * 100) if translucent > 0 else "hard binary cutout"
    return result("4.9_cutout_silhouette", val, thr, "pass", note)


def check_scattering(scattering_im, mask_im=None):
    """Verify linear subsurface scattering / translucency map is non-empty and within [0, 1]."""
    if scattering_im is None:
        return result("4.10_scattering", "n/a", "needs a scattering map", "n/a", "no scattering map in this material")
    sz = min(ANALYSIS_MAX, scattering_im.size[0], scattering_im.size[1])
    if scattering_im.mode in ("RGB", "RGBA"):
        chs = [plane(scattering_im, sz, c) for c in range(3)]
        vals = [(chs[0][i] + chs[1][i] + chs[2][i]) / 3.0 for i in range(len(chs[0]))]
    else:
        vals = list(plane(scattering_im, sz, 0))
    fg_masked = False
    if mask_im is not None:
        idx = _fg_indices(mask_im, sz)
        if idx:
            vals = [vals[i] for i in idx]
            fg_masked = True
    n = len(vals)
    mean = sum(vals) / n
    std = math.sqrt(max(sum(v * v for v in vals) / n - mean * mean, 0.0))
    vmin, vmax = min(vals), max(vals)
    nz = sum(1 for v in vals if v > 0.01) / n
    val = {"mean": _r(mean), "std": _r(std), "min": _r(vmin), "max": _r(vmax), "nonzero_share": _r(nz)}
    thr = "nonzero_share>=%.2f and max<=1.0" % TH["scattering_nonzero_min"]
    st = "pass" if (nz >= TH["scattering_nonzero_min"] and vmax <= 1.0) else "flag"
    note = "foreground-masked" if fg_masked else ""
    if st != "pass":
        note = (note + "; " if note else "") + "scattering map is near-empty or out of range"
    return result("4.10_scattering", val, thr, st, note)


# ---------------------------------------------------------------- driver
def run_checks(maps, declared_convention=None, declared_entries=None, atlas_kind=None):
    """maps: role -> path. Returns list of check results."""
    images = {role: open_image(p) for role, p in maps.items()}
    opacity_im = images.get("opacity")
    mask_im = cutout_mask_image(opacity_im, images["albedo"])
    is_cutout = (atlas_kind == "cutout") or (mask_im is not None)
    out = []
    entries = [{"role": r, "path": p, "ihdr": png_ihdr(p), "mode": images[r].mode, "gamma": png_gamma(p), "declared": (declared_entries or {}).get(r)} for r, p in maps.items()]
    out.append(check_albedo_range(images["albedo"], mask_im=mask_im))
    out.append(check_baked_lighting(images["albedo"], mask_im=mask_im))
    out.append(check_normal_unit(images["normal"], png_gamma(maps["normal"]), mask_im=mask_im))
    out.append(check_normal_convention(images["normal"], images.get("height"), declared_convention, mask_im=mask_im))
    out.append(check_normal_consistency(images["normal"], images.get("height"), images["albedo"], mask_im=mask_im))
    out.append(check_roughness(images["roughness"], mask_im=mask_im) if "roughness" in images else result("4.4_roughness", "n/a", "needs a roughness map", "n/a", "no roughness map in this material"))
    out.append(check_tiling_seam(images["albedo"], is_cutout=is_cutout))
    out.append(check_dimensions(entries))
    out.append(check_effective_resolution(images["albedo"]))
    out.append(check_metadata(maps))
    if is_cutout:
        out.append(check_cutout_silhouette(opacity_im, images["albedo"]))
    if "scattering" in images:
        out.append(check_scattering(images["scattering"], mask_im=mask_im))
    return out


def overall(checks):
    sts = [c["status"] for c in checks]
    return "fail" if "fail" in sts else ("flag" if "flag" in sts else "pass")
