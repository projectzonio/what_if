#!/usr/bin/env python
"""Procedural Blender 5.2 Geometry Nodes + Cycles shader rig for seasonal vegetation (RG-199).

Constructs deterministic, continuous Growth (0..1) and cyclical Season (0..5) rigs
for four archetypes: deciduous_tree, conifer_tree, flowering_shrub, and meadow_grass.

CLI (inside Blender 5.2 headless):
  blender.exe --factory-startup -b --python tools/assets/blender/procedural_veg_rig.py -- --verify
  blender.exe --factory-startup -b --python tools/assets/blender/procedural_veg_rig.py -- --preset deciduous_tree --growth 0.7 --season 2.35 --export-attrs artifacts/rg199/attrs
  blender.exe --factory-startup -b --python tools/assets/blender/procedural_veg_rig.py -- --save-blend artifacts/rg199/whatif_veg_rig.blend
  blender.exe --factory-startup -b --python tools/assets/blender/procedural_veg_rig.py -- --render-matrix artifacts/rg199/previews
"""
import argparse
import hashlib
import json
import math
import os
import sys
import time

try:
    import bpy  # type: ignore
    import numpy as np  # type: ignore
except ImportError:
    bpy = None
    try:
        import numpy as np  # type: ignore
    except ImportError:
        np = None

HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
DEFAULT_PRESET_DIR = os.path.join(REPO_ROOT, "assets", "original", "whatif-vegetation-rig", "presets")

PRESET_IDS = ("deciduous_tree", "conifer_tree", "flowering_shrub", "meadow_grass")
REQUIRED_ATTRIBUTES = ("branch_growth_order", "cluster_random_phase", "crown_ao", "wind_weight")
ORGAN_CLASSES = {"wood": 0.12, "leaf": 0.37, "bud": 0.54, "blossom": 0.68, "fruit": 0.87}
MATERIAL_SLOTS = ("Bark", "Bud", "Blossom", "Leaf", "Fruit")

VERIFY_GROWTHS = (0.08, 0.25, 0.55, 1.0)
VERIFY_SEASONS = (0.5, 1.5, 2.35, 3.6, 4.45, 4.95)
AUTUMN_DECAY_SEASONS = (4.1, 4.3, 4.5, 4.7, 4.85, 4.95)
GOLDEN_ANGLE_DEG = 137.50776405003785
GOLDEN_ANGLE_RAD = math.radians(GOLDEN_ANGLE_DEG)

# Compact 5x7 bitmap font (rows top->bottom, 5 bits MSB->LSB) for PIL-free Blender contact-sheet labels.
_FONT_5X7 = {
    " ": (0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00),
    ".": (0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C),
    ",": (0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x08),
    ":": (0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00),
    "-": (0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00),
    "_": (0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1F),
    "/": (0x01, 0x02, 0x04, 0x04, 0x08, 0x10, 0x00),
    "=": (0x00, 0x00, 0x1F, 0x00, 0x1F, 0x00, 0x00),
    "(": (0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02),
    ")": (0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08),
    ">": (0x10, 0x08, 0x04, 0x02, 0x04, 0x08, 0x10),
    "0": (0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E),
    "1": (0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E),
    "2": (0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F),
    "3": (0x1E, 0x01, 0x01, 0x0E, 0x01, 0x01, 0x1E),
    "4": (0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02),
    "5": (0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E),
    "6": (0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E),
    "7": (0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08),
    "8": (0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E),
    "9": (0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C),
    "A": (0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11),
    "B": (0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E),
    "C": (0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E),
    "D": (0x1E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x1E),
    "E": (0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F),
    "F": (0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10),
    "G": (0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F),
    "H": (0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11),
    "I": (0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E),
    "J": (0x07, 0x02, 0x02, 0x02, 0x12, 0x12, 0x0C),
    "K": (0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11),
    "L": (0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F),
    "M": (0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11),
    "N": (0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11),
    "O": (0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E),
    "P": (0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10),
    "Q": (0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D),
    "R": (0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11),
    "S": (0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E),
    "T": (0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04),
    "U": (0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E),
    "V": (0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04),
    "W": (0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11),
    "X": (0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11),
    "Y": (0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04),
    "Z": (0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F),
}


# ---------------------------------------------------------------------------
# Pure-Python phenology reference math & preset validation
# ---------------------------------------------------------------------------
def _clamp(v, lo=0.0, hi=1.0):
    return lo if v < lo else (hi if v > hi else v)


def _smoothstep(fmin, fmax, tmin, tmax, value):
    t = _clamp((value - fmin) / max(fmax - fmin, 1e-8), 0.0, 1.0)
    s = t * t * (3.0 - 2.0 * t)
    return tmin + (tmax - tmin) * s


def phenology_curves(season, cluster_phase=0.5, evergreen_retention=0.0, autumn_asynchrony=0.40, dormant_bud_scale=0.38):
    """Exact analytic reference curves matching the Geometry Nodes phenology graph."""
    s = float(season) % 5.0
    bud_swell = _smoothstep(0.80, 1.70, dormant_bud_scale, 1.0, s)
    bud_drop = _smoothstep(1.90, 2.25, 1.0, 0.0, s)
    next_dormant = _smoothstep(4.75, 5.00, 0.0, dormant_bud_scale, s)
    bud_scale = max(bud_swell * bud_drop, next_dormant)

    blossom_weight = _smoothstep(1.85, 2.28, 0.0, 1.0, s) * _smoothstep(2.42, 2.82, 1.0, 0.0, s)
    fruit_weight = _smoothstep(2.95, 3.45, 0.0, 1.0, s) * _smoothstep(3.90, 4.40, 1.0, 0.0, s)

    flush = _smoothstep(1.95, 2.65, 0.0, 1.0, s)
    s_local = (s - 4.0) * 1.45 - cluster_phase * autumn_asynchrony
    abscission = _smoothstep(0.20, 0.90, 1.0, 0.0, s_local)
    deciduous_leaf = flush * abscission
    is_evergreen = cluster_phase < evergreen_retention
    leaf_scale = max(0.82, deciduous_leaf) if is_evergreen else deciduous_leaf

    return {
        "season_mod": s,
        "bud_scale": bud_scale,
        "blossom_weight": blossom_weight,
        "fruit_weight": fruit_weight,
        "leaf_scale": leaf_scale,
        "autumn_t": _clamp(s_local / 0.90, 0.0, 1.0) if s >= 4.0 else 0.0,
    }


def validate_preset(data):
    """Validate one vegetation rig preset dict; raises ValueError on invalid fields."""
    if not isinstance(data, dict):
        raise ValueError("preset must be a JSON object")
    if data.get("schema") != "nightracer.veg-rig-preset.v1":
        raise ValueError("unsupported preset schema: %r" % (data.get("schema"),))
    pid = data.get("preset_id")
    if not isinstance(pid, str) or not pid.strip():
        raise ValueError("preset_id must be a non-empty string")
    arch = data.get("archetype")
    if arch not in ("woody", "grass"):
        raise ValueError("%s: invalid archetype %r" % (pid, arch))
    if not isinstance(data.get("seed"), int):
        raise ValueError("%s: seed must be int" % pid)

    organs = data.get("organs")
    if not isinstance(organs, dict):
        raise ValueError("%s: organs must be dict" % pid)
    for k in ("bud", "blossom", "leaf", "fruit"):
        if k not in organs or not isinstance(organs[k], dict):
            raise ValueError("%s: missing organ %s" % (pid, k))
        if float(organs[k].get("size_m", 0.0)) <= 0.0:
            raise ValueError("%s: organ %s size_m must be > 0" % (pid, k))

    colors = data.get("colors")
    if not isinstance(colors, dict):
        raise ValueError("%s: colors must be dict" % pid)
    for ck in ("bark_summer", "bark_winter", "bud_dormant", "bud_open", "blossom_a", "blossom_b",
               "leaf_spring", "leaf_summer", "leaf_winter", "fruit_unripe", "fruit_ripe"):
        rgba = colors.get(ck)
        if not isinstance(rgba, list) or len(rgba) != 4 or any(not (0.0 <= float(c) <= 1.0) for c in rgba):
            raise ValueError("%s: colors.%s must be RGBA in [0,1]" % (pid, ck))
    ramp = colors.get("autumn_ramp")
    if not isinstance(ramp, list) or len(ramp) < 2:
        raise ValueError("%s: autumn_ramp must have >= 2 stops" % pid)

    if arch == "woody":
        tr = data.get("trunk") or {}
        br = data.get("branching") or {}
        if float(tr.get("height_m", 0.0)) <= 0.0 or float(tr.get("radius_max_m", 0.0)) <= 0.0:
            raise ValueError("%s: trunk height_m and radius_max_m must be > 0" % pid)
        if int(tr.get("stem_count", 0)) < 1:
            raise ValueError("%s: stem_count must be >= 1" % pid)
        ths = br.get("order_thresholds") or []
        if len(ths) != 3 or not (0.0 < ths[0] < ths[1] < ths[2] < 1.0):
            raise ValueError("%s: order_thresholds must strictly ascend in (0,1)" % pid)
        for key in ("points_per_order", "attach_start", "attach_end", "length_ratio", "radius_ratio", "pitch_deg", "droop", "up_bias"):
            if len(br.get(key) or []) != 3:
                raise ValueError("%s: branching.%s must have length 3" % (pid, key))
    else:
        gr = data.get("grass") or {}
        if int(gr.get("min_tillers", 0)) < 1 or int(gr.get("max_tillers", 0)) < int(gr.get("min_tillers", 0)):
            raise ValueError("%s: invalid grass tiller counts" % pid)
        if float(gr.get("blade_height_m", 0.0)) <= 0.0 or float(gr.get("culm_height_m", 0.0)) <= 0.0:
            raise ValueError("%s: grass heights must be > 0" % pid)
    return data


def load_preset(preset_id, preset_dir=DEFAULT_PRESET_DIR):
    path = os.path.join(preset_dir, f"{preset_id}.json")
    with open(path, "r", encoding="utf-8") as fh:
        return validate_preset(json.load(fh))


def load_all_presets(preset_dir=DEFAULT_PRESET_DIR):
    return {pid: load_preset(pid, preset_dir) for pid in PRESET_IDS}


