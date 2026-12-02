#!/usr/bin/env python
"""Deterministic headless Blender 5.2 procedural racing kart generator (WI-077).

Generates the original `whatif-kart` package in the `nr-placeholder-car` / `VehicleData` contract:
  whatif-kart.glb, vehicle.json, handling.default.json, mod.json, model-stats.json, PROVENANCE.json

CLI (inside Blender 5.2 headless):
  "D:\\Program Files\\Blender Foundation\\Blender 5.2\\blender.exe" --factory-startup -b --python tools/assets/blender/kart_model.py -- --out assets/original/whatif-kart
  "D:\\Program Files\\Blender Foundation\\Blender 5.2\\blender.exe" --factory-startup -b --python tools/assets/blender/kart_model.py -- --render agent_pool/agents/claude/outbox/wi077
  "D:\\Program Files\\Blender Foundation\\Blender 5.2\\blender.exe" --factory-startup -b --python tools/assets/blender/kart_model.py -- --verify

Also safe to import in standard Python (without `bpy`) for parameter inspection, metadata generation, and unit tests.
Authoring convention inside this script: glTF frame (+X left, +Y up, +Z front, metres, ground at Y = 0), converted on mesh creation
to Blender Z-up (`to_bl(x, y, z) = (x, -z, y)`) so Blender's `export_yup=True` glTF export preserves glTF axes directly.
"""
import argparse
import hashlib
import json
import math
import os
import shutil
import struct
import sys
import tempfile
from pathlib import Path

try:
    import bpy  # type: ignore
    import bmesh  # type: ignore
    from mathutils import Euler, Matrix, Quaternion, Vector  # type: ignore
except ImportError:
    bpy = None
    bmesh = None
    Euler = None
    Matrix = None
    Quaternion = None
    Vector = None

REPO = Path(__file__).resolve().parents[3]
DEFAULT_OUT_DIR = REPO / "assets" / "original" / "whatif-kart"
DEFAULT_RENDER_DIR = REPO / "agent_pool" / "agents" / "claude" / "outbox" / "wi077"

# ---------------------------------------------------------------------------
# Parametric Kart Specification (single source of truth for mesh & vehicle.json)
# ---------------------------------------------------------------------------
KART_ID = "whatif-kart"
GENERATOR_REL = "tools/assets/blender/kart_model.py"
GENERATOR_VERSION = "1.0.0"
CREATED_ON = "2026-12-02"
MOD_AUTHOR = "Gemini 4 Hydrogen High (agent claude) for the What If owner, ticket WI-077"

# Envelope & wheel geometry (metres, glTF/SDK metric scale)
WHEEL_RADIUS = 0.135
FRONT_WHEEL_WIDTH = 0.125
REAR_WHEEL_WIDTH = 0.195
Z_FRONT = 0.540
Z_REAR = -0.510
WHEELBASE = round(Z_FRONT - Z_REAR, 6)  # 1.050 m
HALF_TRACK = 0.520
TRACK_WIDTH = round(HALF_TRACK * 2.0, 6)  # 1.040 m
WHEEL_ORDER = ["FL", "FR", "RL", "RR"]  # SDK order: L = -X in SDK (+X in glTF), F = +Z

# Virtual suspension for ArcadeU2 compatibility (Types.cs requires Travel > 0; ArcadeU2 default Hz=1.8 gives ~0.077 m sag)
SUSP_REST = 0.140
SUSP_TRAVEL = 0.080

# Rigid-body parameters (placeholder/unmeasured draft with ~85 kg kart + ~75 kg driver = 160 kg)
MASS_KG = 160.0
COM = (0.0, 0.24, -0.08)
INERTIA = (42.0, 58.0, 22.0)
MAX_STEER_RAD = 0.45

# Chassis / bodywork dimensions (glTF frame: +X left, +Y up, +Z front)
CHASSIS_Y = 0.062
TUBE_R_MAIN = 0.016
TUBE_R_AUX = 0.013
NOSE_Z_TIP = 0.940
REAR_BUMPER_Z_BACK = -0.880
REAR_BUMPER_HALF_W = 0.640
SIDEPOD_HALF_W = 0.575

# Steering column & wheel hub (pivot on steering column axis)
STEER_HUB_POS = (0.0, 0.495, 0.175)
STEER_BASE_POS = (0.0, 0.110, 0.485)
STEER_WHEEL_RADIUS = 0.142
STEER_TUBE_R = 0.014

# LOD resolution presets: (tube_segs, wheel_radial_segs, curve_subdiv, bevel_segs, detail_level)
LOD_CONFIGS = {
    0: {"tube_segs": 14, "wheel_segs": 32, "curve_steps": 10, "bevel_segs": 2, "detail": 2},
    1: {"tube_segs": 8, "wheel_segs": 20, "curve_steps": 6, "bevel_segs": 1, "detail": 1},
    2: {"tube_segs": 5, "wheel_segs": 12, "curve_steps": 3, "bevel_segs": 0, "detail": 0},
}

# Material palette: matches race_game Assets/Materials/Car/*.mat names; linear PBR values for Blender & glTF
# body_paint roughness 0.45 corresponds to Unity URP Lit smoothness 0.55 (GameBuilder.cs:132).
MATERIALS = [
    {"name": "body_paint", "rgba": (0.62, 0.06, 0.05, 1.0), "metallic": 0.0, "roughness": 0.45},
    {"name": "trim_dark", "rgba": (0.03, 0.03, 0.035, 1.0), "metallic": 0.15, "roughness": 0.58},
    {"name": "tire", "rgba": (0.02, 0.02, 0.022, 1.0), "metallic": 0.0, "roughness": 0.85},
    {"name": "rim", "rgba": (0.58, 0.59, 0.62, 1.0), "metallic": 0.78, "roughness": 0.30},
    {"name": "seat", "rgba": (0.045, 0.045, 0.052, 1.0), "metallic": 0.0, "roughness": 0.82},
    {"name": "chrome", "rgba": (0.82, 0.84, 0.86, 1.0), "metallic": 0.95, "roughness": 0.16},
    {"name": "number_plate", "rgba": (0.84, 0.84, 0.81, 1.0), "metallic": 0.0, "roughness": 0.45},
]

# Placeholder handling values scaled for a 160 kg racing kart (rear brakes only, single-speed direct drive)
HANDLING = {
    "schemaVersion": 0,
    "draft": True,
    "note": "Placeholder kart handling data (WI-077), not measured. WI-079 may tune this file only.",
    "engine": {
        "idleRpm": 1800.0,
        "redlineRpm": 12500.0,
        "peakTorqueNm": 24.0,
        "peakTorqueRpm": 9500.0,
        "inertiaKgM2": 0.025,
    },
    "transmission": {
        "gearRatios": [1.0],
        "reverseRatio": 1.0,
        "finalDrive": 4.2,
        "drivelineEfficiency": 0.92,
        "shiftTimeS": 0.05,
    },
    "brakes": {
        "maxTorqueNmFront": 0.0,
        "maxTorqueNmRear": 260.0,
        "handbrakeTorqueNmRear": 260.0,
    },
    "aero": {
        "dragArea": 0.42,
        "downforceArea": 0.0,
    },
}

# Render camera configuration (1280x720, Cycles CPU)
RENDER_W = 1280
RENDER_H = 720
RENDER_SAMPLES = 16
RENDER_MAX_BYTES = 400 * 1024
RENDER_VIEWS = [
    ("front_3q.png", (1.92, 0.94, 2.12), (0.0, 0.22, 0.04), 40.0),
    ("side.png", (-2.95, 0.44, 0.02), (0.0, 0.22, 0.02), 40.0),
    ("top.png", (0.0, 4.15, 0.02), (0.0, 0.15, 0.02), 38.0),
    ("rear_3q.png", (-1.92, 0.98, -2.12), (0.0, 0.22, -0.02), 40.0),
]


# ---------------------------------------------------------------------------
# Pure-Python helpers (importable without bpy)
# ---------------------------------------------------------------------------
def r6(v):
    v = round(float(v), 6)
    return 0.0 if v == 0 else v


def vec_dict(t):
    return {"x": r6(t[0]), "y": r6(t[1]), "z": r6(t[2])}


def dumps_json(obj):
    return (json.dumps(obj, indent=2, ensure_ascii=True) + "\n").encode("ascii")


def wheel_centres_sdk():
    """Wheel hub centres at rest in SDK axes (+X right, +Y up, +Z forward)."""
    return {
        "FL": (-HALF_TRACK, WHEEL_RADIUS, Z_FRONT),
        "FR": (HALF_TRACK, WHEEL_RADIUS, Z_FRONT),
        "RL": (-HALF_TRACK, WHEEL_RADIUS, Z_REAR),
        "RR": (HALF_TRACK, WHEEL_RADIUS, Z_REAR),
    }


def wheel_centres_gltf():
    """Wheel hub centres at rest in glTF axes (+X left, +Y up, +Z forward)."""
    return {k: (r6(-v[0]), r6(v[1]), r6(v[2])) for k, v in wheel_centres_sdk().items()}


def steering_column_axis_gltf():
    """Unit vector pointing from steering hub down toward the steering base in glTF space."""
    dx = STEER_BASE_POS[0] - STEER_HUB_POS[0]
    dy = STEER_BASE_POS[1] - STEER_HUB_POS[1]
    dz = STEER_BASE_POS[2] - STEER_HUB_POS[2]
    ln = math.sqrt(dx * dx + dy * dy + dz * dz)
    return (dx / ln, dy / ln, dz / ln)


def steering_tilt_rad():
    """Positive X-rotation angle in glTF space tilting local +Z down along the steering column."""
    _, ay, az = steering_column_axis_gltf()
    return math.atan2(-ay, az)


