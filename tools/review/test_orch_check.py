"""Unit tests for tools/review/orch-check.py (WI-075).

Run: python -X utf8 -I tools/review/test_orch_check.py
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

spec = importlib.util.spec_from_file_location("orch_check", REPO / "tools" / "review" / "orch-check.py")
oc = importlib.util.module_from_spec(spec)
spec.loader.exec_module(oc)


class OrchCheckTests(unittest.TestCase):
    def setUp(self):
        SCRATCH.mkdir(parents=True, exist_ok=True)
        self.td = tempfile.TemporaryDirectory(prefix="orch-check-test-", dir=SCRATCH)
        self.addCleanup(self.td.cleanup)
        self.wt = Path(self.td.name) / "wt"
        self.wt.mkdir(parents=True, exist_ok=True)
        (self.wt / "agent_pool" / "shared" / "briefs").mkdir(parents=True, exist_ok=True)
        (self.wt / "agent_pool" / "shared" / "briefs" / "WI-999.md").write_text("# WI-999\n", encoding="utf-8")
        outbox_dir = self.wt / "agent_pool" / "agents" / "claude" / "outbox"
        outbox_dir.mkdir(parents=True, exist_ok=True)
        (outbox_dir / "20261202T000000Z_WI-999.md").write_text(
            "Runner: claude (sonnet)\nline 2\nfinal outbox line\n", encoding="utf-8"
        )

    def _run(self, args, stub):
        out = io.StringIO()
        with redirect_stdout(out):
            code = oc.main(args, runner=stub)
        return code, out.getvalue()

    def test_all_pass_and_temp_off_c_and_outbox_tail(self):
        seen_envs = []

        def stub(cmd, cwd, env):
            s = " ".join(cmd)
            if "branch --show-current" in s:
                return 0, "agent/claude/WI-999\n", ""
            if "pool.py status" in s:
                return 0, "WI-999  review  claude\n", ""
            if "branch-scope.py" in s:
                return 0, "RESULT PASS failures=0 unlisted=1\n", ""
            if "merge-tree" in s:
                return 0, "abcdef1234567890\n", ""
            if "verify-hygiene.ps1" in s:
                return 0, "2312 files clean\n", ""
            if "check.ps1" in s:
                seen_envs.append(env)
                return 0, "tests: 45/45 runners passed in 12 s\n", ""
            return 1, "", f"unexpected: {s}"

        code, out = self._run(["WI-999", "--worktree", str(self.wt)], stub)
        self.assertEqual(code, 0)
        self.assertIn("RESULT: PASS (5/5 gates)", out)
        self.assertIn("final outbox line", out)

        table_lines = [l for l in out.splitlines() if not l.startswith("--- Outbox") and "line" not in l and "Runner:" not in l]
        self.assertLessEqual(len(table_lines), 20)

        log_file = self.wt / "artifacts" / "tmp" / "orch-check-WI-999.log"
        self.assertTrue(log_file.is_file())
        self.assertIn("45/45 runners passed", log_file.read_text(encoding="utf-8"))

        self.assertEqual(len(seen_envs), 1)
        expected_temp = str(self.wt / "artifacts" / "tmp" / "temp")
        for var in ("TEMP", "TMP", "TMPDIR"):
            self.assertEqual(seen_envs[0][var], expected_temp)
            self.assertFalse(seen_envs[0][var].upper().startswith("C:"))

    def test_single_gate_fail_caught_and_logged(self):
        def stub(cmd, cwd, env):
            s = " ".join(cmd)
            if "branch --show-current" in s:
                return 0, "agent/claude/WI-999\n", ""
            if "verify-hygiene.ps1" in s:
                return 1, "bad binary found\n", "hygiene error\n"
            return 0, "ok\n", ""

        code, out = self._run(["WI-999", "--worktree", str(self.wt), "--skip-check"], stub)
        self.assertNotEqual(code, 0)
        self.assertIn("RESULT: FAIL", out)
        self.assertRegex(out, r"verify-hygiene\s+FAIL\s+1")
        self.assertRegex(out, r"check\s+SKIP\s+0")

        log_text = (self.wt / "artifacts" / "tmp" / "orch-check-WI-999.log").read_text(encoding="utf-8")
        self.assertIn("bad binary found", log_text)
        self.assertIn("hygiene error", log_text)


if __name__ == "__main__":
    unittest.main()
