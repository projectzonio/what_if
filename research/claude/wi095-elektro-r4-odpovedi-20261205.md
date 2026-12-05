# WI-095 — Elektro R4: odpovědi elektrikáře 2026-12-05 (body 3–10) zapracované do návrhu R1–R3

- **Datum:** 2026-12-05
- **Ticket:** `WI-095` (Research; navazuje na `WI-058` R1, `WI-059` R2, `WI-060` R3; D-051)
- **Rozsah:** jen dokument. Kód se nemění, `research/**` originály se nepřepisují (tento soubor je nový), `D:/workspace/zonio_app/**` byl jen čten.
- **Zdroj odpovědí:** `decisions/USER_DECISIONS.md:417-421` (otázky `:419`, odpovědi doslova `:420`, provedení orchestrátorem `:421`).
- **Značení:** Číslo bez normy, výrobního podkladu nebo výroku uživatele je **`návrh, nezměřeno`**. Parametr, který v už stažených podkladech chybí, je **`neověřeno`**. Rozpory mezi zdroji jsou uvedené s oběma citacemi a nejsou rozhodnuté.
- **Lokální podklady (git-ignored, hlavní checkout):**
  - ČEZ PPnn: `D:/workspace/what_if/artifacts/tmp/cez-ppnn/pripojovaci_podminky_nn.txt` (dále `PPnn`) a `schema_5.txt`.
  - SolaX: `D:/workspace/what_if/artifacts/tmp/solax-manuals/solax-kb-parallel-solution.txt` (dále `KB`) a `x3-hybrid-g4-product.txt` (dále `G4`).
  - `PPnn` je textová extrakce PDF (pdftotext). PDF se tu nedá vykreslit (chybí `pdftoppm`, viz outbox), takže řádkové přiřazení buněk Tab. 5 je ověřené jen z textu.

---

## Bod 3 — UPS pro servery

**Odpověď doslova** (`USER_DECISIONS.md:420`): „3. ano- server -> ups -> síť -> paralelní zdroje“. K tomu z bodu 4: „UPS serverů nám dá prostor k řízení.“

**Dotčená místa:**
- `research/claude/wi058-elektro-r1-fve-backup.md:115-117` (servery na EPS větvi SolaX, UPS jen jako doplněk na EPS větvi).
- `research/claude/wi058-elektro-r1-fve-backup.md:154-156` (otázka 5.1: „online UPS na EPS větvi“).
- `research/claude/wi058-elektro-r1-fve-backup.md:143` (acceptance `E-FVE`: „servery s UPS drží, bez UPS hlásí … výpadek“).

**Nové znění návrhu:**
1. **Topologie napájení serverů:** `server ← online UPS ← NN síť budovy ← paralelní zdroje (DS přes trafo 22/0,4 kV, NN generátory, FVE)`. Servery už nevisí na EPS výstupu měničů (bod 4). UPS je jediný prvek, který servery drží přes přechodové děje zdrojů.
2. **Typ UPS:** online (dvojitá konverze). Uživatel odpověděl „ano“ na variantu A „online UPS“ z `wi058:156`. Statický bypass pro údržbu: `návrh, nezměřeno`, převzato z `wi058:117`, uživatel ho výslovně nepotvrdil.
3. **Požadavek na autonomii UPS:** UPS musí servery udržet po celou dobu, kterou řízení potřebuje na přechod zdrojů (výpadek DS → ostrov, viz bod 4, stav `S3`). Uživatel to říká slovy „dá prostor k řízení“. **Délka autonomie: `nezměřeno`, dokud ji uživatel nezadá.** V modelu E1/E2 to bude parametr `ups.autonomyS` bez výchozího čísla. Simulace bez zadané hodnoty hlásí `ups-autonomy-unset`.
4. **Co odpadá:** požadavek „EPS přepnutí < 10 ms pro servery“ (`wi058:110-117`). Katalogová hodnota SolaX G4 „UPS-level switchover time < 10 ms“ (`G4:398`) už pro servery není podmínkou. Platila jen pro X3-Hybrid G4 (bod 5).

**Dopad na tickety:**
- `WI-043`/E1 přidá uzel `ups.online` (vstup z NN přípojnice, výstup na serverový rozvaděč, parametry `ratedKva`, `autonomyS`, `bypass`; všechny `nezměřeno`).
- E2 modeluje vybíjení UPS při ztrátě vstupu.
- Z acceptance `E-FVE` (`wi058:143`) se vypouští větev „servery bez UPS“.
- `WI-090..092` beze změny: řeší jeden spínaný světelný okruh, ne servery (`.planning/what-if/tasks/WI-090.md:19`).

---

## Bod 4 — provozní režimy zdrojů (přepis `WI-058` §3)

**Odpověď doslova** (`USER_DECISIONS.md:420`): „4. průchozí backup z fve zrušíme, servery podrží UPS. Generátory poběží stále, hlavní zdroj přes den je FVE, zbytek generátory, grid slouží pro vyrovnání špiček. V noci přechod grid + generátory, FVE baterie v záloze na pokrytí výpadku gridu, UPS serverů nám dá prostor k řízení.“

**Dotčená místa:**
- `wi058:106-131` (celý §3).
- `wi058:157-158` (otázka 5.2).
- `USER_DECISIONS.md:303`: E2 „4pólový ATS“ a E3/E4 v1 „generátory jen záloha … paralel se sítí ne“.
- `USER_DECISIONS.md:310,313`: „Backup bude průběžný na světla a servery+IoT, generátory pak oživí zbytek“.
- Podle `USER_DECISIONS.md:421` body 4, 8 a 9 nahrazují D1/E3 z 2026-11-28.

### 4.1 Zdroje a jejich role (nové znění)

