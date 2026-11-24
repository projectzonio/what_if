# ADR-010: Distribuovaný čas — sdílená osa větve a regionální watermarky

- **Stav:** Accepted — USER-002, USER-003 (čas serveru = jediná autorita času světa, 1:1 s reálným časem, bez zrychlení; `decisions/USER_DECISIONS.md:10`, `:25`); Proposed zůstává zbytek MB §10 (viz `## Stav`) · DECISION_LOG (`decisions/DECISION_LOG.md`): D-015, D-016, D-029 (RZ-03 uzavřen: bublina ve What If není)
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-001, PE-003, PE-009 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-03 pravidla rychlosti času (téma podle rejstříku); INT-01, INT-10; R2 čas ostrova (MB §8)
- **Validace:** V1 Čas (MB §9; `research/gpt/final_for_orchestrator.md:848-853`); benchmark Scheduler, Distribution (`:893-905`)
- **Podklad:** MB §2.1 bod 7, §3.1, §3.6, §5 (C-03), §6

## Kontext

- Soudržný svět nevyžaduje jednu globální smyčku, jednu frekvenci ani jeden globálně synchronizovaný proces (Final §1.1, `research/gpt/final_for_orchestrator.md:31-47`).
- Jedna logická časová osa na větev, regiony s nezávislými potvrzenými watermarky, ostrov s vlastní posloupností kroků na sdílené ose (Final §2.1, `research/gpt/final_for_orchestrator.md:143-162`; §2.3, `:213-217`).
- **Rozpor ve zdrojích (R2):** GPT-03 dává ostrovu „vlastní committed simulation timeline“ (`research/gpt/gpt03.md:61`, `:903-914`). Final ho vykládá jako lokální posloupnost kroků na sdílené ose (`research/gpt/final_for_orchestrator.md:153-162`, `:214-217`). MB drží Final (MB §8 R2; `decisions/USER_DECISIONS.md:205`).

## Rozhodnutí

0. **Čas serveru (Accepted — USER-002, USER-003).** Server je jediná autorita času sdíleného světa; hráč ani klient ho nemění. Čas serveru běží 1:1 s reálným časem, sdílená větev má jednu rychlost a sdílený svět nemá zrychlení (strop = 1×). Svět What If (online i kampaň) manipulaci času neumožňuje a časovou bublinu nemá; pauza, zrychlení a skok existují jen v Zonio simulacích, které Zonio lab (realita 1, mimo What If) zobrazuje (`decisions/USER_DECISIONS.md:10`, `:12-13`, `:25`, sekce „Dvě reality labu“; D-029).

1. **Globální osa na větev, regionální postup.** Regiony commitují nezávisle a nesou `RegionWatermark` (PE-003; `research/gpt/final_for_orchestrator.md:148-151`).
2. **Definice watermarku (z B3, MB §3.1):** `W` je poslední plně uzavřený kanonický okamžik regionu včetně událostí v tomto okamžiku. Nová účinnost vyžaduje `T > W`. Posun strukturální sekvence sám `W` nezvyšuje (B3:16). Obnova watermark nesnižuje (B2:25, B2:39; `research/gpt/final_for_orchestrator.md:520`).
3. **Hranice účinnosti:** změna s okamžikem `T` platí od `t = T`, starý pohled pro `t < T`. Na jednom `WorldInstant` smí existovat víc verzí stavu, seřazených kauzálně a pozicí v proudu (MB §3.1, K7; B3:28; B1:24; B4:36).
4. **Synchronizují se jen kauzálně závislé ostrovy a regiony** (INT-01; MB §6; B1:9, B1:60).
5. **Domény deklarují maximální krok a synchronizační omezení, plánovač je vynucuje** a nevlastní numerické algoritmy (INT-10; `research/gpt/final_for_orchestrator.md:318-327`; MB §3.6).
6. **Provozní čas je oddělený.** Lease a timeouty ve `WallClock`, změna rychlosti času je neruší (ve světě What If vyloučena, D-029) (`research/gpt/final_for_orchestrator.md:853`; `research/gpt/gpt01.md:930-937`).
7. **Zamítnuto:** nezávislé časové souřadnice ostrova a univerzální exekuční tick (MB §4.1; `research/gpt/final_for_orchestrator.md:298-304`, `:327`).

## Důsledky

- Stav rychlosti větve, regionální potvrzený postup a provozní hodiny jsou tři oddělené údaje (`decisions/USER_DECISIONS.md:28`).
- Watermark se drží na pokryté hranici, dokud není kontakt uzavřený (B1:24, B1:42; ADR-006). Chybějící vstup od `T` krok odloží a region drží `W < T` (B3:29; ADR-013).
- Benchmark brány Scheduler (režie plánování při heterogenních frekvencích) a Distribution (latence synchronizace hranic) nejsou změřené (`research/gpt/final_for_orchestrator.md:893-905`).

## Stav

**Accepted** — USER-002 (rozhodnuto uživatelem 2026-11-24, `decisions/USER_DECISIONS.md:25`) a USER-003 (uzavřeno: strop = 1×, `decisions/USER_DECISIONS.md:10`).

- **Accepted:** bod 0 — server je jediná autorita času světa, 1:1 s reálným časem, jedna rychlost na sdílenou větev, svět bez zrychlení a bez bublin, i v kampani (D-029); manipulace času jen v Zonio simulacích mimo What If.
- **Zůstává Proposed (conditional):** body 1–7 jako technický rozpis (watermark, hranice účinnosti, plánovač) podléhají V1 a benchmarkům Scheduler a Distribution. PE-001, PE-003, PE-009 jsou ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:807`, `:809`, `:815`).
- **Zůstává Proposed (uživatel):** ostatní body MB §10. Návrat bubliny na čas světa (T1–T7) je bez předmětu (D-029). Vyjednání časového měřítka ostrova je otevřené (B1:60).

## Otevřené body

- Šablona doporučovala „globální čas + regionální committed watermark“. Odpovídá bodům 1–2.
- Reakce na přetížení při rychlosti 1× (PE-020); změna rychlosti sdíleného světa je vyloučena USER-003.
- Návrat simulační bubliny na čas světa (T1–T7): uzavřeno, bublina ve What If není (D-029).

## Zdroje

- `research/gpt/final_for_orchestrator.md:31-47`, `:143-162`, `:213-217`, `:298-304`, `:318-327`, `:520`, `:807-815`, `:848-853`, `:893-905`
- `research/gpt/gpt03.md:61`, `:903-914`; `research/gpt/gpt01.md:930-937`
- B1:9, B1:24, B1:42, B1:60; B2:25, B2:39; B3:16, B3:28-29; B4:36
- MB §2.1, §3.1, §3.6, §4.1, §6, §7, §8; `decisions/USER_DECISIONS.md:10`, `:12-13`, `:23-30`, `:90-95`, `:192-199`, `:205`
