#!/usr/bin/env python3
"""runlog.py - run log + cross-run memory around the agent port client (RG-126, TITAN pattern).

    import importlib.util; spec = importlib.util.spec_from_file_location("runlog", "tools/agent-port/runlog.py") ...
    with runlog.RunLog(report_dir, run_dir) as rl:
        rl.call("teleport", "node:945")            # same signature as nr.Port.call, returns the answer dict
        rl.call("drive", "0.6", "0", "0", "1")     # oracles run on every answer that carries a state

Every command appends one JSON line to <run_dir>/log.jsonl:
    {"n","t","t_start","cmd","args","ok","dur_ms","digest","reset","settled","finding_types"}
(`t` = player seconds of the answer's state, `dur_ms` = client round trip incl. the command's own duration, `digest` = oracles.digest()).
Findings from oracles.OracleSet get a screenshot (`shot f<k>-<type>`) and land in `rl.findings`.

`Memory` (artifacts/agent-runs/memory-<key>.json) is the state -> action -> outcome graph across runs: per node and per
(node, edge) pair visits, driven metres and finding types. The explorer uses it to visit unvisited things first and to push
pairs that never progress (or always produce a finding) behind the rest.
"""
import importlib.util
import json
import os
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent


def _load(name):
    spec = importlib.util.spec_from_file_location(name, str(HERE / (name + ".py")))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


nr = _load("nr")
oracles = _load("oracles")


class Memory:
    """state -> action -> outcome memory across runs. JSON file, written atomically at save()."""

    def __init__(self, path):
        self.path = Path(path)
        self.data = {"version": 1, "runs": 0, "nodes": {}, "pairs": {}}
        if self.path.exists():
            try:
                self.data = json.loads(self.path.read_text(encoding="utf-8"))
            except (OSError, ValueError):
                pass

    @staticmethod
    def pair_key(node, edge):
        return "%s>%s" % (node, edge)

    def node_visits(self, node):
        return self.data["nodes"].get(str(node), {}).get("visits", 0)

    def pair(self, node, edge):
        return self.data["pairs"].get(self.pair_key(node, edge))

    def pair_visits(self, node, edge):
        p = self.pair(node, edge)
        return p["visits"] if p else 0

    def pair_penalty(self, node, edge):
        """0 = unseen or fine; higher = push behind: visited before and never progressed / always ended in a finding (TITAN deprioritisation)."""
        p = self.pair(node, edge)
        if not p:
            return 0.0
        pen = float(p["visits"])
        if p["best_progress_m"] < 5.0:
            pen += 2.0 * p["visits"]
        if p["findings"]:
            pen += 1.0 * p["visits"]
        return pen

    def record(self, node, edge, progress_m, finding_types):
        n = self.data["nodes"].setdefault(str(node), {"visits": 0, "findings": {}})
        p = self.data["pairs"].setdefault(self.pair_key(node, edge), {"visits": 0, "best_progress_m": 0.0, "findings": {}})
        p["visits"] += 1
        p["best_progress_m"] = round(max(p["best_progress_m"], progress_m), 1)
        for t in finding_types:
            p["findings"][t] = p["findings"].get(t, 0) + 1
            n["findings"][t] = n["findings"].get(t, 0) + 1

    def visit_node(self, node):
        n = self.data["nodes"].setdefault(str(node), {"visits": 0, "findings": {}})
        n["visits"] += 1

    def begin_run(self):
        self.data["runs"] += 1

    def save(self):
        self.path.parent.mkdir(parents=True, exist_ok=True)
        tmp = self.path.with_suffix(".tmp")
        tmp.write_text(json.dumps(self.data, indent=1, sort_keys=True), encoding="utf-8", newline="\n")
        os.replace(str(tmp), str(self.path))


