#!/usr/bin/env python3
"""Generate and verify ERFA v2.0.1 V1 time-scale test vectors (stdlib only)."""

from __future__ import annotations

import argparse
import csv
import datetime
import hashlib
import io
import pathlib
import re
import sys

EXPECTED_SRC_SHA256 = {
    "erfa-t_erfa_c.c": "8a92d0099c48df31ca566bea881c19497dc295dba58dba7136cc2f8443c31f15",
    "erfa-erfam.h": "0da6313033aacf9c64533a7e74be49ecda97b4aaa87e134f98287e4ff279886f",
    "erfa-LICENSE": "b1858f9a263f22c438a455a32945da51a31a0ae25a21055da13bb7ed57cc3b51",
    "leap-seconds.list": "db5a895f16853b03bfc865e8d68f9fc8710ef1740e3400c701cd46a5bbbc3433",
}

EXPECTED_DATA_SHA256 = {
    "leap-seconds.list": "db5a895f16853b03bfc865e8d68f9fc8710ef1740e3400c701cd46a5bbbc3433",
    "erfa/LICENSE": "b1858f9a263f22c438a455a32945da51a31a0ae25a21055da13bb7ed57cc3b51",
}

CSV_HEADER = [
    "func",
    "case_id",
    "in_d1",
    "in_d2",
    "in_extra",
    "exp_d1",
    "exp_d2",
    "exp_extra",
]

TWO_ARG_SCALE_FUNCS = [
    ("eraTaitt", "t_taitt", "t1", "t2"),
    ("eraTttai", "t_tttai", "a1", "a2"),
    ("eraTaiutc", "t_taiutc", "u1", "u2"),
    ("eraUtctai", "t_utctai", "u1", "u2"),
    ("eraTttcg", "t_tttcg", "g1", "g2"),
    ("eraTcgtt", "t_tcgtt", "t1", "t2"),
    ("eraTdbtcb", "t_tdbtcb", "b1", "b2"),
    ("eraTcbtdb", "t_tcbtdb", "b1", "b2"),
]

THREE_ARG_SCALE_FUNCS = [
    ("eraTttdb", "t_tttdb", "b1", "b2"),
    ("eraTdbtt", "t_tdbtt", "t1", "t2"),
    ("eraTaiut1", "t_taiut1", "u1", "u2"),
    ("eraUt1tai", "t_ut1tai", "a1", "a2"),
    ("eraUtcut1", "t_utcut1", "u1", "u2"),
    ("eraUt1utc", "t_ut1utc", "u1", "u2"),
    ("eraTtut1", "t_ttut1", "u1", "u2"),
    ("eraUt1tt", "t_ut1tt", "t1", "t2"),
]


