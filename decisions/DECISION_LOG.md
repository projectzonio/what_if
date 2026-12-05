# Decision log — What If

Jeden rejstřík rozhodnutí. Sjednocuje rozhodnutí uživatele a přijaté volby, které byly rozházené v `research/gpt/**`, `research/claude/**`, `decisions/USER_DECISIONS.md`, `architecture/MASTER_BASELINE.md` §10, `decisions/ADR/**` a ve wiki Dílny. Vznikl ve WI-021 (2026-11-24). Otevřené otázky zůstávají v `decisions/USER_DECISIONS.md` (UD), tady je jen odkaz.

## Jak číst

| Zkratka | Soubor |
| --- | --- |
| Final | `research/gpt/final_for_orchestrator.md` |
| gpt01 … gpt08 | `research/gpt/gpt01.md` … `research/gpt/gpt08.md` |
| zonio | `research/claude/zonio-whatif-integration-20261123.md` |
| wi016 | `research/claude/wi016-megatower-sizing.md` |
| UD | `decisions/USER_DECISIONS.md` |
| MB | `architecture/MASTER_BASELINE.md` |
| workshop | `wiki/entity/workshop.md` |
| briefs/WI-0xx, reviews/WI-0xx | `agent_pool/shared/briefs/WI-0xx.md`, `agent_pool/shared/reviews/WI-0xx.md` |
| outbox WI-016 | `agent_pool/agents/claude/outbox/20261123T220833808288Z_WI-016.md` |
| PD | `.planning/what-if/docs/decisions.md` (procesní rozhodnutí PD-001..006) |

