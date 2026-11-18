#!/usr/bin/env python
"""Blender 5.2 Cycles CPU baker for seasonal vegetation (RG-200).

Invoked headless by tools/assets/build_seasonal_vegetation.py:
  blender.exe --background --factory-startup --python bake_seasonal_veg.py -- <config.json>

Reuses shared orthographic camera, atlas UV rect, quad, decimation and NRM1 packing
helpers from bake_vegetation.py and Geometry Nodes rig evaluation from procedural_veg_rig.py.
"""
import json
import math
import os
import sys

import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
TOOLS_ASSETS = os.path.abspath(os.path.join(HERE, ".."))
sys.path.insert(0, HERE)
sys.path.insert(0, TOOLS_ASSETS)

import bake_vegetation as bv  # noqa: E402
import nrmesh  # noqa: E402
import procedural_veg_rig as rig  # noqa: E402


def log(*a):
    print("[bake_seasonal]", *a, flush=True)


def from_bl(p):
    """Blender (x, y, z up) -> glTF (x, z up, -y)."""
    p = np.asarray(p, dtype=np.float32)
    return np.stack([p[:, 0], p[:, 2], -p[:, 1]], axis=1)


def set_color_management(linear_raw=False):
    sc = bpy.context.scene
    sc.display_settings.display_device = "sRGB"
    sc.view_settings.view_transform = "Raw" if linear_raw else "Standard"
    sc.view_settings.look = "None"
    sc.view_settings.exposure = 0.0
    sc.view_settings.gamma = 1.0


def _ensure_mat(name):
    mat = bpy.data.materials.new(name)
    if mat.node_tree is None:
        mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    return mat, nt


def make_cell_material_shaded(name, base_rgb, roughness=0.55, noise_scale=18.0, noise_amp=0.18, ao_dist=0.22):
    """Cycles-shaded 3D organic material (Principled BSDF + AO + subtle noise) for buds, blossoms, fruits, cones."""
    mat, nt = _ensure_mat(name)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = float(roughness)

    tex_coord = nt.nodes.new("ShaderNodeTexCoord")
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = float(noise_scale)
    noise.inputs["Detail"].default_value = 4.0
    nt.links.new(tex_coord.outputs["Object"], noise.inputs["Vector"])

    # Map noise [0,1] -> [1 - noise_amp, 1 + noise_amp * 0.5]
    mr_n = nt.nodes.new("ShaderNodeMapRange")
    mr_n.clamp = True
    mr_n.inputs[3].default_value = max(0.2, 1.0 - float(noise_amp))
    mr_n.inputs[4].default_value = min(1.3, 1.0 + float(noise_amp) * 0.5)
    nt.links.new(noise.outputs["Fac"], mr_n.inputs[0])

    ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
    ao.samples = 6
    ao.only_local = True
    ao.inputs["Distance"].default_value = float(ao_dist)
    mr_ao = nt.nodes.new("ShaderNodeMapRange")
    mr_ao.clamp = True
    mr_ao.inputs[3].default_value = 0.42
    mr_ao.inputs[4].default_value = 1.0
    nt.links.new(ao.outputs["AO"], mr_ao.inputs[0])

    mul_mod = nt.nodes.new("ShaderNodeMath")
    mul_mod.operation = "MULTIPLY"
    nt.links.new(mr_n.outputs[0], mul_mod.inputs[0])
    nt.links.new(mr_ao.outputs[0], mul_mod.inputs[1])

    col_mul = nt.nodes.new("ShaderNodeVectorMath")
    col_mul.operation = "MULTIPLY"
    col_mul.inputs[0].default_value = tuple(float(c) for c in base_rgb)
    nt.links.new(mul_mod.outputs[0], col_mul.inputs[1])
    nt.links.new(col_mul.outputs[0], bsdf.inputs["Base Color"])
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return mat


def _setup_cell_lights():
    """Add deterministic directional key + fill lights for shaded 3D organs in albedo pass."""
    key_data = bpy.data.lights.new("cell_key", type="SUN")
    key_data.energy = 3.2
    key_data.angle = math.radians(18.0)
    key_ob = bpy.data.objects.new("cell_key", key_data)
    key_ob.rotation_euler = (math.radians(48.0), math.radians(-22.0), math.radians(32.0))
    bpy.context.scene.collection.objects.link(key_ob)

    fill_data = bpy.data.lights.new("cell_fill", type="SUN")
    fill_data.energy = 1.15
    fill_data.angle = math.radians(45.0)
    fill_ob = bpy.data.objects.new("cell_fill", fill_data)
    fill_ob.rotation_euler = (math.radians(-35.0), math.radians(30.0), math.radians(-140.0))
    bpy.context.scene.collection.objects.link(fill_ob)


def make_cell_material_albedo(name, tex_path, tint=(1.0, 1.0, 1.0), use_alpha=True):
    mat, nt = _ensure_mat(name)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    sh = nt.nodes.new("ShaderNodeEmission")
    if tex_path:
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = bv.load_image(tex_path, nc=False)
        tex.interpolation = "Linear"
        mul = nt.nodes.new("ShaderNodeVectorMath")
        mul.operation = "MULTIPLY"
        nt.links.new(tex.outputs["Color"], mul.inputs[0])
        mul.inputs[1].default_value = tuple(tint)
        nt.links.new(mul.outputs[0], sh.inputs["Color"])
        if use_alpha:
            tr = nt.nodes.new("ShaderNodeBsdfTransparent")
            mix = nt.nodes.new("ShaderNodeMixShader")
            nt.links.new(tex.outputs["Alpha"], mix.inputs[0])
            nt.links.new(tr.outputs[0], mix.inputs[1])
            nt.links.new(sh.outputs[0], mix.inputs[2])
            nt.links.new(mix.outputs[0], out.inputs["Surface"])
            return mat
    else:
        sh.inputs["Color"].default_value = (*tint, 1.0)
    nt.links.new(sh.outputs[0], out.inputs["Surface"])
    return mat