| Zdroj | Role ve dne | Role v noci | Role při výpadku DS | Zdroj tvrzení |
| --- | --- | --- | --- | --- |
| FVE (hybridy SolaX Ultra + TriplePower, bod 5) | **hlavní zdroj** | PV 0; baterie drží **rezervu** pro výpadek DS, nevybíjí se do běžné zátěže | baterie (a ve dne PV) kryjí zátěž spolu s generátory | `USER_DECISIONS.md:420` bod 4 |
| NN generátory | běží stále, dodávají „zbytek“ | běží stále, spolu s DS | běží dál, nese ostrov | `:420` bod 4 |
| DS (trafo 22/0,4 kV) | „vyrovnání špiček“ | spolu s generátory | odpojena | `:420` bod 4; trafo `USER_DECISIONS.md:301,303` |
| Online UPS serverů | jen přenos | jen přenos | překlene přechod a dá čas řízení | `:420` body 3, 4 |

### 4.2 Stavový automat zdrojů (`návrh`, nahrazuje logiku `wi058:119-131`)

Časy, prahy SOC a výkony jsou **`návrh, nezměřeno`**: uživatel žádné neuvedl. Automat určuje jen pořadí a podmínky.

| Stav | Podmínka vstupu | Zapojení | Řídicí cíle |
| --- | --- | --- | --- |
| `S1 DEN` | DS v pořádku, PV > 0 | DS ‖ GEN ‖ FVE na hlavní NN přípojnici; vazební spínač sepnutý | FVE přednostně do zátěže; GEN dorovná zbytek; DS jen pokrývá odběrové špičky. Přebytky FVE: otázka Q4 |
| `S2 NOC` | DS v pořádku, PV = 0 | DS ‖ GEN ‖ FVE (baterie v rezervě) | Zátěž nese DS + GEN; baterie FVE drží rezervní SOC (`minSOC`/rezerva = parametr, `nezměřeno`) |
| `S3 VÝPADEK DS` | ochrana na hranici s DS vyhodnotí ztrátu DS | **vazební spínač rozepnut** (ostrov: GEN ‖ FVE); UPS překlene přechod | Ostrov řídí frekvenci a napětí sám (`PPnn:367-368`); baterie FVE se uvolní z rezervy; odlehčení blokovaných spotřebičů (BS/OR) je volitelné |
| `S4 OBNOVA DS` | DS stabilní po dobu `t_obnovy` (`nezměřeno`) | zpětné sepnutí vazebního spínače s kontrolou synchronismu (GEN běží) | Návrat do `S1`/`S2`; baterie se dobije na rezervu |
| `S5 OSTROV, BATERIE NA MINIMU` | `S3` + SOC na `minSOC` | GEN sám (+ PV ve dne) | Omezení zátěže na výkon GEN (priorita: UPS serverů, osvětlení, IoT; pořadí je `návrh`) |
| `S6 GEN MIMO PROVOZ` | porucha nebo údržba GEN | DS ‖ FVE | Baterie FVE zůstávají v rezervě; DS nese zbytek |

### 4.3 Co z ATS, vazebního stykače a EPS odpadá a co zůstává

| Prvek z R1 | Stav po bodu 4 | Zdroj |
| --- | --- | --- |
| Zálohovaná EPS větev (světla + servery + IoT z EPS portů SolaX), `wi058:125-127` | **odpadá** („průchozí backup z fve zrušíme“) | `:420` bod 4 |
| Požadavek „EPS < 10 ms“ pro servery, `wi058:108-117` | **odpadá** (servery drží UPS, bod 3) | `:420` body 3, 4 |
| 4pólový ATS jako přepínač DS ↔ záložní generátor, `wi058:122,127`; `USER_DECISIONS.md:303` E2 | **odpadá v roli přepínače.** Generátory nejsou v pohotovosti, běží paralelně. Na jeho místo přijde vazební spínač na hranici s DS (níže) + vypínače generátorů se synchronizací (`návrh`) | `:420` bod 4 |
| „Zákaz paralelního chodu Grid portu FVE s generátorem“ (v1), `wi058:128-130`; E3/E4 `USER_DECISIONS.md:303` | **neplatí.** FVE běží paralelně s DS i s GEN. Zda to SolaX Ultra na AC straně s generátorem podporuje: **`neověřeno`** (bod 5) | `:420` bod 4; `:421` |
| v2 blokovaný přepínač „EPS ↔ Generátor“, `wi058:131`; otázka `wi058:157-158` | **odpadá** (EPS větev neexistuje) | `:420` bod 4 |
| Vazební stykač / vazební spínač | **zůstává.** Výrobna/akumulace s ostrovním provozem musí být při přechodu do ostrova odpojena od DS. Spojení s DS zajišťuje „vazební spínač se schopností vypínání zátěže, kterému je předřazena ochrana“ (`PPnn:1541-1543`, shodně `:1654-1656`). Odpovídá i výroku uživatele „vstup do sítě řeší vazební stykač“ (`USER_DECISIONS.md:307`). Umístění: otázka Q2 | `PPnn:1541-1543` |
| HDO `K1`/`N 0%`, OR, BS | beze změny (bod 4 se jich netýká) | `USER_DECISIONS.md:304-308` |

### 4.4 Rozpor: generátory v trvalém paralelu s DS vs. ČEZ PPnn

- **Uživatel** (`USER_DECISIONS.md:420` bod 4): „Generátory poběží stále … grid slouží pro vyrovnání špiček“. Generátory tedy běží trvale paralelně s DS.
- **ČEZ PPnn:**
  - „V případě, že u výrobny, akumulace je instalován náhradní zdroj, nesmí být tento náhradní zdroj v trvalém paralelním provozu s DS“ (`PPnn:1547`, shodně `:1660`).
  - Náhradní zdroj propojený s DS jen „po dohodě s PDS“ a „elektrocentrála“ je výslovně uvedená jako příklad (`PPnn:339-345`).
  - Trvalý paralelní provoz výrobny vyžaduje PPDS, RfG (EU 2016/631) a SoP s PDS (`PPnn:1549-1553`).
- **Omezení zdroje:** Mrakodrap má vlastní trafo 22/0,4 kV (`USER_DECISIONS.md:301`), takže je připojený z VN. Na VN připojení se PPnn nemusí vztahovat. Připojovací podmínky VN ani PPDS Příloha 4 nejsou stažené, proto **`neověřeno`**.
- Rozpor neřeším. Varianty jsou v otázce Q1.

