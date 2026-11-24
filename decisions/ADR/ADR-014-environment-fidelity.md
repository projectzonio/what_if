# ADR-014: Fidelity, mezidoménové přechody a vazba na prostředí

- **Stav:** Proposed — čeká na uživatele: OQ-18 zachované veličiny (`decisions/USER_DECISIONS.md:167-172`), USER-007 entity mění atmosféru (`:118-123`), USER-006 věrnost meteorologie (`:111-116`); USER-004 a USER-005 rozhodnuty (`:18-19`, ADR-013) · DECISION_LOG (`decisions/DECISION_LOG.md`): D-023, D-024; OQ-18, USER-006, USER-007 bez D
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-014, PE-016, PE-018 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-08 fidelity (téma podle rejstříku; MB §5); INT-05, INT-09, INT-12
- **Blokátor:** B4 (`architecture/blockers/B4-cross-domain-transitions.md`, kandidátní kontrakt)
- **Validace:** V6 Fidelity — hlavní brána B4:139; V7 Prostředí (MB §9); benchmark Fidelity a Environment (`research/gpt/final_for_orchestrator.md:893-905`)
- **Podklad:** MB §3.3, §3.9, §5 (C-08), §6, §7 (K5)

## Kontext

- Změna reprezentace, přechod fidelity a skutečná fyzikální změna jsou tři různé operace (`research/gpt/final_for_orchestrator.md:369-377`).
- Final odděluje `FidelityLevel = (SimTier, ModelVariant)` od prostorového LOD, environmentálního LOD, fyzikálního tieru, numerické varianty a domény/integrátoru (Final §2.8, `research/gpt/final_for_orchestrator.md:380-390`).
- Přechody prostředí vyžadují explicitní vazbu a zachování veličin, ne jen interpolaci mezi rozlišeními (`research/gpt/gpt08.md:200`).
- **Rozpor ve zdrojích (R6):** plánovač GPT-06 používá skalární `fidelityLevel: number` a `requiredRevision: number` (`research/gpt/gpt06.md:684-700`), Final dvojici `(SimTier, ModelVariant)` a vektor revizí (`research/gpt/final_for_orchestrator.md:383`, `:497-503`). MB: pole plánovače odkazují na `FidelitySpec` a složku `RevisionVector` (MB §8 R6).

## Rozhodnutí (navrhované)

1. **Přechod je verzovaná, časově platná transformace stavu** se zdrojovým a cílovým modelem, verzí zdroje, účinným okamžikem, mapováním, zachovanými veličinami, zahozenou informací, mezemi chyby, autoritou a potvrzenou aktivací. Nesmí vytvořit dvě autoritativní reprezentace (`research/gpt/final_for_orchestrator.md:391-405`).
2. **Kandidát B4:** `FidelitySpec`, `TransitionIntent`, `InteractionSpec`, bilance s explicitním reziduem a mezí (B4:20-28). Protokol přechodu má jedno obnovitelné rozhodnutí na bariéře (B4:30-37). Před hranicí publikuje zdroj, od hranice cíl (B4:36; MB §7 K7).
3. **Adaptér s bilancí.** Překročení meze reziduí zamítne kandidáta přechodu. Při selhání zůstává platná reprezentace (INT-05; B4:26-28; V6, `research/gpt/final_for_orchestrator.md:877-882`).
4. **Prostředí:** jemnější mřížka nesmí vytvořit hmotu ani energii (`research/gpt/gpt08.md:944`). Vodní bilance začíná prokazatelně dotčenou oblastí s okrajovými toky a přenosy se stabilní identitou (INT-12; MB §6; B3:44, B3:59; B4:43).
5. **Vzorky prostředí** mají časovou platnost a revizi. Chybějící vzorek odloží krok nebo použije předem povolený profil s doloženou chybou (INT-09; B3:26; B4:42; ADR-007).
6. **Interakce mezi modely** (kontakt a dokování, letadlo a atmosféra, jemná a hrubá mřížka) má vlastní pravidla výměny (B4:39-43). Pro samostatné ostrovy je `InteractionSpec.resultOwner` solver vybraný podle B1 (MB §7 K5; ADR-006).
7. **Mezidoménové transakce:** `OperationIntent`, `PreparedEffect`, `OperationDecision`. Režimy: jedna autoritativní transakce, přísná atomická viditelnost s koordinátorem, nebo sága s kompenzacemi a stavem `NeedsReconciliation` (B4:45-56). Výsledek se nikdy neodvozuje z timeoutu (B2:24, B4:54).

## Důsledky

- Každý pár domén potřebuje specifikaci mapování, časové platnosti, zachovaných veličin, tolerance a postupu při neúspěchu (`decisions/USER_DECISIONS.md:69`).
- Rozhodnutí přechodu, `OperationDecision` a `LifecycleEvent` jsou druhy `CommitRecord` a vstupují do kauzálního řezu B2 (MB §2.1 bod 5, K6; ADR-008).
- Region nesmí serializovat entitu během nedokončené transformace stavu (`research/gpt/gpt08.md:455`).
- Tolerance a modely jsou nezměřené. Benchmark Fidelity: cena přechodu a numerická chyba (`research/gpt/final_for_orchestrator.md:893-905`).

## Stav

**Proposed.** PE-014 a PE-016 jsou ve Final §7 „Conditional“, PE-018 „Needs research“ (`research/gpt/final_for_orchestrator.md:820`, `:822`, `:824`). Čekají OQ-18 (zachování vody a hmoty s tolerancemi), USER-007 (začít jednosměrně), a USER-006 (cíl věrnosti) (`decisions/USER_DECISIONS.md:111-123`, `:167-172`). USER-004 (regionální žurnál) a USER-005 (jeden region) jsou rozhodnuty a zapsány v ADR-013 (`decisions/USER_DECISIONS.md:18-19`); víceregionální transakce (PE-018) zůstávají Proposed. MB §4 doporučuje PE-018 povýšit až po B4 V4/V6.

## Otevřené body

- Šablona doporučovala „conservation-aware coupling“. Odpovídá bodům 3–4.
- Kontrakty vazby mezi modely (Final §5.3, `research/gpt/final_for_orchestrator.md:680-698`).

## Zdroje

- `research/gpt/final_for_orchestrator.md:369-405`, `:497-503`, `:601`, `:605`, `:608`, `:680-698`, `:713-725`, `:820-824`, `:877-905`
- `research/gpt/gpt08.md:200`, `:455`, `:944`; `research/gpt/gpt06.md:684-700`
- B2:24; B3:26, B3:44, B3:59; B4:20-56, B4:139
- MB §2.1, §3.3, §3.9, §5, §6, §7, §8; `decisions/USER_DECISIONS.md:18-19`, `:111-123`, `:167-172`
