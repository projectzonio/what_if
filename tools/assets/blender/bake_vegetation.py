"""Blender headless bake for ONE vegetation asset (RG-191, ADR-039). Not run directly: build_vegetation.py starts
    blender --background --factory-startup --python bake_vegetation.py -- <config.json>
and reads the result JSON back. Sources are read straight from the glTF + .bin with numpy (gltf_np.py); bpy is used for
Decimate (trunk/branches/plant cards) and for Cycles-CPU renders (foliage cluster tiles, impostor views, preview panels).

Pipeline per kind (settings come from the config; they are recorded in the manifest derivative):
  tree : bark prims merged -> Decimate (collapse) to LOD0/LOD1 budgets; foliage (twig/leaf triangles, one component per twig) clustered on a
         voxel grid into N cells; each cell becomes 1 alpha card (planar) or 2 crossed cards; the card texture is a TILE: the cell's own original
         twigs rendered orthographically (alpha) - a library of 16 tiles forms the foliage atlas (1024x1024, 4x4); 8-view impostor atlas.
  plant: (shrub/fern) the source card mesh is Decimated to the LOD budgets, its own diffuse+alpha is the atlas (resolution <= 1024).
  grass: 5 source tufts are rendered to a 1024x512 atlas (4x2 tiles of 256) and rebuilt as 3 crossed quads each.
Output: <out>/<species>_lod0.nrm, _lod1.nrm, _impostor.nrm, textures, <species>.json (sidecar) and bake_result.json.
Coordinates: sources are glTF (right-handed, Y up, metres); the NRM files are written in Unity convention (x negated, winding reversed, v up).
"""
import json
import math
import os
import re
import sys
import time

import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.abspath(os.path.join(HERE, "..")))
import gltf_np  # noqa: E402
import nrmesh  # noqa: E402

TILE = 512
ATLAS_TILES = 4  # 4x4 tiles of 512 = 2048
LIB = 16


# ---------------------------------------------------------------- helpers
def log(*a):
    print("[bake]", *a, flush=True)


def to_bl(p):
    """glTF (x, y up, z) -> Blender (x, -z, y)."""
    p = np.asarray(p, dtype=np.float32)
    return np.stack([p[:, 0], -p[:, 2], p[:, 1]], axis=1)


def unity_from_gltf(pos, nor, uv, idx):
    """glTF arrays -> NRM (Unity) convention."""
    pos = pos * np.array([-1, 1, 1], dtype=np.float32)
    nor = nor * np.array([-1, 1, 1], dtype=np.float32)
    uv = np.stack([uv[:, 0], 1.0 - uv[:, 1]], axis=1)
    idx = idx[:, [0, 2, 1]]
    return pos, nor, uv, idx


def bl_from_nrm(m):
    pos = np.array(m.positions, dtype=np.float32).reshape(-1, 3)
    uv = np.array(m.uvs, dtype=np.float32).reshape(-1, 2)
    idx = np.array(m.indices, dtype=np.uint32).reshape(-1, 3)[:, [0, 2, 1]]
    gl = pos * np.array([-1, 1, 1], dtype=np.float32)
    return to_bl(gl), uv, idx  # uv already v-up (Blender convention)


_img_cache = {}


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _img_cache.clear()
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.use_denoising = False
    sc.cycles.seed = 7
    sc.cycles.use_animated_seed = False
    sc.cycles.max_bounces = 4
    sc.cycles.transparent_max_bounces = 24
    sc.cycles.samples = 16
    sc.render.threads_mode = "AUTO"
    sc.view_settings.view_transform = "Standard"
    sc.view_settings.look = "None"
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    sc.render.image_settings.color_depth = "8"
    sc.render.image_settings.compression = 15
    sc.render.film_transparent = True
    sc.render.filter_size = 1.2
    return sc


def mesh_object(name, pos_bl, uv, idx, mat=None, wind=None):
    """bpy mesh with one UV layer; positions already Blender space; uv per vertex (v up)."""
    me = bpy.data.meshes.new(name)
    n = len(pos_bl)
    me.vertices.add(n)
    me.vertices.foreach_set("co", np.ascontiguousarray(pos_bl, dtype=np.float32).ravel())
    if wind is not None:
        ca = me.color_attributes.new(name="wind", type="FLOAT_COLOR", domain="POINT")
        rgba = np.ones((n, 4), dtype=np.float32)
        rgba[:, 0] = rgba[:, 1] = rgba[:, 2] = wind
        ca.data.foreach_set("color", np.ascontiguousarray(rgba, dtype=np.float32).ravel())
    nt = len(idx)
    me.loops.add(nt * 3)
    me.polygons.add(nt)
    me.loops.foreach_set("vertex_index", np.ascontiguousarray(idx, dtype=np.int32).ravel())
    me.polygons.foreach_set("loop_start", np.arange(nt, dtype=np.int32) * 3)
    me.polygons.foreach_set("loop_total", np.full(nt, 3, dtype=np.int32))
    me.update(calc_edges=True)
    uvl = me.uv_layers.new(name="UV")
    uvl.data.foreach_set("uv", np.ascontiguousarray(uv[idx.ravel()], dtype=np.float32).ravel())
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    if mat is not None:
        me.materials.append(mat)
    return ob


def load_image(path, nc=False):
    key = (path, nc)
    if key not in _img_cache:
        img = bpy.data.images.load(path, check_existing=False)
        img.alpha_mode = "STRAIGHT"
        if nc:
            img.colorspace_settings.name = "Non-Color"
        _img_cache[key] = img
    return _img_cache[key]


