"""Validates a second original car package (RG-053), e.g. nr-wide-car (Python stdlib only).

Usage: python -X utf8 tools/car-asset/validate_variant.py [--root <dir>] [--car nr-wide-car]
Checks: committed files are byte-identical to a fresh build, vehicle.json passes the SDK limits, wheel nodes match the spec,
wheels centred on their pivots, convex collider, orientation markers, provenance. The placeholder keeps its own validate.py.
"""
import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import build_car as B  # noqa: E402
import validate as Val  # noqa: E402
import vehicle_data as V  # noqa: E402

failures = []


def check(cond, msg):
    print(("ok   " if cond else "FAIL ") + msg)
    if not cond:
        failures.append(msg)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=str(B.REPO))
    ap.add_argument("--car", default="nr-wide-car", choices=B.CARS)
    args = ap.parse_args()
    B.select(args.car)
    adir = Path(args.root) / B.ASSET_REL
    fresh = B.build_all()
    for name, data in fresh.items():
        check((adir / name).is_file() and (adir / name).read_bytes() == data, "committed %s is byte-identical to a fresh build" % name)
    check(B.build_all() == fresh, "two in-process builds are byte-identical")

    gltf, binb = Val.parse_glb((adir / B.GLB_NAME).read_bytes())
    vehicle = json.loads((adir / "vehicle.json").read_text(encoding="utf-8"))
    spec = vehicle["spec"]
    nodes = {n["name"]: n for n in gltf["nodes"]}
    errs = V.check_vehicle(vehicle)
    check(not errs, "vehicle.json valid against the SDK limits: %s" % errs)
    check(spec["id"] == args.car, "spec.id is the package id")
    expected = ["body_LOD0", "body_LOD1", "body_LOD2", "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR", "COL_body"]
    prims = {n: Val.mesh_prims(gltf, binb, gltf["meshes"][nodes[n]["mesh"]]) for n in expected}
    for n in range(3):
        lo, hi = Val.bounds(prims["body_LOD%d" % n])
        check(abs(lo[0] + hi[0]) < 1e-3, "LOD%d symmetric in X (width %.3f, length %.3f)" % (n, hi[0] - lo[0], hi[2] - lo[2]))
    for n, w in enumerate(vehicle["wheelOrder"]):
        wl, wh = Val.bounds(prims["wheel_" + w])
        r = spec["wheels"][n]["radiusM"]
        check(max(abs((wl[k] + wh[k]) / 2) for k in range(3)) < 1e-3, "wheel_%s mesh centred on its pivot" % w)
        check(abs((wh[1] - wl[1]) / 2 - r) < 1e-3, "wheel_%s mesh radius = spec radius %.3f" % (w, r))
        t = nodes["wheel_" + w]["translation"]
        a = spec["wheels"][n]["attachmentBody"]
        check(abs(a["x"] + t[0]) < 1e-3 and abs(a["z"] - t[2]) < 1e-3 and abs(t[1] - r) < 1e-3, "wheel_%s node = attachment mirrored, one radius above ground" % w)
    ctris = [t for _, tris, _ in prims["COL_body"] for t in tris]
    ok, worst = Val.check_convex(ctris)
    check(ok and 0 < len(ctris) <= 255, "COL_body convex, %d triangles (max plane violation %.2e)" % (len(ctris), worst))
    cz = {}
    for mat, tris, _ in prims["body_LOD0"]:
        if mat in ("headlight", "taillight"):
            pts = [v for t in tris for v in t]
            cz[mat] = sum(p[2] for p in pts) / len(pts)
    check(cz.get("headlight", 0) > 1.5 and cz.get("taillight", 0) < -1.5, "headlight at +Z, taillight at -Z: %s" % cz)
    prov = json.loads((adir / "PROVENANCE.json").read_text(encoding="utf-8"))
    check(prov["origin"] == "original" and prov["third_party_inputs"] == [] and prov["asset_id"] == adir.name, "PROVENANCE original, no third-party inputs")
    print("%d failures" % len(failures))
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
