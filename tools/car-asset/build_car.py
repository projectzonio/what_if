"""Builds the original placeholder car package from its source (Python stdlib only).

Usage: python -X utf8 tools/car-asset/build_car.py [--root <dir>]
Writes under <root>/assets/original/nr-placeholder-car/:
  nr-placeholder-car.glb, vehicle.json, handling.default.json, mod.json, model-stats.json
(PROVENANCE.json is hand-written and not touched.) Output is byte-for-byte deterministic: no timestamps, coordinates rounded to 1e-6.
glTF: right-handed, +Y up, metres, asset front = +Z. Authoring is in SDK axes, so X is mirrored on export (triangle winding flipped).
"""
import argparse
import importlib.util
import json
import struct
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
CARS = ("nr-placeholder-car", "nr-wide-car")  # RG-053: the second original car shows scaling without private data
BLENDER_CARS = ("whatif-kart",)  # WI-077: built by tools/assets/blender/kart_model.py (Blender 5.2 headless)
ASSET_REL = "assets/original/nr-placeholder-car"
GLB_NAME = "nr-placeholder-car.glb"
S = None


def select(car_id="nr-placeholder-car"):
    """Loads assets/original/<car_id>/source/car_source.py as the module-level S and updates the per-car names."""
    global S, ASSET_REL, GLB_NAME
    if car_id not in CARS:
        raise SystemExit("unknown car %r, known: %s" % (car_id, ", ".join(CARS)))
    ASSET_REL = "assets/original/" + car_id
    GLB_NAME = car_id + ".glb"
    spec = importlib.util.spec_from_file_location("car_source_" + car_id.replace("-", "_"), REPO / ASSET_REL / "source" / "car_source.py")
    S = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(S)
    WHEEL_NODES.clear()
    WHEEL_NODES.update({w: "wheel_" + w for w in S.WHEEL_ORDER})


LOD_NODES = ["body_LOD0", "body_LOD1", "body_LOD2"]
WHEEL_NODES = {}
COLLIDER_NODE = "COL_body"


select()  # default car; validate.py and the placeholder tests rely on it


def pad4(b, fill=b"\x00"):
    return b + fill * ((4 - len(b) % 4) % 4)


def dumps(obj):
    return (json.dumps(obj, indent=2, ensure_ascii=True) + "\n").encode("ascii")


def normal_of(a, b, c):
    n = S.cross(S.sub(b, a), S.sub(c, a))
    ln = S.dot(n, n) ** 0.5
    return (n[0] / ln, n[1] / ln, n[2] / ln)