# ---------------------------------------------------------------------------
# Shared Blender NodeBuilder (GeometryNodeTree + ShaderNodeTree)
# ---------------------------------------------------------------------------
class NodeBuilder:
    """Ergonomic, zero-boilerplate helper for Blender 5.2 Geometry & Shader node trees."""

    def __init__(self, tree):
        self.tree = tree
        self._col = 0
        self._row = 0

    def node(self, bl_idname, label=None, loc=None, **props):
        n = self.tree.nodes.new(bl_idname)
        if label:
            n.label = label
        if loc is not None:
            n.location = loc
        else:
            n.location = (self._col * 220, -self._row * 160)
            self._col += 1
            if self._col >= 8:
                self._col = 0
                self._row += 1
        for k, v in props.items():
            setattr(n, k, v)
        return n

    @staticmethod
    def find_socket(sockets, key, sock_type=None):
        if isinstance(key, int):
            return sockets[key]
        matches = [s for s in sockets if s.name == key and s.enabled]
        if sock_type is not None:
            typed = [s for s in matches if s.type == sock_type]
            if typed:
                return typed[0]
        if matches:
            return matches[0]
        all_named = [s for s in sockets if s.name == key]
        if all_named:
            return all_named[0]
        raise KeyError(f"Socket {key!r} (type={sock_type}) not found in {[s.name for s in sockets]}")

    def link(self, src, dst_node, dst_key, dst_type=None):
        sock = self.find_socket(dst_node.inputs, dst_key, dst_type)
        if src is None:
            return sock
        if hasattr(src, "node"):  # NodeSocket
            self.tree.links.new(src, sock)
        else:
            sock.default_value = src
        return sock

    def math(self, op, a, b=None, clamp=False):
        n = self.node("ShaderNodeMath", operation=op, use_clamp=clamp)
        self.link(a, n, 0)
        if b is not None:
            self.link(b, n, 1)
        return n.outputs[0]

    def vmath(self, op, a, b=None, scale=None):
        n = self.node("ShaderNodeVectorMath", operation=op)
        self.link(a, n, 0)
        if b is not None:
            self.link(b, n, 1)
        if scale is not None:
            self.link(scale, n, "Scale")
        return n.outputs["Value" if op in ("LENGTH", "DISTANCE", "DOT_PRODUCT") else "Vector"]

    def map_range(self, val, fmin, fmax, tmin, tmax, interp="SMOOTHSTEP", clamp=True):
        n = self.node("ShaderNodeMapRange", data_type="FLOAT", interpolation_type=interp, clamp=clamp)
        self.link(val, n, "Value")
        self.link(fmin, n, "From Min")
        self.link(fmax, n, "From Max")
        self.link(tmin, n, "To Min")
        self.link(tmax, n, "To Max")
        return n.outputs["Result"]

    def compare(self, op, a, b, data_type="FLOAT"):
        n = self.node("FunctionNodeCompare", data_type=data_type, operation=op)
        self.link(a, n, 0)
        self.link(b, n, 1)
        return n.outputs["Result"]

    def bool_math(self, op, a, b=None):
        n = self.node("FunctionNodeBooleanMath", operation=op)
        self.link(a, n, 0)
        if b is not None:
            self.link(b, n, 1)
        return n.outputs["Boolean"]

    def mix(self, data_type, fac, a, b, clamp_factor=True):
        n = self.node("ShaderNodeMix", data_type=data_type, clamp_factor=clamp_factor)
        sock_t = {"FLOAT": "VALUE", "VECTOR": "VECTOR", "RGBA": "RGBA", "ROTATION": "ROTATION"}[data_type]
        self.link(fac, n, "Factor", "VALUE")
        self.link(a, n, "A", sock_t)
        self.link(b, n, "B", sock_t)
        return self.find_socket(n.outputs, "Result", sock_t)

    def combine_xyz(self, x=0.0, y=0.0, z=0.0):
        n = self.node("ShaderNodeCombineXYZ")
        self.link(x, n, "X")
        self.link(y, n, "Y")
        self.link(z, n, "Z")
        return n.outputs["Vector"]

    def separate_xyz(self, vec):
        n = self.node("ShaderNodeSeparateXYZ")
        self.link(vec, n, "Vector")
        return n.outputs["X"], n.outputs["Y"], n.outputs["Z"]

    def random_val(self, min_v, max_v, id_sock=None, seed=0, data_type="FLOAT"):
        n = self.node("FunctionNodeRandomValue", data_type=data_type)
        self.link(min_v, n, "Min")
        self.link(max_v, n, "Max")
        if id_sock is not None:
            self.link(id_sock, n, "ID")
        n.inputs["Seed"].default_value = seed
        return self.find_socket(n.outputs, "Value")

    def store_attr(self, geom, name, val, data_type="FLOAT", domain="POINT", selection=None):
        n = self.node("GeometryNodeStoreNamedAttribute", data_type=data_type, domain=domain)
        self.link(geom, n, "Geometry")
        if selection is not None:
            self.link(selection, n, "Selection")
        n.inputs["Name"].default_value = name
        self.link(val, n, "Value")
        return n.outputs["Geometry"]

    def named_attr(self, name, data_type="FLOAT"):
        n = self.node("GeometryNodeInputNamedAttribute", data_type=data_type)
        n.inputs["Name"].default_value = name
        return n.outputs["Attribute"]

    def trim_curve(self, curve, start=0.0, end=1.0, selection=None):
        n = self.node("GeometryNodeTrimCurve", mode="FACTOR")
        self.link(curve, n, "Curve")
        if selection is not None:
            self.link(selection, n, "Selection")
        self.link(start, n, "Start", "VALUE")
        self.link(end, n, "End", "VALUE")
        return n.outputs["Curve"]

    def set_curve_radius(self, curve, radius, selection=None):
        n = self.node("GeometryNodeSetCurveRadius")
        self.link(curve, n, "Curve")
        if selection is not None:
            self.link(selection, n, "Selection")
        self.link(radius, n, "Radius")
        return n.outputs["Curve"]

    def curve_to_mesh(self, curve, radius_res=5, fill_caps=True, profile=None):
        if profile is None:
            circ = self.node("GeometryNodeCurvePrimitiveCircle", mode="RADIUS")
            circ.inputs["Resolution"].default_value = radius_res
            circ.inputs["Radius"].default_value = 1.0
            profile = circ.outputs["Curve"]
        ir = self.node("GeometryNodeInputRadius")
        c2m = self.node("GeometryNodeCurveToMesh")
        self.link(curve, c2m, "Curve")
        self.link(profile, c2m, "Profile Curve")
        self.link(ir.outputs["Radius"], c2m, "Scale")
        c2m.inputs["Fill Caps"].default_value = fill_caps
        return c2m.outputs["Mesh"]

    def join(self, *geoms):
        n = self.node("GeometryNodeJoinGeometry")
        inp = n.inputs["Geometry"]
        for g in geoms:
            if g is not None:
                self.tree.links.new(g, inp)
        return n.outputs["Geometry"]

    def set_material(self, geom, mat):
        n = self.node("GeometryNodeSetMaterial")
        self.link(geom, n, "Geometry")
        n.inputs["Material"].default_value = mat
        return n.outputs["Geometry"]

    def set_smooth(self, mesh, smooth=True):
        n = self.node("GeometryNodeSetShadeSmooth")
        self.link(mesh, n, "Mesh")
        n.inputs["Shade Smooth"].default_value = smooth
        return n.outputs["Mesh"]

    def switch(self, input_type, cond, false_val, true_val):
        n = self.node("GeometryNodeSwitch", input_type=input_type)
        self.link(cond, n, "Switch")
        self.link(false_val, n, "False")
        self.link(true_val, n, "True")
        return n.outputs["Output"]

    def select_3(self, idx_sock, values, input_type="FLOAT"):
        """Select one of 3 values inside a 3-iteration Repeat Zone."""
        is_ge_1 = self.compare("GREATER_EQUAL", idx_sock, 1, data_type="INT")
        is_ge_2 = self.compare("GREATER_EQUAL", idx_sock, 2, data_type="INT")
        v01 = self.switch(input_type, is_ge_1, values[0], values[1])
        return self.switch(input_type, is_ge_2, v01, values[2])

    def align_rot(self, vec, axis="Z", base_rot=None, factor=1.0):
        n = self.node("FunctionNodeAlignRotationToVector", axis=axis, pivot_axis="AUTO")
        if base_rot is not None:
            self.link(base_rot, n, "Rotation")
        self.link(factor, n, "Factor")
        self.link(vec, n, "Vector")
        return n.outputs["Rotation"]

    def rotate_rot(self, rot, euler_vec, space="LOCAL"):
        e2r = self.node("FunctionNodeEulerToRotation")
        self.link(euler_vec, e2r, "Euler")
        rr = self.node("FunctionNodeRotateRotation", rotation_space=space)
        self.link(rot, rr, "Rotation")
        self.link(e2r.outputs["Rotation"], rr, "Rotate By")
        return rr.outputs["Rotation"]

    def instance_and_realize(self, points, selection, instance, rotation=None, scale=None):
        iop = self.node("GeometryNodeInstanceOnPoints")
        self.link(points, iop, "Points")
        if selection is not None:
            self.link(selection, iop, "Selection")
        self.link(instance, iop, "Instance")
        if rotation is not None:
            self.link(rotation, iop, "Rotation")
        if scale is not None:
            self.link(scale, iop, "Scale")
        real = self.node("GeometryNodeRealizeInstances")
        self.link(iop.outputs["Instances"], real, "Geometry")
        return real.outputs["Geometry"]


# ---------------------------------------------------------------------------
# Cycles reactive shader builder (reads live GN attributes)
# ---------------------------------------------------------------------------
def _ensure_material(name):
    mat = bpy.data.materials.new(name)
    if mat.node_tree is None:
        mat.use_nodes = True
    return mat


def _shader_attr(b, attr_name):
    n = b.node("ShaderNodeAttribute")
    n.attribute_type = "GEOMETRY"
    n.attribute_name = attr_name
    return n.outputs["Factor"]


def _set_color_ramp(b, fac_sock, stops):
    cr = b.node("ShaderNodeValToRGB")
    b.link(fac_sock, cr, "Factor")
    elems = cr.color_ramp.elements
    elems[0].position = stops[0][0]
    elems[0].color = tuple(stops[0][1])
    elems[1].position = stops[-1][0]
    elems[1].color = tuple(stops[-1][1])
    for pos, col in stops[1:-1]:
        el = elems.new(pos)
        el.color = tuple(col)
    return cr.outputs["Color"]


def _build_material_slot(preset, slot_name):
    pid = preset["preset_id"]
    c = preset["colors"]
    mat = _ensure_material(f"{pid}_{slot_name}")
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.bl_idname == "ShaderNodeBsdfPrincipled")
    b = NodeBuilder(nt)

    s_mod = _shader_attr(b, "season_eval")
    phase = _shader_attr(b, "cluster_random_phase")
    ao = _shader_attr(b, "crown_ao")
    bgo = _shader_attr(b, "branch_growth_order")
    ao_shade = b.map_range(ao, 0.0, 1.0, 0.58, 1.0, interp="LINEAR")

    if slot_name == "Bark":
        # Subtle winter damp darkening near s in [0..1] and [4.5..5]
        dry_t = b.math("MULTIPLY", b.map_range(s_mod, 1.2, 2.4, 0.0, 1.0), b.map_range(s_mod, 4.1, 4.9, 1.0, 0.0))
        base = b.mix("RGBA", dry_t, tuple(c["bark_winter"]), tuple(c["bark_summer"]))
        twig_tint = b.map_range(bgo, 0.65, 1.0, 1.0, 1.25, interp="LINEAR")
        lit = b.mix("RGBA", b.math("MULTIPLY", ao_shade, twig_tint), (0.0, 0.0, 0.0, 1.0), base)
        b.link(lit, bsdf, "Base Color")
        bsdf.inputs["Roughness"].default_value = 0.85

    elif slot_name == "Bud":
        open_t = b.map_range(s_mod, 1.0, 1.85, 0.0, 1.0)
        col = b.mix("RGBA", open_t, tuple(c["bud_dormant"]), tuple(c["bud_open"]))
        lit = b.mix("RGBA", ao_shade, (0.0, 0.0, 0.0, 1.0), col)
        b.link(lit, bsdf, "Base Color")
        bsdf.inputs["Roughness"].default_value = 0.55

    elif slot_name == "Blossom":
        col = b.mix("RGBA", phase, tuple(c["blossom_a"]), tuple(c["blossom_b"]))
        lit = b.mix("RGBA", b.map_range(ao, 0.0, 1.0, 0.72, 1.0, interp="LINEAR"), (0.0, 0.0, 0.0, 1.0), col)
        b.link(lit, bsdf, "Base Color")
        bsdf.inputs["Roughness"].default_value = 0.42
        bsdf.inputs["Subsurface Weight"].default_value = 0.28
        bsdf.inputs["Subsurface Scale"].default_value = 0.03

    elif slot_name == "Leaf":
        # Spring yellow-green -> deep summer green -> asynchronous autumn ramp
        mat_t = b.map_range(s_mod, 2.15, 3.05, 0.0, 1.0)
        spring_to_summer = b.mix("RGBA", mat_t, tuple(c["leaf_spring"]), tuple(c["leaf_summer"]))
        # Conifer winter dulling on evergreen needles (s < 1.9 or s > 4.2)
        summer_band = b.math("MULTIPLY", b.map_range(s_mod, 1.5, 2.2, 0.0, 1.0), b.map_range(s_mod, 4.3, 4.95, 1.0, 0.0))
        seasonal_base = b.mix("RGBA", summer_band, tuple(c["leaf_winter"]), spring_to_summer)

        # Asynchronous autumn shift: s_local = (s - 4.0) * 1.45 - phase * async
        async_w = float(preset["organs"]["leaf"].get("autumn_asynchrony", 0.40))
        s_shift = b.math("SUBTRACT", b.math("MULTIPLY", b.math("SUBTRACT", s_mod, 4.0), 1.45), b.math("MULTIPLY", phase, async_w))
        autumn_fac = b.map_range(s_shift, 0.0, 0.85, 0.0, 1.0, interp="LINEAR")
        autumn_col = _set_color_ramp(b, autumn_fac, c["autumn_ramp"])

        in_autumn = b.map_range(s_mod, 3.95, 4.15, 0.0, 1.0)
        ret = float(preset["organs"]["leaf"].get("evergreen_retention", 0.0))
        if ret > 0.0:
            # Evergreen conifer needles dull to winter olive instead of bright red/yellow
            is_decid = b.map_range(phase, max(ret - 0.01, 0.0), min(ret + 0.01, 1.0), 0.0, 1.0, interp="LINEAR")
            autumn_mix = b.mix("RGBA", is_decid, seasonal_base, autumn_col)
            final_base = b.mix("RGBA", in_autumn, seasonal_base, autumn_mix)
        else:
            final_base = b.mix("RGBA", in_autumn, seasonal_base, autumn_col)

        lit = b.mix("RGBA", ao_shade, (0.0, 0.0, 0.0, 1.0), final_base)
        b.link(lit, bsdf, "Base Color")
        bsdf.inputs["Roughness"].default_value = 0.46
        bsdf.inputs["Subsurface Weight"].default_value = 0.22
        bsdf.inputs["Subsurface Scale"].default_value = 0.02

    elif slot_name == "Fruit":
        ripe_t = b.map_range(s_mod, 3.0, 3.55, 0.0, 1.0)
        col = b.mix("RGBA", ripe_t, tuple(c["fruit_unripe"]), tuple(c["fruit_ripe"]))
        lit = b.mix("RGBA", ao_shade, (0.0, 0.0, 0.0, 1.0), col)
        b.link(lit, bsdf, "Base Color")
        bsdf.inputs["Roughness"].default_value = float(c.get("fruit_roughness", 0.3))

    return mat


