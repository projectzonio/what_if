# ADR-015: Determinismus po doménách (D1–D3)

- **Stav:** Proposed — čeká na uživatele: OQ-32 rozdělení D2/D3 (`decisions/USER_DECISIONS.md:146-151`), OQ-24 retence historie (`:139-144`) · DECISION_LOG (`decisions/DECISION_LOG.md`): D-018 (jazyk Rust), D-033 (bázový sektor planety D3, bitová shoda pod `runtime_profile`); zbytek OQ-32 a OQ-24 bez D
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-010 (`decisions/PE_REGISTER.md`)
- **Rozpory:** INT-04 determinismus po doménách (`research/gpt/final_for_orchestrator.md:600`)
- **Validace:** V5 Determinismus a obnova — hlavní brána B2:105 (MB §9)
- **Podklad:** MB §3.6, §6 (INT-04)

## Kontext

- Final definuje tři úrovně: D1 autoritativní pořadí a stav (celý svět), D2 numerická reprodukovatelnost v toleranci (fyzika, věda), D3 bitově shodný replay (vybrané diskrétní systémy) (Final §2.7, `research/gpt/final_for_orchestrator.md:333-339`).
- Pevný krok sám determinismus nezajistí. Adaptivní integrace se neslučuje s univerzálním pevným tickem (`research/gpt/gpt07.md:165-189`, `:254-271`).
- Rozdíly v plovoucí čárce jsou samostatný problém (`research/gpt/gpt07.md:232-252`). Zda vybraný fyzikální backend poskytne multiplatformní garanci determinismu, je otevřené (`research/gpt/gpt07.md:1357-1365`).

## Rozhodnutí (navrhované)

1. **Determinismus se deklaruje po doménách, ne globálně** (INT-04; MB §6). Normativní návrh politiky po subsystémech: identita světa, journal událostí, pořadí regionálních mutací a procedurální terén D3; meziregionální kauzalita D1; fyzika tuhých těles, vozidla, letadla, nebeská mechanika, atmosféra a oceán D2; Unity prezentace best effort (`research/gpt/gpt07.md:650-673`).
2. **D3 neznamená celočíselnou aritmetiku.** Znamená shodný kanonický výstup v deklarovaném profilu běhu. Generátor s plovoucí čárkou musí pro bitovou garanci omezit platformu a runtime profil (`research/gpt/gpt07.md:675-677`).
3. **Journal neobsahuje každou numerickou operaci.** Replay stojí na neměnných událostech, checkpointech, zaznamenaných externích vstupech, doménových záznamech, verzích modelů a tolerancích (`research/gpt/final_for_orchestrator.md:341-351`).
4. **Při D2 se závazné diskrétní výstupy obnovují ze záznamu**, ne přepočtem (B2:28; MB §3.6).
5. **Pořadí:** pořadí příchodu ze sítě není autoritativní, rozhoduje přijaté pořadí vstupů (`research/gpt/gpt07.md:804`). Meziregionální pořadí plyne z explicitních závislostí (`:727-747`).
6. **Zamítnuto:** globální deterministický lockstep jako architektura celého světa (`research/gpt/gpt07.md:501-527`) a univerzální exekuční tick (MB §4.1).

## Důsledky

- Rozdělení domén určuje, které vstupy a verze modelů se uchovávají a jak se porovnávají výsledky včetně chaotických systémů (`decisions/USER_DECISIONS.md:149`).
- Runtime checkpoint se smí vázat na verzi backendu. Trvalý checkpoint ne (`research/gpt/gpt07.md:810-847`; ADR-004, ADR-008).
- V5 ověřuje stabilní pořadí, replay podle garancí, kauzálně konzistentní obnovu, žádný commit staré epochy a to, že replay větve nemění rodiče (`research/gpt/final_for_orchestrator.md:871-876`).
- Astronomický replay potřebuje tolerance modelů a dostupné efemeridy (`research/gpt/gpt07.md:1367-1375`; ADR-002).

## Stav

**Proposed.** PE-010 je ve Final §7 „Conditional“ s recovery kontraktem jako podmínkou (`research/gpt/final_for_orchestrator.md:816`). OQ-32: UD doporučuje u fyzikálních a vědeckých výsledků začít tolerancemi po doménách a u diskrétních systémů ověřit, zda je bitový replay skutečný požadavek (`decisions/USER_DECISIONS.md:146-151`). Retence: OQ-24 (`:139-144`).

## Otevřené body

- **Jazyk a backend.** Garance D2/D3 závisí na jazyku jádra, kompilátoru a fyzikálním backendu (`research/gpt/gpt07.md:1357-1365`). Jazyk jádra je Rust (USER_DECISIONS 2026-11-24, `decisions/USER_DECISIONS.md:9`; ADR-016 zapíše WI-012); kompilátor/toolchain a garance D2/D3 na něm zůstávají Proposed do V5. Backend je ADR-004.
- Politika upgradu backendu a retence historických runtime profilů (`research/gpt/gpt07.md:1164-1170`, `:1423-1437`).
- Šablona doporučovala „po doménách, ne globálně“. Odpovídá bodu 1.

## Zdroje

- `research/gpt/final_for_orchestrator.md:330-351`, `:600`, `:816`, `:871-876`
- `research/gpt/gpt07.md:165-189`, `:232-271`, `:501-527`, `:650-677`, `:727-747`, `:804`, `:810-847`, `:1164-1170`, `:1357-1375`, `:1423-1437`
- B2:28, B2:105; MB §3.6, §4.1, §6, §9; `decisions/USER_DECISIONS.md:139-151`
