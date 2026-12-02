"""Unit tests for tools/knowledge/wiki-rag-gate.py (WI-075).

Run: python -X utf8 -I tools/knowledge/test_wiki_rag_gate.py
Temp dirs live in <repo>/artifacts/tmp/temp (PD-007: nothing on C:).
"""
import importlib.util
import io
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
SCRATCH = REPO / "artifacts" / "tmp" / "temp"

spec = importlib.util.spec_from_file_location("wiki_rag_gate", REPO / "tools" / "knowledge" / "wiki-rag-gate.py")
wg = importlib.util.module_from_spec(spec)
spec.loader.exec_module(wg)


class WikiRagGateTests(unittest.TestCase):
    def setUp(self):
        SCRATCH.mkdir(parents=True, exist_ok=True)
        self.td = tempfile.TemporaryDirectory(prefix="wiki-rag-gate-test-", dir=SCRATCH)
        self.addCleanup(self.td.cleanup)
        self.root = Path(self.td.name)

    def _run(self, args, stub):
        out = io.StringIO()
        with redirect_stdout(out):
            code = wg.main(args, runner=stub)
        return code, out.getvalue()

    def test_end_mode_all_pass_and_temp_off_c(self):
        seen_envs = []

        def stub(cmd, cwd, env):
            seen_envs.append(env)
            s = " ".join(cmd)
            if "lint-wiki.js" in s:
                return 0, "Wiki lint: 40 pages checked, 185 relations derived.\n  fatal findings:     0\n", ""
            if "build-rag-index.js" in s:
                return 0, '{"summary": {"chunks": 7700, "sources": 1240}}\n', ""
            if "evaluate_rag.py" in s:
                return 0, "\n52/52 pass, 0 fail, 0 known gap, 0 known gap now passing, 0 invalid\n", ""
            if "audit-memory-layer.py" in s:
                return 0, "memory-layer audit: PASS\n  takeover bytes:\n    orchestrator: 28000 B\n", ""
            if "trim-handover.py" in s:
                return 0, "handover: 5600 -> 5600 bytes (budget 12288); archived blocks 0; follow-up lines 0\npool state: committed\n", ""
            return 1, "", f"unexpected: {s}"

        code, out = self._run(["--end", "--root", str(self.root)], stub)
        self.assertEqual(code, 0)
        self.assertIn("RESULT: PASS (5/5 gates)", out)
        self.assertIn("fatal=0, pages=40", out)
        self.assertIn("52/52 pass", out)
        self.assertIn("5600/12288 B, pool=committed", out)

        log_file = self.root / "artifacts" / "tmp" / "wiki-rag-gate.log"
        self.assertTrue(log_file.is_file())
        self.assertIn("7700", log_file.read_text(encoding="utf-8"))

        expected_temp = str(self.root / "artifacts" / "tmp" / "temp")
        for env in seen_envs:
            for var in ("TEMP", "TMP", "TMPDIR"):
                self.assertEqual(env[var], expected_temp)
                self.assertFalse(env[var].upper().startswith("C:"))

    def test_single_gate_fail_returns_nonzero_and_logs(self):
        def stub(cmd, cwd, env):
            s = " ".join(cmd)
            if "evaluate_rag.py" in s:
                return 1, "FAIL wi075-case\n51/52 pass, 1 fail, 0 known gap\n", "eval failed\n"
            return 0, "Wiki lint: 40 pages checked\n  fatal findings:     0\n", ""

        code, out = self._run(["--root", str(self.root)], stub)
        self.assertNotEqual(code, 0)
        self.assertIn("RESULT: FAIL (2/3 gates)", out)
        self.assertRegex(out, r"evaluate-rag\s+FAIL\s+1")

        log_text = (self.root / "artifacts" / "tmp" / "wiki-rag-gate.log").read_text(encoding="utf-8")
        self.assertIn("FAIL wi075-case", log_text)
        self.assertIn("eval failed", log_text)


if __name__ == "__main__":
    unittest.main()