def material(name, tex_path, alpha=True, lit=False, ao_dist=0.0, ao_min=0.45, crown_ao_min=1.0):
    """Emission (flat, for tiles/impostor: albedo only) or lit diffuse (previews). RGBA PNG/JPG; alpha mixes Transparent."""
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = load_image(tex_path)
    tex.interpolation = "Linear"
    if lit:
        sh = nt.nodes.new("ShaderNodeBsdfDiffuse")
    else:
        sh = nt.nodes.new("ShaderNodeEmission")
    col_sock = tex.outputs["Color"]
    if not lit and ao_dist > 0.0:
        ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
        ao.samples = 4
        ao.only_local = True
        ao.inputs["Distance"].default_value = ao_dist
        mr = nt.nodes.new("ShaderNodeMapRange")
        mr.clamp = True
        mr.inputs[3].default_value = ao_min
        mr.inputs[4].default_value = 1.0
        nt.links.new(ao.outputs["AO"], mr.inputs[0])
        mul = nt.nodes.new("ShaderNodeVectorMath")
        mul.operation = "MULTIPLY"
        nt.links.new(col_sock, mul.inputs[0])
        nt.links.new(mr.outputs[0], mul.inputs[1])
        col_sock = mul.outputs[0]
    if not lit and crown_ao_min < 0.999:
        attr = nt.nodes.new("ShaderNodeAttribute")
        attr.attribute_name = "wind"
        mr2 = nt.nodes.new("ShaderNodeMapRange")
        mr2.clamp = True
        mr2.inputs[3].default_value = crown_ao_min
        mr2.inputs[4].default_value = 1.0
        nt.links.new(attr.outputs["Fac"], mr2.inputs[0])
        mul2 = nt.nodes.new("ShaderNodeVectorMath")
        mul2.operation = "MULTIPLY"
        nt.links.new(col_sock, mul2.inputs[0])
        nt.links.new(mr2.outputs[0], mul2.inputs[1])
        col_sock = mul2.outputs[0]
    nt.links.new(col_sock, sh.inputs["Color"])
    last = sh.outputs[0]
    if alpha:
        tr = nt.nodes.new("ShaderNodeBsdfTransparent")
        mix = nt.nodes.new("ShaderNodeMixShader")
        nt.links.new(tex.outputs["Alpha"], mix.inputs[0])
        nt.links.new(tr.outputs[0], mix.inputs[1])
        nt.links.new(sh.outputs[0], mix.inputs[2])
        last = mix.outputs[0]
    nt.links.new(last, out.inputs["Surface"])
    return mat


def setup_world(strength=0.0, color=(1, 1, 1)):
    w = bpy.data.worlds.new("w")
    w.use_nodes = True
    bg = w.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (*color, 1)
    bg.inputs["Strength"].default_value = strength
    bpy.context.scene.world = w


def ortho_camera(center, direction, up, scale, size_px):
    """Camera at center - direction*20 looking along `direction` (Blender space), `up` hint, square or given size."""
    cam = bpy.data.cameras.new("cam")
    cam.type = "ORTHO"
    cam.ortho_scale = scale
    cam.clip_start = 0.01
    cam.clip_end = 200
    ob = bpy.data.objects.new("cam", cam)
    bpy.context.scene.collection.objects.link(ob)
    d = np.asarray(direction, dtype=np.float64)
    d = d / np.linalg.norm(d)
    from mathutils import Vector
    ob.location = Vector(np.asarray(center, dtype=np.float64) - d * 40.0)
    ob.rotation_euler = Vector(d.tolist()).to_track_quat("-Z", "Y").to_euler()
    # honour the up hint: rotate about the view axis so camera +Y matches `up` as well as possible
    from mathutils import Matrix
    q = Vector(d.tolist()).to_track_quat("-Z", "Y")
    u = Vector(np.asarray(up, dtype=np.float64).tolist())
    cam_y = q @ Vector((0, 1, 0))
    dv = Vector(d.tolist())
    uproj = (u - dv * u.dot(dv))
    if uproj.length > 1e-6:
        uproj.normalize()
        ang = cam_y.angle(uproj)
        if cam_y.cross(uproj).dot(dv) < 0:
            ang = -ang
        q = Matrix.Rotation(ang, 4, dv) .to_quaternion() @ q
    ob.rotation_euler = q.to_euler()
    bpy.context.scene.camera = ob
    return ob


def render_png(path, w, h):
    sc = bpy.context.scene
    sc.render.resolution_x = w
    sc.render.resolution_y = h
    sc.render.resolution_percentage = 100
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)


def clear_objects():
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for me in list(bpy.data.meshes):
        bpy.data.meshes.remove(me)
    for ca in list(bpy.data.cameras):
        bpy.data.cameras.remove(ca)
    for li in list(bpy.data.lights):
        bpy.data.lights.remove(li)
    for ma in list(bpy.data.materials):
        bpy.data.materials.remove(ma)


# ---------------------------------------------------------------- mesh math
def vertex_normals(pos, idx):
    """Area-weighted normals, welded by position."""
    p = pos.astype(np.float64)
    tri = p[idx]
    fn = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
    keys = np.round(p * 1e4).astype(np.int64)
    _, inv = np.unique(keys, axis=0, return_inverse=True)
    inv = inv.reshape(-1)
    acc = np.zeros((inv.max() + 1, 3))
    for k in range(3):
        np.add.at(acc, inv[idx[:, k]], fn)
    ln = np.linalg.norm(acc, axis=1, keepdims=True)
    ln[ln == 0] = 1
    return (acc / ln)[inv].astype(np.float32)