def make_cell_material_normal(name, normal_path, alpha_path, cam_u, cam_v, cam_n):
    """Output camera-space OpenGL (+Y up) normal in [0, 1] linear space."""
    mat, nt = _ensure_mat(name)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    sh = nt.nodes.new("ShaderNodeEmission")

    geom = nt.nodes.new("ShaderNodeNewGeometry")
    n_world = geom.outputs["Normal"]

    def _dot_axis(vec, axis_vec):
        d = nt.nodes.new("ShaderNodeVectorMath")
        d.operation = "DOT_PRODUCT"
        nt.links.new(vec, d.inputs[0])
        d.inputs[1].default_value = tuple(float(x) for x in axis_vec)
        return d.outputs["Value"]

    nx = _dot_axis(n_world, cam_u)
    ny = _dot_axis(n_world, cam_v)
    nz = _dot_axis(n_world, cam_n)
    comb_g = nt.nodes.new("ShaderNodeCombineXYZ")
    nt.links.new(nx, comb_g.inputs["X"])
    nt.links.new(ny, comb_g.inputs["Y"])
    nt.links.new(nz, comb_g.inputs["Z"])

    n_final = comb_g.outputs["Vector"]
    if normal_path:
        ntex = nt.nodes.new("ShaderNodeTexImage")
        ntex.image = bv.load_image(normal_path, nc=True)
        ntex.interpolation = "Linear"
        # Convert [0,1] normal map to [-1,1] perturbation (xy * 0.65)
        sub = nt.nodes.new("ShaderNodeVectorMath")
        sub.operation = "SUBTRACT"
        nt.links.new(ntex.outputs["Color"], sub.inputs[0])
        sub.inputs[1].default_value = (0.5, 0.5, 0.5)
        mul = nt.nodes.new("ShaderNodeVectorMath")
        mul.operation = "MULTIPLY"
        nt.links.new(sub.outputs[0], mul.inputs[0])
        mul.inputs[1].default_value = (1.1, 1.1, 0.5)
        add = nt.nodes.new("ShaderNodeVectorMath")
        add.operation = "ADD"
        nt.links.new(n_final, add.inputs[0])
        nt.links.new(mul.outputs[0], add.inputs[1])
        norm = nt.nodes.new("ShaderNodeVectorMath")
        norm.operation = "NORMALIZE"
        nt.links.new(add.outputs[0], norm.inputs[0])
        n_final = norm.outputs["Vector"]

    # Map [-1,1] -> [0,1]
    mad = nt.nodes.new("ShaderNodeVectorMath")
    mad.operation = "MULTIPLY_ADD"
    nt.links.new(n_final, mad.inputs[0])
    mad.inputs[1].default_value = (0.5, 0.5, 0.5)
    mad.inputs[2].default_value = (0.5, 0.5, 0.5)
    nt.links.new(mad.outputs[0], sh.inputs["Color"])

    if alpha_path:
        atex = nt.nodes.new("ShaderNodeTexImage")
        atex.image = bv.load_image(alpha_path, nc=False)
        atex.interpolation = "Linear"
        tr = nt.nodes.new("ShaderNodeBsdfTransparent")
        mix = nt.nodes.new("ShaderNodeMixShader")
        nt.links.new(atex.outputs["Alpha"], mix.inputs[0])
        nt.links.new(tr.outputs[0], mix.inputs[1])
        nt.links.new(sh.outputs[0], mix.inputs[2])
        nt.links.new(mix.outputs[0], out.inputs["Surface"])
    else:
        nt.links.new(sh.outputs[0], out.inputs["Surface"])
    return mat


def make_cell_material_pheno(name, organ_id, phase_val, scatter_path, alpha_path, ao_dist=0.18):
    """Output linear RGBA pheno: R=organ_id, G=phase, B=AO*scattering, A=coverage."""
    mat, nt = _ensure_mat(name)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    sh = nt.nodes.new("ShaderNodeEmission")

    ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
    ao.samples = 4
    ao.only_local = True
    ao.inputs["Distance"].default_value = ao_dist
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.clamp = True
    mr.inputs[3].default_value = 0.45
    mr.inputs[4].default_value = 1.0
    nt.links.new(ao.outputs["AO"], mr.inputs[0])
    b_sock = mr.outputs[0]

    if scatter_path:
        stex = nt.nodes.new("ShaderNodeTexImage")
        stex.image = bv.load_image(scatter_path, nc=True)
        stex.interpolation = "Linear"
        # Blend AO (0.65) + scattering (0.35) into B channel
        m_ao = nt.nodes.new("ShaderNodeMath")
        m_ao.operation = "MULTIPLY"
        nt.links.new(b_sock, m_ao.inputs[0])
        m_ao.inputs[1].default_value = 0.65
        m_sc = nt.nodes.new("ShaderNodeMath")
        m_sc.operation = "MULTIPLY"
        nt.links.new(stex.outputs["Color"], m_sc.inputs[0])
        m_sc.inputs[1].default_value = 0.35
        add_b = nt.nodes.new("ShaderNodeMath")
        add_b.operation = "ADD"
        nt.links.new(m_ao.outputs[0], add_b.inputs[0])
        nt.links.new(m_sc.outputs[0], add_b.inputs[1])
        b_sock = add_b.outputs[0]

    comb = nt.nodes.new("ShaderNodeCombineColor")
    comb.inputs["Red"].default_value = float(organ_id)
    comb.inputs["Green"].default_value = float(phase_val)
    nt.links.new(b_sock, comb.inputs["Blue"])
    nt.links.new(comb.outputs["Color"], sh.inputs["Color"])

    if alpha_path:
        atex = nt.nodes.new("ShaderNodeTexImage")
        atex.image = bv.load_image(alpha_path, nc=False)
        atex.interpolation = "Linear"
        tr = nt.nodes.new("ShaderNodeBsdfTransparent")
        mix = nt.nodes.new("ShaderNodeMixShader")
        nt.links.new(atex.outputs["Alpha"], mix.inputs[0])
        nt.links.new(tr.outputs[0], mix.inputs[1])
        nt.links.new(sh.outputs[0], mix.inputs[2])
        nt.links.new(mix.outputs[0], out.inputs["Surface"])
    else:
        nt.links.new(sh.outputs[0], out.inputs["Surface"])
    return mat


def _quad_mesh_part(center, u, v, size_u, size_v):
    hu, hv = size_u * 0.5, size_v * 0.5
    c = np.asarray(center, dtype=np.float32)
    pts = np.stack([c - u * hu - v * hv, c + u * hu - v * hv, c + u * hu + v * hv, c - u * hu + v * hv]).astype(np.float32)
    uv = np.array([[0.0, 0.0], [1.0, 0.0], [1.0, 1.0], [0.0, 1.0]], dtype=np.float32)
    idx = np.array([[0, 1, 2], [0, 2, 3]], dtype=np.uint32)
    return pts, uv, idx


def _create_ovoid_object(name, center_bl, rx, ry, rz, mat, segs=16, rings=10, rot_euler=(0.0, 0.0, 0.0)):
    """Create a deterministic smooth 3D ovoid/berry/bud/cone mesh in Blender space."""
    verts = []
    faces = []
    verts.append((0.0, 0.0, -rz))
    for r in range(1, rings):
        phi = math.pi * r / rings - math.pi * 0.5
        cp, sp = math.cos(phi), math.sin(phi)
        for s in range(segs):
            th = 2.0 * math.pi * s / segs
            verts.append((rx * cp * math.cos(th), ry * cp * math.sin(th), rz * sp))
    verts.append((0.0, 0.0, rz))
    for s in range(segs):
        s2 = (s + 1) % segs
        faces.append((0, 1 + s2, 1 + s))
    for r in range(rings - 2):
        r0 = 1 + r * segs
        r1 = r0 + segs
        for s in range(segs):
            s2 = (s + 1) % segs
            faces.append((r0 + s, r0 + s2, r1 + s2, r1 + s))
    top = len(verts) - 1
    base = 1 + (rings - 2) * segs
    for s in range(segs):
        s2 = (s + 1) % segs
        faces.append((base + s, base + s2, top))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    me.update()
    ob = bpy.data.objects.new(name, me)
    ob.location = center_bl
    ob.rotation_euler = rot_euler
    bpy.context.scene.collection.objects.link(ob)
    if mat is not None:
        me.materials.append(mat)
    return ob


