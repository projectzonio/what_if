---
type: concept
sources:
  - research/gpt/final_for_orchestrator.md
  - architecture/MASTER_BASELINE.md
  - architecture/README.md
  - architecture/blockers/
  - integration/INTERFACE_CONTRACTS.md
  - decisions/USER_DECISIONS.md
  - decisions/DECISION_LOG.md
  - decisions/ADR/
  - decisions/ADR/README.md
  - decisions/ADR/ADR-017-workshop-bidirectional-units.md
  - decisions/PE_REGISTER.md
  - audit/CONFLICTS.md
  - audit/OPEN_QUESTIONS.md
updated: 2026-12-05
status: provisional
aliases:
  - master architecture baseline
  - MASTER_BASELINE
  - blokátory
  - PE-001
  - PE registr
  - decision log
  - rejstřík rozhodnutí
  - ADR planetárního jádra
  - cross-island
  - kauzální řez
  - revision vector
  - physics island
  - world mutation lifecycle
---

# Planetary Engine: architektonický výzkum a baseline (stav 2026-11-25)

Jeden perzistentní logický svět, sdílený čas a prostor, více specializovaných simulačních domén, nezávisle spravované fyzikální ostrovy a distribuovaná regionální autorita (`final_for_orchestrator` §1.1). Stav: **návrh baseline hotový (WI-006), ADR-001..015 schválené jako dokumenty (WI-010), Accepted jen pět z nich (001, 002, 008, 010, 013) a k nim ADR-016; nic není Accepted bez rozhodnutí uživatele**.

- **Zdroje:** platí jen `research/gpt/` ([[source-precedence]]). `audit/` a `integration/` vznikly z nástřelů W01–W09 a slouží jen jako rejstřík ID.
- **Osm návrhů GPT** (čas, gravitace, regiony×ostrovy, identita entity, mutace, scheduler, determinismus, fidelity) jsou podmíněně přijaty jako základ (final §2). Registr PE-001..020 se stavy: final §7 (`final_for_orchestrator.md:807-826`).
- **Blokátory B1–B4** (`architecture/blockers/`, WI-018/WI-004/WI-019/WI-005): autorita interakce mezi ostrovy (PE-017), kauzální obnova (PE-013), aktivace mutací (PE-011), přechody mezi doménami a větvení (PE-014/018/019).
- **`architecture/MASTER_BASELINE.md`** (WI-006, 2026-11-24) je místo, kde žije sjednocený stav:
  - jeden model vlastnictví pro čas, fyziku, mutace a perzistenci (§2), sdílené kontrakty (§3);
  - registr PE se stavy (§4: 15 Accepted-conditional, 5 Needs research = PE-013, 017, 018, 019, 020);
  - C-01..C-09 (§5) a INT-01..12 (§6), rozpory blokátorů K1–K9 (§7), rozpory uvnitř `research/gpt` R1–R8 (§8; R8 „kdo skládá gravitaci“ je v doplňku na konci souboru, uzavřeno D-035: Physics);
  - validace V1–V8 a benchmark brány (§9), rozhodnutí uživatele (§10).
  - Od WI-023 (2026-11-25) je MB srovnaná s `DECISION_LOG.md`: rozhodnuté položky nesou D-xxx (USER-001 = D-037, USER-002, 003, 004, 005, 009; OQ-04 = D-021, podmínka vektorů splněna WI-026), otevřené jsou USER-006, 007, 008, 010 a OQ-06, 18, 19, 24, zbytek 32 a 33 (D-036: ERFA + přestupné sekundy povoleny, WI-026; D-039: SPICE/JPL odloženo). Co s ostrovem, který 1× nestíhá, zůstává otevřené (PE-020).
  - **Pravidlo úprav:** do MB, B1–B4 a UD se píše jen uvnitř existujících řádků nebo za konec souboru; míří na ně odkazy `soubor:řádek` z ADR, PE_REGISTER, DECISION_LOG a wiki.
  - Mapa složky a pořadí čtení: `architecture/README.md`.
