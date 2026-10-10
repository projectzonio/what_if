"""Original benchmark playground: geometry and layout source (Python stdlib only).

Units: meters. Axes: glTF 2.0 convention, right-handed, +Y up, forward is -Z.
Everything here is authored from scratch by code; there are no external inputs. Randomness uses
random.Random(SEED).random() only, whose sequence is stable across Python 3 versions.
"""
import math
import random

SEED = 20261010
SCENE_ID = "nr-bench-playground-v1"
ROAD_WIDTH = 8.0
ROAD_Y = 0.02  # road surface sits 2 cm above the ground plane to avoid z-fighting
# Road centerline: rounded rectangle with half extents LOOP_HX/LOOP_HZ and corner radius LOOP_R.
LOOP_HX, LOOP_HZ, LOOP_R = 90.0, 60.0, 30.0
GROUND_HALF = 220.0
ROUTE_SECONDS = 120
CAMERA_HEIGHT = 2.4
CAMERA_LOOK_HEIGHT = 1.2
CAMERA_LOOK_AHEAD = 20.0
CAMERA_FOV_Y_DEG = 60.0
BUILDING_COUNT = 44
TREE_COUNT = 80
LAMP_COUNT = 24

# name, base color rgba (linear), texture name or None
MATERIALS = [
    ("asphalt", (0.30, 0.30, 0.32, 1.0), "checker_asphalt"),
    ("grass", (0.22, 0.42, 0.18, 1.0), None),
    ("wall_a", (0.72, 0.68, 0.60, 1.0), None),
    ("wall_b", (0.55, 0.45, 0.40, 1.0), None),
    ("wall_c", (0.50, 0.58, 0.66, 1.0), None),
    ("roof", (0.35, 0.18, 0.15, 1.0), None),
    ("foliage", (0.12, 0.38, 0.14, 1.0), None),
    ("trunk", (0.32, 0.22, 0.12, 1.0), None),
    ("metal", (0.45, 0.45, 0.47, 1.0), None),
    ("car_body", (0.80, 0.08, 0.06, 1.0), None),
    ("car_dark", (0.05, 0.05, 0.06, 1.0), None),
]
MAT = {m[0]: i for i, m in enumerate(MATERIALS)}