class RunLog:
    def __init__(self, report_dir, run_dir, thresholds=None, shots=True, quiet=False):
        self.report_dir = str(report_dir)
        self.run_dir = Path(run_dir)
        self.run_dir.mkdir(parents=True, exist_ok=True)
        self.port = nr.Port(self.report_dir)
        self.oracles = oracles.OracleSet(thresholds)
        self.shots = shots
        self.quiet = quiet
        self.n = 0
        self.findings = []
        self.last_t = None
        self.last_digest = None
        self.last_yaw = None
        self._log = open(self.run_dir / "log.jsonl", "w", encoding="utf-8", newline="\n")
        self.ctx = {}   # free labels the explorer sets (node, edge, kind); copied into each finding

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        self.close()

    def close(self):
        try:
            self._log.close()
        finally:
            self.port.close()

    def _write(self, rec):
        self._log.write(json.dumps(rec, separators=(",", ":"), ensure_ascii=False) + "\n")
        self._log.flush()

    def call(self, cmd, *args, observe=True):
        """Send one command; log it; run the oracles on its state. NoPort propagates (exit 2 in the explorer)."""
        args = [str(a) for a in args]
        t_start = self.last_t
        t0 = time.perf_counter()
        ans = self.port.call(cmd, *args)
        dur = (time.perf_counter() - t0) * 1000.0
        self.n += 1
        state = ans.get("state") if isinstance(ans, dict) else None
        thr = oracles.obs_throttle(cmd, args)
        d = oracles.digest(state, thr) if state else None
        if d:
            self.last_t, self.last_digest = d.get("t"), d
        obs = {"n": self.n, "t": d.get("t") if d else None, "t_start": t_start, "cmd": cmd, "args": args, "ok": bool(ans.get("ok")),
               "dur_ms": round(dur, 1), "digest": d, "reset": cmd == "teleport", "settled": ans.get("settled") if cmd == "teleport" else None}
        new = self.oracles.observe(obs) if observe else []
        obs["finding_types"] = [f["type"] for f in new]
        self._write(obs)
        for f in new:
            f.update({k: v for k, v in self.ctx.items() if k not in f or f[k] is None})
            f["ctx"] = dict(self.ctx)
            f["index"] = len(self.findings) + 1
            if self.shots and cmd != "shot":
                try:
                    sh = self.port.call("shot", "f%02d-%s" % (f["index"], f["type"]))
                    f["shot"] = sh.get("file") if sh.get("ok") else None
                    self.n += 1
                    self._write({"n": self.n, "cmd": "shot", "args": ["f%02d-%s" % (f["index"], f["type"])], "ok": bool(sh.get("ok")), "dur_ms": None, "digest": None, "t": None})
                except nr.NoPort:
                    raise
            self.findings.append(f)
            if not self.quiet:
                print("  FINDING %-12s node=%s edge=%s pos=%s %s" % (f["type"], f.get("node"), f.get("edge"), f.get("pos"), f["detail"]), flush=True)
        return ans


def findings_report(findings, out_dir, meta):
    """findings.json + findings.md; returns the markdown. `meta` goes into the JSON header (thresholds, seed, spec, coverage ...)."""
    out_dir = Path(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    doc = dict(meta)
    doc["count"] = len(findings)
    doc["findings"] = [{k: v for k, v in f.items() if k not in ("digest",)} for f in findings]
    (out_dir / "findings.json").write_text(json.dumps(doc, indent=1, ensure_ascii=False), encoding="utf-8", newline="\n")
    lines = ["# Agent run findings", "", "- findings: **%d**" % len(findings)]
    for k in ("spec", "seed", "nodes_planned", "nodes_visited", "runtime_s"):
        if k in meta:
            lines.append("- %s: %s" % (k, meta[k]))
    lines += ["", "| # | type | node | edge | position | detail | shot |", "| --- | --- | --- | --- | --- | --- | --- |"]
    for f in findings:
        lines.append("| %d | %s | %s | %s | %s | %s | %s |" % (f.get("index", 0), f["type"], f.get("node"), f.get("edge"), f.get("pos"), str(f["detail"]).replace("|", "/"), f.get("shot") or ""))
    md = "\n".join(lines) + "\n"
    (out_dir / "findings.md").write_text(md, encoding="utf-8", newline="\n")
    return md