def _add_flower_5petal(prefix, center_bl, radius, petal_mat, center_mat, rot_z=0.0):
    """Create a 3D 5-petal blossom cluster with cupped petals and central stamen."""
    cx, cy, cz = center_bl
    for p in range(5):
        ang = rot_z + 2.0 * math.pi * p / 5.0
        px = cx + math.cos(ang) * radius * 0.55
        pz = cz + math.sin(ang) * radius * 0.55
        _create_ovoid_object(
            f"{prefix}_p{p}",
            (px, cy - 0.01, pz),
            radius * 0.42,
            radius * 0.16,
            radius * 0.50,
            petal_mat,
            segs=12,
            rings=8,
            rot_euler=(0.25, -(ang - math.pi * 0.5), 0.0),
        )
    _create_ovoid_object(
        f"{prefix}_ctr",
        (cx, cy - 0.025, cz),
        radius * 0.24,
        radius * 0.18,
        radius * 0.24,
        center_mat,
        segs=12,
        rings=8,
    )


def _add_oak_catkin(prefix, attach_bl, rng, catkin_mat, stem_mat):
    """Create a pendulous hanging oak catkin tassel."""
    ax, ay, az = attach_bl
    length = float(rng.uniform(0.24, 0.34))
    _create_twig_stem(f"{prefix}_stem", (ax, ay, az), (ax, ay, az - length), 0.005, 0.003, stem_mat)
    n_beads = 7
    for k in range(1, n_beads + 1):
        t = k / float(n_beads)
        bx = ax + float(rng.uniform(-0.012, 0.012))
        bz = az - t * length
        _create_ovoid_object(f"{prefix}_fl{k}", (bx, ay - 0.005, bz), 0.022, 0.022, 0.028, catkin_mat, segs=10, rings=6)


def _add_acorn(prefix, attach_bl, cap_mat, nut_mat, stem_mat):
    """Create a 3D acorn with rough dark-brown cupule cap and smooth tan nut."""
    ax, ay, az = attach_bl
    _create_twig_stem(f"{prefix}_ped", (ax, ay, az + 0.07), (ax, ay, az + 0.02), 0.006, 0.006, stem_mat)
    _create_ovoid_object(f"{prefix}_cap", (ax, ay, az + 0.015), 0.056, 0.056, 0.036, cap_mat, segs=14, rings=8)
    _create_ovoid_object(f"{prefix}_nut", (ax, ay, az - 0.035), 0.048, 0.048, 0.068, nut_mat, segs=14, rings=10)


def _add_pine_cone(prefix, center_bl, scale, cone_mat, scale_mat):
    """Create a 3D woody pine cone with layered scale rings."""
    cx, cy, cz = center_bl
    _create_ovoid_object(f"{prefix}_core", (cx, cy, cz), 0.065 * scale, 0.065 * scale, 0.115 * scale, cone_mat, segs=14, rings=10)
    for ring_i, rz_off in enumerate((-0.06, -0.02, 0.02, 0.06)):
        r_ring = (0.068 - abs(rz_off) * 0.35) * scale
        n_sc = 6
        for s in range(n_sc):
            ang = 2.0 * math.pi * (s + 0.5 * ring_i) / n_sc
            sx = cx + math.cos(ang) * r_ring * 0.65
            sy = cy + math.sin(ang) * r_ring * 0.65
            _create_ovoid_object(
                f"{prefix}_sc{ring_i}_{s}",
                (sx, sy, cz + rz_off * scale),
                0.028 * scale,
                0.022 * scale,
                0.026 * scale,
                scale_mat,
                segs=8,
                rings=6,
            )


def _create_twig_stem(name, p0_bl, p1_bl, r0, r1, mat):
    """Create a tapered 4-sided twig cylinder between p0 and p1 in Blender space."""
    p0 = np.asarray(p0_bl, dtype=np.float32)
    p1 = np.asarray(p1_bl, dtype=np.float32)
    axis = p1 - p0
    L = float(np.linalg.norm(axis))
    if L < 1e-6:
        axis = np.array([0.0, 0.0, 1.0], dtype=np.float32)
    else:
        axis /= L
    ref = np.array([1.0, 0.0, 0.0], dtype=np.float32) if abs(axis[0]) < 0.8 else np.array([0.0, 1.0, 0.0], dtype=np.float32)
    u = np.cross(axis, ref)
    u /= np.linalg.norm(u)
    v = np.cross(axis, u)
    segs = 6
    verts = []
    for k, (pt, rad) in enumerate(((p0, r0), (p1, r1))):
        for s in range(segs):
            th = 2.0 * math.pi * s / segs
            verts.append((pt + (u * math.cos(th) + v * math.sin(th)) * rad).tolist())
    faces = []
    for s in range(segs):
        s2 = (s + 1) % segs
        faces.append((s, s2, segs + s2, segs + s))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.update()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    if mat is not None:
        me.materials.append(mat)
    return ob