def validate_params():
    """Sanity-check dimensional constraints without requiring Blender."""
    length = NOSE_Z_TIP - REAR_BUMPER_Z_BACK
    width = REAR_BUMPER_HALF_W * 2.0
    assert 1.7 <= length <= 1.9, f"length {length} outside [1.7, 1.9]"
    assert width <= 1.4, f"width {width} > 1.4"
    assert 1.0 <= WHEELBASE <= 1.1, f"wheelbase {WHEELBASE} outside [1.0, 1.1]"
    assert 0.12 <= WHEEL_RADIUS <= 0.15, f"wheel radius {WHEEL_RADIUS} outside [0.12, 0.15]"
    assert TRACK_WIDTH <= width
    assert 50.0 <= MASS_KG <= 20000.0
    assert 0.0 < SUSP_TRAVEL <= 1.0 and 0.0 <= SUSP_REST <= 1.0
    req_mats = {"body_paint", "trim_dark", "tire", "rim", "seat"}
    assert req_mats.issubset({m["name"] for m in MATERIALS})


def build_vehicle(stats):
    centres = wheel_centres_sdk()
    wheels = []
    for w in WHEEL_ORDER:
        c = centres[w]
        width = FRONT_WHEEL_WIDTH if w[0] == "F" else REAR_WHEEL_WIDTH
        wheels.append({
            "attachmentBody": vec_dict((c[0], r6(c[1] + SUSP_REST), c[2])),
            "radiusM": WHEEL_RADIUS,
            "widthM": width,
            "suspensionRestLengthM": SUSP_REST,
            "suspensionTravelM": SUSP_TRAVEL,
            "steered": w[0] == "F",
            "driven": w[0] == "R",
        })
    return {
        "schemaVersion": 0,
        "draft": True,
        "note": "Original racing kart package (WI-077). 'spec' is the SDK v1 VehicleSpec fragment (camelCase members, SDK axes: +X right, +Y up, +Z forward, SI units, body frame origin on the ground under the kart centre).",
        "spec": {
            "id": KART_ID,
            "massKg": MASS_KG,
            "centerOfMassBody": vec_dict(COM),
            "inertiaDiagonalKgM2": vec_dict(INERTIA),
            "maxSteerAngleRad": MAX_STEER_RAD,
            "wheels": wheels,
        },
        "wheelOrder": list(WHEEL_ORDER),
        "wheelbaseM": WHEELBASE,
        "trackWidthM": TRACK_WIDTH,
        "model": {
            "file": KART_ID + ".glb",
            "axes": "glTF 2.0: right-handed, +Y up, metres, asset front = +Z. SDK/Unity x = -glTF x.",
            "lods": [{"node": f"body_LOD{i}", "triangles": stats[f"body_LOD{i}"]["triangles"]} for i in range(3)],
            "wheelNodes": {w: f"wheel_{w}" for w in WHEEL_ORDER},
            "steeringWheelNode": "steering_wheel",
            "colliderNode": "COL_body",
        },
        "handling": {"file": "handling.default.json"},
    }


def build_mod():
    return {
        "schemaVersion": 0,
        "draft": True,
        "id": KART_ID,
        "type": "car",
        "name": "What If original racing kart",
        "version": "0.1.0",
        "author": MOD_AUTHOR,
        "license": {
            "origin": "original",
            "note": f"Procedurally generated from scratch by {GENERATOR_REL}; see PROVENANCE.json. No third-party input.",
        },
        "intendedUse": {"personal": True, "noncommercial": True, "redistribution": False},
        "provenance": "PROVENANCE.json",
        "vehicle": "vehicle.json",
    }


def build_provenance(blender_ver="5.2.2 LTS", py_ver="3.13.13"):
    return {
        "schema_version": 1,
        "asset_id": KART_ID,
        "title": "What If original procedural racing kart (WI-077)",
        "author": MOD_AUTHOR,
        "origin": "original",
        "created_on": CREATED_ON,
        "generator": GENERATOR_REL,
        "generator_version": GENERATOR_VERSION,
        "tools": [
            f"Blender {blender_ver} (bpy, bmesh, glTF 2.0 exporter)",
            f"Python {py_ver} (standard library)",
            f"{GENERATOR_REL} v{GENERATOR_VERSION}",
        ],
        "source_files": [],
        "third_party_inputs": [],
        "rights_note": "All geometry, materials and vehicle parameters are procedurally generated from scratch by kart_model.py; no external model, texture, scan, KN5 or brand reference was used.",
    }


def parse_glb_raw(data):
    magic, ver, total = struct.unpack_from("<4sII", data, 0)
    if magic != b"glTF" or ver != 2 or total != len(data):
        raise ValueError("Invalid GLB header")
    jl, jt = struct.unpack_from("<I4s", data, 12)
    if jt != b"JSON":
        raise ValueError("Expected JSON chunk first")
    gltf = json.loads(data[20:20 + jl].decode("utf-8"))
    off = 20 + jl
    bl, bt = struct.unpack_from("<I4s", data, off)
    if bt != b"BIN\x00":
        raise ValueError("Expected BIN chunk second")
    return gltf, data[off + 8:off + 8 + bl]


def _clean_zero(v):
    return 0.0 if v == 0.0 else v


def _round_seq(seq):
    return [_clean_zero(round(float(x), 6)) for x in seq]


def _read_acc_raw(gltf, binb, idx):
    acc = gltf["accessors"][idx]
    bv = gltf["bufferViews"][acc["bufferView"]]
    ncomp = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}[acc["type"]]
    fmt_ch = {5121: "B", 5123: "H", 5125: "I", 5126: "f"}[acc["componentType"]]
    esize = struct.calcsize("<" + fmt_ch)
    stride = bv.get("byteStride", ncomp * esize)
    base = bv.get("byteOffset", 0) + acc.get("byteOffset", 0)
    out = []
    for i in range(acc["count"]):
        vals = struct.unpack_from(f"<{ncomp}{fmt_ch}", binb, base + i * stride)
        out.append(vals[0] if ncomp == 1 else vals)
    return out


def _canon_tri(tri):
    """Cyclically rotate triangle corners so the smallest vertex tuple is first (preserves winding)."""
    i_min = min(range(3), key=lambda k: tri[k])
    return (tri[i_min], tri[(i_min + 1) % 3], tri[(i_min + 2) % 3])


def normalize_glb_bytes(raw_glb):
    """Canonicalize GLB structure, primitive ordering, triangle ordering, and BIN packing for byte determinism."""
    gltf, binb = parse_glb_raw(raw_glb)

    mat_order = [m["name"] for m in MATERIALS]
    mat_spec = {m["name"]: m for m in MATERIALS}
    old_mats = gltf.get("materials", [])
    used_mat_names = [m["name"] for m in old_mats if m["name"] in mat_spec]
    used_mat_names.sort(key=lambda n: (mat_order.index(n) if n in mat_order else 999, n))
    new_mat_idx = {n: i for i, n in enumerate(used_mat_names)}
    new_materials = [
        {
            "alphaMode": "OPAQUE",
            "doubleSided": False,
            "name": n,
            "pbrMetallicRoughness": {
                "baseColorFactor": [float(c) for c in mat_spec[n]["rgba"]],
                "metallicFactor": float(mat_spec[n]["metallic"]),
                "roughnessFactor": float(mat_spec[n]["roughness"]),
            },
        }
        for n in used_mat_names
    ]

    mesh_order = [
        "body_LOD0", "body_LOD1", "body_LOD2",
        "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR",
        "steering_wheel", "COL_body",
    ]
    old_meshes = {m["name"]: m for m in gltf.get("meshes", [])}
    ordered_mesh_names = [n for n in mesh_order if n in old_meshes] + sorted(n for n in old_meshes if n not in mesh_order)

    blob = bytearray()
    views = []
    accessors = []

    def add_view(data, target):
        off = len(blob)
        blob.extend(data)
        blob.extend(b"\x00" * ((4 - len(data) % 4) % 4))
        views.append({"buffer": 0, "byteLength": len(data), "byteOffset": off, "target": target})
        return len(views) - 1

    def add_acc(view, ctype, count, atype, mn=None, mx=None):
        a = {"bufferView": view, "componentType": ctype, "count": count, "type": atype}
        if mn is not None:
            a["min"] = mn
            a["max"] = mx
        accessors.append(a)
        return len(accessors) - 1

    new_meshes = []
    mesh_idx_by_name = {}
    for mname in ordered_mesh_names:
        om = old_meshes[mname]
        prims_by_mat = []
        for p in om["primitives"]:
            mat_name = old_mats[p["material"]]["name"] if "material" in p else None
            pos = _read_acc_raw(gltf, binb, p["attributes"]["POSITION"])
            nrm = _read_acc_raw(gltf, binb, p["attributes"]["NORMAL"])
            idx = _read_acc_raw(gltf, binb, p["indices"])

            verts = [
                (
                    (_clean_zero(round(pos[i][0], 6)), _clean_zero(round(pos[i][1], 6)), _clean_zero(round(pos[i][2], 6))),
                    (_clean_zero(round(nrm[i][0], 6)), _clean_zero(round(nrm[i][1], 6)), _clean_zero(round(nrm[i][2], 6))),
                )
                for i in range(len(pos))
            ]
            tris = []
            for k in range(0, len(idx), 3):
                t = (verts[idx[k]], verts[idx[k + 1]], verts[idx[k + 2]])
                tris.append(_canon_tri(t))
            tris.sort()

            # Deduplicate (pos, nrm) deterministically in sorted triangle traversal order
            vmap = {}
            out_pos, out_nrm, out_idx = [], [], []
            for tri in tris:
                for key in tri:
                    vi = vmap.get(key)
                    if vi is None:
                        vi = len(out_pos)
                        vmap[key] = vi
                        out_pos.append(key[0])
                        out_nrm.append(key[1])
                    out_idx.append(vi)

            mn = [_clean_zero(min(v[k] for v in out_pos)) for k in range(3)]
            mx = [_clean_zero(max(v[k] for v in out_pos)) for k in range(3)]
            pa = add_acc(add_view(b"".join(struct.pack("<3f", *v) for v in out_pos), 34962), 5126, len(out_pos), "VEC3", mn, mx)
            na = add_acc(add_view(b"".join(struct.pack("<3f", *v) for v in out_nrm), 34962), 5126, len(out_nrm), "VEC3")
            if len(out_pos) <= 65535:
                ia = add_acc(add_view(struct.pack(f"<{len(out_idx)}H", *out_idx), 34963), 5123, len(out_idx), "SCALAR")
            else:
                ia = add_acc(add_view(struct.pack(f"<{len(out_idx)}I", *out_idx), 34963), 5125, len(out_idx), "SCALAR")
            prim = {"attributes": {"NORMAL": na, "POSITION": pa}, "indices": ia, "mode": 4}
            if mat_name is not None and mat_name in new_mat_idx:
                prim["material"] = new_mat_idx[mat_name]
            sort_k = (mat_order.index(mat_name) if mat_name in mat_order else 999, mat_name or "")
            prims_by_mat.append((sort_k, prim))

        prims_by_mat.sort(key=lambda item: item[0])
        mesh_idx_by_name[mname] = len(new_meshes)
        new_meshes.append({"name": mname, "primitives": [p for _, p in prims_by_mat]})

    old_nodes = {n["name"]: n for n in gltf.get("nodes", [])}
    child_order = [
        "body_LOD0", "body_LOD1", "body_LOD2",
        "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR",
        "steering_wheel", "COL_body",
    ]
    new_nodes = [{"children": list(range(1, 1 + len(child_order))), "name": KART_ID}]
    for cname in child_order:
        on = old_nodes[cname]
        node = {"mesh": mesh_idx_by_name[cname], "name": cname}
        for k in ("rotation", "scale", "translation"):
            if k in on:
                node[k] = _round_seq(on[k])
        new_nodes.append(node)

    canon_gltf = {
        "accessors": accessors,
        "asset": {
            "copyright": "Original work, see PROVENANCE.json",
            "generator": f"What If {GENERATOR_REL} v{GENERATOR_VERSION} (Blender 5.2)",
            "version": "2.0",
        },
        "bufferViews": views,
        "buffers": [{"byteLength": len(blob)}],
        "materials": new_materials,
        "meshes": new_meshes,
        "nodes": new_nodes,
        "scene": 0,
        "scenes": [{"name": KART_ID, "nodes": [0]}],
    }

    js = json.dumps(canon_gltf, separators=(",", ":"), sort_keys=True, ensure_ascii=True).encode("ascii")
    js += b" " * ((4 - len(js) % 4) % 4)
    bin_out = bytes(blob) + b"\x00" * ((4 - len(blob) % 4) % 4)
    total = 12 + 8 + len(js) + 8 + len(bin_out)
    return (
        struct.pack("<4sII", b"glTF", 2, total)
        + struct.pack("<I4s", len(js), b"JSON")
        + js
        + struct.pack("<I4s", len(bin_out), b"BIN\x00")
        + bin_out
    )