def build_veg_materials(preset):
    return {slot: _build_material_slot(preset, slot) for slot in MATERIAL_SLOTS}


# ---------------------------------------------------------------------------
# Shared procedural organ prototypes (GN helper node groups, zero externals)
# ---------------------------------------------------------------------------
def _make_prototype_group(name, build_fn):
    ng = bpy.data.node_groups.new(name, "GeometryNodeTree")
    ng.interface.new_socket("Geometry", in_out="OUTPUT", socket_type="NodeSocketGeometry")
    b = NodeBuilder(ng)
    go = b.node("NodeGroupOutput")
    geom = build_fn(b)
    b.link(geom, go, "Geometry")
    return ng


def _deform_pointed_ovoid(b, segments=7, rings=5, radius=0.35, z_stretch=1.8, taper=0.55, shift_z=0.55):
    sph = b.node("GeometryNodeMeshUVSphere")
    sph.inputs["Segments"].default_value = segments
    sph.inputs["Rings"].default_value = rings
    sph.inputs["Radius"].default_value = radius
    pos = b.node("GeometryNodeInputPosition").outputs["Position"]
    x, y, z = b.separate_xyz(pos)
    z_norm = b.map_range(z, -radius, radius, 0.0, 1.0, interp="LINEAR")
    xy_scale = b.math("SUBTRACT", 1.0, b.math("MULTIPLY", z_norm, taper))
    new_pos = b.combine_xyz(
        b.math("MULTIPLY", x, xy_scale),
        b.math("MULTIPLY", y, xy_scale),
        b.math("ADD", b.math("MULTIPLY", z, z_stretch), shift_z * radius),
    )
    sp = b.node("GeometryNodeSetPosition")
    b.link(sph.outputs["Mesh"], sp, "Geometry")
    b.link(new_pos, sp, "Position")
    return b.set_smooth(sp.outputs["Geometry"], True)


def _make_cupped_blade(b, width=0.45, length=0.80, arch=0.14, fold=0.12):
    grid = b.node("GeometryNodeMeshGrid")
    grid.inputs["Size X"].default_value = width
    grid.inputs["Size Y"].default_value = length
    grid.inputs["Vertices X"].default_value = 3
    grid.inputs["Vertices Y"].default_value = 3
    pos = b.node("GeometryNodeInputPosition").outputs["Position"]
    x, y, z = b.separate_xyz(pos)
    # Shift base to y=0..length, then map along +Z for radial instancing
    t = b.map_range(y, -0.5 * length, 0.5 * length, 0.0, 1.0, interp="LINEAR")
    # Taper silhouette: sin-like envelope (4 * t * (1 - t))^0.75
    env = b.math("POWER", b.math("MULTIPLY", b.math("MULTIPLY", t, b.math("SUBTRACT", 1.0, t)), 4.0), 0.65, clamp=True)
    nx = b.math("MULTIPLY", x, env)
    nz_y = b.math("MULTIPLY", t, length)
    ny_arch = b.math("ADD", b.math("MULTIPLY", b.math("POWER", t, 2.0), arch), b.math("MULTIPLY", b.math("ABSOLUTE", x), fold))
    sp = b.node("GeometryNodeSetPosition")
    b.link(grid.outputs["Mesh"], sp, "Geometry")
    b.link(b.combine_xyz(nx, ny_arch, nz_y), sp, "Position")
    return sp.outputs["Geometry"]


def build_organ_prototype_mesh(b_main, organ_kind, shape, size_m, mat):
    """Create a Geometry Node group outputting a normalized-size organ mesh with material + organ_class."""
    organ_cls = ORGAN_CLASSES[organ_kind]

    def _build(b):
        if shape in ("ovoid", "cone_bud"):
            g = _deform_pointed_ovoid(b, segments=6, rings=4, radius=0.35 * size_m, z_stretch=1.9 if shape == "cone_bud" else 1.5, taper=0.75 if shape == "cone_bud" else 0.55)
        elif shape == "rosette5":
            petal = _make_cupped_blade(b, width=0.48 * size_m, length=0.62 * size_m, arch=-0.16 * size_m, fold=0.06 * size_m)
            ring = b.node("GeometryNodeCurvePrimitiveCircle", mode="RADIUS")
            ring.inputs["Resolution"].default_value = 5
            ring.inputs["Radius"].default_value = 0.10 * size_m
            pts = b.node("GeometryNodeCurveToPoints", mode="EVALUATED")
            b.link(ring.outputs["Curve"], pts, "Curve")
            idx = b.node("GeometryNodeInputIndex").outputs["Index"]
            yaw = b.math("MULTIPLY", idx, 2.0 * math.pi / 5.0)
            rot = b.rotate_rot(
                b.align_rot(b.combine_xyz(0.0, 0.0, 1.0)),
                b.combine_xyz(math.radians(52.0), 0.0, yaw),
                space="GLOBAL",
            )
            # Rotate petal outward cleanly using Euler Z then X tilt
            rot = b.node("FunctionNodeEulerToRotation")
            b.link(b.combine_xyz(math.radians(55.0), 0.0, yaw), rot, "Euler")
            petals = b.instance_and_realize(pts.outputs["Points"], None, petal, rotation=rot.outputs["Rotation"])
            center = b.node("GeometryNodeMeshIcoSphere")
            center.inputs["Radius"].default_value = 0.13 * size_m
            center.inputs["Subdivisions"].default_value = 1
            g = b.join(petals, center.outputs["Mesh"])
        elif shape == "pollen_cluster":
            cone = _deform_pointed_ovoid(b, segments=5, rings=3, radius=0.22 * size_m, z_stretch=1.7, taper=0.5)
            pts = b.node("GeometryNodePoints")
            pts.inputs["Count"].default_value = 3
            idx = b.node("GeometryNodeInputIndex").outputs["Index"]
            ang = b.math("MULTIPLY", idx, 2.0 * math.pi / 3.0)
            tr = b.node("GeometryNodeSetPosition")
            b.link(pts.outputs["Points"], tr, "Geometry")
            b.link(b.combine_xyz(b.math("MULTIPLY", b.math("COSINE", ang), 0.18 * size_m), b.math("MULTIPLY", b.math("SINE", ang), 0.18 * size_m), 0.0), tr, "Position")
            rot = b.node("FunctionNodeEulerToRotation")
            b.link(b.combine_xyz(0.45, 0.0, ang), rot, "Euler")
            g = b.instance_and_realize(tr.outputs["Geometry"], None, cone, rotation=rot.outputs["Rotation"])
        elif shape == "ovate_cluster":
            leaf = _make_cupped_blade(b, width=0.48 * size_m, length=0.78 * size_m, arch=0.14 * size_m, fold=0.12 * size_m)
            pts = b.node("GeometryNodePoints")
            pts.inputs["Count"].default_value = 3
            idx = b.node("GeometryNodeInputIndex").outputs["Index"]
            ang = b.math("MULTIPLY", b.math("SUBTRACT", idx, 1.0), math.radians(48.0))
            rot = b.node("FunctionNodeEulerToRotation")
            b.link(b.combine_xyz(math.radians(38.0), 0.0, ang), rot, "Euler")
            g = b.instance_and_realize(pts.outputs["Points"], None, leaf, rotation=rot.outputs["Rotation"])
        elif shape == "needle_fan":
            needle = _make_cupped_blade(b, width=0.065 * size_m, length=0.82 * size_m, arch=0.05 * size_m, fold=0.02 * size_m)
            pts = b.node("GeometryNodePoints")
            pts.inputs["Count"].default_value = 6
            idx = b.node("GeometryNodeInputIndex").outputs["Index"]
            yaw = b.math("MULTIPLY", idx, 2.0 * math.pi / 6.0)
            rot = b.node("FunctionNodeEulerToRotation")
            b.link(b.combine_xyz(math.radians(34.0), 0.0, yaw), rot, "Euler")
            g = b.instance_and_realize(pts.outputs["Points"], None, needle, rotation=rot.outputs["Rotation"])
        elif shape == "pome":
            sph = b.node("GeometryNodeMeshUVSphere")
            sph.inputs["Segments"].default_value = 8
            sph.inputs["Rings"].default_value = 5
            sph.inputs["Radius"].default_value = 0.5 * size_m
            tr = b.node("GeometryNodeTransform")
            b.link(sph.outputs["Mesh"], tr, "Geometry")
            tr.inputs["Translation"].default_value = (0.0, 0.0, -0.55 * size_m)
            tr.inputs["Scale"].default_value = (1.0, 1.0, 0.90)
            g = b.set_smooth(tr.outputs["Geometry"], True)
        elif shape == "berry_cluster":
            berry = b.node("GeometryNodeMeshIcoSphere")
            berry.inputs["Radius"].default_value = 0.28 * size_m
            berry.inputs["Subdivisions"].default_value = 1
            pts = b.node("GeometryNodePoints")
            pts.inputs["Count"].default_value = 4
            idx = b.node("GeometryNodeInputIndex").outputs["Index"]
            ang = b.math("MULTIPLY", idx, GOLDEN_ANGLE_RAD)
            pos = b.combine_xyz(
                b.math("MULTIPLY", b.math("COSINE", ang), 0.24 * size_m),
                b.math("MULTIPLY", b.math("SINE", ang), 0.24 * size_m),
                b.math("MULTIPLY", b.math("ADD", idx, 1.0), -0.18 * size_m),
            )
            sp = b.node("GeometryNodeSetPosition")
            b.link(pts.outputs["Points"], sp, "Geometry")
            b.link(pos, sp, "Position")
            g = b.set_smooth(b.instance_and_realize(sp.outputs["Geometry"], None, berry.outputs["Mesh"]), True)
        elif shape == "cone_fruit":
            cone = b.node("GeometryNodeMeshCone")
            cone.inputs["Vertices"].default_value = 7
            cone.inputs["Side Segments"].default_value = 3
            cone.inputs["Radius Top"].default_value = 0.34 * size_m
            cone.inputs["Radius Bottom"].default_value = 0.05 * size_m
            cone.inputs["Depth"].default_value = 1.15 * size_m
            tr = b.node("GeometryNodeTransform")
            b.link(cone.outputs["Mesh"], tr, "Geometry")
            tr.inputs["Translation"].default_value = (0.0, 0.0, -0.62 * size_m)
            g = tr.outputs["Geometry"]
        elif shape in ("panicle", "seed_head"):
            grain = _deform_pointed_ovoid(b, segments=5, rings=3, radius=0.14 * size_m, z_stretch=2.1, taper=0.65)
            pts = b.node("GeometryNodePoints")
            pts.inputs["Count"].default_value = 7 if shape == "panicle" else 6
            idx = b.node("GeometryNodeInputIndex").outputs["Index"]
            ang = b.math("MULTIPLY", idx, GOLDEN_ANGLE_RAD)
            rad_off = 0.22 * size_m if shape == "panicle" else 0.14 * size_m
            z_off = b.math("MULTIPLY", idx, 0.20 * size_m * (1.0 if shape == "panicle" else -0.7))
            sp = b.node("GeometryNodeSetPosition")
            b.link(pts.outputs["Points"], sp, "Geometry")
            b.link(b.combine_xyz(b.math("MULTIPLY", b.math("COSINE", ang), rad_off), b.math("MULTIPLY", b.math("SINE", ang), rad_off), z_off), sp, "Position")
            rot = b.node("FunctionNodeEulerToRotation")
            b.link(b.combine_xyz(0.45 if shape == "panicle" else 2.55, 0.0, ang), rot, "Euler")
            g = b.instance_and_realize(sp.outputs["Geometry"], None, grain, rotation=rot.outputs["Rotation"])
        else:
            raise ValueError(f"Unknown organ prototype shape {shape!r}")

        g = b.set_material(g, mat)
        return b.store_attr(g, "organ_class", organ_cls, data_type="FLOAT", domain="POINT")

    proto_ng = _make_prototype_group(f"_Org_{mat.name}_{shape}", _build)
    gn_inst = b_main.node("GeometryNodeGroup")
    gn_inst.node_tree = proto_ng
    return gn_inst.outputs["Geometry"]


