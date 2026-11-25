# WI-022: A/B test jádra — Rust vs C#

**Verdikt:** `pravidlo: režie NE, kvůli S1b r=0.8282 <= 1.05, S1a r=0.8126 <= 1.20, S2 r=2.1887 (rozdíl 0.0252 ms).`

- Všechny checksumy (S1a, S1b, S2, K1–K4, K6) jsou mezi rameny A (Rust) a B (C#) **bitově shodné**.
- **P99 / max (GC pauzy):** C# má horší P99 i maximum u S1a (42,37 ms v běhu 2, 62,33 ms v běhu 1 vs Rust 30,02 ms / 29,62 ms) i S1b (36,43 ms v běhu 2 vs Rust 23,07 ms). Pravidlo se tím nemění.
- **Poznámka k A/A kontrole:** V běhu 1 nevyšla A/A kontrola u S1a (6,90 %) a S2 (2,84 %). Podle pokynu bylo měření jednou zopakováno (obě sady uloženy v `results/`). V běhu 2 prošly S1b (0,25 %) i S2 (0,08 %) pod 2 %, u S1a zůstalo 7,01 % (první spuštění `AbServer.Cs` M1 = 26,01 ms vs druhé M2 = 24,31 ms); protože oba běhy dávají shodný výsledek daleko od prahů (`r ≈ 0,81–0,83` u S1, rozdíl `~0,025 ms` u S2), nebylo nutné další kolo.
- **Poznámka k K1:** Rust `checked_add` v konstantní smyčce `10^7` LLVM složil na konstantu (`0,0000 ms`); K1 je pouze informativní kernel.
- **Poznámka k Unity Mono:** `MonoBleedingEdge/bin/mono.exe` je 32bitová binárka (`0x14C`), kdežto `EmbedRuntime/mono-2.0-bdwgc.dll` je 64bitová (`0x8664`) a `D:/tools/rust` má cíl `x86_64-pc-windows-gnu`. S2 proto běží přes `mono_host.exe` přímo nad 64bitovým `EmbedRuntime/mono-2.0-bdwgc.dll`.

## Běh 2 (hlavní, `results/ab_results.json`)

### A/A kontrola (běh 2)
| Scénář | M1 (ms) | M2 (ms) | Rozdíl % | Stav |
| --- | ---: | ---: | ---: | --- |
| S1a | 26.0084 | 24.3054 | 7.01% | FAIL |
| S1b | 24.3131 | 24.2522 | 0.25% | PASS |
| S2  | 0.0208 | 0.0207 | 0.08% | PASS |

### Hlavní výsledky (běh 2, A-B-B-A, 30 opakování na rameno)
| Scénář | Rust med (ms) | Rust MAD | Rust P99 | Rust max | C# med (ms) | C# MAD | C# P99 | C# max | r = Rust/C# |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| S1a (sektor každý tik) | 20.3275 | 0.1666 | 30.0227 | 30.0227 | 25.0146 | 0.6210 | 42.3691 | 42.3691 | **0.8126** |
| S1b (sektor 1/60 tiků) | 20.5607 | 0.2761 | 23.0660 | 23.0660 | 24.8264 | 0.2499 | 36.4275 | 36.4275 | **0.8282** |
| S2 (Unity Mono batch) | 0.0464 | 0.0015 | 0.0685 | 0.0685 | 0.0212 | 0.0006 | 0.0323 | 0.0323 | **2.1887** |

Informativně S2 jednotlivá volání (4096×): Rust med = 0.0554 ms, C# med = 0.0483 ms (r = 1.1465).

### Kernely (běh 2, informativně)
| Kernel | Rust med (ms) | C# med (ms) | r = Rust/C# |
| --- | ---: | ---: | ---: |
| K1 (čas 10^7) | 0.0000 | 5.2017 | 0.0000 |
| K2 (`normalize` 10^7) | 51.1340 | 86.1945 | 0.5932 |
| K3 (`RevisionVector` 64) | 89.1470 | 251.6322 | 0.3543 |
| K4 (krok ostrova 60×) | 208.7684 | 208.6498 | 1.0006 |
| K6 (SoA 10^6) | 17.0051 | 18.2811 | 0.9302 |

## Běh 1 (původní, `results/ab_results_run1.json`)

- **A/A kontrola:** S1a 6.90% (FAIL), S1b 0.33% (PASS), S2 2.84% (FAIL).
- **Hlavní výsledky:** S1a Rust `20.6925 ms` (P99 `29.6193`) vs C# `24.9578 ms` (P99 `62.3275`), `r = 0.8291`; S1b Rust `20.2992 ms` (P99 `28.1395`) vs C# `24.2954 ms` (P99 `28.0723`), `r = 0.8355`; S2 Rust `0.0447 ms` vs C# `0.0201 ms`, `r = 2.2282` (rozdíl `+0.0246 ms`).
- **Verdikt běhu 1:** `pravidlo: režie NE, kvůli S1b r=0.8355 <= 1.05, S1a r=0.8291 <= 1.20, S2 r=2.2282 (rozdíl 0.0246 ms).`

## Informativní metriky (kód a výstupy)
- **Řádky kódu (jádro vs hranice):**
  - Rust jádro (`sim.rs` + `kernels.rs`): `490` řádků; hranice FFI/SHM (`ffi.rs`): `169` řádků; runner/host (`ab_server.rs` + `mono_host.rs`): `239` řádků.
  - C# jádro (`CoreTypes.cs`): `630` řádků; SHM generátor (`AbGen.Cs`): `75` řádků; server (`AbServer.Cs`): `139` řádků; Mono klient (`AbMonoClient`): `134` řádků.
- **Velikosti výstupů:** `ab_server.exe` 526,4 KB, `ab_core.dll` 1223,3 KB, `mono_host.exe` 352,6 KB, `AbGen.Cs.exe` 135,5 KB, `AbServer.Cs.exe` 135,5 KB, `WhatIf.Core.Cs.dll` 14,5 KB, `AbMonoClient.exe` 7,5 KB.