def decimate(pos, uv, idx, target_tris, name="dec", delimit=frozenset({"UV"})):
    """Collapse-decimate a triangle mesh (glTF space in, glTF space out) towards target_tris, UV seams delimited.
    Returns pos, uv, idx (vertices re-welded by position+uv)."""
    if len(idx) <= target_tris:
        return pos, uv, idx
    sc = bpy.context.scene
    ob = mesh_object(name, to_bl(pos), uv, idx)
    md = ob.modifiers.new("d", "DECIMATE")
    md.decimate_type = "COLLAPSE"
    md.use_collapse_triangulate = True
    md.delimit = set(delimit)
    ratio = target_tris / float(len(idx))
    res = None
    stalled = 0
    for attempt in range(4):
        md.ratio = max(0.001, min(1.0, ratio))
        log('decimate', name, 'in', len(idx), 'target', target_tris, 'ratio %.3f' % md.ratio)
        dg = bpy.context.evaluated_depsgraph_get()
        ev = ob.evaluated_get(dg)
        me = ev.to_mesh()
        me.calc_loop_triangles()
        nt = len(me.loop_triangles)
        log('  -> evaluated tris', nt, 'verts', len(me.vertices))
        stalled = stalled + 1 if nt > target_tris * 1.02 else 0
        if nt <= target_tris or attempt == 3 or (stalled >= 2 and delimit):
            res = me
            break
        ev.to_mesh_clear()
        ratio *= 0.97 * target_tris / max(nt, 1)
    me = res
    nt = len(me.loop_triangles)
    if nt > target_tris * 1.02:
        ob.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh_clear()
        bpy.data.objects.remove(ob, do_unlink=True)
        log('delimit UV stalled at', nt, '-> retry across seams')
        if delimit:
            return decimate(pos, uv, idx, target_tris, name + 'x', delimit=frozenset())
        log('collapse stalled at', nt, '-> vertex clustering')
        return cluster_simplify(pos, uv, idx, target_tris)
    lt = np.empty(nt * 3, dtype=np.int32)
    me.loop_triangles.foreach_get("loops", lt)
    lv = np.empty(len(me.loops), dtype=np.int32)
    me.loops.foreach_get("vertex_index", lv)
    co = np.empty(len(me.vertices) * 3, dtype=np.float32)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    uvl = me.uv_layers[0]
    luv = np.empty(len(me.loops) * 2, dtype=np.float32)
    uvl.data.foreach_get("uv", luv)
    luv = luv.reshape(-1, 2)
    ob.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh_clear()
    v = lv[lt]
    p_bl = co[v]
    u = luv[lt]
    # back to glTF space: Blender (x, y, z) -> (x, z, -y)
    p_gl = np.stack([p_bl[:, 0], p_bl[:, 2], -p_bl[:, 1]], axis=1)
    u_gl = np.stack([u[:, 0], 1.0 - u[:, 1]], axis=1)
    key = np.concatenate([np.round(p_gl * 1e4), np.round(u_gl * 1e4)], axis=1).astype(np.int64)
    _, first, inv = np.unique(key, axis=0, return_index=True, return_inverse=True)
    inv = inv.reshape(-1)
    bpy.data.objects.remove(ob, do_unlink=True)
    return p_gl[first].astype(np.float32), u_gl[first].astype(np.float32), inv.reshape(-1, 3).astype(np.uint32)


def cluster_simplify(pos, uv, idx, target_tris):
    """Fallback when collapse stalls (loose twig pieces): snap vertices to a grid (cell size bisected to the target), merge them (mean position,
    uv of the first member), drop degenerate/duplicate triangles. Deterministic, numpy only."""
    lo = pos.min(axis=0)
    span = float((pos.max(axis=0) - lo).max())

    def run(cs):
        k = np.floor((pos - lo) / cs).astype(np.int64)
        key = (k[:, 0] * 1000003 + k[:, 1]) * 1000033 + k[:, 2]
        uk, first, inv = np.unique(key, return_index=True, return_inverse=True)
        inv = inv.reshape(-1)
        t = inv[idx]
        ok = (t[:, 0] != t[:, 1]) & (t[:, 1] != t[:, 2]) & (t[:, 0] != t[:, 2])
        t = t[ok]
        srt = np.sort(t, axis=1)
        _, ui = np.unique(srt, axis=0, return_index=True)
        return uk, first, inv, t[np.sort(ui)]

    a, b = span / 2000.0, span
    best = None
    for _ in range(30):
        cs = 0.5 * (a + b)
        r = run(cs)
        if len(r[3]) > target_tris:
            a = cs
        else:
            b = cs
            best = r
    if best is None:
        best = run(b)
    uk, first, inv, t = best
    cnt = np.bincount(inv, minlength=len(uk)).astype(np.float64)
    newp = np.stack([np.bincount(inv, weights=pos[:, c], minlength=len(uk)) for c in range(3)], axis=1) / cnt[:, None]
    used = np.unique(t)
    remap = np.full(len(uk), -1, dtype=np.int64)
    remap[used] = np.arange(len(used))
    log('vertex clustering ->', len(t), 'tris')
    return newp[used].astype(np.float32), uv[first][used].astype(np.float32), remap[t].astype(np.uint32)


def wind_weight(pos, height, rmax, foliage):
    y = np.clip(pos[:, 1] / max(height, 1e-6), 0, 1)
    if foliage:
        r = np.clip(np.hypot(pos[:, 0], pos[:, 2]) / max(rmax, 1e-6), 0, 1)
        return np.clip(0.55 * y + 0.45 * r, 0, 1)
    return np.clip(y * y * 0.35, 0, 1)


def to_rgba8(w, tint=(255, 255, 255)):
    a = np.empty((len(w), 4), dtype=np.uint8)
    a[:, 0:3] = np.array(tint, dtype=np.uint8)
    a[:, 3] = np.round(np.clip(w, 0, 1) * 255).astype(np.uint8)
    return a


def pack_vertex_colors(col_or_wind):
    """Accept 1D wind weight (N,) or 2D RGBA (N, 4) float [0..1] / uint8 [0..255] and return (N, 4) uint8."""
    arr = np.asarray(col_or_wind)
    if arr.ndim == 1:
        return to_rgba8(arr)
    if arr.ndim == 2 and arr.shape[1] == 4:
        if arr.dtype == np.uint8:
            return arr
        return np.round(np.clip(arr, 0.0, 1.0) * 255.0).astype(np.uint8)
    raise ValueError("expected (N,) wind or (N, 4) RGBA vertex colors, got %s" % (arr.shape,))


def make_nrm(parts):
    """parts: list of (slot, pos_gl, nor_gl, uv_gl, idx, wind_or_rgba) -> nrmesh.Mesh in Unity convention (submesh per part, in order)."""
    pos_l, nor_l, uv_l, col_l, idx_l, subs = [], [], [], [], [], []
    base = 0
    istart = 0
    for slot, pos, nor, uv, idx, col_or_wind in parts:
        p, n, u, ix = unity_from_gltf(pos, nor, uv, idx)
        pos_l.append(p)
        nor_l.append(n)
        uv_l.append(u)
        col_l.append(pack_vertex_colors(col_or_wind))
        idx_l.append((ix + base).reshape(-1))
        subs.append((istart, len(ix) * 3, slot))
        base += len(p)
        istart += len(ix) * 3
    m = nrmesh.Mesh(np.concatenate(pos_l).ravel().tolist(), np.concatenate(nor_l).ravel().tolist(), np.concatenate(uv_l).ravel().tolist(),
                    np.concatenate(col_l).ravel().tolist(), np.concatenate(idx_l).tolist(), subs)
    return m


