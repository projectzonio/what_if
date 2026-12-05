# WI-096 — Konstrukce: plan_maker — použít, portovat, nebo vyřadit

**Stav:** Research (`WI-096`), bez změny kódu. `D:/workspace/zonio_app/**` jen čteno.
**Zadání:** odpověď uživatele 2026-12-05, bod 11 (`decisions/USER_DECISIONS.md:420`, D-051 `decisions/DECISION_LOG.md:81`): „plan maker je potřeba prostudovat, jestli a jak použít/portnout... Ve what_if budeme mít konstrukční část- stavění domů, sítí, rozvodů... Plan maker byl prototyp na rychlou tvorbu plánu a výpočtu materiálu pro moje podnikání. Jestli se nehodí- vyřadit.“
**Třídy důkazů** (jako `research/claude/wi060-elektro-r3-planmaker.md:4`): `[V]` ověřeno v této relaci (`path:řádky` nebo příkaz), `[O]` návrh / odhad, nezměřeno. Cesty `zonio_app` níže jsou relativní k `D:/workspace/zonio_app/`, cesty `plan_maker/` k `D:/workspace/zonio_app/simulace/plan_maker/`.

---

## 0. Doporučení v jedné větě

**Portovat části, aplikaci samotnou pro What If vyřadit.** Do What If převzít jako *specifikaci a testovací případy* (ne jako kód) pravidla výkazu kabelů, katalog 8 typů symbolů a volitelně jednosměrný import `plan-editor-v2`. 2D PDF editor, renderer, PDF/PNG export a `server.js` do What If nepatří. O tom, zda plan_maker zůstane v `zonio_app` jako nástroj pro podnikání uživatele, rozhoduje uživatel. Tento ticket to neřeší (§5, otázka Q1). Důvody jsou v §3, rozsah v §4.

---

## 1. Inventura plan_makeru `[V]`

### 1.1 Rozsah a struktura

Měřeno `wc -l` přes všech 24 souborů ve složce: **2 841 řádků** celkem (bez `node_modules`, ta ve složce není).

| Část | Soubory (řádky, `wc -l`) | Co dělá |
| --- | --- | --- |
| Server | `server.js` (125), `symbol-loader.js` (120) | Express, statické soubory, bundle symbolů, `default-home` / `home-3d` export, PDF proxy (`server.js:25-115`) |
| Stav / formát | `public/modules/01-state.js` (133) | `plan-editor-v2`, výchozí `materialSettings`, uložení do `localStorage` (`01-state.js:1-15,65-133`) |
| Import PDF | `02-pdf-import.js` (369) | pdf.js, rasterizace 1. strany, maskování štítků (`02-pdf-import.js:1-39`) |
| Kreslení / interakce | `03-renderer.js` (280), `04-hit-test.js` (67), `05-interactions.js` (286), `07-ui-bindings.js` (279), `08-init.js` (31), `app.js` (3) | 2D canvas editor |
| Export | `06-export.js` (168) | PNG, PDF (jsPDF) + strana „Souhrn materialu“ (`06-export.js:33-97`) |
| **Výpočet materiálu** | `09-material.js` (217) | délky kabelů po trasách, přívod/propoj, svislé úseky, prořez (`09-material.js:23-174`) |
| Symboly | `public/symbols/*.js` (9 souborů, 222) | registry + 8 kreslených typů (`symbol-loader.js:6-16`, `symbols/00-registry.js:4-23`) |
| UI | `index.html` (161), `styles.css` (347) | |
| Dokumentace | `docs/README.md` (33) | port, endpointy, původ |

### 1.2 Formát `plan-editor-v2`