# ---------------------------------------------------------------------------
# Phenology GN subgraph (shared by woody and grass rigs)
# ---------------------------------------------------------------------------
def _build_phenology_nodes(b, season_in, phase_field, preset):
    """Build smooth modular Season (mod 5.0) evaluation inside Geometry Nodes."""
    organs = preset["organs"]
    s_mod = b.math("FLOORED_MODULO", season_in, 5.0)

    dormant_d = float(organs["bud"].get("dormant_scale", 0.38))
    bud_swell = b.map_range(s_mod, 0.80, 1.70, dormant_d, 1.0)
    bud_drop = b.map_range(s_mod, 1.90, 2.25, 1.0, 0.0)
    bud_next = b.map_range(s_mod, 4.75, 5.00, 0.0, dormant_d)
    bud_scale = b.math("MAXIMUM", b.math("MULTIPLY", bud_swell, bud_drop), bud_next)

    blossom_w = b.math("MULTIPLY", b.map_range(s_mod, 1.85, 2.28, 0.0, 1.0), b.map_range(s_mod, 2.42, 2.82, 1.0, 0.0))
    fruit_w = b.math("MULTIPLY", b.map_range(s_mod, 2.95, 3.45, 0.0, 1.0), b.map_range(s_mod, 3.90, 4.40, 1.0, 0.0))

    flush = b.map_range(s_mod, 1.95, 2.65, 0.0, 1.0)
    async_w = float(organs["leaf"].get("autumn_asynchrony", 0.40))
    s_local = b.math("SUBTRACT", b.math("MULTIPLY", b.math("SUBTRACT", s_mod, 4.0), 1.45), b.math("MULTIPLY", phase_field, async_w))
    abscission = b.map_range(s_local, 0.20, 0.90, 1.0, 0.0)
    deciduous_leaf = b.math("MULTIPLY", flush, abscission)

    ret = float(organs["leaf"].get("evergreen_retention", 0.0))
    if ret > 0.0:
        is_evergreen = b.compare("LESS_THAN", phase_field, ret)
        evergreen_scale = b.math("MAXIMUM", 0.82, deciduous_leaf)
        leaf_scale = b.mix("FLOAT", is_evergreen, deciduous_leaf, evergreen_scale)
    else:
        leaf_scale = deciduous_leaf

    return {
        "s_mod": s_mod,
        "bud_scale": bud_scale,
        "blossom_weight": blossom_w,
        "fruit_weight": fruit_w,
        "leaf_scale": leaf_scale,
    }


def _store_final_nrm_attributes(b, geom, s_mod, max_h, max_r):
    """Ensure required NRM1/RG-200 attributes exist on evaluated mesh and stay in [0, 1]."""
    pos = b.node("GeometryNodeInputPosition").outputs["Position"]
    x, y, z = b.separate_xyz(pos)
    z_norm = b.map_range(z, 0.0, max(max_h, 0.05), 0.0, 1.0, interp="LINEAR", clamp=True)
    r_xy = b.math("SQRT", b.math("ADD", b.math("MULTIPLY", x, x), b.math("MULTIPLY", y, y)))
    r_norm = b.map_range(r_xy, 0.0, max(max_r, 0.05), 0.0, 1.0, interp="LINEAR", clamp=True)

    crown_ao = b.math("ADD", 0.15, b.math("ADD", b.math("MULTIPLY", z_norm, 0.45), b.math("MULTIPLY", r_norm, 0.40)), clamp=True)

    # Wood keeps quadratic trunk flex (pinned at base), organs blend height + radius
    organ_cls = b.named_attr("organ_class", "FLOAT")
    is_wood = b.compare("LESS_THAN", organ_cls, 0.25)
    wind_wood = b.math("MULTIPLY", b.math("POWER", z_norm, 2.0, clamp=True), 0.35, clamp=True)
    wind_organ = b.math("ADD", b.math("MULTIPLY", z_norm, 0.55), b.math("MULTIPLY", r_norm, 0.45), clamp=True)
    wind_w = b.mix("FLOAT", is_wood, wind_organ, wind_wood)

    bgo = b.math("MAXIMUM", 0.0, b.math("MINIMUM", 1.0, b.named_attr("branch_growth_order", "FLOAT")), clamp=True)
    phase = b.math("MAXIMUM", 0.0, b.math("MINIMUM", 1.0, b.named_attr("cluster_random_phase", "FLOAT")), clamp=True)

    geom = b.store_attr(geom, "branch_growth_order", bgo)
    geom = b.store_attr(geom, "cluster_random_phase", phase)
    geom = b.store_attr(geom, "crown_ao", crown_ao)
    geom = b.store_attr(geom, "wind_weight", wind_w)
    geom = b.store_attr(geom, "season_eval", s_mod)
    return geom


# ---------------------------------------------------------------------------
# Woody branching rig builder (deciduous_tree, conifer_tree, flowering_shrub)
# ---------------------------------------------------------------------------
def _build_trunk_curves(b, preset, growth_in):
    tr = preset["trunk"]
    h = float(tr["height_m"])
    bx = float(tr["bend_x_m"])
    by = float(tr["bend_y_m"])
    r_max = float(tr["radius_max_m"])
    taper = float(tr["taper_power"])
    stem_count = int(tr["stem_count"])
    seed = int(preset["seed"])

    seg = b.node("GeometryNodeCurvePrimitiveBezierSegment")
    seg.inputs["Resolution"].default_value = int(tr["resolution"])
    seg.inputs["Start"].default_value = (0.0, 0.0, 0.0)
    seg.inputs["Start Handle"].default_value = (0.25 * bx, 0.25 * by, 0.35 * h)
    seg.inputs["End Handle"].default_value = (-0.35 * bx, 0.65 * by, 0.72 * h)
    seg.inputs["End"].default_value = (bx, by, h)

    if stem_count > 1:
        spread = math.radians(float(tr["stem_spread_deg"]))
        pts = b.node("GeometryNodePoints")
        pts.inputs["Count"].default_value = stem_count
        idx = b.node("GeometryNodeInputIndex").outputs["Index"]
        yaw = b.math("MULTIPLY", idx, GOLDEN_ANGLE_RAD)
        tilt = b.random_val(0.65 * spread, 1.15 * spread, id_sock=idx, seed=seed + 11)
        pos_off = b.combine_xyz(b.math("MULTIPLY", b.math("COSINE", yaw), 0.03), b.math("MULTIPLY", b.math("SINE", yaw), 0.03), 0.0)
        sp = b.node("GeometryNodeSetPosition")
        b.link(pts.outputs["Points"], sp, "Geometry")
        b.link(pos_off, sp, "Position")
        rot = b.node("FunctionNodeEulerToRotation")
        b.link(b.combine_xyz(tilt, 0.0, yaw), rot, "Euler")
        trunk_full = b.instance_and_realize(sp.outputs["Geometry"], None, seg.outputs["Curve"], rotation=rot.outputs["Rotation"])
    else:
        trunk_full = seg.outputs["Curve"]

    t0 = b.node("GeometryNodeSplineParameter").outputs["Factor"]
    trunk_full = b.store_attr(trunk_full, "_g_birth", t0)
    trunk_full = b.store_attr(trunk_full, "_len", h)
    trunk_full = b.store_attr(trunk_full, "_rad", b.math("MULTIPLY", r_max, b.math("POWER", b.math("SUBTRACT", 1.0, b.math("MULTIPLY", t0, 0.90)), taper)))
    trunk_full = b.store_attr(trunk_full, "branch_growth_order", b.math("MULTIPLY", t0, 0.24))
    trunk_full = b.store_attr(trunk_full, "cluster_random_phase", b.random_val(0.0, 1.0, seed=seed + 3))

    # Trimmed & tapered trunk wood curve
    trunk_trim = b.trim_curve(trunk_full, 0.0, growth_in)
    t_trim = b.node("GeometryNodeSplineParameter").outputs["Factor"]
    rad_trim = b.math(
        "MULTIPLY",
        b.math("MULTIPLY", r_max, b.math("POWER", growth_in, 1.35)),
        b.math("POWER", b.math("SUBTRACT", 1.0, b.math("MULTIPLY", t_trim, 0.90)), taper),
    )
    trunk_trim = b.set_curve_radius(trunk_trim, rad_trim)
    return trunk_full, trunk_trim


def _build_repeat_branches(b, preset, growth_in, trunk_full, trunk_trim):
    br = preset["branching"]
    tr = preset["trunk"]
    seed = int(preset["seed"])
    whorl_size = int(br.get("whorl_size", 1))
    crown_taper = float(br.get("crown_taper", 0.25))
    phyll_rad = math.radians(float(br["phyllotaxis_deg"]))

    ri = b.node("GeometryNodeRepeatInput")
    ro = b.node("GeometryNodeRepeatOutput")
    ri.pair_with_output(ro)
    ro.repeat_items.new("GEOMETRY", "WoodCurves")
    ro.repeat_items.new("GEOMETRY", "OrganSourceCurves")
    ri.inputs["Iterations"].default_value = int(br["orders"])

    empty_g = b.node("GeometryNodePoints")
    empty_g.inputs["Count"].default_value = 0

    b.link(trunk_full, ri, "Geometry")
    b.link(trunk_trim, ri, "WoodCurves")
    b.link(empty_g.outputs["Points"], ri, "OrganSourceCurves")

    it = ri.outputs["Iteration"]
    parents = ri.outputs["Geometry"]

    # Per-order parameters driven by Repeat Iteration (0 -> ord 1, 1 -> ord 2, 2 -> ord 3)
    ord_thresh = b.select_3(it, br["order_thresholds"])
    pts_count = b.select_3(it, [int(x) for x in br["points_per_order"]], "INT")
    att_start = b.select_3(it, br["attach_start"])
    att_end = b.select_3(it, br["attach_end"])
    len_ratio = b.select_3(it, br["length_ratio"])
    rad_ratio = b.select_3(it, br["radius_ratio"])
    pitch_deg = b.select_3(it, br["pitch_deg"])
    droop_v = b.select_3(it, br["droop"])
    up_bias = b.select_3(it, br["up_bias"])

    # Capture parent spline factor before trimming attachment range
    sp_p = b.node("GeometryNodeSplineParameter").outputs["Factor"]
    parents = b.store_attr(parents, "_parent_t", sp_p)
    spawn_domain = b.trim_curve(parents, att_start, att_end)
    c2p = b.node("GeometryNodeCurveToPoints", mode="COUNT")
    b.link(spawn_domain, c2p, "Curve")
    b.link(pts_count, c2p, "Count")
    pts = c2p.outputs["Points"]
    p_tan = c2p.outputs["Tangent"]

    # Whorl branching on Iteration 0 when whorl_size > 1 (conifer tiers)
    if whorl_size > 1:
        n_tiers = int(br["points_per_order"][0])
        total_w = n_tiers * whorl_size
        w_pts = b.node("GeometryNodePoints")
        w_pts.inputs["Count"].default_value = total_w
        w_idx = b.node("GeometryNodeInputIndex").outputs["Index"]
        tier = b.math("FLOOR", b.math("DIVIDE", w_idx, float(whorl_size)))
        tier_t = b.map_range(tier, 0.0, max(float(n_tiers - 1), 1.0), br["attach_start"][0], br["attach_end"][0], interp="LINEAR")

        def _sample_trunk(val_sock=None):
            sc = b.node("GeometryNodeSampleCurve", mode="FACTOR")
            b.link(parents, sc, "Curves")
            b.link(tier_t, sc, "Factor")
            if val_sock is not None:
                b.link(val_sock, sc, "Value")
            return sc

        sc_geo = _sample_trunk()
        sc_birth = _sample_trunk(b.named_attr("_g_birth", "FLOAT"))
        sc_rad = _sample_trunk(b.named_attr("_rad", "FLOAT"))
        sc_len = _sample_trunk(b.named_attr("_len", "FLOAT"))
        sc_bgo = _sample_trunk(b.named_attr("branch_growth_order", "FLOAT"))

        w_setpos = b.node("GeometryNodeSetPosition")
        b.link(w_pts.outputs["Points"], w_setpos, "Geometry")
        b.link(sc_geo.outputs["Position"], w_setpos, "Position")
        w_stored = b.store_attr(w_setpos.outputs["Geometry"], "_parent_t", tier_t)
        w_stored = b.store_attr(w_stored, "_g_birth", sc_birth.outputs["Value"])
        w_stored = b.store_attr(w_stored, "_rad", sc_rad.outputs["Value"])
        w_stored = b.store_attr(w_stored, "_len", sc_len.outputs["Value"])
        w_stored = b.store_attr(w_stored, "branch_growth_order", sc_bgo.outputs["Value"])

        is_ord1_whorl = b.compare("EQUAL", it, 0, data_type="INT")
        pts = b.switch("GEOMETRY", is_ord1_whorl, pts, w_stored)
        p_tan = b.switch("VECTOR", is_ord1_whorl, p_tan, sc_geo.outputs["Tangent"])

    idx = b.node("GeometryNodeInputIndex").outputs["Index"]
    p_birth = b.named_attr("_g_birth", "FLOAT")
    p_t = b.named_attr("_parent_t", "FLOAT")
    p_rad = b.named_attr("_rad", "FLOAT")
    p_len = b.named_attr("_len", "FLOAT")
    p_bgo = b.named_attr("branch_growth_order", "FLOAT")

    # Birth threshold: child never sprouts before parent reaches attachment point OR before order threshold
    child_birth = b.math("MAXIMUM", ord_thresh, p_birth)
    local_g = b.math("DIVIDE", b.math("SUBTRACT", growth_in, child_birth), 0.38, clamp=True)
    alive_sel = b.compare("GREATER_THAN", local_g, 0.01)

    # Crown taper reduces upper branches smoothly; random variation keeps silhouettes organic
    rand_len = b.random_val(0.82, 1.18, id_sock=idx, seed=seed + 21)
    taper_profile = b.math("SUBTRACT", 1.0, b.math("MULTIPLY", p_t, crown_taper))
    child_len = b.math("MULTIPLY", p_len, b.math("MULTIPLY", len_ratio, b.math("MULTIPLY", taper_profile, rand_len)))
    child_rad = b.math("MULTIPLY", p_rad, rad_ratio)
    phase_pt = b.random_val(0.0, 1.0, id_sock=idx, seed=seed + 41)

    pts = b.store_attr(pts, "_g_birth", child_birth)
    pts = b.store_attr(pts, "_child_lg", local_g)
    pts = b.store_attr(pts, "_rad", child_rad)
    pts = b.store_attr(pts, "_len", child_len)
    pts = b.store_attr(pts, "_p_bgo", p_bgo)
    pts = b.store_attr(pts, "_droop", droop_v)
    pts = b.store_attr(pts, "cluster_random_phase", phase_pt)

    # Golden-angle phyllotaxis around parent tangent (or symmetric whorl slots on conifer ord 1)
    azimuth_spiral = b.math("ADD", b.math("MULTIPLY", idx, phyll_rad), b.random_val(-0.22, 0.22, id_sock=idx, seed=seed + 51))
    if whorl_size > 1:
        slot = b.math("FLOORED_MODULO", idx, float(whorl_size))
        tier_i = b.math("FLOOR", b.math("DIVIDE", idx, float(whorl_size)))
        azimuth_whorl = b.math(
            "ADD",
            b.math("MULTIPLY", slot, 2.0 * math.pi / whorl_size),
            b.math("ADD", b.math("MULTIPLY", tier_i, phyll_rad), b.random_val(-0.18, 0.18, id_sock=idx, seed=seed + 53)),
        )
        azimuth = b.switch("FLOAT", b.compare("EQUAL", it, 0, data_type="INT"), azimuth_spiral, azimuth_whorl)
    else:
        azimuth = azimuth_spiral

    jitter_rad = math.radians(float(br["pitch_jitter_deg"]))
    pitch_rad = b.math("ADD", b.math("RADIANS", pitch_deg), b.random_val(-jitter_rad, jitter_rad, id_sock=idx, seed=seed + 61))
    rot = b.align_rot(p_tan, axis="Z")
    rot = b.rotate_rot(rot, b.combine_xyz(0.0, 0.0, azimuth), space="LOCAL")
    rot = b.rotate_rot(rot, b.combine_xyz(0.0, pitch_rad, 0.0), space="LOCAL")
    rot = b.align_rot(b.combine_xyz(0.0, 0.0, 1.0), axis="Z", base_rot=rot, factor=up_bias)

    # Unit +Z prototype curve scaled per instance by child_len
    proto_line = b.node("GeometryNodeCurvePrimitiveLine")
    proto_line.inputs["Start"].default_value = (0.0, 0.0, 0.0)
    proto_line.inputs["End"].default_value = (0.0, 0.0, 1.0)
    res_curve = b.node("GeometryNodeResampleCurve")
    res_curve.inputs["Count"].default_value = int(br.get("curve_resolution", 5))
    b.link(proto_line.outputs["Curve"], res_curve, "Curve")

    scale_vec = b.combine_xyz(child_len, child_len, child_len)
    children = b.instance_and_realize(pts, alive_sel, res_curve.outputs["Curve"], rotation=rot, scale=scale_vec)

    # Gravity sag / candle upturn along local spline factor + bgo progression
    sp_c = b.node("GeometryNodeSplineParameter").outputs["Factor"]
    sag_z = b.math("MULTIPLY", b.named_attr("_droop", "FLOAT"), b.math("MULTIPLY", b.named_attr("_len", "FLOAT"), b.math("POWER", sp_c, 2.0)))
    set_p = b.node("GeometryNodeSetPosition")
    b.link(children, set_p, "Geometry")
    b.link(b.combine_xyz(0.0, 0.0, sag_z), set_p, "Offset")
    children = set_p.outputs["Geometry"]

    # Propagate developmental order [0..1] monotonically outward across orders
    bgo_base = b.mix("FLOAT", b.math("DIVIDE", b.math("ADD", it, 1.0), 3.0), 0.25, 0.92)
    bgo_next = b.mix("FLOAT", sp_c, b.named_attr("_p_bgo", "FLOAT"), bgo_base)
    children = b.store_attr(children, "branch_growth_order", bgo_next)
    children = b.store_attr(children, "_g_birth", b.mix("FLOAT", sp_c, b.named_attr("_g_birth", "FLOAT"), 1.0))

    # Trimmed & tapered wood geometry for this order
    lg_c = b.named_attr("_child_lg", "FLOAT")
    c_trim = b.trim_curve(children, 0.0, lg_c)
    sp_t = b.node("GeometryNodeSplineParameter").outputs["Factor"]
    r_c = b.math(
        "MULTIPLY",
        b.math("MULTIPLY", b.named_attr("_rad", "FLOAT"), b.math("POWER", lg_c, 0.72)),
        b.math("SUBTRACT", 1.0, b.math("MULTIPLY", sp_t, 0.85)),
    )
    c_trim = b.set_curve_radius(c_trim, r_c)

    next_wood = b.join(ri.outputs["WoodCurves"], c_trim)
    next_org_src = b.join(ri.outputs["OrganSourceCurves"], children)

    b.link(children, ro, "Geometry")
    b.link(next_wood, ro, "WoodCurves")
    b.link(next_org_src, ro, "OrganSourceCurves")

    wood_mesh = b.curve_to_mesh(ro.outputs["WoodCurves"], radius_res=int(br.get("profile_resolution", 5)), fill_caps=True)
    return wood_mesh, ro.outputs["OrganSourceCurves"]