# ---------------------------------------------------------------- foliage clustering (tree)
def twig_components(idx):
    """Triangles of one twig instance are contiguous with contiguous vertex ranges: a new component starts where the triangle's
    smallest index exceeds the largest index seen so far. Returns start offsets (triangle index) per component."""
    mn = idx.min(axis=1)
    mx = idx.max(axis=1)
    runmax = np.maximum.accumulate(mx)
    start = np.ones(len(idx), dtype=bool)
    start[1:] = mn[1:] > runmax[:-1]
    return np.nonzero(start)[0]


def cluster_cells(pos, idx, comp_start, n_cells_target):
    """Voxel-grid cells over component centroids; cell size by bisection so the number of non-empty cells is ~ n_cells_target.
    Returns dict: cell_of_comp, centres, counts (twig-triangles per cell), size."""
    ntri = len(idx)
    comp_id = np.zeros(ntri, dtype=np.int64)
    comp_id[comp_start[1:]] = 1
    comp_id = np.cumsum(comp_id)
    ncomp = len(comp_start)
    tri_c = (pos[idx[:, 0]] + pos[idx[:, 1]] + pos[idx[:, 2]]) / 3.0
    cnt = np.bincount(comp_id, minlength=ncomp).astype(np.float64)
    cen = np.stack([np.bincount(comp_id, weights=tri_c[:, k], minlength=ncomp) for k in range(3)], axis=1) / cnt[:, None]
    lo = cen.min(axis=0)

    def cells_for(s):
        k = np.floor((cen - lo) / s).astype(np.int64)
        key = (k[:, 0] * 100003 + k[:, 1]) * 100019 + k[:, 2]
        uk, inv = np.unique(key, return_inverse=True)
        return uk, inv.reshape(-1)

    a, b = 0.02, float((cen.max(axis=0) - lo).max())
    for _ in range(40):
        s = 0.5 * (a + b)
        uk, _ = cells_for(s)
        if len(uk) > n_cells_target:
            a = s
        else:
            b = s
    s = b
    uk, inv = cells_for(s)
    nc = len(uk)
    ccount = np.bincount(inv, weights=cnt, minlength=nc)
    centre = np.stack([np.bincount(inv, weights=cen[:, k] * cnt, minlength=nc) for k in range(3)], axis=1) / ccount[:, None]
    # PCA of triangle centroids per cell (planarity + normal)
    cell_of_tri = inv[comp_id]
    order = np.argsort(cell_of_tri, kind="stable")
    cs = cell_of_tri[order]
    bounds = np.nonzero(np.diff(cs))[0] + 1
    starts = np.concatenate([[0], bounds])
    d = (tri_c[order] - centre[cs]).astype(np.float64)
    outer = np.stack([d[:, 0] * d[:, 0], d[:, 0] * d[:, 1], d[:, 0] * d[:, 2], d[:, 1] * d[:, 1], d[:, 1] * d[:, 2], d[:, 2] * d[:, 2]], axis=1)
    sums = np.add.reduceat(outer, starts, axis=0)
    n_in = np.diff(np.append(starts, len(cs))).astype(np.float64)
    cov = sums / n_in[:, None]
    C = np.zeros((nc, 3, 3))
    C[:, 0, 0], C[:, 0, 1], C[:, 0, 2], C[:, 1, 1], C[:, 1, 2], C[:, 2, 2] = cov.T
    C[:, 1, 0], C[:, 2, 0], C[:, 2, 1] = C[:, 0, 1], C[:, 0, 2], C[:, 1, 2]
    w, v = np.linalg.eigh(C)  # ascending
    return {"cell_of_comp": inv, "centres": centre.astype(np.float32), "counts": ccount, "size": s, "comp_id": comp_id,
            "eigvals": w, "normals": v[:, :, 0], "major": v[:, :, 2], "comp_start": comp_start}


def card_frame(normal, major):
    """Right-handed frame (u, v, n) with v pointing as 'up' as possible in the card plane."""
    n = normal / np.linalg.norm(normal)
    up = np.array([0.0, 1.0, 0.0])
    v = up - n * np.dot(up, n)
    if np.linalg.norm(v) < 0.3:
        v = major - n * np.dot(major, n)
    v = v / np.linalg.norm(v)
    u = np.cross(v, n)
    return u, v, n


def render_tile(pos, uv, idx, tris_sel, mat, centre, frame, side, out_path, tile_px=TILE):
    """Render selected twig triangles orthographically along -n (flat albedo + alpha) into a tile_px x tile_px png."""
    u, v, n = frame
    clear_objs_only()
    sel = np.unique(idx[tris_sel].ravel())
    remap = np.full(len(pos), -1, dtype=np.int64)
    remap[sel] = np.arange(len(sel))
    sub_idx = remap[idx[tris_sel]]
    ob = mesh_object("tile", to_bl(pos[sel]), np.stack([uv[sel][:, 0], 1.0 - uv[sel][:, 1]], axis=1), sub_idx, mat)
    c = to_bl(np.asarray([centre], dtype=np.float32))[0]
    nb = to_bl(np.asarray([n], dtype=np.float32))[0]
    ub = to_bl(np.asarray([v], dtype=np.float32))[0]
    cam = ortho_camera(c, -nb, ub, side, tile_px)
    render_png(out_path, tile_px, tile_px)
    bpy.data.objects.remove(ob, do_unlink=True)
    bpy.data.objects.remove(cam, do_unlink=True)


def clear_objs_only():
    for ob in list(bpy.data.objects):
        if ob.type == "CAMERA":
            continue
        bpy.data.objects.remove(ob, do_unlink=True)


# ---------------------------------------------------------------- stage 1: geometry + tiles
def atlas_uv_rect(slot, cols, rows, inset_px=4.0, atlas_w=2048, atlas_h=2048):
    r, c = divmod(slot, cols)
    du, dv = inset_px / atlas_w, inset_px / atlas_h
    return (c / cols + du, 1.0 - (r + 1) / rows + dv, (c + 1) / cols - du, 1.0 - r / rows - dv)  # u0, v0, u1, v1 (v up)


