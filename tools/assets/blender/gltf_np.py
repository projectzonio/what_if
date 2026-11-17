"""Minimal glTF 2.0 reader on numpy (RG-191): positions/normals/uvs/indices per primitive straight from the .bin, no bpy import step.

Used inside Blender's Python (numpy ships with it). Only what Poly Haven's exports use: one buffer, float vec attributes, u16/u32 indices,
node translation, KHR_texture_transform offset/scale on baseColorTexture. Nothing is executed from the files; the glTF is plain JSON.
"""
import json
import os

import numpy as np

_CT = {5121: np.uint8, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
_NC = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}


class Gltf:
    def __init__(self, gltf_path):
        self.dir = os.path.dirname(gltf_path)
        with open(gltf_path, "r", encoding="utf-8") as fh:
            self.j = json.load(fh)
        uri = self.j["buffers"][0]["uri"]
        self.buf = np.memmap(os.path.join(self.dir, uri), dtype=np.uint8, mode="r")

    def accessor(self, idx):
        a = self.j["accessors"][idx]
        bv = self.j["bufferViews"][a["bufferView"]]
        nc = _NC[a["type"]]
        dt = np.dtype(_CT[a["componentType"]])
        off = bv.get("byteOffset", 0) + a.get("byteOffset", 0)
        stride = bv.get("byteStride", nc * dt.itemsize)
        count = a["count"]
        if stride == nc * dt.itemsize:
            arr = np.frombuffer(self.buf, dtype=dt, count=count * nc, offset=off).reshape(count, nc)
        else:
            raw = np.frombuffer(self.buf, dtype=np.uint8, count=count * stride, offset=off).reshape(count, stride)
            arr = raw[:, :nc * dt.itemsize].copy().view(dt).reshape(count, nc)
        return arr[:, 0] if nc == 1 else arr

    def material(self, i):
        m = self.j["materials"][i]
        tex = m["pbrMetallicRoughness"].get("baseColorTexture", {})
        img = None
        if "index" in tex:
            img = self.j["images"][self.j["textures"][tex["index"]]["source"]]["uri"]
        tt = tex.get("extensions", {}).get("KHR_texture_transform", {})
        return {"name": m["name"], "alphaMode": m.get("alphaMode", "OPAQUE"), "image": img, "texCoord": tex.get("texCoord", 0),
                "uv_offset": tt.get("offset", [0.0, 0.0]), "uv_scale": tt.get("scale", [1.0, 1.0])}

    def node_primitives(self, node_index):
        """Yield dict per primitive of the node's mesh: material info + arrays (positions shifted by node translation)."""
        n = self.j["nodes"][node_index]
        t = np.array(n.get("translation", [0, 0, 0]), dtype=np.float32)
        for p in self.j["meshes"][n["mesh"]]["primitives"]:
            at = p["attributes"]
            mat = self.material(p["material"])
            tc = "TEXCOORD_%d" % mat["texCoord"]
            uv = self.accessor(at[tc if tc in at else "TEXCOORD_0"]).astype(np.float32)
            uv = uv * np.array(mat["uv_scale"], dtype=np.float32) + np.array(mat["uv_offset"], dtype=np.float32)
            yield {"mat": mat, "pos": self.accessor(at["POSITION"]) + t, "nor": self.accessor(at["NORMAL"]),
                   "uv": uv, "idx": self.accessor(p["indices"]).astype(np.uint32).reshape(-1, 3)}

    def node_tris(self, node_index):
        n = self.j["nodes"][node_index]
        return sum(self.j["accessors"][p["indices"]]["count"] // 3 for p in self.j["meshes"][n["mesh"]]["primitives"])

    def largest_node(self):
        """Node (scene order) whose mesh has the most triangles: the richest variant of a/b/c/d plants."""
        nodes = [i for i, n in enumerate(self.j["nodes"]) if "mesh" in n]
        return max(nodes, key=lambda i: (self.node_tris(i), -i))
