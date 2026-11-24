# ADR-012: Wire format a verzované schéma kontraktů

- **Stav:** Proposed — čeká na uživatele: USER-010 cílové platformy (`decisions/USER_DECISIONS.md:125-130`); OQ-04 uzavřen (ADR-001, `:16`) · DECISION_LOG (`decisions/DECISION_LOG.md`): D-021 (OQ-04); USER-010 bez D
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-002, PE-015 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-02 reprezentace kanonického času, část „compact relative wire representation“ (`research/gpt/final_for_orchestrator.md:548-553`)
- **Validace:** V5 (replay, trvalé formáty), V8 Klient (MB §9); benchmark Networking (`research/gpt/final_for_orchestrator.md:893-905`)
- **Podklad:** MB §3.1, §3.11; ADR-001, ADR-008, ADR-011

## Kontext

- Kontrakty v `research/gpt` jsou architektonické, ne finální wire formát: událost mutace (`research/gpt/gpt05.md:575`) i stav přechodu fidelity (`research/gpt/gpt08.md:813`) výslovně nepředepisují serializaci.
- Kanonický čas je `i128`. Wire protokol smí kódovat čas kompaktně relativně, se stejnou sémantikou (`research/gpt/final_for_orchestrator.md:431`, `:551`).
- Trvalý checkpoint je optimalizovaný pro dlouhodobé uložení a evoluci schématu (`research/gpt/gpt07.md:831-847`).
- Veřejný kontrakt entity nesmí záviset na runtime frameworku (`research/gpt/gpt04.md:923`). Kanonický stav musí být rekonstruovatelný nezávisle na transportních optimalizacích (`:1060`).

## Rozhodnutí (navrhované)

1. **Verzované schéma u každého kontraktu.** Trvalé záznamy nesou verzi schématu: `CommitRecord` (B2:16), `MutationCommitted` (B3:15), `IslandTransferState` (B1:19).
2. **Kanonická sémantika je nezávislá na kódování.** Čas se na drátě smí kódovat relativně ke známé bázi, se stejnou sémantikou jako `i128 WorldInstant` (`research/gpt/final_for_orchestrator.md:431`; ADR-001).
3. **Tři vrstvy formátu se oddělují:** trvalý formát (journal a trvalý checkpoint, evoluce schématu), runtime checkpoint (smí obsahovat interní stav backendu) a síťový formát (snapshot/delta pro klienta). Trvalý formát nezávisí na paměťovém layoutu knihovny (`research/gpt/gpt07.md:810-847`; ADR-008).
4. **Klientský snapshot nenahrazuje kanonický stav** (`research/gpt/gpt04.md:145`, `:1060`). Kanonický stav nesmí vyžadovat úplnou serializaci entity v každém ticku (`:1382`).
5. **Kódovací technologie** (konkrétní binární formát a knihovna) se nevybírá v tomto ADR. Šablona uváděla „verzované binární kontrakty“. `research/gpt` konkrétní formát neurčuje.

## Důsledky

- Obsah relativního kódu času vychází z jednotky a epochy podle OQ-04 (q = 1/(1,44 × 10⁹) s, J2000 TT; ADR-001, `decisions/USER_DECISIONS.md:16`) a závisí na rozsahu, který musí zpráva pokrýt (`research/gpt/final_for_orchestrator.md:553`).
- Volba formátu pro klienta závisí na podporovaných platformách (USER-010) a na měření šířky pásma (`research/gpt/final_for_orchestrator.md:903`).
- Integritní hash zpráv mezi regiony je součást `BoundaryMessage` (B2:19). Pořadí a idempotence plynou z `MessageId` a `EventId` (B2:16, B2:19; B3:15).

## Stav

**Proposed.** Kanonický čas (PE-002) je Accepted (conditional) v ADR-001 (OQ-04, `decisions/USER_DECISIONS.md:16`); síťový formát klienta (PE-015) čeká na USER-010 (`:125-130`). PE-002 a PE-015 jsou ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:808`, `:821`).

## Otevřené body

- Konkrétní serializační formát a jeho evoluce (bez podkladu v `research/gpt`).
- Chování při přetečení relativního kódu času (`research/gpt/final_for_orchestrator.md:553`).
- Formát `EntityID` (B4:60; ADR-005).

## Zdroje

- `research/gpt/final_for_orchestrator.md:431`, `:548-553`, `:808`, `:821`, `:893-905`
- `research/gpt/gpt05.md:575`; `research/gpt/gpt08.md:813`; `research/gpt/gpt07.md:810-847`; `research/gpt/gpt04.md:145`, `:923`, `:1060`, `:1382`
- B1:19; B2:16, B2:19; B3:15; B4:60; MB §3.1, §3.11
- `decisions/USER_DECISIONS.md:81-86`, `:125-130`
