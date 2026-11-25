# ADR-003: Gravity composition — specializovaní provideři, jednotné skládání

- **Stav:** Proposed, bod 2 (skládá jen Physics) rozhodnut uživatelem (D-035) — čeká na uživatele: USER-008 detailní gravitace (`decisions/USER_DECISIONS.md:104-109`) · DECISION_LOG (`decisions/DECISION_LOG.md`): D-028, D-035 (RZ-06 / R8 uzavřen); USER-008 (výběr těles) bez D
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-005 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-07 vlastnictví neinerciálních zrychlení (`research/gpt/final_for_orchestrator.md:580-585`)
- **Validace:** V2 Prostor, „gravitace bez duplicity a výpadku“ (`research/gpt/final_for_orchestrator.md:854-858`)
- **Podklad:** MB §1.1, §3.3, §5 (C-07)

## Kontext

- Gravitace je současně vlastnost prostředí a fyzikální příspěvek. Modely zdrojů patří planetární a nebeské doméně, vyhodnocení a skládání univerzální fyzice (`research/gpt/gpt02.md:65`).
- Šablona tohoto ADR dřív doporučovala „sjednocený field provider“. To odporuje integrovanému doporučení: **specializovaní provideři se sdíleným kontraktem vyhodnocení a skládání** (Final §2.2, `research/gpt/final_for_orchestrator.md:166`; PE-005, `:811`). GPT-02 jako celou architekturu zamítá i nezávislé autority skládání a ponechává jen specializaci providerů (`research/gpt/gpt02.md:311`). ADR je opraven podle Final a MB §3.3.
- C-07: Coriolisovo, odstředivé a Eulerovo zrychlení nejsou samostatní environmentální gravitační provideři, vyplývají z kinematiky rámce. Jinak hrozí dvojí aplikace v rotujícím rámci (`research/gpt/final_for_orchestrator.md:179-183`, `:580-585`).

## Rozhodnutí (navrhované)

1. **Specializovaní provideři.** Planetární a astronomické gravitační modely jsou samostatní provideři v doménách, které je vlastní (`research/gpt/final_for_orchestrator.md:166-171`). Gravity Service je primární autorita providerů (`:112`; MB §1.1).
2. **Jednotné skládání a aplikace právě jednou.** Provider vrací gravitační příspěvky, Spatial Runtime dodává kinematiku rámců, Physics zrychlení skládá a aplikuje právě jednou (Final §3.3, `research/gpt/final_for_orchestrator.md:471-475`; §1.3, `:113`; MB §3.3).
3. **Bez zdánlivých sil v provideru.** Provider nesmí vracet efektivní gravitaci s odstředivou složkou (`research/gpt/gpt02.md:186`). Neinerciální korekce aplikuje Physics z kinematiky rámce (`research/gpt/final_for_orchestrator.md:173`, `:580-585`).
4. **Gravitace oddělená od jiných sil.** Odpor atmosféry, tlak záření a tah motoru nejdou přes gravitační API (`research/gpt/final_for_orchestrator.md:185`). Environment dodává podmínky, Entity Mechanics počítá aerodynamickou sílu, Physics ji aplikuje (`:477-481`).
5. **Kontrakt dotazu.** Požadavek: poloha, případně rychlost, rámec, epocha, fidelity, tolerance, politika zdrojů. Odpověď: zrychlení, volitelně potenciál a gradient, rámec, epocha, pokrytí zdrojů, model, revize a odhad chyby (GPT-02 §F2, `research/gpt/gpt02.md:419-450`; MB §3.3).
6. **Úrovně fidelity** Tier 0–4 jsou navržené kategorie, ne tvrzení o existující implementaci (`research/gpt/gpt02.md:551-559`).
7. **Zamítnuto:** zdánlivé síly jako environmentální gravitační provideři (MB §4.1).

## Důsledky

- Samostatné kontrakty `GravitySample`, `EnvironmentSample`, `FrameTransform`, `PhysicalForceContribution`, `WaterSample` (`research/gpt/final_for_orchestrator.md:458-470`).
- Pořadí vyhodnocení sil a integračních podkroků zůstává na vybraném solveru (`research/gpt/gpt02.md:545`; ADR-004).
- Vzorky mají časovou platnost a revizi (ADR-014, PE-016).
- Validace V2 musí ukázat korekci rotace právě jednou a gravitaci bez duplicity a výpadku (`research/gpt/final_for_orchestrator.md:854-858`). Znaménkové konvence C-07 zbývají (MB §5).

## Stav

**Proposed.** PE-005 je ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:811`). Výběr těles s detailním modelem je USER-008. Doporučení: detailní Země, volitelně Měsíc a Mars, ostatní tělesa zjednodušeně s deklarovanou oblastí platnosti (`decisions/USER_DECISIONS.md:104-109`).

## Rozpor ve zdrojích

Kdo skládá gravitaci:

- Final §2.2, tabulka odpovědností: „Gravity composition — Gravity Service“ (`research/gpt/final_for_orchestrator.md:172`).
- Final §1.3: „Gravity composition and application — Physics Runtime“ (`research/gpt/final_for_orchestrator.md:113`). Final §3.3: „Physics composes and applies the resulting accelerations exactly once“ (`:475`). GPT-02 přiřazuje univerzální skládání fyzikálnímu runtime (`research/gpt/gpt02.md:60`, `:650`, `:754`).

MB §1.1 a §3.3 drží Physics Runtime. ADR to přebírá. Gravity Service vlastní providery a podle Final:166 sdílený kontrakt vyhodnocení a skládání, ne samotné skládání. Uživatel potvrdil 2026-11-25 (D-035): skládá jen Physics.

## Zdroje

- `research/gpt/final_for_orchestrator.md:112-113`, `:166-187`, `:458-481`, `:580-585`, `:811`, `:854-858`
- `research/gpt/gpt02.md:60-65`, `:186`, `:311`, `:419-450`, `:545`, `:551-559`, `:650`, `:754`
- MB §1.1, §3.3, §4.1, §5; `decisions/USER_DECISIONS.md:104-109`