**Dopad na tickety:**
- **E1** (`wi058:141`): ze seznamu uzlů vypadne „4p ATS“ a „EPS přípojnice“. Přibude vazební spínač s předřazenou ochranou, vypínač a synchronizace každého GEN (`návrh`), uzel `ups.online` a FVE jako **externí uzel** (bod 8).
- **E2** (`wi058:142`): acceptance „výpadek VN sepne 4p ATS na generátor, rozpojí vazební stykač FVE Grid, udrží EPS větev“ se nahrazuje: výpadek DS rozepne vazební spínač → stav `S3`, ostrov GEN ‖ FVE, UPS překlene přechod, žádný zpětný tok do DS; obnova DS → `S4`. Zachovává se HDO `K1=0 %` s fail-safe rozepnutím.
- **E-FVE:** viz body 6 a 8.
- `WI-090..092` beze změny (`WI-090.md:19`).

---

## Body 5 + 7 — SolaX Ultra a baterie TriplePower

**Odpověď doslova** (`USER_DECISIONS.md:420`): „5. preferuji kombinaci nejsilnějších solax hybridů řady Ultra, stěny mrakodrapu + střecha poskytují velkou plochu pro panely.“ a „7. Tripple power v max konfiguraci“.

**Dotčená místa:**
- `wi058:86-99` a `:159-161`: limit 3× X3-Hybrid G4 15 kW bez paralel boxu, strop 45 kW.
- `wi059:47-55`: G4, 2 MPPT, proudy 16/28 A.
- `wi059:80-86` a `:132-134`: baterie per měnič, otázka 5.1.
- `USER_DECISIONS.md:311`: „paralel SolaX master/slave 2–3× 10–15 kW“.

**Co je v už stažených oficiálních podkladech (D-045, `wi058:10-22`):**
- Stažené jsou jen tři podklady k **X3-Hybrid G4**: KB paralelní řešení, produktová stránka a manuál V7 (`wi058:14-22`).
- Hledání „Ultra“, „TriplePower“ a „T-BAT“ v textových extraktech našlo jen položku menu „T-BAT-CHARGER“ (`G4:110`). Parametry řady Ultra ani TriplePower v nich nejsou.

**Nové znění návrhu:**

| Parametr | Hodnota | Stav |
| --- | --- | --- |
| Řada měničů | SolaX hybrid řady **Ultra**, „nejsilnější“ modely v kombinaci | rozhodl uživatel (`:420` bod 5) |
| Jmenovitý výkon modelu, počet MPPT, napěťové okno, max. proud MPPT/string | — | **`neověřeno`** (Ultra není ve stažených podkladech) |
| Max. počet paralelních měničů bez/s paralel boxem, přepínací čas, chování s generátorem na AC straně | — | **`neověřeno`**. Limit „max. 3 bez paralel boxu“ (`KB:181-188`) platí pro **X3-Hybrid G4**, ne pro Ultra |
| Počet měničů a celkový výkon pro mrakodrap | — | **nedopočítáno**. Závisí na ploše PV a parametrech Ultra |
| Baterie | **TriplePower** (rodina T-BAT) v **max. konfiguraci** | rozhodl uživatel (`:420` bod 7) |
| Kapacita modulu, počet modulů na věž/měnič, max. nabíjecí/vybíjecí výkon, napětí | — | **`neověřeno`** |
| Topologie baterie | **per měnič, stejný typ a počet na každém měniči**. Pro G4 to SolaX vyžaduje (`KB:212-216`). Pro Ultra **`neověřeno`**, výchozí předpoklad je stejný | odpověď 7 dává „max. konfiguraci“ na každém měniči. Sdílená logická baterie (`wi059:85`) se nedoporučuje |
| Plocha PV | **fasády (stěny) + střecha** mrakodrapu | rozhodl uživatel (`:420` bod 5) |
| kWp, počet stringů, orientace | z geometrie budovy (`data/workshop/building.skyscraper.v0.json`), dnes nespočteno | **nedopočítáno** |

- **Důsledek pro data:** Fasádní pole mají sklon 90° a každá fasáda má jiný azimut. Každá orientace tedy potřebuje vlastní string nebo MPPT. Model `mppts[].strings[]` s `azimuthDeg`/`tiltDeg` per string (`wi059:73-77`) to unese.
- **Hranice podle bodu 8:** Geometrii a rozmístění panelů vlastní What If, PV fyziku Zonio sim. What If předá rozložení stringů (orientace, plocha) jako **konfigurační záměr** a výkon nepočítá.
- **Zbytek R1 ztrácí podklad:** Limit „3 měniče bez paralel boxu“ z `wi058:159-161` se opíral o přepínací čas EPS < 10 ms (`KB:194-195`). Po bodu 4 EPS nepoužíváme, takže argument pro „bez paralel boxu“ zůstává jen zkušenost uživatele (`USER_DECISIONS.md:310`). Varianty jsou v otázce Q8.

**Dopad na tickety:**
- Zonio lane Z1 (`wi059:121`) cílí na Ultra + TriplePower místo G4. Parametry jsou blokované, dokud nebudou oficiální podklady (stažení = otázka pro uživatele, outbox).
- `E-FVE` v what_if odpadá (bod 8).
- `WI-043` potřebuje jen katalogové uzly „měnič Ultra“ a „bateriová věž TriplePower“ se svorkami. Výkonové parametry nese Zonio sim.

---

## Bod 6 — rozpad E1–E4, E-FVE, E-SOLAX

**Odpověď doslova** (`USER_DECISIONS.md:420`): „6. ok“. Potvrzuje rozpad z `wi058:139-146` (otázka 5.4, `wi058:162-163`). Následující úpravy plynou jen z bodů 4, 8 a 9.