Strukturu kořene JSON zdokumentoval WI-060 (`research/claude/wi060-elektro-r3-planmaker.md:12-26`). Při ověření proti `01-state.js:65-78` souhlasí. Pro konstrukční vrstvu podstatné:
- Souřadnice jsou **2D pixely canvasu**, měřítko je jediné číslo `metersPer100px` (`01-state.js:5`; `09-material.js:25`). Výšku, patro ani polohu budovy formát nemá (`01-state.js:65-78`).
- Doména je jen **elektro silnoproud uvnitř jednoho výkresu**: symboly (zásuvky, vypínače, světla, rozvaděč), trasy `link|supply` a okruhy `{id,name,color}` (`01-state.js:26,88-93`). Zdi, místnosti, desky, potrubí a datové sítě formát nemá. Místnosti nese až oddělený `manifest` virtuálního domu, který `server.js:56-94` slučuje do projekce `home-3d`.
- Původ je **skleník**: klíč úložiště `greenhouse-plan-editor-v2` (`01-state.js:1`), výchozí název exportu `sklenik-elektro-plan` (`06-export.js:16,30`), vyjmuto z `tools/greenhouse-plan-editor` (`docs/README.md:3`).

### 1.3 Výpočet materiálu (`09-material.js`)

- Vstup: `state.routes[].points[]` a symboly. Výstup: `rows[]` (řádek za úsek), `routeSummaries[]` a `totals` (přívody / propoje, počet vývodů k přístrojům, celkem s prořezem a bez něj) (`09-material.js:23-102`).
- Délka úseku = 2D `Math.hypot` × `metersPerPixel` (`09-material.js:154`). Svislé úseky = `|výška trasy − výška přístroje|` podle typu symbolu (`09-material.js:162-174`). K rozvaděči se přičte pevný „spád“ `switchboardDropM` (`09-material.js:130-134`). Prořez je procento z celku (`09-material.js:99-100`).
- Výchozí parametry jsou jen `defaultMaterialSettings`: zásuvka 0,4 m, vypínač 1,2 m, světlo 2,6 m, propoj 0,5 m, přívod 3 m, rozvaděč spád 3 m, prořez 10 % (`01-state.js:3-15`). Jsou to hodnoty z praxe uživatele zadané v kódu, v What If se nikdy neměřily. Pro What If jsou to **výchozí parametry, ne konstanty**.
- Úsek se třídí na přívod a propoj automaticky: přívodem je úsek po rozvaděči, dokud trasa nedojde k prvnímu přístroji (`09-material.js:125-126`).
- Výkaz zná jen **délku kabelu v metrech**. Typ a průřez kabelu, krabice, lišty, chráničky, jističe ani ceny nezná (`09-material.js:28-38`). Počty přístrojů podle typu sčítá jen PDF export (`06-export.js:120-152`).

### 1.4 Závislosti a spouštění

- Runtime: `express`, `pdfjs-dist`, `jspdf` jsou deklarované v `vanilla_v1.11/package.json:65,68,71`. Spouští se skriptem `"plan-maker": "node ../simulace/plan_maker/server.js"` (`vanilla_v1.11/package.json:10`).
- **Nový nález `[V]` (měřeno):** `node -e "require.resolve('express')"` spuštěný ve složce `plan_maker/` skončí `MODULE_NOT_FOUND`. Ve `simulace/`, v kořeni `zonio_app/` ani v `D:/workspace/` žádné `node_modules` není (`ls`, `NODE_PATH` prázdné, Node v22.14.0). Node hledá moduly od složky skriptu nahoru, ne od `vanilla_v1.11/`, kde `node_modules` leží. `npm run plan-maker` by proto spadl už na `server.js:3`. Neověřeno je, zda to v běžném prostředí uživatele obchází jiné `NODE_PATH`.
- Cesty k `pdfjs`/`jspdf` a k výchozímu domu míří do neexistujícího `../../v1.11` (`server.js:9,26-27`). Nález už je ve WI-060 (`wi060-elektro-r3-planmaker.md:38-40`), znovu ověřeno: `zonio_app/v1.11` neexistuje, soubory leží v `vanilla_v1.11/...` (`ls`).
- **Nový nález `[V]`:** `index.html:157` načítá `/api/plan-editor/symbols/bundle`, ale server registruje jen `/api/plan-maker/symbols/bundle` (`server.js:30`). Hned za tím `index.html:158` načte `symbols/switchboard.js`, který volá `window.PlanEditorSymbols.register`. Registry ovšem definuje `symbols/00-registry.js:23`, a ten je jen v bundlu, který se nenačte. Ze statického čtení plyne, že po opravě `express` by se symboly nevykreslily. Za běhu neověřeno.

