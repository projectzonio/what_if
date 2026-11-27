# WI-042 — Přímé a nepřímé měření s MTP, HDO (K1 / N 0 %), oddělovací relé a výrobny do 100 kW

- **Stav:** Research pro Dílnu Elektro (podklad pro validační checklist uživatele a návazný implementační ticket `WI-043`).
- **Primární uživatelský podklad:** `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg` (předán uživatelem 2026-11-27, *„standardní postup, HDO tady bude pro N0%, signál si bere z L1“*).
- **Třídy důkazů (`.planning/what-if/docs/research-rules.md` §1):**
  - **V** = primární zdroj otevřený v této relaci (uživatelské schéma, repozitářový soubor `path:řádky`, nebo HTML stránka distributora s URL, datem přístupu `2026-11-27` a doslovnou citací ≤ 40 slov).
  - **M** = projektové měření.
  - **E** = externí dávka po intake.
  - **O** = odborný úsudek / obecná elektrotechnická praxe / návrh do simulace (`k potvrzení uživatelem` nebo `návrh, nezměřeno`).
- **Omezení stahování:** Dle `research-rules.md` §4 nebyly stahovány žádné PDF ani binární soubory. Normové detaily obsažené pouze v PDF přílohách distributorů jsou označeny jako `neověřeno (PDF vyžaduje souhlas ke stažení)` a uvedeny v sekci 5.

---

## 1. Rozbor uživatelského schématu (`research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg`)

### 1.1 Identifikace a zařazení schématu

| Položka | Zjištění ze schématu / primárního zdroje | Třída | Zdroj |
|---|---|---|---|
| Název na schématu | „[SCHÉ]MA ZAPOJENÍ NEPŘÍMÉHO MĚŘENÍ S MTP PRO VÝROBNU ELEKTŘINY S VÝKONEM DO 100 kW“ | **V** | `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg` (hlavička) |
| Platnost uvedená na schématu | „Připojovací podmínky nn s platností od 1. 2. 2025“ | **V** | `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg` (podtitul) |
| Status edice 1. 2. 2025 u ČEZ Distribuce | Edice od 1. 2. 2025 je v archivu: „Připojovací podmínky nn (platnost od 1. 2. 2025 do 31. 8. 2025)“ | **V** | `https://www.cezdistribuce.cz/cs/pro-zakazniky/potrebuji-vyresit/ceny-a-podminky/pripojovaci-podminky/archiv` (přístup 2026-11-27) |
| Aktuální edice ČEZ Distribuce a odpovídající schéma | „Základní dokument (platnost od 1. 9. 2025)“; v `VP_01 Schémata nn` uvedeno „5. Schéma zapojení nepřímého měření s MTP pro výrobnu elektřiny, akumulaci s výkonem do 100 kW“ | **V** | `https://www.cezdistribuce.cz/cs/pro-zakazniky/potrebuji-vyresit/ceny-a-podminky/pripojovaci-podminky/pripojovaci-podminky-nn` (přístup 2026-11-27) |

### 1.2 Viditelné prvky, svorky a značení vodičů na schématu

Všechny níže uvedené popisy vycházejí z přímé vizuální inspekce `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg` (**V**):