def build_glb():
    """Returns (glb bytes, stats dict, meshes dict name -> Mesh in SDK frame)."""
    meshes = [S.body_mesh(0), S.body_mesh(1), S.body_mesh(2), S.wheel_mesh(), S.hull_mesh()]
    blob = bytearray()
    views, accessors = [], []

    def add_view(data, target):
        off = len(blob)
        blob.extend(pad4(data))
        views.append({"buffer": 0, "byteOffset": off, "byteLength": len(data), "target": target})
        return len(views) - 1

    def add_acc(view, ctype, count, atype, mn=None, mx=None):
        a = {"bufferView": view, "componentType": ctype, "count": count, "type": atype}
        if mn is not None:
            a["min"], a["max"] = mn, mx
        accessors.append(a)
        return len(accessors) - 1

    mat_names = [m[0] for m in S.MATERIALS]
    gl_meshes, stats = [], {}
    for m in meshes:
        prims_json, tris_total, verts_total = [], 0, 0
        lo, hi = [1e18] * 3, [-1e18] * 3
        for mat in sorted(m.prims, key=lambda k: (mat_names.index(k) if k in mat_names else 99, k)):
            pos, nrm, idx = [], [], []
            for a, b, c in m.prims[mat]:
                # mirror X (SDK -> glTF) and flip winding so the face stays outward in the right-handed frame
                ga, gb, gc = [(S.r6(-v[0]), v[1], v[2]) for v in (a, b, c)]
                gb, gc = gc, gb
                n = normal_of(ga, gb, gc)
                for v in (ga, gb, gc):
                    idx.append(len(pos))
                    pos.append(v)
                    nrm.append((S.r6(n[0]), S.r6(n[1]), S.r6(n[2])))
            assert len(pos) < 65536
            mn = [min(v[i] for v in pos) for i in range(3)]
            mx = [max(v[i] for v in pos) for i in range(3)]
            lo = [min(x, y) for x, y in zip(lo, mn)]
            hi = [max(x, y) for x, y in zip(hi, mx)]
            pa = add_acc(add_view(b"".join(struct.pack("<3f", *v) for v in pos), 34962), 5126, len(pos), "VEC3", mn, mx)
            na = add_acc(add_view(b"".join(struct.pack("<3f", *v) for v in nrm), 34962), 5126, len(pos), "VEC3")
            ia = add_acc(add_view(struct.pack("<%dH" % len(idx), *idx), 34963), 5123, len(idx), "SCALAR")
            prim = {"attributes": {"POSITION": pa, "NORMAL": na}, "indices": ia, "mode": 4}
            if mat in mat_names:
                prim["material"] = mat_names.index(mat)
            prims_json.append(prim)
            tris_total += len(idx) // 3
            verts_total += len(pos)
        gl_meshes.append({"name": m.name, "primitives": prims_json})
        stats[m.name] = {"triangles": tris_total, "vertices": verts_total,
                         "bounds_gltf": {"min": [round(v, 4) for v in lo], "max": [round(v, 4) for v in hi]}}

    mesh_index = {m.name: i for i, m in enumerate(meshes)}
    nodes = [{"name": S.CAR_ID, "children": list(range(1, 1 + len(LOD_NODES) + 4 + 1))}]
    for name in LOD_NODES:
        nodes.append({"name": name, "mesh": mesh_index[name]})
    for w in S.WHEEL_ORDER:
        c = S.wheel_centres()[w]
        nodes.append({"name": WHEEL_NODES[w], "mesh": mesh_index["wheel"], "translation": [S.r6(-c[0]), S.r6(c[1]), S.r6(c[2])]})
    nodes.append({"name": COLLIDER_NODE, "mesh": mesh_index["COL_body"]})

    materials = [{"name": n, "pbrMetallicRoughness": {"baseColorFactor": list(rgba), "metallicFactor": 0.0, "roughnessFactor": 1.0},
                  "alphaMode": "OPAQUE", "doubleSided": False} for n, rgba in S.MATERIALS]
    gltf = {
        "asset": {"version": "2.0", "generator": "NightRacer RG-030 build_car.py", "copyright": "Original work, see PROVENANCE.json"},
        "scene": 0, "scenes": [{"name": S.CAR_ID, "nodes": [0]}], "nodes": nodes, "meshes": gl_meshes, "materials": materials,
        "accessors": accessors, "bufferViews": views, "buffers": [{"byteLength": len(blob)}],
    }
    js = pad4(json.dumps(gltf, separators=(",", ":")).encode("ascii"), b" ")
    bin_ = bytes(blob)
    total = 12 + 8 + len(js) + 8 + len(bin_)
    glb = (struct.pack("<4sII", b"glTF", 2, total) + struct.pack("<I4s", len(js), b"JSON") + js
           + struct.pack("<I4s", len(bin_), b"BIN\x00") + bin_)
    return glb, stats


def vec(t):
    return {"x": S.r6(t[0]), "y": S.r6(t[1]), "z": S.r6(t[2])}


