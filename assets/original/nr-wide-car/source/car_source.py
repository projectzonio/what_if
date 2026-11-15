"""Second original test car (RG-053): a longer, wider, heavier variant of the placeholder (Python stdlib only).

Derived from our own placeholder generator (assets/original/nr-placeholder-car/source/car_source.py): that module is loaded as a
private copy, its body and hull meshes are stretched in X/Z, the wheels are rebuilt with a bigger radius and width. It exists so the
tests prove that the spawner follows the package (wheelbase, track, wheel radius, mass) without private data. No external input.
Authoring frame = SDK frame, same as the placeholder (+X right, +Y up, +Z forward, metres, origin on the ground under the car centre).
"""
import importlib.util
from pathlib import Path

_BASE = Path(__file__).resolve().parents[2] / "nr-placeholder-car" / "source" / "car_source.py"
_spec = importlib.util.spec_from_file_location("car_source_base_private", _BASE)
_B = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_B)

CAR_ID = "nr-wide-car"
MOD_NAME = "NightRacer wide test car"
MOD_AUTHOR = "Claude Sonnet 5.5 (agent claude) for the NightRacer owner, ticket RG-053"
VEHICLE_NOTE = "Draft v0 of the second original test car (RG-053): longer wheelbase, wider track, bigger wheels, heavier than the placeholder."

SX, SZ = 1.90 / 1.72, 4.80 / 4.20  # body stretch: width 1.72 -> 1.90 m, length 4.20 -> 4.80 m
WHEEL_RADIUS, WHEEL_WIDTH = 0.36, 0.26
WHEELBASE, TRACK = 3.0, 1.8
SUSP_REST, SUSP_TRAVEL = 0.28, 0.16
WHEEL_ORDER = _B.WHEEL_ORDER

# Solid box 4.8 x 1.3 x 1.9 m, m/12 * (b^2 + c^2), rounded.
MASS_KG = 1500.0
COM = (0.0, 0.52, 0.05)
INERTIA = (3100.0, 3300.0, 660.0)
MAX_STEER_RAD = 0.50

MATERIALS = [(n, (0.05, 0.18, 0.60, 1.0) if n == "body_paint" else rgba) for n, rgba in _B.MATERIALS]

r6, sub, cross, dot, Mesh = _B.r6, _B.sub, _B.cross, _B.dot, _B.Mesh

_B.WHEEL_RADIUS, _B.WHEEL_WIDTH = WHEEL_RADIUS, WHEEL_WIDTH  # the base wheel generator reads these module globals


def _stretch(mesh):
    out = Mesh(mesh.name)
    for mat, tris in mesh.prims.items():
        out.prims[mat] = [tuple((r6(v[0] * SX), v[1], r6(v[2] * SZ)) for v in t) for t in tris]
    return out


def body_mesh(lod):
    return _stretch(_B.body_mesh(lod))


def hull_mesh():
    return _stretch(_B.hull_mesh())


def wheel_mesh():
    return _B.wheel_mesh()


def wheel_centres():
    hz, hx = WHEELBASE / 2, TRACK / 2
    return {"FL": (-hx, WHEEL_RADIUS, hz), "FR": (hx, WHEEL_RADIUS, hz), "RL": (-hx, WHEEL_RADIUS, -hz), "RR": (hx, WHEEL_RADIUS, -hz)}


HANDLING = {
    "schemaVersion": 0,
    "draft": True,
    "note": "Plugin-owned handling data (RG-025 will own and may migrate it). Not part of SDK VehicleSpec. Values are plausible placeholders, not measured.",
    "engine": {"idleRpm": 900.0, "redlineRpm": 7200.0, "peakTorqueNm": 300.0, "peakTorqueRpm": 4200.0, "inertiaKgM2": 0.18},
    "transmission": {"gearRatios": [3.4, 2.1, 1.45, 1.1, 0.88], "reverseRatio": 3.3, "finalDrive": 3.7, "drivelineEfficiency": 0.9, "shiftTimeS": 0.22},
    "brakes": {"maxTorqueNmFront": 2400.0, "maxTorqueNmRear": 1300.0, "handbrakeTorqueNmRear": 1700.0},
    "aero": {"dragArea": 0.75, "downforceArea": 0.0},
}