| Prvek / zóna | Viditelné označení a svorky na schématu | Funkce / poznámka ze schématu | Třída |
|---|---|---|---|
| Zóny schématu | Svislé čárkované čáry oddělují zleva doprava: `Přívod` \| `Měření` \| `Vývod` | Hranice měřicí části rozváděče | **V** |
| Přívodní a vývodní vodiče | `L1` (`h` = hnědá), `L2` (`č` = černá), `L3` (`š` = šedá), `PEN` (`zž` = zelenožlutá čárkovaná) | Třífázová soustava TNC (`PEN` prochází průběžně bez přerušení) | **V** |
| `FA01` | Označení `FA01` / `400A`, 3pólový spínací/jisticí prvek s mechanickou vazbou na `L1, L2, L3` | Hlavní jistič / odpínač před měřením na přívodu (do `400 A` na schématu) | **V** |
| `FU01` | Označení `FU01`, 3pólový blok pojistek napojený na `L1 (h)`, `L2 (č)`, `L3 (š)` **za** `FA01` | Jištění napěťových měřicích obvodů směrem k `ZS` (jmenovitá hodnota v A na obrázku není vypsána — `k potvrzení uživatelem`) | **V** (zapojení) / **O** (hodnota) |
| `MTP1`, `MTP2`, `MTP3` | 3× měřicí transformátor proudu na `L1`, `L2`, `L3`; primární svorky `P1 (K)` (vlevo) a `P2 (L)` (vpravo); sekundární svorky `S1 (k)` (vlevo) a `S2 (l)` (vpravo) | Převod proudu fází `L1, L2, L3` do měřicího obvodu; všechny tři svorky `S1 (k)` jsou propojeny `zž` vodičem na `PEN` | **V** |
| `ZS` | Zkušební svorkovnice se dvěma spojenými sekcemi (levá třífázová proudová/napěťová část + pravá část pro `PEN`/`N`) | Umožňuje bezpečné zkratování sekundárů `MTP` a odpojení `ELM` za provozu | **V** |
| `ELM` + `BS` | Čárkovaný blok `ELM` se 3 měřicími systémy (`L1, L2, L3` + nulový přívod `sm`) a kontaktem `BS` vpravo (2 svorky) | Fakturační elektroměr; přesná definice funkce kontaktu `BS` (např. blokovací/tarifní/pomocný kontakt) není na obrázku popsána (`k potvrzení uživatelem`) | **V** (prvky) / **O** (role `BS`) |
| `OR` | Čárkovaný blok `OR` (oddělovací relé) s cívkou (svorky 1–2) a 2 spínacími kontakty s mechanickou vazbou (svorky 3–4 a 5–6) | Odděluje spínání z měřicí/síťové části směrem k výstupům `TUV (AKU)` a `PV (TUV)` | **V** (struktura) / **O** (detail zapojení svorek) |
| `HDO` + `K1` | Čárkovaný blok `HDO` s napájecí/přijímací částí (2 svorky vlevo) a relé `K1` se svorkami `a`, `b` (+ řada neobsazených svorek vpravo) | Přijímač HDO napájený a snímající signál z `L1 (h)` proti `PEN (sm)`; kontakt `K1` ovládá výstup `N 0%` | **V** |
| Výstupní signály vpravo | `N 0%` (plná `sm`), `TUV (AKU)` (čárkovaná `sm`), `PV (TUV)` (plná `sm`) | Řídicí povely pro omezení výkonu výrobny na `0 %` a řízení přebytků/spotřeby (`TUV`/`AKU`) | **V** |

### 1.3 Silové a signálové cesty ze schématu

V tabulce je zachycena cesta každého obvodu podle grafického průběhu vodičů v `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg` (**V**):