def _build_cell_scene(cell_idx, cfg, pass_kind, cam_u, cam_v, cam_n):
    """Populate scene for one of the 16 atlas cells (row 0-1: twig+leaf, row 2: bud/blossom, row 3: fruit/cone)."""
    bv.clear_objects()
    bv.reset_scene()
    bv.setup_world(0.0)
    set_color_management(linear_raw=(pass_kind != "albedo"))
    if pass_kind == "albedo":
        _setup_cell_lights()

    rng = np.random.default_rng(int(cfg["seed"]) * 100 + cell_idx)
    tint = cfg["tint"]
    prep = cfg["prepared"]
    kind = cfg["kind"]
    sp = cfg["species"]

    def mat_for(organ_name, organ_id, tex_key, tint_rgb, phase_val):
        tex_info = prep.get(tex_key) or {}
        if pass_kind == "albedo":
            return make_cell_material_albedo(
                f"m_{organ_name}_{cell_idx}",
                tex_info.get("albedo"),
                tint=tint_rgb,
                use_alpha=bool(tex_info.get("albedo")),
            )
        if pass_kind == "normal":
            return make_cell_material_normal(
                f"m_{organ_name}_{cell_idx}",
                tex_info.get("normal"),
                tex_info.get("albedo"),
                cam_u, cam_v, cam_n,
            )
        return make_cell_material_pheno(
            f"m_{organ_name}_{cell_idx}",
            organ_id=organ_id,
            phase_val=phase_val,
            scatter_path=tex_info.get("scattering"),
            alpha_path=tex_info.get("albedo"),
        )

    def shaded_mat_for(organ_name, organ_id, base_rgb, phase_val, roughness=0.55, noise_scale=18.0, noise_amp=0.18):
        if pass_kind == "albedo":
            return make_cell_material_shaded(
                f"ms_{organ_name}_{cell_idx}",
                base_rgb,
                roughness=roughness,
                noise_scale=noise_scale,
                noise_amp=noise_amp,
            )
        if pass_kind == "normal":
            return make_cell_material_normal(f"ms_{organ_name}_{cell_idx}", None, None, cam_u, cam_v, cam_n)
        return make_cell_material_pheno(
            f"ms_{organ_name}_{cell_idx}",
            organ_id=organ_id,
            phase_val=phase_val,
            scatter_path=None,
            alpha_path=None,
        )

    bark_tint = (0.36, 0.28, 0.22)
    bark_mat = mat_for("bark", 0.12, "bark", bark_tint, 0.1)
    culm_mat = shaded_mat_for("culm", 0.37, (0.28, 0.48, 0.16), 0.15, roughness=0.65, noise_amp=0.15)

    if cell_idx < 8:
        # Row 0-1: twig + leaf / needle / grass cluster
        if kind != "grass":
            _create_twig_stem("twig_main", (0.0, 0.0, -0.42), (0.0, 0.0, 0.38), 0.032, 0.014, bark_mat)
            _create_twig_stem("twig_l", (0.0, 0.0, -0.10), (-0.26, 0.0, 0.22), 0.018, 0.008, bark_mat)
            _create_twig_stem("twig_r", (0.0, 0.0, 0.02), (0.26, 0.0, 0.30), 0.016, 0.008, bark_mat)
        tex_key = "leaf_spring" if (cell_idx % 2 == 0 or "leaf_summer" not in prep) else "leaf_summer"
        n_cards = 5 if kind != "grass" else 7
        for i in range(n_cards):
            phase = float(rng.uniform(0.08, 0.92))
            leaf_tint = tint["leaf_spring"] if cell_idx < 4 else tint["leaf_summer"]
            lmat = mat_for(f"leaf_{i}", 0.37, tex_key, leaf_tint, phase)
            if kind == "grass":
                cx = float(rng.uniform(-0.22, 0.22))
                cz = float(rng.uniform(-0.08, 0.08))
                ang = float(rng.uniform(-0.25, 0.25))
                u = np.array([math.cos(ang), 0.0, math.sin(ang)], dtype=np.float32)
                v = np.array([-math.sin(ang), 0.12, math.cos(ang)], dtype=np.float32)
                v /= np.linalg.norm(v)
                pts, uv, idx = _quad_mesh_part((cx, float(rng.uniform(-0.04, 0.04)), cz), u, v, 0.56, 0.84)
            else:
                cx = float(rng.uniform(-0.22, 0.22))
                cz = float(rng.uniform(-0.18, 0.24))
                ang = float(rng.uniform(-0.55, 0.55))
                u = np.array([math.cos(ang), 0.10, math.sin(ang)], dtype=np.float32)
                u /= np.linalg.norm(u)
                v = np.array([-math.sin(ang), 0.15, math.cos(ang)], dtype=np.float32)
                v /= np.linalg.norm(v)
                sz = float(rng.uniform(0.46, 0.62))
                pts, uv, idx = _quad_mesh_part((cx, float(rng.uniform(-0.05, 0.05)), cz), u, v, sz, sz)
            bv.mesh_object(f"leaf_{i}", pts, uv, idx, lmat)

    elif cell_idx in (8, 9):
        # Row 2 cols 0-1: swelling buds (grass culms/sheaths for grass; shaded scale buds on twig for trees/shrubs)
        if kind == "grass":
            for i, bx in enumerate((-0.18, -0.05, 0.08, 0.20)):
                top_x = bx + float(rng.uniform(-0.05, 0.05))
                top_z = float(rng.uniform(0.16, 0.34))
                _create_twig_stem(f"gculm_{i}", (bx, 0.0, -0.40), (top_x, 0.0, top_z), 0.011, 0.005, culm_mat)
                phase = float(rng.uniform(0.15, 0.85))
                bmat = shaded_mat_for(f"gbud_{i}", 0.55, (0.44, 0.58, 0.22), phase, roughness=0.60, noise_amp=0.22)
                _create_ovoid_object(f"gbud_{i}", (top_x, 0.0, top_z + 0.05), 0.024, 0.024, 0.095, bmat, segs=12, rings=8)
        else:
            _create_twig_stem("twig_bud", (0.0, 0.0, -0.40), (0.0, 0.0, 0.32), 0.026, 0.012, bark_mat)
            tip_col = (0.62, 0.36, 0.38) if sp == "cherry_blossom" else (0.44, 0.54, 0.24)
            for i, (bx, bz) in enumerate([(-0.14, -0.02), (0.14, 0.08), (-0.10, 0.20), (0.0, 0.34)]):
                _create_twig_stem(f"stub_{i}", (0.0, 0.0, bz - 0.10), (bx, 0.0, bz), 0.010, 0.007, bark_mat)
                phase = float(rng.uniform(0.15, 0.85))
                b_scale_mat = shaded_mat_for(f"bud_sc_{i}", 0.55, (0.34, 0.24, 0.15), phase, roughness=0.72, noise_scale=28.0, noise_amp=0.25)
                b_tip_mat = shaded_mat_for(f"bud_tp_{i}", 0.55, tip_col, phase, roughness=0.55, noise_scale=22.0, noise_amp=0.18)
                _create_ovoid_object(f"bud_sc_{i}", (bx, 0.0, bz + 0.02), 0.040, 0.040, 0.052, b_scale_mat, segs=12, rings=8)
                _create_ovoid_object(f"bud_tp_{i}", (bx, 0.0, bz + 0.06), 0.030, 0.030, 0.058, b_tip_mat, segs=12, rings=8)

    elif cell_idx in (10, 11):
        # Row 2 cols 2-3: clean Cycles-shaded procedural 3D blossoms / catkins / pollen cones (zero raw UV sheets)
        if kind == "grass":
            for i, bx in enumerate((-0.18, -0.04, 0.10, 0.21)):
                top_x = bx + float(rng.uniform(-0.04, 0.04))
                top_z = float(rng.uniform(0.10, 0.30))
                _create_twig_stem(f"gfl_stem_{i}", (bx, 0.0, -0.40), (top_x, 0.0, top_z), 0.010, 0.005, culm_mat)
                phase = float(rng.uniform(0.10, 0.90))
                p_rgb = (0.96, 0.84, 0.22) if i % 2 == 0 else (0.96, 0.95, 0.86)
                pmat = shaded_mat_for(f"gf_p_{i}", 0.68, p_rgb, phase, roughness=0.50, noise_amp=0.12)
                cmat = shaded_mat_for(f"gf_c_{i}", 0.68, (0.86, 0.56, 0.12), phase, roughness=0.45, noise_amp=0.15)
                _add_flower_5petal(f"gf_{i}", (top_x, 0.0, top_z + 0.03), 0.095, pmat, cmat, rot_z=float(rng.uniform(0, 1.2)))
        elif sp == "oak_deciduous":
            _create_twig_stem("twig_bl", (0.0, 0.0, -0.35), (0.0, 0.0, 0.30), 0.022, 0.012, bark_mat)
            _create_twig_stem("twig_bl_l", (0.0, 0.0, 0.05), (-0.22, 0.0, 0.24), 0.012, 0.007, bark_mat)
            _create_twig_stem("twig_bl_r", (0.0, 0.0, 0.10), (0.22, 0.0, 0.26), 0.012, 0.007, bark_mat)
            for i, pos_bl in enumerate([(-0.18, 0.0, 0.20), (-0.06, 0.0, 0.26), (0.08, 0.0, 0.28), (0.20, 0.0, 0.22)]):
                phase = float(rng.uniform(0.10, 0.90))
                cmat = shaded_mat_for(f"catkin_{i}", 0.68, tint["blossom"], phase, roughness=0.65, noise_amp=0.20)
                _add_oak_catkin(f"cat_{i}", pos_bl, rng, cmat, culm_mat)
        elif sp == "pine_conifer":
            _create_twig_stem("twig_bl", (0.0, 0.0, -0.40), (0.0, 0.0, 0.14), 0.026, 0.016, bark_mat)
            for i, (px, pz, rz) in enumerate([(-0.10, 0.14, 0.22), (0.10, 0.14, -0.22), (-0.05, 0.22, 0.10), (0.06, 0.22, -0.10), (0.0, 0.26, 0.0)]):
                phase = float(rng.uniform(0.10, 0.90))
                pc_mat = shaded_mat_for(f"pcone_{i}", 0.68, (0.84, 0.66, 0.22), phase, roughness=0.62, noise_scale=26.0, noise_amp=0.22)
                _create_ovoid_object(f"pcone_{i}", (px, 0.0, pz), 0.042, 0.042, 0.105, pc_mat, segs=12, rings=8, rot_euler=(0.0, rz, 0.0))
        else:
            # cherry_blossom & berry_shrub: lush 5-petal blossom clusters
            _create_twig_stem("twig_bl", (0.0, 0.0, -0.42), (0.0, 0.0, 0.32), 0.022, 0.011, bark_mat)
            _create_twig_stem("twig_bl_l", (0.0, 0.0, -0.05), (-0.22, 0.0, 0.20), 0.012, 0.007, bark_mat)
            _create_twig_stem("twig_bl_r", (0.0, 0.0, 0.04), (0.22, 0.0, 0.24), 0.012, 0.007, bark_mat)
            ctr_rgb = (0.88, 0.36, 0.50) if sp == "cherry_blossom" else (0.86, 0.80, 0.32)
            locs = [(-0.20, 0.0, 0.16), (-0.11, -0.02, -0.02), (0.02, -0.01, 0.26), (0.16, 0.0, 0.20), (0.14, -0.02, 0.02), (-0.04, 0.01, 0.12)]
            if sp == "cherry_blossom":
                locs.append((-0.18, -0.01, 0.28))
            for i, loc in enumerate(locs):
                phase = float(rng.uniform(0.10, 0.90))
                pmat = shaded_mat_for(f"bl_p_{i}", 0.68, tint["blossom"], phase, roughness=0.45, noise_amp=0.12)
                cmat = shaded_mat_for(f"bl_c_{i}", 0.68, ctr_rgb, phase, roughness=0.42, noise_amp=0.15)
                rad = 0.135 if sp == "cherry_blossom" else 0.115
                _add_flower_5petal(f"bl_{i}", loc, rad, pmat, cmat, rot_z=float(rng.uniform(0, 1.25)))

    else:
        # Row 3 (cells 12..15): shaded 3D fruits / berries / acorns / pine cones / grass seed panicles
        if kind == "grass":
            for i, bx in enumerate((-0.20, -0.06, 0.07, 0.19)):
                top_x = bx + float(rng.uniform(-0.04, 0.04))
                top_z = float(rng.uniform(0.18, 0.34))
                _create_twig_stem(f"gseed_culm_{i}", (bx, 0.0, -0.40), (top_x, 0.0, top_z), 0.010, 0.004, culm_mat)
                phase = float(rng.uniform(0.10, 0.90))
                smat = shaded_mat_for(f"gseed_{i}", 0.87, tint["fruit"], phase, roughness=0.62, noise_scale=24.0, noise_amp=0.22)
                for k in range(4):
                    sx = top_x + float(rng.uniform(-0.035, 0.035))
                    sz = top_z - 0.12 + k * 0.045
                    _create_ovoid_object(f"gseed_{i}_{k}", (sx, 0.0, sz), 0.022, 0.016, 0.045, smat, segs=10, rings=6, rot_euler=(0.0, float(rng.uniform(-0.3, 0.3)), 0.0))
        elif sp == "oak_deciduous":
            _create_twig_stem("twig_fr", (0.0, 0.0, -0.34), (0.0, 0.0, 0.34), 0.024, 0.012, bark_mat)
            for i, (fx, fz) in enumerate([(-0.15, 0.06), (0.14, 0.14), (-0.06, -0.10)]):
                phase = float(rng.uniform(0.10, 0.90))
                cap_m = shaded_mat_for(f"ac_cap_{i}", 0.87, (0.30, 0.20, 0.12), phase, roughness=0.82, noise_scale=36.0, noise_amp=0.28)
                nut_m = shaded_mat_for(f"ac_nut_{i}", 0.87, tint["fruit"], phase, roughness=0.40, noise_scale=18.0, noise_amp=0.14)
                _add_acorn(f"acorn_{i}", (fx, 0.0, fz), cap_m, nut_m, bark_mat)
        elif sp == "pine_conifer":
            _create_twig_stem("twig_fr", (0.0, 0.0, -0.36), (0.0, 0.0, 0.30), 0.026, 0.014, bark_mat)
            for i, (fx, fz, sc_f) in enumerate([(-0.14, 0.04, 1.05), (0.15, 0.12, 0.95), (0.0, -0.12, 1.0)]):
                phase = float(rng.uniform(0.10, 0.90))
                cm = shaded_mat_for(f"cone_c_{i}", 0.87, (0.28, 0.17, 0.09), phase, roughness=0.80, noise_scale=28.0, noise_amp=0.22)
                sm = shaded_mat_for(f"cone_s_{i}", 0.87, tint["fruit"], phase, roughness=0.68, noise_scale=32.0, noise_amp=0.24)
                _add_pine_cone(f"cone_{i}", (fx, 0.0, fz), sc_f, cm, sm)
        elif sp == "cherry_blossom":
            _create_twig_stem("twig_fr", (0.0, 0.0, -0.20), (0.0, 0.0, 0.36), 0.022, 0.012, bark_mat)
            for i, (fx, fz) in enumerate([(-0.16, 0.10), (0.14, 0.18), (-0.02, -0.04)]):
                phase = float(rng.uniform(0.10, 0.90))
                ch_m = shaded_mat_for(f"cherry_{i}", 0.87, tint["fruit"], phase, roughness=0.18, noise_scale=14.0, noise_amp=0.10)
                _create_twig_stem(f"ch_stL_{i}", (fx, 0.0, fz + 0.12), (fx - 0.05, 0.0, fz - 0.02), 0.005, 0.004, culm_mat)
                _create_twig_stem(f"ch_stR_{i}", (fx, 0.0, fz + 0.12), (fx + 0.05, 0.0, fz - 0.04), 0.005, 0.004, culm_mat)
                _create_ovoid_object(f"chL_{i}", (fx - 0.05, 0.0, fz - 0.05), 0.062, 0.062, 0.064, ch_m, segs=16, rings=10)
                _create_ovoid_object(f"chR_{i}", (fx + 0.05, 0.0, fz - 0.07), 0.062, 0.062, 0.064, ch_m, segs=16, rings=10)
        else:
            # berry_shrub: dense clusters of glossy ruby berries
            _create_twig_stem("twig_fr", (0.0, 0.0, -0.34), (0.0, 0.0, 0.32), 0.022, 0.012, bark_mat)
            for i, (cx, cz) in enumerate([(-0.14, 0.06), (0.14, 0.14), (0.0, -0.10)]):
                phase = float(rng.uniform(0.10, 0.90))
                bm = shaded_mat_for(f"berry_{i}", 0.87, tint["fruit"], phase, roughness=0.20, noise_scale=16.0, noise_amp=0.12)
                for k, (dx, dz) in enumerate([(0.0, 0.0), (-0.05, -0.04), (0.05, -0.04), (-0.03, 0.05), (0.04, 0.04)]):
                    _create_ovoid_object(f"berry_{i}_{k}", (cx + dx, -0.01 * (k % 2), cz + dz), 0.042, 0.042, 0.044, bm, segs=14, rings=8)

    bv.ortho_camera((0.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0), 0.96, cfg["tile_px"])


