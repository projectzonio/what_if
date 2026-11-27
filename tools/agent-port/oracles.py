#!/usr/bin/env python3
"""oracles.py - dynamic-defect oracles over the agent port state stream (RG-126, TITAN pattern, arXiv 2509.22170).

Pure functions on digests; no Unity, no port, stdlib only. A *digest* is the compact view of one `state` answer that
runlog.py writes into every JSONL line (see `digest()`); an *observation* is one runlog line:

    {"n": 12, "t": 83.4, "cmd": "drive", "args": [...], "ok": true, "dur_ms": 1043.2, "digest": {...} | null, "reset": false}

`OracleSet.observe(obs)` returns the list of NEW findings for that observation (each oracle reports once per episode,
re-arms when its condition ends). Thresholds live in THRESHOLDS and are reported in every findings file, so a number is
never hidden in code (TITAN false-alarm warning: thresholds tuned on recordings, see README).

Time base: `state.gt` = Time.time of the player (game seconds, stops during streaming holds); `state.t` (wall) is only the fallback for
older players. The oracle windows are therefore game seconds at any timescale (RG-135). `frame_spike` judges wall frame time and is
only meaningful at timescale 1 (explore.py skips it above that).
"""
import json
import statistics

THRESHOLDS = {
    "stuck_speed_kmh": 2.0,        # speed below this ...
    "stuck_throttle": 0.3,         # ... while the commanded throttle is above this ...
    "stuck_s": 4.0,                # ... for longer than this
    "fell_drop_m": 3.0,            # height drop within ...
    "fell_window_s": 1.0,          # ... this window
    "flip_min_wheels": 1,          # flipped proxy: at most this many wheels in contact ...
    "flip_speed_kmh": 8.0,         # ... while slower than this ...
    "flip_s": 2.0,                 # ... for longer than this (state has no up vector, see README / outbox finding)
    "slow_factor": 3.0,            # an action took more than this x the median of its kind in this run ...
    "slow_min_samples": 4,         # ... with at least this many earlier samples ...
    "slow_min_extra_ms": 1000.0,   # ... and more than this much above the median
    "spike_p95_ms": 33.0,          # state.fps.p95_ms above this ...
    "spike_min_frames": 10,        # ... over a window of at least this many frames (2 s window: a 10 fps cap gives 20)
}


def digest(state, throttle=None):
    """Compact view of one `state` answer (< 300 bytes). `throttle` = the throttle of the command that produced it (drive), else None."""
    if not isinstance(state, dict):
        return None
    car = state.get("car") or {}
    sf = state.get("surface") or {}
    wg = state.get("wg") or {}
    fps = state.get("fps") or {}
    lg = state.get("log") or {}
    node, edge = wg.get("node") or {}, wg.get("edge") or {}
    d = {
        "t": state.get("gt", state.get("t")),   # RG-135: game seconds (Time.time) when the player reports them, so stuck / flipped / fell windows hold at any timescale
        "pos": [round(v, 1) for v in car.get("pos", [])] or None,
        "kmh": car.get("speed_kmh"),
        "wheels": car.get("wheels"),
        "surf": sf.get("kind"),
        "below": sf.get("below_m"),
        "node": node.get("id"), "node_kind": node.get("kind"), "node_d": node.get("d_m"),
        "edge": edge.get("id"), "edge_span": edge.get("span"), "edge_class": edge.get("class"),
        "p95": fps.get("p95_ms"), "frames": fps.get("frames"),
        "err": (lg.get("errors") or 0) + (lg.get("exceptions") or 0),
    }
    if throttle is not None:
        d["thr"] = throttle
    return d


def obs_throttle(cmd, args):
    """Commanded throttle of an action (drive only; everything else None)."""
    if cmd == "drive" and args:
        try:
            return float(args[0])
        except (TypeError, ValueError):
            return None
    return None