| Cesta / obvod | Odkud | Kam | Vodič (značení na schématu) | Funkce / poznámka | Třída |
|---|---|---|---|---|---|
| Hlavní silový průchod `L1–L3` | `Přívod L1, L2, L3` | Přes `FA01 400A` → primár `MTP1–3` (`P1(K)` → `P2(L)`) → `Vývod L1, L2, L3` | `h`, `č`, `š` | Hlavní silové napájení objektu / výrobny | **V** |
| Průchod `PEN` | `Přívod PEN` | Přímo na `Vývod PEN` | `zž` (zelenožlutá čárkovaná) | Ochranný a nulový vodič bez spínání/jištění | **V** |
| Napěťové měření (`U`) | Uzly na `L1, L2, L3` **za** `FA01` (před `MTP1–3`) | Přes 3× pojistku `FU01` → spodní napěťové svorky `ZS` → horní svorky `ZS` → `ELM` | `h`, `č`, `š` | Snímání fázových napětí do elektroměru, jištěno `FU01` | **V** |
| Nulová reference `ZS` a `ELM` | Průběžná sběrnice `PEN (zž)` | Pravá sekce `ZS` (spodek) → pravá sekce `ZS` (vrch) → nulová svorka `ELM` | `sm` (světle modrá) | Referenční potenciál `N/PEN` pro napěťové cívky `ELM` | **V** |
| Proudové měření `MTP1–3` (`I`) | Sekundáry `MTP1–3`: `S1 (k)` a `S2 (l)` | `ZS` (spodní proudové svorky) → `ZS` (horní proudové svorky) → proudové vstupy `ELM` | `S1(k)`: `sm`; `S2(l)`: `h` (`MTP1`), `č` (`MTP2`), `š` (`MTP3`) | Přenos proudového signálu z MTP do `ELM` přes zkušební svorkovnici | **V** |
| Uzemnění sekundárů `MTP` | `S1 (k)` na `MTP1`, `MTP2`, `MTP3` | Společný propoj až dolů na `PEN` | `zž` (zelenožlutá) | Bezpečnostní uzemnění sekundárního vinutí CT | **V** |
| Napájení/signál pro `HDO` a `OR` | Větev z fázového napětí `L1` (mezi `ZS` a `ELM`) | K pravé svorce cívky `OR` a dále k levé svorce `HDO` | `h` (hnědá) | **Poznámka uživatele:** *„HDO tady bude pro N0%, signál si bere z L1“* | **V** |
| Nulový vodič cívky `HDO` | Pravá napájecí svorka `HDO` | Přímo dolů na sběrnici `PEN` | `sm` (světle modrá) | Uzavření napájecího obvodu přijímače HDO (`L1–PEN`) | **V** |
| Řízení cívky `OR` přes `BS` | Levá svorka `BS` v `ELM` → levá svorka cívky `OR`; pravá svorka `BS` → dolů na `PEN` | Cívka `OR` spínána proti `PEN` přes `BS` (a napájena z `L1 h`) | `sm` (světle modrá) | Spínání oddělovacího relé `OR` na základě stavu `BS` (`k potvrzení uživatelem`) | **V** (trasa) / **O** (funkce `BS`) |
| Povel `N 0%` z `HDO` | Relé `K1` v `HDO` (přes propoj ze svorky `sm` `HDO` na `K1`) | Výstup vpravo označený `N 0%` | `sm` (světle modrá) | Povel pro omezení dodávky/výkonu výrobny na `0 %` (`k potvrzení`, zda na `N 0%` odchází `sm` potenciál `PEN` nebo oddělený kontakt dle `VP_03`) | **V** (trasa) / **O** (polarita/úroveň) |
| Výstupy `TUV (AKU)` a `PV (TUV)` | Kontakty `OR` (druhé póly kontaktů `OR` propojeny `sm` dolů na `PEN`) | Výstupy vpravo: `TUV (AKU)` (čárkovaně) a `PV (TUV)` (plně) | `sm` (světle modrá) | Řízení spotřeby/akumulace z přebytků přes kontakty `OR` (`k potvrzení uživatelem`) | **V** (trasa) / **O** (logika) |

---

## 2. Přímé vs. nepřímé měření (nn) a výrobna do 100 kW

### 2.1 Architektonické srovnání přímého a nepřímého (polopřímého) měření

| Kritérium | Přímé měření (nn) | Nepřímé (polopřímé) měření s MTP (nn) | Třída | Zdroj / poznámka |
|---|---|---|---|---|
| Průchod hlavního proudu | Celý proud odběru/výrobny teče přímo proudovými svorkami elektroměru (`ELM`) | Hlavní proud teče primárem `P1(K)–P2(L)` transformátorů `MTP1–3`; do `ELM` jde jen zmenšený sekundární proud (`S1(k)–S2(l)`) | **O** | Obecná elektrotechnická praxe (`k potvrzení uživatelem`) |
| Prahová mez přechodu (A / kW) | Do proudového/výkonového limitu daného distributorem (`neověřeno`) | Nad proudový/výkonový limit distributora (`neověřeno`; na schématu `FA01 400A`) | **V** (`FA01 400A` na schématu) / **O** (limity distributorů) | Limity jednotlivých PDS (ČEZ/EG.D/PRE) jsou v PDF (`neověřeno`) |
| Jištění před měřením | Hlavní jistič před elektroměrem | `FA01` na hlavním přívodu + samostatné napěťové pojistky `FU01` pro měřicí napětí | **V** | `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg` |
| Zkušební svorkovnice `ZS` | Nepoužívá se | Povinná součást: umožňuje zkratovat sekundáry `MTP` a odpojit `ELM` při výměně/revizi bez přerušení dodávky | **V** (přítomnost `ZS`) / **O** (provozní funkce) | `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg` |
| Násobnost údaje `ELM` | `1×` (čtení přímo) | Údaj `ELM` se násobí převodem `MTP` (např. `I_prim / 5 A`) | **O** | Obecná praxe (`k potvrzení uživatelem`) |

