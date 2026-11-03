#!/usr/bin/env python3
"""Unit tests of the agent port client framing (RG-124). stdlib unittest, no Unity, no player.

    python -X utf8 -I tools/agent-port/test_nr.py
"""
import importlib.util
import io
import json
import os
import shutil
import sys
import tempfile
import threading
import time
import unittest
from pathlib import Path

_spec = importlib.util.spec_from_file_location("nr", str(Path(__file__).resolve().parent / "nr.py"))
nr = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(nr)

TMP_ROOT = Path(__file__).resolve().parents[2] / "artifacts" / "tmp"


def tmpdir():
    TMP_ROOT.mkdir(parents=True, exist_ok=True)
    return tempfile.mkdtemp(prefix="test_nr-", dir=str(TMP_ROOT))


class FakePipe:
    """Duplex byte stream standing in for the pipe: answers each request line with a scripted function, in chunks."""

    def __init__(self, answer, chunk=7):
        self.answer = answer
        self.chunk = chunk
        self.out = b""
        self.inbuf = b""
        self.written = []
        self.closed = False

    def write(self, data):
        self.inbuf += data
        while b"\n" in self.inbuf:
            line, self.inbuf = self.inbuf.split(b"\n", 1)
            self.written.append(line)
            self.out += (self.answer(json.loads(line.decode("utf-8"))) + "\n").encode("utf-8")
        return len(data)

    def flush(self):
        pass

    def read(self, n):
        if not self.out:
            return b""
        k = min(n, self.chunk)
        part, self.out = self.out[:k], self.out[k:]
        return part

    def close(self):
        self.closed = True


def echo(req):
    return json.dumps({"id": req["id"], "ok": req["cmd"] != "bad", "cmd": req["cmd"], "args": req["args"], "token": req["token"]})


class FramingTests(unittest.TestCase):
    def test_encode_is_one_compact_line(self):
        b = nr.encode_request(3, "tok", "drive", [0.6, 0, "0", 5])
        self.assertTrue(b.endswith(b"\n"))
        self.assertEqual(b.count(b"\n"), 1)
        o = json.loads(b.decode("utf-8"))
        self.assertEqual(o, {"id": 3, "token": "tok", "cmd": "drive", "args": ["0.6", "0", "0", "5"]})

    def test_encode_escapes_newlines_and_unicode(self):
        b = nr.encode_request(1, "t", "shot", ["a\nb", "příliš"])
        self.assertEqual(b.count(b"\n"), 1)
        self.assertEqual(json.loads(b.decode("utf-8"))["args"], ["a\nb", "příliš"])

    def test_encode_rejects_empty_cmd_and_oversize(self):
        with self.assertRaises(ValueError):
            nr.encode_request(1, "t", "", [])
        with self.assertRaises(ValueError):
            nr.encode_request(1, "t", "tree", ["x" * (nr.MAX_LINE + 1)])

    def test_reader_splits_partial_and_multiple_lines(self):
        r = nr.LineReader()
        self.assertEqual(r.feed(b'{"a":1'), [])
        self.assertEqual(r.feed(b'}\n{"b":2}\r\n\n{"c"'), ['{"a":1}', '{"b":2}'])
        self.assertEqual(r.feed(b':3}\n'), ['{"c":3}'])

    def test_reader_utf8_split_inside_a_character(self):
        r = nr.LineReader()
        data = '{"t":"čau"}\n'.encode("utf-8")
        i = data.index("č".encode("utf-8")) + 1   # cut inside the 2-byte sequence
        self.assertEqual(r.feed(data[:i]), [])
        self.assertEqual(r.feed(data[i:]), ['{"t":"čau"}'])

    def test_reader_limit(self):
        r = nr.LineReader(max_line=10)
        with self.assertRaises(ValueError):
            r.feed(b"x" * 11)

    def test_decode_answer_requires_ok(self):
        self.assertTrue(nr.decode_answer('{"id":1,"ok":true}')["ok"])
        with self.assertRaises(ValueError):
            nr.decode_answer('{"id":1}')
        with self.assertRaises(ValueError):
            nr.decode_answer('[1,2]')

    def test_session_line(self):
        self.assertIsNone(nr.parse_session_line("   "))
        self.assertIsNone(nr.parse_session_line("# comment"))
        self.assertEqual(nr.parse_session_line('tree "/StreamedSectors/Sector 3,4" --depth 1'), ("tree", ["/StreamedSectors/Sector 3,4", "--depth", "1"]))
        self.assertEqual(nr.parse_session_line('{"cmd":"drive","args":[0.5,0,0,2]}'), ("drive", ["0.5", "0", "0", "2"]))


