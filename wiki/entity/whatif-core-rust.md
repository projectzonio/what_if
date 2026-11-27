---
type: entity
sources:
  - rust/Cargo.toml
  - rust/crates/whatif-time/src/lib.rs
  - rust/crates/whatif-time/src/astro.rs
  - rust/crates/whatif-time/src/leap.rs
  - rust/crates/whatif-time/tests/v1_vectors.rs
  - rust/crates/whatif-time/tools/gen_v1_vectors.py
  - rust/crates/whatif-time/data/README.md
  - rust/crates/whatif-spatial/src/lib.rs
  - rust/crates/whatif-identity/src/lib.rs
  - rust/crates/whatif-revision/src/lib.rs
  - rust/crates/whatif-ffi/src/lib.rs
  - rust/interop-test/WhatIf.TimeInterop/WorldInstantNative.cs
  - rust/interop-test/WhatIf.TimeInterop.Runner/Program.cs
  - decisions/ADR/ADR-016-planet-core-language.md
  - scripts/test.ps1
  - experiments/core-lang-ab/RESULTS.md
  - experiments/core-lang-ab/run_ab.py
  - experiments/core-lang-ab/rust/src/sim.rs
  - experiments/core-lang-ab/rust/src/ffi.rs
  - experiments/core-lang-ab/csharp/WhatIf.Core.Cs/CoreTypes.cs
  - experiments/core-lang-ab/K2-NORMALIZE-DIAGNOSIS.md
  - agent_pool/shared/reviews/WI-045.md
  - agent_pool/shared/reviews/WI-048.md
updated: 2026-11-27
status: provisional
aliases:
  - Rust jádro
  - rust core
  - WorldInstant
  - časové škály
  - přestupné sekundy
  - LeapTable
  - vektory V1
  - ERFA
  - UT1
  - SpatialState
  - RevisionVector
  - EntityId
  - whatif-ffi
  - cargo
  - A/A kontrola
  - prokládané měření
  - thermal drift
  - A/B test jazyka
  - režie Rustu
  - core-lang-ab
---

# Rust jádro: kontraktní crates (WI-011)

Cargo workspace `rust/`, jen `std`, bez sítě, bez externích crates, `publish = false`. Jazyk jádra je Rust: A/B test WI-022 proti C# režii neukázal (D-032, ADR-016 část 1). `provisional`, protože výkon crates není změřený.

| crate | co nese | pravidlo |
| --- | --- | --- |
| `whatif-time` | `WorldInstant`, `WorldDuration` (`i128`, q = 1/(1,44 × 10⁹) s, J2000 TT) | přetečení = `Err`, nikdy wrap; nanosekundy jen s explicitním `RoundingMode`; `WorldInstant` sám žádný převod na UTC nemá (fiktivní svět, D-037), jen přes `AstroMapping` |
| `whatif-time::astro` | `Tt`, `Tai`, `Tcg`, `Tcb`, `Tdb`, `Ut1` (kvanta od J2000 v téže škále), `Utc` (MJD + kvanta dne, přestupný den 86 401 s / záporný 86 399 s), `AstroMapping` `WorldInstant` <-> `Tt` | škály nejde zaměnit; bez `f64`; TDB−TT a UT1 jsou vstup (`dtdb` ani IERS tu nejsou); L_G, L_B zlomkem, zaokrouhlení jednou `HalfAwayFromZero` |
| `whatif-time::leap` | `LeapTable` z `data/leap-seconds.list` (public domain, expirace 2027-06-28) | po expiraci hodnota s `BeyondExpiry`, před 1972 chyba; `parse` povoluje pouze skoky DTAI `±1` s (jiný skok → `InvalidFormat`, `WI-045`) |
| `whatif-spatial` | `SpatialState` (rámec, kotva, buňka `[i64;3]`, lokál `[f64;3]`), buňka 2^15 m = návrh | `normalize` je `#[inline]` s rychlou cestou `[0, cell_size)` a oddělenou `#[cold]` větví (`normalize_slow`) pro sousední buňky + `i64`/`i128` zálohu, atomický při chybě, `-0.0 -> +0.0`, mimo `i64` vrací `CellOverflow` (`WI-048`) |
| `whatif-identity` | `EntityId(u128)`, generace a epochy s `checked_next` | šířky ID jsou návrh (B4:60) |
| `whatif-revision` | `HistoryKey`, `StreamKey`, `RevisionVector` | **chybějící složka = neprokázané pokrytí, ne 0** (B3:14); `covers` / `compare` = částečné uspořádání; žádný globální `WorldRevision` |
| `whatif-ffi` | `cdylib`, C ABI pro `WorldInstant` (`i64 hi, u64 lo`), kódy 0/1/2 | žádná panika přes hranici; `rust/interop-test/` ověřuje P/Invoke (mimo `WhatIf.sln`) |

