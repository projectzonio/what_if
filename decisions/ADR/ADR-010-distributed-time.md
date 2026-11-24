# ADR-010: Distribuovaný čas — sdílená osa větve a regionální watermarky

- **Stav:** Proposed — čeká na uživatele: USER-002 jedna rychlost času (`decisions/USER_DECISIONS.md:7-12`), USER-003 strop zrychlení (`:72-77`)
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-001, PE-003, PE-009 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-03 pravidla rychlosti času (téma podle rejstříku); INT-01, INT-10; R2 čas ostrova (MB §8)
- **Validace:** V1 Čas (MB §9; `research/gpt/final_for_orchestrator.md:848-853`); benchmark Scheduler, Distribution (`:893-905`)
- **Podklad:** MB §2.1 bod 7, §3.1, §3.6, §5 (C-03), §6

## Kontext

- Soudržný svět nevyžaduje jednu globální smyčku, jednu frekvenci ani jeden globálně synchronizovaný proces (Final §1.1, `research/gpt/final_for_orchestrator.md:31-47`).
- Jedna logická časová osa na větev, regiony s nezávislými potvrzenými watermarky, ostrov s vlastní posloupností kroků na sdílené ose (Final §2.1, `research/gpt/final_for_orchestrator.md:143-162`; §2.3, `:213-217`).
- **Rozpor ve zdrojích (R2):** GPT-03 dává ostrovu „vlastní committed simulation timeline“ (`research/gpt/gpt03.md:61`, `:903-914`). Final ho vykládá jako lokální posloupnost kroků na sdílené ose (`research/gpt/final_for_orchestrator.md:153-162`, `:214-217`). MB drží Final (MB §8 R2; `decisions/USER_DECISIONS.md:185`).

## Rozhodnutí (navrhované)

1. **Globální osa na větev, regionální postup.** Regiony commitují nezávisle a nesou `RegionWatermark` (PE-003; `research/gpt/final_for_orchestrator.md:148-151`).
2. **Definice watermarku (z B3, MB §3.1):** `W` je poslední plně uzavřený kanonický okamžik regionu včetně událostí v tomto okamžiku. Nová účinnost vyžaduje `T > W`. Posun strukturální sekvence sám `W` nezvyšuje (B3:16). Obnova watermark nesnižuje (B2:25, B2:39; `research/gpt/final_for_orchestrator.md:520`).
3. **Hranice účinnosti:** změna s okamžikem `T` platí od `t = T`, starý pohled pro `t < T`. Na jednom `WorldInstant` smí existovat víc verzí stavu, seřazených kauzálně a pozicí v proudu (MB §3.1, K7; B3:28; B1:24; B4:36).
4. **Synchronizují se jen kauzálně závislé ostrovy a regiony** (INT-01; MB §6; B1:9, B1:60).
5. **Domény deklarují maximální krok a synchronizační omezení, plánovač je vynucuje** a nevlastní numerické algoritmy (INT-10; `research/gpt/final_for_orchestrator.md:318-327`; MB §3.6).
6. **Provozní čas je oddělený.** Lease a timeouty ve `WallClock`, warp je neruší (`research/gpt/final_for_orchestrator.md:853`; `research/gpt/gpt01.md:930-937`).
7. **Zamítnuto:** nezávislé časové souřadnice ostrova a univerzální exekuční tick (MB §4.1; `research/gpt/final_for_orchestrator.md:298-304`, `:327`).

## Důsledky

- Stav rychlosti větve, regionální potvrzený postup a provozní hodiny jsou tři oddělené údaje (`decisions/USER_DECISIONS.md:10`).
- Watermark se drží na pokryté hranici, dokud není kontakt uzavřený (B1:24, B1:42; ADR-006). Chybějící vstup od `T` krok odloží a region drží `W < T` (B3:29; ADR-013).
- Benchmark brány Scheduler (režie plánování při heterogenních frekvencích) a Distribution (latence synchronizace hranic) nejsou změřené (`research/gpt/final_for_orchestrator.md:893-905`).

## Stav

**Proposed.** PE-001, PE-003, PE-009 jsou ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:807`, `:809`, `:815`). USER-002: UD doporučuje jednu rychlost na sdílenou větev (`decisions/USER_DECISIONS.md:7-12`). USER-003: strop zrychlení zvolit po síťových měřeních (`:72-77`). Vyjednání časového měřítka ostrova je otevřené (B1:60).

## Otevřené body

- Šablona doporučovala „globální čas + regionální committed watermark“. Odpovídá bodům 1–2.
- Pravidla změny rychlosti a reakce na přetížení (USER-002, PE-020).

## Zdroje

- `research/gpt/final_for_orchestrator.md:31-47`, `:143-162`, `:213-217`, `:298-304`, `:318-327`, `:520`, `:807-815`, `:848-853`, `:893-905`
- `research/gpt/gpt03.md:61`, `:903-914`; `research/gpt/gpt01.md:930-937`
- B1:9, B1:24, B1:42, B1:60; B2:25, B2:39; B3:16, B3:28-29; B4:36
- MB §2.1, §3.1, §3.6, §4.1, §6, §7, §8; `decisions/USER_DECISIONS.md:7-12`, `:72-77`, `:185`
