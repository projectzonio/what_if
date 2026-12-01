"""Tests for tools/knowledge/audit-memory-layer.py (WI-054).

Run: python -X utf8 tests/knowledge/test_audit_memory_layer.py   (or python -m unittest from the repo root)
Fixtures live in <repo>/artifacts/tmp/temp (PD-007: nothing on C:).
"""
import importlib.util
import io
import json
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
TOOL = REPO / "tools" / "knowledge" / "audit-memory-layer.py"
SCRATCH = REPO / "artifacts" / "tmp" / "temp"

spec = importlib.util.spec_from_file_location("audit_memory_layer", TOOL)
aml = importlib.util.module_from_spec(spec)
spec.loader.exec_module(aml)

OWNER = """# Decisions

## PD-005 — Capacity
2 slots; 1 slot = 1 implementation worker or 3 `Research` tickets.

## PD-009 — Outcome acceptance
Outcome test with PASS / FAIL / INVALID RUN; a mock run does not replace a live one.
"""

CLEAN_AGENTS = """# Agents

- Capacity: PD-005.
- Read `docs/decisions.md` first.
"""


def registry(**over):
    reg = {
        "version": 1,
        "pointer_max_chars": 120,
        "scan": ["AGENTS.md", "docs/decisions.md", "skills/*.md"],
        "path_check": ["AGENTS.md", "skills/*.md"],
        "path_exceptions": [{"pattern": "^forbidden/", "reason": "must not exist"}],
        "takeover": {"orchestrator": ["AGENTS.md", "docs/decisions.md"]},
        "rules": [
            {"id": "capacity", "owner": "docs/decisions.md#PD-005",
             "signature": ["(?i)\\b\\d+ slots?\\b", "(?i)research"],
             "facts": [{"name": "slots", "regex": "(?i)\\b(?P<v>\\d+) slots\\b"}]},
            {"id": "outcome", "owner": "docs/decisions.md#PD-009",
             "signature": ["(?i)outcome", "INVALID RUN", "(?i)mock"],
             "contradicts": ["(?i)there is no Unity ride"]},
        ],
    }
    reg.update(over)
    return reg


class AuditTests(unittest.TestCase):
    def setUp(self):
        SCRATCH.mkdir(parents=True, exist_ok=True)
        self._tmp = tempfile.TemporaryDirectory(dir=SCRATCH)
        self.root = Path(self._tmp.name)
        (self.root / "docs").mkdir()
        (self.root / "skills").mkdir()
        self.write("docs/decisions.md", OWNER)
        self.write("AGENTS.md", CLEAN_AGENTS)
        self.write("skills/a.md", "# Skill\n\nUse `docs/decisions.md`; never `forbidden/old.md`.\n")
        self.set_registry(registry())

    def tearDown(self):
        self._tmp.cleanup()

    def write(self, rel, text):
        p = self.root / rel
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(text, encoding="utf-8", newline="\n")

    def set_registry(self, reg):
        self.write("rules.json", json.dumps(reg))

    def run_tool(self, registry_name="rules.json"):
        buf = io.StringIO()
        with redirect_stdout(buf):
            code = aml.main(["--root", str(self.root), "--registry", str(self.root / registry_name), "--json"])
        return code, json.loads(buf.getvalue())

    def test_clean_fixture_passes(self):
        code, rep = self.run_tool()
        self.assertEqual((code, rep["verdict"]), (0, "PASS"), rep)
        self.assertEqual(rep["takeover"]["orchestrator"]["total"],
                         len(OWNER.encode()) + len(CLEAN_AGENTS.encode()))

    def test_duplicate_outside_owner_fails(self):
        self.write("AGENTS.md", CLEAN_AGENTS + "\n- Capacity: 2 slots; 1 slot = 1 implementation worker or 3 `Research` "
                   "tickets, and the next command counts the units for you, so never list shared files.\n")
        code, rep = self.run_tool()
        self.assertEqual((code, rep["verdict"]), (1, "FAIL"))
        self.assertEqual([d["rule"] for d in rep["duplicates"]], ["capacity"])
        self.assertTrue(rep["duplicates"][0]["at"].startswith("AGENTS.md:"))

    def test_short_pointer_is_not_a_duplicate(self):
        self.write("skills/b.md", "- 2 slots for Research, see PD-005.\n")
        code, rep = self.run_tool()
        self.assertEqual(rep["duplicates"], [])
        self.assertEqual(code, 0, rep)

    def test_different_values_are_a_contradiction(self):
        self.write("skills/b.md", "- 3 slots for Research.\n")
        code, rep = self.run_tool()
        self.assertEqual(code, 1)
        c = rep["contradictions"][0]
        self.assertEqual((c["rule"], c["kind"], sorted(c["values"])), ("capacity", "different-values", ["2", "3"]))

    def test_known_opposite_phrasing_is_a_contradiction(self):
        self.write("skills/b.md", "Acceptance is evidence in documents; there is no Unity ride.\n")
        code, rep = self.run_tool()
        self.assertEqual(code, 1)
        self.assertEqual(rep["contradictions"][0]["kind"], "contradicts-owner")

    def test_dead_path_fails_and_exception_is_skipped(self):
        self.write("skills/b.md", "Run `tools/missing/tool.py` and read `docs/decisions.md`.\n")
        code, rep = self.run_tool()
        self.assertEqual(code, 1)
        self.assertEqual([d["path"] for d in rep["dead_paths"]], ["tools/missing/tool.py"])  # forbidden/old.md is excepted

    def test_template_paths_resolve(self):
        self.write("skills/b.md", "Brief `docs/<name>.md`, both `{docs,skills}/` and `docs/decisi*.md`.\n")
        code, rep = self.run_tool()
        self.assertEqual(rep["dead_paths"], [])

    def test_missing_registry_is_invalid_run(self):
        code, rep = self.run_tool("nope.json")
        self.assertEqual((code, rep["verdict"]), (2, "INVALID RUN"))
        self.assertIn("registry missing", rep["reason"])

    def test_missing_input_file_is_invalid_run(self):
        (self.root / "AGENTS.md").unlink()
        code, rep = self.run_tool()
        self.assertEqual((code, rep["verdict"]), (2, "INVALID RUN"))

    def test_signature_that_misses_its_owner_is_invalid_run(self):
        reg = registry()
        reg["rules"][0]["signature"] = ["(?i)never present anywhere"]
        self.set_registry(reg)
        code, rep = self.run_tool()
        self.assertEqual((code, rep["verdict"]), (2, "INVALID RUN"))
        self.assertIn("does not match its owner", rep["reason"])

    def test_moved_anchor_is_invalid_run(self):
        self.write("docs/decisions.md", OWNER.replace("PD-005", "PD-105"))
        code, rep = self.run_tool()
        self.assertEqual((code, rep["verdict"]), (2, "INVALID RUN"))


class RepoRegistryTest(unittest.TestCase):
    """The real registry over the real repo: the memory layer must stay clean (WI-054 acceptance)."""

    def test_repo_memory_layer_passes(self):
        buf = io.StringIO()
        with redirect_stdout(buf):
            code = aml.main(["--root", str(REPO), "--json"])
        rep = json.loads(buf.getvalue())
        self.assertEqual(rep["verdict"], "PASS", json.dumps({k: rep.get(k) for k in ("reason", "duplicates", "contradictions", "dead_paths")}, ensure_ascii=False, indent=1))
        self.assertEqual(code, 0)


if __name__ == "__main__":
    unittest.main()