def quad(centre, u, v, n, side_u, side_v, uvrect):
    """4 vertices + 2 triangles, CCW seen from +n; uv per corner from rect (u0, v0, u1, v1)."""
    hu, hv = side_u * 0.5, side_v * 0.5
    c = np.asarray(centre, dtype=np.float32)
    pts = np.stack([c - u * hu - v * hv, c + u * hu - v * hv, c + u * hu + v * hv, c - u * hu + v * hv]).astype(np.float32)
    u0, v0, u1, v1 = uvrect
    uvs = np.array([[u0, 1.0 - v0], [u1, 1.0 - v0], [u1, 1.0 - v1], [u0, 1.0 - v1]], dtype=np.float32)  # glTF convention; make_nrm flips v
    nor = np.tile(np.asarray(n, dtype=np.float32), (4, 1))
    return pts, nor, uvs, np.array([[0, 1, 2], [0, 2, 3]], dtype=np.uint32)


def cat_quads(quads):
    P, N, U, I = [], [], [], []
    base = 0
    for p, n, u, i in quads:
        P.append(p)
        N.append(n)
        U.append(u)
        I.append(i + base)
        base += len(p)
    return np.concatenate(P), np.concatenate(N), np.concatenate(U), np.concatenate(I)


def split_prims(prims, foliage_re):
    rx = re.compile(foliage_re, re.I)
    bark, fol = [], []
    for p in prims:
        (fol if rx.search(p["mat"]["name"]) else bark).append(p)
    return bark, fol


def merge_prims(plist):
    pos, nor, uv, idx = [], [], [], []
    base = 0
    for p in plist:
        pos.append(p["pos"])
        nor.append(p["nor"])
        uv.append(p["uv"])
        idx.append(p["idx"] + base)
        base += len(p["pos"])
    return np.concatenate(pos), np.concatenate(nor), np.concatenate(uv), np.concatenate(idx).astype(np.uint32)


def frame_b(normal, major):
    """Second card of a cell: vertical, normal horizontal and perpendicular to the (horizontal) spread direction of the twigs."""
    m = np.array([major[0], 0.0, major[2]], dtype=np.float64)
    if np.linalg.norm(m) < 0.2:
        n0 = np.array([normal[0], 0.0, normal[2]], dtype=np.float64)
        m = np.array([-n0[2], 0.0, n0[0]]) if np.linalg.norm(n0) > 1e-6 else np.array([1.0, 0.0, 0.0])
    m = m / np.linalg.norm(m)
    n = np.array([-m[2], 0.0, m[0]])
    v = np.array([0.0, 1.0, 0.0])
    u = np.cross(v, n)
    return u, v, n


def build_cards(cl, cells, side, tile_of, atlas_px=2048):
    """Two cards per cell: A in the PCA plane of the cell's twigs, B vertical and perpendicular to the spread (side view). Slots 2b / 2b+1."""
    quads = []
    inset = 2.0 * atlas_px / 1024.0
    for c in cells:
        n = cl["normals"][c].astype(np.float64)
        maj = cl["major"][c].astype(np.float64)
        cen = cl["centres"][c].astype(np.float64)
        b = int(tile_of[c])
        u, v, n = card_frame(n, maj)
        quads.append(quad(cen, u, v, n, side, side, atlas_uv_rect(2 * b, ATLAS_TILES, ATLAS_TILES, inset, atlas_px, atlas_px)))
        u, v, n = frame_b(cl["normals"][c], maj)
        quads.append(quad(cen, u, v, n, side, side, atlas_uv_rect(2 * b + 1, ATLAS_TILES, ATLAS_TILES, inset, atlas_px, atlas_px)))
    return cat_quads(quads)