def _attach_woody_organs(b, preset, mats, growth_in, pheno, trunk_trim, organ_curves):
    organs = preset["organs"]
    seed = int(preset["seed"])

    # Combine seedling trunk tip (active at low Growth < 0.30, sampled on trimmed trunk!) + branch organ curves
    trunk_tip_pts = b.node("GeometryNodeCurveToPoints", mode="COUNT")
    b.link(b.trim_curve(trunk_trim, 0.72, 0.99), trunk_tip_pts, "Curve")
    trunk_tip_pts.inputs["Count"].default_value = 3
    tip_pts = b.store_attr(trunk_tip_pts.outputs["Points"], "_child_lg", b.map_range(growth_in, 0.02, 0.30, 1.0, 0.0))
    tip_pts = b.store_attr(tip_pts, "branch_growth_order", 0.30)
    tip_pts = b.store_attr(tip_pts, "cluster_random_phase", b.random_val(0.0, 1.0, seed=seed + 77))

    # Branch attachment points along all alive spawned branches; points stay pinned by t_branch <= child_lg
    sp_b = b.node("GeometryNodeSplineParameter").outputs["Factor"]
    organ_curves = b.store_attr(organ_curves, "_t_br", sp_b)
    pts_domain = b.trim_curve(organ_curves, 0.25, 0.99)

    def _spawn_organ(organ_key, seed_off, rot_mode):
        ocfg = organs[organ_key]
        proto = build_organ_prototype_mesh(b, organ_key, ocfg["shape"], float(ocfg["size_m"]), mats[organ_key.capitalize()])

        c2p = b.node("GeometryNodeCurveToPoints", mode="COUNT")
        b.link(pts_domain, c2p, "Curve")
        c2p.inputs["Count"].default_value = int(ocfg["points_per_twig"])

        pts = c2p.outputs["Points"]
        if organ_key in ("bud", "leaf"):
            pts = b.join(pts, b.store_attr(tip_pts, "_t_br", 0.0))

        idx = b.node("GeometryNodeInputIndex").outputs["Index"]
        lg_b = b.named_attr("_child_lg", "FLOAT")
        t_br = b.named_attr("_t_br", "FLOAT")
        phase = b.named_attr("cluster_random_phase", "FLOAT")

        # Keep bud/leaf clusters coherent per branch/cluster while adding slight per-point jitter
        if organ_key == "leaf":
            cluster_phase = phase
        else:
            cluster_phase = b.random_val(0.0, 1.0, id_sock=idx, seed=seed + seed_off)
            pts = b.store_attr(pts, "cluster_random_phase", cluster_phase)

        shoot_reach = b.map_range(b.math("SUBTRACT", lg_b, t_br), 0.0, 0.18, 0.0, 1.0)
        mature_ok = b.map_range(growth_in, float(ocfg["min_growth"]), float(ocfg["min_growth"]) + 0.12, 0.0, 1.0)

        if organ_key == "bud":
            season_w = pheno["bud_scale"]
        elif organ_key == "blossom":
            season_w = pheno["blossom_weight"]
        elif organ_key == "fruit":
            season_w = pheno["fruit_weight"]
        else:
            season_w = pheno["leaf_scale"]

        # Asynchronous individual petal/fruit scaling and smooth shedding
        total_s = b.math("MULTIPLY", season_w, b.math("MULTIPLY", shoot_reach, mature_ok))
        if organ_key == "leaf":
            # Also recalculate leaf_scale from cluster_phase directly on points
            pts = b.store_attr(pts, "cluster_random_phase", cluster_phase)
            s_alive = b.compare("GREATER_THAN", total_s, 0.03)
        else:
            s_alive = b.compare("GREATER_THAN", total_s, 0.03)

        # Keep tip points off when mature tree has crown branches
        if organ_key in ("bud", "leaf"):
            alive = b.bool_math("AND", s_alive, b.compare("GREATER_THAN", lg_b, 0.03))
        else:
            alive = s_alive

        # Shift organ_bgo slightly toward 1.0
        bgo_org = b.math("ADD", b.math("MULTIPLY", b.named_attr("branch_growth_order", "FLOAT"), 0.85), 0.15, clamp=True)
        pts = b.store_attr(pts, "branch_growth_order", bgo_org)

        yaw = b.random_val(0.0, 2.0 * math.pi, id_sock=idx, seed=seed + seed_off + 3)
        if rot_mode == "hang":
            rot = b.node("FunctionNodeEulerToRotation")
            b.link(b.combine_xyz(0.0, 0.0, yaw), rot, "Euler")
            rot_sock = rot.outputs["Rotation"]
        elif rot_mode == "up":
            rot = b.node("FunctionNodeEulerToRotation")
            b.link(b.combine_xyz(b.random_val(-0.45, 0.45, id_sock=idx, seed=seed + seed_off + 5), 0.0, yaw), rot, "Euler")
            rot_sock = rot.outputs["Rotation"]
        else:
            rot = b.align_rot(c2p.outputs["Tangent"], axis="Z")
            rot = b.rotate_rot(rot, b.combine_xyz(b.random_val(-0.55, 0.55, id_sock=idx, seed=seed + seed_off + 7), 0.0, yaw), space="LOCAL")
            rot_sock = b.align_rot(b.combine_xyz(0.0, 0.0, 1.0), axis="Z", base_rot=rot, factor=0.35)

        sc_jitter = b.random_val(0.82, 1.18, id_sock=idx, seed=seed + seed_off + 9)
        s_val = b.math("MULTIPLY", total_s, sc_jitter)
        return b.instance_and_realize(pts, alive, proto, rotation=rot_sock, scale=b.combine_xyz(s_val, s_val, s_val))

    buds = _spawn_organ("bud", 101, "tangent")
    blossoms = _spawn_organ("blossom", 201, "up")
    leaves = _spawn_organ("leaf", 301, "tangent")
    fruits = _spawn_organ("fruit", 401, "hang")
    return buds, blossoms, leaves, fruits


def build_woody_rig(preset, mats):
    """Build GeometryNodeTree for deciduous_tree, conifer_tree, or flowering_shrub."""
    pid = preset["preset_id"]
    ng = bpy.data.node_groups.new(f"VegRig_{pid}", "GeometryNodeTree")
    ng.interface.new_socket("Geometry", in_out="OUTPUT", socket_type="NodeSocketGeometry")
    sg = ng.interface.new_socket("Growth", in_out="INPUT", socket_type="NodeSocketFloat")
    sg.default_value = 1.0
    sg.min_value = 0.0
    sg.max_value = 1.0
    ss = ng.interface.new_socket("Season", in_out="INPUT", socket_type="NodeSocketFloat")
    ss.default_value = 3.2
    ss.min_value = 0.0
    ss.max_value = 5.0

    b = NodeBuilder(ng)
    gi = b.node("NodeGroupInput")
    go = b.node("NodeGroupOutput")

    growth = b.math("MAXIMUM", 0.02, b.math("MINIMUM", 1.0, gi.outputs["Growth"]), clamp=True)
    season_in = gi.outputs["Season"]

    trunk_full, trunk_trim = _build_trunk_curves(b, preset, growth)
    wood_mesh, organ_curves = _build_repeat_branches(b, preset, growth, trunk_full, trunk_trim)
    wood_mesh = b.set_smooth(b.set_material(wood_mesh, mats["Bark"]), True)
    wood_mesh = b.store_attr(wood_mesh, "organ_class", ORGAN_CLASSES["wood"])

    # Phenology uses each cluster's stored cluster_random_phase attribute
    pheno = _build_phenology_nodes(b, season_in, b.named_attr("cluster_random_phase", "FLOAT"), preset)
    buds, blossoms, leaves, fruits = _attach_woody_organs(b, preset, mats, growth, pheno, trunk_trim, organ_curves)

    joined = b.join(wood_mesh, buds, blossoms, leaves, fruits)
    max_h = float(preset["trunk"]["height_m"]) * 1.15
    max_r = max_h * 0.65
    final_geom = _store_final_nrm_attributes(b, joined, pheno["s_mod"], max_h, max_r)
    b.link(final_geom, go, "Geometry")
    return ng, sg.identifier, ss.identifier


