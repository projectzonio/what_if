"""Original placeholder car: geometry and vehicle parameters (Python stdlib only).

Authoring frame = SDK frame (docs/physics-sdk-v1.md): left-handed, +X right, +Y up, +Z forward, metres, origin on the ground
under the car centre at rest. tools/car-asset/build_car.py mirrors X when writing the glTF (glTF is right-handed, asset front = +Z).
Everything is generated from scratch by code; there is no external input. No brand, logo or real-car reference.
"""
import math

CAR_ID = "nr-placeholder-car"
LENGTH, WIDTH = 4.2, 1.72

# Wheels. Wheel centre at rest sits one radius above the ground; the suspension top attachment is rest-length above the wheel centre.
WHEEL_RADIUS, WHEEL_WIDTH = 0.32, 0.22
WHEELBASE, TRACK = 2.6, 1.6
SUSP_REST, SUSP_TRAVEL = 0.25, 0.15
WHEEL_ORDER = ["FL", "FR", "RL", "RR"]  # index order of VehicleSpec.wheels; L = -X (SDK left), F = +Z

# Rigid body (draft v0). Inertia = solid box 4.2 x 1.3 x 1.8 m, m/12 * (b^2 + c^2), rounded.
MASS_KG = 1200.0
COM = (0.0, 0.50, 0.05)
INERTIA = (1900.0, 2100.0, 500.0)  # Ixx (pitch), Iyy (yaw), Izz (roll)
MAX_STEER_RAD = 0.55

# name, base colour rgba (linear). Front/rear markers: headlight (front, +Z) vs taillight (rear, -Z).
MATERIALS = [
    ("body_paint", (0.62, 0.06, 0.05, 1.0)),
    ("glass", (0.03, 0.05, 0.08, 1.0)),
    ("trim_dark", (0.03, 0.03, 0.035, 1.0)),
    ("headlight", (0.95, 0.90, 0.60, 1.0)),
    ("taillight", (0.85, 0.02, 0.02, 1.0)),
    ("tire", (0.02, 0.02, 0.022, 1.0)),
    ("rim", (0.55, 0.55, 0.58, 1.0)),
]
MAT = {m[0]: i for i, m in enumerate(MATERIALS)}


def r6(v):
    v = round(v, 6)
    return 0.0 if v == 0 else v


def sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


class Mesh:
    """Triangle soup per material (flat shaded). Faces are oriented outward using a hint point inside the (convex) part."""

    def __init__(self, name):
        self.name = name
        self.prims = {}  # material name -> list of triangles (a, b, c)

    def tri(self, mat, a, b, c, inside):
        n = cross(sub(b, a), sub(c, a))
        if dot(n, n) < 1e-18:
            return
        centre = ((a[0] + b[0] + c[0]) / 3, (a[1] + b[1] + c[1]) / 3, (a[2] + b[2] + c[2]) / 3)
        if dot(n, sub(centre, inside)) < 0:
            b, c = c, b
        self.prims.setdefault(mat, []).append((a, b, c))

    def quad(self, mat, a, b, c, d, inside):
        self.tri(mat, a, b, c, inside)
        self.tri(mat, a, c, d, inside)

    def triangle_count(self):
        return sum(len(t) for t in self.prims.values())


def interp(keys, z):
    """Piecewise linear lookup in [(z, value), ...]."""
    if z <= keys[0][0]:
        return keys[0][1]
    for (z0, v0), (z1, v1) in zip(keys, keys[1:]):
        if z <= z1:
            return v0 + (v1 - v0) * (z - z0) / (z1 - z0)
    return keys[-1][1]


def rounded_rect(w, yb, yt, r, k):
    """Cross-section in the XY plane. k = arc segments per corner (k=0: sharp rectangle). Returns [(x, y)]."""
    if k == 0:
        return [(-w, yb), (w, yb), (w, yt), (-w, yt)]
    r = min(r, w, (yt - yb) / 2)
    pts = []
    for cx, cy, a0 in ((w - r, yb + r, -90), (w - r, yt - r, 0), (-w + r, yt - r, 90), (-w + r, yb + r, 180)):
        for i in range(k + 1):
            a = math.radians(a0 + 90.0 * i / k)
            pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts


def loft(mesh, mat, zs, section, inside_y):
    """Closed loft along Z. section(z) -> ring [(x, y)] with a fixed point count; end caps are fans."""
    rings = [[(r6(x), r6(y), r6(z)) for x, y in section(z)] for z in zs]
    n = len(rings[0])
    for i in range(len(zs) - 1):
        for j in range(n):
            a, b = rings[i][j], rings[i][(j + 1) % n]
            c, d = rings[i + 1][(j + 1) % n], rings[i + 1][j]
            mesh.quad(mat, a, b, c, d, (0.0, inside_y, (zs[i] + zs[i + 1]) / 2))
    for ring, z, sgn in ((rings[0], zs[0], -1), (rings[-1], zs[-1], 1)):
        cy = sum(p[1] for p in ring) / n
        centre = (0.0, r6(cy), z)
        for j in range(n):
            mesh.tri(mat, ring[j], ring[(j + 1) % n], centre, (0.0, cy, z - sgn))


def box(mesh, mat, cx, cy, cz, sx, sy, sz):
    hx, hy, hz = sx / 2, sy / 2, sz / 2
    v = [(r6(cx + dx * hx), r6(cy + dy * hy), r6(cz + dz * hz)) for dz in (-1, 1) for dy in (-1, 1) for dx in (-1, 1)]
    ins = (cx, cy, cz)
    for q in ((0, 1, 3, 2), (4, 5, 7, 6), (0, 1, 5, 4), (2, 3, 7, 6), (0, 2, 6, 4), (1, 3, 7, 5)):
        mesh.quad(mat, v[q[0]], v[q[1]], v[q[2]], v[q[3]], ins)


