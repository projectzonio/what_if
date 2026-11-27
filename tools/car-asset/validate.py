"""Validates the original placeholder car package (Python stdlib only).

Usage: python -X utf8 tools/car-asset/validate.py [--root <dir>] [--no-repro]
Parses the GLB independently of the builder and checks: node layout and names, LOD triangle counts, wheel pivots against vehicle.json,
front/rear markers and left/right orientation, bounds, a convex collision hull, winding vs normals, the vehicle data against the SDK
limits (plus the SDK schema fixtures as a self-test of the checker), PROVENANCE.json, and (unless --no-repro) that rebuilding gives
byte-identical files. Exit code 0 = all checks passed, 1 = at least one failure.
"""
import argparse
import json
import math
import struct
import sys
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).resolve().parent))
import build_car as B  # noqa: E402
import vehicle_data as V  # noqa: E402

failures, passed = [], 0


def check(cond, msg):
    global passed
    if cond:
        passed += 1
    else:
        failures.append(msg)
        print("FAIL:", msg)


def parse_glb(data):
    magic, ver, total = struct.unpack_from("<4sII", data, 0)
    check(magic == b"glTF" and ver == 2 and total == len(data), "GLB header (magic/version/length)")
    jl, jt = struct.unpack_from("<I4s", data, 12)
    check(jt == b"JSON", "GLB first chunk is JSON")
    gltf = json.loads(data[20:20 + jl].decode("ascii"))
    off = 20 + jl
    bl, bt = struct.unpack_from("<I4s", data, off)
    check(bt == b"BIN\x00", "GLB second chunk is BIN")
    return gltf, data[off + 8:off + 8 + bl]


def read_acc(gltf, binb, idx):
    a = gltf["accessors"][idx]
    v = gltf["bufferViews"][a["bufferView"]]
    ncomp = {"SCALAR": 1, "VEC2": 2, "VEC3": 3}[a["type"]]
    fmt = {5126: "f", 5123: "H"}[a["componentType"]]
    vals = struct.unpack_from("<%d%s" % (a["count"] * ncomp, fmt), binb, v["byteOffset"])
    return [vals[i:i + ncomp] for i in range(0, len(vals), ncomp)] if ncomp > 1 else list(vals)


def mesh_prims(gltf, binb, mesh):
    """-> list of (material name or None, [triangle (p0,p1,p2)], [normals per triangle vertex])."""
    out = []
    for p in mesh["primitives"]:
        pos = read_acc(gltf, binb, p["attributes"]["POSITION"])
        nrm = read_acc(gltf, binb, p["attributes"]["NORMAL"])
        idx = read_acc(gltf, binb, p["indices"])
        tris = [tuple(pos[i] for i in idx[k:k + 3]) for k in range(0, len(idx), 3)]
        nrms = [tuple(nrm[i] for i in idx[k:k + 3]) for k in range(0, len(idx), 3)]
        mat = gltf["materials"][p["material"]]["name"] if "material" in p else None
        out.append((mat, tris, nrms))
    return out


def sub(a, b):
    return tuple(x - y for x, y in zip(a, b))


def cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def dot(a, b):
    return sum(x * y for x, y in zip(a, b))


def bounds(prims):
    pts = [v for _, tris, _ in prims for t in tris for v in t]
    return [min(p[i] for p in pts) for i in range(3)], [max(p[i] for p in pts) for i in range(3)]


