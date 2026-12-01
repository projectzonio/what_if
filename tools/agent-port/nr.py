#!/usr/bin/env python3
"""nr.py - client of the NightRacer agent port (RG-124, ADR-033). Python stdlib only, safe under `python -I`.

    python -X utf8 -I tools/agent-port/nr.py --report-dir <ReportDir> <cmd> [args...]
    python -X utf8 -I tools/agent-port/nr.py --report-dir <ReportDir> --session < commands.txt

The player started with --agent-port writes <ReportDir>/agent-port.json (transport, endpoint, token). This client reads it,
sends one JSON request line {"id","token","cmd","args"} and prints the JSON answer line.
Exit codes: 0 = ok, 1 = the command answered {"ok": false} (or a session had an error), 2 = no port (no agent-port.json,
or the endpoint does not answer). See tools/agent-port/README.md.
"""
import argparse
import itertools
import json
import os
import random
import shlex
import sys
import time

INFO_FILE = "agent-port.json"
MAX_LINE = 64 * 1024
EXIT_OK, EXIT_CMD, EXIT_NOPORT = 0, 1, 2


class NoPort(Exception):
    """No agent port: the info file is missing, unreadable, or its endpoint does not answer."""


# ------------------------------------------------------------------------------------------------ framing (unit-tested)
def encode_request(rid, token, cmd, args):
    """One request line: compact JSON + '\\n' (UTF-8). args are always strings (the player parses numbers itself)."""
    if not isinstance(cmd, str) or not cmd:
        raise ValueError("cmd must be a non-empty string")
    line = json.dumps({"id": int(rid), "token": token, "cmd": cmd, "args": [str(a) for a in args]},
                      ensure_ascii=False, separators=(",", ":"))
    data = (line + "\n").encode("utf-8")
    if len(data) > MAX_LINE:
        raise ValueError("request longer than %d bytes" % MAX_LINE)
    return data


class LineReader:
    """Splits a byte stream into '\\n'-terminated UTF-8 lines; keeps a partial line between feeds."""

    def __init__(self, max_line=MAX_LINE * 64):
        self.buf = b""
        self.max_line = max_line

    def feed(self, chunk):
        self.buf += chunk
        out = []
        while True:
            i = self.buf.find(b"\n")
            if i < 0:
                break
            raw, self.buf = self.buf[:i], self.buf[i + 1:]
            text = raw.decode("utf-8").rstrip("\r")
            if text.strip():
                out.append(text)
        if len(self.buf) > self.max_line:
            raise ValueError("answer line longer than %d bytes" % self.max_line)
        return out


def decode_answer(line):
    obj = json.loads(line)
    if not isinstance(obj, dict) or "ok" not in obj:
        raise ValueError("not an agent port answer: " + line[:200])
    return obj


def read_info(report_dir):
    path = os.path.join(report_dir, INFO_FILE)
    try:
        with open(path, "r", encoding="utf-8") as f:
            info = json.load(f)
    except FileNotFoundError:
        raise NoPort("no %s in %s (player not started with --agent-port, not ready yet, or already finished)" % (INFO_FILE, report_dir))
    except (OSError, ValueError) as e:
        raise NoPort("unreadable %s: %s" % (path, e))
    for k in ("transport", "endpoint", "token"):
        if k not in info:
            raise NoPort("%s lacks '%s'" % (path, k))
    if info["transport"] not in ("pipe", "mailbox"):
        raise NoPort("unknown transport '%s'" % info["transport"])
    return info


def parse_session_line(line):
    """'cmd arg arg' (shell quoting) or a JSON object {"cmd": ..., "args": [...]} -> (cmd, args); None for blank / '#' lines."""
    s = line.strip()
    if not s or s.startswith("#"):
        return None
    if s.startswith("{"):
        o = json.loads(s)
        return o["cmd"], [str(a) for a in o.get("args", [])]
    parts = shlex.split(s, posix=True)
    return parts[0], parts[1:]


# ------------------------------------------------------------------------------------------------ transports
class PipeConn:
    """One connection to \\\\.\\pipe\\nightracer-agent-<pid>. The player serves one client at a time; a busy or not yet
    re-created instance is retried until connect_timeout."""

    def __init__(self, endpoint, connect_timeout=5.0, opener=None):
        self.endpoint = endpoint
        self.reader = LineReader()
        opener = opener or (lambda p: open(p, "r+b", buffering=0))
        t0 = time.monotonic()
        last = None
        while True:
            try:
                self.f = opener(endpoint)
                break
            except OSError as e:   # FileNotFoundError: no instance (yet); winerror 231: all instances busy
                last = e
                if time.monotonic() - t0 > connect_timeout:
                    raise NoPort("pipe %s does not answer: %s" % (endpoint, last))
                time.sleep(0.01)

    def call_raw(self, data, timeout):
        self.f.write(data)
        if hasattr(self.f, "flush"):
            self.f.flush()
        while True:
            chunk = self.f.read(65536)
            if not chunk:
                raise NoPort("pipe closed by the player")
            lines = self.reader.feed(chunk)
            if lines:
                return lines[0]

    def close(self):
        try:
            self.f.close()
        except OSError:
            pass