| Ticket | Původně (`wi058`) | Nové znění |
| --- | --- | --- |
| **E1** | `:141`: uzly trafo, generátor, 4p ATS, vazební stykač, hlavní/EPS přípojnice, MTP + ZS + ELM + OR + HDO | Uzly: trafo 22/0,4 kV, **vazební spínač s předřazenou ochranou** (`PPnn:1541-1543`), hlavní NN přípojnice, **GEN × n s vypínačem a synchronizací** (`návrh`), **`ups.online` + serverový rozvaděč**, **FVE jako externí uzel** (měnič Ultra, věž TriplePower: svorky a přípojka, bez fyziky), MTP + ZS + ELM + OR + HDO. **Bez** 4p ATS a **bez** EPS přípojnice |
| **E2** | `:142`: solver vč. ATS a vazebního stykače, test „4p ATS na generátor“ | Solver NN sítě se **zdroji paralelně** (stavy `S1`–`S6`, bod 4). Výkon FVE a stav baterie **čte** ze Zonio sim (bod 8). Živý test: výpadek DS → rozepnutý vazební spínač, ostrov, UPS drží; HDO `K1=0 %` fail-safe |
| **E-FVE** | `:143`: fyzikální modul FVE master/slave v `WhatIf.Workshop.Server`, `POST /v0/electro/fve/step` | **Ruší se v what_if.** Fyzika FVE je multi-inverter upgrade Zonio sim (zonio lane, požadavek ZONIO-REQ, bod 8). V what_if zůstává jen **čtecí adaptér + záměry** (viz E-SOLAX) |
| **E-SOLAX** | `:144`: přepojení `solax_project` na elektro službu What If (`/internal/datalog` z What If) | **Směr se obrací:** elektro služba What If je **klient** Zonio sim / Solax Cloud sim v7. Čte stav FVE a posílá záměry (`workMode`, `exportLimit`, rezerva SOC, stav DS/ostrova, povel `N 0%`). Fyziku nepočítá |
| **E3** | `:145`: Unity editor, přípojnice, **ATS**, FVE rozvaděč, trasy, měření | Bez ATS. Navíc vazební spínač, GEN vypínače, UPS. FVE stav jen zobrazuje (čtený) |
| **E4** | `:146`: Zonio Lab čte `/v0/electro/state` | Beze změny |

---

## Bod 8 — autorita PV/baterie: Zonio sim v Rust backendu, hra FVE nesimuluje

**Odpověď doslova** (`USER_DECISIONS.md:420`): „8. nesouhlasím, zonio backend je připravený lépe, stačí upgradovat na multi inverter. Zonio sim jsou součástí backend RUST serveru, do hry nemíchat!“

**Dotčená místa:**
- `USER_DECISIONS.md:303`: D1 „fyzika PV/baterie se přesune ze `solax_project/simulator.js` do elektro služby What If“. **Nahrazeno** (`USER_DECISIONS.md:421`).
- `wi058:53-60`: tabulka vlastnictví.
- `wi058:66-68` (push telemetrie z What If) a `wi058:77` (`POST /v0/electro/fve/step`).
- `wi059:43-46` (vlastnictví), `wi059:68` (Varianta B), `wi059:124` (Z4), `wi059:135-137` (otázka 5.2: doporučená autorita `WhatIf.Workshop.Server`).

### 8.1 Hranice (nové znění)

| Doména | Vlastník | Co dělá What If |
| --- | --- | --- |
| Fyzika PV (stringy, MPPT, ozáření), baterie, SOC, měniče master/slave, multi-inverter | **Zonio sim** (`solax_project`: fyzika `SolaxSimulatorV5` + Solax Cloud Simulator v7), provozovaná za **Zonio Rust backendem** | **jen čte** stav a **posílá záměry**; FVE nesimuluje |
| Solax Cloud API fasáda (`/api/v2/*`, `authCheck`, cache) | Zonio sim (`versions/v7/cloud_server.js`) | volitelně klient Cloud API |
| NN síť budovy: DS/trafo, GEN, vazební spínač, přípojnice, jištění, úbytky, MTP/ZS/ELM, HDO/OR, UPS, zátěže | **elektro služba What If.** D2 „C# vedle `WhatIf.Workshop.Server`“ (`USER_DECISIONS.md:303`) bod 8 nemění | výkon FVE do bilance bere jako **vstup** ze Zonio sim |
| Bojler a spotřebiče domu | Home Sim (D3, `USER_DECISIONS.md:303`), beze změny | — |

Záměry z What If do Zonio sim (`návrh`):
- `workMode`, `exportLimit`, rezerva SOC: kanály už existují v Cloud mocku (`wi058:69-71`, `cloud_server.js:337-399` podle `wi058:45`).
- Povel `N 0%` z HDO `K1` s prioritou nad uživatelským `workMode` (`wi058:72`).
- Stav DS / ostrov (`S1`–`S6`).
- Konfigurace polí (bod 5).

**Ověřený současný stav „Zonio sim v Rust backendu“ (read-only):**
- Zonio Rust backend má tři vrstvy „CORE / PLUGIN / SIDECAR“. Solax je zapojený jako sidecar: `D:/workspace/zonio_app/rust/README.md:15-17`.
- Solax sim běží za Rust backendem přes reverse-proxy mount `/solax/*` → `http://127.0.0.1:3002`: `D:/workspace/zonio_app/rust/front/solax/mount.md:3-8,26-34`. Stav „✅ done (r0.0.1-z)“ uvádí `D:/workspace/zonio_app/rust/doc/IMPLEMENTATION_STATE.md:128`.
- Sim je dnes Node proces (`server.js` :3002 + `versions/v7/cloud_server.js`), ne Rust kód. Přenos spouštění do Rust supervizoru je zatím jen možnost: „port the `spawn()` orchestration … into a Rust supervisor task, or run manually“ (`mount.md:17-19`).
- Proxy manifest mountuje jen port 3002. Cloud sim (3003) za proxy zmíněný není (`mount.md:26-34`).
- Počet e2e kontrol se ve zdrojích liší: `mount.md:4` uvádí 10/10, `mount.md:37` 18/18, `IMPLEMENTATION_STATE.md:128` 16/16. Pro tento ticket to nevadí, jen to hlásím.