### 1.5 Testy

V `plan_maker/` žádný test není (výpis 24 souborů, §1.1). Skript `test:home-sim` (`vanilla_v1.11/package.json:26`) testuje jen `simulace/home/tests/*`. Grep `plan_maker|plan-maker|calculateMaterial` po `zonio_app/tools` testy plan_makeru nenašel, jen spouštěč agenta `tools/agents/launch-claude-plan-maker.cmd`.

### 1.6 Vlastnictví a licence

- `zonio_app/LICENSE:1-3` i `zonio_app/simulace/LICENSE:1-3`: MIT, copyright drží uživatel (2025–2026). `zonio_app/NOTICE:1-6`: kód MIT, dokumentace CC BY-SA 4.0 (`LICENSE-DOCS`). `vanilla_v1.11/package.json:55` `"license": "MIT"`.
- Hlavičky souborů plan_makeru licenci ani copyright neuvádějí (grep `copyright|licen|spdx` v hlavičkách modulů a `symbol-loader.js`: 0 zásahů).
- Třetí strany jsou jen knihovny z npm (`express`, `pdfjs-dist`, `jspdf`). Pro What If je to důležité jen tehdy, kdyby se přenášel kód UI. Doporučení (§3) přenáší jen pravidla, takže knihovny ani jejich licence do What If nejdou.
- Git: celá `simulace/` vznikla v `zonio_app` jedním commitem `2fc8803` (2026-07-06, „Initial commit: simulace/“). Plan_maker má v gitu jen tento commit (`git log -- simulace/plan_maker`), starší historie je v `tools/greenhouse-plan-editor` mimo tuto složku (`docs/README.md:3`).

### 1.7 Další nálezy nad rámec WI-060 `[V]`

1. **Import PDF je napsaný pro jeden konkrétní výkres.** Masky jsou zadané pevnými poměry stran (`02-pdf-import.js:57-61,65-106`). `repairKnownWallSegments` do *každého* importovaného PDF dokreslí svislou černou zeď na `x = 0,374·šířky` (`02-pdf-import.js:31-32,344-354`). Na jiném půdorysu by takto vznikla falešná zeď.
2. **Ruční přívod/propoj výkaz ignoruje.** UI ukládá `segmentKinds` (`05-interactions.js:106-108`, `01-state.js:92,113-119`), ale `calculateMaterial` třídí úseky jen automaticky (`09-material.js:61,126`).
3. **Bezpečnost (informativně, zonio lane):** `/source.pdf?file=<cesta>` pošle libovolný soubor z disku, na který proces dosáhne (`server.js:104-115`). `app.listen(port)` neomezuje rozhraní (`server.js:117`). Pro What If z toho plyne jen to, že tento server do What If nepatří ani jako proxy.

---

## 2. Co potřebuje stavební vrstva What If

