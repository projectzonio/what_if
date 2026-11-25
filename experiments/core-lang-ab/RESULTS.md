# WI-022: A/B test jádra — Rust vs C#

> **Upozornění:** běhy 1–3 neplatné — běhy 1 a 2 (degenerovaná zátěž S1, A/A; archivovány jako `results/invalid_run1.json` a `results/invalid_run2.json`), běh 3 (A/A, drift stroje; archivován jako [`results/invalid_run3.json`](results/invalid_run3.json) a [`results/invalid_run3_summary.md`](results/invalid_run3_summary.md)) — viz `agent_pool/shared/reviews/WI-022.md` kola 1 a 3. Starý verdikt byl z tohoto dokumentu odstraněn.

## Historie: běh 3 (rework 2, ostré měření — neplatný běh, exit 3)

- **Výsledek pravidla:** **NEPLATNÝ BĚH / NEZMĚŘENO** — A/A kontrola neprošla ani po 3 pokusech (`aa_valid: false`, `verdict: null`, exit 3 dle protokolu). A-B-B-A fáze (S1a, S1b, S2, K1–K4, K6) se nespustila; jazyk se nevybírá ani nedoporučuje.
- **Surová data (archiv):** [`results/invalid_run3.json`](results/invalid_run3.json) (14 456 B ≤ 1 MB) a [`results/invalid_run3_summary.md`](results/invalid_run3_summary.md).
- **Trvání běhu:** 729,83 s (≤ 1 800 s), vyloučený podíl: 0 %, klid před startem (`idle_busy_pct`): 3,0 %.

## A/A pokusy (rameno B proti sobě, 15 opakování, práh ≤ 2,00 %)

| Pokus | Scénář | M1 (ms) | M2 (ms) | Rozdíl % | Stav | `chk` (M1 == M2) | `sys_busy_pct` |
| ---: | --- | ---: | ---: | ---: | --- | --- | --- |
| 1 | S1A | 3,7090 | 3,8035 | 2,55 % | FAIL | `6745801294582015309` (shodné) | 13,53 % / 12,93 % |
| 1 | S1B | 3,7363 | 3,6530 | 2,28 % | FAIL | `6745801294582015309` (shodné) | 12,93 % / 13,60 % |
| 1 | S2 | 0,0145 | 0,0146 | 0,52 % | PASS | `6757051913756517157` (shodné) | 12,89 % / 13,28 % |
| 2 | S1A | 3,3445 | 3,5485 | 6,10 % | FAIL | `6745801294582015309` (shodné) | 12,98 % / 13,18 % |
| 2 | S1B | 3,6406 | 3,7808 | 3,85 % | FAIL | `6745801294582015309` (shodné) | 12,95 % / 13,30 % |
| 2 | S2 | 0,0141 | 0,0139 | 1,13 % | PASS | `6757051913756517157` (shodné) | 12,96 % / 12,94 % |
| 3 | S1A | 3,3253 | 3,5422 | 6,52 % | FAIL | `6745801294582015309` (shodné) | 12,77 % / 13,43 % |
| 3 | S1B | 3,7075 | 3,7022 | 0,14 % | PASS | `6745801294582015309` (shodné) | 12,88 % / 12,74 % |
| 3 | S2 | 0,0139 | 0,0139 | 0,24 % | PASS | `6757051913756517157` (shodné) | 12,84 % / 12,81 % |

## Ruční ověření z `results/ab_results.json`

- **Shoda `chk` v A/A:** potvrzena pro oba běhy každého scénáře ve všech 3 pokusech (`6745801294582015309` pro S1a/S1b, `6757051913756517157` pro S2), navíc před startem ověřena bitová shoda všech checksumů ramen A a B (`s1a`, `s1b`, `k1`–`k4`, `k6`, `s2`).
- **`workload_start` / `workload_end`:** v ostrém běhu nezměřeno (A-B-B-A se nespustila po exit 3); v předchozím `--smoke` běhu platilo pro první svět `max_cell_occupancy` = 7 (start) / 5 (konec) ≤ 64 a `out_of_sector` = 0 (start) / 26 (konec, 0,63 % ≤ 1 %); druhý svět nezměřen.
- **`rep_total_ms_min` (S1) a `batch_ms * frames_per_rep` (S2):** nezměřeno v ostrém běhu (A-B-B-A se nespustila).
- **Celkový čas a vyloučený podíl:** 729,83 s ≤ 1 800 s, `excluded_fraction = 0.0`.

## Nezměřené položky (A-B-B-A nespustěna po A/A exit 3)

- Hlavní výsledky A-B-B-A pro S1a, S1b, S2 (medián, r, MAD, P50/P99/P99,9/max jednotlivých tiků a snímků, `|A1−A2|`, `|B1−B2|`, `peak_ws_bytes`): **nezměřeno**.
- Informativní kernely K1–K4, K6: **nezměřeno**.
- Rozhodovací pravidlo: **nezměřeno / neplatné**.

## Informativní metriky (build, velikost výstupů, počty řádků)

### Časy buildu (`run_ab.py --measure-build`)

| Rameno | Čistý build (s) | Inkrementální build (s) |
| --- | ---: | ---: |
| A: Rust (`cargo build --release`) | 5,619 | 4,821 |
| B: C# (`AbGen.Cs` + `AbServer.Cs` + `mcs` `AbMonoClient`) | 10,722 | 5,149 |

### Velikosti výstupních binárek (`meta.sizes_kb`)

| Soubor | Velikost (KB) |
| --- | ---: |
| `ab_server.exe` | 537,4 |
| `ab_core.dll` | 1 229,6 |
| `mono_host.exe` | 360,4 |
| `AbGen.Cs.exe` | 135,5 |
| `AbServer.Cs.exe` | 135,5 |
| `WhatIf.Core.Cs.dll` | 15,5 |
| `AbMonoClient.exe` | 8,0 |

### Počty řádků kódu (`meta.loc`)

| Část | Jádro (řádky) | Hranice / host / runner (řádky) |
| --- | ---: | ---: |
| Rameno A (Rust) | 529 (`sim.rs` + `kernels.rs`) | 490 (`ffi.rs` 197 + `ab_server.rs` + `mono_host.rs` 293) |
| Rameno B (C#) | 672 (`CoreTypes.cs`) | 397 (`AbGen.Cs` 80 + `AbServer.Cs` 176 + `AbMonoClient` 141) |
| Runner (`run_ab.py`) | — | 315 |