def compute_stats_from_glb(glb_bytes):
    """Compute per-mesh triangle counts and glTF world-aligned bounds directly from GLB bytes."""
    gltf, binb = parse_glb_raw(glb_bytes)
    nodes = {n["name"]: n for n in gltf["nodes"]}
    stats = {}
    targets = ["body_LOD0", "body_LOD1", "body_LOD2", "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR", "steering_wheel", "COL_body"]
    for name in targets:
        mesh = gltf["meshes"][nodes[name]["mesh"]]
        tris, verts = 0, 0
        lo, hi = [1e18] * 3, [-1e18] * 3
        for p in mesh["primitives"]:
            pos_acc = gltf["accessors"][p["attributes"]["POSITION"]]
            idx_acc = gltf["accessors"][p["indices"]]
            tris += idx_acc["count"] // 3
            verts += pos_acc["count"]
            for k in range(3):
                lo[k] = min(lo[k], pos_acc["min"][k])
                hi[k] = max(hi[k], pos_acc["max"][k])
        stats[name] = {
            "triangles": tris,
            "vertices": verts,
            "bounds_gltf_local": {
                "min": [round(v, 4) for v in lo],
                "max": [round(v, 4) for v in hi],
            },
        }
    return stats


def sha256_bytes(data):
    return hashlib.sha256(data).hexdigest()


# ---------------------------------------------------------------------------
# Blender geometry & scene builders (require bpy/bmesh)
# ---------------------------------------------------------------------------
def to_bl(pt):
    """Convert glTF coordinate (x_left, y_up, z_fwd) -> Blender (x, -z, y)."""
    return (float(pt[0]), float(-pt[2]), float(pt[1]))


def _v_bl(pt):
    return Vector(to_bl(pt))


def _ensure_blender():
    if bpy is None or bmesh is None:
        raise RuntimeError(
            "This action requires Blender 5.2 Python (bpy). Run via:\n"
            '  "D:\\Program Files\\Blender Foundation\\Blender 5.2\\blender.exe" --factory-startup -b --python '
            + GENERATOR_REL
        )


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.unit_settings.system = "METRIC"
    sc.unit_settings.scale_length = 1.0
    return sc


def create_materials():
    mats = {}
    for spec in MATERIALS:
        mat = bpy.data.materials.new(name=spec["name"])
        if not mat.use_nodes:
            mat.use_nodes = True
        nt = mat.node_tree
        bsdf = nt.nodes.get("Principled BSDF")
        if bsdf is None:
            bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        r, g, b, a = spec["rgba"]
        bsdf.inputs["Base Color"].default_value = (r, g, b, a)
        bsdf.inputs["Metallic"].default_value = spec["metallic"]
        bsdf.inputs["Roughness"].default_value = spec["roughness"]
        mats[spec["name"]] = mat
    return mats


def _catmull_rom(pts, steps):
    """Smooth Catmull-Rom spline interpolation in glTF space; preserves sharp corners if duplicated."""
    if len(pts) < 3 or steps <= 1:
        return [tuple(p) for p in pts]
    out = []
    ext = [pts[0]] + list(pts) + [pts[-1]]
    for i in range(1, len(ext) - 2):
        p0, p1, p2, p3 = ext[i - 1], ext[i], ext[i + 1], ext[i + 2]
        for s in range(steps):
            t = s / float(steps)
            t2, t3 = t * t, t * t * t
            res = []
            for k in range(3):
                val = 0.5 * (
                    2.0 * p1[k]
                    + (-p0[k] + p2[k]) * t
                    + (2.0 * p0[k] - 5.0 * p1[k] + 4.0 * p2[k] - p3[k]) * t2
                    + (-p0[k] + 3.0 * p1[k] - 3.0 * p2[k] + p3[k]) * t3
                )
                res.append(val)
            out.append(tuple(res))
    out.append(tuple(pts[-1]))
    return out


def _parallel_transport_frames(pts_bl):
    """Compute twist-free (tangent, normal, binormal) frames along a polyline in Blender space."""
    n = len(pts_bl)
    tangents = []
    for i in range(n):
        if i == 0:
            t = pts_bl[1] - pts_bl[0]
        elif i == n - 1:
            t = pts_bl[-1] - pts_bl[-2]
        else:
            t = (pts_bl[i + 1] - pts_bl[i - 1])
        if t.length < 1e-8:
            t = Vector((0.0, 1.0, 0.0))
        tangents.append(t.normalized())

    up_hint = Vector((0.0, 0.0, 1.0))
    if abs(tangents[0].dot(up_hint)) > 0.95:
        up_hint = Vector((1.0, 0.0, 0.0))
    n0 = tangents[0].cross(up_hint).normalized()
    b0 = tangents[0].cross(n0).normalized()
    frames = [(tangents[0], n0, b0)]
    for i in range(1, n):
        t_prev, n_prev, _ = frames[-1]
        t_cur = tangents[i]
        axis = t_prev.cross(t_cur)
        if axis.length > 1e-7:
            angle = math.atan2(axis.length, max(-1.0, min(1.0, t_prev.dot(t_cur))))
            rot = Quaternion(axis.normalized(), angle)
            n_cur = (rot @ n_prev).normalized()
        else:
            n_cur = n_prev
        n_cur = (n_cur - t_cur * n_cur.dot(t_cur)).normalized()
        b_cur = t_cur.cross(n_cur).normalized()
        frames.append((t_cur, n_cur, b_cur))
    return frames


def add_tube(bm, pts_gltf, radii, segs, mat_idx, closed_loop=False, cap_ends=True):
    """Sweep a circular cross-section along glTF points using parallel transport."""
    pts_bl = [Vector(to_bl(p)) for p in pts_gltf]
    if isinstance(radii, (int, float)):
        r_list = [float(radii)] * len(pts_bl)
    else:
        r_list = [float(r) for r in radii]
    frames = _parallel_transport_frames(pts_bl)
    rings = []
    for p, r, (_, n_vec, b_vec) in zip(pts_bl, r_list, frames):
        ring = []
        for s in range(segs):
            ang = 2.0 * math.pi * s / segs
            offset = n_vec * (math.cos(ang) * r) + b_vec * (math.sin(ang) * r)
            ring.append(bm.verts.new(p + offset))
        rings.append(ring)

    n_rings = len(rings)
    pairs = [(i, (i + 1) % n_rings) for i in range(n_rings if closed_loop else n_rings - 1)]
    for i0, i1 in pairs:
        r0, r1 = rings[i0], rings[i1]
        for s in range(segs):
            sn = (s + 1) % segs
            f = bm.faces.new((r0[s], r0[sn], r1[sn], r1[s]))
            f.material_index = mat_idx
            f.smooth = True

    if not closed_loop and cap_ends:
        f_start = bm.faces.new(tuple(reversed(rings[0])))
        f_start.material_index = mat_idx
        f_end = bm.faces.new(tuple(rings[-1]))
        f_end.material_index = mat_idx