# ---------------------------------------------------------------------------
# Grass tussock rig builder (meadow_grass)
# ---------------------------------------------------------------------------
def build_grass_rig(preset, mats):
    """Build GeometryNodeTree for meadow_grass with tiller proliferation & culm panicles/seeds."""
    pid = preset["preset_id"]
    gr = preset["grass"]
    seed = int(preset["seed"])

    ng = bpy.data.node_groups.new(f"VegRig_{pid}", "GeometryNodeTree")
    ng.interface.new_socket("Geometry", in_out="OUTPUT", socket_type="NodeSocketGeometry")
    sg = ng.interface.new_socket("Growth", in_out="INPUT", socket_type="NodeSocketFloat")
    sg.default_value = 1.0
    sg.min_value = 0.0
    sg.max_value = 1.0
    ss = ng.interface.new_socket("Season", in_out="INPUT", socket_type="NodeSocketFloat")
    ss.default_value = 3.2
    ss.min_value = 0.0
    ss.max_value = 5.0

    b = NodeBuilder(ng)
    gi = b.node("NodeGroupInput")
    go = b.node("NodeGroupOutput")

    growth = b.math("MAXIMUM", 0.02, b.math("MINIMUM", 1.0, gi.outputs["Growth"]), clamp=True)
    season_in = gi.outputs["Season"]

    max_tillers = int(gr["max_tillers"])
    min_tillers = int(gr["min_tillers"])
    tiller_count = b.math("ROUND", b.mix("FLOAT", growth, float(min_tillers), float(max_tillers)))

    pts = b.node("GeometryNodePoints")
    pts.inputs["Count"].default_value = max_tillers
    idx = b.node("GeometryNodeInputIndex").outputs["Index"]
    tiller_alive = b.compare("LESS_THAN", idx, tiller_count)

    # Golden-angle phyllotactic tussock disk
    ang = b.math("MULTIPLY", idx, GOLDEN_ANGLE_RAD)
    rad_frac = b.math("SQRT", b.math("DIVIDE", b.math("ADD", idx, 0.5), float(max_tillers)))
    disk_r = b.math("MULTIPLY", float(gr["tuft_radius_m"]), b.math("MULTIPLY", rad_frac, b.mix("FLOAT", growth, 0.45, 1.0)))
    tiller_pos = b.combine_xyz(b.math("MULTIPLY", b.math("COSINE", ang), disk_r), b.math("MULTIPLY", b.math("SINE", ang), disk_r), 0.0)
    sp = b.node("GeometryNodeSetPosition")
    b.link(pts.outputs["Points"], sp, "Geometry")
    b.link(tiller_pos, sp, "Position")
    tiller_pts = b.store_attr(sp.outputs["Geometry"], "cluster_random_phase", b.random_val(0.0, 1.0, id_sock=idx, seed=seed + 7))

    pheno = _build_phenology_nodes(b, season_in, b.named_attr("cluster_random_phase", "FLOAT"), preset)
    g_scale = b.mix("FLOAT", growth, 0.32, 1.0)

    # 1. Persistent basal crown / stubble (remains > 0 even at Season 0.5 / 4.95)
    stubble_c = b.node("GeometryNodeCurvePrimitiveBezierSegment")
    sh = float(gr["stubble_height_m"])
    stubble_c.inputs["Resolution"].default_value = 4
    stubble_c.inputs["Start"].default_value = (0.0, 0.0, 0.0)
    stubble_c.inputs["Start Handle"].default_value = (0.0, 0.0, 0.4 * sh)
    stubble_c.inputs["End Handle"].default_value = (0.02, 0.0, 0.8 * sh)
    stubble_c.inputs["End"].default_value = (0.04, 0.0, sh)
    t_st = b.node("GeometryNodeSplineParameter").outputs["Factor"]
    st_r = b.math("MULTIPLY", float(gr["stubble_radius_m"]), b.math("SUBTRACT", 1.0, b.math("MULTIPLY", t_st, 0.7)))
    stubble_m = b.curve_to_mesh(b.set_curve_radius(stubble_c.outputs["Curve"], st_r), radius_res=4, fill_caps=True)
    stubble_m = b.set_material(stubble_m, mats["Bark"])
    stubble_m = b.store_attr(stubble_m, "organ_class", ORGAN_CLASSES["wood"])
    stubble_m = b.store_attr(stubble_m, "branch_growth_order", b.math("MULTIPLY", t_st, 0.22))

    st_rot = b.node("FunctionNodeEulerToRotation")
    b.link(b.combine_xyz(b.random_val(0.05, 0.22, id_sock=idx, seed=seed + 13), 0.0, ang), st_rot, "Euler")
    stubble_inst = b.instance_and_realize(tiller_pts, tiller_alive, stubble_m, rotation=st_rot.outputs["Rotation"], scale=b.combine_xyz(g_scale, g_scale, g_scale))

    # 2. Buds (basal emerging shoots during s in 0.8..2.2, dormant cyclic wrap)
    bud_proto = build_organ_prototype_mesh(b, "bud", preset["organs"]["bud"]["shape"], float(preset["organs"]["bud"]["size_m"]), mats["Bud"])
    bud_s = b.math("MULTIPLY", pheno["bud_scale"], g_scale)
    bud_alive = b.bool_math("AND", tiller_alive, b.compare("GREATER_THAN", pheno["bud_scale"], 0.03))
    bud_pts = b.store_attr(tiller_pts, "branch_growth_order", 0.35)
    bud_inst = b.instance_and_realize(bud_pts, bud_alive, bud_proto, rotation=st_rot.outputs["Rotation"], scale=b.combine_xyz(bud_s, bud_s, bud_s))

    # 3. Arching grass blades (3 per tiller)
    blade_h = float(gr["blade_height_m"])
    blade_arch = float(gr["blade_arch"])
    blade_c = b.node("GeometryNodeCurvePrimitiveBezierSegment")
    blade_c.inputs["Resolution"].default_value = 6
    blade_c.inputs["Start"].default_value = (0.0, 0.0, 0.0)
    blade_c.inputs["Start Handle"].default_value = (0.04 * blade_arch, 0.0, 0.45 * blade_h)
    blade_c.inputs["End Handle"].default_value = (0.45 * blade_arch, 0.0, 0.95 * blade_h)
    blade_c.inputs["End"].default_value = (blade_arch, 0.0, 0.72 * blade_h)
    t_bl = b.node("GeometryNodeSplineParameter").outputs["Factor"]
    # Flat V-blade profile via 3-point curve
    prof = b.node("GeometryNodeCurvePrimitiveCircle", mode="RADIUS")
    prof.inputs["Resolution"].default_value = 3
    prof.inputs["Radius"].default_value = 1.0
    bl_r = b.math("MULTIPLY", 0.5 * float(gr["blade_width_m"]), b.math("SUBTRACT", 1.0, b.math("MULTIPLY", t_bl, 0.92)))
    blade_m = b.curve_to_mesh(b.set_curve_radius(blade_c.outputs["Curve"], bl_r), fill_caps=False, profile=prof.outputs["Curve"])
    blade_m = b.set_material(blade_m, mats["Leaf"])
    blade_m = b.store_attr(blade_m, "organ_class", ORGAN_CLASSES["leaf"])
    blade_m = b.store_attr(blade_m, "branch_growth_order", b.mix("FLOAT", t_bl, 0.22, 0.85))

    # Duplicate tiller points 3x for multiple blades per tiller
    b_pts_list = []
    for k in range(int(gr["blades_per_tiller"])):
        rot_k = b.node("FunctionNodeEulerToRotation")
        yaw_k = b.math("ADD", ang, k * (2.0 * math.pi / int(gr["blades_per_tiller"])) + 0.35)
        b.link(b.combine_xyz(b.random_val(-0.18, 0.18, id_sock=idx, seed=seed + 20 + k), 0.0, yaw_k), rot_k, "Euler")
        sc_k = b.math("MULTIPLY", pheno["leaf_scale"], b.math("MULTIPLY", g_scale, b.random_val(0.82, 1.15, id_sock=idx, seed=seed + 30 + k)))
        alive_k = b.bool_math("AND", tiller_alive, b.compare("GREATER_THAN", pheno["leaf_scale"], 0.03))
        b_pts_list.append(b.instance_and_realize(tiller_pts, alive_k, blade_m, rotation=rot_k.outputs["Rotation"], scale=b.combine_xyz(sc_k, sc_k, sc_k)))
    blades_geom = b.join(*b_pts_list)

    # 4. Flowering culms + panicles (~Season 2.35) & seed culms (~Season 3.6) when Growth >= culm_min_growth
    culm_min = float(gr["culm_min_growth"])
    culm_h = float(gr["culm_height_m"])
    culm_grow = b.map_range(growth, culm_min - 0.05, 1.0, 0.45, 1.0)
    culm_ok = b.compare("GREATER_EQUAL", growth, culm_min)

    culm_c = b.node("GeometryNodeCurvePrimitiveBezierSegment")
    culm_c.inputs["Resolution"].default_value = 6
    culm_c.inputs["Start"].default_value = (0.0, 0.0, 0.0)
    culm_c.inputs["Start Handle"].default_value = (0.01, 0.0, 0.35 * culm_h)
    culm_c.inputs["End Handle"].default_value = (0.04, 0.0, 0.78 * culm_h)
    culm_c.inputs["End"].default_value = (0.08, 0.0, culm_h)
    culm_m = b.curve_to_mesh(b.set_curve_radius(culm_c.outputs["Curve"], float(gr["culm_radius_m"])), radius_res=4, fill_caps=True)
    culm_m = b.set_material(culm_m, mats["Bark"])
    culm_m = b.store_attr(culm_m, "organ_class", ORGAN_CLASSES["wood"])
    culm_m = b.store_attr(culm_m, "branch_growth_order", 0.75)

    panicle_proto = build_organ_prototype_mesh(b, "blossom", preset["organs"]["blossom"]["shape"], float(preset["organs"]["blossom"]["size_m"]), mats["Blossom"])
    pan_tr = b.node("GeometryNodeTransform")
    b.link(panicle_proto, pan_tr, "Geometry")
    pan_tr.inputs["Translation"].default_value = (0.08, 0.0, culm_h)
    culm_blossom = b.join(culm_m, b.store_attr(pan_tr.outputs["Geometry"], "branch_growth_order", 0.95))

    seed_proto = build_organ_prototype_mesh(b, "fruit", preset["organs"]["fruit"]["shape"], float(preset["organs"]["fruit"]["size_m"]), mats["Fruit"])
    seed_tr = b.node("GeometryNodeTransform")
    b.link(seed_proto, seed_tr, "Geometry")
    seed_tr.inputs["Translation"].default_value = (0.08, 0.0, culm_h)
    culm_fruit = b.join(culm_m, b.store_attr(seed_tr.outputs["Geometry"], "branch_growth_order", 0.95))

    is_culm_tiller = b.compare("EQUAL", b.math("FLOORED_MODULO", idx, 3.0), 0.0)
    blossom_sel = b.bool_math("AND", tiller_alive, b.bool_math("AND", culm_ok, b.bool_math("AND", is_culm_tiller, b.compare("GREATER_THAN", pheno["blossom_weight"], 0.03))))
    fruit_sel = b.bool_math("AND", tiller_alive, b.bool_math("AND", culm_ok, b.bool_math("AND", is_culm_tiller, b.compare("GREATER_THAN", pheno["fruit_weight"], 0.03))))

    bs = b.math("MULTIPLY", culm_grow, pheno["blossom_weight"])
    fs = b.math("MULTIPLY", culm_grow, pheno["fruit_weight"])
    blossom_inst = b.instance_and_realize(tiller_pts, blossom_sel, culm_blossom, rotation=st_rot.outputs["Rotation"], scale=b.combine_xyz(bs, bs, bs))
    fruit_inst = b.instance_and_realize(tiller_pts, fruit_sel, culm_fruit, rotation=st_rot.outputs["Rotation"], scale=b.combine_xyz(fs, fs, fs))

    joined = b.join(stubble_inst, bud_inst, blades_geom, blossom_inst, fruit_inst)
    final_geom = _store_final_nrm_attributes(b, joined, pheno["s_mod"], culm_h * 1.1, float(gr["tuft_radius_m"]) + blade_arch)
    b.link(final_geom, go, "Geometry")
    return ng, sg.identifier, ss.identifier


