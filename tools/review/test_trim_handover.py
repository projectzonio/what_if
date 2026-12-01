"""Tests for tools/review/trim-handover.py: the pool-commit check (WI-062, T14) and its exit codes.

Run: python -X utf8 -I tools/review/test_trim_handover.py   (part of scripts/test.ps1)
Fixture git repos live in <repo>/artifacts/tmp/temp (PD-007: nothing on C:).
"""
import importlib.util
import io
import subprocess
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
SCRATCH = REPO / 'artifacts' / 'tmp' / 'temp'
spec = importlib.util.spec_from_file_location('trim_handover', REPO / 'tools' / 'review' / 'trim-handover.py')
th = importlib.util.module_from_spec(spec)
spec.loader.exec_module(th)

HANDOVER = '# Orchestrator state\n\n## Resume here\n- WI-062 in review.\n\n## Next step\n- approve WI-062.\n'


def git(root, *args):
    subprocess.run(['git', '-C', str(root), '-c', 'user.name=t', '-c', 'user.email=t@example.com', *args], check=True, capture_output=True)


class TrimHandoverPoolCheckTests(unittest.TestCase):
    def setUp(self):
        SCRATCH.mkdir(parents=True, exist_ok=True)
        self.temp = tempfile.TemporaryDirectory(prefix='trim-handover-', dir=SCRATCH)
        self.root = Path(self.temp.name)
        files = {
            'agent_pool/shared/orchestrator-state.md': HANDOVER,
            'agent_pool/shared/follow-ups.md': '# Follow-ups\n',
            '.planning/what-if/task_pool.json': '{"tasks": []}\n',
            'agent_pool/jobs/20261201T000000Z_WI-001.md': 'job\n',
            'agent_pool/events.jsonl': '{}\n',
        }
        for rel, text in files.items():
            self.put(rel, text)
        git(self.root, 'init', '-b', 'main')
        git(self.root, 'add', '-A')
        git(self.root, 'commit', '-m', 'fixture')

    def tearDown(self):
        self.temp.cleanup()

    def put(self, rel, text):
        path = self.root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding='utf-8', newline='\n')

    def run_tool(self, *extra):
        out, err = io.StringIO(), io.StringIO()
        with redirect_stdout(out), redirect_stderr(err):
            code = th.main(['--root', str(self.root), *extra])
        return code, out.getvalue(), err.getvalue()

    def test_clean_tree_exits_zero(self):
        code, out, err = self.run_tool()
        self.assertEqual(code, 0, err)
        self.assertIn('pool state: committed', out)

    def test_uncommitted_job_file_exits_3_and_lists_the_path(self):
        self.put('agent_pool/jobs/20261201T120000Z_WI-062.md', 'new job\n')
        for extra in ((), ('--check',)):
            code, out, err = self.run_tool(*extra)
            self.assertEqual(code, th.EXIT_POOL_DIRTY)
            self.assertNotEqual(code, th.EXIT_OVER_BUDGET)
            self.assertIn('agent_pool/jobs/20261201T120000Z_WI-062.md', err)
            self.assertIn('1 uncommitted file(s)', out)

    def test_modified_staged_and_deleted_pool_files_count(self):
        self.put('.planning/what-if/task_pool.json', '{"tasks": [1]}\n')
        self.put('agent_pool/agents/claude/state/job.json', '{}\n')
        git(self.root, 'add', 'agent_pool/agents/claude/state/job.json')
        (self.root / 'agent_pool' / 'events.jsonl').unlink()
        code, _, err = self.run_tool('--check')
        self.assertEqual(code, th.EXIT_POOL_DIRTY)
        for rel in ('.planning/what-if/task_pool.json', 'agent_pool/agents/claude/state/job.json', 'agent_pool/events.jsonl'):
            self.assertIn(rel, err)

    def test_files_outside_the_pool_are_ignored(self):
        self.put('agent_pool/shared/notes.md', 'scratch\n')
        self.put('src/a.txt', 'code\n')
        self.put('agent_pool/agents/claude/outbox/x.md', 'outbox\n')
        code, out, err = self.run_tool('--check')
        self.assertEqual(code, 0, err)
        self.assertIn('pool state: committed', out)

    def test_over_budget_is_1_and_dirty_pool_wins_with_3(self):
        self.put('agent_pool/shared/orchestrator-state.md', HANDOVER + 'x' * 200 + '\n')
        git(self.root, 'commit', '-am', 'long handover')
        code, _, err = self.run_tool('--check', '--budget', '100')
        self.assertEqual(code, th.EXIT_OVER_BUDGET)
        self.assertIn('OVER BUDGET', err)
        self.put('agent_pool/shared/reviews/WI-062.md', 'review\n')
        code, _, err = self.run_tool('--check', '--budget', '100')
        self.assertEqual(code, th.EXIT_POOL_DIRTY)
        self.assertIn('OVER BUDGET', err)   # both problems are reported
        self.assertIn('agent_pool/shared/reviews/WI-062.md', err)

    def test_trim_writes_do_not_trip_the_pool_check(self):
        self.put('agent_pool/shared/orchestrator-state.md', HANDOVER + '- (done) WI-061 merged.\n')
        git(self.root, 'commit', '-am', 'done item')
        code, out, err = self.run_tool()   # archives the item: writes orchestrator-state(-archive).md, not pool paths
        self.assertEqual(code, 0, err)
        self.assertIn('archived blocks 1', out)

    def test_not_a_git_checkout_exits_4(self):
        plain = Path(tempfile.mkdtemp(prefix='trim-handover-plain-', dir=self.root.parent))
        try:
            (plain / 'agent_pool' / 'shared').mkdir(parents=True)
            (plain / 'agent_pool' / 'shared' / 'orchestrator-state.md').write_text(HANDOVER, encoding='utf-8')
            out, err = io.StringIO(), io.StringIO()
            with redirect_stdout(out), redirect_stderr(err):
                code = th.main(['--root', str(plain), '--check'])
            self.assertEqual(code, th.EXIT_GIT_FAILED)
            self.assertIn('POOL CHECK FAILED', err.getvalue())
        finally:
            import shutil
            shutil.rmtree(plain, ignore_errors=True)


if __name__ == '__main__':
    unittest.main(verbosity=2)
