"""Tests for fetch_model.py against a local http.server stub only (RG-191). No real network access.
Run: python -X utf8 tools/assets/test_fetch_model.py"""
import hashlib
import http.server
import json
import os
import shutil
import sys
import tempfile
import threading
import unittest
import warnings

warnings.simplefilter("ignore", ResourceWarning)
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fetch_model as fm  # noqa: E402
import fetch_texture as ft  # noqa: E402

BIN = bytes(range(256)) * 40


class Stub(http.server.BaseHTTPRequestHandler):
    routes = {}
    agents = []

    def log_message(self, *a):
        pass

    def do_GET(self):
        Stub.agents.append(self.headers.get("User-Agent"))
        r = Stub.routes.get(self.path)
        if r is None:
            self.send_response(404)
            self.end_headers()
        elif isinstance(r, tuple):
            self.send_response(302)
            self.send_header("Location", r[0])
            self.end_headers()
        else:
            self.send_response(200)
            self.send_header("Content-Length", str(len(r)))
            self.end_headers()
            self.wfile.write(r)


def gltf_bytes():
    g = {"asset": {"version": "2.0"}, "buffers": [{"uri": "fix.bin", "byteLength": len(BIN)}],
         "accessors": [{"count": 12, "componentType": 5126, "type": "VEC3"}, {"count": 6, "componentType": 5125, "type": "SCALAR"}],
         "meshes": [{"primitives": [{"attributes": {"POSITION": 0}, "indices": 1, "material": 0}]}],
         "nodes": [{"mesh": 0}, {"mesh": 0}], "materials": [{"name": "m"}]}
    return json.dumps(g).encode()


class FetchModelTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.srv = http.server.HTTPServer(("127.0.0.1", 0), Stub)
        cls.port = cls.srv.server_address[1]
        threading.Thread(target=cls.srv.serve_forever, daemon=True).start()
        cls.policy = ft.Policy(hosts=("127.0.0.1",), https_only=False)

    @classmethod
    def tearDownClass(cls):
        cls.srv.shutdown()
        cls.srv.server_close()

    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        Stub.routes = {"/fix.bin": BIN, "/fix_1k.gltf": gltf_bytes(), "/redir": ("http://evil.example/fix.bin",)}
        Stub.agents = []

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def url(self, p):
        return "http://127.0.0.1:%d%s" % (self.port, p)

    def test_default_policy_allows_api_and_cdn_only(self):
        for u in ("https://api.polyhaven.com/files/x", "https://dl.polyhaven.org/file/a", "https://polyhaven.com/license"):
            ft.DEFAULT_POLICY.check(u)
        for u in ("http://api.polyhaven.com/files/x", "https://evil.example/x", "https://api.polyhaven.com.evil.example/x"):
            with self.assertRaises(ft.FetchError):
                ft.DEFAULT_POLICY.check(u)

    def test_stream_hashes_and_caps(self):
        dest = os.path.join(self.tmp, "a", "fix.bin")
        digest, n = fm.stream_to_file(self.url("/fix.bin"), dest, len(BIN), self.policy)
        self.assertEqual((digest, n), (hashlib.sha256(BIN).hexdigest(), len(BIN)))
        self.assertTrue(os.path.isfile(dest))
        small = os.path.join(self.tmp, "b", "fix.bin")
        with self.assertRaises(ft.FetchError):
            fm.stream_to_file(self.url("/fix.bin"), small, len(BIN) - 1, self.policy)
        self.assertFalse(os.path.exists(small) or os.path.exists(small + ".part"))
        self.assertTrue(all(a and a.startswith("NightRacer-model-fetch") for a in Stub.agents))

    def test_redirect_to_unlisted_host_is_refused(self):
        with self.assertRaises(ft.FetchError):
            fm.stream_to_file(self.url("/redir"), os.path.join(self.tmp, "x.bin"), 1 << 20, self.policy)

    def test_pick_files_takes_gltf_bin_diffuse_alpha_only(self):
        inc = {"fix.bin": {"url": "https://dl.polyhaven.org/a/fix.bin", "size": 5},
               "textures/fix_diff_1k.jpg": {"url": "https://dl.polyhaven.org/a/fix_diff_1k.jpg", "size": 6},
               "textures/fix_nor_gl_1k.jpg": {"url": "https://dl.polyhaven.org/a/fix_nor_gl_1k.jpg", "size": 7},
               "textures/fix_arm_1k.jpg": {"url": "https://dl.polyhaven.org/a/fix_arm_1k.jpg", "size": 8}}
        files = {"gltf": {"1k": {"gltf": {"url": "https://dl.polyhaven.org/a/fix_1k.gltf", "size": 4, "include": inc}}},
                 "Alpha": {"1k": {"png": {"url": "https://dl.polyhaven.org/a/fix_alpha_1k.png", "size": 9}}},
                 "twig_alpha": {"1k": {"png": {"url": "https://dl.polyhaven.org/b/fix_twig_alpha_1k.png", "size": 3}}}, "blend": {}}
        picks = fm.pick_files(files, "1k")
        self.assertEqual(sorted(p["role"] for p in picks), ["albedo-tex", "alpha-tex", "alpha-tex", "buffer", "model"])
        self.assertFalse(any("nor_gl" in p["path"] or "arm" in p["path"] for p in picks))
        self.assertTrue(all(p["path"].startswith("files/") for p in picks))

    def test_triangle_count_counts_node_uses(self):
        p = os.path.join(self.tmp, "t.gltf")
        open(p, "wb").write(gltf_bytes())
        tris, _ = fm._tri_count_from_gltf(p)
        self.assertEqual(tris, 2 * 2)  # 6 indices = 2 triangles, mesh used by 2 nodes

    def test_fetch_asset_verifies_and_never_overwrites(self):
        folder = os.path.join(self.tmp, "polyhaven-fix")
        os.makedirs(os.path.join(folder, "files"))
        good = hashlib.sha256(BIN).hexdigest()
        m = {"files": [{"path": "files/fix.bin", "sha256": good, "bytes": len(BIN), "url": self.url("/fix.bin")}]}
        json.dump(m, open(os.path.join(folder, "manifest.json"), "w"))
        ok, fails = fm.fetch_asset(folder, self.policy, log=lambda *a: None)
        self.assertTrue(ok, fails)
        ok, _ = fm.fetch_asset(folder, self.policy, log=lambda *a: None)  # second call: file present and verified
        self.assertTrue(ok)
        open(os.path.join(folder, "files", "fix.bin"), "wb").write(b"tampered")
        ok, fails = fm.fetch_asset(folder, self.policy, log=lambda *a: None)
        self.assertFalse(ok)
        self.assertEqual(open(os.path.join(folder, "files", "fix.bin"), "rb").read(), b"tampered")  # not overwritten
        m["files"][0]["sha256"] = "1" * 63 + "2"
        os.remove(os.path.join(folder, "files", "fix.bin"))
        json.dump(m, open(os.path.join(folder, "manifest.json"), "w"))
        ok, fails = fm.fetch_asset(folder, self.policy, log=lambda *a: None)
        self.assertFalse(ok)
        self.assertFalse(os.path.exists(os.path.join(folder, "files", "fix.bin")))  # mismatch discarded

    def test_path_escape_and_bad_id(self):
        folder = os.path.join(self.tmp, "polyhaven-fix")
        os.makedirs(os.path.join(folder, "files"))
        m = {"files": [{"path": "files/../../x.bin", "sha256": "a" * 64, "bytes": 1, "url": self.url("/fix.bin")}]}
        json.dump(m, open(os.path.join(folder, "manifest.json"), "w"))
        ok, fails = fm.fetch_asset(folder, self.policy, log=lambda *a: None)
        self.assertFalse(ok)
        with self.assertRaises(ft.FetchError):
            fm.pin("../evil", self.tmp, "1k", self.policy)


if __name__ == "__main__":
    unittest.main()
