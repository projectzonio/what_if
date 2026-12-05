"""PD-010 hold in pool.py: a new Implementation ticket is neither shown as START nor queued nor handed off;
research, named exceptions and already queued tickets pass. Run: python -X utf8 -I tests/knowledge/test_pool_hold.py"""
import copy
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'agent_pool' / 'scripts'))
import pool  # noqa: E402

HOLD = {'rule': 'PD-010', 'since': '2026-12-02T14:50', 'roles': ['Implementation'], 'exceptions': ['WI-002']}


def task(tid, role, status='todo', deps=(), dispatch=None):
    t = {'id': tid, 'role': role, 'status': status, 'priority': 'P0', 'dependencies': list(deps),
         'preferred_agent': 'claude', 'preferred_model': 'sonnet', 'title': tid}
    if dispatch:
        t['dispatch'] = dispatch
    return t


def payload(*tasks, hold=HOLD):
    p = {'execution_policy': {}, 'tasks': list(tasks)}
    if hold is not None:
        p['execution_policy']['hold'] = copy.deepcopy(hold)
    return p


class Args:
    agent = None
    dry_run = True


class HoldTest(unittest.TestCase):
    def test_new_implementation_is_held(self):
        p = payload(task('WI-001', 'Implementation'))
        self.assertIn('PD-010', pool.held(p, p['tasks'][0]))

    def test_research_exception_and_no_hold_pass(self):
        p = payload(task('WI-001', 'Research'), task('WI-002', 'Implementation'))
        self.assertIsNone(pool.held(p, p['tasks'][0]))
        self.assertIsNone(pool.held(p, p['tasks'][1]))
        q = payload(task('WI-001', 'Implementation'), hold=None)
        self.assertIsNone(pool.held(q, q['tasks'][0]))

    def test_next_says_hold(self):
        p = payload(task('WI-001', 'Implementation'))
        rows = pool.next_rows(p, {t['id']: t for t in p['tasks']})
        self.assertEqual([(r[0]['id'], r[1]) for r in rows], [('WI-001', 'HOLD')])

    def test_handoff_refuses_held_ticket(self):
        p = payload(task('WI-001', 'Implementation'))
        byid = {t['id']: t for t in p['tasks']}
        with self.assertRaisesRegex(ValueError, 'PD-010'):
            pool.handoff(p, byid, byid['WI-001'], Args())

    def test_already_queued_ticket_is_not_held_by_handoff(self):
        d = {'job_id': 'x', 'agent': 'claude', 'model': 'sonnet', 'status': 'pending'}
        p = payload(task('WI-001', 'Implementation', dispatch=d))
        byid = {t['id']: t for t in p['tasks']}
        original = pool.handoff_brief_problem
        pool.handoff_brief_problem = lambda _id: 'brief stub'
        try:
            with self.assertRaisesRegex(ValueError, 'brief stub'):   # past the hold, stopped by the (stubbed) brief check
                pool.handoff(p, byid, byid['WI-001'], Args())
        finally:
            pool.handoff_brief_problem = original

    def test_check_hold_shape(self):
        p = payload(task('WI-001', 'Implementation'))
        byid = {t['id']: t for t in p['tasks']}
        with self.assertRaisesRegex(ValueError, 'unknown exception'):
            pool.check_hold(p, byid)
        p['execution_policy']['hold']['exceptions'] = []
        pool.check_hold(p, byid)
        p['execution_policy']['hold']['rule'] = 'hold'
        with self.assertRaisesRegex(ValueError, 'PD-xxx'):
            pool.check_hold(p, byid)


if __name__ == '__main__':
    unittest.main()