| Potřeba What If | Zdroj | plan_maker | Shoda |
| --- | --- | --- | --- |
| Server je autorita, klient (Unity) jen posílá příkazy | D-001, D-002, D-034 (`decisions/DECISION_LOG.md:31-32,64`) | Celý stav žije v prohlížeči a v `localStorage` (`01-state.js:121-133`), server jen servíruje soubory (`server.js:25-115`) | ✗ |
| Stavba = verzovaná mutace světa (commit → konvergence → aktivace), deterministický výsledek | `research/gpt/final_for_orchestrator.md:262-280`; `research/gpt/gpt07.md:661` („Construction — D3 for mutation results, versioned operations and geometry“); `research/gpt/gpt05.md:110-125` (`BuildingPlaced`); ADR-013 (`decisions/ADR/ADR-013-world-mutation.md:17-28`) | Editace přímo v JSON dokumentu, bez revizí, ID z `Date.now()` + `Math.random()` (`01-state.js:17-19`) | ✗ |
| Stavby v jednom regionu (v1) | USER-005, ADR-013 (`ADR-013-world-mutation.md:19`) | Nemá polohu ve světě (§1.2) | — |
| Logická identita stavby oddělená od fyzické konektivity | `research/gpt/gpt03.md:896-902` | Nemá | — |
| 3D: patra, výšky, šachty, prostupy deskou, trasy ve 3D | WI-041 §3.1–3.2 (`research/claude/wi041-elektro-architecture.md:94-120`); `BuildingModel.cs` metry, `y` nahoru (`wi041-elektro-architecture.md:14`) | 2D pixely, výšky podle typu symbolu (§1.2, §1.3) | ✗ |
| Generátor + vrstva hráčských mutací (`EffectiveElectroGraph = ApplyMutations(Generate(...), log)`) | `wi041-elektro-architecture.md:96-111` | Jen ruční kreslení, generátor nemá | ✗ |
| Elektro DTO: komponenty, svorky po vodičích, kabely s průřezem, jištění, fáze | `wi041-elektro-architecture.md:31-79`; WI-060 §2 (`wi060-elektro-r3-planmaker.md:44-82`) | 1 `connector` na symbol, okruh jen `{id,name,color}` (`01-state.js:21-23,26`) | částečně: mapování symbolů ve WI-060 §2.3 |
| Domy, sítě, rozvody obecně (ne jen elektro) | bod 11 uživatele (`USER_DECISIONS.md:420`) | Jen silnoproud uvnitř budovy, 8 typů (`symbol-loader.js:6-16`) | ✗ |
| Výkaz materiálu | bod 11 („výpočet materiálu pro moje podnikání“) | Ano, jen kabely v m, se známými chybami (`wi060-elektro-r3-planmaker.md:30-37`; §1.7 bod 2) | **částečně: hlavní přínos** |
| Zonio sim a hra oddělené | odpověď 8, D-051 (`USER_DECISIONS.md:420`: „Zonio sim jsou součástí backend RUST serveru, do hry nemíchat!“) | Plan_maker je nástroj zonio lane, `home-3d` projekce domu Zonio sim (`server.js:56-94`, `simulace/home/runtime/home-sim-engine.js:403`) | ✗ jako součást hry |

---

## 3. Varianty a doporučení

### Varianta A — použít jako externí nástroj (beze změny architektury)
- Pro: existuje, uživatel ho zná a jeho výkaz odpovídá řemeslné praxi.
- Proti: do What If by vstupoval 2D dokument bez autority serveru, revizí a výšek (§2, řádky 1–5). Každé použití by stejně potřebovalo konverzi na DTO (WI-060 §2). Dnes se ani nespustí (§1.4), takže nástroj je nejdřív potřeba opravit v zonio lane. Pokrývá jen elektro, ne domy a sítě. Míchá nástroj Zonio do hry proti odpovědi 8 (D-051).
- Rozsah: oprava nástroje (WI-060 ZPM-01 + nálezy §1.4) a obousměrný konvertor (WI-060 ZPM-03). **M** pro zonio lane plus **M** pro What If, a herní konstrukci to stejně nevyřeší.

