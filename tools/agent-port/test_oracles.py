#!/usr/bin/env python3
"""Unit tests of oracles.py and the memory in runlog.py on recorded / synthetic JSONL observations (no Unity).

    python -X utf8 -I tools/agent-port/test_oracles.py
"""
import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent


def _load(name):
    spec = importlib.util.spec_from_file_location(name, str(HERE / (name + ".py")))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


oracles = _load("oracles")
runlog = _load("runlog")


def obs(n, t, cmd="drive", args=None, kmh=50.0, pos=(0.0, 10.0, 0.0), wheels=4, surf="road", p95=16.0, frames=120, err=0, thr=0.6, dur=1000.0, t_start=None, ok=True):
    d = {"t": t, "pos": list(pos), "kmh": kmh, "wheels": wheels, "surf": surf, "below": 0.3, "node": 1, "edge": 2, "p95": p95, "frames": frames, "err": err}
    if cmd == "drive":
        d["thr"] = thr
    return {"n": n, "t": t, "t_start": t_start if t_start is not None else t - 1.0, "cmd": cmd, "args": args or (["%.2f" % thr, "0", "0", "1"] if cmd == "drive" else []),
            "ok": ok, "dur_ms": dur, "digest": d, "reset": cmd == "teleport"}


def types(findings):
    return [f["type"] for f in findings]


class Stuck(unittest.TestCase):
    def test_fires_after_4s_with_throttle(self):
        seq = [obs(i, 100.0 + i, kmh=0.5) for i in range(1, 8)]
        f = oracles.replay(seq)
        self.assertEqual(types(f), ["stuck"])
        self.assertGreater(f[0]["t"] - 99.0, 4.0)
        self.assertEqual(len(f[0]["last_actions"]), 5)

    def test_silent_when_moving(self):
        self.assertEqual(oracles.replay([obs(i, 100.0 + i, kmh=40.0) for i in range(1, 12)]), [])

    def test_silent_without_throttle(self):
        self.assertEqual(oracles.replay([obs(i, 100.0 + i, kmh=0.0, thr=0.0) for i in range(1, 12)]), [])

    def test_rearms_after_moving(self):
        seq = [obs(i, 100.0 + i, kmh=0.5) for i in range(1, 8)] + [obs(8, 108.0, kmh=30.0)] + [obs(9 + i, 109.0 + i, kmh=0.5) for i in range(7)]
        self.assertEqual(types(oracles.replay(seq)), ["stuck", "stuck"])

    def test_slow_start_from_rest_is_not_stuck(self):
        seq = [obs(1, 101.0, kmh=0.4), obs(2, 102.0, kmh=9.0)] + [obs(3 + i, 103.0 + i, kmh=30.0) for i in range(8)]
        self.assertEqual(oracles.replay(seq), [])


class Fell(unittest.TestCase):
    def test_surface_none(self):
        f = oracles.replay([obs(1, 10.0), obs(2, 11.0, surf="none")])
        self.assertEqual(types(f), ["fell"])

    def test_height_drop(self):
        seq = [obs(1, 10.0, pos=(0, 30, 0), kmh=0.0, thr=0.0), obs(2, 10.5, pos=(0, 22, 0), kmh=30.0, thr=0.0), obs(3, 11.0, pos=(0, 6, 0), kmh=60.0, thr=0.0)]
        self.assertEqual(types(oracles.replay(seq)), ["fell"])

    def test_teleport_is_not_a_fall(self):
        seq = [obs(1, 10.0, pos=(0, 100, 0)), obs(2, 11.0, cmd="teleport", args=["5,5,5"], pos=(500, 20, 500))]
        self.assertEqual(oracles.replay(seq), [])

    def test_gentle_descent_is_silent(self):
        seq = [obs(i, 10.0 + i, pos=(i * 20, 50 - i * 2.0, 0)) for i in range(1, 15)]
        self.assertEqual(oracles.replay(seq), [])


class Flipped(unittest.TestCase):
    def test_few_wheels_slow(self):
        seq = [obs(i, 100.0 + i, kmh=1.0, wheels=0, thr=0.0) for i in range(1, 6)]
        self.assertEqual(types(oracles.replay(seq)), ["flipped"])

    def test_four_wheels_silent(self):
        self.assertEqual(oracles.replay([obs(i, 100.0 + i, kmh=1.0, wheels=4, thr=0.0) for i in range(1, 6)]), [])