def bake_tree(cfg, g, prims):
    out = cfg["out"]
    tile_px = int(cfg.get("tile_px", TILE))
    atlas_px = ATLAS_TILES * tile_px
    bark_p, fol_p = split_prims(prims, cfg["foliage_re"])
    fpos, fnor, fuv, fidx = merge_prims(fol_p)
    allpos = np.concatenate([p["pos"] for p in prims])
    H = float(allpos[:, 1].max())
    rmax = float(np.hypot(fpos[:, 0], fpos[:, 2]).max())
    log("tree", cfg["species"], "H=%.2f rmax=%.2f foliage tris %d, bark tris %d" % (H, rmax, len(fidx), sum(len(p["idx"]) for p in bark_p)))
    # --- bark
    bpos, bnor, buv, bidx = merge_prims(bark_p)
    bark = {}
    for lod, tgt in (("lod0", cfg["lod0_bark"]), ("lod1", cfg["lod1_bark"])):
        p, u, i = decimate(bpos, buv, bidx, tgt, "bark_" + lod)
        bark[lod] = (p, vertex_normals(p, i), u, i)
        log(lod, "bark tris", len(i))
    # --- foliage cells
    t0 = time.time()
    starts = twig_components(fidx)
    log("twig components", len(starts), "%.1fs" % (time.time() - t0))
    cl0 = cluster_cells(fpos, fidx, starts, cfg["cells0"])
    cl1 = cluster_cells(fpos, fidx, starts, cfg["cells1"])
    log("cells lod0", len(cl0["counts"]), "size %.2f" % cl0["size"], "lod1", len(cl1["counts"]), "size %.2f" % cl1["size"])
    # --- tile library from LOD0 cells (ranked by twig-triangle count)
    clear_objects()
    reset_scene()
    setup_world(0.0)
    mat = material("fol", cfg["foliage_rgba"], alpha=True, lit=False, ao_dist=0.55, ao_min=0.50)
    order = np.argsort(cl0["counts"])
    NB = LIB // 2
    picks = order[np.linspace(0, len(order) - 1, NB).astype(int)]
    side0 = float(cfg["card_scale0"] * cl0["size"])
    tri_cell0 = cl0["cell_of_comp"][cl0["comp_id"]]
    tiles_dir = os.path.join(out, "tiles")
    os.makedirs(tiles_dir, exist_ok=True)
    tile_files = []
    for k, c in enumerate(picks):
        sel = np.nonzero(tri_cell0 == c)[0]
        n = cl0["normals"][c].astype(np.float64)
        maj = cl0["major"][c].astype(np.float64)
        for view, frame in enumerate((card_frame(n, maj), frame_b(n, maj))):
            path = os.path.join(tiles_dir, "tile_%02d.png" % (2 * k + view))
            render_tile(fpos, fuv, fidx, sel, mat, cl0["centres"][c], frame, side0, path, tile_px)
            tile_files.append(path)
    log("tiles rendered", len(tile_files))
    # --- cards per LOD: tile by rank
    parts = {}
    sides = {"lod0": side0, "lod1": float(cfg["card_scale1"] * cl1["size"])}
    for lod, cl in (("lod0", cl0), ("lod1", cl1)):
        rank = np.empty(len(cl["counts"]), dtype=np.int64)
        rank[np.argsort(cl["counts"])] = np.arange(len(cl["counts"]))
        tile_of = np.minimum(NB - 1, rank * NB // max(len(rank), 1) + (np.arange(len(rank)) % 2) * (rank * NB // max(len(rank), 1) < NB - 1))
        cp, cn, cu, ci = build_cards(cl, range(len(cl["counts"])), sides[lod], tile_of, atlas_px)
        bp, bn, bu, bi = bark[lod]
        parts[lod] = [(nrmesh.SLOT_BARK, bp, bn, bu, bi, wind_weight(bp, H, rmax, False)),
                      (nrmesh.SLOT_FOLIAGE, cp, cn, cu, ci, wind_weight(cp, H, rmax, True))]
    res = {"height": H, "rmax": rmax, "source_tris": int(len(fidx) + sum(len(p["idx"]) for p in bark_p)),
           "cells": {"lod0": int(len(cl0["counts"])), "lod1": int(len(cl1["counts"]))}, "tiles": tile_files,
           "atlas": {"cols": ATLAS_TILES, "rows": ATLAS_TILES, "w": atlas_px, "h": atlas_px}, "card_side_m": sides, "components": int(len(starts))}
    return parts, res


def drop_small_components(pos, uv, idx, target_tris):
    """Keep the visually largest pieces (stems, big leaves) and drop the smallest whole components (flower bits) until the budget fits.
    Collapse-decimation eats thin stem strips first (shrub_03 lost its stems), so shrubs use this instead."""
    starts = twig_components(idx)
    ends = np.append(starts[1:], len(idx))
    tri = pos[idx].astype(np.float64)
    area = 0.5 * np.linalg.norm(np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]), axis=1)
    carea = np.add.reduceat(area, starts)
    order = np.argsort(-carea, kind="stable")
    keep, total = [], 0
    for c in order:
        n = int(ends[c] - starts[c])
        if total + n <= target_tris:
            keep.append(c)
            total += n
    keep = np.sort(np.array(keep, dtype=np.int64))
    sel = np.concatenate([np.arange(starts[c], ends[c]) for c in keep])
    sub = idx[sel]
    used = np.unique(sub)
    remap = np.full(len(pos), -1, dtype=np.int64)
    remap[used] = np.arange(len(used))
    log("kept %d of %d components, %d tris" % (len(keep), len(starts), len(sub)))
    return pos[used], uv[used], remap[sub].astype(np.uint32)


def bake_plant(cfg, g, prims):
    pos, nor, uv, idx = merge_prims(prims)
    H = float(pos[:, 1].max())
    rmax = float(np.hypot(pos[:, 0], pos[:, 2]).max())
    parts = {}
    for lod, tgt in (("lod0", cfg["lod0_tris"]), ("lod1", cfg["lod1_tris"])):
        if cfg.get("method") == "drop":
            p, u, i = drop_small_components(pos, uv, idx, tgt)
            parts[lod] = [(nrmesh.SLOT_FOLIAGE, p, vertex_normals(p, i), u, i, wind_weight(p, H, rmax, True))]
            continue
        p, u, i = decimate(pos, uv, idx, tgt, "plant_" + lod)
        if len(i) > tgt:  # UV-delimited collapse stalled: allow seam-crossing collapses
            p, u, i = decimate(pos, uv, idx, tgt, "plant_" + lod + "b", delimit=set())
        log(lod, "tris", len(i))
        parts[lod] = [(nrmesh.SLOT_FOLIAGE, p, vertex_normals(p, i), u, i, wind_weight(p, H, rmax, True))]
    res = {"height": H, "rmax": rmax, "source_tris": int(len(idx)), "tiles": [], "atlas": {"cols": 1, "rows": 1, "w": 1024, "h": 1024}}
    return parts, res


def bake_grass(cfg, g):
    out = cfg["out"]
    tile_px = int(cfg.get("tile_px", TILE))
    aw, ah = 4 * tile_px, 2 * tile_px
    inset = 2.0 * tile_px / 256.0
    clear_objects()
    reset_scene()
    setup_world(0.0)
    mat = material("grass", cfg["foliage_rgba"], alpha=True, lit=False)
    tiles_dir = os.path.join(out, "tiles")
    os.makedirs(tiles_dir, exist_ok=True)
    tile_files, parts, dims, tris_src = [], {}, [], 0
    for k, node in enumerate(cfg["nodes"]):
        pr = list(g.node_primitives(node))
        pos, nor, uv, idx = merge_prims(pr)
        tris_src += len(idx)
        lo, hi = pos.min(axis=0), pos.max(axis=0)
        w, h = float(max(hi[0] - lo[0], hi[2] - lo[2])), float(hi[1])
        side = 1.08 * max(w, h)
        centre = np.array([(lo[0] + hi[0]) / 2, side / 2, (lo[2] + hi[2]) / 2], dtype=np.float32)
        path = os.path.join(tiles_dir, "tile_%02d.png" % k)
        render_tile(pos, uv, idx, np.arange(len(idx)), mat, centre, (np.array([1.0, 0, 0]), np.array([0, 1.0, 0]), np.array([0, 0, 1.0])), side, path, tile_px)
        tile_files.append(path)
        rect = atlas_uv_rect(k, 4, 2, inset_px=inset, atlas_w=aw, atlas_h=ah)
        quads = []
        for a in (0.0, 60.0, 120.0):
            r = math.radians(a)
            u = np.array([math.cos(r), 0, -math.sin(r)])
            n = np.array([math.sin(r), 0, math.cos(r)])
            quads.append(quad([0, side / 2, 0], u, np.array([0, 1.0, 0]), n, side, side, rect))
        cp, cn, cu, ci = cat_quads(quads)
        wnd = np.clip(cp[:, 1] / side, 0, 1) ** 1.5
        parts["tuft%d" % k] = [(nrmesh.SLOT_CARD, cp, cn, cu, ci, wnd)]
        dims.append({"tuft": k, "width_m": round(w, 4), "height_m": round(h, 4), "card_side_m": round(side, 4)})
    H = max(d["height_m"] for d in dims)
    res = {"height": H, "rmax": max(d["width_m"] for d in dims) / 2, "source_tris": int(tris_src), "tiles": tile_files, "tufts": dims,
           "atlas": {"cols": 4, "rows": 2, "w": aw, "h": ah}}
    return parts, res