### Varianta B — portovat části (**doporučeno**)
Portuje se **znalost, ne kód**. JS UI do Unity klienta ani do C#/Rust serveru nepřechází.
1. **Pravidla výkazu kabelů** (`09-material.js:104-174`, parametry `01-state.js:3-15`) se stanou specifikací serverového výpočtu délek. Kam: elektro vrstva podle WI-041 E2 (`wi041-elektro-architecture.md:160`, „routování kabelů po trasách, solver“), s opravami ve WI-060 §3.2 (`wi060-elektro-r3-planmaker.md:100-106`): 3D délka, průběžný přístroj 2× svisle, rozvaděč z výšek, přechod výšek tras. Výchozí výšky budou parametry katalogu nebo profilu, ne konstanty. Ke každé ze tří známých chyb a k §1.7 bodu 2 jeden regresní test.
2. **Katalog 8 typů symbolů** (`symbol-loader.js:6-16`) se stane počátečními `catalogId` a výchozími svorkami podle WI-060 §2.3 (`wi060-elektro-r3-planmaker.md:68-82`), včetně pravidla „nejdřív `meta.class`, pak `type`“ (`:81-82`).
3. **Volitelně: jednosměrný import `plan-editor-v2` → DTO** jako dávkový převod (např. výchozí dům Zonio do Dílny). Obousměrný round-trip ze ZPM-03 doporučuji jen tehdy, když uživatel na otázku Q1 odpoví, že plan_maker v zonio lane chce dál rozvíjet.
4. Výkaz materiálu se v What If rozšíří z „kabel v m“ na serverovou projekci nad efektivním grafem stavby (kabely podle `cableSpecId`, krabice, žlaby, prostupy, přístroje). V terminologii ADR-013 jde o odvozený pohled, ne o samostatný dokument `[O]`.
- **Co se neportuje:** PDF import (navázaný na jeden výkres, §1.7 bod 1), 2D renderer a interakce (klientem je Unity, D-001), PDF/PNG export, `localStorage`, `server.js` včetně proxy (§1.7 bod 3).
- Rozsah: portovaná logika má 217 + 13 řádků (`09-material.js` + `01-state.js:3-15`), tedy asi 8 % z 2 841 řádků plan_makeru (`wc -l`). Jako přepsaná specifikace a testy uvnitř WI-041 E2 je to **S**. Volitelný import (bod 3) je **S**. Rozšíření výkazu na celou konstrukci (bod 4) je **M** a závisí na modelu konstrukce, který ještě neexistuje (§4, T3). Velikosti jsou relativní, nezměřené.

### Varianta C — vyřadit úplně
- Pro: nejméně práce, žádná vazba na zonio lane.
- Proti: zahodila by jediný existující a doménově ověřený zdroj pravidel výkazu (výšky montáže, přívod/propoj, prořez) a mapování symbolů, které WI-060 už zpracoval. Rozdíl proti B je malý: B přenáší jen specifikaci a testy.
- Rozsah: **XS** (nic).

### Proč B
B je jediná varianta, která zachová přínos, o kterém uživatel mluví („výpočet materiálu“), a zároveň dodrží autoritu serveru (D-001, D-034), mutace stavby (ADR-013) a oddělení Zonio od hry (D-051 bod 8). A nesplňuje autoritu ani 3D a nepokrývá domy a sítě (§2). C zahazuje pravidla, která B převezme skoro zadarmo. Rovnocenné varianty proto nezůstaly a otázku „A nebo B“ uživateli nekladu. Otevřená zůstává jen otázka mimo What If (Q1).

---

## 4. Návrh navazujících ticketů `[O]`

