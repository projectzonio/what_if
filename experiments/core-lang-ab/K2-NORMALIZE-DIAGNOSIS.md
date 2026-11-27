# WI-048: Diagnostika a optimalizace Kernel K2 (`SpatialState::normalize`)

## Shrnutí
V A/B testu `WI-022` (`experiments/core-lang-ab/RESULTS.md:41`) byl Kernel K2 (`10^7` volání `SpatialState::normalize`) v Rustu `1,8379×` pomalejší než v C# (`157,5013 ms` proti `85,6941 ms`).

Diagnostika ukázala, že **příčinou není CRT `f64::floor` vs `vroundsd`**:
1. Překlad s `-C target-cpu=x86-64-v3` sice nahradil `callq floor` za hardwarové `vroundsd`, ale v měření K2 nepřinesl žádné zrychlení (`161,90 ms` default vs `162,74 ms` `x86-64-v3`), protože v K2 (`experiments/core-lang-ab/rust/src/kernels.rs:38-46`) souřadnice překročí hranici buňky `[0, 32768)` jen zhruba v ~0,5 % volání (`+123,5` na ose X každých ~265 kroků, `-45,25` na ose Y každých ~724 kroků, osa Z se nemění).
2. Ztráta vznikala na **horké cestě** uvnitř `SpatialState::normalize` (`rust/crates/whatif-spatial/src/lib.rs:43-87`):
   - `normalize` nebyla označena `#[inline]` a obsahovala rozbalenou smyčku `0..3` se třemi větvemi pro `floor` a `i128` (`__fixdfti`), takže její prolog/epilog ukládal 5 GPR registrů, 5 XMM registrů (`xmm6..xmm10`) a alokoval 112 B na zásobníku.
   - Při každém volání kopírovala `self.cell` a `self.local` do lokálních proměnných a zapisovala je zpět i tehdy, když byly všechny 3 osy v `(0.0, cell_size)`.
   - Na každé ose prováděla před kontrolou rozsahu explicitní bitovou kontrolu `!x.is_finite()`, přestože `x >= 0.0 && x < cell_size` pro konečné `cell_size > 0` samo vylučuje `NaN` i `±∞`.

## Provedená změna (`rust/crates/whatif-spatial/src/lib.rs`)
1. `SpatialState::normalize` a `SpatialState::normalize_default` označeny `#[inline]`:
   - Kontrola `!(cell_size > 0.0 && cell_size < f64::INFINITY)` vrací `Err(SpatialError::InvalidCellSize)`.
   - Rychlá cesta pro všechny 3 osy v `[0.0, cell_size)` se vrací bez kopírování a bez zápisu do `self` (zápis `x + 0.0` pro normalizaci `-0.0 -> +0.0` proběhne pouze pokud je některá osa `== 0.0`).
2. Pomalá cesta oddělena do `#[cold] #[inline(never)] fn normalize_slow(&mut self, cell_size: f64)`:
   - Zachovává atomičnost chyb (zápis do `self.cell`/`self.local` až po úspěchu všech 3 os).
   - Přidána rychlá větev pro sousední buňky `[-cell_size, 0.0)` a `[cell_size, 2.0 * cell_size)` s `i64::checked_add` (bez `floor` a bez `i128`).
   - Pro obecné posuny `|shift| <= 2^53 - 1` používá `i64::checked_add`; `i128` (`__fixdfti`) zůstává jako záložní větev pro velké posuny až do `±2^64`.
3. Doplněny unit testy v `rust/crates/whatif-spatial/src/lib.rs`:
   - normalizace `-0.0 -> +0.0` na rychlé i pomalé cestě,
   - atomičnost při přetečení na ose 2 po změně osy 0,
   - srovnání s referenční `floor` logikou na všech hranicích (`-1e-20`, `±cell_size`, `2*cell_size - ulp`, `±2^63 * cell_size`, `NaN`, `±∞`, neplatné `cell_size`),
   - bitová shoda pro sekvenci 10 000 kroků K2.

## Měření K2 před a po optimalizaci
Krátké prokládané ABBA měření (2 symetrické bloky po 6 procesech: `rs_def`, `rs_v3`, `cs`), `warmup_ms = 2000` (nutné pro dosažení Tier-1 JIT v C# .NET 8 Release), `rep_ms = 200`, `reps = 5` (celkem `n = 20` měření na variantu, priorita `HIGH_PRIORITY_CLASS`, afinita `0x4`).

| Varianta | Stav | Medián (ms) | MAD (ms) | `r` = Rust / C# | Checksum `chk` |
| --- | --- | ---: | ---: | ---: | ---: |
| Rust `default` (`rs_def`) | před | 161,9003 | 3,3594 | 1,8128 | `63944309435621255` |
| Rust `x86-64-v3` (`rs_v3`) | před | 162,7416 | 1,5758 | 1,8222 | `63944309435621255` |
| C# `.NET 8 Release` (`cs`) | před | 89,3102 | 1,6253 | — | `63944309435621255` |
| Rust `default` (`rs_def`) | **po** | **102,7198** | 2,4707 | **1,2050** | `63944309435621255` |
| Rust `x86-64-v3` (`rs_v3`) | **po** | **105,4703** | 0,2374 | **1,2372** | `63944309435621255` |
| C# `.NET 8 Release` (`cs`) | **po** | **85,2460** | 1,2161 | — | `63944309435621255` |

- Zlepšení Rust `default`: `161,90 ms -> 102,72 ms` (`−36,6 %`), poměr vůči C# klesl z `1,81×` na `1,205×`.
- Checksum K2 (`63944309435621255`) je bitově shodný napříč všemi variantami i s hodnotou v `experiments/core-lang-ab/RESULTS.md:49`.

## Meze měření
- Krátké měření v režimu `kernels` (`warmup_ms = 2000`, `rep_ms = 200`, `reps = 5`, `n = 20` vzorků na variantu), nikoli plný 20minutový běh `run_ab.py`; původní `experiments/core-lang-ab/results/ab_results.json` zůstal nezměněn.
- Při nízkém `warmup_ms = 300` (úvodní sonda) C# nestihl v každém procesu povýšit na Tier-1 JIT (medián `181,29 ms`, min `83,41 ms`); s `warmup_ms = 2000` již C# dosáhl stabilního Tier-1 výkonu (`85,25–89,31 ms`, v souladu s `85,6941 ms` v `RESULTS.md:41`).
- Zbývající rozdíl `~1,20×` (`~17 ms` na `10^7` volání, tj. `~1,7 ns` na volání) nebyl dále rozkládán (kandidáti: 64B kopie `SpatialState` v těle smyčky `kernel_k2_normalize`, větvení pro `-0.0`).