### 2.2 Normové a distributorové parametry (stav ověření)

| Distributor | Veřejně ověřený HTML zdroj (**V**) | Stav podrobných parametrů (limity A/kW, průřezy, třída přesnosti `MTP`, `FU01`, `VP_03`) |
|---|---|---|
| **ČEZ Distribuce** | `https://www.cezdistribuce.cz/cs/pro-zakazniky/potrebuji-vyresit/ceny-a-podminky/pripojovaci-podminky/pripojovaci-podminky-nn` (přístup 2026-11-27): uvádí „Základní dokument (platnost od 1. 9. 2025)“, „4. Schéma zapojení nepřímého měření s MTP pro OM bez výrobny elektřiny a pro OM s výrobnou elektřiny s celkovým instalovaným výkonem 100kW a více“ a „5. Schéma zapojení nepřímého měření s MTP pro výrobnu elektřiny, akumulaci s výkonem do 100 kW“. Archivní stránka `.../archiv` uvádí „Připojovací podmínky nn (platnost od 1. 2. 2025 do 31. 8. 2025)“. | **neověřeno (PDF vyžaduje souhlas ke stažení)** — konkrétní proudový/výkonový práh pro přechod na MTP, jmenovitý proud pojistek `FU01`, třída přesnosti MTP, průřezy vodičů a detail `VP_B` / `VP_03` jsou v PDF souborech (URL v sekci 5). |
| **PREdistribuce** | `https://www.predistribuce.cz/cs/potrebuji-zaridit/spolupracujici-firmy/podnikove-normy/` (přístup 2026-11-27): uvádí normy `MM 501 Technické podmínky připojení Část A - obchodní měření` a `MM 501 - SP č. 3 Schémata zapojení elektroměrů v sítích VN a NN`, ale výslovně stanoví: „Přístup ke všem PN a Katalogu prvků je umožněn pouze autorizovaným osobám ze zhotovitelských firem PREdistribuce, a. s.“ | **neověřeno (za přihlášením)** — plné znění PN `MM 501` není veřejně dostupné bez účtu zhotovitele. |
| **EG.D** | `https://www.egd.cz/predpisy-smlouvy-pro-elektrinu` — při pokusu o načtení HTML dne 2026-11-27 došlo k SSL handshake timeoutu. | **neověřeno (síťový timeout při načítání HTML)** — nelze doložit **V** citací v této relaci; vyžaduje potvrzení uživatelem nebo opakovaný přístup. |

> **Důležité:** Všechny konkrétní číselné prahy z nepřímo citovaných přehledů (např. hranice `> 80 A` nebo `> 100 A`, pojistky `2 A gG`, průřezy `4 mm²` / `2,5 mm²`, třída přesnosti `0,5S`) **nejsou** převzaty jako fakta a zůstávají **`návrh, nezměřeno` / `k potvrzení uživatelem`**, dokud nebudou potvrzeny elektrikářem nebo schváleným stažením PDF.

---

## 3. Kritické provozní a bezpečnostní vazby pro simulaci Dílny (pasti k ověření)

### 3.1 Oddělovací relé (`OR`) a kontakt `K1` HDO