## Jak spustit
- `scripts/test.ps1` (součást `check.ps1`) pouští `cargo test` a sám nastaví toolchain `D:/tools/rust`. Ručně: dot-source `D:/tools/rust/env.ps1` v `powershell -NoProfile -ExecutionPolicy Bypass`. Bez toho `cargo` spadne do MSVC toolchainu bez linkeru ([[agent-harness-traps]]).
- Interop: `cargo build --release` v `rust/`, pak `dotnet run --project rust/interop-test/WhatIf.TimeInterop.Runner/WhatIf.TimeInterop.Runner.csproj`.

## Ověřeno (review 2026-11-25)
Unit testy 13/13. Nezávislá sonda: čas 10^6 × 4 zaokrouhlení, `normalize` 2 × 10^6 a 504 hranic přetečení, `RevisionVector` 3 × 10^5 dvojic s chybějícími složkami, vždy 0 chyb. Neměřeno: výkon samotných crates (WI-022 měřil kernely experimentu).

## Časové škály a vektory V1 (WI-026, 2026-11-25)
Všech 21 vektorů ERFA v2.0.1 (BSD-3) se rovná na kvantum, tolerance ERFA se nepoužívá. Nezávisle: 16 převodů přesnými zlomky, 200 000 lineárních převodů, 702 000 a 413 660 převodů UT1 a UTC bez neshody, 11 mutací chyceno (`agent_pool/shared/reviews/WI-026.md`). Tím je splněná podmínka D-021 (D-042: ADR-001 bez podmínky, ADR-002 Accepted). Neporovnáno: SPICE, JPL (odloženo D-039), IERS, ECEF/ECI. Data a licence: `rust/crates/whatif-time/data/README.md`; kontrola `gen_v1_vectors.py --check` potřebuje zdroj v git-ignorovaném `artifacts/tmp/v1-src/`.

**Past UT1:** s `dut1 = UT1 − UTC` mají 23:59:60.x a 00:00:00.x dalšího dne stejné UT1, vstup rozhodnutí nenese. `Ut1::to_utc` proto v obou sekundách vrací `AmbiguousUt1` (první verze tiše vracela čas o 1 s vedle); v mezeře přeskočené sekundy `23:59:59.x` u záporné přestupné sekundy (`−1` s, den `86 399` s) vrací `InvalidUtcSecond`, nikoli `Before1972` (`WI-045`). Jednoznačná cesta: `Ut1::to_tai(dta)` a `Tai::to_utc`.

**Formátování:** `cargo fmt --check -p whatif-time` končí exit 1 jen kvůli starému `lib.rs` (12 rozdílů). Samostatné soubory formátuj `rustfmt --edition 2024 <soubor>`, ne `cargo fmt` (přepsal by i `lib.rs`).

## Past: `normalize` a lokální fyzika (review WI-022, 2026-11-25)
`normalize` drží `local` v `[0, 32 768)`. Fyzika sektoru počítá v rovině sektoru kolem nuly (x, z ± 152,87 m, výšky −60 až −51 m), takže výsledek `normalize` se do ní **nesmí vracet bez buňky**: záporná souřadnice by skočila o 32 768 m. V harnessu WI-022 tak po prvním tiku leželo 1 018 ze 4 096 koulí v jedné buňce mřížky. Shodný checksum obou jazyků to neodhalil (stejná chyba v obou); odhalilo to srovnání S1 (20–25 ms) s kernelem K4 téhož kroku (3,5 ms). Z běhů 1 a 2 se o jazyku nic neuzavírá, detail `agent_pool/shared/reviews/WI-022.md`.