def create_veg_object(preset, location=(0.0, 0.0, 0.0), growth=1.0, season=3.2):
    """Create a Blender object with Geometry Nodes rig + Cycles materials for the given preset."""
    pid = preset["preset_id"]
    mats = build_veg_materials(preset)
    if preset["archetype"] == "woody":
        ng, g_id, s_id = build_woody_rig(preset, mats)
    else:
        ng, g_id, s_id = build_grass_rig(preset, mats)

    me = bpy.data.meshes.new(f"{pid}_base")
    ob = bpy.data.objects.new(pid, me)
    bpy.context.scene.collection.objects.link(ob)
    ob.location = location

    mod = ob.modifiers.new("VegRig", "NODES")
    mod.node_group = ng
    getattr(mod.properties.inputs, g_id).value = float(growth)
    getattr(mod.properties.inputs, s_id).value = float(season)
    return ob, mod, g_id, s_id, mats


# ---------------------------------------------------------------------------
# Evaluation, attribute stream export, and verification suite
# ---------------------------------------------------------------------------
def evaluate_object(ob, mod, g_id, s_id, growth, season):
    """Evaluate object at (growth, season) and extract geometry, organ counts & attribute arrays."""
    getattr(mod.properties.inputs, g_id).value = float(growth)
    getattr(mod.properties.inputs, s_id).value = float(season)
    ob.update_tag()
    dg = bpy.context.evaluated_depsgraph_get()
    dg.update()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    try:
        nv = len(me.vertices)
        npoly = len(me.polygons)
        pos = np.empty(nv * 3, dtype=np.float32)
        if nv:
            me.vertices.foreach_get("co", pos)
        pos = pos.reshape(-1, 3)

        attrs = {}
        for name in REQUIRED_ATTRIBUTES + ("organ_class", "season_eval"):
            attr = me.attributes.get(name)
            if attr is not None and nv:
                arr = np.empty(nv, dtype=np.float32)
                attr.data.foreach_get("value", arr)
                attrs[name] = arr
            elif attr is not None:
                attrs[name] = np.empty(0, dtype=np.float32)

        organ_arr = attrs.get("organ_class", np.empty(0, dtype=np.float32))
        mat_idx = np.empty(npoly, dtype=np.int32)
        if npoly:
            me.polygons.foreach_get("material_index", mat_idx)
        mat_names = [m.name.rsplit("_", 1)[-1] if m else "" for m in me.materials]

        organ_verts = {k: 0 for k in ORGAN_CLASSES}
        organ_polys = {k: 0 for k in ORGAN_CLASSES}
        if nv and len(organ_arr) == nv:
            organ_verts["wood"] = int(np.sum(organ_arr < 0.25))
            organ_verts["leaf"] = int(np.sum((organ_arr >= 0.25) & (organ_arr < 0.50)))
            organ_verts["bud"] = int(np.sum((organ_arr >= 0.50) & (organ_arr < 0.60)))
            organ_verts["blossom"] = int(np.sum((organ_arr >= 0.60) & (organ_arr < 0.75)))
            organ_verts["fruit"] = int(np.sum(organ_arr >= 0.75))
        for idx_m, m_slot in enumerate(mat_names):
            key = m_slot.lower()
            if key == "bark":
                key = "wood"
            if key in organ_polys:
                organ_polys[key] += int(np.sum(mat_idx == idx_m))

        if nv:
            bmin = pos.min(axis=0)
            bmax = pos.max(axis=0)
            height = float(bmax[2] - bmin[2])
            zmax = float(bmax[2])
            diag = float(np.linalg.norm(bmax - bmin))
        else:
            bmin = np.zeros(3, dtype=np.float32)
            bmax = np.zeros(3, dtype=np.float32)
            height = zmax = diag = 0.0

        wood_mask = (organ_arr < 0.25) if (nv and len(organ_arr) == nv) else np.zeros(nv, dtype=bool)
        if np.any(wood_mask):
            wp = pos[wood_mask]
            wmin = wp.min(axis=0)
            wmax = wp.max(axis=0)
            wood_extent = {
                "verts": int(np.sum(wood_mask)),
                "zmax": float(wmax[2]),
                "span_xy": float(math.hypot(float(wmax[0] - wmin[0]), float(wmax[1] - wmin[1]))),
                "diag": float(np.linalg.norm(wmax - wmin)),
            }
        else:
            wood_extent = {"verts": 0, "zmax": 0.0, "span_xy": 0.0, "diag": 0.0}

        # Deterministic vertex + attribute digest for Season 0.0 == 5.0 verification
        h = hashlib.sha256()
        h.update(np.round(pos, 5).tobytes())
        for name in REQUIRED_ATTRIBUTES:
            if name in attrs:
                h.update(np.round(attrs[name], 5).tobytes())

        attr_stats = {}
        for name in REQUIRED_ATTRIBUTES:
            if name not in attrs:
                attr_stats[name] = {"present": False}
            elif len(attrs[name]) == 0:
                attr_stats[name] = {"present": True, "min": 0.0, "max": 0.0, "finite": True}
            else:
                a = attrs[name]
                attr_stats[name] = {
                    "present": True,
                    "min": float(a.min()),
                    "max": float(a.max()),
                    "finite": bool(np.all(np.isfinite(a))),
                }

        # Extract triangulated index & normals if requested for export
        me.calc_loop_triangles()
        nt = len(me.loop_triangles)
        tri_verts = np.empty(nt * 3, dtype=np.uint32)
        if nt:
            lt_loops = np.empty(nt * 3, dtype=np.int32)
            me.loop_triangles.foreach_get("loops", lt_loops)
            lv = np.empty(len(me.loops), dtype=np.int32)
            me.loops.foreach_get("vertex_index", lv)
            tri_verts = lv[lt_loops].astype(np.uint32)

        return {
            "growth": float(growth),
            "season": float(season),
            "verts": nv,
            "polys": npoly,
            "tris": nt,
            "bbox_min": bmin.tolist(),
            "bbox_max": bmax.tolist(),
            "height": height,
            "zmax": zmax,
            "diag": diag,
            "wood": wood_extent,
            "organ_verts": organ_verts,
            "organ_polys": organ_polys,
            "attr_stats": attr_stats,
            "digest": h.hexdigest(),
            "_arrays": {"positions": pos, "tris": tri_verts, "attrs": attrs},
        }
    finally:
        ev.to_mesh_clear()


def export_attribute_streams(ob, mod, g_id, s_id, preset_id, growth, season, out_dir):
    """Export evaluated bpy attribute streams (float32 + NRM1 RGBA8) and JSON metadata."""
    os.makedirs(out_dir, exist_ok=True)
    res = evaluate_object(ob, mod, g_id, s_id, growth, season)
    arrs = res.pop("_arrays")
    attrs = arrs["attrs"]
    nv = res["verts"]

    rgba8 = np.empty((nv, 4), dtype=np.uint8)
    for col_i, attr_name in enumerate(REQUIRED_ATTRIBUTES):
        vals = attrs.get(attr_name, np.zeros(nv, dtype=np.float32))
        rgba8[:, col_i] = np.round(np.clip(vals, 0.0, 1.0) * 255.0).astype(np.uint8)

    stem = f"{preset_id}_g{growth:.2f}_s{season:.2f}".replace(".", "_")
    npz_path = os.path.join(out_dir, f"{stem}_attrs.npz")
    json_path = os.path.join(out_dir, f"{stem}_summary.json")

    np.savez_compressed(
        npz_path,
        positions=arrs["positions"],
        tris=arrs["tris"],
        nrm1_rgba8=rgba8,
        **{k: attrs[k] for k in attrs},
    )
    with open(json_path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump({"preset_id": preset_id, **res, "npz": os.path.basename(npz_path)}, fh, indent=2)
    return npz_path, json_path, res


def reset_clean_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 10
    sc.cycles.use_adaptive_sampling = True
    sc.cycles.adaptive_threshold = 0.05
    sc.cycles.use_denoising = False
    sc.cycles.max_bounces = 3
    sc.cycles.seed = 7
    sc.cycles.use_animated_seed = False
    sc.render.threads_mode = "AUTO"
    sc.view_settings.view_transform = "Standard"
    sc.view_settings.look = "None"
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    sc.render.image_settings.color_depth = "8"
    sc.render.film_transparent = True
    return sc


def run_verify(presets, report_path=None, export_dir=None):
    """Run deterministic Geometry Nodes verification over Growth/Season grids for all presets."""
    reset_clean_scene()
    failures = []
    report = {"blender_version": bpy.app.version_string, "presets": {}, "passed": False}

    for pid, preset in presets.items():
        ob, mod, g_id, s_id, _ = create_veg_object(preset)
        p_rep = {"growth_monotonic": True, "attrs_valid": True, "organ_phases": True, "autumn_decay": True, "cyclic_0_eq_5": True, "samples": {}}

        # 1. Growth x Season grid: monotonic height & wood extent, attributes in [0, 1]
        for s in VERIFY_SEASONS:
            prev_h, prev_wdiag, prev_wverts = -1.0, -1.0, -1
            for g in VERIFY_GROWTHS:
                ev = evaluate_object(ob, mod, g_id, s_id, g, s)
                ev.pop("_arrays")
                p_rep["samples"][f"g{g:.2f}_s{s:.2f}"] = ev

                if ev["verts"] <= 0 or ev["wood"]["verts"] <= 0:
                    failures.append(f"{pid} (g={g}, s={s}): missing wood/vertices ({ev['verts']}, wood={ev['wood']['verts']})")
                for aname, ast in ev["attr_stats"].items():
                    if not ast.get("present") or not ast.get("finite") or ast["min"] < -1e-6 or ast["max"] > 1.0 + 1e-6:
                        p_rep["attrs_valid"] = False
                        failures.append(f"{pid} (g={g}, s={s}): attr {aname} invalid: {ast}")

                if ev["height"] + 1e-4 < prev_h or ev["wood"]["diag"] + 1e-4 < prev_wdiag or ev["wood"]["verts"] < prev_wverts:
                    p_rep["growth_monotonic"] = False
                    failures.append(
                        f"{pid} (s={s}, g={g}): non-monotonic growth "
                        f"(h {ev['height']:.3f} < {prev_h:.3f}, wdiag {ev['wood']['diag']:.3f} < {prev_wdiag:.3f}, wv {ev['wood']['verts']} < {prev_wverts})"
                    )
                prev_h, prev_wdiag, prev_wverts = ev["height"], ev["wood"]["diag"], ev["wood"]["verts"]

        # 2. Seasonal organ phase checks at mature Growth = 1.0
        ev_bare = evaluate_object(ob, mod, g_id, s_id, 1.0, 0.5)
        ev_buds = evaluate_object(ob, mod, g_id, s_id, 1.0, 1.5)
        ev_bloss = evaluate_object(ob, mod, g_id, s_id, 1.0, 2.35)
        ev_fruit = evaluate_object(ob, mod, g_id, s_id, 1.0, 3.6)
        ev_aut45 = evaluate_object(ob, mod, g_id, s_id, 1.0, 4.5)
        for ev in (ev_bare, ev_buds, ev_bloss, ev_fruit, ev_aut45):
            ev.pop("_arrays")

        if ev_buds["organ_verts"]["bud"] <= 0:
            p_rep["organ_phases"] = False
            failures.append(f"{pid}: buds missing at Season=1.5")
        if ev_bloss["organ_verts"]["blossom"] <= 0 or ev_bare["organ_verts"]["blossom"] != 0 or ev_aut45["organ_verts"]["blossom"] != 0:
            p_rep["organ_phases"] = False
            failures.append(
                f"{pid}: blossom phase invalid (bare={ev_bare['organ_verts']['blossom']}, "
                f"s2.35={ev_bloss['organ_verts']['blossom']}, s4.5={ev_aut45['organ_verts']['blossom']})"
            )
        if ev_fruit["organ_verts"]["fruit"] <= 0 or ev_bare["organ_verts"]["fruit"] != 0 or ev_aut45["organ_verts"]["fruit"] != 0:
            p_rep["organ_phases"] = False
            failures.append(
                f"{pid}: fruit phase invalid (bare={ev_bare['organ_verts']['fruit']}, "
                f"s3.6={ev_fruit['organ_verts']['fruit']}, s4.5={ev_aut45['organ_verts']['fruit']})"
            )

        # 3. Monotonic leaf abscission across 4.1 -> 4.95 while bare twigs remain
        prev_leaf = 10**9
        decay_counts = []
        for s_dec in AUTUMN_DECAY_SEASONS:
            ev_d = evaluate_object(ob, mod, g_id, s_id, 1.0, s_dec)
            ev_d.pop("_arrays")
            lv = ev_d["organ_verts"]["leaf"]
            decay_counts.append((s_dec, lv, ev_d["wood"]["verts"]))
            if lv > prev_leaf:
                p_rep["autumn_decay"] = False
                failures.append(f"{pid}: leaf coverage increased in autumn ({s_dec}: {lv} > {prev_leaf})")
            if ev_d["wood"]["verts"] <= 0:
                p_rep["autumn_decay"] = False
                failures.append(f"{pid}: bare twigs missing at autumn s={s_dec}")
            prev_leaf = lv
        ev_end = decay_counts[-1]
        is_conifer = float(preset["organs"]["leaf"].get("evergreen_retention", 0.0)) > 0.0
        if not is_conifer and ev_end[1] != 0:
            p_rep["autumn_decay"] = False
            failures.append(f"{pid}: deciduous leaf verts not 0 at s=4.95 (got {ev_end[1]})")
        if is_conifer and not (0 < ev_end[1] < decay_counts[0][1]):
            p_rep["autumn_decay"] = False
            failures.append(f"{pid}: conifer should retain partial evergreen needles without full defoliation ({decay_counts})")
        p_rep["autumn_decay_trace"] = decay_counts

        # 4. Cyclic continuity: evaluate(Season=0.0) == evaluate(Season=5.0)
        for g_c in (0.55, 1.0):
            e0 = evaluate_object(ob, mod, g_id, s_id, g_c, 0.0)
            e5 = evaluate_object(ob, mod, g_id, s_id, g_c, 5.0)
            a0, a5 = e0.pop("_arrays"), e5.pop("_arrays")
            if e0["digest"] != e5["digest"] or e0["verts"] != e5["verts"]:
                p_rep["cyclic_0_eq_5"] = False
                failures.append(f"{pid} (g={g_c}): Season 0.0 != Season 5.0 (verts {e0['verts']} vs {e5['verts']})")
            elif len(a0["positions"]):
                max_diff = float(np.max(np.abs(a0["positions"] - a5["positions"])))
                if max_diff > 1e-6:
                    p_rep["cyclic_0_eq_5"] = False
                    failures.append(f"{pid} (g={g_c}): Season 0.0 vs 5.0 max pos diff {max_diff}")

        if export_dir:
            export_attribute_streams(ob, mod, g_id, s_id, pid, 1.0, 2.35, export_dir)
            export_attribute_streams(ob, mod, g_id, s_id, pid, 1.0, 3.60, export_dir)

        report["presets"][pid] = p_rep
        bpy.data.objects.remove(ob, do_unlink=True)

    report["failures"] = failures
    report["passed"] = len(failures) == 0
    if report_path:
        os.makedirs(os.path.dirname(os.path.abspath(report_path)), exist_ok=True)
        with open(report_path, "w", encoding="utf-8", newline="\n") as fh:
            json.dump(report, fh, indent=2)
    return report


# ---------------------------------------------------------------------------
# Headless Cycles CPU 4x6 contact sheet renderer + .blend showcase
# ---------------------------------------------------------------------------
def _draw_text(canvas, x, y, text, color=(1.0, 1.0, 1.0, 1.0), scale=2):
    H, W, _ = canvas.shape
    cx = x
    for ch in text.upper():
        rows = _FONT_5X7.get(ch, _FONT_5X7[" "])
        for ry, bits in enumerate(rows):
            py = H - 1 - (y + ry * scale)
            for rx in range(5):
                if bits & (1 << (4 - rx)):
                    px = cx + rx * scale
                    if 0 <= py - scale + 1 and py < H and 0 <= px and px + scale <= W:
                        canvas[py - scale + 1 : py + 1, px : px + scale] = color
        cx += 6 * scale


def _setup_studio_lighting():
    w = bpy.data.worlds.new("StudioWorld")
    if w.node_tree is None:
        w.use_nodes = True
    bg = w.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.58, 0.68, 0.84, 1.0)
    bg.inputs["Strength"].default_value = 0.75
    bpy.context.scene.world = w

    sun = bpy.data.lights.new("KeySun", "SUN")
    sun.energy = 3.6
    sun.angle = math.radians(2.5)
    s_ob = bpy.data.objects.new("KeySun", sun)
    s_ob.rotation_euler = (math.radians(46.0), math.radians(12.0), math.radians(38.0))
    bpy.context.scene.collection.objects.link(s_ob)