- **Pozorování ze schématu (V):** Cívka `HDO` i cívka `OR` jsou napojeny na fázový vodič `L1 (h)` a nulový vodič `PEN (sm)`. Přes `K1` a `OR` tak na straně sítě figuruje síťové napětí `230 V AC` (L1–PEN) (**V** ze zapojení `L1` a `PEN`, jmenovité napětí nn **O**).
- **Proč oddělovací relé (`OR`) a beznapěťový kontakt (O):**
  1. Řídicí vstupy střídačů / regulátorů výkonu (Power Reduction Control / DRM / logické vstupy) i vstupy řízení spotřebičů (`TUV`, `AKU`) vyžadují buď **beznapěťový (suchý) kontakt**, nebo nízké stejnosměrné řídicí napětí (např. `12–24 V DC` nebo interní logická úroveň střídače), nikoli přímé přivedení `230 V` ze sítě `L1`.
  2. Oddělovací relé `OR` zajišťuje **galvanické oddělení** mezi měřenou/plombovanou částí distributora (`ELM`/`HDO`) a zákaznickou technologií (`TUV (AKU)`, `PV (TUV)`).
  3. **Pozor na rozlišování na schématu (`k potvrzení uživatelem`):** Na schématu je jeden pól kontaktů `OR` i jeden pól `K1` spojen s `sm` vodičem vedoucím dolů na `PEN`, zatímco výstupy jsou vedeny jako jednožilové (`N 0%`, `TUV (AKU)`, `PV (TUV)`). V praxi může jít o zjednodušené jednopólové zakreslení spínaného `PEN`/`N` povelu (nebo společné reference proti `N`), případně o požadavek na externí beznapěťové rozhraní u střídače dle `VP_B` / `VP_03`. Tento detail je nutné potvrdit s elektrikářem před kódováním zapojení v Dílně.

### 3.2 Fail-safe logika `N 0 %` při výpadku napájení HDO nebo přerušení vodiče

- **Pozorování ze schématu (V):** `HDO` je napájeno z jediné fáze `L1 (h)` proti `PEN (sm)` (uživatel: *„HDO tady bude pro N0%, signál si bere z L1“*).
- **Simulační pasti (O — `k potvrzení uživatelem`):**
  1. **NO vs. NC logika povelu `N 0 %`:** V normálním provozu (`100 %` povoleno) vs. při aktivaci omezení (`N 0 %`) záleží na tom, zda vstup střídače reaguje na **sepnutí** kontaktu (`NO`, fail-unsafe při přerušení vodiče), nebo na **rozepnutí** klidově sepnutého kontaktu (`NC`, fail-safe při přerušení vodiče). Přesné chování relé `K1 a/b` (klidový vs. pracovní kontakt) definuje `VP_03` (`neověřeno — PDF`).
  2. **Ztráta fáze `L1` / přepálení pojistky `FU01` pro `L1`:** Protože `HDO` bere napájení i signál z `L1`, při výpadku `L1` (nebo `FA01`) ztratí `HDO` napájení a jeho relé `K1` odpadne do klidového stavu. Pokud je `N 0%` zapojeno jako NC (rozpínací při povolení), odpadnutí `HDO` způsobí omezení na `0 %`; pokud jako NO, při ztrátě `L1` by `HDO` nemohlo povel `N 0%` sepnout! (Pozn.: při výpadku `L1` třífázový střídač zároveň detekuje ztrátu síťové fáze a odpojí se vlastní síťovou ochranou — v simulátoru je třeba modelovat obojí nezávisle.)
  3. **Výpadek `BS` / `OR`:** Pokud `BS` v `ELM` nesepne cívku `OR` (nebo vypadne `FU01` na `L1`), odpadnou výstupy `TUV (AKU)` a `PV (TUV)`.

### 3.3 Zkušební svorkovnice `ZS` a sekundár `MTP` (`S1/S2`)