class SlowAction(unittest.TestCase):
    def test_fires(self):
        seq = [obs(i, 10.0 + i, cmd="shot", args=["x"], dur=200.0) for i in range(1, 6)] + [obs(6, 20.0, cmd="shot", args=["y"], dur=4000.0)]
        f = oracles.replay(seq)
        self.assertEqual(types(f), ["slow_action"])

    def test_small_absolute_excess_silent(self):
        seq = [obs(i, 10.0 + i, cmd="state", dur=20.0) for i in range(1, 6)] + [obs(6, 20.0, cmd="state", dur=200.0)]
        self.assertEqual(oracles.replay(seq), [])

    def test_drive_length_is_part_of_the_key(self):
        seq = [obs(i, 10.0 + i, args=["0.6", "0", "0", "0.5"], dur=600.0, kmh=40.0) for i in range(1, 6)] + [obs(6, 20.0, args=["0.6", "0", "0", "5"], dur=5200.0, kmh=40.0)]
        self.assertEqual(oracles.replay(seq), [])


class UnsettledTeleport(unittest.TestCase):
    def test_settle_limit_is_not_slow(self):
        seq = [dict(obs(i, 10.0 + i, cmd="teleport", args=["1,2,3"], dur=700.0, kmh=0.0), settled=True) for i in range(1, 6)]
        seq.append(dict(obs(6, 20.0, cmd="teleport", args=["1,2,3"], dur=5100.0, kmh=0.0), settled=False))
        self.assertEqual(oracles.replay(seq), [])
        seq[-1]["settled"] = True   # the same duration with a settled car IS slow
        self.assertEqual(types(oracles.replay(seq)), ["slow_action"])


class Spike(unittest.TestCase):
    def test_fires_once_per_episode(self):
        seq = [obs(i, 10.0 + i, p95=60.0, kmh=40.0) for i in range(1, 4)] + [obs(4, 14.0, p95=16.0, kmh=40.0), obs(5, 15.0, p95=70.0, kmh=40.0)]
        self.assertEqual(types(oracles.replay(seq)), ["frame_spike", "frame_spike"])

    def test_short_window_ignored(self):
        self.assertEqual(oracles.replay([obs(1, 10.0, p95=90.0, frames=5, kmh=40.0)]), [])

    def test_clean(self):
        self.assertEqual(oracles.replay([obs(i, 10.0 + i, p95=18.0, kmh=45.0) for i in range(1, 30)]), [])


class Errors(unittest.TestCase):
    def test_new_errors(self):
        f = oracles.replay([obs(1, 10.0, kmh=40.0), obs(2, 11.0, kmh=40.0, err=2)])
        self.assertEqual(types(f), ["errors"])


class Recorded(unittest.TestCase):
    def test_jsonl_roundtrip(self):
        seq = [obs(i, 100.0 + i, kmh=0.5) for i in range(1, 8)]
        with tempfile.TemporaryDirectory() as td:
            p = Path(td) / "log.jsonl"
            p.write_text("\n".join(json.dumps(o) for o in seq) + "\n", encoding="utf-8")
            self.assertEqual(types(oracles.replay(oracles.load_jsonl(str(p)))), ["stuck"])

    def test_digest_of_state(self):
        st = {"t": 5.0, "car": {"pos": [1.23, 4.56, 7.89], "speed_kmh": 12.0, "wheels": 4}, "surface": {"kind": "road", "below_m": 0.3},
              "wg": {"node": {"id": 7, "kind": "portal", "d_m": 3.0}, "edge": {"id": 9, "span": "tunnel"}}, "fps": {"p95_ms": 20.0, "frames": 100},
              "log": {"errors": 1, "exceptions": 1}}
        d = oracles.digest(st, 0.6)
        self.assertEqual((d["node"], d["edge"], d["err"], d["thr"], d["pos"]), (7, 9, 2, 0.6, [1.2, 4.6, 7.9]))
        self.assertLess(len(json.dumps(d)), 400)
        self.assertIsNone(oracles.digest(None))


class MemoryTests(unittest.TestCase):
    def test_penalty_orders_dead_pairs_last(self):
        with tempfile.TemporaryDirectory() as td:
            m = runlog.Memory(Path(td) / "m.json")
            m.begin_run()
            m.record(1, 10, 120.0, [])        # progressed
            m.record(2, 20, 0.0, ["stuck"])   # never progressed, finding
            self.assertEqual(m.pair_penalty(3, 30), 0.0)
            self.assertLess(m.pair_penalty(1, 10), m.pair_penalty(2, 20))
            m.visit_node(1)
            m.save()
            m2 = runlog.Memory(Path(td) / "m.json")
            self.assertEqual((m2.node_visits(1), m2.pair_visits(2, 20), m2.data["runs"]), (1, 1, 1))


if __name__ == "__main__":
    unittest.main()
