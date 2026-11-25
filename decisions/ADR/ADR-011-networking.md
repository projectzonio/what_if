# ADR-011: Síťová vrstva a replikace na klienta

- **Stav:** Proposed — čeká na uživatele: USER-010 cílové platformy WebGL a mobil (`decisions/USER_DECISIONS.md:125-130`); USER-003 uzavřen (strop = 1×, `:10`) · DECISION_LOG (`decisions/DECISION_LOG.md`): D-016 (USER-003), D-001 a D-034 (klient jen původce příkazů, RZ-04 uzavřen); USER-010 bez D
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-015 (`decisions/PE_REGISTER.md`)
- **Rozpory:** žádný kritický C-ID; souvisí INT-10 (frekvence snapshotů při zrychlení)
- **Validace:** V8 Klient (MB §9; `research/gpt/final_for_orchestrator.md:888-892`); benchmark Networking (`:893-905`)
- **Podklad:** MB §3.11, §9, §10

## Kontext

- Unity je prezentační klient. Přijímá verzované autoritativní snapshoty a události, smí predikovat vybrané interakce a nikdy není autoritou trvalého stavu (Final §3.7, `research/gpt/final_for_orchestrator.md:521-526`).
- Replikovaný stav nese světový čas, identitu rámce, revizi a verzi bezpečnou vůči vlastnictví. Predikce se smiřuje i přes změny floating origin (`research/gpt/final_for_orchestrator.md:528-530`).
- Šablona doporučovala „QUIC / datagramy podle typu provozu“. `research/gpt` transport nevybírá. QUIC zmiňuje jen GPT-01 v pravidle, že zrychlení času nesmí měnit sémantiku timeoutů spojení (`research/gpt/gpt01.md:930-937`). UD váže volbu transportu na cílové platformy (`decisions/USER_DECISIONS.md:127-129`).

## Rozhodnutí (navrhované)

1. **Kontrakt replikace, ne transport.** Autoritativní snapshot a delta nesou větev, autoritu, okamžik, watermark, strukturální kontext a stav inzerovaných projekcí. Mezera v proudu vyvolá resynchronizaci (B3:18, B3:45; MB §3.11). Zánik entity replikuje tombstone (B4:63).
2. **Klient nikdy necommituje** autoritativní stav. Predikce respektuje verze. Floating origin nekazí síťovou historii. Rychlost renderu nemění výsledek (V8, `research/gpt/final_for_orchestrator.md:888-892`).
3. **Síťové timeouty, timeouty spojení a lease** běží v provozním čase a warp je nemění (`research/gpt/gpt01.md:930-937`; ADR-001, ADR-010).
4. **Výběr transportu** se dělá až po USER-010 a po měření v benchmark bráně Networking: šířka pásma, frekvence snapshotů a cena reconciliace (`research/gpt/final_for_orchestrator.md:903`). Všechny hodnoty jsou nezměřené.
5. Pořadí síťového příchodu není autoritativní pořadí. Rozhoduje přijaté pořadí vstupů (`research/gpt/gpt07.md:804`).
6. **Zamítnuto:** Unity jako autorita trvalého stavu (MB §4.1).

## Důsledky

- Podporované platformy určují, pro které klienty musí fungovat snapshoty, predikce a smíření (`decisions/USER_DECISIONS.md:128`).
- Strop zrychlení určuje potřebnou propustnost a frekvenci snapshotů (`decisions/USER_DECISIONS.md:93`); USER-003 je uzavřen se stropem 1×, sdílený svět nemá zrychlení (`decisions/USER_DECISIONS.md:10`; ADR-010).
- Kódování zpráv a času na drátě řeší ADR-012.

## Stav

**Proposed.** PE-015 je ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:821`). UD: potvrdit cílové platformy před volbou transportu a výkonových kritérií klienta; baseline vychází ze společného kontraktu autoritativních snapshotů (`decisions/USER_DECISIONS.md:125-130`).

## Otevřené body

- Transportní protokol (bez podkladu v `research/gpt`; podle USER-010 a měření).
- Interest management a frekvence snapshotů podle typu provozu (benchmark Networking).

## Zdroje

- `research/gpt/final_for_orchestrator.md:521-530`, `:821`, `:888-905`
- `research/gpt/gpt01.md:930-937`; `research/gpt/gpt07.md:804`
- B3:18, B3:45; B4:63; MB §3.11, §4.1, §9, §10
- `decisions/USER_DECISIONS.md:90-95`, `:125-130`