class OracleSet:
    def __init__(self, thresholds=None):
        self.th = dict(THRESHOLDS)
        if thresholds:
            self.th.update(thresholds)
        self.history = []           # last observations (for "last 5 actions")
        self.durations = {}         # action key -> list of dur_ms
        self._stuck_since = None
        self._flip_since = None
        self._ys = []               # (t, y) window for the fell oracle
        self._armed = {"stuck": True, "flipped": True, "fell": True, "frame_spike": True}
        self.findings = []

    # ------------------------------------------------------------------------------------------------ helpers
    @staticmethod
    def action_key(cmd, args):
        if cmd in ("drive", "wait") and args:
            return "%s:%s" % (cmd, args[-1])   # drive <thr> <steer> <brake> <s> / wait <s>: same length compares like with like
        return cmd

    def last_actions(self, n=5):
        return [{"n": o.get("n"), "cmd": o.get("cmd"), "args": o.get("args"), "ok": o.get("ok"), "dur_ms": o.get("dur_ms")} for o in self.history[-n:]]

    def _finding(self, typ, obs, d, detail):
        f = {"type": typ, "t": d.get("t") if d else obs.get("t"), "n": obs.get("n"), "pos": (d or {}).get("pos"),
             "node": (d or {}).get("node"), "edge": (d or {}).get("edge"), "surface": (d or {}).get("surf"),
             "detail": detail, "last_actions": self.last_actions(), "digest": d, "shot": None}
        self.findings.append(f)
        return f

    # ------------------------------------------------------------------------------------------------ main entry
    def observe(self, obs):
        """Feed one runlog observation; returns the new findings."""
        new = []
        th = self.th
        cmd, args = obs.get("cmd"), obs.get("args") or []
        d = obs.get("digest")
        self.history.append(obs)
        if len(self.history) > 50:
            del self.history[:-50]

        if cmd == "teleport":   # a teleport is a legal jump: forget the position history, never read it as a fall
            self._ys = []
            self._stuck_since = None
            self._flip_since = None

        # slow_action (needs no state)
        # a teleport that ran into its --settle limit (settled false: the car rolls on a grade) lasts the limit by construction, not by a defect:
        # it is neither judged nor part of the median (2026-11-03: 24 of 98 teleports at tunnel / viaduct portals, 5.0 s each, all false alarms)
        if obs.get("ok") and obs.get("dur_ms") is not None and cmd not in ("quit",) and not (cmd == "teleport" and obs.get("settled") is False):
            key = self.action_key(cmd, args)
            hist = self.durations.setdefault(key, [])
            if len(hist) >= th["slow_min_samples"]:
                med = statistics.median(hist)
                if obs["dur_ms"] > th["slow_factor"] * med and obs["dur_ms"] - med > th["slow_min_extra_ms"]:
                    new.append(self._finding("slow_action", obs, d, "%s took %.0f ms, median %.0f ms over %d earlier (x%.1f)" % (key, obs["dur_ms"], med, len(hist), obs["dur_ms"] / max(med, 1.0))))
            hist.append(obs["dur_ms"])

        if not d:
            return new
        t = d.get("t")

        # errors: new log errors/exceptions since the previous state
        if d.get("err"):
            new.append(self._finding("errors", obs, d, "%d new log error/exception line(s) since the previous state" % d["err"]))

        # stuck: slow while the throttle is held
        thr = d.get("thr")
        if thr is not None and thr > th["stuck_throttle"] and d.get("kmh") is not None and d["kmh"] < th["stuck_speed_kmh"]:
            if self._stuck_since is None:
                self._stuck_since = obs.get("t_start", t)
            elif t is not None and self._stuck_since is not None and t - self._stuck_since > th["stuck_s"] and self._armed["stuck"]:
                self._armed["stuck"] = False
                new.append(self._finding("stuck", obs, d, "speed %.1f km/h < %.1f for %.1f s with throttle %.2f" % (d["kmh"], th["stuck_speed_kmh"], t - self._stuck_since, thr)))
        elif thr is not None:
            self._stuck_since = None
            self._armed["stuck"] = True

        # fell: no surface under the car, or a quick height drop
        if d.get("surf") == "none":
            if self._armed["fell"]:
                self._armed["fell"] = False
                new.append(self._finding("fell", obs, d, "surface kind none under the car (no collider within the ray)"))
        elif d.get("pos") and t is not None:
            y = d["pos"][1]
            self._ys.append((t, y))
            self._ys = [(tt, yy) for tt, yy in self._ys if t - tt <= th["fell_window_s"] + 1.0]
            drop = max([yy for tt, yy in self._ys if t - tt <= th["fell_window_s"]] + [y]) - y
            if drop > th["fell_drop_m"]:
                if self._armed["fell"]:
                    self._armed["fell"] = False
                    new.append(self._finding("fell", obs, d, "height dropped %.1f m within %.1f s" % (drop, th["fell_window_s"])))
            elif drop < 0.5:
                self._armed["fell"] = True

        # flipped (proxy): hardly any wheel on the ground while (nearly) stopped
        w = d.get("wheels")
        if w is not None and w >= 0 and w <= th["flip_min_wheels"] and d.get("kmh") is not None and d["kmh"] < th["flip_speed_kmh"] and d.get("surf") not in (None, "none"):
            if self._flip_since is None:
                self._flip_since = obs.get("t_start", t)
            elif t is not None and t - self._flip_since > th["flip_s"] and self._armed["flipped"]:
                self._armed["flipped"] = False
                new.append(self._finding("flipped", obs, d, "%d wheel(s) in contact at %.1f km/h for %.1f s (proxy: the state has no up vector)" % (w, d["kmh"], t - self._flip_since)))
        else:
            self._flip_since = None
            self._armed["flipped"] = True

        # frame spike: p95 of the state window
        p95, frames = d.get("p95"), d.get("frames")
        if p95 is not None and frames is not None and frames >= th["spike_min_frames"] and p95 > th["spike_p95_ms"]:
            if self._armed["frame_spike"]:
                self._armed["frame_spike"] = False
                new.append(self._finding("frame_spike", obs, d, "frame p95 %.1f ms > %.1f over %d frames" % (p95, th["spike_p95_ms"], frames)))
        elif p95 is not None:
            self._armed["frame_spike"] = True
        return new


def load_jsonl(path):
    out = []
    with open(path, "r", encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if line:
                out.append(json.loads(line))
    return out


def replay(observations, thresholds=None):
    """Run the oracles over a recorded runlog; returns the findings (used by test_oracles.py and for threshold tuning)."""
    o = OracleSet(thresholds)
    for ob in observations:
        o.observe(ob)
    return o.findings


if __name__ == "__main__":
    import sys
    fs = replay(load_jsonl(sys.argv[1]))
    print(json.dumps([{k: f[k] for k in ("type", "t", "n", "node", "edge", "detail")} for f in fs], indent=1))
    sys.exit(1 if fs else 0)
