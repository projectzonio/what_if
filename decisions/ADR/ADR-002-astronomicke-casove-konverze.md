# ADR-002: Astronomické časové konverze

- **Stav:** Accepted — D-042 (2026-11-25, účinné schválením WI-026); USER-001 rozhodnut D-037 (obojí); V1 = ERFA + přestupné sekundy splněno (D-036, WI-026), porovnání se SPICE a JPL odloženo k nebeské mechanice (D-039); IERS (zbytek OQ-33, `decisions/USER_DECISIONS.md:160-165`), relativistická konvence a umístění převodů otevřené · DECISION_LOG (`decisions/DECISION_LOG.md`): D-021 (OQ-04 uzavřeno), D-036 a D-039 (část OQ-33), D-037 (USER-001), D-042
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-002, PE-004 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-02 reprezentace kanonického času, zbývající bod „astronomical conversion validation“ (`research/gpt/final_for_orchestrator.md:553`)
- **Validace:** V1 Čas, V2 Prostor (MB §9)
- **Podklad:** MB §3.1, §3.2, §10; ADR-001

## Kontext

- Engine pracuje s několika časovými škálami: světový simulační čas, TAI, UTC, TT, TDB, TCB, UT1, vlastní čas pozorovatele a monotónní provozní čas. Každá má jiný účel (`research/gpt/gpt01.md:732-746`).
- Hodnotu času nelze interpretovat bez znalosti škály a epochy (`research/gpt/gpt01.md:748`).
- Orientaci a orbitální modely těles vlastní Celestial Runtime (Final §1.3, `research/gpt/final_for_orchestrator.md:111`; MB §1.1).
- Final u C-02 nechává otevřenou validaci astronomických převodů (`research/gpt/final_for_orchestrator.md:553`). Relativistická konvence souřadnicového času je otevřená otázka (`research/gpt/gpt01.md:1315-1328`).

## Rozhodnutí

1. **Světový čas je autoritativní souřadnice simulace. Astronomický čas je jeho vědecká interpretace nebo mapování** (`research/gpt/gpt01.md:770`). Kanonický typ je `WorldInstant` z ADR-001.
2. Každý svět smí definovat volitelné astronomické mapování epochy `M_W(T_w) → T_astro` (`research/gpt/gpt01.md:752-758`). Fiktivní svět nemusí mít mapování na pozemský civilní čas (`:760`).
3. Mezi astronomickými škálami se nepřevádí jedním konstantním posunem (`research/gpt/gpt01.md:764`).
4. Převod provádí konzument, který ho potřebuje: orbitální propagátor převádí do TDB, UI zobrazuje UTC, relativistické hodiny počítají vlastní čas. Gameplay a plánování fyziky astronomické konvence nepoužívají (`research/gpt/gpt01.md:772-782`).
5. Lease a timeouty jsou v monotónním provozním čase, ne v UTC (`research/gpt/gpt01.md:1360-1366`; ADR-001 bod 5).

## Důsledky

- Identita světa nese mapování epochy a použité modely. Odpovídá to doporučení USER-001 evidovat u každého světa modely a původ vstupů (`decisions/USER_DECISIONS.md:99-100`).
- Replay astronomických výpočtů vyžaduje dostupné efemeridy a historické parametry orientace Země (`research/gpt/gpt07.md:1367-1375`). Výběr datových sad patří k OQ-33.
- Validace porovná převody TAI/TT, hranice přestupných sekund UTC, UT1, TDB, TCB/TDB a časově závislé ECEF/ECI s nezávislými referenčními implementacemi, např. NASA SPICE a efemeridami JPL (`research/gpt/gpt01.md:1246-1260`). Výběr a stažení referenčních dat je rozhodnutí o datech a licencích (uživatel). Hotové je porovnání s ERFA a tabulkou přestupných sekund (WI-026, `rust/crates/whatif-time/`); TDB−TT a UT1 tam jsou vstupem, ne modelem; ECEF/ECI, SPICE a JPL porovnané nejsou.

## Stav

**Accepted** (D-042; body 1–5). OQ-04 je uzavřen: epocha J2000 TT podle ADR-001 (`decisions/USER_DECISIONS.md:16`), mapování astronomických škál z `WorldInstant` tedy vychází z J2000 TT a testovací vektory V1 (ERFA + přestupné sekundy) splnilo ve WI-026; porovnání se SPICE a JPL je odložené (D-039), data IERS (zbytek OQ-33) a oddíl „Otevřené body“ zůstávají otevřené. Rozsah světů rozhodl D-037: reálné i fiktivní, mapování je volitelné (bod 2). Referenční data jsou OQ-33; ERFA + přestupné sekundy povolil D-036 (WI-026) (`decisions/USER_DECISIONS.md:97-102`, `:160-165`; MB §10).

## Otevřené body

- **Umístění převodů.** Šablona dřív uváděla „centralizovanou službu“. `research/gpt` takové rozhodnutí neobsahuje. Zdroje určují autoritu Celestial Runtime nad orientací a orbitálními modely (`research/gpt/final_for_orchestrator.md:111`) a převod u konzumenta (`research/gpt/gpt01.md:772-782`). Zda převody poskytuje jedna sdílená knihovna nebo služba, zůstává technická volba bez podkladu.
- Relativistická konvence a reprezentace vlastního času (`research/gpt/gpt01.md:1315-1328`).
- Přesnost kvanta pro vědecké domény (`research/gpt/gpt01.md:1385-1393`).

## Zdroje

- `research/gpt/gpt01.md:732-782`, `:1246-1260`, `:1315-1328`, `:1360-1366`, `:1385-1393`
- `research/gpt/gpt07.md:1367-1375`
- `research/gpt/final_for_orchestrator.md:111`, `:548-553`
- MB §1.1, §3.1, §10; `decisions/USER_DECISIONS.md:81-86`, `:97-102`, `:160-165`
