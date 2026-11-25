# WI-022: A/B test jádra — Rust vs C#

> **Upozornění:** běhy 1–3 jsou neplatné — běhy 1 a 2 (degenerovaná zátěž S1, A/A; [`results/invalid_run1.json`](results/invalid_run1.json), [`results/invalid_run2.json`](results/invalid_run2.json)), běh 3 (A/A, drift stroje; [`results/invalid_run3.json`](results/invalid_run3.json) a [`results/invalid_run3_summary.md`](results/invalid_run3_summary.md)) — viz `agent_pool/shared/reviews/WI-022.md` kola 1 a 3. První pokus běhu 4 skončil uprostřed S1a s exit 2 kvůli cizí zátěži (> 2 rušené procesy na štítek: `A1=3, A2=2, B1=3, B2=2`) a je archivován v [`results/invalid_run4.json`](results/invalid_run4.json).

## Platný výsledek (běh 4, prokládané bloky, Rework 4)

- **Verdikt:** `pravidlo: režie NE, kvůli S1b r=0.9969 <= 1.05, S1a r=1.0073 <= 1.20, S2 r=0.4288 (rozdíl -0.0084 ms).`
- **Surová data:** [`results/ab_results.json`](results/ab_results.json) (85 520 B ≤ 1 MB) a [`results/summary.md`](results/summary.md).
- **Trvání běhu:** 1 178,06 s (≤ 1 800 s), **vyloučený podíl (`excluded_fraction`):** 0,0 %, **klid před startem (`idle_busy_pct`):** 1,29 % (≤ 5,0 %).
- **Poznámka k P99 / max (pravidlo se nemění):** v S1a a S1b má C# vyšší ocasní latence tiku (S1a P99 4,4755 vs 4,1053 ms, P99.9 5,2504 vs 4,5428 ms, max 5,8406 vs 5,7341 ms; S1b P99 4,0384 vs 4,0234 ms, P99.9 4,4966 vs 4,2472 ms, max 5,8299 vs 5,6596 ms); v S2 má Rust nižší medián, P99 i P99.9 a max srovnatelné (2,0202 vs 1,9978 ms).

### A/A kontrola (prokládaná, 8 bloků, 16 opakování na štítek, práh ≤ 2,00 %) a rušené procesy (> 18 %)

| Scénář | `aa_A` (%) | `aa_B` (%) | Šum (%) | Stav | Rušené (`A1/A2/B1/B2`) |
| --- | ---: | ---: | ---: | --- | --- |
| S1A | 0,26 % | 0,53 % | 0,53 % | PASS | 0/1/1/0 |
| S1B | 0,25 % | 0,04 % | 0,25 % | PASS | 0/0/0/0 |
| S2 | 0,07 % | 0,09 % | 0,09 % | PASS | 0/0/0/0 |

### Hlavní výsledky (S1a, S1b, S2)

| Scénář | Rust med (ms) | Rust MAD (ms) | Rust P50 / P99 / P99.9 / max (ms) | C# med (ms) | C# MAD (ms) | C# P50 / P99 / P99.9 / max (ms) | `r` = Rust/C# | `r_parovy` (rozpětí) |
| --- | ---: | ---: | --- | ---: | ---: | --- | ---: | --- |
| S1A | 3,7613 | 0,0290 | 3,7596 / 4,1053 / 4,5428 / 5,7341 | 3,7339 | 0,0344 | 3,7281 / 4,4755 / 5,2504 / 5,8406 | **1,0073** | 1,0127 (0,9925–1,0231) |
| S1B | 3,7045 | 0,0086 | 3,7070 / 4,0234 / 4,2472 / 5,6596 | 3,7162 | 0,0106 | 3,7195 / 4,0384 / 4,4966 / 5,8299 | **0,9969** | 0,9973 (0,9866–1,0051) |
| S2 | 0,0063 | 0,0000 | 0,0062 / 0,0067 / 0,0083 / 2,0202 | 0,0146 | 0,0001 | 0,0145 / 0,0166 / 0,0226 / 1,9978 | **0,4288** | 0,4319 (0,4270–0,4472) |

### Špička paměti (`peak_ws_bytes`, u A součet obou procesů)

| Scénář | Rameno A: Rust (B / MiB) | Rameno B: C# (B / MiB) |
| --- | ---: | ---: |
| S1A | 30 392 320 B (28,98 MiB) | 35 704 832 B (34,05 MiB) |
| S1B | 30 334 976 B (28,93 MiB) | 35 758 080 B (34,10 MiB) |
| S2 | 24 711 168 B (23,57 MiB) | 24 604 672 B (23,46 MiB) |