- **Pozorování ze schématu (V):** Sekundáry `MTP1–3` (`S1(k)`, `S2(l)`) vedou přes zkušební svorkovnici `ZS` do `ELM`, přičemž všechny `S1(k)` jsou uzemněny na `PEN (zž)`.
- **Fyzikální fail stav pro Dílnu (O — obecná elektrotechnika, `k potvrzení uživatelem`):**
  - Proudový transformátor (`MTP`) pracuje při zátěži v režimu blízkém stavu nakrátko (nízká impedance proudové cívky `ELM`).
  - **Nikdy se nesmí rozpojit sekundární obvod `MTP` pod proudovou zátěží na primáru (`P1–P2`) bez předchozího zkratování svorek `S1–S2` ve zkušební svorkovnici `ZS`.**
  - Při rozpojení sekundáru za chodu se celý primární magnetizační proud pokusí vnutit tok do nenasyceného/přesyceného jádra, což způsobí **strmé napěťové špičky (přepětí na sekundáru CT)**, přehřátí jádra, průraz izolace a ohrožení obsluhy.
  - **Herní/simulační pravidlo pro Dílnu:** Správný postup výměny/odpojení `ELM` za provozu je: (1) v `ZS` uzavřít proudové zkratovací můstky (`S1–S2` zkratováno), (2) rozpojit napěťové propojky / odpojit `ELM`, (3) po připojení `ELM` nejprve obnovit propoje k `ELM`, (4) až poté rozepnout zkratovací můstky `MTP` v `ZS`. Porušení pořadí pod zátěží (`I_prim > 0`) musí v simulátoru vyvolat kritickou poruchu (`ct-secondary-open-overvoltage`).

### 3.4 Výrobna `PV (TUV)` / `TUV (AKU)` a vazba na objekty Dílny (`site.v0.json`, `SiteLayout.cs`)

V aktuální definici areálu Dílny existují tyto energetické parcely (**V**):
- `data/workshop/site.v0.json:16-34`:
  - `substation` (`kind: "substation"`, `40 × 60 m`)
  - `generator-yard` (`kind: "generator-yard"`, `45 × 60 m`)
  - `building` (`kind: "building"`, `160 × 120 m`, `buildingId: "building.skyscraper.v0"`)
- `src/WhatIf.Workshop/SiteLayout.cs:64,77,178-264`:
  - `SubstationTransformerCount = 4` (komentář `4 x 40 MVA, odhad`), `ControlHouse` + 4× `Transformer` + `Fence`.
  - `MaxGeneratorContainers = 27` (komentář `27 x 3,5 MW, odhad`), až 27× `GeneratorContainer` + `Fence`.

**Důležitá architektonická hranice (O):**
- Parcela `substation` (`4 × 40 MVA`) a `generator-yard` (`27 × 3,5 MW`) v `SiteLayout.cs` představují **velkovýkonovou VN/VVN infrastrukturu megavěžového areálu** (`SiteLayout.cs:64,77`).
- Schéma z `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg` je naopak **nn nepřímé měření s MTP (`FA01 400 A`) pro výrobnu do 100 kW** (např. lokální FVE / kogenerace / akumulace na střeše nebo dílčím objektu, či samostatný nn výukový/dílenský rozváděč v rámci Dílny).
- V návrhu herní/simulační vrstvy (`WI-043`) je vhodné obě úrovně jasně oddělit:
  - **Úroveň areálu (`substation` / `generator-yard`):** hlavní napájení megavěžového areálu (VN/VVN, není předmětem nn schématu do 100 kW).
  - **Úroveň nn rozváděče Dílny / lokální výrobny ≤ 100 kW:** přímé a nepřímé nn měření s `FA01`, `FU01`, `MTP1–3`, `ZS`, `ELM+BS`, `OR`, `HDO (K1 -> N 0%)` a spotřebiči/zdroji `PV (TUV)` / `TUV (AKU)`.

---

## 4. Mapování na herní objekty a simulační pravidla Dílny

Níže uvedená ID komponent, svorky a události jsou **`návrh, nezměřeno`** (**O**) pro sladění s architekturou z `WI-041` před implementací v `WI-043`:

| Navrhované ID komponenty (`návrh`) | Prvek ze schématu | Svorky v modelu (`návrh`) | Propojovací pravidla |
|---|---|---|---|
| `breaker.fa01` | `FA01 400A` | `in.L1/L2/L3`, `out.L1/L2/L3` | 3pólový jistič před měřením; odpojí silovou i napěťovou větev `FU01` |
| `fuse.fu01` | `FU01` | `in.L1/L2/L3`, `out.L1/L2/L3` | Napájeno **za** `FA01`; chrání napěťové vstupy `ZS`/`ELM` |
| `ct.mtp1..3` | `MTP1, MTP2, MTP3` | `P1(K)`, `P2(L)`, `S1(k)`, `S2(l)` | Primár v sérii na `L1/L2/L3`; všechna `S1(k)` uzemněna na `PEN` |
| `testblock.zs` | `ZS` | `I1..3.{in,out,short}`, `U1..3.{in,out}`, `N.{in,out}` | Každý proudový kanál má stav `shorted` (zkratovací můstek) a `openToMeter` |
| `meter.elm` | `ELM + BS` | `I1..3.{k,l}`, `U1..3`, `N`, `BS.{1,2}` | Měří `P, Q, E` z `I × U × převod_MTP`; kontakt `BS` spíná cívku `OR` |
| `relay.or` | `OR` | `coil.{a1,a2}`, `c1.{com,no}`, `c2.{com,no}` | Galvanicky odděluje povely `TUV (AKU)` a `PV (TUV)` |
| `receiver.hdo` | `HDO (K1)` | `pwr.{L1,PEN}`, `k1.{com,a,b}` | Napájení a signál z `L1`; ovládá výstup `N 0%` |
| `plant.pv_aku` | Výrobna `≤ 100 kW` + `TUV (AKU)` | `ac.L1/L2/L3/PEN`, `in.n0pct`, `in.tuv_aku`, `in.pv_tuv` | Při aktivním `N 0%` omezí činný výkon do sítě na `0 %` |

### 4.1 Povinné simulační události a poruchové stavy (`návrh, nezměřeno`)

1. **`fault.fu01_blown` (výpadek pojistky `FU01` na jedné fázi):** `ELM` ztratí napěťovou složku příslušné fáze (chybné měření výkonu); při výpadku `FU01` na `L1` zároveň ztratí napájení `HDO`/`OR` pouze pokud jsou napojeny za `FU01` (na schématu jsou `OR` a `HDO` napojeny na `L1` větev **za** `ZS` směrem k `ELM`, tedy **za `FU01`** — **V**).
2. **`fault.zs_open_ct_under_load` (rozpojení `ZS` bez předchozího zkratování `MTP`):** pokud `I_prim > 0` a v `ZS` je rozpojena cesta k `ELM` při rozepnutém zkratovacím můstku (`!shorted`), simulátor vyvolá kritické přepětí sekundáru a poruchu obvodu.
3. **`fault.l1_loss_hdo` (ztráta fáze `L1`):** `HDO` ztratí napájení i signál z `L1`; relé `K1` přejde do klidového stavu (nutno definovat NO/NC fail-safe dle potvrzení uživatele).
4. **`event.hdo_n0pct_active` (aktivace `N 0 %`):** sepnutí/přepnutí `K1` v `HDO` přenese povel `N 0%` do střídače výrobny → omezení dodávky činného výkonu do distribuční sítě na `0 %`.
5. **`event.or_surplus_switch` (přepnutí `TUV (AKU)` / `PV (TUV)` přes `OR`):** kontakt `BS` v `ELM` sepne cívku `OR` (napájenou z `L1–PEN`), kontakty `OR` aktivují řízení přebytků `TUV (AKU)` / `PV (TUV)`.

---

## 5. Validační checklist pro uživatele (elektrikář z povolání) a blokované implementace

### 5.1 Otázky pro potvrzení uživatelem před uvolněním `WI-043`