def add_loft(bm, rings_gltf, mat_idx, closed_u=True, cap_start=True, cap_end=True, smooth=True):
    """Loft a surface across ordered point rings defined in glTF space."""
    rings = [[bm.verts.new(to_bl(p)) for p in ring] for ring in rings_gltf]
    nu = len(rings[0])
    for i in range(len(rings) - 1):
        r0, r1 = rings[i], rings[i + 1]
        u_end = nu if closed_u else nu - 1
        for s in range(u_end):
            sn = (s + 1) % nu
            f = bm.faces.new((r0[s], r0[sn], r1[sn], r1[s]))
            f.material_index = mat_idx
            f.smooth = smooth
    if closed_u and cap_start:
        f = bm.faces.new(tuple(reversed(rings[0])))
        f.material_index = mat_idx
        f.smooth = False
    if closed_u and cap_end:
        f = bm.faces.new(tuple(rings[-1]))
        f.material_index = mat_idx
        f.smooth = False
    return rings


def add_box(bm, cx, cy, cz, sx, sy, sz, mat_idx, bevel_w=0.0, bevel_segs=1):
    """Add an axis-aligned box in glTF coords, optionally beveled."""
    res = bmesh.ops.create_cube(bm, size=1.0)
    verts = res["verts"]
    for v in verts:
        v.co.x *= sx
        v.co.y *= sz
        v.co.z *= sy
        v.co += Vector(to_bl((cx, cy, cz)))
    geom_faces = list({f for v in verts for f in v.link_faces})
    for f in geom_faces:
        f.material_index = mat_idx
        f.smooth = bevel_w > 0.0
    if bevel_w > 0.0 and bevel_segs > 0:
        edges = list({e for v in verts for e in v.link_edges})
        b_res = bmesh.ops.bevel(
            bm,
            geom=edges,
            offset=bevel_w,
            offset_type="OFFSET",
            segments=bevel_segs,
            profile=0.5,
            affect="EDGES",
            clamp_overlap=True,
        )
        for f in b_res.get("faces", []):
            f.material_index = mat_idx
            f.smooth = True


def add_cylinder_x(bm, cx, cy, cz, radius, width, segs, mat_idx, smooth=True):
    """Add a cylinder aligned with X axis in glTF space."""
    rings = []
    for dx in (-width * 0.5, width * 0.5):
        ring = []
        for s in range(segs):
            a = 2.0 * math.pi * s / segs
            ring.append((cx + dx, cy + math.cos(a) * radius, cz + math.sin(a) * radius))
        rings.append(ring)
    add_loft(bm, rings, mat_idx, closed_u=True, cap_start=True, cap_end=True, smooth=smooth)


def add_cylinder_y(bm, cx, cy, cz, radius, height, segs, mat_idx, smooth=True):
    """Add a vertical cylinder aligned with glTF +Y up."""
    rings = []
    for dy in (-height * 0.5, height * 0.5):
        ring = []
        for s in range(segs):
            a = 2.0 * math.pi * s / segs
            ring.append((cx + math.cos(a) * radius, cy + dy, cz + math.sin(a) * radius))
        rings.append(ring)
    add_loft(bm, rings, mat_idx, closed_u=True, cap_start=True, cap_end=True, smooth=smooth)


def _rounded_rect_ring(cx, cy, cz, hw, hh, r_corner, segs_per_corner, plane="xy"):
    """Return a CCW point ring for a chamfered/rounded rectangle in glTF coords."""
    r = min(r_corner, hw * 0.9, hh * 0.9)
    pts = []
    corners = [(hw - r, hh - r, 0.0), (-hw + r, hh - r, math.pi * 0.5), (-hw + r, -hh + r, math.pi), (hw - r, -hh + r, 1.5 * math.pi)]
    for ox, oy, a0 in corners:
        for i in range(segs_per_corner + 1):
            a = a0 + (math.pi * 0.5) * i / max(1, segs_per_corner)
            u = ox + r * math.cos(a)
            v = oy + r * math.sin(a)
            if plane == "xy":
                pts.append((cx + u, cy + v, cz))
            elif plane == "xz":
                pts.append((cx + u, cy, cz + v))
    return pts


def _finish_bmesh_object(name, bm, mats, parent=None, smooth_angle_deg=38.0):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for spec in MATERIALS:
        me.materials.append(mats[spec["name"]])
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    if parent is not None:
        ob.parent = parent
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    if smooth_angle_deg is not None:
        bpy.ops.object.shade_smooth_by_angle(angle=math.radians(smooth_angle_deg))
    return ob