def sha256_file(path: pathlib.Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def verify_leap_seconds_sha1(path: pathlib.Path) -> None:
    text = path.read_text(encoding="ascii")
    digits: list[str] = []
    expected_h: str | None = None
    for line in text.splitlines():
        if line.startswith("#$") or line.startswith("#@"):
            digits.append(line[2:].strip())
        elif line.startswith("#h"):
            expected_h = "".join(line[2:].split())
        elif line and not line.startswith("#"):
            parts = line.split("#", 1)[0].split()
            if len(parts) < 2:
                raise ValueError(f"Malformed leap-seconds data line: {line!r}")
            digits.append(parts[0])
            digits.append(parts[1])
    if expected_h is None:
        raise ValueError("Missing #h checksum line in leap-seconds.list")
    actual = hashlib.sha1("".join(digits).encode("ascii")).hexdigest()
    if actual != expected_h:
        raise ValueError(f"leap-seconds.list SHA-1 mismatch: {actual} != {expected_h}")


def extract_function_body(src: str, func_name: str) -> str:
    m = re.search(rf"static void {re.escape(func_name)}\s*\([^)]*\).*?\n\{{(.*?)\n\}}", src, re.DOTALL)
    if not m:
        raise ValueError(f"Could not find function {func_name} in t_erfa_c.c")
    return m.group(1)


def date_to_mjd(year: int, month: int, day: int) -> int:
    d = datetime.date(year, month, day)
    mjd_epoch = datetime.date(1858, 11, 17)
    return (d - mjd_epoch).days


def hmsf_to_sec_str(h: int, m: int, s: int, frac_digits: str) -> str:
    whole = h * 3600 + m * 60 + s
    return f"{whole}.{frac_digits}"


def extract_rows(t_erfa_c: str) -> list[list[str]]:
    rows: list[list[str]] = []

    for erfa_fn, c_fn, out1, out2 in TWO_ARG_SCALE_FUNCS:
        body = extract_function_body(t_erfa_c, c_fn)
        call = re.search(
            rf"{erfa_fn}\(\s*([^,\s]+)\s*,\s*([^,\s]+)\s*,",
            body,
        )
        v1 = re.search(
            rf'vvd\(\s*{out1}\s*,\s*([^,\s]+)\s*,\s*[^,]+\s*,\s*"{erfa_fn}"',
            body,
        )
        v2 = re.search(
            rf'vvd\(\s*{out2}\s*,\s*([^,\s]+)\s*,\s*[^,]+\s*,\s*"{erfa_fn}"',
            body,
        )
        if not (call and v1 and v2):
            raise ValueError(f"Failed to parse {c_fn}")
        rows.append([erfa_fn, "0", call.group(1), call.group(2), "", v1.group(1), v2.group(1), ""])

    for erfa_fn, c_fn, out1, out2 in THREE_ARG_SCALE_FUNCS:
        body = extract_function_body(t_erfa_c, c_fn)
        call = re.search(
            rf"{erfa_fn}\(\s*([^,\s]+)\s*,\s*([^,\s]+)\s*,\s*([^,\s]+)\s*,",
            body,
        )
        v1 = re.search(
            rf'vvd\(\s*{out1}\s*,\s*([^,\s]+)\s*,\s*[^,]+\s*,\s*"{erfa_fn}"',
            body,
        )
        v2 = re.search(
            rf'vvd\(\s*{out2}\s*,\s*([^,\s]+)\s*,\s*[^,]+\s*,\s*"{erfa_fn}"',
            body,
        )
        if not (call and v1 and v2):
            raise ValueError(f"Failed to parse {c_fn}")
        rows.append(
            [erfa_fn, "0", call.group(1), call.group(2), call.group(3), v1.group(1), v2.group(1), ""]
        )

    # eraDat (3 cases)
    dat_body = extract_function_body(t_erfa_c, "t_dat")
    dat_calls = re.findall(
        r"eraDat\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*([^,\s]+)\s*,\s*&deltat\s*\);",
        dat_body,
    )
    dat_exps = re.findall(
        r'vvd\(\s*deltat\s*,\s*([^,\s]+)\s*,\s*[^,]+\s*,\s*"eraDat"\s*,\s*"(d\d+)"',
        dat_body,
    )
    if len(dat_calls) != 3 or len(dat_exps) != 3:
        raise ValueError("Failed to parse t_dat (expected 3 cases)")
    for (y, mo, d, fd), (exp_dt, case_id) in zip(dat_calls, dat_exps):
        mjd = date_to_mjd(int(y), int(mo), int(d))
        rows.append(["eraDat", case_id, str(mjd), fd, "", "", "", exp_dt])

    # eraD2dtf
    d2dtf_body = extract_function_body(t_erfa_c, "t_d2dtf")
    m_d2dtf = re.search(
        r'eraD2dtf\(\s*"UTC"\s*,\s*(\d+)\s*,\s*([^,\s]+)\s*,\s*([^,\s]+)\s*,',
        d2dtf_body,
    )
    if not m_d2dtf:
        raise ValueError("Failed to parse eraD2dtf call")
    viv_vals = {
        k: v
        for v, k in re.findall(
            r'viv\(\s*[^,]+\s*,\s*(\d+)\s*,\s*"eraD2dtf"\s*,\s*"([^"]+)"',
            d2dtf_body,
        )
    }
    exp_mjd = date_to_mjd(int(viv_vals["y"]), int(viv_vals["mo"]), int(viv_vals["d"]))
    ndp = int(m_d2dtf.group(1))
    frac_str = viv_vals["f"].zfill(ndp)
    exp_sec = hmsf_to_sec_str(int(viv_vals["h"]), int(viv_vals["m"]), int(viv_vals["s"]), frac_str)
    rows.append(["eraD2dtf", "0", m_d2dtf.group(2), m_d2dtf.group(3), "", str(exp_mjd), exp_sec, ""])

    # eraDtf2d
    dtf2d_body = extract_function_body(t_erfa_c, "t_dtf2d")
    m_dtf2d = re.search(
        r'eraDtf2d\(\s*"UTC"\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*([0-9]+\.[0-9]+)\s*,',
        dtf2d_body,
    )
    v_dtf2d = re.search(
        r'vvd\(\s*u1\+u2\s*,\s*([^,\s]+)\s*,\s*[^,]+\s*,\s*"eraDtf2d"\s*,\s*"u"',
        dtf2d_body,
    )
    if not (m_dtf2d and v_dtf2d):
        raise ValueError("Failed to parse t_dtf2d")
    in_mjd = date_to_mjd(int(m_dtf2d.group(1)), int(m_dtf2d.group(2)), int(m_dtf2d.group(3)))
    sec_whole, sec_frac = m_dtf2d.group(6).split(".")
    in_sec = hmsf_to_sec_str(int(m_dtf2d.group(4)), int(m_dtf2d.group(5)), int(sec_whole), sec_frac)
    rows.append(["eraDtf2d", "0", str(in_mjd), in_sec, "", v_dtf2d.group(1), "0", ""])

    return rows


def render_csv(rows: list[list[str]]) -> bytes:
    buf = io.StringIO()
    writer = csv.writer(buf, lineterminator="\n")
    writer.writerow(CSV_HEADER)
    writer.writerows(rows)
    return buf.getvalue().encode("utf-8")


def main() -> int:
    crate_root = pathlib.Path(__file__).resolve().parent.parent
    repo_root = crate_root.parent.parent.parent
    default_src = repo_root / "artifacts" / "tmp" / "v1-src"

    parser = argparse.ArgumentParser(description="Generate/check ERFA v2.0.1 V1 vectors CSV.")
    parser.add_argument("--src-dir", type=pathlib.Path, default=default_src)
    parser.add_argument("--check", action="store_true", help="Verify existing CSV matches generated output.")
    args = parser.parse_args()

    # Verify committed data files and leap-seconds SHA-1
    data_dir = crate_root / "data"
    for rel, expected in EXPECTED_DATA_SHA256.items():
        p = data_dir / rel
        if not p.exists():
            print(f"ERROR: missing data file {p}", file=sys.stderr)
            return 1
        actual = sha256_file(p)
        if actual != expected:
            print(f"ERROR: SHA-256 mismatch for {p}: {actual} != {expected}", file=sys.stderr)
            return 1
    verify_leap_seconds_sha1(data_dir / "leap-seconds.list")

    # Verify upstream source hashes
    for name, expected in EXPECTED_SRC_SHA256.items():
        p = args.src_dir / name
        if not p.exists():
            print(f"ERROR: missing source file {p}", file=sys.stderr)
            return 1
        actual = sha256_file(p)
        if actual != expected:
            print(f"ERROR: SHA-256 mismatch for {p}: {actual} != {expected}", file=sys.stderr)
            return 1

    t_erfa_c = (args.src_dir / "erfa-t_erfa_c.c").read_text(encoding="utf-8")
    rows = extract_rows(t_erfa_c)
    generated = render_csv(rows)
    out_csv = data_dir / "erfa" / "vectors.csv"

    if args.check:
        if not out_csv.exists():
            print(f"ERROR: missing {out_csv}", file=sys.stderr)
            return 1
        existing = out_csv.read_bytes()
        if existing != generated:
            print(f"ERROR: {out_csv} differs from generated output", file=sys.stderr)
            return 1
        print(f"OK: {len(rows)} vectors and all SHA-256/SHA-1 hashes verified.")
        return 0

    out_csv.parent.mkdir(parents=True, exist_ok=True)
    out_csv.write_bytes(generated)
    print(f"Wrote {len(rows)} vectors to {out_csv}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