def stage_bake(cfg):
    t0 = time.time()
    out = cfg["out"]
    os.makedirs(out, exist_ok=True)
    reset_scene()
    g = gltf_np.Gltf(cfg["gltf"])
    if cfg["kind"] == "grass":
        parts, res = bake_grass(cfg, g)
    else:
        node = g.largest_node() if cfg["node"] == "max" else cfg["node"]
        log("variant node", node, g.j["nodes"][node].get("name"))
        prims = list(g.node_primitives(node))
        parts, res = (bake_tree if cfg["kind"] == "tree" else bake_plant)(cfg, g, prims)
    files = {}
    for name, plist in parts.items():
        mesh = make_nrm(plist)
        path = os.path.join(out, "%s_%s.nrm" % (cfg["species"], name))
        nrmesh.write(path, mesh)
        files[name] = {"path": path, "tris": mesh.tri_count, "vertices": mesh.vertex_count}
        log(name, "->", path, mesh.tri_count, "tris")
    res["meshes"] = files
    if cfg["kind"] != "grass":
        res["variant"] = g.j["nodes"][node].get("name")
        res["variant_node"] = node
    res["seconds"] = round(time.time() - t0, 1)
    with open(os.path.join(out, "bake_result.json"), "w", encoding="utf-8") as fh:
        json.dump(res, fh, indent=1)
    log("bake done %.1fs" % res["seconds"])


# ---------------------------------------------------------------- stage 2: impostor views, preview panels, lineup
def add_sun():
    li = bpy.data.lights.new("sun", "SUN")
    li.energy = 3.2
    li.angle = math.radians(2.0)
    ob = bpy.data.objects.new("sun", li)
    ob.rotation_euler = (math.radians(48), math.radians(8), math.radians(35))
    bpy.context.scene.collection.objects.link(ob)


