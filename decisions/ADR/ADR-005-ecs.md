# ADR-005: ECS jako interní strategie runtime

- **Stav:** Proposed (conditional) — podmínky: validace V5 a V8 (MB §9), benchmark brány Physics a Scheduler (`research/gpt/final_for_orchestrator.md:893-905`); jazyk jádra = Rust (USER_DECISIONS 2026-11-24, `decisions/USER_DECISIONS.md:9`; ADR-016 zapíše WI-012), volba ECS knihovny zůstává Proposed · DECISION_LOG (`decisions/DECISION_LOG.md`): D-018 (jazyk Rust)
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-007, PE-008 (`decisions/PE_REGISTER.md`)
- **Rozpory:** INT-06 komponentová autorita (`research/gpt/final_for_orchestrator.md:602`)
- **Validace:** V5 Determinismus a obnova, V8 Klient (MB §9)
- **Podklad:** MB §3.5; B4 (`architecture/blockers/B4-cross-domain-transitions.md`)

## Kontext

- Entita zůstává týmž logickým objektem při změně solveru, regionu, fidelity, rámce, procesu, Unity reprezentace i větve (Final §2.4, `research/gpt/final_for_orchestrator.md:224-240`; MB §3.5).
- Kanonická entita nesmí být univerzální struktura tuhého tělesa, Unity GameObject, ECS archetyp ani síťový snapshot (`research/gpt/gpt04.md:25`).
- ECS identifikátor se po zániku entity může recyklovat. Trvalý identifikátor nesmí tiše označit jiný logický objekt (`research/gpt/gpt04.md:212-214`).
- GPT-04 porovnává univerzální strukturu, čisté ECS a kanonickou obálku. Čisté ECS nedefinuje historický stav ani externí serializaci (`research/gpt/gpt04.md:496-519`, `:555-569`).

## Rozhodnutí (navrhované)

1. **Kanonická obálka entity** (GPT-04 alternativa C) je vnější kontrakt identity a perzistence. **ECS zůstává implementační strategií uvnitř runtime** a nestává se externím kontraktem identity ani perzistence (`research/gpt/gpt04.md:571-573`).
2. **Trvalé `EntityID` je neměnné.** ECS handle je dočasná runtime reference mapovaná na `EntityID`. Smí se alokovat a recyklovat (`research/gpt/gpt04.md:214`, `:679`).
3. **Veřejný kontrakt entity nezávisí na Bevy ECS, Flecs, Rapieru ani jiném frameworku** (`research/gpt/gpt04.md:923`).
4. **Stav je agregát s explicitně vlastněnými podstavy.** Každá nezávisle autoritativní část nese verzi a časovou platnost. Jediný globální `state_version` se nepoužívá (`research/gpt/final_for_orchestrator.md:241-256`; MB §3.5). Kandidátní typy `StateKey`, `ComponentState`, `WriteAuthority` a lifecycle s `LifecycleEvent` jsou v B4 (B4:13-24, B4:58-63).
5. **Volba ECS knihovny nebo vlastního SoA uložiště** je výkonové rozhodnutí uvnitř runtime. Šablona uváděla „benchmark Bevy / Flecs / SoA“. `research/gpt` takový benchmark nepředepisuje. Měří se v branách Physics a Scheduler (`research/gpt/final_for_orchestrator.md:893-905`).

## Důsledky

- Runtime systémy mapují trvalý model do vlastních ECS a solverových reprezentací (`research/gpt/gpt04.md:536`). Mapování `EntityID ↔ handle` je součást runtime checkpointu, ne trvalého stavu (ADR-008).
- Odstranění schopnosti nesmí tiše smazat trvalou historii (`research/gpt/gpt04.md:918-921`).
- Formát a generátor ID entit vyžadují samostatné rozhodnutí (B4:60; GPT-04 §J1, `research/gpt/gpt04.md:1420`). Jedinečnost napříč větvemi patří k PE-007 a PE-019.
- Komponentová autorita (INT-06) se váže na `WriteAuthority` na rozsah (B4:17-19). GPT-04 a Final se liší ve vlastníkovi integrovaného fyzikálního stavu (R3, MB §8). Řeší ADR-006.

## Stav

**Proposed (conditional).** PE-007 a PE-008 jsou ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:813-814`). Žádné rozhodnutí uživatele z UD se tohoto ADR přímo netýká. Podmínkou přijetí je V5 (replay a obnova podle garancí; `:871-876`), V8 (klient nesmí být autoritou; `:888-892`) a výkonové brány. Přijetí dělá jen uživatel.

## Otevřené body

- **Jazyk jádra.** Rust (USER_DECISIONS 2026-11-24, `decisions/USER_DECISIONS.md:9`; ADR-016 zapíše WI-012). ECS je implementační strategie uvnitř Rustu, ne externí kontrakt identity ani perzistence (`research/gpt/gpt04.md:573`). Konkrétní ECS knihovna a determinismus zůstávají Proposed.
- Formát `EntityID` a generátor (B4:60).

## Zdroje

- `research/gpt/gpt04.md:25`, `:212-214`, `:496-519`, `:555-573`, `:536`, `:679`, `:918-923`, `:1420`
- `research/gpt/final_for_orchestrator.md:224-256`, `:602`, `:813-814`, `:871-876`, `:888-905`
- B4:13-24, B4:58-63; MB §3.5, §8 (R3), §9
