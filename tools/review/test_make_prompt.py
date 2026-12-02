"""Tests for make-prompt.py impact injection (WI-069). Run: python -X utf8 -I tools/review/test_make_prompt.py"""
import importlib.util
import json
import os
import pathlib
import shutil
import tempfile
import unittest

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parents[1]
FIXTURES = ROOT / "tools" / "knowledge" / "fixtures" / "impact"

spec = importlib.util.spec_from_file_location("make_prompt", HERE / "make-prompt.py")
mp = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mp)


class TestMakePrompt(unittest.TestCase):
    def _make_temp_repo(self, brief_body):
        tmp_base = ROOT / "artifacts" / "tmp"
        tmp_base.mkdir(parents=True, exist_ok=True)
        td = tempfile.TemporaryDirectory(dir=tmp_base)
        self.addCleanup(td.cleanup)
        repo = pathlib.Path(td.name)
        (repo / "agent_pool" / "shared" / "briefs").mkdir(parents=True)
        (repo / "agent_pool" / "shared" / "briefs" / "WI-900.md").write_text(brief_body, encoding="utf-8")
        return repo

    def test_start_and_rework_include_impact_and_are_deterministic(self):
        repo = self._make_temp_repo(
            "# WI-900\n### Exact write ownership\n- New or owned: `src/Core/**`\n\n## Prepared handoff\n- Worktree / branch: `D:/workspace/what_if-worktrees/claude-WI-900`\n"
        )
        shutil.copytree(FIXTURES / "src", repo / "src")
        tracked = ["src/Core/OwnedService.cs", "src/Core/OwnedHelper.cs", "src/External/CallerA.cs", "src/External/CallerB.cs"]
        kw = dict(
            root=repo,
            tracked=tracked,
            graph_path=str(FIXTURES / "code-graph.json"),
            reviews_dir=str(FIXTURES / "reviews"),
            followups_path=str(FIXTURES / "follow-ups.md"),
        )
        for mode in ("start", "rework"):
            p1 = mp.build(mode, "WI-900", **kw)
            p2 = mp.build(mode, "WI-900", **kw)
            self.assertEqual(p1, p2)
            self.assertIn("### Impact", p1)
            self.assertIn("CallerA.cs:12", p1)
            self.assertIn("WI-901", p1)
            self.assertIn("open thread-safety issue", p1)
            self.assertTrue(p1.rstrip().endswith("pool.py review spusť až na úplném konci."))

    def test_non_cs_and_review_mode(self):
        repo = self._make_temp_repo(
            "# WI-900\n### Exact write ownership\n- New or owned: `tools/review/make-prompt.py`\n\n## Prepared handoff\n"
        )
        kw = dict(
            root=repo,
            tracked=["tools/review/make-prompt.py"],
            graph_path=str(FIXTURES / "code-graph.json"),
            reviews_dir=str(FIXTURES / "reviews"),
            followups_path=str(FIXTURES / "follow-ups.md"),
        )
        start_p = mp.build("start", "WI-900", **kw)
        self.assertIn("neexistuje", start_p)
        rev_p = mp.build("review", "WI-900", **kw)
        self.assertNotIn("### Impact", rev_p)

    def test_over_limit_truncates_with_brief_pointer(self):
        repo = self._make_temp_repo(
            "# WI-900\n### Exact write ownership\n- New or owned: `src/Core/OwnedService.cs`\n\n## Prepared handoff\n"
        )
        (repo / "src" / "Ext").mkdir(parents=True)
        for i in range(15):
            (repo / "src" / "Ext" / f"Caller{i:02d}.cs").write_text("using Fixtures.Core;\nclass C { void M() { S.Run(); } }\n", encoding="utf-8")
        big_graph = {
            "files": {},
            "symbols": [{"id": "id1", "kind": "method", "name": "Run", "qname": "Fixtures.Core.S.Run", "file": "src/Core/OwnedService.cs"}],
            "edges": [
                {"from": f"src/Ext/Caller{i:02d}.cs#m", "toName": "Run", "type": "call", "file": f"src/Ext/Caller{i:02d}.cs", "line": i + 1, "to": ["id1"]}
                for i in range(15)
            ],
        }
        big_reviews = repo / "reviews"
        big_reviews.mkdir()
        for i in range(15):
            (big_reviews / f"WI-8{i:02d}.md").write_text("- Touched `OwnedService.cs`.\n", encoding="utf-8")
        gpath = repo / "big-graph.json"
        gpath.write_text(json.dumps(big_graph), encoding="utf-8")
        out = mp.build(
            "start", "WI-900", root=repo,
            tracked=["src/Core/OwnedService.cs"],
            graph_path=str(gpath),
            reviews_dir=str(big_reviews),
            followups_path=str(FIXTURES / "follow-ups.md"),
        )
        self.assertIn("agent_pool/shared/briefs/WI-900.md", out)
        self.assertIn("brief-graph-check.py WI-900", out)
        self.assertNotIn("Caller14.cs", out)


if __name__ == "__main__":
    unittest.main()