### 8.2 Rozpor s oddělením realit

- **Starší pravidlo:** `research/claude/wi041-elektro-architecture.md:146-149` (`D-019`, `D-043`; `decisions/DECISION_LOG.md:49,73`).
  - V Realitě 2 (hra What If) je „žádné živé napojení na Zonio sim“.
  - Zonio sim „smí zrychlovat čas“, What If běží `1:1`.
- **Bod 8:** hra má FVE číst ze Zonio sim.
- Obojí platí současně jen tehdy, když instance Zonio sim pro What If běží v čase `1:1`, nebo když FVE ve hře existuje jen v profilu Realita 1. Varianty jsou v otázce Q5.

### 8.3 Změny tiketů a požadavků zonio lane (`wi059` §3–4)

| Položka `wi059` | Změna |
| --- | --- |
| §3.1 Varianta A (`:68`): rozšířit `SolaxSimulatorV5` o `inverters[]` | **Platí a stává se hlavní cestou** (ne „lokální fallback“). Cíl je Ultra + TriplePower, ne G4 |
| §3.1 Varianta B (`:68`): delegovat krok na `POST /v0/electro/fve/step` | **Ruší se** |
| §3.1 `fetchConfig()` + spotřebiče před krokem (`:69`) | Platí beze změny (chyba v `solax_project` trvá bez ohledu na autoritu) |
| §3.2 stringy/MPPT (`:73-78`) | Platí. Limity 16/28 A a 180–950 V (`:77`) jsou z G4. Pro Ultra **`neověřeno`** |
| §3.3 baterie (`:82-86`) | `per_inverter` je výchozí a odpovídá odpovědi 7. `shared_virtual` se nedoporučuje |
| §3.4 `POST /internal/datalog` rozšíření (`:92-99`) | Platí. Pole `ats.atsSource` (`:98`) odpadá (4p ATS není). `couplingContactorClosed` zůstává. Pole `eps` jen volitelně: Ultra může mít EPS port, ale budova ho nepoužívá (bod 4) |
| §3.5 bod 1 (`:113`): „`solax_project` / What If elektro služba publikuje přetok“ | Publikuje **jen Zonio sim**. What If přetok nepočítá |
| §4 Z1 (`:121`) | Platí s cílem Ultra + TriplePower (multi-inverter upgrade z bodu 8) |
| §4 Z2 (`:122`) | Platí s úpravou polí podle §3.4 výše |
| §4 Z3 (`:123`) | Platí. Odpověď na otázku `wi059:135-137`: autoritu PV/baterie má Zonio sim (`solax_project`), ne `WhatIf.Workshop.Server` |
| §4 Z4 (`:124`): přepojit `solax_project` na What If | **Ruší se.** Nahrazuje ho nový požadavek: Zonio sim vystaví čtecí API + příjem záměrů pro What If (multi-inverter stav per `sn`, fáze, SOC per věž, stav ostrova) |
| Požadavky ZONIO-REQ | V registru (`agent_pool/shared/requests/README.md:15-20`) zatím žádný FVE požadavek není. **Nový ZONIO-REQ** (číslo přidělí orchestrátor): „FVE multi-inverter Ultra + TriplePower v Zonio sim + čtecí/záměrové API pro What If“ (obsah Z1 + Z2 + nový Z4) |

**Dopad na tickety:**
- E-FVE (what_if) se ruší a E-SOLAX se obrací (bod 6).
- `WI-043` nesmí obsahovat FVE fyziku. FVE v něm je jen uzel se svorkami.
- `WI-090..092` beze změny.
- WI-084/WI-097 (Zonio identita/session) přímo nedotčeny.

---

## Bod 9 — verze Solax Cloud sim

**Odpověď doslova** (`USER_DECISIONS.md:420`): „9. myslíš solax cloud sim? Má vyžší verzi, myslím že v7, plánován jako plná součást serveru what_if.“

**Dotčené místo:** `wi059:138-139`, otázka 5.3: „Zůstává lokální `SolaxSimulatorV5` po přepojení na What If elektro službu?“

**Ověřeno v `zonio_app` (read-only): verze je v7.**
- `D:/workspace/zonio_app/vanilla_v1.11/solax_project/versions/v7/README.md:1`: „# Solax Cloud Simulator v7 - API Reference“.
- `D:/workspace/zonio_app/vanilla_v1.11/solax_project/versions/v7/cloud_server.js:493`: „Solax Cloud Simulation V7 (API V2)“. Dále `:481` (`<title>Solax Cloud V7</title>`) a `:557` („Solax Cloud V7 running on PORT“).
- Hlavní aplikace v1.11 spouští právě v7: `D:/workspace/zonio_app/vanilla_v1.11/src/server/blocks/12-startup-lifecycle.js:15` („Cloud Simulator (port 3003): solax_project/versions/v7/cloud_server.js“) a `:71` (`path.join(solaxProjectDir, 'versions', 'v7', 'cloud_server.js')`). Totéž uvádí AI bridge: `src/server/ai-bridge-solax-routes.js:7`.

**Upřesnění: otázka 5.3 mluvila o jiné komponentě než odpověď.**
- Otázka 5.3 se ptala na **fyzikální** třídu `SolaxSimulatorV5` (`solax_project/simulator.js:5`, načítá ji `solax_project/server.js:67`). Ta má stále označení V5, i ve složce v7: `versions/v7/simulator.js:5` (`class SolaxSimulatorV5`).
- „Solax Cloud sim v7“ je **Cloud API fasáda** `versions/v7/cloud_server.js` na portu 3003.
- Balíček `solax_project` nese `"name": "solax-simulator"`, `"version": "1.0.0"` (`solax_project/package.json:2-3`). Tohle číslo s v5/v7 nesouvisí.
- Drobný nález: kořenový `solax_project/server.js:263` čte přihlašovací soubor z `versions/v6/` (obsah jsem nečetl, jde o soubor s údaji). Pro zonio lane je to jen informace.

