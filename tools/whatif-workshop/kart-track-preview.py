"""Generate 2D plan-view and longitudinal elevation profile PNGs from a KartTrackV2 JSON dump."""
import argparse
import json
import math
import pathlib
from PIL import Image, ImageDraw, ImageFont


def load_font(size):
    for name in ("consola.ttf", "DejaVuSansMono.ttf", "arial.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


def lerp_color(c0, c1, t):
    t = max(0.0, min(1.0, t))
    return tuple(int(round(c0[i] + (c1[i] - c0[i]) * t)) for i in range(3))


def elevation_color(y, max_y=9.0):
    c_low = (59, 130, 246)     # blue at y=0
    c_mid = (16, 185, 129)     # emerald at y=4.5
    c_high = (249, 115, 22)    # orange at y=9.0
    if max_y <= 0:
        return c_low
    t = max(0.0, min(1.0, y / max_y))
    if t <= 0.5:
        return lerp_color(c_low, c_mid, t * 2.0)
    return lerp_color(c_mid, c_high, (t - 0.5) * 2.0)


def draw_dashed_line(draw, p0, p1, fill, width=2, dash=8, gap=6):
    dx = p1[0] - p0[0]
    dz = p1[1] - p0[1]
    dist = math.hypot(dx, dz)
    if dist < 1e-3:
        return
    ux, uz = dx / dist, dz / dist
    pos = 0.0
    while pos < dist:
        end = min(dist, pos + dash)
        a = (p0[0] + ux * pos, p0[1] + uz * pos)
        b = (p0[0] + ux * end, p0[1] + uz * end)
        draw.line([a, b], fill=fill, width=width)
        pos += dash + gap


def render_plan(dump, out_path):
    bw = float(dump["buildingWidth"])
    bd = float(dump["buildingDepth"])
    track = dump["track"]
    analysis = dump["analysis"]

    scale = 9.0
    margin_l, margin_r, margin_t, margin_b = 70, 260, 80, 60
    img_w = int(round(bw * scale)) + margin_l + margin_r
    img_h = int(round(bd * scale)) + margin_t + margin_b

    img = Image.new("RGB", (img_w, img_h), (18, 22, 31))
    draw = ImageDraw.Draw(img)
    font_title = load_font(20)
    font_md = load_font(14)
    font_sm = load_font(12)

    def to_px(x, z):
        return (margin_l + x * scale, margin_t + (bd - z) * scale)

    # 10 m grid
    for gx in range(0, int(bw) + 1, 10):
        p0, p1 = to_px(gx, 0), to_px(gx, bd)
        draw.line([p0, p1], fill=(28, 35, 49), width=1)
        if gx % 20 == 0:
            draw.text((p0[0] - 10, p0[1] + 6), f"{gx}", fill=(120, 138, 166), font=font_sm)
    for gz in range(0, int(bd) + 1, 10):
        p0, p1 = to_px(0, gz), to_px(bw, gz)
        draw.line([p0, p1], fill=(28, 35, 49), width=1)
        if gz % 20 == 0:
            draw.text((margin_l - 34, p0[1] - 7), f"{gz}", fill=(120, 138, 166), font=font_sm)

    # Building footprint
    b0 = to_px(0, bd)
    b1 = to_px(bw, 0)
    draw.rectangle([b0, b1], outline=(110, 135, 170), width=2)

    # Core
    cx0, cz0 = float(dump["coreX"]), float(dump["coreZ"])
    cw, cd = float(dump["coreWidth"]), float(dump["coreDepth"])
    c_tl = to_px(cx0, cz0 + cd)
    c_br = to_px(cx0 + cw, cz0)
    draw.rectangle([c_tl, c_br], fill=(42, 49, 64), outline=(140, 155, 180), width=2)
    draw.text((0.5 * (c_tl[0] + c_br[0]) - 22, 0.5 * (c_tl[1] + c_br[1]) - 8), "CORE", fill=(200, 212, 230), font=font_md)

    # Pit box
    pit = track.get("pitBox") or {}
    if pit.get("width", 0) > 0:
        px0, pz0 = float(pit["x"]), float(pit["z"])
        pw, pd = float(pit["width"]), float(pit["depth"])
        p_tl = to_px(px0, pz0 + pd)
        p_br = to_px(px0 + pw, pz0)
        draw.rectangle([p_tl, p_br], fill=(32, 68, 52), outline=(95, 211, 141), width=2)
        sx, sz = to_px(float(pit["spawnX"]), float(pit["spawnZ"]))
        draw.ellipse([sx - 5, sz - 5, sx + 5, sz + 5], fill=(95, 211, 141))
        draw.line([(sx, sz), (sx + 20, sz)], fill=(95, 211, 141), width=3)
        draw.text((p_tl[0] + 6, p_tl[1] + 4), "PIT BOX", fill=(170, 245, 200), font=font_sm)

    # Walkway
    wx = track.get("walkwayX") or []
    wz = track.get("walkwayZ") or []
    if len(wx) >= 2 and len(wx) == len(wz):
        w_px = int(round(2.0 * scale))
        for i in range(len(wx) - 1):
            p0, p1 = to_px(wx[i], wz[i]), to_px(wx[i + 1], wz[i + 1])
            draw.line([p0, p1], fill=(242, 201, 76), width=w_px)
            r = w_px * 0.5
            draw.ellipse([p0[0] - r, p0[1] - r, p0[0] + r, p0[1] + r], fill=(242, 201, 76))
        ex, ez = to_px(float(dump["elevatorX"]), float(dump["elevatorZ"]))
        draw.ellipse([ex - 6, ez - 6, ex + 6, ez + 6], fill=(255, 140, 66), outline=(255, 255, 255), width=1)
        draw.text((ex + 10, ez - 8), "e1", fill=(255, 200, 140), font=font_sm)

    # Track segments sorted by height so overpasses draw over underpasses
    cx = track["centerlineX"]
    cy = track["centerlineY"]
    cz = track["centerlineZ"]
    lb = track["leftBarriers"]
    rb = track["rightBarriers"]
    tw = float(track["width"])
    n = len(cx) - 1

    segs = []
    for i in range(n):
        ym = 0.5 * (cy[i] + cy[i + 1])
        segs.append((ym, i))
    segs.sort(key=lambda t: t[0])

    hw = tw * 0.5
    curb_hw = hw + 0.65

    # Smooth vertex left-normals so adjacent track quads meet without corner seams.
    left_nx = []
    left_nz = []
    for i in range(n):
        ip = (i - 1 + n) % n
        dx0, dz0 = cx[i + 1] - cx[i], cz[i + 1] - cz[i]
        dxp, dzp = cx[i] - cx[ip], cz[i] - cz[ip]
        l0 = math.hypot(dx0, dz0) or 1.0
        lp = math.hypot(dxp, dzp) or 1.0
        tx = dx0 / l0 + dxp / lp
        tz = dz0 / l0 + dzp / lp
        tl = math.hypot(tx, tz)
        if tl < 1e-4:
            tx, tz = dx0 / l0, dz0 / l0
        else:
            tx, tz = tx / tl, tz / tl
        left_nx.append(-tz)
        left_nz.append(tx)
    left_nx.append(left_nx[0])
    left_nz.append(left_nz[0])

    # Pass 1: subtle drop shadows under elevated sections before drawing road surfaces.
    for ym, i in segs:
        if ym < 1.0:
            continue
        x0, z0 = cx[i], cz[i]
        x1, z1 = cx[i + 1], cz[i + 1]
        lx0, lz0 = left_nx[i], left_nz[i]
        lx1, lz1 = left_nx[i + 1], left_nz[i + 1]
        s_off = 0.85
        sh_poly = [
            to_px(x0 + lx0 * (hw + 0.5) + s_off, z0 + lz0 * (hw + 0.5) - s_off),
            to_px(x1 + lx1 * (hw + 0.5) + s_off, z1 + lz1 * (hw + 0.5) - s_off),
            to_px(x1 - lx1 * (hw + 0.5) + s_off, z1 - lz1 * (hw + 0.5) - s_off),
            to_px(x0 - lx0 * (hw + 0.5) + s_off, z0 - lz0 * (hw + 0.5) - s_off),
        ]
        draw.polygon(sh_poly, fill=(8, 10, 15))

    # Pass 2: road quads, centerlines, and barriers sorted by elevation.
    for ym, i in segs:
        x0, z0 = cx[i], cz[i]
        x1, z1 = cx[i + 1], cz[i + 1]
        lx0, lz0 = left_nx[i], left_nz[i]
        lx1, lz1 = left_nx[i + 1], left_nz[i + 1]

        road_poly = [
            to_px(x0 + lx0 * hw, z0 + lz0 * hw),
            to_px(x1 + lx1 * hw, z1 + lz1 * hw),
            to_px(x1 - lx1 * hw, z1 - lz1 * hw),
            to_px(x0 - lx0 * hw, z0 - lz0 * hw),
        ]
        col = elevation_color(ym, max(9.0, float(analysis["maxTrackY"])))
        draw.polygon(road_poly, fill=col)

        draw.line([to_px(x0, z0), to_px(x1, z1)], fill=(235, 240, 250), width=1)

        l_kind = lb[i] if i < len(lb) else "tyres"
        r_kind = rb[i] if i < len(rb) else "tyres"
        l_col = (226, 232, 240) if l_kind == "guardrail" else (244, 63, 94)
        r_col = (226, 232, 240) if r_kind == "guardrail" else (244, 63, 94)
        l_p0, l_p1 = to_px(x0 + lx0 * curb_hw, z0 + lz0 * curb_hw), to_px(x1 + lx1 * curb_hw, z1 + lz1 * curb_hw)
        r_p0, r_p1 = to_px(x0 - lx0 * curb_hw, z0 - lz0 * curb_hw), to_px(x1 - lx1 * curb_hw, z1 - lz1 * curb_hw)
        if l_kind == "guardrail":
            draw.line([l_p0, l_p1], fill=l_col, width=2)
        else:
            draw_dashed_line(draw, l_p0, l_p1, l_col, width=3, dash=4, gap=4)
        if r_kind == "guardrail":
            draw.line([r_p0, r_p1], fill=r_col, width=2)
        else:
            draw_dashed_line(draw, r_p0, r_p1, r_col, width=3, dash=4, gap=4)

    # Direction arrows along centerline every ~35 samples
    for i in range(5, n, 35):
        x0, z0 = cx[i], cz[i]
        x1, z1 = cx[i + 1], cz[i + 1]
        dx, dz = x1 - x0, z1 - z0
        sl = math.hypot(dx, dz)
        if sl < 1e-4:
            continue
        ux, uz = dx / sl, dz / sl
        lx, lz = -uz, ux
        tip = to_px(x0 + ux * 2.2, z0 + uz * 2.2)
        w1 = to_px(x0 - ux * 1.2 + lx * 1.3, z0 - uz * 1.2 + lz * 1.3)
        w2 = to_px(x0 - ux * 1.2 - lx * 1.3, z0 - uz * 1.2 - lz * 1.3)
        draw.polygon([tip, w1, w2], fill=(255, 255, 255))

    # Bridge pillars
    for br in track.get("bridges") or []:
        for p in br.get("pillars") or []:
            px, pz = to_px(p["x"], p["z"])
            pr = max(4.0, float(p["radius"]) * scale)
            draw.ellipse([px - pr, pz - pr, px + pr, pz + pr], fill=(255, 255, 255), outline=(220, 38, 38), width=2)

    # Crossings
    for idx, cr in enumerate(analysis.get("crossings") or [], start=1):
        px, pz = to_px(cr["x"], cr["z"])
        r = 18
        draw.ellipse([px - r, pz - r, px + r, pz + r], outline=(250, 204, 21), width=3)
        label = f"X{idx}: {cr['highY']:.1f}/{cr['lowY']:.1f}m (dY={cr['heightDiffMeters']:.1f}m)"
        draw.rectangle([px + 20, pz - 12, px + 24 + len(label) * 7, pz + 8], fill=(18, 22, 31))
        draw.text((px + 22, pz - 9), label, fill=(250, 204, 21), font=font_sm)

    # Header & sidebar legend
    draw.text((margin_l, 22), "What If Workshop - Kart Track v2 (Floor 5, 160x120x12 m)", fill=(240, 245, 255), font=font_title)
    draw.text(
        (margin_l, 48),
        f"Length: {track['lengthMeters']:.2f} m | Crossings: {analysis['crossingCount']} | MaxGrade: {analysis['maxGrade']*100:.2f}% | MinRv: {analysis['minVerticalRadiusMeters']:.1f} m | Headroom: {analysis['minCeilingClearanceMeters']:.2f} m",
        fill=(180, 198, 224),
        font=font_md,
    )

    lx0 = img_w - margin_r + 24
    ly = margin_t + 10
    draw.text((lx0, ly), "ELEVATION (y)", fill=(235, 240, 250), font=font_md)
    ly += 24
    for step in range(90):
        frac = 1.0 - step / 89.0
        col = elevation_color(frac * 9.0, 9.0)
        draw.line([(lx0, ly + step * 2), (lx0 + 24, ly + step * 2)], fill=col, width=2)
    draw.text((lx0 + 32, ly - 4), "9.0 m (upper)", fill=(249, 115, 22), font=font_sm)
    draw.text((lx0 + 32, ly + 84), "4.5 m (mid)", fill=(16, 185, 129), font=font_sm)
    draw.text((lx0 + 32, ly + 170), "0.0 m (ground)", fill=(59, 130, 246), font=font_sm)

    ly += 215
    draw.text((lx0, ly), "ELEMENTS", fill=(235, 240, 250), font=font_md)
    ly += 26
    draw.line([(lx0, ly + 6), (lx0 + 26, ly + 6)], fill=(226, 232, 240), width=3)
    draw.text((lx0 + 34, ly), "Guardrail (0.75 m)", fill=(210, 220, 235), font=font_sm)
    ly += 24
    draw_dashed_line(draw, (lx0, ly + 6), (lx0 + 26, ly + 6), (244, 63, 94), width=3, dash=4, gap=4)
    draw.text((lx0 + 34, ly), "Tyres (0.70 m)", fill=(210, 220, 235), font=font_sm)
    ly += 24
    draw.ellipse([lx0 + 8, ly + 2, lx0 + 18, ly + 12], fill=(255, 255, 255), outline=(220, 38, 38), width=2)
    draw.text((lx0 + 34, ly), "Bridge pillar", fill=(210, 220, 235), font=font_sm)
    ly += 24
    draw.ellipse([lx0 + 6, ly, lx0 + 20, ly + 14], outline=(250, 204, 21), width=2)
    draw.text((lx0 + 34, ly), "Grade-sep crossing", fill=(210, 220, 235), font=font_sm)
    ly += 24
    draw.rectangle([lx0 + 3, ly + 2, lx0 + 23, ly + 12], fill=(242, 201, 76))
    draw.text((lx0 + 34, ly), "Walkway (e1 -> pit)", fill=(210, 220, 235), font=font_sm)

    ly += 38
    draw.text((lx0, ly), "LEVELS", fill=(235, 240, 250), font=font_md)
    for lv in track.get("levels") or []:
        ly += 22
        draw.text((lx0, ly), f"{lv['name']} ({lv['elevationMeters']:.1f}m): {lv['lengthMeters']:.1f} m", fill=(180, 198, 224), font=font_sm)

    img.save(out_path)


def render_profile(dump, out_path):
    track = dump["track"]
    analysis = dump["analysis"]
    clear_h = float(dump["clearHeightMeters"])
    cx = track["centerlineX"]
    cy = track["centerlineY"]
    cz = track["centerlineZ"]
    n = len(cx) - 1

    cum_s = [0.0]
    for i in range(n):
        ds = math.sqrt((cx[i + 1] - cx[i]) ** 2 + (cy[i + 1] - cy[i]) ** 2 + (cz[i + 1] - cz[i]) ** 2)
        cum_s.append(cum_s[-1] + ds)
    total_s = cum_s[-1]

    img_w, img_h = 1600, 720
    margin_l, margin_r, margin_t, margin_b = 80, 50, 80, 90
    plot_w = img_w - margin_l - margin_r
    plot_h = img_h - margin_t - margin_b
    y_min, y_max = -0.6, 12.6

    img = Image.new("RGB", (img_w, img_h), (18, 22, 31))
    draw = ImageDraw.Draw(img)
    font_title = load_font(20)
    font_md = load_font(14)
    font_sm = load_font(12)

    def to_px(s, y):
        px = margin_l + (s / max(1.0, total_s)) * plot_w
        py = margin_t + ((y_max - y) / (y_max - y_min)) * plot_h
        return (px, py)

    # Headroom zone [clear_h - 2.5, clear_h]
    hz_tl = to_px(0.0, clear_h)
    hz_br = to_px(total_s, clear_h - 2.5)
    draw.rectangle([hz_tl, hz_br], fill=(55, 28, 36))
    draw.text((margin_l + 10, hz_tl[1] + 8), f"Ceiling headroom buffer >= 2.5 m (max road y <= {clear_h - 2.5:.1f} m)", fill=(248, 150, 150), font=font_sm)

    # Horizontal level lines
    for y_ref, label, col in (
        (0.0, "0.0 m (ground)", (90, 140, 220)),
        (4.5, "4.5 m (mid)", (40, 180, 130)),
        (9.0, "9.0 m (upper)", (249, 130, 50)),
        (clear_h, f"{clear_h:.1f} m (ceiling slab)", (248, 113, 113)),
    ):
        p0, p1 = to_px(0.0, y_ref), to_px(total_s, y_ref)
        if y_ref == clear_h:
            draw.line([p0, p1], fill=col, width=3)
        else:
            draw_dashed_line(draw, p0, p1, col, width=1, dash=8, gap=6)
        draw.text((margin_l - 72, p0[1] - 7), f"{y_ref:.1f}m", fill=col, font=font_sm)
        lbl_x = margin_l + 10 if y_ref < 10.0 else img_w - margin_r - 195
        draw.text((lbl_x, p0[1] - 16), label, fill=col, font=font_sm)

    # Arc-length grid
    for s_tick in range(0, int(total_s) + 1, 100):
        p0, p1 = to_px(s_tick, y_min), to_px(s_tick, y_max)
        draw.line([p0, p1], fill=(28, 35, 49), width=1)
        draw.text((p0[0] - 12, margin_t + plot_h + 8), f"{s_tick} m", fill=(140, 158, 184), font=font_sm)

    draw.rectangle([to_px(0.0, y_max), to_px(total_s, y_min)], outline=(110, 135, 170), width=2)

    # Deck thickness under elevated segments
    deck_t = 0.6
    for br in track.get("bridges") or []:
        deck_t = float(br.get("deckThickness") or 0.6)
        break
    for i in range(n):
        ym = 0.5 * (cy[i] + cy[i + 1])
        if ym >= 1.0:
            poly = [
                to_px(cum_s[i], cy[i]),
                to_px(cum_s[i + 1], cy[i + 1]),
                to_px(cum_s[i + 1], cy[i + 1] - deck_t),
                to_px(cum_s[i], cy[i] - deck_t),
            ]
            draw.polygon(poly, fill=(85, 96, 114))

    # Track profile curve
    for i in range(n):
        ym = 0.5 * (cy[i] + cy[i + 1])
        col = elevation_color(ym, max(9.0, float(analysis["maxTrackY"])))
        draw.line([to_px(cum_s[i], cy[i]), to_px(cum_s[i + 1], cy[i + 1])], fill=col, width=4)

    # Bridge spans
    for br in track.get("bridges") or []:
        p0 = to_px(br["startMeters"], 0.4)
        p1 = to_px(br["endMeters"], 0.4)
        draw.line([p0, p1], fill=(160, 175, 195), width=2)
        draw.text((0.5 * (p0[0] + p1[0]) - 28, p0[1] - 18), br["id"], fill=(200, 212, 230), font=font_sm)

    # Crossing markers
    for idx, cr in enumerate(analysis.get("crossings") or [], start=1):
        for s_pos, y_pos, role in (
            (cr["highArcMeters"], cr["highY"], "OVER"),
            (cr["lowArcMeters"], cr["lowY"], "UNDER"),
        ):
            pt = to_px(s_pos, y_pos)
            draw.ellipse([pt[0] - 5, pt[1] - 5, pt[0] + 5, pt[1] + 5], fill=(250, 204, 21), outline=(18, 22, 31), width=1)
            draw.text((pt[0] - 26, pt[1] - 22), f"X{idx} {role}", fill=(250, 204, 21), font=font_sm)

    draw.text((margin_l, 22), "What If Workshop - Kart Track v2 Longitudinal Profile y(s)", fill=(240, 245, 255), font=font_title)
    draw.text(
        (margin_l, 48),
        f"Total: {total_s:.2f} m | MaxGrade: {analysis['maxGrade']*100:.2f}% (limit 12%) | MinRv: {analysis['minVerticalRadiusMeters']:.1f} m (limit >= 60 m) | MinCrossingDiff: {analysis['minCrossingHeightDiffMeters']:.2f} m (limit >= 3.6 m)",
        fill=(180, 198, 224),
        font=font_md,
    )
    draw.text((margin_l, img_h - 36), "Arc length s [m] (s=0 at pit straight)", fill=(160, 178, 205), font=font_md)
    img.save(out_path)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input_pos", nargs="?", help="Path to KartTrackV2 JSON dump.")
    parser.add_argument("--input", dest="input_opt", help="Path to KartTrackV2 JSON dump.")
    parser.add_argument("--out-dir", default="artifacts/kart-track-v2", help="Output directory for preview PNGs.")
    args = parser.parse_args()

    dump_path = pathlib.Path(args.input_opt or args.input_pos or "artifacts/kart-track-v2/dump.json")
    out_dir = pathlib.Path(args.out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    dump = json.loads(dump_path.read_text(encoding="utf-8"))
    plan_path = out_dir / "kart-track-v2-plan.png"
    profile_path = out_dir / "kart-track-v2-profile.png"
    render_plan(dump, plan_path)
    render_profile(dump, profile_path)
    print(f"PREVIEW wrote {plan_path} and {profile_path}")


if __name__ == "__main__":
    main()
