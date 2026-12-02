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


def _validate_blender_car(root, car_id):
    adir = root / "assets" / "original" / car_id
    glb_name = car_id + ".glb"
    check((adir / glb_name).is_file(), f"{glb_name} exists")
    gltf, binb = Val.parse_glb((adir / glb_name).read_bytes())
    check(gltf["asset"]["version"] == "2.0" and "images" not in gltf and "textures" not in gltf, "glTF 2.0, no textures/images")
    check(len({m["name"] for m in gltf["materials"]}) == len(gltf["materials"]), "unique material names")
    mat_names = {m["name"] for m in gltf["materials"]}
    check({"body_paint", "trim_dark", "tire", "rim", "seat"}.issubset(mat_names), f"required material slots present, got {sorted(mat_names)}")

    vehicle = json.loads((adir / "vehicle.json").read_text(encoding="utf-8"))
    spec = vehicle["spec"]
    nodes = {n["name"]: n for n in gltf["nodes"]}
    root_node = gltf["nodes"][gltf["scenes"][gltf["scene"]]["nodes"][0]]
    check(len(gltf["scenes"][0]["nodes"]) == 1 and root_node["name"] == car_id, f"single scene root node named {car_id}")
    expected = ["body_LOD0", "body_LOD1", "body_LOD2", "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR", "steering_wheel", "COL_body"]
    child_names = [gltf["nodes"][c]["name"] for c in root_node["children"]]
    check(child_names == expected, f"root children are {expected}, got {child_names}")

    errs = V.check_vehicle(vehicle)
    check(not errs, f"vehicle.json valid against the SDK limits: {errs}")
    check(spec["id"] == car_id, "spec.id is the package id")
    check(1.0 <= vehicle["wheelbaseM"] <= 1.1, f"wheelbase {vehicle['wheelbaseM']} in [1.0, 1.1]")

    prims = {n: Val.mesh_prims(gltf, binb, gltf["meshes"][nodes[n]["mesh"]]) for n in expected}
    tri_counts = [sum(len(t) for _, t, _ in prims[f"body_LOD{i}"]) for i in range(3)]
    check(tri_counts[0] <= 20000, f"LOD0 triangles {tri_counts[0]} <= 20000")
    check(tri_counts[0] > tri_counts[1] > tri_counts[2] > 0, f"LOD triangle counts strictly decrease: {tri_counts}")
    check([l["triangles"] for l in vehicle["model"]["lods"]] == tri_counts, "vehicle.json model.lods match GLB")

    lo0, hi0 = Val.bounds(prims["body_LOD0"])
    length = hi0[2] - lo0[2]
    width = hi0[0] - lo0[0]
    check(1.7 <= length <= 1.9, f"kart length {length:.3f} m in [1.7, 1.9]")
    check(width <= 1.4, f"kart width {width:.3f} m <= 1.4")
    for n in range(3):
        lo, hi = Val.bounds(prims[f"body_LOD{n}"])
        check(abs(lo[0] + hi[0]) < 1e-3, f"LOD{n} symmetric in X (width {hi[0] - lo[0]:.3f}, length {hi[2] - lo[2]:.3f})")

    for n, w in enumerate(vehicle["wheelOrder"]):
        wn = nodes["wheel_" + w]
        wl, wh = Val.bounds(prims["wheel_" + w])
        r = spec["wheels"][n]["radiusM"]
        wm = spec["wheels"][n]["widthM"]
        check(0.12 <= r <= 0.15, f"wheel_{w} radius {r:.3f} in [0.12, 0.15]")
        check(max(abs((wl[k] + wh[k]) / 2) for k in range(3)) < 1e-3, f"wheel_{w} mesh centred on its pivot")
        check(abs((wh[1] - wl[1]) / 2 - r) < 1e-3, f"wheel_{w} mesh radius = spec radius {r:.3f}")
        check(abs((wh[0] - wl[0]) - wm) < 1e-3, f"wheel_{w} mesh width = spec width {wm:.3f}")
        check("rotation" not in wn and "scale" not in wn, f"wheel_{w} has translation only")
        t = wn["translation"]
        a = spec["wheels"][n]["attachmentBody"]
        check(abs(a["x"] + t[0]) < 1e-3 and abs(a["z"] - t[2]) < 1e-3 and abs(t[1] - r) < 1e-3,
              f"wheel_{w} node = attachment mirrored, one radius above ground")

    sw = nodes["steering_wheel"]
    sw_tris = sum(len(t) for _, t, _ in prims["steering_wheel"])
    check(sw_tris > 0 and sw["translation"][2] > 0.0 and sw["translation"][1] > 0.25,
          f"steering_wheel present ({sw_tris} tris) at front cockpit {sw['translation']}")

    ctris = [t for _, tris, _ in prims["COL_body"] for t in tris]
    check(all(m is None for m, _, _ in prims["COL_body"]), "COL_body has no material")
    ok, worst = Val.check_convex(ctris)
    check(ok and 0 < len(ctris) <= 255, f"COL_body convex, {len(ctris)} triangles (max plane violation {worst:.2e})")

    # Smooth-shaded outward winding check: face geometric normal agrees with stored vertex normals
    bad_norm = 0
    for name in expected:
        for _, tris, nrms in prims[name]:
            for t, ns in zip(tris, nrms):
                gn = Val.cross(Val.sub(t[1], t[0]), Val.sub(t[2], t[0]))
                ln = (Val.dot(gn, gn)) ** 0.5
                avg_n = tuple(sum(ns[k][c] for k in range(3)) / 3.0 for c in range(3))
                if ln == 0 or Val.dot(gn, avg_n) <= 0:
                    bad_norm += 1
    check(bad_norm == 0, f"outward winding matches stored normals ({bad_norm} mismatches)")

    hand = json.loads((adir / vehicle["handling"]["file"]).read_text(encoding="utf-8"))
    check(hand.get("schemaVersion") == 0 and hand.get("draft") is True, "handling.default.json marked schemaVersion 0, draft true")
    check("gearRatios" in hand["transmission"] and "finalDrive" in hand["transmission"], "transmission ratios in handling")
    mod = json.loads((adir / "mod.json").read_text(encoding="utf-8"))
    check(mod["id"] == spec["id"] == car_id and mod["vehicle"] == "vehicle.json", "mod.json matches vehicle.json")
    prov = json.loads((adir / "PROVENANCE.json").read_text(encoding="utf-8"))
    check(prov["origin"] == "original" and prov["third_party_inputs"] == [] and prov["asset_id"] == adir.name,
          "PROVENANCE original, no third-party inputs")
    check(all((adir / s).is_file() for s in prov["source_files"]), "PROVENANCE source_files exist")
    lowered = json.dumps([gltf, vehicle, mod]).lower()
    check(not any(w in lowered for w in ("logo", "trademark", "mustang", "porsche", "ferrari", "toyota", "bmw")), "no brand/logo words")

    stats = json.loads((adir / "model-stats.json").read_text(encoding="utf-8"))
    check([stats["meshes"][f"body_LOD{i}"]["triangles"] for i in range(3)] == tri_counts, "model-stats.json matches LOD tris")
    print("%d failures" % len(failures))
    return 1 if failures else 0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=str(B.REPO))
    ap.add_argument("--car", default="nr-wide-car", choices=(*B.CARS, *B.BLENDER_CARS))
    args = ap.parse_args()
    if args.car in B.BLENDER_CARS:
        return _validate_blender_car(Path(args.root), args.car)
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