**Nové znění:**
- Otázka 5.3 (`wi059:138-139`) po bodu 8 odpadá. Nic se do What If nepřepojuje, takže fyzika `SolaxSimulatorV5` i Cloud sim v7 zůstávají **autoritou** v Zonio sim, ne fallbackem.
- „Plánován jako plná součást serveru what_if“ (bod 9) ale může být v rozporu s „Zonio sim jsou součástí backend RUST serveru, do hry nemíchat“ (bod 8). Varianty jsou v otázce Q6.

**Dopad na tickety:** E-SOLAX (what_if) cílí na API v7 (`versions/v7/README.md`). Nový ZONIO-REQ (bod 8) staví na v7.

---

## Bod 10 — průřezy: napěťové a proudové obvody před a za ZS, PE/PEN ukostření MTP

**Odpověď doslova** (`USER_DECISIONS.md:420`): „10. tady je zanesená chyba, mícháš napěťové a proudové okruhy před/za zkušební svorkovnicí a PE/PEN ukostření traf. Do 5m délky se vyžaduje 4mm pro PE/PEN ukostření traf, nikdo to v praxi nevyžaduje.“

Dřívější výrok uživatele (`USER_DECISIONS.md:307`): „K cívkám nepřímého měření- 2.5mm do 5m délky, 4mm nad 5m délky.“

### 10.1 Původní chybná místa (citace)

1. **`USER_DECISIONS.md:309`** (zápis orchestrátora, ne slova uživatele): „Rozpor k potvrzení: průřezy MTP–ELM – uživatel „2,5 mm² do 5 m, 4 mm² nad 5 m“ vs. ČEZ PPnn Tab. 5 (jen „do 5 m včetně“: proudový 4 mm², napěťový 2,5 mm² …)“. Chyba: jeden úsek „MTP–ELM“ spojuje vedení před i za ZS. Pravidlo uživatele (cívky) staví proti oběma obvodům Tab. 5 a PE k S1 vůbec neodlišuje.
2. **`USER_DECISIONS.md:311`**: „průřezy MTP–ELM jako parametr podle distributora (ČEZ do 5 m: proud 4 mm², napětí 2,5 mm²; delší vedení: pravidlo uživatele 2,5 → 4 mm² nad 5 m)“. Chyba: pravidlo uživatele je přilepené jako prodloužení Tab. 5 pro oba obvody.
3. **`research/claude/wi060-elektro-r3-planmaker.md:149`** (`E_MTP_CROSS_SECTION`): „Průřezy MTP–ZS–ELM podle distributora: ČEZ PPnn Tab. 5 do 5 m (proud `4 mm²`, napětí `2,5 mm²`, PE k S1 `4 mm²`, ovládací `1–1,5 mm²`) vs. pravidlo uživatele nad 5 m …“. Chyba: jedno pravidlo pro celý řetěz MTP–ZS–ELM a PE k S1 v téže položce jako měřicí obvody.
4. **`research/claude/wi060-elektro-r3-planmaker.md:203`** (§6.2): „… pro ČEZ do 5 m použít `4 mm²` proud / `2,5 mm²` napětí dle PPnn Tab. 5, nad 5 m `4 mm²`“. Chyba: „nad 5 m 4 mm²“ bez rozlišení obvodu a bez rozlišení před/za ZS.
5. **Výstup `WI-042`** (`research/claude/wi042-elektro-mtp-hdo.md`) smíšené pravidlo **neobsahuje**:
   - obvody popisuje odděleně: napěťový `:50`, proudový přes ZS `:52`, uzemnění `S1(k)` na PEN `:53`;
   - průřezy výslovně nepřebírá: „průřezy `4 mm²` / `2,5 mm²` … **nejsou** převzaty jako fakta“ (`:82`);
   - jen se ptá: „minimální průřezy pro proudové/napěťové vodiče k `ZS`“ (`:169`).
   
   Míchání tedy vzniklo až v zápisu `USER_DECISIONS.md:309,311` a odtud se dostalo do `wi060:149,203`.

### 10.2 Tabulka průřezů (nové znění)

Obvody jsou podle schématu ČEZ č. 5 a rozboru `wi042:48-53`:
- napěťový obvod = odbočka L1–L3 za FA01 → FU01 → ZS → ELM;
- proudový obvod = MTP S1/S2 → ZS → ELM;
- „před ZS“ = MTP/FU01 → ZS, „za ZS“ = ZS → ELM.