def _setup_ortho_camera(height_m, span_m, aspect_w_over_h=240.0 / 280.0):
    cam = bpy.data.cameras.new("PreviewCam")
    cam.type = "ORTHO"
    cam.ortho_scale = max(height_m * 1.28, span_m * 1.20 / max(aspect_w_over_h, 0.5))
    cam.clip_start = 0.05
    cam.clip_end = 100.0
    ob = bpy.data.objects.new("PreviewCam", cam)
    bpy.context.scene.collection.objects.link(ob)
    ob.location = (0.0, -14.0, height_m * 0.50)
    ob.rotation_euler = (math.radians(90.0), 0.0, 0.0)
    bpy.context.scene.camera = ob
    return ob


def render_contact_sheets(presets, out_dir, cell_size=(240, 280)):
    """Render 4x6 Growth x Season Cycles contact sheets with built-in crisp bitmap labels."""
    os.makedirs(out_dir, exist_ok=True)
    tmp_cell = os.path.abspath(os.path.join(out_dir, "_cell_tmp.png"))
    cw, ch = cell_size
    pad_l, pad_t, gap = 140, 56, 6
    cols, rows = len(VERIFY_SEASONS), len(VERIFY_GROWTHS)
    W = pad_l + cols * cw + (cols - 1) * gap + 12
    H = pad_t + rows * ch + (rows - 1) * gap + 12

    season_labels = [
        "0.5 BARE",
        "1.5 BUDS",
        "2.35 BLOSSOM",
        "3.6 FRUIT",
        "4.45 AUTUMN",
        "4.95 DROP",
    ]
    outputs = []
    for pid, preset in presets.items():
        sc = reset_clean_scene()
        sc.render.resolution_x = cw
        sc.render.resolution_y = ch
        sc.render.resolution_percentage = 100
        sc.render.film_transparent = False
        _setup_studio_lighting()

        ob, mod, g_id, s_id, _ = create_veg_object(preset, growth=1.0, season=2.35)
        ev_max = evaluate_object(ob, mod, g_id, s_id, 1.0, 2.35)
        ev_max.pop("_arrays")
        ev_fr = evaluate_object(ob, mod, g_id, s_id, 1.0, 3.6)
        ev_fr.pop("_arrays")
        max_z = max(ev_max["zmax"], ev_fr["zmax"], 0.4)
        span = max(
            ev_max["bbox_max"][0] - ev_max["bbox_min"][0],
            ev_max["bbox_max"][1] - ev_max["bbox_min"][1],
            ev_fr["bbox_max"][0] - ev_fr["bbox_min"][0],
            0.5,
        )
        _setup_ortho_camera(max_z, span, cw / float(ch))

        sheet = np.zeros((H, W, 4), dtype=np.float32)
        sheet[:, :, :] = (0.09, 0.10, 0.12, 1.0)

        _draw_text(sheet, 14, 14, f"RG-199: {pid}  (GROWTH 0..1 X SEASON 0..5)", color=(0.95, 0.96, 0.98, 1.0), scale=2)
        for ci, slabel in enumerate(season_labels):
            cx = pad_l + ci * (cw + gap)
            _draw_text(sheet, cx + 8, 36, slabel, color=(0.82, 0.90, 1.0, 1.0), scale=2)

        for ri, g in enumerate(VERIFY_GROWTHS):
            cy = pad_t + ri * (ch + gap)
            _draw_text(sheet, 12, cy + ch // 2 - 14, f"G={g:.2f}", color=(0.95, 0.85, 0.45, 1.0), scale=2)
            for ci, s in enumerate(VERIFY_SEASONS):
                getattr(mod.properties.inputs, g_id).value = float(g)
                getattr(mod.properties.inputs, s_id).value = float(s)
                ob.update_tag()
                sc.render.filepath = tmp_cell
                bpy.ops.render.render(write_still=True)

                img = bpy.data.images.load(tmp_cell, check_existing=False)
                px = np.empty(cw * ch * 4, dtype=np.float32)
                img.pixels.foreach_get(px)
                bpy.data.images.remove(img)
                tile = px.reshape(ch, cw, 4)

                cx = pad_l + ci * (cw + gap)
                y_bot = H - cy - ch
                sheet[y_bot : y_bot + ch, cx : cx + cw] = tile

        out_path = os.path.abspath(os.path.join(out_dir, f"{pid}_matrix.png"))
        out_img = bpy.data.images.new(f"sheet_{pid}", width=W, height=H, alpha=True)
        out_img.pixels.foreach_set(sheet.ravel())
        out_img.filepath_raw = out_path
        out_img.file_format = "PNG"
        out_img.save()
        bpy.data.images.remove(out_img)
        outputs.append(out_path)
        print(f"[render] saved {out_path}", flush=True)

    if os.path.isfile(tmp_cell):
        os.remove(tmp_cell)
    return outputs


def save_showcase_blend(presets, out_path, growth=1.0, season=2.35):
    """Build an interactive .blend containing all 4 Geometry Nodes + Cycles shader rigs."""
    sc = reset_clean_scene()
    _setup_studio_lighting()
    offsets = {"deciduous_tree": -5.5, "conifer_tree": -1.2, "flowering_shrub": 2.8, "meadow_grass": 5.5}
    for pid, preset in presets.items():
        create_veg_object(preset, location=(offsets.get(pid, 0.0), 0.0, 0.0), growth=growth, season=season)

    # Subtle ground plane
    bpy.ops.mesh.primitive_plane_add(size=22.0, location=(0.0, 0.0, 0.0))
    g_ob = bpy.context.active_object
    g_ob.name = "Ground"
    g_mat = _ensure_material("GroundMat")
    bsdf = next(n for n in g_mat.node_tree.nodes if n.bl_idname == "ShaderNodeBsdfPrincipled")
    bsdf.inputs["Base Color"].default_value = (0.14, 0.16, 0.11, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.92
    g_ob.data.materials.append(g_mat)

    cam = bpy.data.cameras.new("ShowcaseCam")
    cam_ob = bpy.data.objects.new("ShowcaseCam", cam)
    sc.collection.objects.link(cam_ob)
    cam_ob.location = (0.0, -14.5, 3.2)
    cam_ob.rotation_euler = (math.radians(82.0), 0.0, 0.0)
    sc.camera = cam_ob

    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_path))
    print(f"[blend] saved {out_path}", flush=True)
    return out_path


# ---------------------------------------------------------------------------
# CLI entry point
# ---------------------------------------------------------------------------
def parse_args(argv=None):
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else sys.argv[1:]
    ap = argparse.ArgumentParser(description="Procedural seasonal vegetation rig builder (RG-199)")
    ap.add_argument("--preset", choices=list(PRESET_IDS) + ["all"], default="all")
    ap.add_argument("--growth", type=float, default=1.0)
    ap.add_argument("--season", type=float, default=2.35)
    ap.add_argument("--preset-dir", default=DEFAULT_PRESET_DIR)
    ap.add_argument("--verify", action="store_true", help="Run full verification across Growth/Season matrix")
    ap.add_argument("--verify-report", default=os.path.join(REPO_ROOT, "artifacts", "rg199", "verify_report.json"))
    ap.add_argument("--export-attrs", default="", help="Directory for evaluated attribute streams (.npz + .json)")
    ap.add_argument("--save-blend", default="", help="Save editable interactive .blend (git-ignored path only)")
    ap.add_argument("--render-matrix", default="", help="Render 4x6 Cycles contact sheets to directory")
    return ap.parse_args(argv)


def main(argv=None):
    args = parse_args(argv)
    all_presets = load_all_presets(args.preset_dir)
    selected = all_presets if args.preset == "all" else {args.preset: all_presets[args.preset]}

    if bpy is None:
        print("procedural_veg_rig: bpy unavailable; validated %d preset(s) cleanly." % len(selected))
        return 0

    t0 = time.time()
    if args.verify:
        exp_dir = args.export_attrs or os.path.join(REPO_ROOT, "artifacts", "rg199", "attrs")
        rep = run_verify(selected, report_path=args.verify_report, export_dir=exp_dir)
        print(f"[verify] passed={rep['passed']} failures={len(rep['failures'])} in {time.time() - t0:.2f}s")
        for f in rep["failures"]:
            print("  FAIL:", f)
        if not rep["passed"]:
            return 1

    if args.export_attrs and not args.verify:
        reset_clean_scene()
        for pid, preset in selected.items():
            ob, mod, g_id, s_id, _ = create_veg_object(preset)
            npz_p, json_p, res = export_attribute_streams(ob, mod, g_id, s_id, pid, args.growth, args.season, args.export_attrs)
            print(f"[export] {pid} verts={res['verts']} -> {npz_p} ({json_p})")

    if args.save_blend:
        save_showcase_blend(all_presets if args.preset == "all" else selected, args.save_blend, growth=args.growth, season=args.season)

    if args.render_matrix:
        render_contact_sheets(selected, args.render_matrix)

    if not any((args.verify, args.export_attrs, args.save_blend, args.render_matrix)):
        reset_clean_scene()
        for pid, preset in selected.items():
            ob, mod, g_id, s_id, _ = create_veg_object(preset, growth=args.growth, season=args.season)
            ev = evaluate_object(ob, mod, g_id, s_id, args.growth, args.season)
            print(f"[eval] {pid} g={args.growth:.2f} s={args.season:.2f} verts={ev['verts']} h={ev['height']:.2f}m organs={ev['organ_verts']}")

    return 0


if __name__ == "__main__":
    sys.exit(main())
