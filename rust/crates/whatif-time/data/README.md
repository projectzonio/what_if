# `whatif-time` V1 Reference Data

Reference datasets for V1 time-scale conversion tests (`WI-026`, `D-036`, `ADR-001`, `ADR-002`).

## 1. IANA `leap-seconds.list`

- **Path:** `rust/crates/whatif-time/data/leap-seconds.list`
- **Source:** `https://ftp.iana.org/tz/code/leap-seconds.list` (fetched 2026-11-25)
- **SHA-256:** `db5a895f16853b03bfc865e8d68f9fc8710ef1740e3400c701cd46a5bbbc3433`
- **Status:** Verbatim (byte-for-byte copy)
- **License:** Public domain — verbatim from file:
  `This file is in the public domain.`
- **Validity / Expiration:**
  - Last update (`#$`): `3992312697`
  - Expiration (`#@`): `4023129600` (`File expires on 28 June 2027`)
  - Checksum (`#h`): `a9bad145 84c31c70 758402aa b37bfd54 5923836a`

## 2. ERFA `v2.0.1` Test Vectors & License

- **Upstream:** `https://github.com/liberfa/erfa`
- **Tag / Commit:** `v2.0.1` (`9915ba38c9365f8b0738269b8c2ac1fdd5f8dee3`)
- **License file:** `rust/crates/whatif-time/data/erfa/LICENSE`
  - **Source:** `https://raw.githubusercontent.com/liberfa/erfa/v2.0.1/LICENSE`
  - **SHA-256:** `b1858f9a263f22c438a455a32945da51a31a0ae25a21055da13bb7ed57cc3b51`
  - **Status:** Verbatim (byte-for-byte copy), BSD-3-Clause (NumFOCUS Foundation / derived from IAU SOFA)
- **Test vectors:** `rust/crates/whatif-time/data/erfa/vectors.csv`
  - **Status:** Derived from `src/t_erfa_c.c` (SHA-256 `8a92d0099c48df31ca566bea881c19497dc295dba58dba7136cc2f8443c31f15`) using `rust/crates/whatif-time/tools/gen_v1_vectors.py`.
  - **Constants source:** `src/erfam.h` (SHA-256 `0da6313033aacf9c64533a7e74be49ecda97b4aaa87e134f98287e4ff279886f`).
  - All numeric values are preserved as exact decimal strings from the upstream C source without passing through binary floating-point types.
