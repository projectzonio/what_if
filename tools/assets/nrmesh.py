#!/usr/bin/env python
"""Reader/writer for the NightRacer runtime mesh format nightracer.mesh.v1 (RG-191, ADR-039).

Spec: .planning/race-game/docs/nightracer-mesh-v1.md. Stdlib only (struct + array); little-endian on disk.
CLI: python -X utf8 tools/assets/nrmesh.py info <file.nrm>      prints counts, bounds, triangles per submesh (exit 0 valid, 1 invalid).
Python API: Mesh, write(path, mesh), read(path), tri_count(path).
"""
import os
import struct
import sys
from array import array

MAGIC = b"NRM1"
VERSION = 1
HEADER = struct.Struct("<4sIIII6fI")   # magic, version, vertex_count, index_count, submesh_count, bounds min xyz, max xyz, flags
SUBMESH = struct.Struct("<III")        # index_start, index_count, material_slot
VERTEX_BYTES = 36                      # f3 position, f3 normal, f2 uv, u8x4 colour
FLAG_WIND_IN_ALPHA = 1
SLOT_BARK, SLOT_FOLIAGE, SLOT_CARD = 0, 1, 2
SLOT_NAMES = {SLOT_BARK: "bark", SLOT_FOLIAGE: "foliage", SLOT_CARD: "card"}
MAX_VERTICES = 1 << 24


class FormatError(Exception):
    pass


class Mesh:
    """positions/normals: flat float lists (3 per vertex), uvs: flat (2 per vertex), colors: flat ints 0..255 (4 per vertex, alpha = wind weight),
    indices: flat int list (3 per triangle), submeshes: list of (index_start, index_count, material_slot)."""

    def __init__(self, positions=None, normals=None, uvs=None, colors=None, indices=None, submeshes=None, flags=FLAG_WIND_IN_ALPHA):
        self.positions = list(positions or [])
        self.normals = list(normals or [])
        self.uvs = list(uvs or [])
        self.colors = list(colors or [])
        self.indices = list(indices or [])
        self.submeshes = list(submeshes or [])
        self.flags = flags

    @property
    def vertex_count(self):
        return len(self.positions) // 3

    def tris_in_slot(self, slot):
        return sum(c for _, c, s in self.submeshes if s == slot) // 3

    @property
    def tri_count(self):
        return len(self.indices) // 3

    def bounds(self):
        if not self.positions:
            return (0.0,) * 6
        xs, ys, zs = self.positions[0::3], self.positions[1::3], self.positions[2::3]
        return (min(xs), min(ys), min(zs), max(xs), max(ys), max(zs))

    def validate(self):
        n = self.vertex_count
        if len(self.positions) % 3 or len(self.normals) != 3 * n or len(self.uvs) != 2 * n or len(self.colors) != 4 * n:
            raise FormatError("attribute array lengths do not match the vertex count")
        if n > MAX_VERTICES:
            raise FormatError("too many vertices")
        if len(self.indices) % 3:
            raise FormatError("index count is not a multiple of 3")
        if self.indices and (min(self.indices) < 0 or max(self.indices) >= n):
            raise FormatError("index out of range")
        if any(not 0 <= c <= 255 for c in self.colors):
            raise FormatError("colour component outside 0..255")
        end = 0
        for start, count, slot in self.submeshes:
            if start != end or count % 3 or slot not in SLOT_NAMES:
                raise FormatError("submeshes must tile the index buffer in order, whole triangles, slot 0..2")
            end = start + count
        if end != len(self.indices):
            raise FormatError("submeshes do not cover the whole index buffer")


def _le(arr):
    if sys.byteorder == "big":
        arr.byteswap()
    return arr


def write(path, mesh):
    mesh.validate()
    n = mesh.vertex_count
    b = mesh.bounds()
    out = bytearray()
    out += HEADER.pack(MAGIC, VERSION, n, len(mesh.indices), len(mesh.submeshes), *b, mesh.flags)
    for s in mesh.submeshes:
        out += SUBMESH.pack(*s)
    for i in range(n):
        out += struct.pack("<3f3f2f4B", *mesh.positions[3 * i:3 * i + 3], *mesh.normals[3 * i:3 * i + 3],
                           *mesh.uvs[2 * i:2 * i + 2], *mesh.colors[4 * i:4 * i + 4])
    out += _le(array("I", mesh.indices)).tobytes() if array("I").itemsize == 4 else struct.pack("<%dI" % len(mesh.indices), *mesh.indices)
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    with open(path, "wb") as fh:
        fh.write(out)