1. **Prahová mez přímé vs. nepřímé měření (nn):** Jaké konkrétní meze (hlavní jistič v `A` / rezervovaný příkon v `kW`) máme v Dílně brát jako závazné pro přechod z přímého měření na nepřímé s `MTP` (např. `> 80 A` / `> 100 A` / `> 50 kW` podle distributora)?
2. **Napěťové pojistky `FU01`:** Jakou jmenovitou hodnotu a charakteristiku (např. `2 A gG` / `6 A`) máme v simulaci přiřadit `FU01`? A potvrzujete, že na schématu je `HDO` a `OR` napájeno až **za** `FU01` (z `L1` větve mezi `ZS` a `ELM`)?
3. **Funkce kontaktu `BS` v `ELM`:** Co přesně v tomto schématu představuje kontakt `BS` uvnitř `ELM` (např. blokovací/povelový kontakt elektroměru pro `OR`) a kdy spíná?
4. **Polarita a fail-safe chování `K1` (`N 0%`) a `OR` (`TUV (AKU)` / `PV (TUV)`):**
   - Je povel `N 0%` v praxi zapojen jako **NO** (sepne při zákazu dodávky) nebo **NC** (rozepne při zákazu dodávky — fail-safe při výpadku/přerušení)?
   - Proč je na schématu jeden pól kontaktů `K1` a `OR` spojen se svorkou `sm` (`PEN`)? Máme v herní logice modelovat čistě **beznapěťový kontakt** mezi `HDO`/`OR` a střídačem (s interním galvanickým oddělením), nebo `230 V` spínaný signál?
5. **Čárkovaná čára `TUV (AKU)` vs. plná čára `PV (TUV)`:** Jaký je praktický rozdíl mezi těmito dvěma výstupy z `OR` (volitelné/alternativní zapojení vs. povinné)?
6. **Průřezy a převod `MTP`:** Pro `FA01 400 A` na schématu — jaký typický převod `MTP` (např. `400/5 A`, třída přesnosti `0,5S`) a minimální průřezy pro proudové/napěťové vodiče k `ZS` máme použít jako výchozí konfiguraci v Dílně?
7. **Měřítko v Dílně:** Potvrzujete oddělení velkovýkonové trafostanice/generátorů (`site.v0.json`: `4 × 40 MVA`, `27 × 3,5 MW`) od nn rozváděče do `100 kW` (výukový/dílenský nn rozváděč)?

### 5.2 PDF primární zdroje (nestaženy dle `research-rules.md` §4)

Následující PDF dokumenty z oficiálního webu ČEZ Distribuce obsahují přesné normové parametry, ale nebyly staženy bez souhlasu uživatele:

- **Schéma č. 5 (nepřímé měření s MTP do 100 kW, aktuální edice od 1. 9. 2025):**
  `https://www.cezdistribuce.cz/file/edee/distribuce/ppnn/2026/schema_5.pdf` — důvod: ověření rozdílů oproti předané verzi od 1. 2. 2025.
- **Schéma č. 4 (nepřímé měření s MTP od 100 kW výše / bez výrobny):**
  `https://www.cezdistribuce.cz/file/edee/distribuce/ppnn/2026/schema_4.pdf` — důvod: srovnání zapojení bez `OR`/`N 0%` nebo s telemetrií nad 100 kW.
- **VP_B Doplňující technické informace ke schématům zapojení:**
  `https://www.cezdistribuce.cz/file/edee/distribuce/ppnn/2026/vp_b_pripojovaci_podminky.pdf` — důvod: přesný popis svorek `BS`, `OR`, `FU01`, průřezů vodičů a třídy přesnosti `MTP`.
- **VP_03 Stavy povelových relé přijímače HDO:**
  `https://www.cezdistribuce.cz/file/edee/distribuce/ppnn/20250901/vp_03-stavy-povelovych-rele-prijimace-hdo.pdf` — důvod: přesná logika kontaktů `K1 a/b` a `N 0 %` (NO/NC chování).
- **Základní dokument Připojovací podmínky nn:**
  `https://www.cezdistribuce.cz/file/edee/distribuce/ppnn/2026/pripojovaci_podminky_nn.pdf` — důvod: prahové hodnoty proudu/výkonu pro přechod na nepřímé měření s MTP.