def linspace(a, b, n):
    return [r6(a + (b - a) * i / (n - 1)) for i in range(n)]


# (z, value) profiles of the lower body and the cabin
BODY_W = [(-2.1, 0.76), (-1.8, 0.86), (1.6, 0.86), (2.1, 0.74)]
BODY_YB = [(-2.1, 0.36), (-1.8, 0.28), (1.8, 0.28), (2.1, 0.36)]
BODY_YT = [(-2.1, 0.80), (-1.5, 0.88), (1.0, 0.80), (2.1, 0.62)]
CAB_W = [(-1.05, 0.66), (-0.7, 0.74), (0.5, 0.74), (1.0, 0.66)]
CAB_YT = [(-1.05, 0.95), (-0.7, 1.28), (0.35, 1.30), (1.0, 0.95)]
CAB_Z0, CAB_Z1 = -1.05, 1.0

# render LOD detail: (body stations, cabin stations, arc segments per corner, with spoiler)
LODS = [(34, 17, 3, True), (12, 7, 1, True), (5, 3, 0, False)]


def body_mesh(lod):
    nb, nc, k, spoiler = LODS[lod]
    m = Mesh("body_LOD%d" % lod)
    loft(m, "body_paint", linspace(-LENGTH / 2, LENGTH / 2, nb),
         lambda z: rounded_rect(interp(BODY_W, z), interp(BODY_YB, z), interp(BODY_YT, z), 0.16, k), 0.55)
    loft(m, "glass", linspace(CAB_Z0, CAB_Z1, nc),
         lambda z: rounded_rect(interp(CAB_W, z), 0.80, interp(CAB_YT, z), 0.12, k), 1.0)
    for sx in (-1, 1):
        box(m, "headlight", sx * 0.55, 0.52, 2.09, 0.30, 0.09, 0.06)    # front (+Z): small, pale
        box(m, "taillight", sx * 0.58, 0.66, -2.09, 0.38, 0.12, 0.06)   # rear (-Z): wide, red
    box(m, "trim_dark", 0.0, 0.31, 2.02, 1.30, 0.05, 0.22)               # front splitter
    if spoiler:
        box(m, "trim_dark", 0.0, 1.02, -1.98, 1.50, 0.04, 0.30)          # rear wing
        for sx in (-1, 1):
            box(m, "trim_dark", sx * 0.55, 0.93, -1.98, 0.05, 0.14, 0.12)
    return m


def wheel_mesh(segments=20):
    """Cylinder about the X axis, centred on its pivot, symmetric in X (the same mesh serves left and right)."""
    m = Mesh("wheel")
    r, hw = WHEEL_RADIUS, WHEEL_WIDTH / 2

    def ring(x, rad):
        return [(r6(x), r6(rad * math.cos(2 * math.pi * i / segments)), r6(rad * math.sin(2 * math.pi * i / segments))) for i in range(segments)]

    for sgn in (-1, 1):
        x = sgn * hw
        outer, rim = ring(x, r), ring(x, r * 0.62)
        for i in range(segments):
            j = (i + 1) % segments
            m.quad("tire", outer[i], outer[j], rim[j], rim[i], (sgn * 5.0, 0.0, 0.0))   # tyre sidewall ring
            m.tri("rim", rim[i], rim[j], (r6(x), 0.0, 0.0), (sgn * 5.0, 0.0, 0.0))       # hub disc
    a, b = ring(-hw, r), ring(hw, r)
    for i in range(segments):
        j = (i + 1) % segments
        m.quad("tire", a[i], a[j], b[j], b[i], (0.0, 0.0, 0.0))                          # tread
    for sgn in (-1, 1):                                                                  # 5 spoke lugs per face make spin visible
        for s in range(5):
            ang = 2 * math.pi * s / 5
            lug = Mesh("lug")
            box(lug, "trim_dark", sgn * (hw + 0.006), 0.30 * r * math.cos(ang), 0.30 * r * math.sin(ang), 0.012, 0.05, 0.05)
            m.prims.setdefault("trim_dark", []).extend(lug.prims["trim_dark"])
    return m


# Convex collision hull (not rendered). Stations: (z, half width, bottom y, top y). Convexity is validated by tools/car-asset/validate.py.
HULL = [(-2.1, 0.76, 0.36, 0.80), (-1.7, 0.86, 0.28, 0.967), (-0.9, 0.86, 0.28, 1.30), (0.3, 0.86, 0.28, 1.30),
        (1.3, 0.85, 0.28, 0.95), (2.1, 0.74, 0.36, 0.60)]


def hull_mesh():
    m = Mesh("COL_body")
    zs = [h[0] for h in HULL]
    ring_at = {h[0]: rounded_rect(h[1], h[2], h[3], 0.10, 1) for h in HULL}
    loft(m, "collider", zs, lambda z: ring_at[z], 0.6)
    return m


def wheel_centres():
    """SDK-frame wheel centres by wheel id."""
    hz, hx = WHEELBASE / 2, TRACK / 2
    return {"FL": (-hx, WHEEL_RADIUS, hz), "FR": (hx, WHEEL_RADIUS, hz), "RL": (-hx, WHEEL_RADIUS, -hz), "RR": (hx, WHEEL_RADIUS, -hz)}
