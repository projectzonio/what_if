---
type: entity
sources:
  - rust/Cargo.toml
  - rust/crates/whatif-time/src/lib.rs
  - rust/crates/whatif-spatial/src/lib.rs
  - rust/crates/whatif-identity/src/lib.rs
  - rust/crates/whatif-revision/src/lib.rs
  - rust/crates/whatif-ffi/src/lib.rs
  - rust/interop-test/WhatIf.TimeInterop/WorldInstantNative.cs
  - rust/interop-test/WhatIf.TimeInterop.Runner/Program.cs
  - decisions/ADR/ADR-016-planet-core-language.md
  - scripts/test.ps1
updated: 2026-11-25
status: provisional
aliases:
  - Rust jádro
  - rust core
  - WorldInstant
  - SpatialState
  - RevisionVector
  - EntityId
  - whatif-ffi
  - cargo
  - A/A kontrola
  - prokládané měření
  - thermal drift
---

# Rust jádro: kontraktní crates (WI-011)

Cargo workspace `rust/`, jen `std`, bez sítě, bez externích crates, `publish = false`. Jazyk je podmíněný A/B testem WI-022 (D-031, ADR-016 část 1): při režii Rustu zůstane jádro v C#. Proto `provisional`.

| crate | co nese | pravidlo |
| --- | --- | --- |
| `whatif-time` | `WorldInstant`, `WorldDuration` (`i128`, q = 1/(1,44 × 10⁹) s, J2000 TT) | přetečení = `Err`, nikdy wrap; nanosekundy jen s explicitním `RoundingMode`; TT/TAI/UTC tu nejsou (ADR-002) |
| `whatif-spatial` | `SpatialState` (rámec, kotva, buňka `[i64;3]`, lokál `[f64;3]`), buňka 2^15 m = návrh | `normalize` je atomický, buňka se sčítá přes `i128`, mimo `i64` vrací `CellOverflow` |
| `whatif-identity` | `EntityId(u128)`, generace a epochy s `checked_next` | šířky ID jsou návrh (B4:60) |
| `whatif-revision` | `HistoryKey`, `StreamKey`, `RevisionVector` | **chybějící složka = neprokázané pokrytí, ne 0** (B3:14); `covers` / `compare` = částečné uspořádání; žádný globální `WorldRevision` |
| `whatif-ffi` | `cdylib`, C ABI pro `WorldInstant` (`i64 hi, u64 lo`), kódy 0/1/2 | žádná panika přes hranici; `rust/interop-test/` ověřuje P/Invoke (mimo `WhatIf.sln`) |

## Jak spustit
- `scripts/test.ps1` (součást `check.ps1`) pouští `cargo test` a sám nastaví toolchain `D:/tools/rust`. Ručně: dot-source `D:/tools/rust/env.ps1` v `powershell -NoProfile -ExecutionPolicy Bypass`. Bez toho `cargo` spadne do MSVC toolchainu bez linkeru ([[agent-harness-traps]]).
- Interop: `cargo build --release` v `rust/`, pak `dotnet run --project rust/interop-test/WhatIf.TimeInterop.Runner/WhatIf.TimeInterop.Runner.csproj`.

## Ověřeno (review 2026-11-25)
Unit testy 13/13. Nezávislá sonda: čas 10^6 × 4 zaokrouhlení, `normalize` 2 × 10^6 a 504 hranic přetečení, `RevisionVector` 3 × 10^5 dvojic s chybějícími složkami, vždy 0 chyb. Neměřeno: výkon (WI-022), V1 vektory času.

## Past: `normalize` a lokální fyzika (review WI-022, 2026-11-25)
`normalize` drží `local` v `[0, 32 768)`. Fyzika sektoru počítá v rovině sektoru kolem nuly (x, z ± 152,87 m, výšky −60 až −51 m), takže výsledek `normalize` se do ní **nesmí vracet bez buňky**: záporná souřadnice by skočila o 32 768 m. V harnessu WI-022 tak po prvním tiku leželo 1 018 ze 4 096 koulí v jedné buňce mřížky. Shodný checksum obou jazyků to neodhalil (stejná chyba v obou); odhalilo to srovnání S1 (20–25 ms) s kernelem K4 téhož kroku (3,5 ms). Z běhů 1 a 2 se o jazyku nic neuzavírá, detail `agent_pool/shared/reviews/WI-022.md`.

## Past: A/B měření po jednom procesu na stranu (review WI-022 kolo 3, 2026-11-25)
Tři běhy A/B testu Rust vs C# neprošly A/A kontrolou (≤ 2 %). Drift stroje jde oběma rameny společně (předehřátí 60 s: 3,45 -> 3,81 ms; sekvenční poloviny 4,65 %, tatáž data prokládaně 0,05 %), pauza 120 s předehřátí ruší a procesy se i v klidu liší o ~1 %. Běh s jedním procesem na stranu projde do 2 % jen v 78,5 % případů (bootstrap 23 procesů, jedna sonda C# na S1a). Řešení pro Rework 3: krátké procesy prokládané po blocích ABBA / BAAB, štítky A1/A2 a B1/B2, A/A z týchž dat jako r. Zadání: `agent_pool/shared/briefs/WI-022.md` Rework 3, data `agent_pool/shared/reviews/WI-022.md` kolo 3. Jazyk dosud neuzavřen.

## Vazby
Kontrakty a ID: [[planetary-engine-research]]. C# generátor, který jádro odebírá po sektorech (D-030): [[what-if-planet-engine]], [[worldgen]]. Projekt: [[what-if-project]].