def read(path):
    with open(path, "rb") as fh:
        data = fh.read()
    if len(data) < HEADER.size:
        raise FormatError("file shorter than the header")
    magic, version, n, ni, ns, x0, y0, z0, x1, y1, z1, flags = HEADER.unpack_from(data, 0)
    if magic != MAGIC:
        raise FormatError("bad magic")
    if version != VERSION:
        raise FormatError("unsupported version %d" % version)
    if n > MAX_VERTICES or ni % 3:
        raise FormatError("implausible counts")
    want = HEADER.size + ns * SUBMESH.size + n * VERTEX_BYTES + ni * 4
    if len(data) != want:
        raise FormatError("file size %d != expected %d" % (len(data), want))
    off = HEADER.size
    subs = [SUBMESH.unpack_from(data, off + i * SUBMESH.size) for i in range(ns)]
    off += ns * SUBMESH.size
    m = Mesh(flags=flags)
    for i in range(n):
        v = struct.unpack_from("<3f3f2f4B", data, off + i * VERTEX_BYTES)
        m.positions.extend(v[0:3])
        m.normals.extend(v[3:6])
        m.uvs.extend(v[6:8])
        m.colors.extend(v[8:12])
    off += n * VERTEX_BYTES
    m.indices = list(struct.unpack_from("<%dI" % ni, data, off))
    m.submeshes = subs
    m.validate()
    m.header_bounds = (x0, y0, z0, x1, y1, z1)
    return m


def tri_count(path):
    """Triangles of a file without decoding the vertices (header + size check only)."""
    with open(path, "rb") as fh:
        head = fh.read(HEADER.size)
    if len(head) < HEADER.size or head[:4] != MAGIC:
        raise FormatError("not an NRM1 file")
    _, _, n, ni, ns = struct.unpack_from("<4sIIII", head, 0)
    if os.path.getsize(path) != HEADER.size + ns * SUBMESH.size + n * VERTEX_BYTES + ni * 4:
        raise FormatError("file size does not match the header")
    return ni // 3


def _to_u8(v):
    if v <= 0.0:
        return 0
    if v >= 1.0:
        return 255
    return int(round(v * 255.0))


def pack_rgba8_channels(r_vals, g_vals, b_vals, a_vals):
    """Pack per-vertex float [0,1] channels (branch_growth_order, cluster_random_phase, crown_ao, wind_weight) into flat RGBA8 list."""
    out = []
    for r, g, b, a in zip(r_vals, g_vals, b_vals, a_vals):
        out.extend((_to_u8(r), _to_u8(g), _to_u8(b), _to_u8(a)))
    return out


def unpack_rgba8_channels(colors):
    """Unpack flat RGBA8 vertex colors into 4 float [0,1] lists (r, g, b, a)."""
    return (
        [c / 255.0 for c in colors[0::4]],
        [c / 255.0 for c in colors[1::4]],
        [c / 255.0 for c in colors[2::4]],
        [c / 255.0 for c in colors[3::4]],
    )


def validate_file(path):
    """Read and validate an NRM1 file, returning a summary dict or raising FormatError."""
    m = read(path)
    return {
        "vertices": m.vertex_count,
        "tris": m.tri_count,
        "submeshes": [(s, c // 3, slot) for s, c, slot in m.submeshes],
        "bounds": m.bounds(),
        "flags": m.flags,
    }


def main(argv):
    if len(argv) != 3 or argv[1] != "info":
        print("usage: nrmesh.py info <file.nrm>", file=sys.stderr)
        return 1
    try:
        m = read(argv[2])
    except (FormatError, OSError, struct.error) as e:
        print("INVALID %s: %s" % (argv[2], e))
        return 1
    print("OK %s: %d vertices, %d tris, bounds %s, flags %d" % (argv[2], m.vertex_count, m.tri_count, ["%.3f" % x for x in m.bounds()], m.flags))
    for s, c, slot in m.submeshes:
        print("  submesh slot %d (%s): start %d, %d tris" % (slot, SLOT_NAMES[slot], s, c // 3))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