def checker_pixels(size=64, cell=8):
    """RGB checker (own pattern) used as the single texture. Returns width, height, rows of bytes."""
    rows = []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            v = 205 if ((x // cell) + (y // cell)) % 2 == 0 else 255
            row += bytes((v, v, v))
        rows.append(bytes(row))
    return size, size, rows


# A mesh is {"name", "prims": [{"material", "pos", "nrm", "uv", "idx"}]}; winding is counter-clockwise (front).

def _prim(material):
    return {"material": material, "pos": [], "nrm": [], "uv": [], "idx": []}


def _quad(p, a, b, c, d, n, uv=((0, 0), (1, 0), (1, 1), (0, 1))):
    base = len(p["pos"])
    for v, t in zip((a, b, c, d), uv):
        p["pos"].append(v)
        p["nrm"].append(n)
        p["uv"].append(t)
    p["idx"] += [base, base + 1, base + 2, base, base + 2, base + 3]


def box(p, cx, cy, cz, sx, sy, sz, top=True):
    x0, x1, y0, y1, z0, z1 = cx - sx / 2, cx + sx / 2, cy - sy / 2, cy + sy / 2, cz - sz / 2, cz + sz / 2
    _quad(p, (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1), (0, 0, 1))
    _quad(p, (x1, y0, z0), (x0, y0, z0), (x0, y1, z0), (x1, y1, z0), (0, 0, -1))
    _quad(p, (x1, y0, z1), (x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (1, 0, 0))
    _quad(p, (x0, y0, z0), (x0, y0, z1), (x0, y1, z1), (x0, y1, z0), (-1, 0, 0))
    if top:
        _quad(p, (x0, y1, z1), (x1, y1, z1), (x1, y1, z0), (x0, y1, z0), (0, 1, 0))


def prism(p, cx, y0, cz, r, h, sides):
    """Cylinder with a top cap and no bottom cap, flat-shaded sides."""
    ring = [(cx + r * math.cos(2 * math.pi * i / sides), cz + r * math.sin(2 * math.pi * i / sides)) for i in range(sides)]
    for i in range(sides):
        (xa, za), (xb, zb) = ring[i], ring[(i + 1) % sides]
        am = 2 * math.pi * (i + 0.5) / sides
        _quad(p, (xb, y0, zb), (xa, y0, za), (xa, y0 + h, za), (xb, y0 + h, zb), (math.cos(am), 0.0, math.sin(am)))
    base = len(p["pos"])
    p["pos"].append((cx, y0 + h, cz)); p["nrm"].append((0, 1, 0)); p["uv"].append((0.5, 0.5))
    for x, z in ring:
        p["pos"].append((x, y0 + h, z)); p["nrm"].append((0, 1, 0)); p["uv"].append((0.5, 0.5))
    for i in range(sides):
        p["idx"] += [base, base + 1 + (i + 1) % sides, base + 1 + i]


def cone(p, cx, y0, cz, r, h, sides):
    ring = [(cx + r * math.cos(2 * math.pi * i / sides), cz + r * math.sin(2 * math.pi * i / sides)) for i in range(sides)]
    slope = r / h
    ln = math.sqrt(1 + slope * slope)
    for i in range(sides):
        (xa, za), (xb, zb) = ring[i], ring[(i + 1) % sides]
        am = 2 * math.pi * (i + 0.5) / sides
        n = (math.cos(am) / ln, slope / ln, math.sin(am) / ln)
        base = len(p["pos"])
        for v, t in (((xb, y0, zb), (1, 0)), ((xa, y0, za), (0, 0)), ((cx, y0 + h, cz), (0.5, 1))):
            p["pos"].append(v); p["nrm"].append(n); p["uv"].append(t)
        p["idx"] += [base, base + 1, base + 2]


def gable_roof(p, cx, y0, cz, sx, sz, h):
    x0, x1, z0, z1, ym = cx - sx / 2, cx + sx / 2, cz - sz / 2, cz + sz / 2, y0 + h
    s = h / (sx / 2)
    ln = math.sqrt(1 + s * s)
    _quad(p, (x0, y0, z1), (cx, ym, z1), (cx, ym, z0), (x0, y0, z0), (-s / ln, 1 / ln, 0))
    _quad(p, (cx, ym, z1), (x1, y0, z1), (x1, y0, z0), (cx, ym, z0), (s / ln, 1 / ln, 0))
    for z, n, order in ((z1, (0, 0, 1), (0, 1, 2)), (z0, (0, 0, -1), (1, 0, 2))):
        base = len(p["pos"])
        for v in ((x0, y0, z), (x1, y0, z), (cx, ym, z)):
            p["pos"].append(v); p["nrm"].append(n); p["uv"].append((0, 0))
        p["idx"] += [base + o for o in order]


# ---- road centerline ----

def loop_centerline():
    """Closed centerline polyline of the rounded rectangle.
    Returns ([(x, z, tangent_x, tangent_z)], total length). The loop is traversed east side (heading -Z),
    north side (heading -X), west side (+Z), south side (+X); the first point is (LOOP_HX, LOOP_HZ - LOOP_R)."""
    hx, hz, r = LOOP_HX, LOOP_HZ, LOOP_R
    sx, sz = hx - r, hz - r  # corner arc centers at (+-sx, +-sz)
    arc_steps = 8
    pts = []

    def straight(x0, z0, x1, z1, n):
        for i in range(n):
            t = i / n
            pts.append((x0 + (x1 - x0) * t, z0 + (z1 - z0) * t))

    def arc(cx, cz, a0, a1):
        for i in range(arc_steps):
            a = a0 + (a1 - a0) * i / arc_steps
            pts.append((cx + r * math.cos(a), cz + r * math.sin(a)))

    straight(hx, sz, hx, -sz, 10)               # east side, heading -Z (passes through (hx, 0))
    arc(sx, -sz, 0.0, -math.pi / 2)             # NE corner
    straight(sx, -hz, -sx, -hz, 14)             # north side, heading -X
    arc(-sx, -sz, -math.pi / 2, -math.pi)       # NW corner
    straight(-hx, -sz, -hx, sz, 10)             # west side, heading +Z
    arc(-sx, sz, math.pi, math.pi / 2)          # SW corner
    straight(-sx, hz, sx, hz, 14)               # south side, heading +X
    arc(sx, sz, math.pi / 2, 0.0)               # SE corner
    n = len(pts)
    out = []
    length = 0.0
    for i in range(n):
        x, z = pts[i]
        xn, zn = pts[(i + 1) % n]
        d = math.hypot(xn - x, zn - z)
        out.append((x, z, (xn - x) / d, (zn - z) / d))
        length += d
    return out, length


# ---- unique meshes ----

def mesh_ground():
    p = _prim(MAT["grass"])
    h = GROUND_HALF
    _quad(p, (-h, 0, h), (h, 0, h), (h, 0, -h), (-h, 0, -h), (0, 1, 0))
    return {"name": "ground", "prims": [p]}


def mesh_road():
    p = _prim(MAT["asphalt"])
    cl, _ = loop_centerline()
    n = len(cl)
    hw = ROAD_WIDTH / 2
    dist = 0.0
    for i in range(n):
        x, z, tx, tz = cl[i]
        xn, zn, txn, tzn = cl[(i + 1) % n]
        seg = math.hypot(xn - x, zn - z)
        lx, lz = tz, -tx          # left of heading when seen from +Y (heading -Z gives left = -X)
        lxn, lzn = tzn, -txn
        a = (x + lx * hw, ROAD_Y, z + lz * hw)
        b = (x - lx * hw, ROAD_Y, z - lz * hw)
        c = (xn - lxn * hw, ROAD_Y, zn - lzn * hw)
        d = (xn + lxn * hw, ROAD_Y, zn + lzn * hw)
        v0, v1 = dist / 8.0, (dist + seg) / 8.0
        base = len(p["pos"])
        for v, t in ((a, (0, v0)), (b, (1, v0)), (c, (1, v1)), (d, (0, v1))):
            p["pos"].append(v); p["nrm"].append((0, 1, 0)); p["uv"].append(t)
        p["idx"] += [base, base + 1, base + 2, base, base + 2, base + 3]
        dist += seg
    return {"name": "road_loop", "prims": [p]}


def mesh_building(name, wall, sx, sy, sz, roof_h):
    w = _prim(MAT[wall])
    box(w, 0, sy / 2, 0, sx, sy, sz, top=(roof_h == 0))
    prims = [w]
    if roof_h > 0:
        r = _prim(MAT["roof"])
        gable_roof(r, 0, sy, 0, sx, sz, roof_h)
        prims.append(r)
    return {"name": name, "prims": prims}


def mesh_tree():
    t = _prim(MAT["trunk"])
    prism(t, 0, 0, 0, 0.25, 1.8, 6)
    f = _prim(MAT["foliage"])
    cone(f, 0, 1.4, 0, 1.6, 4.2, 8)
    return {"name": "tree_conifer", "prims": [t, f]}


def mesh_lamp():
    m = _prim(MAT["metal"])
    prism(m, 0, 0, 0, 0.08, 6.0, 6)
    box(m, 0.5, 6.0, 0, 1.2, 0.12, 0.3)
    return {"name": "lamp_post", "prims": [m]}


def mesh_car():
    """Placeholder car, 1.8 m wide, 4.2 m long, nose toward -Z. Blocky on purpose; not a vehicle model."""
    body = _prim(MAT["car_body"])
    box(body, 0, 0.62, 0, 1.8, 0.6, 4.2)
    box(body, 0, 1.12, 0.2, 1.5, 0.45, 2.0)
    dark = _prim(MAT["car_dark"])
    for wx in (-0.95, 0.95):
        for wz in (-1.35, 1.35):
            box(dark, wx, 0.32, wz, 0.2, 0.64, 0.64)
    return {"name": "placeholder_car", "prims": [body, dark]}


def unique_meshes():
    return [
        mesh_ground(), mesh_road(),
        mesh_building("building_small", "wall_a", 10.0, 7.0, 12.0, 2.5),
        mesh_building("building_mid", "wall_b", 14.0, 12.0, 14.0, 3.0),
        mesh_building("building_tall", "wall_c", 12.0, 22.0, 12.0, 0.0),
        mesh_tree(), mesh_lamp(), mesh_car(),
    ]


# ---- layout ----

def _dist_to_loop(x, z, cl):
    return min(math.hypot(x - cx, z - cz) for cx, cz, _, _ in cl)


def layout():
    """Returns (instances, centerline, loop length). Instance: id, mesh, category, t, yaw (deg, about +Y), s, collision."""
    rnd = random.Random(SEED).random
    cl, length = loop_centerline()
    inst = [
        dict(id="ground_0", mesh="ground", category="ground", t=(0.0, 0.0, 0.0), yaw=0.0, s=(1, 1, 1), collision="static_plane_proxy"),
        dict(id="road_0", mesh="road_loop", category="road", t=(0.0, 0.0, 0.0), yaw=0.0, s=(1, 1, 1), collision="none_visual_only_drivable_surface"),
        dict(id="car_0", mesh="placeholder_car", category="vehicle", t=(LOOP_HX, 0.0, 0.0), yaw=0.0, s=(1, 1, 1), collision="vehicle_proxy_box_1.8x1.4x4.2"),
    ]
    kinds = ["building_small", "building_mid", "building_tall"]
    buildings = []
    tries = 0
    while len(buildings) < BUILDING_COUNT and tries < 5000:
        tries += 1
        x = (rnd() * 2 - 1) * (GROUND_HALF - 20)
        z = (rnd() * 2 - 1) * (GROUND_HALF - 20)
        if _dist_to_loop(x, z, cl) < 22.0:
            continue
        if any(math.hypot(x - px, z - pz) < 26.0 for px, pz in buildings):
            continue
        kind = kinds[min(2, int(rnd() * 3))]
        yaw = float(min(3, int(rnd() * 4)) * 90)
        inst.append(dict(id=f"building_{len(buildings):02d}", mesh=kind, category="building", t=(round(x, 3), 0.0, round(z, 3)), yaw=yaw, s=(1, 1, 1), collision="static_box_proxy"))
        buildings.append((x, z))
    trees = []
    tries = 0
    while len(trees) < TREE_COUNT and tries < 20000:
        tries += 1
        x = (rnd() * 2 - 1) * (GROUND_HALF - 8)
        z = (rnd() * 2 - 1) * (GROUND_HALF - 8)
        d = _dist_to_loop(x, z, cl)
        if d < 8.0 or d > 45.0:
            continue
        if any(math.hypot(x - px, z - pz) < 14.0 for px, pz in buildings):
            continue
        if any(math.hypot(x - px, z - pz) < 4.0 for px, pz in trees):
            continue
        sc = round(0.8 + rnd() * 0.6, 3)
        yaw = round(rnd() * 360, 2)
        inst.append(dict(id=f"tree_{len(trees):02d}", mesh="tree_conifer", category="vegetation", t=(round(x, 3), 0.0, round(z, 3)), yaw=yaw, s=(sc, sc, sc), collision="trunk_cylinder_proxy_r0.25_h1.8"))
        trees.append((x, z))
    n = len(cl)
    step = max(1, n // LAMP_COUNT)
    off = ROAD_WIDTH / 2 + 1.2
    k = 0
    for idx in range(0, n, step):
        if k >= LAMP_COUNT:
            break
        x, z, tx, tz = cl[idx]
        lx, lz = tz, -tx           # left of heading; lamps stand on the left edge, arm (+X local) points to the road
        # yaw about +Y rotates local +X to (cos yaw, 0, -sin yaw); we want it to point to (-lx, -lz).
        yaw = round(math.degrees(math.atan2(lz, -lx)), 3)
        inst.append(dict(id=f"lamp_{k:02d}", mesh="lamp_post", category="prop", t=(round(x + lx * off, 3), 0.0, round(z + lz * off, 3)), yaw=yaw, s=(1, 1, 1), collision="pole_cylinder_proxy_r0.08_h6"))
        k += 1
    return inst, cl, length


def camera_keys(cl, length):
    """Keyframes at 1 s spacing (t = 0..120) along the centerline at constant speed, exactly one lap.
    Starts at the car (LOOP_HX, 0). look_at is the point CAMERA_LOOK_AHEAD meters further along the loop."""
    n = len(cl)
    seglen = [math.hypot(cl[(i + 1) % n][0] - cl[i][0], cl[(i + 1) % n][1] - cl[i][1]) for i in range(n)]
    speed = length / ROUTE_SECONDS

    def at(s):
        s %= length
        i = 0
        while s > seglen[i]:
            s -= seglen[i]
            i += 1
        f = s / seglen[i]
        a, b = cl[i], cl[(i + 1) % n]
        return a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f

    s0 = 0.0
    for i in range(n):
        if abs(cl[i][0] - LOOP_HX) < 1e-9 and abs(cl[i][1]) < 1e-9:
            break
        s0 += seglen[i]
    keys = []
    for k in range(ROUTE_SECONDS + 1):
        x, z = at(s0 + speed * k)
        lx, lz = at(s0 + speed * k + CAMERA_LOOK_AHEAD)
        keys.append({"t": float(k), "position": [round(x, 4), CAMERA_HEIGHT, round(z, 4)], "look_at": [round(lx, 4), CAMERA_LOOK_HEIGHT, round(lz, 4)]})
    return keys, speed