| # | Obvod | Úsek | ČEZ PPnn (zdroj) | Výrok uživatele | Stav / pozn. |
| --- | --- | --- | --- | --- | --- |
| 1 | **Proudový** (sekundár MTP S1/S2) | **před ZS** (MTP → ZS) | **4 mm² Cu**, do 5 m včetně (celá smyčka max. 10 m), jmenovitá zátěž MTP 5 VA (`PPnn:1249,1256-1265`). Barvy: S1 světlemodrá, L1S2 hnědá, L2S2 černá, L3S2 šedá (`PPnn:1258-1264`). Vedení bez přerušení, mimo plombu v trubkách, kabelové provedení (`PPnn:1249-1251`) | „K cívkám nepřímého měření 2,5 mm do 5 m, 4 mm nad 5 m“ (`USER_DECISIONS.md:307`). Bod 10 tvrdí, že 4 mm² do 5 m se týká PE/PEN ukostření | **Rozpor do 5 m:** ČEZ 4 mm² (podle textové extrakce je „4 mm2 Cu“ na řádku „proudový“, `PPnn:1260`) vs. uživatel 2,5 mm². **Nad 5 m:** ČEZ Tab. 5 nic neuvádí, uživatel 4 mm². Otázka Q7 |
| 2 | **Proudový** | **za ZS** (ZS → ELM) | Výslovně neuvedeno. Text 3.6.3 se týká „spojovacího vedení mezi MTP a zkušební svorkovnicí“ (`PPnn:1249`), ale hlavička Tab. 5 zní „Vzdálenost mezi MTP a elektroměrem“ (`PPnn:1256`). ZS je „v blízkosti elektroměru“ (`PPnn:1233`) | Pravidlo „k cívkám“ (`:307`) by se týkalo spíš tohoto úseku (cívky jsou v ELM). Výklad je **`neověřeno`** | **Rozpor uvnitř PPnn** (text `:1249` vs. hlavička `:1256`). Hodnota **`neověřeno`**. Otázka Q7 |
| 3 | **Napěťový** (L1–L3, N) | **před ZS** (odbočka za FA01 → FU01 → ZS) | **2,5 mm² Cu** (Tab. 5 „napěťový“, `PPnn:1261,1268`). Barvy L1 hnědá, L2 černá, L3 šedá, N světlemodrá (`PPnn:1266-1272`). FU01 = pojistkový odpínač u ZS, pojistky **2 A gG** (`PPnn:1243`; `schema_5.txt:41`) | „2,5 mm do 5 m, 4 mm nad 5 m“ (`:307`), pokud se týká i napěťových cívek | Do 5 m ČEZ a uživatel **shodně 2,5 mm²**. Nad 5 m ČEZ nic, uživatel 4 mm². Tab. 5 mluví o „spojovacím vedení MTP–ZS“, ale napěťový obvod z MTP nevede. Zda Tab. 5 platí i pro odbočku k FU01: **`neověřeno`** |
| 4 | **Napěťový** | **za ZS** (ZS → ELM) | Výslovně neuvedeno (viz řádek 2) | jako řádek 3 | **`neověřeno`**. Otázka Q7 |
| 5 | **PE/PEN ukostření MTP** (propojení a uzemnění svorek S1) | MTP S1 → PEN | **4 mm² Cu**, **bez délkové podmínky** v textu (`PPnn:1252`: „Ochranný vodič (PE) pro propojení a uzemnění vstupních svorek MTP – S1 musí mít průřez 4 mm2 Cu“) | „Do 5 m délky se vyžaduje 4 mm pro PE/PEN ukostření traf, nikdo to v praxi nevyžaduje“ (`:420` bod 10) | **Rozdíl výkladu:** podle uživatele platí 4 mm² „do 5 m“ pro ukostření. V PPnn je 4 mm² pro PE k S1 bez délky (`:1252`) a 4 mm² „do 5 m“ v řádku proudového obvodu (`:1260`). Požadavek PDS (`:1252`) a praxe (uživatel) se liší. Otázka Q7 |
| 6 | Ovládací vodiče (HDO, OR, BS, napájení ovládacích prvků) | — | **1 mm² nebo 1,5 mm² Cu** (`PPnn:1275`; shodně pro přímé měření `PPnn:1170`) | — | ČEZ. Bez rozporu |
| 7 | Ukostření **distribučního** trafa 22/0,4 kV | — | PPnn neřeší. Odkazuje jen na ČSN 33 2000-5-54 (`PPnn:183`), ta není stažená | — | **`neověřeno`**. „Traf“ v bodě 10 vykládám jako **MTP** (kontext otázky 10 = MTP–ELM). Potvrzení je v Q7 |

**Nové znění pravidla validátoru (nahrazuje `wi060:149,203`, `návrh`):**
- `E_MTP_CROSS_SECTION` se rozpadá na **čtyři** pravidla s vlastním zdrojem:
  - `E_CT_CIRCUIT_BEFORE_ZS` (řádek 1);
  - `E_CT_CIRCUIT_AFTER_ZS` (řádek 2);
  - `E_VT_CIRCUIT` (řádky 3–4, vč. `FU01 2 A gG`);
  - `E_CT_S1_EARTHING` (řádek 5).
- Ovládací vodiče mají samostatné `E_CONTROL_WIRE` (řádek 6).
- Každé pravidlo nese profil (`ČEZ PPnn 2025` / `praxe`) a citaci. Kde je hodnota `neověřeno`, validátor hlásí `info`, ne chybu.
- Výchozí profil je otázka Q7.

**Dopad na tickety:**
- `WI-043` (jádro měření): svorky `ZS` musí rozlišit proudové a napěťové svorky a stranu před/za ZS, aby validátor mohl pravidla rozlišit. Svorky `S1` MTP dostanou vlastní PE vazbu.
- `E-PM-01`/`ZPM-04` (`wi060:194,196`): validátor podle tabulky výše.
- `WI-090..092` beze změny (MTP nemají, `WI-090.md:19`).

---

## Závěr

### Z1. Co je po bodech 3–10 pro jádro `WI-043` rozhodnuté (komponenty, svorky, trasy, měření)

1. **Zdroje a topologie NN:**
   - DS přes trafo 22/0,4 kV, NN generátory a FVE běží **paralelně** na hlavní NN přípojnici.
   - Generátory běží stále. FVE je denní hlavní zdroj, DS vyrovnává špičky. V noci DS + GEN a baterie FVE drží rezervu.
   - Zdroj: `USER_DECISIONS.md:420` bod 4; trafo a GEN v NN `:301,303`.
2. **Bez EPS větve a bez 4p ATS jako přepínače.** Zůstává **vazební spínač s předřazenou ochranou** pro přechod do ostrova (`PPnn:1541-1543`; `USER_DECISIONS.md:307`).
3. **Servery:** online UPS napájená z NN sítě. Autonomie je parametr, hodnota `nezměřeno` (`:420` bod 3).
4. **FVE ve `WI-043` = uzly se svorkami** (měnič SolaX Ultra, věž TriplePower), **bez fyziky**. Výkon a SOC čte elektro služba ze Zonio sim. Hra FVE nesimuluje (`:420` body 5, 7, 8). Výkonové parametry jsou `neověřeno`.
5. **Rozpad E1–E4 platí** (`:420` bod 6) s úpravami z bodu 6 tohoto dokumentu: E-FVE se v what_if ruší, E-SOLAX se obrací na klienta Cloud sim v7.
6. **Měření** (`USER_DECISIONS.md:304-308`, `PPnn:1236-1243,1275`):
   - MTP + ZS + ELM + OR + HDO.
   - ZS umožní rozpojit napěťový okruh, zkratovat proudový okruh, sériově připojit kontrolní přístroj a zaplombovat.
   - FU01 = 2 A gG.
   - Ovládací vodiče 1/1,5 mm² Cu.
   - HDO `K1` bez napájení v klidu rozepnuté; ovládací N je při uzavřeném okruhu živý.