# ---------------------------------------------------------------------------
# Sub-assemblies for the Kart Body (LOD0, LOD1, LOD2)
# ---------------------------------------------------------------------------
def _build_chassis_frame(bm, cfg, mat_idx_of):
    m_dark = mat_idx_of["trim_dark"]
    m_chrome = mat_idx_of["chrome"]
    m_paint = mat_idx_of["body_paint"]
    segs = cfg["tube_segs"]
    csteps = cfg["curve_steps"]
    detail = cfg["detail"]

    # Main left & right longitudinal chassis rails (continuous 32 mm tubing)
    for sx in (1.0, -1.0):
        rail_ctrl = [
            (sx * 0.255, CHASSIS_Y + 0.015, -0.66),
            (sx * 0.275, CHASSIS_Y + 0.010, -0.42),
            (sx * 0.235, CHASSIS_Y, -0.15),
            (sx * 0.205, CHASSIS_Y, 0.14),
            (sx * 0.165, CHASSIS_Y + 0.005, 0.44),
            (sx * 0.160, CHASSIS_Y + 0.012, 0.61),
            (sx * 0.110, CHASSIS_Y + 0.018, 0.68),
            (0.0, CHASSIS_Y + 0.020, 0.695),
        ]
        add_tube(bm, _catmull_rom(rail_ctrl, csteps), TUBE_R_MAIN, segs, m_dark, cap_ends=True)

    # Front bumper steel loops (upper + lower bars tucked inside/behind nose cone, zero clipping)
    for y_off, z_off in ((0.005, 0.0), (0.042, -0.04)):
        bumper_ctrl = [
            (-0.21, CHASSIS_Y + 0.015 + y_off, 0.59 + z_off),
            (-0.31, CHASSIS_Y + 0.022 + y_off, 0.70 + z_off),
            (-0.22, CHASSIS_Y + 0.025 + y_off, 0.81 + z_off),
            (0.0, CHASSIS_Y + 0.025 + y_off, 0.84 + z_off),
            (0.22, CHASSIS_Y + 0.025 + y_off, 0.81 + z_off),
            (0.31, CHASSIS_Y + 0.022 + y_off, 0.70 + z_off),
            (0.21, CHASSIS_Y + 0.015 + y_off, 0.59 + z_off),
        ]
        add_tube(bm, _catmull_rom(bumper_ctrl, max(2, csteps // 2)), TUBE_R_AUX, max(5, segs - 2), m_dark)

    # Transverse chassis crossmembers
    cross_specs = [
        (0.275, CHASSIS_Y + 0.012, -0.58, TUBE_R_MAIN),
        (0.255, CHASSIS_Y + 0.006, -0.28, TUBE_R_AUX),
        (0.220, CHASSIS_Y, -0.02, TUBE_R_AUX),
        (0.185, CHASSIS_Y + 0.002, 0.28, TUBE_R_AUX),
        (0.165, CHASSIS_Y + 0.010, 0.54, TUBE_R_MAIN),
    ]
    for hw, cy, cz, tr in cross_specs:
        add_tube(bm, [(-hw, cy, cz), (hw, cy, cz)], tr, max(5, segs - 2), m_dark)

    # Side nerf bars (tubular sidepod mount loops on left and right)
    for sx in (1.0, -1.0):
        nerf_ctrl = [
            (sx * 0.22, CHASSIS_Y + 0.01, 0.28),
            (sx * 0.45, CHASSIS_Y + 0.02, 0.25),
            (sx * 0.48, CHASSIS_Y + 0.025, 0.02),
            (sx * 0.46, CHASSIS_Y + 0.025, -0.22),
            (sx * 0.27, CHASSIS_Y + 0.015, -0.28),
        ]
        add_tube(bm, _catmull_rom(nerf_ctrl, max(2, csteps // 2)), TUBE_R_AUX, max(5, segs - 2), m_dark)

    # Floor tray (flat beveled composite pan between rails)
    tray_rings = [
        [(-0.21, CHASSIS_Y - 0.010, -0.10), (-0.21, CHASSIS_Y + 0.004, -0.10), (0.21, CHASSIS_Y + 0.004, -0.10), (0.21, CHASSIS_Y - 0.010, -0.10)],
        [(-0.18, CHASSIS_Y - 0.010, 0.26), (-0.18, CHASSIS_Y + 0.004, 0.26), (0.18, CHASSIS_Y + 0.004, 0.26), (0.18, CHASSIS_Y - 0.010, 0.26)],
        [(-0.15, CHASSIS_Y - 0.008, 0.56), (-0.15, CHASSIS_Y + 0.005, 0.56), (0.15, CHASSIS_Y + 0.005, 0.56), (0.15, CHASSIS_Y - 0.008, 0.56)],
        [(-0.11, CHASSIS_Y + 0.004, 0.69), (-0.11, CHASSIS_Y + 0.015, 0.69), (0.11, CHASSIS_Y + 0.015, 0.69), (0.11, CHASSIS_Y + 0.004, 0.69)],
    ]
    add_loft(bm, tray_rings, m_dark, closed_u=True, cap_start=True, cap_end=True, smooth=False)

    # Steering column A-hoop + shaft + front stub axles & tie rods
    hoop_ctrl = [
        (-0.165, CHASSIS_Y + 0.012, 0.44),
        (-0.135, 0.28, 0.34),
        (-0.070, 0.44, 0.23),
        (0.0, 0.465, 0.205),
        (0.070, 0.44, 0.23),
        (0.135, 0.28, 0.34),
        (0.165, CHASSIS_Y + 0.012, 0.44),
    ]
    add_tube(bm, _catmull_rom(hoop_ctrl, max(2, csteps // 2)), 0.014, max(5, segs - 2), m_dark)
    add_tube(bm, [STEER_BASE_POS, STEER_HUB_POS], 0.012, max(6, segs - 2), m_dark)

    # Front axle kingpin C-brackets, spindle arms & steering tie rods
    for sx in (1.0, -1.0):
        # C-bracket from chassis rail out to front hub carrier
        add_tube(bm, [(sx * 0.165, CHASSIS_Y + 0.010, Z_FRONT), (sx * 0.39, 0.115, Z_FRONT)], 0.014, max(5, segs - 2), m_dark)
        add_cylinder_y(bm, sx * 0.39, 0.135, Z_FRONT, 0.022, 0.075, max(6, segs), m_dark)
        add_cylinder_x(bm, sx * 0.435, WHEEL_RADIUS, Z_FRONT, 0.014, 0.095, max(6, segs), m_chrome)
        if detail >= 1:
            # Tie rod from steering pitman arm to kingpin steering arm
            add_tube(bm, [(sx * 0.035, 0.115, 0.47), (sx * 0.37, 0.120, 0.49)], 0.007, max(5, segs - 4), m_chrome)

    # Rear live axle, bearing hangers, brake disc + caliper, sprocket
    add_cylinder_x(bm, 0.0, WHEEL_RADIUS, Z_REAR, 0.022, 1.02, max(6, segs), m_chrome)
    for sx in (1.0, -1.0):
        add_cylinder_x(bm, sx * 0.27, WHEEL_RADIUS, Z_REAR, 0.038, 0.036, max(6, segs), m_dark)
        add_box(bm, sx * 0.265, 0.10, Z_REAR, 0.025, 0.065, 0.055, m_dark, bevel_w=0.004 if detail >= 2 else 0.0, bevel_segs=cfg["bevel_segs"])
    # Rear ventilated brake disc (left of centre, +X = +0.16)
    add_cylinder_x(bm, 0.15, WHEEL_RADIUS, Z_REAR, 0.095, 0.014, max(10, segs * 2), m_chrome, smooth=True)
    add_box(bm, 0.15, WHEEL_RADIUS + 0.075, Z_REAR + 0.03, 0.042, 0.055, 0.065, m_paint if detail >= 2 else m_dark,
            bevel_w=0.005 if detail >= 2 else 0.0, bevel_segs=cfg["bevel_segs"])
    # Rear drive sprocket (-X = -0.21, aligned with engine clutch)
    add_cylinder_x(bm, -0.21, WHEEL_RADIUS, Z_REAR, 0.082, 0.012, max(10, segs * 2), m_chrome, smooth=True)

    # Pedals (left = brake, right = throttle, with alloy footpads)
    m_rim = mat_idx_of["rim"]
    for sx in (1.0, -1.0):
        px = sx * 0.105
        add_tube(bm, [(px, 0.08, 0.63), (px, 0.21, 0.665)], 0.008, max(5, segs - 4), m_dark)
        add_box(bm, px, 0.175, 0.658, 0.048, 0.095, 0.014, m_rim, bevel_w=0.003 if detail >= 1 else 0.0, bevel_segs=1)
    if detail >= 1:
        # Brake pushrod & master cylinder
        add_tube(bm, [(0.105, 0.10, 0.63), (0.06, 0.11, 0.44)], 0.006, 6, m_chrome)
        add_cylinder_y(bm, 0.06, 0.11, 0.43, 0.022, 0.045, 8, m_dark)


def _build_bodywork(bm, cfg, mat_idx_of):
    m_paint = mat_idx_of["body_paint"]
    m_dark = mat_idx_of["trim_dark"]
    m_plate = mat_idx_of["number_plate"]
    detail = cfg["detail"]
    c_seg = 3 if detail == 2 else (2 if detail == 1 else 1)

    # 1. Front nose cone / aerodynamic bumper (z = 0.67 .. 0.94, tapered wedge + wide cheeks)
    nose_slices = [
        (0.940, 0.18, 0.058, 0.095, 0.035),
        (0.905, 0.31, 0.058, 0.122, 0.048),
        (0.835, 0.41, 0.060, 0.160, 0.058),
        (0.750, 0.44, 0.062, 0.186, 0.062),
        (0.675, 0.38, 0.072, 0.198, 0.055),
    ]
    nose_rings = []
    for z, hw, y_lo, y_hi, rc in nose_slices:
        cy = 0.5 * (y_lo + y_hi)
        hh = 0.5 * (y_hi - y_lo)
        nose_rings.append(_rounded_rect_ring(0.0, cy, z, hw, hh, rc, c_seg, plane="xy"))
    add_loft(bm, nose_rings, m_paint, closed_u=True, cap_start=True, cap_end=True, smooth=True)
    if detail >= 1:
        # Subtle dark lower front chin lip accent under nose tip
        add_box(bm, 0.0, 0.054, 0.875, 0.34, 0.014, 0.11, m_dark, bevel_w=0.004, bevel_segs=1)

    # 2. Front Nassau panel (swept upper steering shroud from z=0.68 up to z=0.34, y=0.44)
    nassau_slices = [
        (0.680, 0.165, 0.165, 0.220, 0.025),
        (0.570, 0.150, 0.220, 0.300, 0.030),
        (0.450, 0.132, 0.290, 0.390, 0.032),
        (0.360, 0.110, 0.345, 0.440, 0.028),
        (0.330, 0.085, 0.365, 0.442, 0.022),
    ]
    nassau_rings = []
    for z, hw, y_lo, y_hi, rc in nassau_slices:
        cy = 0.5 * (y_lo + y_hi)
        hh = 0.5 * (y_hi - y_lo)
        nassau_rings.append(_rounded_rect_ring(0.0, cy, z, hw, hh, rc, c_seg, plane="xy"))
    add_loft(bm, nassau_rings, m_paint, closed_u=True, cap_start=True, cap_end=True, smooth=True)

    # Front number plate (clean white plaque sitting proudly +9 mm above Nassau front slope, no logo)
    # Nassau slope: z=0.57 -> y_top=0.300, z=0.45 -> y_top=0.390, z=0.36 -> y_top=0.440
    plate_rings = []
    for z, hw, y_lo, y_hi in (
        (0.565, 0.098, 0.295, 0.312),
        (0.520, 0.104, 0.331, 0.348),
        (0.425, 0.094, 0.400, 0.416),
        (0.395, 0.082, 0.417, 0.432),
    ):
        cy = 0.5 * (y_lo + y_hi)
        hh = 0.5 * (y_hi - y_lo)
        plate_rings.append(_rounded_rect_ring(0.0, cy, z, hw, hh, 0.014, max(1, c_seg - 1), plane="xy"))
    add_loft(bm, plate_rings, m_plate, closed_u=True, cap_start=True, cap_end=True, smooth=True)

    # 3. Sidepods (aerodynamic CIK-style pods: low sloped intake scoop rising to sculpted waist & rear)
    for sx in (1.0, -1.0):
        pod_slices = [
            (0.365, sx * 0.340, 0.095, 0.072, 0.160, 0.028),
            (0.305, sx * 0.395, 0.145, 0.058, 0.205, 0.042),
            (0.175, sx * 0.425, 0.150, 0.056, 0.245, 0.048),
            (-0.080, sx * 0.432, 0.145, 0.058, 0.248, 0.048),
            (-0.245, sx * 0.440, 0.135, 0.062, 0.228, 0.045),
            (-0.325, sx * 0.425, 0.105, 0.076, 0.190, 0.032),
        ]
        pod_rings = []
        for z, cx, hw, y_lo, y_hi, rc in pod_slices:
            cy = 0.5 * (y_lo + y_hi)
            hh = 0.5 * (y_hi - y_lo)
            pod_rings.append(_rounded_rect_ring(cx, cy, z, hw, hh, rc, c_seg, plane="xy"))
        add_loft(bm, pod_rings, m_paint, closed_u=True, cap_start=True, cap_end=True, smooth=True)
        if detail >= 1:
            # Dark front intake shroud & outer side step accent
            add_box(bm, sx * 0.39, 0.125, 0.355, 0.135, 0.058, 0.022, m_dark, bevel_w=0.005, bevel_segs=1)
            add_box(bm, sx * 0.576, 0.145, 0.02, 0.012, 0.028, 0.36, m_dark, bevel_w=0.003, bevel_segs=1)

    # 4. Rear bumper (wide CIK-style wraparound protection with sculpted diffuser & ribs)
    rb_slices = [
        (-0.880, 0.555, 0.092, 0.215, 0.035),
        (-0.825, 0.625, 0.072, 0.240, 0.045),
        (-0.715, 0.640, 0.072, 0.246, 0.045),
        (-0.665, 0.605, 0.088, 0.225, 0.035),
    ]
    rb_rings = []
    for z, hw, y_lo, y_hi, rc in rb_slices:
        cy = 0.5 * (y_lo + y_hi)
        hh = 0.5 * (y_hi - y_lo)
        rb_rings.append(_rounded_rect_ring(0.0, cy, z, hw, hh, rc, c_seg, plane="xy"))
    add_loft(bm, rb_rings, m_paint, closed_u=True, cap_start=True, cap_end=True, smooth=True)
    # Dark rear bumper inner struts & centre vented diffuser + twin vertical ribs
    for sx in (1.0, -1.0):
        add_box(bm, sx * 0.265, 0.145, -0.63, 0.035, 0.040, 0.12, m_dark, bevel_w=0.003 if detail >= 2 else 0.0, bevel_segs=1)
        if detail >= 1:
            add_box(bm, sx * 0.22, 0.155, -0.882, 0.026, 0.095, 0.022, m_dark, bevel_w=0.004, bevel_segs=1)
    if detail >= 1:
        add_box(bm, 0.0, 0.145, -0.880, 0.44, 0.068, 0.016, m_dark, bevel_w=0.004, bevel_segs=1)


def _build_seat(bm, cfg, mat_idx_of):
    """Build an ergonomic contoured racing kart bucket seat."""
    m_seat = mat_idx_of["seat"]
    m_dark = mat_idx_of["trim_dark"]
    detail = cfg["detail"]

    # Cross-section U-shell lofted from front thigh lip -> seat base -> reclined backrest -> rolled headrest
    # Each station: (y_base, z_base, half_width, side_wall_height, tilt_deg, wall_thick)
    stations = [
        (0.095, 0.105, 0.145, 0.065, 10.0),
        (0.072, -0.020, 0.165, 0.115, 0.0),
        (0.075, -0.140, 0.172, 0.145, -22.0),
        (0.165, -0.235, 0.172, 0.152, -54.0),
        (0.285, -0.305, 0.155, 0.125, -62.0),
        (0.415, -0.355, 0.120, 0.055, -68.0),
        (0.468, -0.375, 0.085, 0.018, -72.0),
    ]
    if detail == 0:
        stations = [stations[0], stations[1], stations[3], stations[5], stations[6]]

    thick = 0.012
    n_u = 9 if detail >= 1 else 7
    outer_rings = []
    inner_rings = []
    for yb, zb, hw, sh, tilt_deg in stations:
        rad = math.radians(tilt_deg)
        # Normal pointing up/forward from the seat pan/backrest plane
        ny = math.cos(rad)
        nz = -math.sin(rad)
        out_r = []
        in_r = []
        for i in range(n_u):
            t = -1.0 + 2.0 * i / (n_u - 1)  # -1 (right) .. +1 (left)
            x = t * hw
            side_t = max(0.0, (abs(t) - 0.35) / 0.65)
            h_wall = sh * (side_t ** 1.55)
            # Outer shell point
            ox = x + math.copysign(thick * 0.35, t) * (1.0 if abs(t) > 0.4 else 0.0)
            oy = yb + h_wall * ny - thick * ny * 0.5
            oz = zb + h_wall * nz - thick * nz * 0.5
            out_r.append((ox, oy, oz))
            # Inner shell point
            ix = x * 0.94
            iy = yb + h_wall * ny + thick * ny * 0.5
            iz = zb + h_wall * nz + thick * nz * 0.5
            in_r.append((ix, iy, iz))
        outer_rings.append(out_r)
        inner_rings.append(in_r)

    # Combine inner + outer into closed U-cross-section rings so the seat is a solid manifold shell
    closed_rings = [in_r + list(reversed(out_r)) for in_r, out_r in zip(inner_rings, outer_rings)]
    add_loft(bm, closed_rings, m_seat, closed_u=True, cap_start=True, cap_end=True, smooth=True)

    # Seat support struts down to chassis rails
    for sx in (1.0, -1.0):
        add_tube(bm, [(sx * 0.145, 0.25, -0.28), (sx * 0.255, CHASSIS_Y + 0.015, -0.45)], 0.009, 6 if detail >= 1 else 4, m_dark)
        add_tube(bm, [(sx * 0.155, 0.10, -0.02), (sx * 0.220, CHASSIS_Y, -0.02)], 0.009, 6 if detail >= 1 else 4, m_dark)


def _build_engine_and_exhaust(bm, cfg, mat_idx_of):
    """Build right-side 2-stroke racing kart engine, airbox, cooling fins, and chrome side exhaust."""
    m_dark = mat_idx_of["trim_dark"]
    m_chrome = mat_idx_of["chrome"]
    m_paint = mat_idx_of["body_paint"]
    segs = cfg["tube_segs"]
    csteps = cfg["curve_steps"]
    detail = cfg["detail"]

    ex, ey, ez = -0.315, 0.165, -0.255  # right side (-X in glTF)
    # Crankcase + clutch drum
    add_box(bm, ex, ey - 0.025, ez, 0.135, 0.095, 0.155, m_dark, bevel_w=0.006 if detail >= 1 else 0.0, bevel_segs=cfg["bevel_segs"])
    add_cylinder_x(bm, ex + 0.085, ey - 0.025, ez - 0.02, 0.052, 0.045, max(8, segs), m_chrome)
    # Chain guard spanning clutch -> rear sprocket
    add_box(bm, -0.215, 0.140, -0.39, 0.024, 0.068, 0.27, m_dark, bevel_w=0.003 if detail >= 1 else 0.0, bevel_segs=1)

    # Cylinder barrel & finned head
    add_cylinder_y(bm, ex, ey + 0.085, ez + 0.01, 0.052, 0.12, max(8, segs), m_dark)
    fin_count = 5 if detail >= 2 else (3 if detail == 1 else 1)
    for fi in range(fin_count):
        fy = ey + 0.042 + fi * (0.095 / max(1, fin_count))
        add_box(bm, ex, fy, ez + 0.01, 0.125, 0.008, 0.125, m_chrome if fi == fin_count - 1 else m_dark,
                bevel_w=0.002 if detail >= 2 else 0.0, bevel_segs=1)
    # Spark plug cap (red body_paint accent)
    add_cylinder_y(bm, ex, ey + 0.165, ez + 0.01, 0.014, 0.032, max(6, segs - 2), m_paint)

    # Airbox (tilted intake silencer cylinder behind cylinder)
    airbox_pts = [
        (ex - 0.01, ey + 0.06, ez + 0.08),
        (ex - 0.02, ey + 0.13, ez + 0.14),
        (ex - 0.025, ey + 0.16, ez + 0.24),
    ]
    add_tube(bm, airbox_pts, [0.022, 0.046, 0.048], max(7, segs), m_dark)

    # Chrome expansion-chamber exhaust sweeping inward over rear axle (clears wheel_RR inner wall and rear bumper)
    ex_ctrl = [
        (ex, ey + 0.095, ez - 0.045),
        (ex + 0.015, ey + 0.105, ez - 0.12),
        (ex + 0.030, ey + 0.105, ez - 0.22),
        (ex + 0.038, ey + 0.088, ez - 0.31),
        (ex + 0.042, ey + 0.072, ez - 0.385),
    ]
    ex_pts = _catmull_rom(ex_ctrl, max(2, csteps // 2))
    # Variable radius for expansion cone + silencer tail
    ex_radii = []
    n_ex = len(ex_pts)
    for i in range(n_ex):
        t = i / max(1, n_ex - 1)
        if t < 0.35:
            r = 0.017 + 0.009 * (t / 0.35)
        elif t < 0.72:
            r = 0.026 + 0.016 * ((t - 0.35) / 0.37)
        else:
            r = 0.042 - 0.018 * ((t - 0.72) / 0.28)
        ex_radii.append(r)
    add_tube(bm, ex_pts, ex_radii, max(6, segs), m_chrome)


def build_body_object(lod, mats, parent):
    cfg = LOD_CONFIGS[lod]
    mat_idx_of = {m["name"]: i for i, m in enumerate(MATERIALS)}
    bm = bmesh.new()
    _build_chassis_frame(bm, cfg, mat_idx_of)
    _build_bodywork(bm, cfg, mat_idx_of)
    _build_seat(bm, cfg, mat_idx_of)
    _build_engine_and_exhaust(bm, cfg, mat_idx_of)
    return _finish_bmesh_object(f"body_LOD{lod}", bm, mats, parent=parent, smooth_angle_deg=38.0)


# ---------------------------------------------------------------------------
# Wheels (centred on pivot (0,0,0), X axle, exact radius & width)
# ---------------------------------------------------------------------------
def build_wheel_object(wheel_pos, mats, parent):
    """Build wheel_FL/FR/RL/RR mesh centred at (0,0,0) with outward-facing spokes/lug bolts."""
    is_front = wheel_pos[0] == "F"
    is_left = wheel_pos[1] == "L"  # glTF +X = left, -X = right
    out_sign = 1.0 if is_left else -1.0
    width = FRONT_WHEEL_WIDTH if is_front else REAR_WHEEL_WIDTH
    hw = width * 0.5
    r_outer = WHEEL_RADIUS
    r_rim = r_outer * 0.60  # 5-inch kart rim (~0.081 m radius)
    r_hub = 0.032

    segs = LOD_CONFIGS[0]["wheel_segs"]
    mat_idx_of = {m["name"]: i for i, m in enumerate(MATERIALS)}
    m_tire = mat_idx_of["tire"]
    m_rim = mat_idx_of["rim"]
    m_chrome = mat_idx_of["chrome"]
    m_dark = mat_idx_of["trim_dark"]

    bm = bmesh.new()

    # Tire revolved profile (in X-R coordinates around X axle):
    # Subtle tread grooves in geometry without altering outer bounding radius = WHEEL_RADIUS
    r_groove = r_outer - 0.0022
    prof = [
        (-hw * 0.72, r_rim),
        (-hw * 0.94, r_rim + (r_outer - r_rim) * 0.32),
        (-hw, r_rim + (r_outer - r_rim) * 0.68),
        (-hw * 0.86, r_outer - 0.003),
        (-hw * 0.65, r_outer),
        (-hw * 0.34, r_outer),
        (-hw * 0.30, r_groove),
        (-hw * 0.24, r_groove),
        (-hw * 0.20, r_outer),
        (hw * 0.20, r_outer),
        (hw * 0.24, r_groove),
        (hw * 0.30, r_groove),
        (hw * 0.34, r_outer),
        (hw * 0.65, r_outer),
        (hw * 0.86, r_outer - 0.003),
        (hw, r_rim + (r_outer - r_rim) * 0.68),
        (hw * 0.94, r_rim + (r_outer - r_rim) * 0.32),
        (hw * 0.72, r_rim),
    ]
    # Revolve profile rings around X
    tire_rings = []
    for x_p, r_p in prof:
        ring = []
        for s in range(segs):
            a = 2.0 * math.pi * s / segs
            ring.append((x_p, math.cos(a) * r_p, math.sin(a) * r_p))
        tire_rings.append(ring)
    add_loft(bm, tire_rings, m_tire, closed_u=True, cap_start=False, cap_end=False, smooth=True)

    # Rim barrel + inner cone + outer lip (revolved around X)
    rim_prof = [
        (-hw * 0.72, r_rim),
        (-hw * 0.76, r_rim + 0.005),
        (-hw * 0.76, r_rim - 0.008),
        (-hw * 0.30, r_rim - 0.015),
        (out_sign * hw * 0.35, r_rim - 0.015),
        (hw * 0.76, r_rim - 0.008),
        (hw * 0.76, r_rim + 0.005),
        (hw * 0.72, r_rim),
    ]
    rim_rings = []
    for x_p, r_p in rim_prof:
        ring = []
        for s in range(segs):
            a = 2.0 * math.pi * s / segs
            ring.append((x_p, math.cos(a) * r_p, math.sin(a) * r_p))
        rim_rings.append(ring)
    add_loft(bm, rim_rings, m_rim, closed_u=True, cap_start=False, cap_end=False, smooth=True)

    # Inner hub diaphragm + 5 sculpted spokes on the outward side
    hub_x = out_sign * hw * 0.32
    add_cylinder_x(bm, hub_x, 0.0, 0.0, r_hub, hw * 0.45, max(12, segs // 2), m_rim, smooth=True)
    add_cylinder_x(bm, out_sign * hw * 0.52, 0.0, 0.0, 0.013, 0.018, 10, m_dark, smooth=True)

    for k in range(5):
        ang = 2.0 * math.pi * k / 5.0
        ca, sa = math.cos(ang), math.sin(ang)
        p0 = (hub_x + out_sign * 0.010, ca * (r_hub * 0.8), sa * (r_hub * 0.8))
        p1 = (out_sign * hw * 0.56, ca * (r_rim - 0.010), sa * (r_rim - 0.010))
        add_tube(bm, [p0, p1], [0.011, 0.009], 6, m_rim, cap_ends=True)

    # 3 chrome lug bolts around outer hub
    for k in range(3):
        ang = 2.0 * math.pi * k / 3.0 + math.pi / 5.0
        add_cylinder_x(
            bm,
            out_sign * hw * 0.56,
            math.cos(ang) * 0.021,
            math.sin(ang) * 0.021,
            0.0045,
            0.010,
            6,
            m_chrome,
            smooth=False,
        )

    ob = _finish_bmesh_object(f"wheel_{wheel_pos}", bm, mats, parent=parent, smooth_angle_deg=42.0)
    c_gltf = wheel_centres_gltf()[wheel_pos]
    ob.location = Vector(to_bl(c_gltf))
    return ob


# ---------------------------------------------------------------------------
# Steering Wheel (own node `steering_wheel`, pivot at column hub)
# ---------------------------------------------------------------------------
def build_steering_wheel_object(mats, parent):
    """Build `steering_wheel` with local origin at column hub and local +Z aligned with column axis."""
    mat_idx_of = {m["name"]: i for i, m in enumerate(MATERIALS)}
    m_dark = mat_idx_of["trim_dark"]
    m_paint = mat_idx_of["body_paint"]
    m_rim = mat_idx_of["rim"]

    bm = bmesh.new()
    r = STEER_WHEEL_RADIUS
    tr = STEER_TUBE_R

    # Build in local glTF-aligned space (rim lies in X-Y plane, column axis is +Z)
    # D-shaped flat-bottom racing kart wheel
    n_arc = 28
    rim_pts = []
    for i in range(n_arc):
        ang = 2.0 * math.pi * i / n_arc
        lx = math.cos(ang) * r
        ly = math.sin(ang) * r
        if ly < -r * 0.68:
            ly = -r * 0.68  # flat bottom D-shape
        rim_pts.append((lx, ly, 0.0))
    add_tube(bm, rim_pts, tr, 12, m_dark, closed_loop=True)

    # Top-center red centering marker stripe (at top of wheel, y = +r)
    marker_pts = []
    for i in range(-2, 3):
        ang = math.pi * 0.5 + i * 0.05
        marker_pts.append((math.cos(ang) * r, math.sin(ang) * r, 0.0))
    add_tube(bm, marker_pts, tr * 1.06, 12, m_paint, closed_loop=False, cap_ends=True)

    # 3 spokes + hub boss + red centre emblem
    spoke_targets = [(-r * 0.92, -0.015, 0.0), (r * 0.92, -0.015, 0.0), (0.0, -r * 0.68, 0.0)]
    for target in spoke_targets:
        add_tube(bm, [(0.0, 0.0, 0.008), target], [0.014, 0.010], 8, m_rim, cap_ends=True)

    # Central hub + red horn-style cap (in local Z axis -> Blender -Y axis via to_bl!)
    hub_rings = []
    for dz, hr in ((-0.014, 0.028), (0.016, 0.032), (0.028, 0.024)):
        hub_rings.append([(math.cos(2 * math.pi * s / 16) * hr, math.sin(2 * math.pi * s / 16) * hr, dz) for s in range(16)])
    add_loft(bm, hub_rings, m_dark, closed_u=True, cap_start=True, cap_end=True, smooth=True)
    cap_rings = []
    for dz, hr in ((-0.016, 0.018), (-0.013, 0.020)):
        cap_rings.append([(math.cos(2 * math.pi * s / 12) * hr, math.sin(2 * math.pi * s / 12) * hr, dz) for s in range(12)])
    add_loft(bm, cap_rings, m_paint, closed_u=True, cap_start=True, cap_end=True, smooth=True)

    ob = _finish_bmesh_object("steering_wheel", bm, mats, parent=parent, smooth_angle_deg=42.0)
    ob.location = Vector(to_bl(STEER_HUB_POS))
    # Rotate around local X by +steering_tilt_rad() in glTF space (in Blender, local X is also +X!)
    ob.rotation_mode = "QUATERNION"
    ob.rotation_quaternion = Euler((steering_tilt_rad(), 0.0, 0.0), "XYZ").to_quaternion()
    return ob


# ---------------------------------------------------------------------------
# Convex Collision Hull (`COL_body`)
# ---------------------------------------------------------------------------
def build_collider_object(parent):
    """Build a strictly convex `COL_body` mesh (<= 255 tris, no material) enclosing the kart body."""
    bm = bmesh.new()
    # Symmetric convex point cloud enclosing chassis, nose, sidepods, rear bumper, seat & steering shroud
    pts_gltf = []
    slices = [
        (NOSE_Z_TIP, 0.34, 0.055, 0.140),
        (0.76, 0.44, 0.050, 0.210),
        (0.42, 0.46, 0.050, 0.450),
        (0.20, 0.56, 0.050, 0.540),
        (-0.20, 0.57, 0.050, 0.500),
        (-0.52, 0.63, 0.060, 0.350),
        (REAR_BUMPER_Z_BACK, 0.61, 0.065, 0.250),
    ]
    for z, hw, y_lo, y_hi in slices:
        for sx in (-1.0, 1.0):
            pts_gltf.append((sx * hw, y_lo, z))
            pts_gltf.append((sx * hw * 0.85, y_hi, z))
    for p in pts_gltf:
        bm.verts.new(to_bl(p))
    bm.verts.ensure_lookup_table()
    bmesh.ops.convex_hull(bm, input=bm.verts)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    # Triangulate so triangle count is explicit and <= 255
    bmesh.ops.triangulate(bm, faces=bm.faces)
    assert len(bm.faces) <= 255, f"COL_body has {len(bm.faces)} tris > 255"

    me = bpy.data.meshes.new("COL_body")
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new("COL_body", me)
    bpy.context.scene.collection.objects.link(ob)
    if parent is not None:
        ob.parent = parent
    return ob


# ---------------------------------------------------------------------------
# Full Scene Assembly, Export & Renders
# ---------------------------------------------------------------------------
def build_kart_scene():
    _ensure_blender()
    reset_scene()
    mats = create_materials()
    root = bpy.data.objects.new(KART_ID, None)
    root.empty_display_type = "PLAIN_AXES"
    bpy.context.scene.collection.objects.link(root)

    for lod in (0, 1, 2):
        build_body_object(lod, mats, root)
    for w in WHEEL_ORDER:
        build_wheel_object(w, mats, root)
    build_steering_wheel_object(mats, root)
    build_collider_object(root)
    return root


def export_kart_package(out_dir):
    out_path = Path(out_dir).resolve()
    out_path.mkdir(parents=True, exist_ok=True)
    validate_params()
    build_kart_scene()

    raw_tmp = out_path / (KART_ID + ".raw.glb")
    bpy.ops.export_scene.gltf(
        filepath=str(raw_tmp),
        export_format="GLB",
        export_yup=True,
        export_apply=True,
        export_materials="EXPORT",
        export_texcoords=False,
        export_normals=True,
        export_tangents=False,
        export_animations=False,
        export_cameras=False,
        export_lights=False,
        export_copyright="Original work, see PROVENANCE.json",
    )
    raw_bytes = raw_tmp.read_bytes()
    raw_tmp.unlink()
    glb_bytes = normalize_glb_bytes(raw_bytes)
    glb_file = out_path / (KART_ID + ".glb")
    glb_file.write_bytes(glb_bytes)

    stats = compute_stats_from_glb(glb_bytes)
    py_ver = f"{sys.version_info.major}.{sys.version_info.minor}.{sys.version_info.micro}"
    files = {
        KART_ID + ".glb": glb_bytes,
        "vehicle.json": dumps_json(build_vehicle(stats)),
        "handling.default.json": dumps_json(HANDLING),
        "mod.json": dumps_json(build_mod()),
        "model-stats.json": dumps_json({"schemaVersion": 0, "meshes": stats}),
        "PROVENANCE.json": dumps_json(build_provenance(bpy.app.version_string, py_ver)),
    }
    for name, content in files.items():
        if name != KART_ID + ".glb":
            (out_path / name).write_bytes(content)
        print(f"[kart_model] wrote {out_path / name} ({len(content)} B, sha256={sha256_bytes(content)[:12]})")
    return files, stats


def _composite_rgba_over_bg(png_path, bg_rgb=(172, 178, 186)):
    """Flatten RGBA PNG over uniform studio grey with stdlib zlib (eliminates background noise -> <250 kB PNG)."""
    import zlib
    raw = png_path.read_bytes()
    assert raw[:8] == b"\x89PNG\r\n\x1a\n"
    pos = 8
    ihdr = None
    idat = bytearray()
    while pos < len(raw):
        clen, ctype = struct.unpack_from(">I4s", raw, pos)
        cdata = raw[pos + 8:pos + 8 + clen]
        pos += 12 + clen
        if ctype == b"IHDR":
            ihdr = struct.unpack(">IIBBBBB", cdata)
        elif ctype == b"IDAT":
            idat.extend(cdata)
        elif ctype == b"IEND":
            break
    w, h, bd, ct, _, _, _ = ihdr
    assert bd == 8 and ct == 6, f"Expected 8-bit RGBA PNG, got bd={bd} ct={ct}"
    decomp = zlib.decompress(bytes(idat))
    stride = w * 4
    prev = bytearray(stride)
    rgb_rows = bytearray()
    br, bg, bb = bg_rgb
    for y in range(h):
        f = decomp[y * (stride + 1)]
        row = bytearray(decomp[y * (stride + 1) + 1:(y + 1) * (stride + 1)])
        for i in range(stride):
            a = row[i - 4] if i >= 4 else 0
            b = prev[i]
            c = prev[i - 4] if i >= 4 else 0
            if f == 1:
                row[i] = (row[i] + a) & 0xFF
            elif f == 2:
                row[i] = (row[i] + b) & 0xFF
            elif f == 3:
                row[i] = (row[i] + ((a + b) >> 1)) & 0xFF
            elif f == 4:
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                pr = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                row[i] = (row[i] + pr) & 0xFF
        prev = row
        rgb_rows.append(1)  # Sub filter on RGB row compresses uniform studio background tightly
        pr_r = pr_g = pr_b = 0
        for x in range(w):
            o = x * 4
            alpha = row[o + 3]
            if alpha < 5:
                cr, cg, cb = br, bg, bb
            elif alpha == 255:
                cr, cg, cb = row[o], row[o + 1], row[o + 2]
            else:
                ia = 255 - alpha
                cr = (row[o] * alpha + br * ia + 127) // 255
                cg = (row[o + 1] * alpha + bg * ia + 127) // 255
                cb = (row[o + 2] * alpha + bb * ia + 127) // 255
            rgb_rows.append((cr - pr_r) & 0xFF)
            rgb_rows.append((cg - pr_g) & 0xFF)
            rgb_rows.append((cb - pr_b) & 0xFF)
            pr_r, pr_g, pr_b = cr, cg, cb

    def chunk(tag, payload):
        crc = zlib.crc32(tag + payload) & 0xFFFFFFFF
        return struct.pack(">I", len(payload)) + tag + payload + struct.pack(">I", crc)

    out = bytearray(b"\x89PNG\r\n\x1a\n")
    out.extend(chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)))
    out.extend(chunk(b"IDAT", zlib.compress(bytes(rgb_rows), level=9)))
    out.extend(chunk(b"IEND", b""))
    png_path.write_bytes(bytes(out))


def _setup_studio_render_env():
    """Configure neutral studio lighting, shadow-catcher floor, and Cycles CPU settings."""
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = RENDER_SAMPLES
    sc.cycles.use_denoising = True
    sc.cycles.seed = 42
    sc.cycles.use_animated_seed = False
    sc.cycles.max_bounces = 4
    sc.render.resolution_x = RENDER_W
    sc.render.resolution_y = RENDER_H
    sc.render.resolution_percentage = 100
    sc.render.film_transparent = True
    sc.render.dither_intensity = 0.0
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    sc.render.image_settings.color_depth = "8"
    sc.render.image_settings.compression = 90
    sc.view_settings.view_transform = "Standard"
    sc.view_settings.look = "None"

    world = bpy.data.worlds.new("StudioWorld")
    if not world.use_nodes:
        world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.72, 0.74, 0.78, 1.0)
    bg.inputs["Strength"].default_value = 0.90
    sc.world = world

    # Localized shadow-catcher floor disc at Y_gltf = 0 (Z_bl = 0)
    bm = bmesh.new()
    bmesh.ops.create_circle(bm, cap_ends=True, radius=2.6, segments=48)
    me = bpy.data.meshes.new("StudioFloor")
    bm.to_mesh(me)
    bm.free()
    floor = bpy.data.objects.new("StudioFloor", me)
    floor.is_shadow_catcher = True
    sc.collection.objects.link(floor)

    # Key sun + soft fill area light + subtle rim light
    sun_data = bpy.data.lights.new("KeySun", type="SUN")
    sun_data.energy = 2.0
    sun_data.angle = math.radians(8.0)
    sun = bpy.data.objects.new("KeySun", sun_data)
    sun.location = Vector(to_bl((3.0, 4.5, 3.0)))
    sun.rotation_euler = (Vector(to_bl((0.0, 0.0, 0.0))) - sun.location).to_track_quat("-Z", "Y").to_euler()
    sc.collection.objects.link(sun)

    fill_data = bpy.data.lights.new("FillArea", type="AREA")
    fill_data.energy = 40.0
    fill_data.size = 3.5
    fill = bpy.data.objects.new("FillArea", fill_data)
    fill.location = Vector(to_bl((-2.8, 2.2, -2.0)))
    fill.rotation_euler = (Vector(to_bl((0.0, 0.2, 0.0))) - fill.location).to_track_quat("-Z", "Y").to_euler()
    sc.collection.objects.link(fill)


def render_kart_views(render_dir):
    out_dir = Path(render_dir).resolve()
    out_dir.mkdir(parents=True, exist_ok=True)
    build_kart_scene()
    # Hide LOD1, LOD2, COL_body so only body_LOD0 + wheels + steering_wheel render
    for name in ("body_LOD1", "body_LOD2", "COL_body"):
        ob = bpy.data.objects.get(name)
        if ob is not None:
            ob.hide_render = True
            ob.hide_viewport = True

    _setup_studio_render_env()
    sc = bpy.context.scene
    cam_data = bpy.data.cameras.new("RenderCam")
    cam_data.clip_start = 0.05
    cam_data.clip_end = 50.0
    cam_ob = bpy.data.objects.new("RenderCam", cam_data)
    sc.collection.objects.link(cam_ob)
    sc.camera = cam_ob

    written = []
    for fname, loc_gl, target_gl, lens_mm in RENDER_VIEWS:
        cam_data.lens = lens_mm
        loc_bl = Vector(to_bl(loc_gl))
        tgt_bl = Vector(to_bl(target_gl))
        cam_ob.location = loc_bl
        cam_ob.rotation_euler = (tgt_bl - loc_bl).to_track_quat("-Z", "Y").to_euler()
        png_path = out_dir / fname
        sc.render.filepath = str(png_path)
        bpy.ops.render.render(write_still=True)
        _composite_rgba_over_bg(png_path)
        sz = png_path.stat().st_size
        print(f"[kart_model] rendered {png_path} ({sz} B)")
        if sz > RENDER_MAX_BYTES:
            raise RuntimeError(f"Render {png_path} is {sz} B > {RENDER_MAX_BYTES} B limit")
        written.append(png_path)
    return written


def verify_determinism(committed_dir=DEFAULT_OUT_DIR):
    """Run two separate exports into temp dirs and assert byte-equality with committed package."""
    committed = Path(committed_dir)
    tmp_root = REPO / "artifacts" / "tmp" / "kart-verify"
    tmp_root.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=str(tmp_root)) as td:
        d1 = Path(td) / "run1"
        d2 = Path(td) / "run2"
        f1, _ = export_kart_package(d1)
        f2, _ = export_kart_package(d2)
        for name in f1:
            assert f1[name] == f2[name], f"Non-deterministic output across two runs: {name}"
            comm_file = committed / name
            assert comm_file.is_file(), f"Committed file missing: {comm_file}"
            assert comm_file.read_bytes() == f1[name], f"Committed {name} differs from fresh export"
            print(f"[kart_model] VERIFY PASS {name} sha256={sha256_bytes(f1[name])}")


def main(argv=None):
    # Blender passes script args after `--`
    if argv is None:
        raw = sys.argv
        argv = raw[raw.index("--") + 1:] if "--" in raw else []
    ap = argparse.ArgumentParser(description="Deterministic headless Blender 5.2 racing kart generator (WI-077).")
    ap.add_argument("--out", help="Output directory for whatif-kart package (glb + json)")
    ap.add_argument("--render", help="Output directory for 4 PNG preview renders (1280x720)")
    ap.add_argument("--verify", action="store_true", help="Run 2x export and compare SHA-256 against committed package")
    args = ap.parse_args(argv)

    if not any((args.out, args.render, args.verify)):
        validate_params()
        print(f"[kart_model] parameters valid (no bpy action requested): {KART_ID}, wheelbase={WHEELBASE} m, track={TRACK_WIDTH} m")
        return 0

    if args.out:
        export_kart_package(args.out)
    if args.render:
        render_kart_views(args.render)
    if args.verify:
        verify_determinism()
    return 0


if __name__ == "__main__":
    sys.exit(main())