| Návrh | Role | Obsah | Závislosti | Velikost |
| --- | --- | --- | --- | --- |
| **T1 — Pravidla výkazu kabelů do elektro vrstvy** | implementace (část WI-043 E2, nebo samostatný ticket pod stejnou branou) | Serverový výpočet délek podle §3 B1 + regresní testy ke třem chybám z WI-060 §1.2 a k §1.7 bodu 2. Výchozí výšky jako parametry. | brána WI-043 (D-050, D-051; `USER_DECISIONS.md:421`) | S |
| **T2 — Katalog symbolů → `catalogId`** | implementace (WI-043 E1, datový katalog) | 8 typů ze `symbol-loader.js:6-16` → `catalogId` + výchozí svorky (WI-060 §2.3) | WI-041 E1 | S |
| **T3 — Konstrukce (research): model stavby domů, sítí a rozvodů** | Research | Společný model konstrukčních mutací (zdi, desky, prostupy, trasy, potrubí, datové sítě) nad `BuildingSpec` a ADR-013; kde je elektro jen jedna doména; výkaz materiálu jako odvozená projekce. Bod 11 uživatele zmiňuje „domy, sítě, rozvody“, což WI-041 (jen elektro) nepokrývá. | ADR-013, WI-041 | M |
| **T4 — (volitelné) Import `plan-editor-v2` → DTO** | implementace | Jednosměrný dávkový konvertor, ztrátové položky jako varování | T2; jen po Q1 = „rozvíjet“ | S |

Návrhy ZPM-01..04 z WI-060 §5 (`wi060-elektro-r3-planmaker.md:190-196`) patří do zonio lane. Pro What If jsou nezávazné a jejich osud určí Q1. **ZPM-04 („agentní operace v C# serveru, plan_maker jen proxy“, WI-060 §6.3) tímto ticketem padá jako předpoklad.** Agentní rozhraní (6a–6c) patří k elektro grafu ve What If (T1/T3), ne k plan_makeru.

---

## 5. Rozpory a otázky pro uživatele

**Rozpory mezi zdroji (hlášeno, ne vyřešeno):**
- R1: WI-060 §1 a §3 vycházejí z toho, že „`plan_maker` zůstává 2D editor a vizuál v Zonio… what_if a plan_maker sdílejí formát“ (`wi060-elektro-r3-planmaker.md:10`, podle `USER_DECISIONS.md` R3 2026-11-28). Novější bod 11 (`USER_DECISIONS.md:420`) to otevírá znovu („prostudovat… jestli se nehodí- vyřadit“). Podle pravidla „novější pokyn vyhrává“ (hlavička `decisions.md`) platí bod 11, a sdílený formát proto není závazek. Doporučení výše na sdíleném formátu nestaví.
- R2: Kde poběží elektro výpočet. D2 z 2026-11-28 říká „služba v C# vedle `WhatIf.Workshop.Server`“ (`USER_DECISIONS.md:303`). Odpověď 8 z 2026-12-05 říká „Zonio sim jsou součástí backend RUST serveru, do hry nemíchat!“ a podle zápisu orchestrátora nahrazuje D1/E3, ne D2 (`USER_DECISIONS.md:420,421`). T1 proto míří „do elektro vrstvy podle WI-041 E2“ a jazyk neurčuje. Pokud WI-095 hranici přesune, cíl T1 se posune s ní.
- R3 (drobné): WI-060 cituje chybnou cestu na `server.js:9` a `USER_DECISIONS.md` na `server.js:8`. Ověřeno: `server.js:9` (souhlasí s WI-060 §6.1).

**Otázky pro uživatele (s výchozí odpovědí):**
- **Q1 — Plan_maker jako tvůj nástroj pro podnikání (mimo What If):** (a) nechat ho, jak je, a neopravovat; (b) opravit, aby šel spustit (ZPM-01 + `express`/bundle z §1.4), a dál ho samostatně rozvíjet v zonio lane; (c) archivovat. **Výchozí: (a)**, protože What If z něj podle doporučení B nepotřebuje nic běžícího a oprava je práce zonio lane. Odpověď (b) zapne volitelný T4.
- **Q2 — Rozsah konstrukce v1:** má T3 hned zahrnout i potrubí a datové sítě, nebo v1 = budova + elektro a ostatní domény až potom? **Výchozí: budova + elektro v1**, ostatní domény jen jako rozšiřitelné místo v modelu, protože jedinou podrobně rozpracovanou doménou je dnes elektro (WI-041).