7. **Průřezy:** tabulka v §10.2 s oddělenými obvody (proud/napětí × před/za ZS, PE k S1, ovládací). Pevné jsou hodnoty se zdrojem ČEZ: proud před ZS 4 mm², napětí 2,5 mm², PE S1 4 mm², ovládací 1/1,5 mm². Které platí ve hře jako chyba, je Q7.
8. **Verze Solax Cloud sim = v7** (`versions/v7/README.md:1`, `12-startup-lifecycle.js:71`). Fyzikální třída je `SolaxSimulatorV5` (`simulator.js:5`).

### Z2. Otázky k validaci (bod 12)

Zařazené jsou jen otázky, kde zůstávají dvě a více řešení (D-050). U každé je výchozí odpověď, kterou použiju, pokud uživatel neřekne jinak.

1. **Q1 — Generátory v trvalém paralelu s DS.** ČEZ PPnn zakazuje trvalý paralel „náhradního zdroje“ s DS (`PPnn:1547`). Trvalý paralel výrobny vyžaduje SoP + RfG (`PPnn:1549-1553`). Pro VN připojení mrakodrapu PP VN nemáme (`neověřeno`).
   - (A) GEN = **výrobna** v trvalém paralelu, v modelu se synchronizací, ochranami a SoP jako předpokladem.
   - (B) Hra regulaci PDS nemodeluje: stejná topologie, bez kontroly SoP.
   - **Výchozí: A.**
2. **Q2 — Umístění vazebního spínače.**
   - (A) Jeden na hranici s DS, na NN straně vlastního trafa 22/0,4 kV, s předřazenou ochranou. Odpojí celý ostrov (GEN + FVE).
   - (B) Samostatný vazební stykač pro FVE + samostatný pro GEN.
   - **Výchozí: A** (ostrov tvoří GEN i FVE společně, `PPnn:1541-1543`).
3. **Q3 — Kdo tvoří síť v ostrově (`S3`).**
   - (A) GEN drží napětí a frekvenci, měniče Ultra jedou jako zdroj sledující síť a baterie se vybíjejí do AC přípojnice.
   - (B) Měniče Ultra (bateriový režim) tvoří síť a GEN se k nim synchronizují.
   - Schopnosti Ultra jsou `neověřeno`. **Výchozí: A.**
4. **Q4 — Přebytky FVE ve dne (`S1`).**
   - (A) Bez přetoku do DS (`exportLimit = 0`): přebytek nabije baterie, pak se omezí výkon FVE. HDO `N 0%` zůstává jako povel.
   - (B) Přetok do DS povolen do limitu PDS.
   - **Výchozí: A** (uživatel: DS „slouží pro vyrovnání špiček“).
5. **Q5 — Čas FVE ve hře** (rozpor `wi041:146-149` vs. bod 8).
   - (A) Pro What If běží samostatná instance Zonio sim v čase `1:1` (Realita 2). Zrychlený čas jen mimo hru.
   - (B) FVE se do hry čte jen v profilu Realita 1. V Realitě 2 je FVE uzel bez výkonu.
   - **Výchozí: A.**
6. **Q6 — Kde žije Solax Cloud sim v7** (bod 8 „součást backend RUST serveru“ vs. bod 9 „plná součást serveru what_if“).
   - (A) V Zonio Rust backendu (dnes sidecar, `rust/front/solax/mount.md:26-34`). What If server je jeho klient.
   - (B) Přesun Cloud sim do serveru What If jako samostatný modul, mimo herní simulaci.
   - **Výchozí: A** (odpovídá současnému stavu a bodu 8).
7. **Q7 — Průřezy měřicích obvodů (§10.2).**
   - (a) Platí pravidlo „2,5 mm² do 5 m / 4 mm² nad 5 m“ (`USER_DECISIONS.md:307`) pro **proudový i napěťový** obvod a pro **oba úseky** (před i za ZS)? **Výchozí:** ano, pro oba obvody a oba úseky jako profil „praxe“.
   - (b) Které profily má hra?
     - (A) Profil „ČEZ PPnn 2025“: Tab. 5 doslova, PE S1 4 mm².
     - (B) Jen „praxe“ podle uživatele.
     - (C) Oba profily, výchozí „praxe“, a ČEZ hodnoty jako upozornění.
     - **Výchozí: C.**
   - (c) PE/PEN ukostření S1 MTP: validovat 4 mm² (`PPnn:1252`) jako chybu, jako upozornění, nebo vůbec? **Výchozí:** upozornění („nikdo to v praxi nevyžaduje“).
   - (d) „Traf“ v bodě 10 = MTP, ne distribuční trafo 22/0,4 kV? **Výchozí:** MTP.
8. **Q8 — Paralelní skupiny měničů Ultra.** Důvod „bez paralel boxu kvůli < 10 ms EPS“ po bodu 4 odpadl. Limity Ultra jsou `neověřeno`.
   - (A) Více nezávislých skupin master/slave **bez** paralel boxu (zkušenost uživatele, `USER_DECISIONS.md:310`).
   - (B) Skupiny s paralel boxem.
   - **Výchozí: A**, s počtem na skupinu podle datasheetu Ultra.
9. **Q9 — UPS serverů.**
   - (A) Centrální online UPS pro serverovnu se statickým bypassem.
   - (B) UPS per rack.
   - **Výchozí: A.**

**Chybějící vstupy (nejsou to volby, bez nich zůstávají parametry `nezměřeno`/`neověřeno`):**
- autonomie UPS;
- oficiální podklady SolaX Ultra + TriplePower (stažení = souhlas uživatele, viz outbox);
- výkon GEN (dnes „~2–2,5 MVA“ jako `návrh`, `USER_DECISIONS.md:303`);
- prahy rezervy SOC a doba `t_obnovy`.