- **Pojmenování (MB §7 K1–K3, ve WI-023 sjednoceno i v B3 a B4):** `StreamKey` (z B2, obecný), `HistoryKey` (WorldId/BranchId), generace ostrova z B1. Každé rozhodnutí B1/B3/B4 je druh `CommitRecord` z B2 (K6).
- **Pozor na C-ID:** Final §4 používá registr C-01..09, ale GPT-0N číslují vlastní problémy jako C-0N (GPT-04 má vlastní C-01..C-08). U C-ID vždy uvádět i téma (MB §8 R5).
- **`integration/INTERFACE_CONTRACTS.md`** je od WI-006 index kontraktů jen z `research/gpt` a B1–B4.
- **ADR** `decisions/ADR/` jsou úplná ADR-001..017 (001..015 WI-010, schváleno 2026-11-24, `agent_pool/shared/reviews/WI-010.md`; ADR-017 WI-037, review schválena 2026-11-27, `agent_pool/shared/reviews/WI-037.md`; stav ADR-017: směr Accepted D-044 bod 2, technický kontrakt bod 3 Accepted D-045, prahy a timeouty návrh, nezměřeno; stavy všech ADR `decisions/ADR/README.md`); registr PE-001..020 se stavy a ADR je `decisions/PE_REGISTER.md`. Přijaté podle rozhodnutí 2026-11-24: ADR-001 (i128, J2000 TT, q = 1/(1,44 × 10⁹) s; od 2026-11-25 bez podmínky vektorů, D-042), ADR-002 (astronomické převody u konzumenta, D-042; IERS, relativistická konvence a umístění převodů otevřené), ADR-008 (USER-009 cíle obnovy), ADR-010 (čas serveru 1:1, jedna rychlost, svět bez zrychlení a bez bublin i v kampani; manipulace času jen v Zonio simulacích mimo What If, D-029/D-040; návrat bubliny T1–T7 bez předmětu, `decisions/ADR/ADR-010-distributed-time.md` § Stav), ADR-013 (stavby v jednom regionu, ekonomika v regionálním žurnálu). Ostatní Proposed. ADR-003 už není „sjednocený field provider“: specializované providery, skládání ve Physics (Final §2.2/§3.3). ADR-016 (WI-012, 2026-11-25): jazyk jádra Rust (A/B test WI-022: režie NE, D-032), C# generátor na serveru na vyžádání; kód kontraktů [[whatif-core-rust]]. ADR-017 (WI-037, 2026-11-27): směr obousměrného sestavování jednotek v Dílně Reality 1 Accepted (`D-044` bod 2), technický zápisový kontrakt (bod 3) Accepted od 2026-11-29 (`D-045`; prahy návrh, nezměřeno; viz [[workshop]]). Rozpor R8 (kdo skládá gravitaci, Final:172 vs :475) je RZ-06 v `decisions/DECISION_LOG.md`.
- **`decisions/DECISION_LOG.md`** (WI-021, schváleno 2026-11-24) je jediný rejstřík rozhodnutí: D-001..D-043 se zdrojem a stavem (platí / nahrazeno / rozpor), rozpory RZ-01..RZ-07 s oběma citacemi, vazba ADR -> D a pokrytí grepu rozhodnutí v `research/gpt` a `research/claude`. Nové rozhodnutí uživatele = nový řádek D-xxx + značka v `USER_DECISIONS.md` na konec existujícího řádku (ADR odkazují na čísla řádků UD). D-029 (2026-11-25) uzavřelo RZ-03 a RZ-05: What If (online i kampaň) jede na čase serveru bez manipulace a bublin, zrychlení jen v Zonio labu. RZ-04 uzavřelo D-034 (klient je jen původce příkazů), RZ-06 uzavřelo D-035 (gravitaci skládá jen Physics; výběr těles USER-008 otevřený). RZ-07 (zastaralá MB) uzavřel WI-023; při rozdílu textu platí DECISION_LOG.
- **Rozhodnuto 2026-11-24** (`decisions/USER_DECISIONS.md` „Rozhodnutí 2026-11-24“): jazyk jádra **Rust** (D-018, jako Final; potvrzeno A/B testem WI-022 proti C#, D-031 a D-032: režie NE, C++ není kandidát; Unity přes C ABI + P/Invoke; C# kód planety a WorldGenu se v první etapě neportuje, D-030: generátor na serveru na vyžádání, Rust bere verzované sektory s hashem), čas serveru 1:1 s reálným časem bez zrychlení, `WorldInstant` i128 + J2000 TT + q = 1/(1,44 × 10⁹) s, nulová ztráta potvrzených transakcí, ekonomika v regionálním žurnálu, stavby v jednom regionu. Dílna dvojí: [[workshop]].
- **Otázky pro uživatele:** `decisions/USER_DECISIONS.md` (USER-001..010, OQ bez opory v gpt vypuštěny) a MB §10.

Kód planetárního enginu a generátoru: [[what-if-planet-engine]], [[worldgen]]. Přehled projektu: [[what-if-project]].