def check_convex(tris, eps=1e-4):
    """Every vertex lies on or behind every face plane (outward normals from the winding)."""
    verts = list({v for t in tris for v in t})
    worst = 0.0
    for a, b, c in tris:
        n = cross(sub(b, a), sub(c, a))
        ln = math.sqrt(dot(n, n))
        for v in verts:
            worst = max(worst, dot(n, sub(v, a)) / ln)
    return worst <= eps, worst


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=str(REPO))
    ap.add_argument("--no-repro", action="store_true")
    args = ap.parse_args()
    root = Path(args.root)
    adir = root / B.ASSET_REL

    data = (adir / B.GLB_NAME).read_bytes()
    gltf, binb = parse_glb(data)
    vehicle = json.loads((adir / "vehicle.json").read_text(encoding="utf-8"))
    spec = vehicle["spec"]
    nodes = {n["name"]: n for n in gltf["nodes"]}
    root_node = gltf["nodes"][gltf["scenes"][gltf["scene"]]["nodes"][0]]
    check(len(gltf["scenes"][0]["nodes"]) == 1 and root_node["name"] == "nr-placeholder-car", "single scene root node named nr-placeholder-car")
    child_names = [gltf["nodes"][c]["name"] for c in root_node["children"]]
    expected = ["body_LOD0", "body_LOD1", "body_LOD2", "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR", "COL_body"]
    check(child_names == expected, "root children are exactly %s, got %s" % (expected, child_names))
    check(gltf["asset"]["version"] == "2.0" and "images" not in gltf and "textures" not in gltf, "glTF 2.0, no textures/images")
    check(len({m["name"] for m in gltf["materials"]}) == len(gltf["materials"]), "unique material names")

    prims = {n: mesh_prims(gltf, binb, gltf["meshes"][nodes[n]["mesh"]]) for n in expected}

    # --- LODs
    tri_counts = [sum(len(t) for _, t, _ in prims["body_LOD%d" % i]) for i in range(3)]
    check(tri_counts[0] <= 5000, "LOD0 triangles %d <= 5000" % tri_counts[0])
    check(tri_counts[0] > tri_counts[1] > tri_counts[2] > 0, "LOD triangle counts strictly decrease: %s" % tri_counts)
    check([l["triangles"] for l in vehicle["model"]["lods"]] == tri_counts, "vehicle.json model.lods triangle counts match the GLB")
    check([l["node"] for l in vehicle["model"]["lods"]] == ["body_LOD0", "body_LOD1", "body_LOD2"], "vehicle.json LOD node names")
    for i in range(3):
        lo, hi = bounds(prims["body_LOD%d" % i])
        check(abs(hi[2] - lo[2] - 4.26) < 0.05 and abs(hi[0] - lo[0] - 1.72) < 0.02, "LOD%d footprint ~4.26 x 1.72 m (length incl. lights)" % i)
        check(lo[1] >= 0.2 and 1.2 < hi[1] < 1.35, "LOD%d vertical extent plausible (y %.3f..%.3f)" % (i, lo[1], hi[1]))
        check(abs(lo[0] + hi[0]) < 1e-3, "LOD%d symmetric in X" % i)

    # --- orientation markers (glTF frame: front = +Z, car's left = +X)
    for i in range(3):
        cz = {}
        for mat, tris, _ in prims["body_LOD%d" % i]:
            if mat in ("headlight", "taillight"):
                pts = [v for t in tris for v in t]
                cz[mat] = sum(p[2] for p in pts) / len(pts)
        check(set(cz) == {"headlight", "taillight"} and cz["headlight"] > 1.5 and cz["taillight"] < -1.5,
              "LOD%d: headlight at the front (+Z), taillight at the rear (-Z): %s" % (i, cz))
    # --- wheels
    centres = {}
    for w in vehicle["wheelOrder"]:
        n = nodes["wheel_" + w]
        t = n["translation"]
        centres[w] = t
        wl, wh = bounds(prims["wheel_" + w])
        check(max(abs((wl[k] + wh[k]) / 2) for k in range(3)) < 1e-3, "wheel_%s mesh centred on its pivot" % w)
        check(abs((wh[1] - wl[1]) / 2 - 0.32) < 1e-3 and abs(wh[0] - wl[0] - 0.22 - 0.024) < 1e-3, "wheel_%s radius 0.32, width 0.22 (+lugs)" % w)
        check("rotation" not in n and "scale" not in n, "wheel_%s has translation only" % w)
    check(centres["FL"][0] > 0 and centres["FR"][0] < 0 and centres["RL"][0] > 0 and centres["RR"][0] < 0,
          "glTF frame: left wheels (FL/RL) at +X, right wheels at -X (mirrored to SDK -X/+X)")
    check(centres["FL"][2] > 0 and centres["FR"][2] > 0 and centres["RL"][2] < 0 and centres["RR"][2] < 0, "front wheels at +Z, rear wheels at -Z")
    wb = (centres["FL"][2] - centres["RL"][2], centres["FR"][2] - centres["RR"][2])
    tr = (centres["FL"][0] - centres["FR"][0], centres["RL"][0] - centres["RR"][0])
    check(all(abs(v - vehicle["wheelbaseM"]) <= 0.001 for v in wb), "wheel node wheelbase %s == vehicle.json %.3f (1 mm)" % (wb, vehicle["wheelbaseM"]))
    check(all(abs(v - vehicle["trackWidthM"]) <= 0.001 for v in tr), "wheel node track %s == vehicle.json %.3f (1 mm)" % (tr, vehicle["trackWidthM"]))
    check(all(abs(c[1] - spec["wheels"][0]["radiusM"]) < 1e-6 for c in centres.values()), "wheel centres at one radius above the ground")
    for n, w in enumerate(vehicle["wheelOrder"]):
        a = spec["wheels"][n]["attachmentBody"]
        c = centres[w]
        check(abs(a["x"] + c[0]) < 1e-3 and abs(a["z"] - c[2]) < 1e-3 and abs(a["y"] - c[1] - spec["wheels"][n]["suspensionRestLengthM"]) < 1e-3,
              "spec wheel %d (%s) attachment = pivot mirrored in X, rest length above" % (n, w))

    # --- collision hull
    ctris = [t for _, tris, _ in prims["COL_body"] for t in tris]
    check(0 < len(ctris) <= 255, "COL_body has %d triangles (Unity convex limit 255)" % len(ctris))
    check(all(m is None for m, _, _ in prims["COL_body"]), "COL_body has no material")
    ok, worst = check_convex(ctris)
    check(ok, "COL_body is convex (max plane violation %.2e)" % worst)
    clo, chi = bounds(prims["COL_body"])
    check(clo[1] > 0.1 and chi[1] < 1.4 and chi[2] - clo[2] > 4.0, "COL_body bounds %s %s" % (clo, chi))

    # --- winding agrees with stored normals everywhere (proves the SDK->glTF mirror kept faces outward)
    bad = 0
    for name in expected:
        for _, tris, nrms in prims[name]:
            for t, ns in zip(tris, nrms):
                n = cross(sub(t[1], t[0]), sub(t[2], t[0]))
                ln = math.sqrt(dot(n, n))
                if ln == 0 or dot(n, ns[0]) / ln < 0.999:
                    bad += 1
    check(bad == 0, "triangle winding matches stored normals (%d mismatches)" % bad)
    # outward: convex hull faces point away from the hull centre
    cen = tuple((clo[i] + chi[i]) / 2 for i in range(3))
    inward = sum(1 for t in ctris if dot(cross(sub(t[1], t[0]), sub(t[2], t[0])), sub(t[0], cen)) < 0)
    check(inward == 0, "COL_body faces point outward (%d inward)" % inward)

    # --- vehicle data
    errs = V.check_vehicle(vehicle)
    check(not errs, "vehicle.json valid against the SDK limits: %s" % errs)
    check(vehicle["model"]["file"] == B.GLB_NAME and (adir / B.GLB_NAME).is_file(), "vehicle.json model.file exists")
    hand = json.loads((adir / vehicle["handling"]["file"]).read_text(encoding="utf-8"))
    check(hand.get("schemaVersion") == 0 and hand.get("draft") is True, "handling.default.json is marked schemaVersion 0, draft true")
    check("gearRatios" in hand["transmission"] and "finalDrive" in hand["transmission"], "gear ratios and final drive live in handling, not in VehicleSpec")
    check("gearRatios" not in json.dumps(spec), "VehicleSpec fragment contains no gearing")
    # checker self-test against the SDK schema fixtures
    fx = root / "schemas/physics/v1/fixtures"
    for f in sorted(fx.glob("vehicle-spec.*.json")):
        res = V.check_spec(json.loads(f.read_text(encoding="utf-8")))
        check((not res) == (".valid" in f.name), "checker verdict on SDK fixture %s (errors: %s)" % (f.name, res[:1]))
    broken = json.loads(json.dumps(vehicle))
    broken["trackWidthM"] = vehicle["trackWidthM"] + 0.002
    check(any("trackWidthM" in e for e in V.check_vehicle(broken)), "checker rejects a stated track width off by 2 mm")
    broken = json.loads(json.dumps(vehicle))
    broken["spec"]["inertiaDiagonalKgM2"]["y"] = 0
    check(any("inertia" in e for e in V.check_vehicle(broken)), "checker rejects zero inertia")
    mod = json.loads((adir / "mod.json").read_text(encoding="utf-8"))
    check(mod["id"] == spec["id"] == "nr-placeholder-car" and mod["vehicle"] == "vehicle.json", "mod.json references vehicle.json, ids agree")

    # --- provenance
    prov = json.loads((adir / "PROVENANCE.json").read_text(encoding="utf-8"))
    check(prov["origin"] == "original" and prov["third_party_inputs"] == [] and prov["asset_id"] == adir.name, "PROVENANCE original, no third-party inputs")
    check(all((adir / s).is_file() for s in prov["source_files"]), "PROVENANCE source_files exist")
    lowered = json.dumps([gltf, vehicle, mod]).lower()
    check(not any(w in lowered for w in ("logo", "trademark", "mustang", "porsche", "ferrari", "toyota", "bmw")), "no brand/logo words in the package")

    # --- determinism
    if not args.no_repro:
        with tempfile.TemporaryDirectory() as td:
            first = B.build_all()
            second = B.build_all()
            check(first == second, "two in-process builds are byte-identical")
            for name, content in first.items():
                check((adir / name).read_bytes() == content, "committed %s is byte-identical to a fresh build" % name)

    print("%d checks passed, %d failed" % (passed, len(failures)))
    print("LOD triangles:", tri_counts, "collider triangles:", len(ctris))
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