def bake_atlas_tiles(cfg):
    tile_px = int(cfg["tile_px"])
    tiles_dir = os.path.join(cfg["work"], "atlas_tiles")
    os.makedirs(tiles_dir, exist_ok=True)
    cam_u = (1.0, 0.0, 0.0)
    cam_v = (0.0, 0.0, 1.0)
    cam_n = (0.0, -1.0, 0.0)

    out_tiles = {"albedo": [], "normal": [], "pheno": []}
    for cell in range(16):
        for pkind in ("albedo", "normal", "pheno"):
            _build_cell_scene(cell, cfg, pkind, cam_u, cam_v, cam_n)
            sc = bpy.context.scene
            sc.cycles.samples = 8 if pkind == "albedo" else 4
            p = os.path.join(tiles_dir, f"cell_{cell:02d}_{pkind}.png")
            bv.render_png(p, tile_px, tile_px)
            out_tiles[pkind].append(p)
    return out_tiles


# ---------------------------------------------------------------------------
# Multi-stage NRM1 mesh generation from RG-199 rig
# ---------------------------------------------------------------------------
def _nearest_attr_transfer(src_pts, src_attrs, dst_pts):
    """Transfer 4-channel vertex attributes from src_pts to dst_pts via chunked nearest-neighbor."""
    if len(src_pts) == 0:
        return np.zeros((len(dst_pts), 4), dtype=np.float32)
    # Subsample source if very large to keep CPU transfer fast
    if len(src_pts) > 4000:
        step = max(1, len(src_pts) // 4000)
        src_pts = src_pts[::step]
        src_attrs = src_attrs[::step]
    out = np.empty((len(dst_pts), 4), dtype=np.float32)
    chunk = 512
    for i in range(0, len(dst_pts), chunk):
        d = dst_pts[i:i + chunk, None, :] - src_pts[None, :, :]
        idx = np.argmin(np.sum(d * d, axis=2), axis=1)
        out[i:i + chunk] = src_attrs[idx]
    return out


def _extract_wood_and_organs(preset, growth, seed):
    bv.clear_objects()
    bv.reset_scene()
    ob, mod, g_id, s_id, _ = rig.create_veg_object(preset, growth=growth, season=3.2)
    res = rig.evaluate_object(ob, mod, g_id, s_id, growth, 3.2)
    arrs = res["_arrays"]
    pos_bl = arrs["positions"]
    tris = arrs["tris"].reshape(-1, 3)
    attrs = arrs["attrs"]
    nv = len(pos_bl)

    rgba_f = np.stack([
        attrs.get("branch_growth_order", np.zeros(nv, np.float32)),
        attrs.get("cluster_random_phase", np.full(nv, 0.5, np.float32)),
        attrs.get("crown_ao", np.ones(nv, np.float32)),
        attrs.get("wind_weight", np.zeros(nv, np.float32)),
    ], axis=1).astype(np.float32)
    org = attrs.get("organ_class", np.zeros(nv, np.float32))

    # Wood triangles
    tri_org = org[tris]
    wood_mask = np.all(tri_org < 0.25, axis=1)
    wood_tris = tris[wood_mask]
    if len(wood_tris):
        u_idx, inv = np.unique(wood_tris.ravel(), return_inverse=True)
        w_pos_bl = pos_bl[u_idx]
        w_rgba = rgba_f[u_idx]
        w_idx = inv.reshape(-1, 3).astype(np.uint32)
        w_pos_gl = from_bl(w_pos_bl)
        w_uv = np.stack([w_pos_gl[:, 0] * 0.5, w_pos_gl[:, 1] * 0.5], axis=1).astype(np.float32)
    else:
        w_pos_gl = np.zeros((0, 3), np.float32)
        w_rgba = np.zeros((0, 4), np.float32)
        w_idx = np.zeros((0, 3), np.uint32)
        w_uv = np.zeros((0, 2), np.float32)

    # Organ attachment points (leaf/fruit/outer twig)
    organ_mask = org >= 0.25
    if np.any(organ_mask):
        o_pts_gl = from_bl(pos_bl[organ_mask])
        o_rgba = rgba_f[organ_mask]
    else:
        o_pts_gl = w_pos_gl.copy()
        o_rgba = w_rgba.copy()

    return (w_pos_gl, w_uv, w_idx, w_rgba), (o_pts_gl, o_rgba), res


def _build_foliage_cards(o_pts_gl, o_rgba, n_cards, card_size, atlas_px, seed, species=""):
    if len(o_pts_gl) == 0 or n_cards <= 0:
        return None
    rng = np.random.default_rng(seed)
    sel = rng.choice(len(o_pts_gl), size=min(n_cards, len(o_pts_gl)), replace=(len(o_pts_gl) < n_cards))
    quads = []
    q_rgba = []
    flowering = species in ("cherry_blossom", "berry_shrub")
    for k, idx in enumerate(sel):
        c = o_pts_gl[idx]
        attr = o_rgba[idx]
        r_roll = (k % 100) / 100.0
        if flowering:
            # 54% leaf/twig (0..7), 8% bud (8..9), 28% blossom (10..11), 10% fruit (12..15)
            if r_roll < 0.54:
                slot = int(rng.integers(0, 8))
            elif r_roll < 0.62:
                slot = int(rng.integers(8, 10))
            elif r_roll < 0.90:
                slot = int(rng.integers(10, 12))
            else:
                slot = int(rng.integers(12, 16))
        else:
            # 70% leaf/twig (0..7), 18% bud/blossom (8..11), 12% fruit (12..15)
            if r_roll < 0.70:
                slot = int(rng.integers(0, 8))
            elif r_roll < 0.88:
                slot = int(rng.integers(8, 12))
            else:
                slot = int(rng.integers(12, 16))
        uvrect = bv.atlas_uv_rect(slot, 4, 4, inset_px=4.0, atlas_w=atlas_px, atlas_h=atlas_px)
        n = rng.normal(size=3)
        n[1] = abs(n[1]) + 0.35
        n /= np.linalg.norm(n)
        u, v, n = bv.card_frame(n, np.array([0.0, 1.0, 0.0]))
        s = float(card_size * rng.uniform(0.82, 1.18))
        quads.append(bv.quad(c, u, v, n, s, s, uvrect))
        q_rgba.append(np.tile(attr, (4, 1)))
    p, n, u, ix = bv.cat_quads(quads)
    return p, n, u, ix, np.concatenate(q_rgba, axis=0)


def _build_grass_stage(growth, atlas_px, max_tris, seed):
    rng = np.random.default_rng(seed + int(round(growth * 100)))
    # Each quad = 2 tris; stay well within max_tris (e.g. <= 64 tris -> <= 24 quads)
    n_quads = max(4, min(max_tris // 2 - 2, int(round(6 + 14 * growth))))
    h = 0.25 + 0.48 * growth
    spread = 0.14 + 0.22 * growth
    quads = []
    q_rgba = []
    for k in range(n_quads):
        ang = 2.0 * math.pi * k / n_quads + float(rng.uniform(-0.2, 0.2))
        rad = float(rng.uniform(0.0, spread))
        cx, cz = rad * math.cos(ang), rad * math.sin(ang)
        u = np.array([math.cos(ang + math.pi * 0.5), 0.0, math.sin(ang + math.pi * 0.5)], dtype=np.float32)
        v = np.array([0.12 * math.cos(ang), 1.0, 0.12 * math.sin(ang)], dtype=np.float32)
        v /= np.linalg.norm(v)
        n = np.cross(u, v)
        n /= np.linalg.norm(n)
        slot = int(rng.integers(0, 8)) if k % 5 != 0 else int(rng.integers(8, 16))
        uvrect = bv.atlas_uv_rect(slot, 4, 4, inset_px=4.0, atlas_w=atlas_px, atlas_h=atlas_px)
        w_m = 0.22 + 0.16 * growth
        h_m = h * float(rng.uniform(0.75, 1.15))
        quads.append(bv.quad(np.array([cx, h_m * 0.5, cz], np.float32), u, v, n, w_m, h_m, uvrect))
        phase = float(rng.uniform(0.05, 0.95))
        bgo = min(1.0, k / max(n_quads - 1, 1))
        q_rgba.append(np.array([
            [bgo, phase, 0.45, 0.05],
            [bgo, phase, 0.45, 0.05],
            [bgo, phase, 0.95, 0.95],
            [bgo, phase, 0.95, 0.95],
        ], dtype=np.float32))
    p, n, u, ix = bv.cat_quads(quads)
    return [(nrmesh.SLOT_CARD, p, n, u, ix, np.concatenate(q_rgba, axis=0))]


def build_stage_mesh(cfg, preset, st, lod_level, out_path):
    kind = cfg["kind"]
    atlas_px = int(cfg["atlas"]["size_px"])
    growth = float(st["growth"])
    budgets = cfg["poly_budgets"]
    max_tris = int(budgets["lod1_max_tris"] if lod_level == 1 else budgets["lod0_max_tris"])

    if kind == "grass":
        parts = _build_grass_stage(growth, atlas_px, max_tris, int(cfg["seed"]))
        m = bv.make_nrm(parts)
        nrmesh.write(out_path, m)
        return m, {"height": 0.25 + 0.48 * growth, "rmax": 0.22 + 0.20 * growth}

    (w_pos_gl, w_uv, w_idx, w_rgba), (o_pts_gl, o_rgba), res = _extract_wood_and_organs(preset, growth, int(cfg["seed"]))
    bark_cap = int(max_tris * (0.48 if kind == "tree" else 0.45))
    card_cap_tris = max_tris - bark_cap
    n_cards = max(8, card_cap_tris // 2)

    parts = []
    if len(w_idx) > 0:
        if len(w_idx) > bark_cap:
            w_pos_dec, w_uv_dec, w_idx_dec = bv.decimate(w_pos_gl, w_uv, w_idx, bark_cap, name="bark_dec")
            w_rgba_dec = _nearest_attr_transfer(w_pos_gl, w_rgba, w_pos_dec)
        else:
            w_pos_dec, w_uv_dec, w_idx_dec, w_rgba_dec = w_pos_gl, w_uv, w_idx, w_rgba
        w_nor = bv.vertex_normals(w_pos_dec, w_idx_dec)
        parts.append((nrmesh.SLOT_BARK, w_pos_dec, w_nor, w_uv_dec, w_idx_dec, w_rgba_dec))
        remaining_tris = max_tris - len(w_idx_dec)
        n_cards = max(4, remaining_tris // 2)

    h = max(0.3, float(res.get("height", 1.0)))
    card_sz = max(0.22, min(1.1, h * (0.14 if lod_level == 0 else 0.22)))
    fol = _build_foliage_cards(o_pts_gl, o_rgba, n_cards, card_sz, atlas_px, int(cfg["seed"]) + lod_level * 17, species=cfg["species"])
    if fol is not None:
        fp, fn, fu, fix, frgba = fol
        parts.append((nrmesh.SLOT_FOLIAGE, fp, fn, fu, fix, frgba))

    m = bv.make_nrm(parts)
    nrmesh.write(out_path, m)
    b = m.bounds()
    rmax = max(0.2, float(max(abs(b[0]), abs(b[3]), abs(b[2]), abs(b[5]))))
    return m, {"height": max(0.2, float(b[4] - b[1])), "rmax": rmax}


def stage_bake(cfg):
    sp, out = cfg["species"], cfg["out"]
    os.makedirs(out, exist_ok=True)
    atlas_tiles = bake_atlas_tiles(cfg)

    preset = rig.load_preset(cfg["rig_preset"])
    meshes = {}
    mature_metrics = {"height": 1.0, "rmax": 0.5}
    for st in cfg["stages"]:
        sname = st["name"]
        p = os.path.join(out, f"{sp}_{sname}.nrmesh")
        m, met = build_stage_mesh(cfg, preset, st, 0, p)
        meshes[sname] = {"file": os.path.basename(p), "tris": m.tri_count, "growth": st["growth"]}
        mature_metrics = met
        if cfg["kind"] == "tree" and sname == "g3":
            p_lod1 = os.path.join(out, f"{sp}_g3_lod1.nrmesh")
            m1, _ = build_stage_mesh(cfg, preset, st, 1, p_lod1)
            meshes["g3_lod1"] = {"file": os.path.basename(p_lod1), "tris": m1.tri_count, "growth": st["growth"]}

    res = {
        "species": sp,
        "kind": cfg["kind"],
        "atlas_tiles": atlas_tiles,
        "meshes": meshes,
        "height": mature_metrics["height"],
        "rmax": mature_metrics["rmax"],
    }
    with open(os.path.join(cfg["work"], "bake_result.json"), "w", encoding="utf-8", newline="\n") as fh:
        json.dump(res, fh, indent=2)


def _pheno_bark_material(name):
    """Material outputting (0.12, vcol.G, vcol.B, 1.0) in linear space from NRM1 vertex color."""
    mat, nt = _ensure_mat(name)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    sh = nt.nodes.new("ShaderNodeEmission")
    attr = nt.nodes.new("ShaderNodeAttribute")
    attr.attribute_type = "GEOMETRY"
    attr.attribute_name = "Col"
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(attr.outputs["Color"], sep.inputs["Color"])
    comb = nt.nodes.new("ShaderNodeCombineColor")
    comb.inputs["Red"].default_value = 0.12
    nt.links.new(sep.outputs["Green"], comb.inputs["Green"])
    nt.links.new(sep.outputs["Blue"], comb.inputs["Blue"])
    nt.links.new(comb.outputs["Color"], sh.inputs["Color"])
    nt.links.new(sh.outputs[0], out.inputs["Surface"])
    return mat


def _pheno_foliage_material(name, pheno_atlas_path):
    mat, nt = _ensure_mat(name)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    sh = nt.nodes.new("ShaderNodeEmission")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bv.load_image(pheno_atlas_path, nc=True)
    tex.interpolation = "Linear"
    nt.links.new(tex.outputs["Color"], sh.inputs["Color"])
    tr = nt.nodes.new("ShaderNodeBsdfTransparent")
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(tex.outputs["Alpha"], mix.inputs[0])
    nt.links.new(tr.outputs[0], mix.inputs[1])
    nt.links.new(sh.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])
    return mat


def _spawn_nrmesh_for_impostor(nrm_path, mat_bark, mat_fol):
    m = nrmesh.read(nrm_path)
    pos_bl, uv, idx = bv.bl_from_nrm(m)
    col = np.array(m.colors, dtype=np.float32).reshape(-1, 4) / 255.0
    for s, c, slot in m.submeshes:
        sub_idx = idx[s // 3:(s + c) // 3]
        u = np.unique(sub_idx.ravel())
        remap = np.full(len(pos_bl), -1, dtype=np.int64)
        remap[u] = np.arange(len(u))
        ob = bv.mesh_object(f"imp_slot_{slot}", pos_bl[u], uv[u], remap[sub_idx], mat_bark if slot == nrmesh.SLOT_BARK else mat_fol)
        ca = ob.data.color_attributes.new(name="Col", type="FLOAT_COLOR", domain="POINT")
        ca.data.foreach_set("color", np.ascontiguousarray(col[u], dtype=np.float32).ravel())


def stage_impostor(cfg):
    sp, out, work = cfg["species"], cfg["out"], cfg["work"]
    mature_name = "g3" if cfg["kind"] == "tree" else "g2"
    nrm_path = os.path.join(out, f"{sp}_{mature_name}.nrmesh")
    H, rmax = float(cfg["height"]), float(cfg["rmax"])
    S = max(H * 1.08, 2.0 * rmax * 1.08)
    tile_px = 256  # 4x2 of 256 = 1024x512

    albedo_tiles = []
    pheno_tiles = []
    for pkind in ("albedo", "pheno"):
        tdir = os.path.join(work, f"impostor_{pkind}_tiles")
        os.makedirs(tdir, exist_ok=True)
        bv.clear_objects()
        bv.reset_scene()
        bv.setup_world(0.0)
        set_color_management(linear_raw=(pkind == "pheno"))
        bpy.context.scene.cycles.samples = 8 if pkind == "albedo" else 4

        if pkind == "albedo":
            mb = bv.material("imp_bark", os.path.join(out, f"{sp}_bark.png"), alpha=False, lit=False)
            mf = bv.material("imp_fol", os.path.join(out, f"{sp}_foliage_albedo.png"), alpha=True, lit=False)
        else:
            mb = _pheno_bark_material("imp_bark_pheno")
            mf = _pheno_foliage_material("imp_fol_pheno", os.path.join(out, f"{sp}_foliage_pheno.png"))

        _spawn_nrmesh_for_impostor(nrm_path, mb, mf)
        for k in range(8):
            a = math.radians(k * 45.0)
            d = bv.to_bl(np.array([[-math.sin(a), 0.0, -math.cos(a)]], dtype=np.float32))[0]
            centre = bv.to_bl(np.array([[0.0, H * 0.5, 0.0]], dtype=np.float32))[0]
            cam = bv.ortho_camera(centre, d, (0, 0, 1), S, tile_px)
            tp = os.path.join(tdir, f"view_{k}.png")
            bv.render_png(tp, tile_px, tile_px)
            bpy.data.objects.remove(cam, do_unlink=True)
            (albedo_tiles if pkind == "albedo" else pheno_tiles).append(tp)

    with open(os.path.join(work, "impostor_result.json"), "w", encoding="utf-8", newline="\n") as fh:
        json.dump({
            "albedo_tiles": albedo_tiles,
            "pheno_tiles": pheno_tiles,
            "size_m": S,
            "centre_y": H * 0.5,
            "cols": 4,
            "rows": 2,
        }, fh, indent=2)


def main():
    argv = sys.argv
    cfg_path = argv[argv.index("--") + 1]
    with open(cfg_path, "r", encoding="utf-8") as fh:
        cfg = json.load(fh)
    stage = cfg["stage"]
    log("stage", stage, cfg.get("species", ""))
    {"bake": stage_bake, "impostor": stage_impostor}[stage](cfg)


if __name__ == "__main__":
    main()
