"""Stdlib check of vehicle.json against the SDK v1 VehicleSpec contract (no SDK runner needed).

Mirrors schemas/physics/v1/vehicle-spec.schema.json (required members, no unknown members, ranges) and the extra rules of
VehicleSpec.Validate in src/NightRacer.Physics.Sdk/Types.cs (inertia components > 0). The same limits are used by the Unity loader.
Usage: python -X utf8 tools/car-asset/vehicle_data.py <vehicle.json | vehicle-spec fragment.json> [...]   exit 0 = all valid
"""
import json
import math
import sys
from pathlib import Path

MAX_WHEELS = 8
SPEC_MEMBERS = {"id", "massKg", "centerOfMassBody", "inertiaDiagonalKgM2", "maxSteerAngleRad", "wheels"}
WHEEL_MEMBERS = {"attachmentBody", "radiusM", "widthM", "suspensionRestLengthM", "suspensionTravelM", "steered", "driven"}


def _num(v):
    return isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v)


def _vec3(v, path, errs):
    if not isinstance(v, dict) or set(v) != {"x", "y", "z"} or not all(_num(v[k]) for k in v):
        errs.append("%s must be {x,y,z} of finite numbers" % path)
        return None
    return v


def _rng(v, lo, hi, path, errs, lo_open=False):
    if not _num(v) or v < lo or v > hi or (lo_open and v <= lo):
        errs.append("%s must be in %s%s, %s]" % (path, "(" if lo_open else "[", lo, hi))


def check_spec(spec):
    """Returns a list of error strings (empty = valid VehicleSpec fragment)."""
    errs = []
    if not isinstance(spec, dict):
        return ["spec must be an object"]
    for m in sorted(SPEC_MEMBERS - set(spec)):
        errs.append("spec.%s is required" % m)
    for m in sorted(set(spec) - SPEC_MEMBERS):
        errs.append("spec.%s is not a VehicleSpec member" % m)
    if errs:
        return errs
    if not isinstance(spec["id"], str) or not spec["id"]:
        errs.append("spec.id must be a non-empty string")
    _rng(spec["massKg"], 50, 20000, "spec.massKg", errs)
    _vec3(spec["centerOfMassBody"], "spec.centerOfMassBody", errs)
    i = _vec3(spec["inertiaDiagonalKgM2"], "spec.inertiaDiagonalKgM2", errs)
    if i and not all(i[k] > 0 for k in "xyz"):
        errs.append("spec.inertiaDiagonalKgM2 components must be > 0")
    _rng(spec["maxSteerAngleRad"], 0, 1.0, "spec.maxSteerAngleRad", errs)
    wheels = spec["wheels"]
    if not isinstance(wheels, list) or not 1 <= len(wheels) <= MAX_WHEELS:
        errs.append("spec.wheels must have 1..%d entries" % MAX_WHEELS)
        return errs
    for n, w in enumerate(wheels):
        p = "spec.wheels[%d]" % n
        if not isinstance(w, dict):
            errs.append(p + " must be an object")
            continue
        for m in sorted(WHEEL_MEMBERS - set(w)):
            errs.append("%s.%s is required" % (p, m))
        for m in sorted(set(w) - WHEEL_MEMBERS):
            errs.append("%s.%s is not a WheelSpec member" % (p, m))
        if set(w) != WHEEL_MEMBERS:
            continue
        _vec3(w["attachmentBody"], p + ".attachmentBody", errs)
        _rng(w["radiusM"], 0.05, 1.5, p + ".radiusM", errs)
        _rng(w["widthM"], 0, 1.0, p + ".widthM", errs, lo_open=True)
        _rng(w["suspensionRestLengthM"], 0, 1.0, p + ".suspensionRestLengthM", errs)
        _rng(w["suspensionTravelM"], 0, 1.0, p + ".suspensionTravelM", errs, lo_open=True)
        for b in ("steered", "driven"):
            if not isinstance(w[b], bool):
                errs.append("%s.%s must be boolean" % (p, b))
    return errs


def check_vehicle(v, tol=0.001):
    """vehicle.json: the spec plus wheel order, stated wheelbase/track (must match the attachments within tol m), model and handling refs."""
    errs = []
    if not isinstance(v, dict):
        return ["vehicle.json must be an object"]
    if v.get("schemaVersion") != 0 or v.get("draft") is not True:
        errs.append('vehicle.json must carry "schemaVersion": 0 and "draft": true')
    errs += check_spec(v.get("spec"))
    if errs:
        return errs
    spec = v["spec"]
    order = v.get("wheelOrder")
    if order != ["FL", "FR", "RL", "RR"] or len(spec["wheels"]) != 4:
        return errs + ['wheelOrder must be ["FL","FR","RL","RR"] with 4 wheels']
    at = {k: spec["wheels"][n]["attachmentBody"] for n, k in enumerate(order)}
    wb_f = at["FL"]["z"] - at["RL"]["z"]
    wb_r = at["FR"]["z"] - at["RR"]["z"]
    tr_f = at["FR"]["x"] - at["FL"]["x"]
    tr_r = at["RR"]["x"] - at["RL"]["x"]
    for label, stated, measured in (("wheelbaseM", v.get("wheelbaseM"), (wb_f, wb_r)), ("trackWidthM", v.get("trackWidthM"), (tr_f, tr_r))):
        if not _num(stated):
            errs.append(label + " is required")
        elif any(abs(stated - m) > tol for m in measured):
            errs.append("%s %.4f disagrees with wheel attachments %s (tol %.3f m)" % (label, stated, measured, tol))
    if at["FL"]["x"] >= 0 or at["RL"]["x"] >= 0 or at["FR"]["x"] <= 0 or at["FL"]["z"] <= 0 or at["RL"]["z"] >= 0:
        errs.append("wheel order does not match SDK axes (L = -X, F = +Z)")
    model = v.get("model")
    if not isinstance(model, dict):
        errs.append("model is required")
    else:
        for k in ("file", "lods", "wheelNodes", "colliderNode"):
            if k not in model:
                errs.append("model.%s is required" % k)
        if isinstance(model.get("wheelNodes"), dict) and set(model["wheelNodes"]) != set(order):
            errs.append("model.wheelNodes must name FL, FR, RL, RR")
        if not isinstance(model.get("lods"), list) or len(model.get("lods", [])) < 1:
            errs.append("model.lods must list at least LOD0")
    if not isinstance(v.get("handling"), dict) or "file" not in v["handling"]:
        errs.append("handling.file is required")
    return errs


def main(argv):
    bad = 0
    for p in argv:
        data = json.loads(Path(p).read_text(encoding="utf-8"))
        errs = check_vehicle(data) if "spec" in data else check_spec(data)
        print(("OK   " if not errs else "FAIL ") + p)
        for e in errs:
            print("     " + e)
        bad += bool(errs)
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
