"""Tests for brief-graph-check.py (RG-121). Run: python -X utf8 tools/knowledge/test_brief_graph_check.py"""
import importlib.util, os, sys, tempfile, unittest

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("bgc", os.path.join(HERE, "brief-graph-check.py"))
bgc = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bgc)

BRIEF = """# T
### Exact write ownership (draft)
- New or owned: `Assets/Scripts/Streaming/WorldGenSectorSource.cs`, `wiki/**`, `agent_pool/shared/manual-tests/RG-1.json`
- `src/WhatIf.WorldGen/**`
- `tools/nothing/here.py` (new)
- Also allowed: `tools/worldgen/render_net.py`
- worker evidence: `agent_pool/agents/claude/{outbox,logs}/**`

Read-only:
- `src/What If.Nitro/**`
- everything else
"""


class T(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        os.makedirs(os.path.join(HERE, "..", "..", "artifacts", "tmp"), exist_ok=True)

    def brief(self):
        f = tempfile.NamedTemporaryFile("w", suffix=".md", delete=False, encoding="utf-8", dir=os.path.join(HERE, "..", "..", "artifacts", "tmp"))
        f.write(BRIEF)
        f.close()
        self.addCleanup(os.unlink, f.name)
        return f.name

    def test_heading_prefix_and_globs_and_plain_paths(self):
        owned = bgc.parse_ownership(self.brief(), False)
        self.assertIn("Assets/Scripts/Streaming/WorldGenSectorSource.cs", owned)
        self.assertIn("wiki/**", owned)
        self.assertIn("src/WhatIf.WorldGen/**", owned)       # plain bullet, no backticks mixed in
        self.assertIn("tools/worldgen/render_net.py", owned)     # 'Also allowed' counts as owned
        self.assertNotIn("src/What If.Nitro/**", owned)       # read-only block skipped
        self.assertTrue(any(o.startswith("agent_pool/agents/claude") for o in owned))

    def test_read_only_included_with_all(self):
        self.assertIn("src/What If.Nitro/**", bgc.parse_ownership(self.brief(), True))

    def test_covers_boundary(self):
        self.assertTrue(bgc.covers("src/WhatIf.WorldGen/", "src/WhatIf.WorldGen/Generator.cs", False))
        self.assertFalse(bgc.covers("tools/review", "tools/review-extra/x.py", False))
        self.assertTrue(bgc.covers("a/b/WorldGen.cs", "a/b/WorldGen", False))   # glob stem WorldGen*.cs

    def test_missing_is_reported(self):
        import subprocess
        out = subprocess.run([sys.executable, "-X", "utf8", os.path.join(HERE, "brief-graph-check.py"), self.brief(), "--strict"],
                             capture_output=True, text=True, encoding="utf-8")
        self.assertEqual(out.returncode, 1)
        self.assertIn("MISSING", out.stdout)
        self.assertIn("`tools/nothing/here.py`", out.stdout)

    def _fixture_brief(self, body):
        f = tempfile.NamedTemporaryFile("w", suffix=".md", delete=False, encoding="utf-8", dir=os.path.join(HERE, "..", "..", "artifacts", "tmp"))
        f.write(body)
        f.close()
        self.addCleanup(os.unlink, f.name)
        return f.name

    def test_impact_fixture_callers_reviews_followups_and_determinism(self):
        fix = os.path.join(HERE, "fixtures", "impact")
        brief = self._fixture_brief("# T\n### Exact write ownership\n- New or owned: `src/Core/**`\n- Read-only: `src/External/**`\n")
        tracked = ["src/Core/OwnedService.cs", "src/Core/OwnedHelper.cs", "src/External/CallerA.cs", "src/External/CallerB.cs"]
        kw = dict(
            root=fix,
            tracked=tracked,
            graph_path=os.path.join(fix, "code-graph.json"),
            reviews_dir=os.path.join(fix, "reviews"),
            followups_path=os.path.join(fix, "follow-ups.md"),
        )
        out1 = bgc.build_impact_section(brief, **kw)
        out2 = bgc.build_impact_section(brief, **kw)
        self.assertEqual(out1, out2)
        self.assertIn("`src/External/CallerA.cs:12` (2 hran", out1)
        self.assertIn("`src/External/CallerB.cs:25` (1 hran", out1)
        self.assertIn("`src/External/CallerWithUsing.cs:6` (1 hran", out1)
        self.assertNotIn("CallerWithoutUsing.cs", out1)
        self.assertNotIn("BclGetStringCaller.cs", out1)
        self.assertIn("2 souborů se shodou jména (víceznačné, nevypsáno).", out1)
        self.assertLess(out1.index("CallerA.cs"), out1.index("CallerB.cs"))
        self.assertNotIn("OwnedHelper.cs", out1)
        self.assertIn("lexikální", out1)
        self.assertIn("WI-901", out1)
        self.assertNotIn("WI-902", out1)
        self.assertIn("open thread-safety issue", out1)
        self.assertNotIn("already fixed earlier", out1)
        self.assertNotIn("STALE", out1)
        self.assertNotIn("MISSING", out1)

    def test_impact_missing_and_stale_code_graph(self):
        fix = os.path.join(HERE, "fixtures", "impact")
        brief = self._fixture_brief("# T\n### Exact write ownership\n- New or owned: `src/Core/OwnedService.cs`\n")
        tracked = ["src/Core/OwnedService.cs"]
        missing_out = bgc.build_impact_section(
            brief, root=fix, tracked=tracked,
            graph_path=os.path.join(fix, "does-not-exist.json"),
            reviews_dir=os.path.join(fix, "reviews"),
            followups_path=os.path.join(fix, "follow-ups.md"),
        )
        self.assertIn("MISSING", missing_out)

        # Stale graph: point root to an empty temp dir so OwnedService.cs on disk is missing/changed
        with tempfile.TemporaryDirectory(dir=os.path.join(HERE, "..", "..", "artifacts", "tmp")) as empty_root:
            stale_out = bgc.build_impact_section(
                brief, root=empty_root, tracked=tracked,
                graph_path=os.path.join(fix, "code-graph.json"),
                reviews_dir=os.path.join(fix, "reviews"),
                followups_path=os.path.join(fix, "follow-ups.md"),
            )
            self.assertIn("STALE", stale_out)

    def test_impact_non_cs_and_limit(self):
        fix = os.path.join(HERE, "fixtures", "impact")
        brief = self._fixture_brief("# T\n### Exact write ownership\n- New or owned: `tools/review/make-prompt.py`\n")
        out = bgc.build_impact_section(
            brief, root=fix, tracked=["tools/review/make-prompt.py"],
            graph_path=os.path.join(fix, "code-graph.json"),
            reviews_dir=os.path.join(fix, "reviews"),
            followups_path=os.path.join(fix, "follow-ups.md"),
        )
        self.assertIn("neexistuje", out)

        # Limit <= 15 callers
        with tempfile.TemporaryDirectory(dir=os.path.join(HERE, "..", "..", "artifacts", "tmp")) as td:
            os.makedirs(os.path.join(td, "src", "Ext"), exist_ok=True)
            for i in range(20):
                with open(os.path.join(td, "src", "Ext", f"C{i:02d}.cs"), "w", encoding="utf-8") as fh:
                    fh.write("using Fixtures.Core;\nclass C { void M() { S.Run(); } }\n")
            many_edges = [
                {"from": f"src/Ext/C{i:02d}.cs#m", "toName": "Run", "type": "call", "file": f"src/Ext/C{i:02d}.cs", "line": i + 1, "to": ["id1"]}
                for i in range(20)
            ]
            fake_graph = {
                "files": {},
                "symbols": [{"id": "id1", "kind": "method", "name": "Run", "qname": "Fixtures.Core.S.Run", "file": "src/Core/OwnedService.cs"}],
                "edges": many_edges,
            }
            callers, total = bgc.find_cs_callers(fake_graph, {"src/Core/OwnedService.cs"}, root=td)
            self.assertEqual(total, 20)
            self.assertEqual(len(callers), 15)

    def test_ambiguous_namespace_and_no_namespace_rules(self):
        with tempfile.TemporaryDirectory(dir=os.path.join(HERE, "..", "..", "artifacts", "tmp")) as td:
            os.makedirs(os.path.join(td, "src", "Core"), exist_ok=True)
            os.makedirs(os.path.join(td, "src", "Ext"), exist_ok=True)
            with open(os.path.join(td, "src", "Ext", "Qualified.cs"), "w", encoding="utf-8") as fh:
                fh.write("class Q { void M() { Alpha.Beta.Owned.Ping(); } }\n")
            with open(os.path.join(td, "src", "Ext", "SameNs.cs"), "w", encoding="utf-8") as fh:
                fh.write("namespace Alpha.Beta {\n class S { void M() { Owned.Ping(); } }\n}\n")
            with open(os.path.join(td, "src", "Ext", "NoRef.cs"), "w", encoding="utf-8") as fh:
                fh.write("using Other.Ns;\nclass N { void M() { Ping(); } }\n")
            with open(os.path.join(td, "src", "Ext", "BclGetString.cs"), "w", encoding="utf-8") as fh:
                fh.write("using System.Text;\nclass B { string M(byte[] d) => Encoding.UTF8.GetString(d); }\n")
            with open(os.path.join(td, "src", "Ext", "NoNsAmbig.cs"), "w", encoding="utf-8") as fh:
                fh.write("namespace Alpha.Beta {\n class C { void M() { Program.Check(); } }\n}\n")
            with open(os.path.join(td, "src", "Ext", "NoNsDiffProj.cs"), "w", encoding="utf-8") as fh:
                fh.write("class D { void M() { Program.Check(); } }\n")
            with open(os.path.join(td, "src", "Core", "NoNsSameProj.cs"), "w", encoding="utf-8") as fh:
                fh.write("class P { void M() { Program.Check(); } }\n")
            graph = {
                "files": {},
                "symbols": [
                    {"id": "own_type", "kind": "class", "name": "Owned", "qname": "Alpha.Beta.Owned", "file": "src/Core/Owned.cs"},
                    {"id": "own_ping", "kind": "method", "name": "Ping", "qname": "Alpha.Beta.Owned.Ping", "file": "src/Core/Owned.cs"},
                    {"id": "own_getstr", "kind": "method", "name": "GetString", "qname": "Alpha.Beta.Owned.GetString", "file": "src/Core/Owned.cs"},
                    {"id": "ext_ping", "kind": "method", "name": "Ping", "qname": "Other.Ns.Other.Ping", "file": "src/Ext/Other.cs"},
                    {"id": "own_nons", "kind": "method", "name": "Check", "qname": "Program.Check", "file": "src/Core/Program.cs"},
                    {"id": "ext_nons", "kind": "method", "name": "Check", "qname": "Program.Check", "file": "src/Ext/Program.cs"},
                ],
                "edges": [
                    {"from": "q", "toName": "Ping", "type": "call", "file": "src/Ext/Qualified.cs", "line": 1, "to": ["own_ping", "ext_ping"]},
                    {"from": "s", "toName": "Ping", "type": "call", "file": "src/Ext/SameNs.cs", "line": 2, "to": ["own_ping", "ext_ping"]},
                    {"from": "n", "toName": "Ping", "type": "call", "file": "src/Ext/NoRef.cs", "line": 2, "to": ["own_ping", "ext_ping"]},
                    {"from": "b", "toName": "GetString", "type": "call", "file": "src/Ext/BclGetString.cs", "line": 2, "to": ["own_getstr"]},
                    {"from": "c", "toName": "Check", "type": "call", "file": "src/Ext/NoNsAmbig.cs", "line": 2, "to": ["own_nons", "ext_nons"]},
                    {"from": "d", "toName": "Check", "type": "call", "file": "src/Ext/NoNsDiffProj.cs", "line": 1, "to": ["own_nons"]},
                    {"from": "p", "toName": "Check", "type": "call", "file": "src/Core/NoNsSameProj.cs", "line": 1, "to": ["own_nons"]},
                ],
            }
            callers, total, ambig = bgc.find_cs_callers(
                graph, {"src/Core/Owned.cs", "src/Core/Program.cs"}, root=td, return_ambiguous=True
            )
            files = [c[0] for c in callers]
            self.assertEqual(total, 3)
            self.assertEqual(sorted(files), ["src/Core/NoNsSameProj.cs", "src/Ext/Qualified.cs", "src/Ext/SameNs.cs"])
            self.assertNotIn("src/Ext/BclGetString.cs", files)
            self.assertNotIn("src/Ext/NoNsDiffProj.cs", files)
            self.assertEqual(ambig, 4)


if __name__ == "__main__":
    unittest.main()
