"""Tests for nrmesh.py (RG-191). Run: python -X utf8 tools/assets/test_nrmesh.py  (stdlib unittest, synthetic data only)."""
import os
import struct
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nrmesh  # noqa: E402


def sample():
    pos = [0, 0, 0, 1, 0, 0, 0, 2, 0, 1, 2, 0.5, 0, 0, 3]
    nor = [0, 0, 1] * 5
    uv = [0, 0, 1, 0, 0, 1, 1, 1, 0.5, 0.5]
    col = [255, 255, 255, 0, 200, 100, 50, 64, 1, 2, 3, 128, 9, 8, 7, 255, 0, 0, 0, 10]
    idx = [0, 1, 2, 2, 1, 3, 0, 3, 4]
    return nrmesh.Mesh(pos, nor, uv, col, idx, [(0, 6, nrmesh.SLOT_BARK), (6, 3, nrmesh.SLOT_FOLIAGE)])


class NrMeshTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp(prefix="nrmesh-test-")
        self.path = os.path.join(self.dir, "t.nrm")

    def test_roundtrip(self):
        m = sample()
        nrmesh.write(self.path, m)
        r = nrmesh.read(self.path)
        self.assertEqual(r.indices, m.indices)
        self.assertEqual(r.submeshes, m.submeshes)
        self.assertEqual(r.colors, m.colors)
        for a, b in zip(r.positions + r.normals + r.uvs, m.positions + m.normals + m.uvs):
            self.assertAlmostEqual(a, b, places=6)
        self.assertEqual(r.tri_count, 3)
        self.assertEqual(nrmesh.tri_count(self.path), 3)
        self.assertEqual(r.tris_in_slot(nrmesh.SLOT_BARK), 2)
        self.assertEqual(r.header_bounds, (0.0, 0.0, 0.0, 1.0, 2.0, 3.0))

    def test_file_layout_is_little_endian_and_exact(self):
        nrmesh.write(self.path, sample())
        raw = open(self.path, "rb").read()
        self.assertEqual(raw[:4], b"NRM1")
        self.assertEqual(struct.unpack_from("<I", raw, 4)[0], 1)
        self.assertEqual(len(raw), 48 + 2 * 12 + 5 * 36 + 9 * 4)
        # first vertex starts after header + submesh table; its colour alpha (wind) is byte 35
        self.assertEqual(raw[48 + 24 + 35], 0)

    def test_rejects_bad_files(self):
        nrmesh.write(self.path, sample())
        raw = open(self.path, "rb").read()
        for name, data in (("magic", b"XXXX" + raw[4:]), ("truncated", raw[:-4]), ("version", raw[:4] + struct.pack("<I", 9) + raw[8:]), ("empty", b"")):
            with open(self.path, "wb") as fh:
                fh.write(data)
            with self.assertRaises(nrmesh.FormatError, msg=name):
                nrmesh.read(self.path)

    def test_validate_catches_bad_meshes(self):
        m = sample()
        m.indices[-1] = 99
        with self.assertRaises(nrmesh.FormatError):
            m.validate()
        m = sample()
        m.submeshes = [(0, 6, 0)]
        with self.assertRaises(nrmesh.FormatError):
            m.validate()
        m = sample()
        m.colors[0] = 300
        with self.assertRaises(nrmesh.FormatError):
            m.validate()

    def test_cli_info(self):
        nrmesh.write(self.path, sample())
        self.assertEqual(nrmesh.main(["nrmesh.py", "info", self.path]), 0)
        self.assertEqual(nrmesh.main(["nrmesh.py", "info", os.path.join(self.dir, "missing.nrm")]), 1)


if __name__ == "__main__":
    unittest.main()