## Past: A/B měření po jednom procesu na stranu (review WI-022 kolo 3, 2026-11-25)
Tři běhy A/B testu Rust vs C# neprošly A/A kontrolou (≤ 2 %). Drift stroje jde oběma rameny společně (předehřátí 60 s: 3,45 -> 3,81 ms; sekvenční poloviny 4,65 %, tatáž data prokládaně 0,05 %), pauza 120 s předehřátí ruší a procesy se i v klidu liší o ~1 %. Běh s jedním procesem na stranu projde do 2 % jen v 78,5 % případů (bootstrap 23 procesů, jedna sonda C# na S1a). Řešení pro Rework 3: krátké procesy prokládané po blocích ABBA / BAAB, štítky A1/A2 a B1/B2, A/A z týchž dat jako r. Zadání: `agent_pool/shared/briefs/WI-022.md` Rework 3, data `agent_pool/shared/reviews/WI-022.md` kolo 3. V Reworku 4 tím A/A prošlo (nejvýš 0,53 %).

## Výsledek A/B testu Rust vs C# (WI-022, 2026-11-25)
Celá cesta: C# generátor -> autorita -> Unity Mono, 4 096 koulí na skutečném sektoru. `experiments/core-lang-ab/` (mimo `WhatIf.sln` i workspace `rust/`), surová data `results/ab_results.json`, přepočet v `agent_pool/shared/reviews/WI-022.md` kolo 5.

| | r = Rust / C# | A/A | mez pravidla |
| --- | ---: | ---: | --- |
| S1a tik, nový sektor každý tik | 1,0073 | ≤ 0,53 % | 1,20 |
| S1b tik, sektor 1× za 60 tiků | 0,9969 | ≤ 0,25 % | 1,05 |
| S2 snímek klienta (dávkové P/Invoke proti Mono) | 0,4288 | ≤ 0,09 % | 1,10 a rozdíl > 0,1 ms |

Pravidlo: **režie NE**, zůstává Rust (D-032). Meze: jeden notebook a jedna zátěž; S2 pravidlo spustit nemohlo (snímek ramene A trvá 0,006 ms); IL2CPP a Burst neměřené; kernely jdou oběma směry (`normalize` Rust 1,84× pomalejší, `RevisionVector` 0,35×; K2 optimalizován ve `WI-048`). Běhy 1–3 a první pokus běhu 4 (cizí zátěž) jsou neplatné.

## Optimalizace Kernel K2 `SpatialState::normalize` (`WI-048`, 2026-11-27)
Diagnostika v `experiments/core-lang-ab/K2-NORMALIZE-DIAGNOSIS.md` ukázala, že příčinou `1,84×` rozdílu v `WI-022` nebyl překlad `f64::floor` vs `vroundsd` (`-C target-cpu=x86-64-v3` bez zrychlení: `161,90 ms` vs `162,74 ms`), protože souřadnice v K2 překročí `[0, 32 768)` jen v ~0,5 % volání. Brzdou byla horká cesta bez `#[inline]`, těžký prolog/epilog (`floor` + `i128`) a zbytečné kopie/zápisy `self`. Přesun rychlé cesty `[0.0, cell_size)` přímo do `#[inline] normalize` a oddělení obecné větve do `#[cold] #[inline(never)] normalize_slow` (s rychlou větví pro sousední buňky a `i64::checked_add` pro `|shift| <= 2^53 - 1`, bez `unsafe`) zkrátilo K2 v krátkém prokládaném ABBA běhu (`kernels`, `warmup_ms = 2000`, `rep_ms = 200`, `n = 20`) z `161,9003 ms` na `102,7198 ms` (`r = 1,8128 -> 1,2050` vůči C# `85,2460 ms`, `−36,6 %`) při bitově shodném `chk = 63944309435621255` (`agent_pool/shared/reviews/WI-048.md`). Zbývající rozdíl `~1,20×` (`~1,7 ns`/volání) nebyl dále rozkládán; plný 20minutový `run_ab.py` nebyl opakován.

Opakování měření: `run_ab.py --selftest`, build podle `measure_build`, `--check-only`, pak bez přepínače (asi 20 min, klidný notebook, jiný ticket `in_progress` = exit 2).

## Vazby
Kontrakty a ID: [[planetary-engine-research]]. C# generátor, který jádro odebírá po sektorech (D-030): [[what-if-planet-engine]], [[worldgen]]. Projekt: [[what-if-project]].