class PipeConnTests(unittest.TestCase):
    def test_round_trip_over_chunked_stream(self):
        fake = FakePipe(echo, chunk=3)
        c = nr.PipeConn("\\\\.\\pipe\\x", opener=lambda p: fake)
        line = c.call_raw(nr.encode_request(1, "tok", "state", []), 1.0)
        self.assertEqual(json.loads(line)["cmd"], "state")
        line = c.call_raw(nr.encode_request(2, "tok", "bad", []), 1.0)
        self.assertFalse(json.loads(line)["ok"])
        self.assertEqual(len(fake.written), 2)
        c.close()
        self.assertTrue(fake.closed)

    def test_connect_retries_then_no_port(self):
        calls = []

        def opener(p):
            calls.append(p)
            raise FileNotFoundError(2, "no pipe")
        t0 = time.monotonic()
        with self.assertRaises(nr.NoPort):
            nr.PipeConn("\\\\.\\pipe\\none", connect_timeout=0.1, opener=opener)
        self.assertGreater(len(calls), 1)
        self.assertLess(time.monotonic() - t0, 2.0)

    def test_connect_retries_until_free(self):
        fake = FakePipe(echo)
        n = {"k": 0}

        def opener(p):
            n["k"] += 1
            if n["k"] < 3:
                raise OSError(22, "busy")   # winerror 231 surfaces as OSError
            return fake
        c = nr.PipeConn("p", connect_timeout=2.0, opener=opener)
        self.assertEqual(n["k"], 3)
        c.close()

    def test_closed_pipe_is_no_port(self):
        fake = FakePipe(lambda r: "")
        fake.answer = None
        fake.write = lambda d: len(d)
        c = nr.PipeConn("p", opener=lambda p: fake)
        with self.assertRaises(nr.NoPort):
            c.call_raw(b'{"x":1}\n', 1.0)


class InfoAndMailboxTests(unittest.TestCase):
    def setUp(self):
        self.d = tmpdir()

    def tearDown(self):
        shutil.rmtree(self.d, ignore_errors=True)

    def write_info(self, **kw):
        info = {"protocol": 1, "transport": "mailbox", "endpoint": os.path.join(self.d, "agent-port"), "token": "secret"}
        info.update(kw)
        with open(os.path.join(self.d, nr.INFO_FILE), "w", encoding="utf-8") as f:
            json.dump(info, f)

    def test_missing_info_is_no_port_exit_2(self):
        out = io.StringIO()
        code = nr.main(["--report-dir", self.d, "state"], stdout=out)
        self.assertEqual(code, nr.EXIT_NOPORT)
        self.assertIn("no port", json.loads(out.getvalue())["error"])

    def test_bad_info(self):
        with open(os.path.join(self.d, nr.INFO_FILE), "w", encoding="utf-8") as f:
            f.write("{not json")
        with self.assertRaises(nr.NoPort):
            nr.read_info(self.d)
        self.write_info(transport="tcp")
        with self.assertRaises(nr.NoPort):
            nr.read_info(self.d)

    def fake_player(self, stop, seen):
        """Mailbox responder: same contract as MailboxTransport (rename-only files, tmp + rename answers)."""
        box = os.path.join(self.d, "agent-port")
        while not stop.is_set():
            for name in sorted(os.listdir(box)):
                if not (name.startswith("cmd-") and name.endswith(".json")):
                    continue
                p = os.path.join(box, name)
                with open(p, "r", encoding="utf-8") as f:
                    req = json.load(f)
                os.remove(p)
                seen.append(name)
                ok = req["token"] == "secret"
                ans = {"id": req["id"], "ok": ok, "cmd": req["cmd"]} if ok else {"id": req["id"], "ok": False, "cmd": req["cmd"], "error": "bad token"}
                res = os.path.join(box, "res-" + name[4:])
                with open(res + ".tmp", "w", encoding="utf-8") as f:
                    json.dump(ans, f)
                os.replace(res + ".tmp", res)
            time.sleep(0.002)

    def run_with_player(self, fn):
        os.makedirs(os.path.join(self.d, "agent-port"))
        self.write_info()
        stop, seen = threading.Event(), []
        t = threading.Thread(target=self.fake_player, args=(stop, seen), daemon=True)
        t.start()
        try:
            return fn(), seen
        finally:
            stop.set()
            t.join(2)

    def test_mailbox_round_trip_and_no_leftovers(self):
        out = io.StringIO()
        code, seen = self.run_with_player(lambda: nr.main(["--report-dir", self.d, "state"], stdout=out))
        self.assertEqual(code, nr.EXIT_OK)
        self.assertEqual(json.loads(out.getvalue())["cmd"], "state")
        self.assertEqual(len(seen), 1)
        self.assertEqual(os.listdir(os.path.join(self.d, "agent-port")), [])

    def test_wrong_token_exit_1(self):
        out = io.StringIO()
        code, _ = self.run_with_player(lambda: nr.main(["--report-dir", self.d, "--token", "nope", "state"], stdout=out))
        self.assertEqual(code, nr.EXIT_CMD)
        self.assertEqual(json.loads(out.getvalue())["error"], "bad token")

    def test_session_ids_increase(self):
        out = io.StringIO()
        stdin = io.StringIO("state\n# c\n\nhelp\nlog 5\n")
        code, seen = self.run_with_player(lambda: nr.main(["--report-dir", self.d, "--session"], stdin=stdin, stdout=out))
        self.assertEqual(code, nr.EXIT_OK)
        ids = [json.loads(l)["id"] for l in out.getvalue().splitlines()]
        self.assertEqual(ids, [1, 2, 3])
        self.assertEqual(len(set(seen)), 3)

    def test_retry_permission_error_then_ok(self):
        n = {"k": 0}

        def flaky():
            n["k"] += 1
            if n["k"] < 3:
                raise PermissionError(13, "held by a scanner")
            return "ok"
        self.assertEqual(nr._retry(flaky, 1.0), "ok")
        self.assertEqual(n["k"], 3)

        def always():
            raise PermissionError(13, "held")
        with self.assertRaises(PermissionError):
            nr._retry(always, 0.05)

    def test_mailbox_missing_folder(self):
        self.write_info()
        with self.assertRaises(nr.NoPort):
            nr.Port(self.d)


if __name__ == "__main__":
    unittest.main(verbosity=2)