- **Jeden řádek = jedno rozhodnutí.** ID `D-001…`, data podle zdroje. U 2026-11-24 je čas commitu, který rozhodnutí zapsal do UD (`git log -- decisions/USER_DECISIONS.md`): `c1fce41` 11:38, `02c7a40` 11:56, `7be588a` 12:05, `134bf7f` 12:36. Pořadí výroků téhož dne určuje stav „nahrazeno“.
- **Znění:** „Doslova:“ = slova uživatele v uvozovkách, převzatá ze zdroje beze změny. „Podle zdroje:“ = zdroj rozhodnutí zapisuje, ale ne doslovnými slovy uživatele.
- **Kdo:** *uživatel*; *orchestrátor z delegace*, když uživatel volbu výslovně delegoval (UD:7, bod 3: „3. rozhodni ty na základě research“); *orchestrátor (technické)* = technické rozhodnutí v rámci briefu; *baseline (návrh)* = volba MB/ADR, kterou uživatel nepřijal.
- **Stav:** `platí` · `platí (podmíněně)` · `nahrazeno D-xxx` · `rozpor RZ-xx`. Rozpory s oběma citacemi a výsledným stavem jsou v oddílu [Rozpory](#rozpory).
- Nic se tu nepovyšuje. GPT výstupy jsou návrhy (`AGENTS.md`, Sources; Final:26), proto rozhodovací věty GPT dokumentů nejsou řádky D-xxx. Jsou v [Příloze A](#příloha-a--pokrytí-grepu-v-researchgpt-a-researchclaude) jako „návrh“ s vazbou na PE/ADR.
- Čísla v řádcích (rozměry, kvantum, výkony) jsou návrh, nezměřeno, pokud řádek neříká jinak.

## Rejstřík

| ID | Datum | Kdo | Znění | Zdroj | Stav | Dotčené PE / ADR / WI |
| --- | --- | --- | --- | --- | --- | --- |
| D-001 | 2026-11-23 | uživatel | Podle zdroje: „Rozdělení klient/server (uživatel, 2026-11-23, cíl daný): hráčův kód běží u hráče na PC; server poskytuje simulaci sítě, fyziku a další autoritativní domény. I single-player je rozdělen na localhost server + klient.“ Pomocné skripty jsou základ budoucího serveru. | zonio:19, :257, :9 | platí | PE-015; ADR-011; WI-014 (localhost server Dílny), WI-015 |
| D-002 | 2026-11-23 | uživatel (oddíl nadepsaný „rozhodnuto 2026-11-23“) | Podle zdroje: „Pravidlo důvěry: klient vlastní rozhodnutí, server vlastní fyziku.“ Server → klient: hodnoty senzorů jako stimuly. Klient → server: příkazy aktuátorů z hráčova kódu. Server rozhoduje, co příkaz ve světě způsobí. | zonio:68, :72-78 | platí; výklad potvrzen D-034 (RZ-04 uzavřen) | PE-015; ADR-011; validace V8 (MB §9) |
| D-003 | 2026-11-23 | uživatel | Podle zdroje: „Herní jednotka je kalibrovaný FW twin, ne skutečný kus“; „na hraní stačí kalibrovaný twin, skutečný HW jen jako zdroj kalibrace. Dílna má offline a online část.“ Tabulka offline/online je ve zdroji označená „výklad, potvrdit“ (zonio:169). | zonio:11, :149-151, :259 | platí (twin, kalibrace); výklad offline/online: rozpor RZ-02 | UD:178-183; Dílna WI-013..017 |
| D-004 | 2026-11-23 | uživatel | Podle zdroje: „ARM desky budou různé. SSH, FTP, WebSocket, MQTT, SQLite DB API i ADB jsou rovnocenné. Ve hře lze zapojit prakticky cokoli.“ | zonio:91, :260 | platí | žádné PE/ADR; fáze F3 (zonio:250), bez WI |
| D-005 | 2026-11-23 | uživatel | Podle zdroje: „Blender MCP je vývojový nástroj, ve hře není“; „Výstupy AI generátorů neprojdou politikou CC0 v `asset-library`“. | zonio:140, :144, :262 | platí | obsahová politika `asset-library` (mimo repo); bez WI |
| D-006 | 2026-11-23 | uživatel | Podle zdroje: načtení nových textur (a obecně obsahu) „nesmí vyžadovat nový build“ klienta; „Obsah se načítá za běhu bez nového buildu (§3.8).“ | zonio:183-185, :262 | platí | Unity klient (race_game); bez WI |
| D-007 | 2026-11-23 | uživatel | Podle zdroje: „Kam s dokumentem? Rozhodnuto 2026-11-23: `research/claude/`. Tickety WI- až po demu.“ | zonio:264 | umístění platí; „tickety až po demu“ nahrazeno D-010 (odvozeno: uživatel týž den spustil Dílnu, tickety WI-013..017 vznikly před demem ~2026-12-21, zonio:242) | WI-013..017 |
| D-008 | 2026-11-23 | uživatel | Podle zdroje: „Řízení času: potřebuje vlastní research (uživatel, 2026-11-23). Zadání v sekci 9. Časová bublina z §3.1 je jen pracovní hypotéza.“ Zadání T1–T7, výstup `research/claude/time-control-<datum>.md`. | zonio:258, :270-287 | platí jako zadání (termín spuštění otevřený, UD:192-199); bublina: RZ-03 uzavřen D-029, T1–T7 pro What If bez předmětu (odvozeno) | PE-001; ADR-010 (návrat bubliny Proposed); bez WI |
| D-009 | 2026-11-23 | uživatel | Podle zdroje: „What If nemá omezení NightRaceru (ta byla kvůli KN5).“ „Zonio není součástí hry. Hra potřebuje jen: MQTT + API FW twinu + nástroje arduino/npm, dále ARM desky přes SSH a FTP“. | zonio:14-17 | platí; obsah dál omezuje politika CC0 (zonio:141, D-005); Zonio lab je od What If odtržená (D-019) | bez PE/ADR |
| D-010 | 2026-11-23 | uživatel | Doslova: „Začneme Dílnou jako takovou. Mrakodrap ve městě, trafostanice + generátory, rozvodná síť, datová síť, datacentrum... Ne vše naráz, stačí holá patra, budeme doplňovat. Výtah stačí na principu teleportu, skutečný přidáme, až ho ve hře vyrobíme. Všechny systémy musí být modulární, snadno vyměnitelné.“ | briefs/WI-013:7 | platí | WI-013, WI-014, WI-015; workshop:48-56 |
| D-011 | 2026-11-23 | uživatel | Doslova (týž výrok): „Čas zatím podle PC a na jednotkách NTP.“ | briefs/WI-013:7 | nahrazeno D-015 a D-016 jako čas světa; `SystemClock` (role `clock` → `pc`) zůstává jen jako v0 (workshop:56, :86). NTP na jednotkách rozhodnutí 2026-11-24 neřeší. | WI-013, WI-014 |
| D-012 | 2026-11-23 | uživatel | Doslova: „Planeta 2.0 by měla obsahovat velkoměsto. Mrakodrap chci obrovský, aby se vešela dráha na motokáru, střelnice, datacentrum.“ | briefs/WI-016:7; briefs/WI-013:26 | platí | WI-013 (pásy pater), WI-016, WI-017 |
| D-013 | 2026-11-23 | uživatel | Doslova: „S body 1-3 souhlasím“. Body (outbox WI-016:30-32): 1. velikost 160 × 120 × ≈ 415 m, 2. střelnice 300 m jako venkovní parcela u paty, 3. datacentrum 2 patra, průměr 10 kW/rack. | reviews/WI-014:20; outbox WI-016:29-32; wi016:141 | platí; rozměry jsou návrh, nezměřeno, měření m1..m9 neproběhlo (wi016 §6) | WI-014 (`data/workshop/building.skyscraper.v0.json`), WI-016, WI-017 |
| D-014 | 2026-11-23 | orchestrátor (technické) | Podle zdroje: model `src/WhatIf.Workshop` je `netstandard2.1` bez balíčků a Unity typů a server i Unity ho sdílí jako DLL; i single-player = localhost server + klient, autoritu má server; Unity scéna se zatím staví v race_game (race_game ADR-042). | workshop:50-53; briefs/WI-014:7 | platí | WI-013, WI-014, WI-015 |
| D-015 | 2026-11-24 11:38 | uživatel | Doslova: „Simulace mají manipulaci času. what_if jako takový musí mít čas serveru, v časové bublině dílny (mrakodrapu) se řídíme zonio simulací.“ (USER-002) | UD:25 | platí v části „čas serveru, manipulace času jen v simulacích“; věta „Neurčeno: zda čas serveru běží 1:1“ v UD:25 je nahrazena D-016; část o bublině mrakodrapu: nahrazena D-029 (RZ-03 uzavřen) | PE-001, PE-003, PE-009; ADR-010 (Accepted); C-03, INT-01 |
| D-016 | 2026-11-24 11:56 | uživatel; USER-003 uzavřel orchestrátor odvozením | Doslova: „Server 1:1 s reálným časem.“ Z toho UD:10: „sdílený svět tedy nemá zrychlení (USER-003 uzavřeno: strop = 1×)“. | UD:7, :10 | platí | PE-001, PE-009; ADR-010 (Accepted), ADR-011; INT-10 |
| D-017 | 2026-11-24 11:56 | uživatel | Doslova: „Jazyk jádra jsme v researche rozhodli na c++ kvůli kompatibilitě s unity.“ | UD:7 | nahrazeno D-018; „c++“ zřejmě myšleno C# (viz D-031, nepotvrzeno) | ADR-016 (zapíše WI-012); WI-011, WI-012 |
| D-018 | 2026-11-24 12:05 | uživatel | Doslova: „Rust jsme odsunuli kvůli náročnosti. Pokud je rust reálně náročný na tvorbu stejně jako c++, tak můžeme použít rust.“ a „rust jsme už používali na pokus přepisu zonio serveru do rustu, měl by být ok.“ Jazyk autoritativního jádra = Rust. | UD:9; shoda s Final:68 | platí; podmínka D-031 vyhodnocena měřením WI-022 (D-032: režie NE) | ADR-016 (zapíše WI-012), ADR-004, ADR-005, ADR-015; WI-011, WI-012 |
| D-019 | 2026-11-24 11:56 | uživatel | Doslova: „Dílnu bych udělal dual- pro práci na zonio separovat úplně, pro what_if jako základna hráče kopii řízenou časem serveru.“ a „Pro zonio lab bude dílna úplně odtržená od what_if, pouze zobrazení zonio simulací.“ Upřesnění: „jde o to, že zonio sim zasahuje do skutečného světa na skutečné jednotky. Unity dílna je pouze zobrazovač dat a plně se podřídí zonio simulacím.“ | UD:7, :11-13 | platí v části dvou realit; v Realitě 1 omezení „pouze zobrazovač“ nahrazeno D-044 (obousměrné sestavování jednotek); rozpor RZ-02 a RZ-03 (uzavřen D-029) | ADR-010; ADR-017; Dílna WI-013..017; workshop:88-91 |
| D-020 | 2026-11-24 11:56 | uživatel; omezení ticketů orchestrátor | Doslova: „Už to specifikuji po 5.“ Do dodání specifikace nové tickety Dílny jen tam, kde se varianty neliší (model budovy, patra, hala) (UD:14). | UD:7, :14 | platí (čeká na specifikaci uživatele) | WI-017 |
| D-021 | 2026-11-24 11:56 | orchestrátor z delegace | OQ-04 / PE-002: `i128 WorldInstant`, epocha J2000 TT, kvantum q = 1/(1,44 × 10⁹) s. Podmínka: testovací vektory astronomických převodů (MB §9 V1); selžou-li, rozhodnutí se znovu otevře. | UD:16; Final:427-429; delegace UD:7 | platí; podmínka vektorů splněna WI-026 a zrušena D-042; uzavírá rozpor R1 (MB §8) | PE-002; ADR-001 (Accepted), ADR-002, ADR-012; C-02; WI-011 |
| D-022 | 2026-11-24 11:56 | orchestrátor z delegace | USER-009: potvrzené transakce (ekonomika, stavba, inventář) = nulová ztráta po potvrzení trvanlivého zápisu; průběžný fyzikální stav se smí vrátit na poslední konzistentní kauzální řez + přehrání vstupů (B2). | UD:17; delegace UD:7 | platí; velikost okna určí měření B2 V5, číslo zatím není | PE-013; ADR-008 (Accepted); C-09 |
| D-023 | 2026-11-24 11:56 | orchestrátor z delegace | USER-004: ekonomická transakce se potvrzuje v regionálním žurnálu; samostatná služba v první verzi není (sága s kompenzací až při potřebě). | UD:18; delegace UD:7 | platí | PE-018; ADR-013 (Accepted), ADR-014 |
| D-024 | 2026-11-24 11:56 | orchestrátor z delegace | USER-005: první verze jen stavby v jednom regionu; víceregionální až s obnovitelným transakčním protokolem (PE-018). | UD:19; delegace UD:7 | platí | PE-011, PE-018; ADR-013 (Accepted), ADR-014 |
| D-025 | 2026-11-24 12:36 | uživatel | Doslova: „nightracer má těžit z pokroku planetary engine a world gen a úprav jízdního modelu. Stejně tak má what_if těžit z pokroku jízdních prvků v nightracer.“ Návrh orchestrátora schválen slovy „souhlasím s návrhy, bez push na github.“ Jízdní jádro bez KN5 žije ve What If, race_game ho odebírá přes tag, KN5 a AC data zůstávají v race_game. | UD:213-218 (race_game ADR-042 bod 7) | platí; hranici vymezí RG-237; push zatím ne | knihovny `WhatIf.Vehicle*`, balíček `com.whatif.vehicle` (pracovní názvy); bez WI |
| D-026 | 2026-11-24 | uživatel | Doslova: „Na D: můžeš stáhnout a nainstalovat vše potřebné.“ Řečeno k chybějícímu MSVC linkeru pro Rust/C++. | UD:9 | platí pro toolchain jádra na D:. Rozsah mimo tento kontext zdroj neurčuje, C: zůstává uživateli (`AGENTS.md`). | WI-011 (Rust `x86_64-pc-windows-gnu` v `D:\tools\rust`, UD:9) |
| D-027 | 2026-11-24 | uživatel | Doslova: „worker je jen nástřel!!! Platí D:\workspace\what_if\research\gpt. Workery jsem smazal – okamžitě je zablokuj v gitu.“ | `wiki/decision/source-precedence.md:26`; PD:8-9 (PD-002) | platí; nahrazuje pořadí zdrojů PD-002 z 2026-11-16 | WI-018, WI-019, WI-020 (reworky jen z `research/gpt`); všechny ADR |
| D-028 | 2026-11-24 | baseline (návrh WI-006/WI-010) | Skládání a aplikaci gravitace drží Physics Runtime (MB §1.1, MB:38). ADR-003 to přebírá. | MB:38; `decisions/ADR/ADR-003-gravity-composition.md:37-44` | potvrzeno D-035; RZ-06 (R8 z review WI-010) uzavřen | PE-005; ADR-003 (Proposed); C-07 |
| D-029 | 2026-11-25 | uživatel | Doslova: „V simulaci jednotek používáme zrychlení času, už jsem na to odpovídal v několika chatech, lab bude ve 2 realitách- 1 realita je čistě zobrazení zonio simulací- interaktivní frontend s fyzikou reálného světa. V 2. realitě online/kampaň čas serveru- neumožnuje manipulaci času.“ | UD „Dvě reality labu (2026-11-25)“; dřívější odpovědi: D-015, D-019 | platí; nahrazuje část D-015 o bublině mrakodrapu, uzavírá RZ-03 a RZ-05, v RZ-02 řádky „Server“ a „Čas“ | PE-001; ADR-010; Dílna WI-013..017; wiki workshop |
| D-030 | 2026-11-25 | uživatel | Doslova: „potvrzuji, v první etapě nic neportovat, pokračuj review WI-011.“ Potvrzen návrh orchestrátora: C# planeta a WorldGen se v první etapě neportují, generátor běží v C# na straně serveru na vyžádání, Rust přebírá verzované sektory s hashem; port jen jako celek při změřeném důvodu. | UD „Osud C# kódu planety a WorldGenu (2026-11-25)“ | platí | ADR-016 část 2, ADR-015 (D3 terén); PE-010; WI-012; race_game ADR-042 body 6–7 beze změny |
| D-031 | 2026-11-25 | uživatel; prahy orchestrátor | Doslova: „uděláme ab test, pokud rust přidá režie, tak zustaneme u c++“; upřesněno doslova: „nemyslel jsem c++ doslova“. Výklad orchestrátora: C#. A/B test je **Rust vs C#**; přidá-li Rust režii, zůstává jádro v C#. | UD „A/B test jazyka jádra: Rust vs C# (2026-11-25)“ | platí | D-018, D-030, ADR-016 část 1; WI-022; WI-011 (rameno Rust) |
| D-032 | 2026-11-25 | pravidlo D-031 (uživatel), výsledek měření | Platný běh A/B testu: „pravidlo: režie NE“ (S1a r = 1,0073, S1b r = 0,9969, S2 r = 0,4288; A/A ≤ 0,53 %). Podmínka D-031 je vyhodnocená, jazyk autoritativního jádra zůstává **Rust** (D-018). Meze: jeden notebook, jedna zátěž. | `experiments/core-lang-ab/RESULTS.md`; `agent_pool/shared/reviews/WI-022.md` kolo 5 | platí | D-018, D-030, D-031, ADR-016 část 1; WI-022 |
| D-033 | 2026-11-25 13:00 | uživatel | Doslova „1. Ano“ na otázku: přijmout kontrakt `architecture/contracts/PLANET_SECTOR.md` a k němu bitovou shodu hashe sektoru pod `runtime_profile`. Kontrakt je přijatý, hash bázového sektoru = varianta A (D3). Zbytek OQ-32 (ostatní domény) a OQ-33 / USER-001 rozhodnuty nejsou. Čísla v kontraktu zůstávají návrh, nezměřeno. | `agent_pool/shared/reviews/WI-024.md`; UD „Odpovědi uživatele 2026-11-25“ | platí; implementace čeká na RG-237 (uživatel doslova „2. Ne“, zůstává `blocked`) | PE-010; ADR-015, ADR-016; WI-024; OQ-32 (část) |
| D-034 | 2026-11-25 13:00 | uživatel | Doslova „3. Ano“ na otázku: potvrdit RZ-04. Klient je jen původce příkazů, autorita stavu i účinku příkazu je server. | zonio:72-78; Final:522-526; UD „Odpovědi uživatele 2026-11-25“ | platí; uzavírá RZ-04, upřesňuje D-002 | PE-015; ADR-011; validace V8 |
| D-035 | 2026-11-25 13:00 | uživatel | Doslova „3. Ano“ na otázku: potvrdit RZ-06. Gravitaci skládá a aplikuje jen Physics Runtime; Gravity Service vlastní providery. Výběr těles s detailním modelem (USER-008) rozhodnut není. | Final:113, :475; gpt02:60, :650, :754; MB:38; UD „Odpovědi uživatele 2026-11-25“ | platí; uzavírá RZ-06 (R8), potvrzuje D-028 | PE-005; ADR-003 bod 2; C-07 |
| D-036 | 2026-11-25 13:40 | uživatel | Doslova „3. Ano“ a „4. Ano“ na otázky návrhu V1: smí se data stáhnout na D:; smí být v repu data s licencí BSD a public domain, s licenčním záznamem u každé sady. Zadaná je společná část variant A, B i C: vektory ERFA a `leap-seconds.list`. Varianta A/B/C (tedy odklad porovnání se SPICE a JPL) v odpovědi není a rozhodnutá není. Jiné licence (CC-BY, ShareAlike), herní obsah (CC0) a data Dílny tím dotčené nejsou. | `agent_pool/shared/navrh-V1-casova-data.md`; UD „Odpovědi uživatele 2026-11-25 (13:40)“ | platí; rozhoduje část OQ-33 | PE-002; ADR-001, ADR-002; WI-026 |
| D-037 | 2026-11-25 13:40 | uživatel | Doslova „2. Obojí“ na otázku USER-001: reálná i fiktivní nebeská tělesa. | `agent_pool/shared/navrh-V1-casova-data.md`; UD:97-102; UD „Odpovědi uživatele 2026-11-25 (13:40)“ | platí; uzavírá USER-001 | PE-004, PE-019; ADR-002 bod 2 (mapování na astronomický čas je volitelné) |
| D-038 | 2026-11-25 13:40 | uživatel; výklad kapsle orchestrátor | Doslova: „Dílna musí existovat ve dvou realitách, jedna realita je frontend pro zonio, musí umožnit manipulaci s časem. Druhá (herní varianta) reflektuje herní čas serveru. Proto má mít dílna časovou kapsli. Pokud pro manipulaci času stačí 1 realita (zrychlené běhy chytají longterm bugy)- tak stačí 1 realita.“ Výklad (ne slova uživatele): kapsle = oddělený čas reality 1; v realitě 2 z výroku bublina neplyne. | UD „Odpovědi uživatele 2026-11-25 (13:40)“ | platí v části dvou realit; výklad kapsle je nahrazen D-040 (kapsle není); potvrzuje D-019 a D-029, RZ-03 zůstává uzavřený | PE-001; ADR-010; Dílna (wiki workshop) |
| D-039 | 2026-11-25 ~13:50 | uživatel | Doslova „Varianta A, beru doporučení.“ na otázku 1 návrhu V1. Referencí časových vektorů V1 jsou ERFA a tabulka přestupných sekund; porovnání se SPICE a JPL (gpt01:1260) se odkládá k nebeské mechanice, neruší se. IERS a ostatní sady OQ-33 rozhodnuté nejsou. | `agent_pool/shared/navrh-V1-casova-data.md`; UD „Odpovědi uživatele 2026-11-25 (13:50)“ | platí; rozhoduje další část OQ-33, doplňuje D-036 | PE-002; ADR-001, ADR-002; WI-026 |
| D-040 | 2026-11-25 ~13:50 | uživatel | Doslova „Časovou bublinu/kapsli vynecháme- uděláme 2 reality.“ Dílna má dvě reality (D-029, D-038), časová kapsle ani bublina nebude v žádné z nich jako zvláštní mechanismus. | UD „Odpovědi uživatele 2026-11-25 (13:50)“ | platí; nahrazuje výklad kapsle v D-038, potvrzuje D-029 | PE-001; ADR-010; Dílna (wiki workshop) |
| D-041 | 2026-11-25 po 14:13 | uživatel | Doslova „1. Rust na disk D, …“ (celé v UD) na otázku formátování WI-026: varianta B. `rustfmt` se instaluje do toolchainu jádra na D:, podmínka `cargo fmt --check -p whatif-time` ve WI-026 zůstává (starý kód se podle briefu nepřeformátovává). Zákaz zápisu a mazání na C: je PD-007. | UD „Odpovědi uživatele 2026-11-25 (po 14:13)“; `agent_pool/shared/reviews/WI-026.md` kolo 2 | platí | WI-026 |
| D-042 | 2026-11-25 po 14:13 | uživatel | Doslova „2. Ano“ na otázku: smí po schválení WI-026 ADR-001 ztratit podmínku vektorů a ADR-002 být `Accepted`. Relativistická konvence a IERS zůstávají otevřené. | UD „Odpovědi uživatele 2026-11-25 (po 14:13)“ | platí; **účinné od 2026-11-25**, WI-026 schválen (`agent_pool/shared/reviews/WI-026.md` kolo 3) | PE-002; ADR-001, ADR-002; D-021; WI-026 |
| D-043 | 2026-11-25 po 14:13 | uživatel; znění návrhu dohled | Doslova „3. Ano“ na návrh dohledu k otázce uživatele o běhu fyziky pro Zonio sim. Podle dohledu (ne slova uživatele): v realitě 1 počítá fyziku simulace Zonia podle fixních pravidel a server What If se té reality nedotkne; Unity kreslí a posílá zásahy jako události se simulovaným časem; geometrie je předpočítaná podle rozmístění; kolize a gravitace v Unity běží jen při 1× a simulaci neovlivňují; se skutečnou jednotkou jen 1×; reality sdílejí jen verzovaná data. | UD „Odpovědi uživatele 2026-11-25 (po 14:13)“ | platí v části fyziky Reality 1 a autority Zonio sim; pro sestavování jednotek rozšířeno D-044 (obousměrně), ADR-010 bod 0 se nemění | ADR-010 (beze změny); ADR-017; Dílna (wiki workshop) |
| D-044 | 2026-11-27 ~13:10 | uživatel (přes dohled) | Doslova: „1. Ano, opět logická věc, kterou měl orchestrátor pustit. 2. Chci v dílně sestavovat jednotky, takže potřebujeme obousměrnou interakci. Z backendu sim sestavovat jednotky ve hře, ze hry stavět jednotky do sim.“ (1) Rebuild `*_candidate.exe` v `zonio_app` ze shodného FW schématu a živý A/B běh schválen (lokální commit bez pushe; stálé pravidlo: logický navazující krok v ose schváleného směru orchestrátor založí a pustí sám). (2) Rozšiřuje D-019 a D-043 pro Realitu 1: Dílna je obousměrná pro sestavování Zonio jednotek — jednotka sestavená v Zonio sim se sestaví ve hře a jednotka postavená ve hře vytvoří jednotku v Zonio sim; čtecí část Reality 1 i autorita stavu v Zonio sim zůstávají. | UD „Odpovědi uživatele 2026-11-27 (~13:10)“ | platí; nahrazuje read-only omezení D-019 a rozšiřuje D-043 pro sestavování jednotek v Realitě 1 | ADR-010 (beze změny); ADR-017 (směr Accepted D-044; kontrakt bod 3 Accepted D-045, WI-037); WI-036, WI-037; Dílna (wiki workshop) |
| D-045 | 2026-11-29 | uživatel | Doslova: „Souhlasím se vším, kn5 ve what_if je chyba, resp kn5 je nightracer only. Bezpečně odebrt s ohledem na oba projekty. Nejdříve potřebuji vyřešit mem vrstvu, potom herní tickety.“ Na otázky orchestrátora 1–7: PD-009 funkční akceptace, runner Claude, příkazy konzole WI-056, převzetí `play.ps1`, odebrání KN5 z what_if, stažení manuálů SolaX, ADR-017 bod 3. | UD „Odpovědi uživatele 2026-11-29 (odpověď na decisions inbox)“ | platí; prahy kontraktu ADR-017 zůstávají návrh, nezměřeno | ADR-017 (bod 3 Accepted); PD-009; WI-054..WI-061 |
| D-046 | 2026-12-01 | uživatel | Doslova: „směrování na agy byl dočasný bypass kvůli claude limitům. Agy je volitelné, podle claude limitů.“ a „Agy bylo vynucené dočasně, cíl je využívat agy a claude workery paralelně, ideálně vytvořit config pro supervizor, který bude vybírat workery dynamicky.“ | UD „Odpovědi uživatele 2026-12-01 (runner Claude + agy)“ | platí v části „paralelně“; nahrazuje „pouze agy“ z 2026-11-27; „výchozí Claude, agy podle limitů“ upřesněno D-049 (runner volí pipeline podle aktuálních limitů) | `runner-agy.md` § Kdo volí runner; pool-supervisor `routing.strategy: spread`; `agent_pool/supervisor.json` |
| D-047 | 2026-12-01 | uživatel; T22 rozhodl orchestrátor z delegace | Doslova: „T17 ano, T22 rozhodni, co je pro oba projekty a naší workflow lepší řešení. Potom uprav reference v mem zoně a ADR“. T17: hook `pin-subagent-model.js` (PreToolUse nad Agent) v `.claude/settings.json`. T22: sdílené úložiště `D:/workspace/shared-assets` mimo oba repozitáře, fáze 1 přes junctiony bez přesunu dat. | UD „Odpovědi uživatele 2026-12-01 (T17, T22)“ | platí (hook T17, ADR-018 T22); subagenti v orchestraci se od D-048/D-049 nepoužívají | ADR-018; PD-008; WI-063 |
| D-048 | 2026-12-02 ~14:50 | uživatel (přes dohled) | Doslova: „… pro orchestraci preferuji Oppus (můžeme otestovat Oppus medium). Ohledně subagentů v orchestrační session- testovali jsme a bylo to drahé. Oppus si nastavil Sonnet na high, což bylo ve 4-5 paralelních agentech s 80-100k kontextem dost drahé. Nové tickety nech zablokovat, mem vrstva má přednost.“ | UD „Pokyn uživatele 2026-12-02 ~14:50“ | platí; povolení subagentů z D-047/PD-008 (2026-11-29) pro orchestraci nahrazeno; hold bez výjimek nahrazen výjimkami 17:00 (motokára) a 19:55 (trať v2) | PD-004; PD-008; PD-010; WI-075, WI-076 |
| D-049 | 2026-12-03 | uživatel (předání) | Podle zdroje: orchestrace přímo přes Opus bez paralelních subagentů (zkušenost ≈ 14 USD s pěti paralelními Sonnet High agenty vs. 4–7 USD přímo Opus High, ne měření); runner Claude/agy volí pipeline podle aktuálních limitů; novější pokyn má při rozporu přednost; W01–W09 zakázané. | UD „Pokyn uživatele 2026-12-03“ | platí; upřesňuje D-048 | PD-002; PD-004; PD-008; `runner-agy.md` § Kdo volí runner |
| D-050 | 2026-12-05 | uživatel | Doslova „1. Pokud Claude nemá kvotu -> přepnout 2. pokud má problém pouze 1 řešení- orchestrátor může měnit akceptace. Pokud 2 a více, tak je rozhodnutí na mě 3. 083 je další v pořadí- správně 4. research/gpt slouží pro výzkum herních mechanik 5. elektro není validované, zonio sim integrace není hotová- viz serie ticketů 083+“ | UD „Odpovědi uživatele 2026-12-05“ | platí; (1) upřesňuje D-049 runner, (2) nahrazuje race_game „Standing mandate“ 2026-11-12, (5) nahrazuje UD „GATE elektro prošel“ 2026-11-28 | PD-001; PD-004; PD-006; PD-010; `runner-agy.md` § Kdo volí runner; WI-043 |
| D-051 | 2026-12-05 | uživatel | Doslova „1. mem vrstva uklizená, PD-010 zrušit 2. ok …“ (úplně v UD); body 3–11 elektro (UPS, provoz zdrojů, Solax Ultra, TriplePower, autorita FVE v Zonio Rust backendu, Solax Cloud sim, průřezy, plan_maker) | UD „Pokyn uživatele 2026-12-05 ~18:30“ | platí; ukončuje PD-010 hold; body 4, 8, 9 nahrazují D1/E3 2026-11-28 a R1/R2 doporučení | PD-010; WI-043; WI-084; WI-095; WI-096; WI-097 |

Procesní rozhodnutí PD-001..010 (autonomie, pořadí zdrojů, převzetí race_game, model a rozpočet, kapacita workerů, externí GPT práce, disk C:, subagenti, funkční akceptace, hold) žijí v PD a sem se neopisují (řádky D-0xx jen citují slova uživatele). Výjimkou je D-027, protože mění, které zdroje rozhodnutí platí.

## Rozpory

| ID | Téma | Citace A | Citace B | Výsledný stav |
| --- | --- | --- | --- | --- |
| RZ-01 | Jazyk autoritativního jádra: C++ vs Rust | UD:7 (11:56): „Jazyk jádra jsme v researche rozhodli na c++ kvůli kompatibilitě s unity.“ (D-017) | UD:9 (12:05): Rust (D-018). Final:68: „Authoritative Simulation Runtime — Rust“. `research/gpt` ani `research/claude` jádro v C++ nenavrhují. C++ se v `research/claude` objevuje jen u FW twinů Zonia (zonio:9, :26). | **Rust platí, WI-022 (Rust vs C#) ho potvrdil (D-031, D-032: režie NE). C++ není kandidát; „c++“ bylo podle uživatele nedoslovné.** Napojení Unity je pro oba jazyky stejné (C ABI + P/Invoke, UD:9). ADR-016 zapíše WI-012. |
| RZ-02 | Výklad Dílny: offline/online (Zonio lab vs What If) | zonio:169-179, :259 (2026-11-23, „výklad, potvrdit“): offline dílna = localhost, díly `PROVISIONAL`, časová bublina; online dílna = herní svět, jen `CALIBRATED`, sdílený čas | UD:11-13 (2026-11-24, D-019): Zonio lab je úplně odtržená od What If, jen zobrazuje, autorita stavu i času = Zonio simulace. What If má kopii Dílny jako základnu hráče, řízenou časem serveru. | **Rozdělení D-019 platí.** Řádky „Server“ a „Čas“ tabulky zonio:171-177 jsou nahrazené. Otázka katalogu dílů `PROVISIONAL`/`CALIBRATED` pro What If kopii zůstává otevřená (UD:178-183) do specifikace uživatele (D-020). Výklad zonio:169 uživatel nepotvrdil. **Doplněno D-029:** lab má dvě reality (Zonio zobrazení / What If online a kampaň); otevřený zůstává jen katalog dílů. |
| RZ-03 | Časová bublina mrakodrapu | UD:25 (11:38, D-015): „v časové bublině dílny (mrakodrapu) se řídíme zonio simulací“. UD:194: „časová bublina Dílny už není hypotéza; uvnitř mrakodrapu řídí čas Zonio simulace“. zonio:8, :42-50: pracovní hypotéza bubliny. | UD:13 (11:56, D-019): „What If: kopie Dílny jako základna hráče, řízená časem serveru“. UD:12: čas řídí Zonio simulace jen v Zonio lab. Mrakodrap je What If Dílna (WI-013..015, workshop:88-90). | **Uzavřeno D-029 (2026-11-25), účinný stav:** realita What If běží na čase serveru bez manipulace, bublina v ní není; zrychlení mají jen Zonio simulace v realitě 1 (potvrzeno D-038, D-040). Historie (stav před D-029, překonaný): nerozhodnuto, čekalo na uživatele; D-019 dávalo What If kopii čas serveru a Zonio čas jen Zonio labu, zda uvnitř mrakodrapu existuje bublina řízená Zonio simulací, žádný zdroj neříkal; ADR-010 držel „návrat bubliny na čas světa (T1–T7)“ jako Proposed; otázka byla v outboxu WI-021. |
| RZ-04 | Autorita klient/server | zonio:72: „klient vlastní rozhodnutí, server vlastní fyziku“; zonio:77: klient je autorita příkazů aktuátorů (D-002) | Final:522-526: „Unity remains a presentation client. … it cannot become the authority over persistent world state.“ MB §4.1 zamítá „Unity jako autorita trvalého stavu“. V8 (Final:888-892): Unity necommituje. UD:12: Unity Dílna v Zonio labu „nic nerozhoduje“. | **Uzavřeno D-034 (2026-11-25): uživatel výklad WI-021 potvrdil.** „Rozhodnutí“ klienta v zonio:72 znamená příkazy hráčova kódu, tedy vstup. Stav světa i účinek příkazu počítá server (zonio:76-78, D-001), takže klient není autorita trvalého stavu. Unity je v obou případech prezentace. |
| RZ-05 | Zrychlený čas příběhu vs čas serveru 1:1 | zonio:8, :48, :252: makro doména zrychlená, kapitoly po rocích. zonio:240: zrychlení „platí v single-playeru“, sdílený svět potřebuje vlastní pravidlo. | UD:10 (D-016): svět What If běží 1:1 s reálným časem, sdílený svět nemá zrychlení, „Manipulace času jen uvnitř simulací.“ | **Uzavřeno D-029 (2026-11-25), účinný stav:** sdílený svět i kampaň běží na čase serveru 1× bez manipulace (D-016, D-029). Historie (stav před D-029, překonaný): zrychlení a skoky příběhu v single-playeru žádné rozhodnutí neřešilo (T4, T5 v zonio:281-282). |
| RZ-06 | Kdo skládá gravitaci (R8 z review WI-010) | Final:172: „Gravity composition — Gravity Service“ | Final:113: „Gravity composition and application — Physics Runtime“. Final:475: „Physics composes and applies the resulting accelerations exactly once.“ gpt02:60 (vlastník fyzikálního vyhodnocení skládá příspěvky a aplikuje korekce rámce), gpt02:650 (ADR-GRAV-002: výhradní univerzální skládání), gpt02:754 (jedna univerzální autorita skládání a integrace). | **Baseline drží Physics:** MB §1.1 (MB:38) a ADR-003 (D-028, Proposed). **Uzavřeno D-035 (2026-11-25): skládá jen Physics.** Z USER-008 (UD:104-109) zůstává výběr těles. |
| RZ-07 | MB §10 vs rozhodnutí 2026-11-24 (zastaralý text) | MB:300: „Nic z tabulky není rozhodnuto.“ MB §5 C-02, C-03, C-09 a §8 R1 (MB:214-221, :260) „čeká na uživatele“. Odkazy MB §10 na UD (`UD:7-12`, `UD:28-33` …) míří na řádky z doby před WI-020. | UD:5-19 (D-015, D-016, D-021..D-024), ADR-001, ADR-008, ADR-010 a ADR-013 Accepted (`decisions/ADR/README.md:5`). | **Platí UD a tento rejstřík. Uzavřeno 2026-11-25 (WI-023):** MB §5, §8, §10 i blokátory B1–B4 nesou D-xxx podle tohoto rejstříku (`agent_pool/shared/reviews/WI-023.md`). |

## Vazba ADR → D

| ADR | Stav (hlavička ADR) | Rozhodnutí |
| --- | --- | --- |
| ADR-001 | Accepted | D-021; vektory V1 splněny WI-026 (D-036, rozsah D-039); D-042: bez podmínky vektorů; přetečení a wire kód otevřené |
| ADR-002 | Accepted | D-021 (OQ-04 uzavřeno), D-037 (USER-001 uzavřeno), D-036 a D-039 (část OQ-33: ERFA + přestupné sekundy, SPICE/JPL odloženo); D-042: Accepted (WI-026 schválen); IERS, relativistická konvence a umístění převodů otevřené |
| ADR-003 | Proposed | D-028 + D-035 (bod 2 rozhodnut, RZ-06 uzavřen); USER-008 (výběr těles) otevřené |
| ADR-004 | Proposed | D-018 (jazyk); OQ-19 a backend otevřené |
| ADR-005 | Proposed (conditional) | D-018 (jazyk); ECS knihovna otevřená |
| ADR-006 | Proposed | žádné D; OQ-06, OQ-19 otevřené |
| ADR-007 | Proposed | žádné D; USER-006, OQ-18, OQ-05 otevřené |
| ADR-008 | Accepted | D-022; OQ-24 otevřené |
| ADR-009 | Proposed (conditional) | žádné D; K9/R7 otevřené |
| ADR-010 | Accepted | D-015, D-016, D-029 (RZ-03 uzavřen) |
| ADR-011 | Proposed | D-016 (USER-003), D-001, D-034 (RZ-04 uzavřen); USER-010 otevřené |
| ADR-012 | Proposed | D-021 (OQ-04); USER-010 otevřené |
| ADR-013 | Accepted | D-023, D-024 |
| ADR-014 | Proposed | D-023, D-024; OQ-18, USER-006, USER-007 otevřené |
| ADR-015 | Proposed | D-018 (jazyk), D-033 (bázový sektor D3, bitová shoda); zbytek OQ-32 a OQ-24 otevřené |
| ADR-016 | část 1 Accepted (podmínka A/B splněna, D-032); část 2 Accepted pro první etapu (WI-012, 2026-11-25) | D-018 + D-031 + D-032 (jazyk Rust, A/B režie NE), D-030 (C# kód v první etapě neportovat) |

## Otevřené (nejsou rozhodnutí)

- **V UD jako otázky:** USER-006, USER-007, USER-008, USER-010; OQ-06, OQ-18, OQ-19, OQ-24, OQ-32 (zbytek), OQ-33 (zbytek po D-036 a D-039); B1–B4; operace odvozených větví; tři otázky Dílny (UD:178-199). OQ-05 je validační parametr (UD:210).
- **Ze zdrojů, do UD doplněno ve WI-023 (UD:240-252, stále otevřené):** zonio:261 (bod 4: „Datové zdroje: schválit páteř WDI + Eurostat + OECD + ČSÚ + ČNB ARAD + GDELT; V-Dem jen s oddělenými daty (ShareAlike); IMF, ACLED a FRED s copyrightem vyloučit.“). Je to licence a zdroj dat, tedy rozhodnutí uživatele. RZ-03 (bublina) a RZ-05 (zrychlení v kampani) uzavřelo D-029. Z gpt04:1524: samostatné rozhodnutí o kompatibilitě verzí modelů před implementací perzistence.
- Vypuštěné OQ (OQ-09, 10, 11, 17, 20..23, 25..29, 31) se nevracejí (UD:211).

## Příloha A — pokrytí grepu v `research/gpt` a `research/claude`

Příkaz (PowerShell, bez rozlišení velikosti písmen): `Select-String -Path research/gpt/*.md, research/claude/*.md -Pattern 'rozhodn|Rozhodnuto|decided|Decision|uživatel'`. Výsledek: 155 řádků v 11 souborech. S rozlišením velikosti písmen je jich 69, ty jsou podmnožinou. Každý řádek patří do jedné z kategorií níže, nezařazený nezůstal žádný (vyloučený podíl 0 / 155).

- **→ D-xxx:** řádek je zdrojem rozhodnutí v rejstříku.
- **návrh:** rozhodovací věta GPT dokumentu. Je to návrh (`AGENTS.md`, Sources), ne rozhodnutí. Uvedena je vazba na PE/ADR, kde návrh žije.
- **otevřené:** otázka, kterou drží UD, MB nebo ADR jako nerozhodnutou.
- **není rozhodnutí:** nadpis, výhrada autora, koordinační tabulka, technický pojem („commit decision“, „NPC decision“) nebo odkaz na zakázaný nástřel.

Klíč první buňky: `final` = Final, `gpt0N` = `research/gpt/gpt0N.md`, `wi016`, `zonio`. Čísla jsou řádky souboru.

| Řádky | Kategorie | Důvod / vazba |
| --- | --- | --- |
| `final:20, 22, 26` | není rozhodnutí | Inventář repa a výhrada: GPT dokumenty i doporučení jsou návrhy, ne přijatá rozhodnutí (Final:26). |
| `final:31, 47` | návrh | Ústřední architektonické rozhodnutí Final §1.1. MB §1 ho drží jako baseline k review (MB:3, :25). |
| `final:128, 132, 162, 187, 221, 256, 290, 327, 361, 407` | návrh | Rozhodovací matice Final §2, „Accept conditionally“ (Final:133-142: „None should be declared fully accepted…“). Promítá se do PE-001, PE-005, PE-006, PE-007/008, PE-011, PE-009, PE-010/013, PE-014 jako Accepted-conditional (`decisions/PE_REGISTER.md`). Final:162 = zamítnutá varianta MB §4.1. Final:187 souvisí s RZ-06. |
| `final:429` | → D-021 | Final sám říká, že epocha a kvantum jsou návrh. Rozhodnuto z delegace (UD:16). |
| `final:763` | návrh | Přetížení jako kontrakt první třídy → PE-020 (bez ADR). |
| `final:797` | není rozhodnutí | Doporučený formát záznamu změny. |
| `final:802, 803, 805, 806` | návrh | Registr PE Final §7 → `decisions/PE_REGISTER.md`. |
| `final:828, 829` | → D-015, D-016, D-022, D-023, D-024 / otevřené | Seznam USER-001..010 pro uživatele. Rozhodnuto: USER-002 (D-015), USER-003 (D-016), USER-004 (D-023), USER-005 (D-024), USER-009 (D-022). Otevřené: USER-001, 006, 007, 008, 010. |
| `final:988` | není rozhodnutí | Podmínka formální baseline (MB §9). |
| `gpt01:19, 629` | návrh | Exekutivní volba a volba alternativy GPT-01 (čas) → PE-001..003; ADR-001, ADR-010. |
| `gpt01:1138, 1140, 1142, 1161, 1163` | návrh | Tabulka ADR-TIME-xxx pro integrátora a jejich priority (gpt01:1165-1167) → ADR-001, ADR-010. |
| `gpt01:82` | není rozhodnutí | Výhrada: návrhy nejsou přijatá globální rozhodnutí. |
| `gpt01:235` | není rozhodnutí | Odkaz na rozhodnutí v zakázaném nástřelu. Necituje se. |
| `gpt01:514, 1464` | není rozhodnutí | Slovo „decision“ v obecném smyslu. |
| `gpt01:1313, 1401` | otevřené | Úvod otevřených otázek. Retence historie → OQ-24 (UD:139-144). |
| `gpt01:1452` | není rozhodnutí | Doporučené pořadí integrace (MB §9). |
| `gpt02:45, 49, 645, 647, 661` | návrh | Gravitace → PE-005, ADR-003. ADR-GRAV-xxx čekají na přijetí integrátorem (gpt02:661). |
| `gpt02:618` | není rozhodnutí | Koordinační seznam. |
| `gpt02:748` | otevřené | Otevřené otázky gravitace → USER-008 (UD:104-109). |
| `gpt02:774` | není rozhodnutí | Nadpis seznamu podkladů. |
| `gpt02:811` | návrh | Názor autora, že vyhodnocení a integraci vlastní fyzika (gpt02:809). Podporuje stranu Physics v RZ-06. |
| `gpt03:19, 380, 726` | návrh | Regiony vs fyzikální ostrovy, alternativa 3 → PE-006, PE-012, PE-017; ADR-004, ADR-006, ADR-009. |
| `gpt03:65` | není rozhodnutí | Přehled „existing decisions“ ze zakázaných nástřelů. Necituje se. |
| `gpt03:122` | není rozhodnutí | Rozlišení návrhů a rozhodnutí. |
| `gpt03:620` | otevřené | Sloučení ostrovů s různou časovou škálou → R2 (MB §8), B1:60. |
| `gpt03:715, 716` | není rozhodnutí | Koordinační tabulka. |
| `gpt03:873` | otevřené | Úvod otevřených otázek → OQ-19 (UD:132-137). |
| `gpt04:19, 571, 1209, 1213, 1253, 1587` | návrh | Identita a stav entity → PE-007, PE-008; ADR-005 (ADR-ENTITY-xxx k přijetí integrátorem). |
| `gpt04:118` | není rozhodnutí | „Existing decision“ ze zakázaného nástřelu. Obsah drží PE-007 přes Final §2.4. |
| `gpt04:1192, 1194` | není rozhodnutí | Koordinační tabulka. |
| `gpt04:1418, 1534` | otevřené | Otevřené otázky a připravenost ke zmrazení. |
| `gpt04:1524` | otevřené | Doporučuje samostatné rozhodnutí o kompatibilitě verzí modelů. V UD ani v ADR samostatně není (nejblíž OQ-24, ADR-015). Viz Otevřené. |
| `gpt05:28, 607, 912, 913` | návrh | Mutace světa → PE-011, PE-018; ADR-013. |
| `gpt05:486, 791, 801, 1028` | není rozhodnutí | Technický pojem „commit / transaction decision“, tedy rozhodnutí protokolu za běhu. |
| `gpt05:619` | není rozhodnutí | Vložené CSS diagramu Mermaid (třída `.mermaid-decision`). |
| `gpt05:900, 910, 1197` | není rozhodnutí | Koordinace a závislosti. |
| `gpt05:1101, 1125, 1129` | → D-023, D-024 | Otázka transakčního koordinátoru. UD:65 a UD:79 cituje gpt05:1121-1129. Rozhodnuto USER-004 a USER-005. |
| `gpt05:1166` | otevřené | Protokol synchronizace hranic → B1, PE-017, OQ-06. |
| `gpt05:1222` | není rozhodnutí | Odkaz na oddíly zakázaného nástřelu. Necituje se. |
| `gpt05:1226` | není rozhodnutí | Výhrada: návrhy nejsou přijatá rozhodnutí. |
| `gpt06:17, 40, 579, 1169, 1177, 1185, 1193, 1201, 1209, 1217, 1225, 1249, 1257` | návrh | Multirate plánovač → PE-009, ADR-010. Jedna logická osa (gpt06:1177) je slučitelná s D-015 a D-016. |
| `gpt06:1233` | návrh | Změna věrnosti zachová stav → PE-014, ADR-014. |
| `gpt06:1241` | návrh | Zmeškané termíny → PE-020 (bez ADR). |
| `gpt06:287, 291, 1052` | není rozhodnutí | Slovo v tabulce frekvencí. |
| `gpt06:1152, 1156` | není rozhodnutí | Koordinační tabulka. |
| `gpt07:17, 600, 1064, 1066, 1164` | návrh | Determinismus a replay → PE-010, PE-013; ADR-015, ADR-008. gpt07:1066 výslovně „not decisions already accepted“. |
| `gpt07:9, 142` | není rozhodnutí | Metodická výhrada autora. |
| `gpt07:670, 774, 801` | není rozhodnutí | „NPC decision“ je stav AI, ne rozhodnutí architektury. |
| `gpt07:927` | otevřené | Atomický protokol fencingu → R7/K9 (MB §7, §8), ADR-009. |
| `gpt07:1053` | není rozhodnutí | Koordinace. |
| `gpt08:25, 31, 618, 1177, 1590` | návrh | Přechody věrnosti → PE-014, PE-016; ADR-014. |
| `gpt08:63` | není rozhodnutí | Výhrada: syntéza není přijaté rozhodnutí. |
| `gpt08:121` | otevřené | Společné úrovně věrnosti vs úrovně subsystémů → C-08 `FidelityLevel` (MB §5, rozhodnuto podmíněně). |
| `gpt08:217, 344` | není rozhodnutí | Funkce rozhodování o věrnosti za běhu (technický pojem). gpt08:344 navíc odkazuje na nástřel. |
| `gpt08:1164, 1545` | není rozhodnutí | Koordinace a závislosti. |
| `gpt08:1405` | otevřené | Rozhodnutí mimo GPT-08 → USER-006, USER-007, OQ-18 (UD). |
| `wi016:140` | není rozhodnutí | Nadpis oddílu. |
| `wi016:141` | → D-013 | Otázka velikosti, uživatel ji potvrdil (reviews/WI-014:20). |
| `zonio:9, 19, 257` | → D-001 | Rozdělení klient/server. zonio:9 je zdrojem i pro D-002. |
| `zonio:68, 72` | → D-002 | Pravidlo důvěry, rozpor RZ-04. |
| `zonio:11, 149, 259` | → D-003 | Kalibrovaný twin, rozpor RZ-02. |
| `zonio:91, 260` | → D-004 | ARM desky. |
| `zonio:140, 262` | → D-005 | Blender MCP. zonio:262 je zdrojem i pro D-006. |
| `zonio:183` | → D-006 | Obsah za běhu. |
| `zonio:264` | → D-007 | Umístění dokumentu, tickety. |
| `zonio:258, 270, 272` | → D-008 | Research řízení času T1–T7. |
| `zonio:14` | → D-009 | Nadpis zadání (zonio:16-19). |
| `zonio:146` | otevřené | CC0 pro data → UD:185-190 (otázka uživatele). |
| `zonio:246, 255` | není rozhodnutí | Brána fáze F0 a nadpis sekce 7. Rozhodnuté body sekce 7 jsou D-001, D-003 až D-008, otevřené body 4 a 5b jsou v oddílu Otevřené. |
| `zonio:12` | není rozhodnutí | „uživatelském režimu“ = user-mode emulace procesů. |

Souhrn: final 25, gpt01 14, gpt02 9, gpt03 9, gpt04 12, gpt05 18, gpt06 20, gpt07 12, gpt08 12, wi016 2, zonio 22 = 155. Kategorie: → D-xxx 25 řádků (final 3, gpt05 3, wi016 1, zonio 18), návrh 68, otevřené 13, není rozhodnutí 49. `final:828, 829` se počítá jako → D-xxx, ačkoli část bodů zůstává otevřená. Kontrolu dělá skript `artifacts/tmp/coverage.py` (outbox WI-021): 0 chybí, 0 navíc, 0 duplicit.