### Kernely (informativně, bez vlivu na pravidlo; `sys_busy_pct` A = 13,13 %, B = 13,23 %)

| Kernel | Rust med (ms) | C# med (ms) | `r` = Rust/C# |
| --- | ---: | ---: | ---: |
| K1 | 5,6760 | 5,0563 | 1,1226 |
| K2 | 157,5013 | 85,6941 | 1,8379 |
| K3 | 86,8618 | 245,1550 | 0,3543 |
| K4 | 210,8990 | 213,7844 | 0,9865 |
| K6 | 15,0798 | 18,2124 | 0,8280 |

## Ruční ověření z `results/ab_results.json`

- **Shoda `chk` a zátěže mezi všemi procesy:**
  - Bitová shoda checksumů před startem: `s1a` = `s1b` = `912841648926506305`, `k1` = `240000000000000`, `k2` = `63944309435621255`, `k3` = `1`, `k4` = `944204007284481728`, `k6` = `7112309711524855808`, `s2_rust` = `s2_cs` = `6757051913756517157`.
  - Všech 32 procesů S1a a 32 procesů S1b má jednotné `chk = 6745801294582015309`, všech 32 procesů S2 má jednotné `chk = 6757051913756517157`.
  - Všech 32 procesů S1a i 32 procesů S1b má identickou zátěž prvního světa: `workload_start = {"collision_pairs": 183, "max_cell_occupancy": 7, "out_of_sector": 0}` (obsazení 7 ≤ 64, mimo sektor 0 = 0,00 % ≤ 1 %) a `workload_end = {"collision_pairs": 13, "max_cell_occupancy": 5, "out_of_sector": 26}` (obsazení 5 ≤ 64, mimo sektor 26/4096 = 0,63 % ≤ 1 %). Druhý svět je v obou ramenech **nezměřený**.
- **Doba opakování:** `rep_total_ms_min` = 865,814 ms (S1a) a 878,661 ms (S1b), obě ≥ 500 ms. U S2 nejmenší `reps * frames_per_rep` = 619,30 ms ≥ 500 ms.
- **Počet opakování, čas a vyloučení:** 16 opakování na štítek (`A1`, `A2`, `B1`, `B2`) v každém scénáři, `elapsed_s` = 1 178,06 s ≤ 1 800 s, `excluded_fraction` = 0,0.

## Informativní metriky (build, velikost výstupů, počty řádků)

### Časy buildu (`run_ab.py --measure-build`)

| Rameno | Čistý build (s) | Inkrementální build (s) |
| --- | ---: | ---: |
| A: Rust (`cargo build --release`) | 5,588 | 6,280 |
| B: C# (`AbGen.Cs` + `AbServer.Cs` + `mcs` `AbMonoClient`) | 10,699 | 5,248 |

### Velikosti výstupních binárek (`meta.sizes_kb`)

| Soubor | Velikost (KB) |
| --- | ---: |
| `ab_server.exe` | 534,3 |
| `ab_core.dll` | 1 229,9 |
| `mono_host.exe` | 359,5 |
| `AbGen.Cs.exe` | 135,5 |
| `AbServer.Cs.exe` | 135,5 |
| `WhatIf.Core.Cs.dll` | 15,5 |
| `AbMonoClient.exe` | 8,0 |

### Počty řádků kódu (`meta.loc`)

| Část | Jádro (řádky) | Hranice / host / runner (řádky) |
| --- | ---: | ---: |
| Rameno A (Rust) | 529 (`sim.rs` + `kernels.rs`) | 490 (`ffi.rs` 197 + `ab_server.rs` + `mono_host.rs` 293) |
| Rameno B (C#) | 672 (`CoreTypes.cs`) | 397 (`AbGen.Cs` 80 + `AbServer.Cs` 176 + `AbMonoClient` 141) |
| Runner (`run_ab.py`) | — | 389 |

## Historie: běh 3 (rework 2, ostré měření — neplatný běh, exit 3)

- **Výsledek pravidla:** **NEPLATNÝ BĚH / NEZMĚŘENO** — A/A kontrola neprošla ani po 3 pokusech (`aa_valid: false`, `verdict: null`, exit 3 dle protokolu).
- **Surová data (archiv):** [`results/invalid_run3.json`](results/invalid_run3.json) (14 456 B ≤ 1 MB) a [`results/invalid_run3_summary.md`](results/invalid_run3_summary.md).
- **Trvání běhu:** 729,83 s (≤ 1 800 s), vyloučený podíl: 0 %, klid před startem (`idle_busy_pct`): 3,0 %.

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