def _read_text(path):
    with open(path, "r", encoding="utf-8") as f:
        return f.read()


def _retry(fn, limit_s):
    """Windows: a just-renamed file can be held briefly by a scanner (PermissionError, RG-124 mailbox run 1)."""
    t0 = time.monotonic()
    while True:
        try:
            return fn()
        except PermissionError:
            if time.monotonic() - t0 > limit_s:
                raise
            time.sleep(0.005)


class MailboxConn:
    """File mailbox <ReportDir>/agent-port/: cmd-<id>.json.tmp -> rename cmd-<id>.json; answer res-<id>.json (polled every 2 ms)."""

    def __init__(self, folder, poll_s=0.002):
        if not os.path.isdir(folder):
            raise NoPort("mailbox folder %s missing" % folder)
        self.folder = folder
        self.poll_s = poll_s
        self.prefix = "%d-%04x" % (os.getpid(), random.getrandbits(16))
        self.n = itertools.count(1)

    def call_raw(self, data, timeout):
        mid = "%s-%d" % (self.prefix, next(self.n))
        cmd = os.path.join(self.folder, "cmd-%s.json" % mid)
        res = os.path.join(self.folder, "res-%s.json" % mid)
        with open(cmd + ".tmp", "wb") as f:
            f.write(data.rstrip(b"\n"))
        _retry(lambda: os.replace(cmd + ".tmp", cmd), 2.0)
        t0 = time.monotonic()
        while not os.path.exists(res):
            if time.monotonic() - t0 > timeout:
                raise NoPort("no answer in %.0f s (mailbox %s)" % (timeout, self.folder))
            time.sleep(self.poll_s)
        text = _retry(lambda: _read_text(res), timeout)
        try:
            _retry(lambda: os.remove(res), 2.0)
        except OSError:
            pass   # a scanner still holds it; the player never reads res-* files
        return text

    def close(self):
        pass


class Port:
    """A session: one connection, request ids 1, 2, ... Use `call(cmd, *args)` -> answer dict."""

    def __init__(self, report_dir, token=None, connect_timeout=5.0, timeout=180.0):
        self.info = read_info(report_dir)
        self.token = token if token is not None else self.info["token"]
        self.timeout = timeout
        if self.info["transport"] == "pipe":
            self.conn = PipeConn(self.info["endpoint"], connect_timeout)
        else:
            self.conn = MailboxConn(self.info["endpoint"])
        self.ids = itertools.count(1)
        self.last_rtt_ms = None

    def call(self, cmd, *args):
        data = encode_request(next(self.ids), self.token, cmd, args)
        t0 = time.perf_counter()
        line = self.conn.call_raw(data, self.timeout)
        self.last_rtt_ms = (time.perf_counter() - t0) * 1000.0
        return decode_answer(line)

    def close(self):
        self.conn.close()

    def __enter__(self):
        return self

    def __exit__(self, *a):
        self.close()


# ------------------------------------------------------------------------------------------------ CLI
def build_parser():
    p = argparse.ArgumentParser(prog="nr.py", description="NightRacer agent port client (RG-124). Exit 0 ok / 1 command error / 2 no port.")
    p.add_argument("--report-dir", required=True, help="the player's report folder (its --kn5-report argument; holds agent-port.json)")
    p.add_argument("--session", action="store_true", help="one connection, commands from stdin (one per line), one JSON answer per line")
    p.add_argument("--timeout", type=float, default=180.0, help="answer timeout in s (drive / teleport answer when they end)")
    p.add_argument("--connect-timeout", type=float, default=5.0)
    p.add_argument("--token", default=None, help="override the token (tests only)")
    p.add_argument("--pretty", action="store_true", help="indented JSON")
    p.add_argument("cmd", nargs="?")
    p.add_argument("args", nargs=argparse.REMAINDER)
    return p


def main(argv=None, stdin=None, stdout=None):
    stdin = stdin or sys.stdin
    stdout = stdout or sys.stdout
    a = build_parser().parse_args(argv)
    if not a.session and not a.cmd:
        print(json.dumps({"ok": False, "error": "give a command or --session"}), file=stdout)
        return EXIT_CMD
    dump = (lambda o: json.dumps(o, indent=2, ensure_ascii=False)) if a.pretty else (lambda o: json.dumps(o, ensure_ascii=False, separators=(",", ":")))
    try:
        with Port(a.report_dir, token=a.token, connect_timeout=a.connect_timeout, timeout=a.timeout) as port:
            if not a.session:
                ans = port.call(a.cmd, *a.args)
                print(dump(ans), file=stdout)
                return EXIT_OK if ans.get("ok") else EXIT_CMD
            code = EXIT_OK
            for line in stdin:
                parsed = parse_session_line(line)
                if parsed is None:
                    continue
                ans = port.call(parsed[0], *parsed[1])
                print(dump(ans), file=stdout, flush=True)
                if not ans.get("ok"):
                    code = EXIT_CMD
            return code
    except NoPort as e:
        print(json.dumps({"ok": False, "error": "no port: " + str(e)}), file=stdout)
        return EXIT_NOPORT


if __name__ == "__main__":
    sys.exit(main())
