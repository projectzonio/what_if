# Architecture Decision Records

ADR-001..015 rozepisují schválený návrh baseline `architecture/MASTER_BASELINE.md` (MB) do jednotlivých rozhodnutí. Nejsou novým výzkumem. Citují jen `research/gpt/**`, blokátory `architecture/blockers/B1..B4`, MB a `decisions/USER_DECISIONS.md` (UD). Registr PE-001..020: `decisions/PE_REGISTER.md`.

**Žádné ADR není `Accepted`.** Přijetí dělá jen uživatel (`AGENTS.md`, Sources). Stavy:

- **Proposed** — rozhodnutí čeká na uživatele (USER-xxx nebo OQ-xx v MB §10 nebo UD). Odkaz je v hlavičce ADR.
- **Proposed (conditional)** — žádné rozhodnutí uživatele ADR přímo neblokuje. Přijetí podmiňuje validace V1–V8 (MB §9) a benchmark brány (`research/gpt/final_for_orchestrator.md:893-905`).

Každé ADR má oddíly Kontext / Rozhodnutí (navrhované) / Důsledky / Stav / Zdroje. Čísla v ADR jsou návrh, nezměřeno.

| ADR | Rozhodnutí | Navrhovaný směr | PE | C / INT | Blokátor | Validace | Stav | Čeká na |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [ADR-001](ADR-001-kanonicka-reprezentace-casu.md) | Kanonická reprezentace času | `i128 WorldInstant`; epocha a kvantum návrh | PE-001, PE-002 | C-02 čas; INT-01 | – | V1 | Proposed | OQ-04 |
| [ADR-002](ADR-002-astronomicke-casove-konverze.md) | Astronomické časové konverze | Světový čas autoritativní, astronomický čas mapováním u konzumenta | PE-002, PE-004 | C-02 čas | – | V1, V2 | Proposed | OQ-04, USER-001, OQ-33 |
| [ADR-003](ADR-003-gravity-composition.md) | Gravity composition | Specializovaní provideři, Physics skládá a aplikuje právě jednou | PE-005 | C-07 neinerciální zrychlení | – | V2 | Proposed | USER-008 |
| [ADR-004](ADR-004-physics-backend.md) | Physics backend | Vlastnictví nezávislé na backendu; volba backendu po měření | PE-006, PE-012 | INT-11 | B1 | V3, V5 | Proposed | OQ-19; jazyk jádra (ADR-016, mimo scope) |
| [ADR-005](ADR-005-ecs.md) | ECS | Kanonická obálka entity; ECS jen interně | PE-007, PE-008 | INT-06 | B4 | V5, V8 | Proposed (conditional) | — (jazyk jádra otevřený bod) |
| [ADR-006](ADR-006-region-boundary-physics.md) | Fyzika na hranicích regionů | Grant ostrova oddělený od regionu; halo + swept; protokol B1 | PE-006, PE-017 | C-01 epochy, C-06 kolize; INT-02, INT-08 | B1 | V3 | Proposed | OQ-06, OQ-19 |
| [ADR-007](ADR-007-environment-grid.md) | Environmentální mřížka | Kontrakt verzovaného vzorku; topologie mřížky otevřená | PE-004, PE-016 | INT-09, INT-12 | B3, B4 | V2, V7 | Proposed | USER-006, OQ-18, OQ-05 |
| [ADR-008](ADR-008-persistence.md) | Perzistence a obnova | Journal + doménové snapshoty; kauzální řez B2 | PE-013, PE-019 | C-09 obnova; INT-07 | B2 | V5 | Proposed | USER-009, OQ-24 |
| [ADR-009](ADR-009-ownership-coordinator.md) | Ownership Coordinator | Tři oddělené operace přenosu a tři fencingové identity | PE-012 | C-01 epochy, C-05 migrace | B1, B2, B3 | V3, V5 | Proposed (conditional) | — (otevřené K9/R7) |
| [ADR-010](ADR-010-distributed-time.md) | Distribuovaný čas | Osa na větev + regionální watermarky | PE-001, PE-003, PE-009 | C-03 rychlost času; INT-01, INT-10 | B1, B2, B3 | V1 | Proposed | USER-002, USER-003 |
| [ADR-011](ADR-011-networking.md) | Síťová vrstva | Kontrakt replikace; transport po USER-010 a měření | PE-015 | INT-10 | B3, B4 | V8 | Proposed | USER-010, USER-003 |
| [ADR-012](ADR-012-wire-format.md) | Wire format | Verzované schéma; relativní kód času se stejnou sémantikou | PE-002, PE-015 | C-02 čas | B1, B2, B3 | V5, V8 | Proposed | OQ-04, USER-010 |
| [ADR-013](ADR-013-world-mutation.md) | Mutace světa | Commit → konvergence → aktivace; `RevisionVector` | PE-011 | C-04 revize; INT-03 | B3 | V4 | Proposed | USER-005 |
| [ADR-014](ADR-014-environment-fidelity.md) | Fidelity a mezidoménové přechody | Přechod s bilancí a jedním rozhodnutím; transakce/sága | PE-014, PE-016, PE-018 | C-08 fidelity; INT-05, INT-09, INT-12 | B4 | V6, V7 | Proposed | OQ-18, USER-004..007 |
| [ADR-015](ADR-015-cross-platform-determinism.md) | Determinismus | D1–D3 po doménách | PE-010 | INT-04 | B2 | V5 | Proposed | OQ-32, OQ-24 |

## Poznámky

- **Pojmenování** podle MB §7: `HistoryKey = (WorldId, BranchId)`, `StreamKey = (HistoryKey, AuthorityKind, AuthorityId, Generation)`, generace ostrova `island_generation` (K1–K3). C-ID se uvádí vždy s tématem, protože GPT dokumenty používají C-0N jako vlastní čísla (MB §8 R5).
- **Rozpory uvnitř `research/gpt`** zachycené v ADR: R1 kvantum času (ADR-001), R2 čas ostrova (ADR-010), R3 autorita fyzikálního stavu (ADR-006), R4 `WorldRevision` (ADR-013), R6 skalární pole plánovače (ADR-014), R7 pořadí fencingu (ADR-009). Nový: kdo skládá gravitaci, Final:172 proti Final:113 a `:475` (ADR-003).
- **Jazyk jádra** (ADR-016, WI-012) do tohoto souboru ADR nepatří. ADR-004, ADR-005 a ADR-015 ho uvádějí jako otevřený bod.
- **Mezery:** PE-019 (větvení) a PE-020 (přetížení) nemají vlastní ADR (`decisions/PE_REGISTER.md`).