def build_vehicle(stats):
    centres = S.wheel_centres()
    wheels = []
    for w in S.WHEEL_ORDER:
        c = centres[w]
        wheels.append({
            "attachmentBody": vec((c[0], S.r6(c[1] + S.SUSP_REST), c[2])),
            "radiusM": S.WHEEL_RADIUS, "widthM": S.WHEEL_WIDTH,
            "suspensionRestLengthM": S.SUSP_REST, "suspensionTravelM": S.SUSP_TRAVEL,
            "steered": w[0] == "F", "driven": w[0] == "R",
        })
    return {
        "schemaVersion": 0,
        "draft": True,
        "note": getattr(S, "VEHICLE_NOTE", "Draft v0 of the car data (RG-030). RG-050 formalises it.") + " 'spec' is the SDK v1 VehicleSpec fragment (camelCase members, SDK axes: +X right, +Y up, +Z forward, SI units, body frame origin on the ground under the car centre).",
        "spec": {
            "id": S.CAR_ID,
            "massKg": S.MASS_KG,
            "centerOfMassBody": vec(S.COM),
            "inertiaDiagonalKgM2": vec(S.INERTIA),
            "maxSteerAngleRad": S.MAX_STEER_RAD,
            "wheels": wheels,
        },
        "wheelOrder": list(S.WHEEL_ORDER),
        "wheelbaseM": S.WHEELBASE,
        "trackWidthM": S.TRACK,
        "model": {
            "file": GLB_NAME,
            "axes": "glTF 2.0: right-handed, +Y up, metres, asset front = +Z. SDK/Unity x = -glTF x (docs/physics-sdk-v1.md section 2).",
            "lods": [{"node": n, "triangles": stats[n]["triangles"]} for n in LOD_NODES],
            "wheelNodes": dict(WHEEL_NODES),
            "colliderNode": COLLIDER_NODE,
            "frontMarkerMaterial": "headlight",
            "rearMarkerMaterial": "taillight",
        },
        "handling": {"file": "handling.default.json"},
    }


def build_handling():
    base = {
        "schemaVersion": 0,
        "draft": True,
        "note": "Plugin-owned handling data (RG-025 will own and may migrate it). Not part of SDK VehicleSpec. Values are plausible placeholders, not measured.",
        "engine": {"idleRpm": 900.0, "redlineRpm": 7000.0, "peakTorqueNm": 220.0, "peakTorqueRpm": 4500.0, "inertiaKgM2": 0.15},
        "transmission": {"gearRatios": [3.6, 2.2, 1.5, 1.1, 0.9], "reverseRatio": 3.4, "finalDrive": 3.9, "drivelineEfficiency": 0.9, "shiftTimeS": 0.2},
        "brakes": {"maxTorqueNmFront": 1800.0, "maxTorqueNmRear": 1000.0, "handbrakeTorqueNmRear": 1400.0},
        "aero": {"dragArea": 0.65, "downforceArea": 0.0},
    }
    return getattr(S, "HANDLING", base)


def build_mod():
    return {
        "schemaVersion": 0,
        "draft": True,
        "id": S.CAR_ID,
        "type": "car",
        "name": getattr(S, "MOD_NAME", "NightRacer placeholder car"),
        "version": "0.1.0",
        "author": getattr(S, "MOD_AUTHOR", "Claude Sonnet 5.5 (agent claude) for the NightRacer owner, ticket RG-030"),
        "license": {"origin": "original", "note": "Generated from scratch by %s/source/car_source.py; see PROVENANCE.json. No third-party input." % ASSET_REL},
        "intendedUse": {"personal": True, "noncommercial": True, "redistribution": False},
        "provenance": "PROVENANCE.json",
        "vehicle": "vehicle.json",
    }


def build_all():
    glb, stats = build_glb()
    out = {GLB_NAME: glb}
    vehicle = build_vehicle(stats)
    out["vehicle.json"] = dumps(vehicle)
    out["handling.default.json"] = dumps(build_handling())
    out["mod.json"] = dumps(build_mod())
    out["model-stats.json"] = dumps({"schemaVersion": 0, "meshes": stats})
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=str(REPO))
    ap.add_argument("--car", default="nr-placeholder-car", choices=CARS)
    args = ap.parse_args()
    select(args.car)
    dest = Path(args.root) / ASSET_REL
    dest.mkdir(parents=True, exist_ok=True)
    for name, data in build_all().items():
        (dest / name).write_bytes(data)
        print("wrote", dest / name, len(data), "bytes")


if __name__ == "__main__":
    main()