def lod_objects(nrm_path, bark_png, fol_png, lit, x_gl=0.0, crown_ao_min=1.0):
    """Objects for each submesh of an NRM file with the species textures. Returns list of objects."""
    m = nrmesh.read(nrm_path)
    pos, uv, idx_all = bl_from_nrm(m)
    pos = pos + to_bl(np.array([[x_gl, 0, 0]], dtype=np.float32))[0]
    wind = np.array(m.colors[3::4], dtype=np.float32) / 255.0 if crown_ao_min < 0.999 else None
    obs = []
    for k, (start, count, slot) in enumerate(m.submeshes):
        idx = idx_all[start // 3:(start + count) // 3]
        if slot == nrmesh.SLOT_BARK:
            mat = material("bark%d" % k, bark_png, alpha=False, lit=lit)
        else:
            mat = material("fol%d" % k, fol_png, alpha=True, lit=lit, crown_ao_min=crown_ao_min)
        obs.append(mesh_object("sub%d" % k, pos, uv, idx, mat, wind=wind))
    return obs


def original_objects(cfg, lit=True):
    g = gltf_np.Gltf(cfg["gltf"])
    nodes = cfg["nodes"] if cfg["kind"] == "grass" else [g.largest_node() if cfg["node"] == "max" else cfg["node"]]
    rx = re.compile(cfg["foliage_re"], re.I)
    obs = []
    tex_dir = os.path.join(os.path.dirname(cfg["gltf"]))
    for node in nodes:
        for k, p in enumerate(g.node_primitives(node)):
            is_fol = bool(rx.search(p["mat"]["name"]))
            tex = cfg["foliage_rgba"] if is_fol else os.path.join(tex_dir, p["mat"]["image"])
            mat = material("o%d_%d" % (node, k), tex, alpha=is_fol, lit=lit)
            uvb = np.stack([p["uv"][:, 0], 1.0 - p["uv"][:, 1]], axis=1)
            obs.append(mesh_object("orig%d_%d" % (node, k), to_bl(p["pos"]), uvb, p["idx"], mat))
    return obs


def view_camera(H, rmax, az_deg, aspect_tall=True):
    a = math.radians(az_deg)
    d_gl = np.array([[-math.sin(a), 0.0, -math.cos(a)]], dtype=np.float32)
    d = to_bl(d_gl)[0]
    scale = max(1.1 * H, (2.0 * rmax * 1.1) / (0.75 if aspect_tall else 1.0))
    centre = to_bl(np.array([[0.0, H * 0.5, 0.0]], dtype=np.float32))[0]
    return ortho_camera(centre, d, (0, 0, 1), scale, 0), scale


def panel(cfg, res, what, path, az=20.0, size=(480, 640)):
    clear_objects()
    reset_scene()
    setup_world(0.8, (0.62, 0.72, 0.9))
    add_sun()
    sp = cfg["species"]
    out = cfg["out"]
    bark_png = os.path.join(out, sp + "_bark.png")
    fol_png = os.path.join(out, sp + "_foliage.png")
    H, rmax = res["height"], res["rmax"]
    if cfg["kind"] == "grass":
        H = max(H, 0.01)
    if what == "original":
        original_objects(cfg)
        bpy.context.scene.cycles.samples = 12
    elif what in ("lod0", "lod1"):
        name = what if cfg["kind"] != "grass" else "tuft%d" % 2
        lod_objects(os.path.join(out, "%s_%s.nrm" % (sp, name)), bark_png, fol_png, True)
        if cfg["kind"] == "grass":
            for k in (0, 1, 3, 4):
                lod_objects(os.path.join(out, "%s_tuft%d.nrm" % (sp, k)), bark_png, fol_png, True, x_gl=(k - 2) * res["tufts"][k]["card_side_m"] * 1.0)
    elif what == "impostor":
        impostor_billboard(cfg, res, az)
    view_camera(H, rmax, az, size[1] > size[0])
    render_png(path, size[0], size[1])


def impostor_billboard(cfg, res, az):
    """Quad facing the camera at azimuth `az`, textured with the nearest of the 8 views of the impostor atlas (flat albedo)."""
    imp = res["impostor"]
    S = imp["size_m"]
    k = int(round(az / 45.0)) % 8
    cols, rows = imp["cols"], imp["rows"]
    r, c = divmod(k, cols)
    u0, u1 = c / cols, (c + 1) / cols
    v0, v1 = 1.0 - (r + 1) / rows, 1.0 - r / rows
    a = math.radians(az)
    right = np.array([math.cos(a), 0.0, -math.sin(a)])   # camera right in glTF space
    up = np.array([0.0, 1.0, 0.0])
    cen = np.array([0.0, S * 0.5 if imp["centre_y"] is None else imp["centre_y"], 0.0])
    pts = np.array([cen - right * S / 2 - up * S / 2, cen + right * S / 2 - up * S / 2, cen + right * S / 2 + up * S / 2, cen - right * S / 2 + up * S / 2], dtype=np.float32)
    uv = np.array([[u0, v0], [u1, v0], [u1, v1], [u0, v1]], dtype=np.float32)
    mat = material("imp", os.path.join(cfg["out"], cfg["species"] + "_impostor.png"), alpha=True, lit=False)
    mesh_object("imp", to_bl(pts), uv, np.array([[0, 1, 2], [0, 2, 3]], dtype=np.uint32), mat)


def stage_impostor(cfg):
    """Stage 2a (tree): 8 views of LOD0 (flat albedo, alpha, crown-depth AO) -> tiles; build_vegetation composes the atlas."""
    res = cfg["bake"]
    sp, out = cfg["species"], cfg["out"]
    tile_px = int(cfg.get("tile_px", TILE))
    H, rmax = res["height"], res["rmax"]
    S = max(H * 1.05, 2.0 * rmax * 1.05)
    tiles = os.path.join(out, "impostor_tiles")
    os.makedirs(tiles, exist_ok=True)
    clear_objects()
    reset_scene()
    setup_world(0.0)
    lod_objects(os.path.join(out, sp + "_lod0.nrm"), os.path.join(out, sp + "_bark.png"), os.path.join(out, sp + "_foliage.png"), False, crown_ao_min=0.48)
    paths = []
    for k in range(8):
        a = math.radians(k * 45.0)
        d = to_bl(np.array([[-math.sin(a), 0.0, -math.cos(a)]], dtype=np.float32))[0]
        centre = to_bl(np.array([[0.0, S * 0.5 if cfg["kind"] != "tree" else H * 0.5, 0.0]], dtype=np.float32))[0]
        cam = ortho_camera(centre, d, (0, 0, 1), S, tile_px)
        p = os.path.join(tiles, "view_%d.png" % k)
        render_png(p, tile_px, tile_px)
        bpy.data.objects.remove(cam, do_unlink=True)
        paths.append(p)
    with open(os.path.join(out, "impostor_result.json"), "w", encoding="utf-8") as fh:
        json.dump({"tiles": paths, "size_m": S, "centre_y": H * 0.5, "cols": 4, "rows": 2}, fh)


def stage_panels(cfg):
    res = cfg["bake"]
    out = cfg["out"]
    os.makedirs(cfg["previews"], exist_ok=True)
    size = (480, 640) if cfg["kind"] == "tree" else (480, 480)
    for what in ("original", "lod0", "lod1") + (("impostor",) if "impostor" in res else ()):
        p = os.path.join(cfg["previews"], "%s_panel_%s.png" % (cfg["species"], what))
        t0 = time.time()
        panel(cfg, res, what, p, size=size)
        log("panel", what, "%.1fs" % (time.time() - t0))


def stage_lineup(cfg):
    """cfg: items [{species,out,kind,height,rmax}], path, human box 1.8 m, width px. All LOD0 side by side on one scale."""
    clear_objects()
    reset_scene()
    setup_world(0.8, (0.62, 0.72, 0.9))
    add_sun()
    x = 0.0
    items = cfg["items"]
    hbox = bpy.data.meshes.new("human")
    hb = bpy.data.objects.new("human", hbox)
    bpy.context.scene.collection.objects.link(hb)
    import bmesh
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co.x *= 0.5
        v.co.y *= 0.3
        v.co.z = (v.co.z + 0.5) * 1.8
    bm.to_mesh(hbox)
    bm.free()
    mat = bpy.data.materials.new("h")
    mat.use_nodes = True
    mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.85, 0.2, 0.15, 1)
    hbox.materials.append(mat)
    hb.location = (0.0, 0.0, 0.0)
    x = 0.8
    xs = []
    for it in items:
        r = max(it["rmax"], 0.12)
        x += r
        xs.append(x)
        sp, out = it["species"], it["out"]
        name = "lod0" if it["kind"] != "grass" else "tuft2"
        lod_objects(os.path.join(out, "%s_%s.nrm" % (sp, name)), os.path.join(out, sp + "_bark.png"), os.path.join(out, sp + "_foliage.png"), True, x_gl=x)
        x += r + max(0.15, r * 0.15)
    top = max(cfg["max_height"], 1.8)
    total = x + 0.5
    W, Hpx = cfg["size"]
    scale = max(top * 1.08 * (W / Hpx), total * 1.0)
    centre = np.array([total / 2 - 0.4, -10.0, scale * Hpx / W / 2 - 0.05], dtype=np.float64)  # Blender space: x, y(depth), z(up)
    cam = ortho_camera(centre, (0, 1, 0), (0, 0, 1), scale, 0)
    render_png(cfg["path"], W, Hpx)
    with open(cfg["path"] + ".json", "w", encoding="utf-8") as fh:
        json.dump({"x_centres_m": xs, "scale_m": scale, "species": [i["species"] for i in items]}, fh)


def main():
    argv = sys.argv
    cfg_path = argv[argv.index("--") + 1]
    with open(cfg_path, "r", encoding="utf-8") as fh:
        cfg = json.load(fh)
    stage = cfg["stage"]
    log("stage", stage, cfg.get("species", ""))
    {"bake": stage_bake, "impostor": stage_impostor, "panels": stage_panels, "lineup": stage_lineup}[stage](cfg)


if __name__ == "__main__":
    main()
