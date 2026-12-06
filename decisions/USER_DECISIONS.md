# What If — otázky k rozhodnutí

Otázky jsou otevřené. Doporučení jsou návrhy k projednání. Označení „potřeba před WI-006“ se týká uzavření dotčené části Master Architecture Baseline. U technických otázek B1–B4 jde o návrh kontraktu pro WI-006. Volby označené USER patří uživateli. OQ-ID slouží k dohledání odpovídajícího tématu. [§7.1](../research/gpt/final_for_orchestrator.md#L828-L842) · [§9.2](../research/gpt/final_for_orchestrator.md#L938-L955) Rozhodnuté body a rozpory: `decisions/DECISION_LOG.md` (WI-021).

## Rozhodnutí 2026-11-24

Uživatel (doslova): „Jazyk jádra jsme v researche rozhodli na c++ kvůli kompatibilitě s unity. Server 1:1 s reálným časem. Dílnu bych udělal dual- pro práci na zonio separovat úplně, pro what_if jako základna hráče kopii řízenou časem serveru. Už to specifikuji po 5. Pro zonio lab bude dílna úplně odtržená od what_if, pouze zobrazení zonio simulací. 3. rozhodni ty na základě research“ (bod 3 = OQ-04, USER-009, USER-004, USER-005). Rozhodnuto -> D-016 (1:1), D-017 (C++, nahrazeno D-018), D-019 (Dílna), D-020 (specifikace); bod 3 = delegace D-021..D-024.

- **ADR-016 jazyk autoritativního jádra: Rust** (konečné znění téhož dne). Uživatel nejdřív uvedl C++ („kvůli kompatibilitě s unity“), pak upřesnil: „Rust jsme odsunuli kvůli náročnosti. Pokud je rust reálně náročný na tvorbu stejně jako c++, tak můžeme použít rust.“ a „rust jsme už používali na pokus přepisu zonio serveru do rustu, měl by být ok.“ Ověřeno 2026-11-24: Rust 1.96 (`x86_64-pc-windows-msvc`) je nainstalovaný, C++ toolchain ne; oba potřebují MSVC linker (`link.exe`, VS Build Tools), který chybí — `cargo build` cdylib končí „linker not found“. Vyřešeno týž den (uživatel: „Na D: můžeš stáhnout a nainstalovat vše potřebné.“): Rust `x86_64-pc-windows-gnu` se self-contained linkerem v `D:\tools\rust`, cdylib + P/Invoke ověřeno. Unity napojení je pro oba jazyky stejné (C ABI + P/Invoke z Mono); Rust má nativní `i128`. Shoduje se s `research/gpt/final_for_orchestrator.md` (autoritativní runtime v Rustu). Rozházená rozhodnutí v `research/gpt` a `research/claude` sjednotí WI-021. Rozhodnuto -> D-018 (nahrazuje D-017, RZ-01 uzavřen); instalace na D: -> D-026.
- **USER-002 / USER-003 čas:** svět What If běží na čase serveru **1:1 s reálným časem**; sdílený svět tedy nemá zrychlení (USER-003 uzavřeno: strop = 1×). Manipulace času jen uvnitř simulací. Rozhodnuto -> D-016.
- **Dílna je dvojí:** Rozhodnuto -> D-019 (rozpory RZ-02, RZ-03).
  - *Zonio lab:* Dílna úplně odtržená od What If, jen zobrazení Zonio simulací (čas řídí Zonio simulace). Upřesnění uživatele: „jde o to, že zonio sim zasahuje do skutečného světa na skutečné jednotky. Unity dílna je pouze zobrazovač dat a plně se podřídí zonio simulacím.“ Tedy: autorita (stav i čas) je výhradně Zonio simulace, která řídí skutečné jednotky; Unity Dílna nic nerozhoduje, nemá vlastní hodiny ani zápis do simulace, jen zobrazuje data. -> D-019.
  - *What If:* kopie Dílny jako základna hráče, řízená časem serveru. -> D-019; bublina v mrakodrapu: rozpor RZ-03. Uzavřeno -> D-029 (bublina v realitě What If není).
  - Detailní specifikaci dodá uživatel (2026-11-24 „po 5“). Do té doby nové tickety Dílny jen tam, kde se varianty neliší (model budovy, patra, hala). -> D-020.
- **Rozhodnuto orchestrátorem z research (delegace uživatele):** -> D-021..D-024.
  - **OQ-04 / PE-002:** `i128` `WorldInstant`, epocha J2000 TT, kvantum q = 1/(1,44 × 10⁹) s (`final_for_orchestrator.md:427-429`). Důvod: 1,44 × 10⁹ = 2¹¹·3²·5⁷, takže kroky 50, 60, 90, 120, 144, 240 Hz i 1 ms jsou celé počty kvant; nanosekundy (`gpt01.md:691`) nedělí 1/60 s ani 1/90 s beze zbytku. Rozsah i128 při q ≈ 1,2 × 10²⁹ s. Podmínka: testovací vektory astronomických převodů (MB §9); selžou-li, rozhodnutí se znovu otevře. Rozhodnuto -> D-021. Podmínka splněna (WI-026) -> D-042.
  - **USER-009:** potvrzené transakce (ekonomika, stavba, inventář) = nulová ztráta po potvrzení trvanlivého zápisu; průběžný fyzikální stav se smí vrátit na poslední konzistentní kauzální řez + přehrání vstupů (B2). Velikost okna určí měření B2 V5, číslo zatím žádné. Rozhodnuto -> D-022.
  - **USER-004:** ekonomická transakce se potvrzuje v regionálním žurnálu; samostatná služba v první verzi není (sága s kompenzací až při potřebě). Rozhodnuto -> D-023.
  - **USER-005:** první verze jen stavby v jednom regionu; víceregionální až s obnovitelným transakčním protokolem (PE-018). Rozhodnuto -> D-024.

## Potřeba před WI-006

### USER-002 · OQ-02 — Má mít multiplayer jednu společnou rychlost času? — rozhodnuto -> D-015, D-016

- **Rozhodnuto uživatelem 2026-11-24:** „Simulace mají manipulaci času. what_if jako takový musí mít čas serveru, v časové bublině dílny (mrakodrapu) se řídíme zonio simulací.“ Výklad: sdílený svět What If běží na čase serveru (server je jediná autorita času světa, hráč/klient ho nemění). Manipulace času (pauza, zrychlení, skok) existuje jen uvnitř simulací; v časové bublině Dílny (mrakodrap) řídí čas Zonio simulace. Neurčeno: zda čas serveru běží 1:1 s reálným časem a jak se bublina po skončení vrací na čas světa (výzkum T1–T7). Rozhodnuto -> D-015; 1:1 -> D-016 (věta „Neurčeno“ tím nahrazena); bublina: rozpor RZ-03. Upřesněno -> D-029: zrychlení jen v realitě 1.

- **Doporučení.** Jedna rychlost na sdílenou časovou větev. Regiony mají vlastní postup výpočtu. Pravidla pro změnu rychlosti a reakci na přetížení mají být explicitní.
- **Dopad na architekturu.** Odděluje stav rychlosti větve, regionální potvrzený postup a provozní hodiny. Kontakty mezi ostrovy a kauzální obnova potřebují společné časové souřadnice.
- **Bez odpovědi se zablokuje.** Pravidlo změny rychlosti pro sdílený svět a jeho vynucení plánovačem (B1, B2, INT-01, INT-10).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:143–162,594–606,832` · `research/gpt/gpt01.md:1345–1356`.

### B1 · OQ-06 — Kdo potvrdí kontakt mezi dvěma samostatně vlastněnými ostrovy?

- **Doporučení.** Jednoznačně určit autoritu interakce a zapsat jeden výsledek s efektivním časem. Udržet samostatnou epochu regionu, identitu ostrova jako jednotky přenosu a generaci přenosu entity.
- **Dopad na architekturu.** Protokol určí okamžik kontaktu, rozhodování při souběhu dopadů a vlastníka potvrzení impulzu. Platnost zápisu se naváže na vlastnictví a čas.
- **Bez odpovědi se zablokuje.** Přijetí kontraktu B1 a test jediného autoritativního výsledku kontaktu (C-01, C-06, INT-02, INT-08, PE-006, PE-017).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:540–545,572–577,637–659,859–864,941–943` · `research/gpt/gpt06.md:1430–1442`. OQ-06 odpovídá části o vlastnictví.

### B2 — Jak obnovit jeden kauzálně konzistentní stav světa?

- **Doporučení.** Definovat společný kauzální řez checkpointů a replaye s epochami, stavem ostrovů, pozicemi v žurnálech, zprávami a identitou větve. Zachovat pořadí závislých událostí a stabilní rozhodnutí při shodném čase tam, kde je potřeba.
- **Dopad na architekturu.** Obnova regionu musí zahrnout vazby na ostatní regiony a domény, včetně rozpracovaných přenosů a zpráv. Stav odvozené větve potřebuje vlastní kontext obnovy.
- **Bez odpovědi se zablokuje.** Kontrakt a validační scénář obnovy po pádu během meziregionální operace (C-09, INT-07, PE-013).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:345–361,506–520,945–947` · `research/gpt/gpt01.md:1370–1383` · `research/gpt/gpt07.md:1385–1393`.

### USER-009 · OQ-15 — Jaká ztráta dat při obnově je přijatelná? — rozhodnuto -> D-022

- **Doporučení.** Zvolit zvlášť cíl obnovy pro potvrzené transakce a pro průběžný fyzikální stav. Pro první skupinu určit okamžik potvrzení trvanlivého zápisu, pro druhou přípustný rozsah obnovy z checkpointu a přehrání vstupů.
- **Dopad na architekturu.** Odpověď určí třídy trvanlivosti, pravidla potvrzení žurnálu a požadavky na checkpointy a replay.
- **Bez odpovědi se zablokuje.** Přijetí a měření garancí ztráty dat v B2 (PE-013) a dohoda o potvrzení transakcí v B3/B4.
- **Zdroje.** `research/gpt/final_for_orchestrator.md:506–520,839,893–905` · `research/gpt/gpt05.md:1102–1112`.

### B3 — Kdy smí fyzika začít používat změnu světa?

- **Doporučení.** Po autoritativním zápisu zaznamenat závislosti a efektivní okamžik. Stanovit bariéru připravenosti podle třídy mutace a spotřebitele. Pro částečné selhání určit bezpečný stav a postup obnovy projekce.
- **Dopad na architekturu.** Kolize, navigace, prostředí a replikace mají vlastní verze projekcí. Připravenost k fyzické interakci spojuje strukturální revizi, aktivní kolizní geometrii a potvrzený čas regionu.
- **Bez odpovědi se zablokuje.** Kontrakt B3 a test, že fyzika kolem okamžiku aktivace použije správnou kolizní geometrii (C-04, INT-03, PE-011).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:259–290,610–631,660–678,949–951` · `research/gpt/gpt05.md:1130–1140,1167–1176`.

### USER-005 · OQ-08 — Smí první verze podporovat stavby přes hranice regionů? — rozhodnuto -> D-024

- **Doporučení.** Zpočátku omezit stavbu na jeden region. Povolení víceregionální stavby navázat na obnovitelný transakční protokol a společné podmínky aktivace.
- **Dopad na architekturu.** Volba určí, zda musí první kontrakt stavby koordinovat přípravu, vlastnictví, viditelnost a aktivaci několika regionálních revizí.
- **Bez odpovědi se zablokuje.** Rozsah přijímaných příkazů a meziregionálních validačních scénářů B3 (PE-011, PE-018).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:660–679,713–725,835` · `research/gpt/gpt05.md:1121–1129`.

### B4 — Jak předat stav a autoritu mezi modely s různou věrností?

- **Doporučení.** Pro každý pár domén specifikovat mapování stavu, časovou platnost, zachované veličiny, toleranci chyby a postup při neúspěchu. Předání autority potvrdit ve společném okamžiku tam, kde modely nelze bezpečně aktivovat nezávisle.
- **Dopad na architekturu.** Přechod nese verzi zdrojového stavu, identitu modelů a nového vlastníka. Fyzikální interakce mezi modely vyžaduje vlastní pravidla výměny stavu a výsledku.
- **Bez odpovědi se zablokuje.** Kontrakt B4 a test zachování fyzikálních veličin a jediné autority při přechodu (INT-05, INT-09, PE-014).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:391–407,680–698,877–882,953–955` · `research/gpt/gpt08.md:1433–1470`.

### USER-004 · OQ-07 — Kde se potvrzuje ekonomická transakce? — rozhodnuto -> D-023

- **Doporučení.** Začít regionálním žurnálem pro operace v jeho působnosti. Při požadavku na samostatnou službu specifikovat sagu s kompenzací a stavem pro obnovu nedokončené operace.
- **Dopad na architekturu.** Umístění autority určí hranici potvrzení inventáře a účtů. Operace, která zároveň spotřebuje fyzické zdroje, potřebuje pravidlo společného výsledku nebo kompenzace.
- **Bez odpovědi se zablokuje.** Výběr autority a kontrakt ekonomické části mezidoménových transakcí v B4 (PE-018).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:713–725,834,953–955` · `research/gpt/gpt05.md:1121–1129`.

### OQ-04 — Jaká epocha a kvantum patří do kanonického času? — rozhodnuto -> D-021; podmínka vektorů splněna (WI-026) -> D-042

- **Doporučení.** Pro návrh kontraktu vyjít z `i128`. Ověřit návrh J2000 TT a kvanta z integrovaného výzkumu proti požadavkům astronomických převodů, plánování a replaye. Rozměr kvanta a epocha zůstávají návrhy bez doloženého měření.
- **Dopad na architekturu.** Jednotka a epocha určují význam časových razítek v žurnálu, přenosech a checkpointu. Síť smí čas kódovat relativně se stejnou sémantikou.
- **Bez odpovědi se zablokuje.** Uzavření datového kontraktu sdíleného času a přesných testovacích vektorů pro B1–B4 (C-02, INT-01, PE-002).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:415–431,548–553,968–982` · `research/gpt/gpt01.md:1315–1326,1385–1391` · `research/gpt/gpt04.md:1489–1495` · `research/gpt/gpt06.md:1407–1413`.

## Lze odložit

### USER-003 · OQ-03 — Jaké nejvyšší zrychlení má nabídnout multiplayer? — rozhodnuto -> D-016

- **Doporučení.** Zvolit strop až po síťových měřeních a testu doménových omezení při stejném zrychlení větve.
- **Dopad na architekturu.** Domény deklarují přípustný krok a synchronizační omezení, plánovač je vynucuje. Cíl určí potřebnou propustnost a frekvenci snapshotů při zrychlení.
- **Bez odpovědi se zablokuje.** Závazný limit zrychlení a výkonová brána multiplayeru (INT-10, PE-009).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:318–325,606,833,893–905` · `research/gpt/gpt01.md:1345–1356`.

### USER-001 · OQ-01 — Má engine podporovat reálná i fiktivní nebeská tělesa? — rozhodnuto -> D-037 (obojí)

- **Doporučení.** Podporovat obojí. Reálný svět použít jako referenci pro validaci. U každého světa evidovat použité modely a původ vstupů.
- **Dopad na architekturu.** Identita světa a větve musí fungovat s různými referenčními rámci, modely a datovými sadami.
- **Bez odpovědi se zablokuje.** Závazný rozsah nabídky světů a výběr referenčních dat pro první ověření (PE-004, PE-019).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:415–425,432–446,739–752,831` · `research/gpt/gpt01.md:1248–1266`.

### USER-008 · OQ-14 — Která tělesa potřebují detailní gravitační model? — část „kdo skládá“ rozhodnuta -> D-035; výběr těles otevřený

- **Doporučení.** Detailní Země, volitelně Měsíc a Mars. Pro ostatní tělesa začít se zjednodušenými modely a deklarovat oblast jejich platnosti.
- **Dopad na architekturu.** Výběr těles určí poskytovatele, referenční data a validační scénáře v rámci kontraktu pro skládání gravitačních příspěvků.
- **Bez odpovědi se zablokuje.** Výběr detailních modelů a jejich přesnostní brány pro jednotlivá tělesa (PE-005).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:165–187,458–479,838` · `research/gpt/gpt02.md:735–748`.

### USER-006 · OQ-12 — Jakou věrnost má mít první meteorologická simulace?

- **Doporučení.** Nejprve stanovit, které jevy potřebuje hra nebo vědecký scénář, a podle toho vybrat model a měřitelné tolerance. Pro první validaci upřednostnit konzistentní vzorky větru a stavu atmosféry na hranicích regionů.
- **Dopad na architekturu.** Cíl určí, které environmentální modely a časové intervaly musí poskytovatel vzorků podporovat a kde záleží na převodu toků mezi modely.
- **Bez odpovědi se zablokuje.** Výběr meteorologického modelu, dat a prahů pro ověření věrnosti (PE-016).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:458–479,836,883–887` · `research/gpt/gpt06.md:1444–1457` · `research/gpt/gpt08.md:1433–1444` · `research/gpt/gpt07.md:1404–1411`.

### USER-007 · OQ-13 — Smí entity měnit stav atmosféry?

- **Doporučení.** Začít jednosměrným spojením, kdy entity čtou stav atmosféry. Obousměrnou vazbu otevřít s konkrétním scénářem a pravidly pro toky, čas a zachování veličin.
- **Dopad na architekturu.** Zpětná vazba potřebuje způsob, jak předat účinek entity environmentálnímu modelu a zahrnout ho do jeho autoritativní aktualizace.
- **Bez odpovědi se zablokuje.** Rozsah interakcí entit s atmosférou a případný kontrakt zpětné vazby (INT-09, PE-016).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:458–479,837,883–887` · `research/gpt/gpt08.md:1433–1444`.

### USER-010 · OQ-16 — Mají být WebGL a mobil součástí první klientské verze?

- **Doporučení.** Potvrdit cílové platformy před volbou transportu a výkonových kritérií klienta. Pro baseline vyjít ze společného kontraktu autoritativních snapshotů.
- **Dopad na architekturu.** Podporované platformy určují, pro které klienty musí fungovat přenos snapshotů, predikce a smíření se stavem serveru.
- **Bez odpovědi se zablokuje.** Výběr klientského transportu a akceptační matice platforem (PE-015).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:521–530,840,888–903`.

### OQ-19 — Kdy rozdělovat výpočet velmi velkého ostrova?

- **Doporučení.** Změřit velikost a složitost kontaktů na reprezentativních sestavách. Na základě zátěže zvolit jednodušší model nebo teprve zvažovat distribuovaný řešič.
- **Dopad na architekturu.** Redukce modelu ovlivní věrnost, dělení grafu navíc koordinaci řešiče a přenos jeho stavu.
- **Bez odpovědi se zablokuje.** Provozní limit velkých sestav a zdůvodněný výběr řešiče pro případy nad limitem (PE-006, PE-020).
- **Zdroje.** `research/gpt/gpt03.md:874–892` · `research/gpt/final_for_orchestrator.md:753–763,893–899`.

### OQ-24 — Jak dlouho držet detailní historii pro obnovu a přehrání?

- **Doporučení.** Odvodit retenci a kompakci z požadovaného horizontu obnovy a reprodukovatelnosti. Při změně řešiče evidovat, zda replay používá původní profil, migraci, nebo přibližnou rekonstrukci.
- **Dopad na architekturu.** Politika určuje délku dostupnosti podrobné historie, checkpointů a historických profilů běhu.
- **Bez odpovědi se zablokuje.** Retenční pravidla a garance replaye mimo okno okamžité obnovy (PE-010, PE-013).
- **Zdroje.** `research/gpt/gpt01.md:1395–1403` · `research/gpt/gpt07.md:1423–1437` · `research/gpt/final_for_orchestrator.md:345–353`. OQ-24 odpovídá části o retenci historie.

### OQ-32 — Kde stačí numerická tolerance a kde je nutný bitový replay? — hash bázového sektoru rozhodnut -> D-033; zbytek otevřený

- **Doporučení.** U fyzikálních a vědeckých výsledků začít tolerancemi podle domény. U vybraných diskrétních systémů určit, zda je bitově shodný replay skutečným požadavkem.
- **Dopad na architekturu.** Rozdělení určí, které vstupy a verze modelů uchovat a jak porovnávat výsledky, včetně chaotických systémů.
- **Bez odpovědi se zablokuje.** Konkrétní validační kritérium replaye pro jednotlivé vědecké modely a výběr diskrétních systémů s bitovou garancí (INT-04, PE-010).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:330–351` · `research/gpt/gpt06.md:1459–1465` · `research/gpt/gpt07.md:1404–1411`.

### Jaké operace mají podporovat odvozené větve světa?

- **Doporučení.** Požadovat identitu větve v referencích i metadatech projekcí a počítat s možností sdílení neměnných checkpointů předka. Pravidla dlouhodobého uchování, sloučení a povýšení větve vybrat až s požadovanými scénáři.
- **Dopad na architekturu.** Rozhodnutí ovlivní odkazování na entity, životnost checkpointů a pravidla pro konfliktní změny a externí vstupy.
- **Bez odpovědi se zablokuje.** Podpora trvalých a slučovatelných větví a garance replaye jejich historie (INT-07, PE-019).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:699–712` · `research/gpt/gpt04.md:1476–1487` · `research/gpt/gpt05.md:1153–1160` · `research/gpt/gpt07.md:1395–1402`.

### OQ-33 — Jaké datové zdroje má používat vědecká simulace? — část časových vektorů rozhodnuta -> D-036, D-039; zbytek otevřený

- **Doporučení.** Požadavky na objem a výběr sad odvodit od zvolené věrnosti. U každé sady požadovat verzi, původ a licenční záznam s vazbou na model a podmínky výpočtu.
- **Dopad na architekturu.** Evidence původu propojí výsledek s konkrétní sadou, referenčním rámcem a časovým standardem. Umožní znovu sestavit vstupy pro validaci.
- **Bez odpovědi se zablokuje.** Výběr a převzetí konkrétních vědeckých dat a reprodukce výsledků založených na nich (PE-010, PE-016).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:739–752,836` · `research/gpt/gpt07.md:1367–1375`.

### OQ-18 — Které veličiny musí environmentální modely zachovat při změně věrnosti?

- **Doporučení.** Validovat zachování vody a hmoty s deklarovanými tolerancemi. Pro každý pár modelů určit předávané toky, okrajové podmínky a bezpečnou reakci na překročení tolerance.
- **Dopad na architekturu.** Atmosféra, oceán a terén dostanou vlastní pravidla výměny a koordinace. Konkrétní tolerance navážou na obecný kontrakt B4.
- **Bez odpovědi se zablokuje.** Přijetí konkrétního environmentálního přechodu a jeho testů zachování veličin (INT-12, PE-014, PE-016).
- **Zdroje.** `research/gpt/final_for_orchestrator.md:680–698,883–887` · `research/gpt/gpt08.md:1433–1444,1472–1484`.

## Dílna (W1)

Tyto tři otázky mají vlastní zdroj v podkladu k Dílně a do limitu WI-006 se nezapočítávají. Odkazy na GPT uvádějí související kontrakty Planetary Engine.

### Má offline Dílna běžet na localhostu a online Dílna ve sdíleném světě? — otevřené; dotčeno D-019, rozpor RZ-02; reality rozhodnuty -> D-029, potvrzeny D-038

- **Doporučení.** Offline katalog může zahrnout díly s profilem `PROVISIONAL`. Online server ověřuje verze dílů a používá vlastní profily `CALIBRATED`.
- **Dopad na architekturu.** Katalog nese stav profilu. Přenos návrhu do sdíleného světa vyžaduje kontrolu na serveru.
- **Bez odpovědi se zablokuje.** Pravidla dostupnosti dílů online a akceptace přenosu návrhu z localhostu.
- **Zdroje.** `research/claude/zonio-whatif-integration-20261123.md:149–165,169–179,259` (výklad Dílny) · `research/gpt/final_for_orchestrator.md:521–530` (hranice autority klienta).

### Má CC0-only politika platit i pro data Dílny?

- **Doporučení.** Pro datové řady zvážit samostatnou politiku umožňující zdroje s uvedením původu a evidencí licence u každé sady. Potvrzení rozsahu politiky patří uživateli.
- **Dopad na architekturu.** Volba mění pravidla přijímání dat, obsah licenčního záznamu a požadavky na zobrazení zdrojů.
- **Bez odpovědi se zablokuje.** Schválení výběru a dovozu datových řad mimo CC0.
- **Zdroje.** `research/claude/zonio-whatif-integration-20261123.md:141–146,261–263` (politika Dílny) · `research/gpt/final_for_orchestrator.md:739–752` (evidence původu a licence).

### Kdy spustit výzkum řízení času Dílny? — otevřené; dotčeno D-008, D-015, D-019, rozpor RZ-03; uzavřeno -> D-029

- **Částečně rozhodnuto 2026-11-24 (viz USER-002):** časová bublina Dílny už není hypotéza; uvnitř mrakodrapu řídí čas Zonio simulace, svět běží na čase serveru. Otevřené zůstává jen, kdy spustit T1–T7 (vazba bubliny na čas světa, obnova po pauze). -> D-015; rozpor RZ-03 (pozdější D-019 dává What If kopii čas serveru).

- **Doporučení.** Spustit po prvním reprodukovatelném demu na localhostu s běžícím twinem. Začít měřením hodin a obnovy (T1–T2). Na výsledky navázat ověřením vazby na makročas a sdílený svět.
- **Dopad na architekturu.** Výzkum posoudí virtualizaci hodin twinu, obnovu po pauze, vazbu na čas světa, multiplayer a kalendář. Časová bublina zůstává pracovní hypotézou.
- **Bez odpovědi se zablokuje.** Zahájení práce T1–T7 a navazující volba garancí času mezi Dílnou a světem.
- **Zdroje.** `research/claude/zonio-whatif-integration-20261123.md:245–249,258,270–287` (doporučené pořadí a zadání) · `research/gpt/final_for_orchestrator.md:143–162,293–325` (sdílený čas a doménový běh).

## Rozdíly mezi návrhy

- **Časové kvantum (OQ-04).** Integrovaný návrh předkládá kvantum 1/(1,44 × 10⁹) s a epochu J2000 TT k validaci. GPT-01 a GPT-04 uvažují nanosekundy, GPT-06 ponechává formát kanonického okamžiku otevřený. `research/gpt/final_for_orchestrator.md:415–431` · `research/gpt/gpt01.md:1385–1391` · `research/gpt/gpt04.md:1489–1495` · `research/gpt/gpt06.md:1407–1413`. Rozhodnuto -> D-021.
- **Autorita integrovaného fyzikálního stavu (B1).** GPT-04 v otevřené otázce doporučuje pro integrovaný fyzikální stav vlastníka regionu. Integrovaný návrh přiděluje autoritativní integraci propojeného stavu vlastníkovi fyzikálního ostrova, který může přesahovat region. Přesnou hranici vlastnictví musí vyjasnit kontrakt B1. `research/gpt/gpt04.md:1450–1458` · `research/gpt/final_for_orchestrator.md:190–221`.
- **Čas ostrova (USER-002, B1).** Integrovaný návrh výslovně vykládá časovou osu ostrova z GPT-03 jako lokální postup na sdílené ose. Tím omezuje výklad původního návrhu ostrovní časové osy. `research/gpt/final_for_orchestrator.md:148–162,213–217` · `research/gpt/gpt03.md:61,903–914`.

## Co zůstává otevřené

- OQ-30 je obsaženo v dopadu USER-003. Doména deklaruje mez kroku a plánovač ji podle integrovaného návrhu vynucuje. `research/gpt/final_for_orchestrator.md:318–325`.
- OQ-05 zůstává ve WI-006 validačním parametrem. Integrovaný návrh uvádí jediného kandidáta na rozměr buňky jako návrh. `research/gpt/final_for_orchestrator.md:432–446`.
- Samostatné otázky OQ-09, OQ-10, OQ-11, OQ-17, OQ-20, OQ-21, OQ-22, OQ-23, OQ-25, OQ-26, OQ-27, OQ-28, OQ-29 a OQ-31 jsou vypuštěny. Pro jejich konkrétní volbu nebo rozsah se v kvalifikovaných zdrojích nenašel odpovídající podklad.

## Vztah What If ↔ NightRacer (2026-11-24)
- **Jízdní jádro bez KN5 žije ve What If** (race_game ADR-042 bod 7). Uživatel doslova: „nightracer má těžit z pokroku planetary engine a world gen a úprav jízdního modelu. Stejně tak má what_if těžit z pokroku jízdních prvků v nightracer.“ Návrh orchestrátora schválil slovy „souhlasím s návrhy, bez push na github.“ Rozhodnuto -> D-025.
- Po importu bude ve What If model vozidla (Physics SDK, plugin host a pluginy), vstup, kamera a Unity vrstva jízdy. Pracovní názvy: knihovny `WhatIf.Vehicle*` a balíček `com.whatif.vehicle`.
- race_game je odebírá přes tag, stejně jako planetu a WorldGen. Zlepšení jízdy z NightRaceru se commitne sem a race_game si posune tag. Směr závislosti je jen What If -> race_game.
- KN5 a AC data zůstávají jen v race_game. Hranici vymezí RG-237.
- Push na GitHub zatím ne. -> D-025.

## Dvě reality labu (2026-11-25)
- Uživatel doslova: „V simulaci jednotek používáme zrychlení času, už jsem na to odpovídal v několika chatech, lab bude ve 2 realitách- 1 realita je čistě zobrazení zonio simulací- interaktivní frontend s fyzikou reálného světa. V 2. realitě online/kampaň čas serveru- neumožnuje manipulaci času.“ Rozhodnuto -> D-029.
- **Realita 1, Zonio lab:** čistě zobrazení Zonio simulací, interaktivní frontend s fyzikou reálného světa. Simulace jednotek tu používají zrychlení času. Čas řídí Zonio simulace (viz D-019).
- **Realita 2, What If (online i kampaň):** čas serveru, manipulace času není možná. To platí i pro single-player kampaň.
- Odvozeno orchestrátorem, ne slova uživatele: uvnitř reality 2 není časová bublina; výzkum T1–T7 (návrat bubliny na čas světa) pro What If ztrácí předmět; časové skoky a zrychlené kapitoly příběhu v kampani (zonio:48, :240, :252) neodpovídají rozhodnutí a musí se navrhnout jinak.
- Nerozhodnuto tím: katalog `PROVISIONAL`/`CALIBRATED` pro realitu 2 a přesný rozsah interaktivity a fyziky v realitě 1.

## Osud C# kódu planety a WorldGenu (2026-11-25)
- Uživatel doslova: „potvrzuji, v první etapě nic neportovat, pokračuj review WI-011.“ Rozhodnuto -> D-030.
- Potvrzený návrh orchestrátora: v první etapě se C# kód planety a WorldGenu do Rustu neportuje. Generátor zůstává jediná implementace v C# a běží na straně serveru na vyžádání. Rust (autorita) přebírá hotové sektory s verzí a hashem. Cena je .NET proces vedle Rust serveru. Port až jako celek (`Planet`, `Surface`, `Planet.WorldGen`, `Anchors`, `WorldGen`), když pro něj bude změřený důvod.
- Zbývá navrhnout: kontrakt sektoru (verze, hash, obsah kolizí) a přesun podloží a kolizí silnic z Unity (`PlanetRoad.cs`) na server.

## A/B test jazyka jádra: Rust vs C# (2026-11-25)
- Uživatel doslova: „uděláme ab test, pokud rust přidá režie, tak zustaneme u c++“. Rozhodnuto -> D-031.
- Jazyk jádra (D-018 Rust) tedy platí podmíněně do výsledku WI-022. Přidá-li Rust režii podle pravidla ve WI-022, je jádro v C#; jinak je Rust konečný. **Výsledek 2026-11-25: režie NE -> D-032, zůstává Rust.**
- Prahy pravidla určil orchestrátor před měřením (mandát pro experimenty What If), uživatel je smí změnit.
- Oprava staršího tvrzení: MSVC na notebooku je (VS 18 Community 14.51.36231 a Build Tools 2022, Windows SDK 10.0.22621.0). 2026-11-24 se hlásilo jako chybějící; ověřeno překladem a spuštěním 128bitového součtu 2026-11-25. Pro test WI-022 se nic neinstaluje.
- **Upřesnění uživatele týž den, doslova:** „nemyslel jsem c++ doslova“. Výklad orchestrátora: myšleno C# (dnešní jazyk kódu a Unity, tedy to, u čeho lze „zůstat“). Test WI-022 je Rust vs C#.
- Stejně lze číst i výrok z 2026-11-24 „Jazyk jádra jsme v researche rozhodli na c++ kvůli kompatibilitě s unity“ (D-017): výzkum C++ pro jádro nikde nenavrhuje a s Unity je kompatibilní C#. Uživatel to výslovně nepotvrdil, proto se D-017 nepřepisuje.

## Doplněno z DECISION_LOG (otevřené, WI-023)

### Datová páteř a licence datových zdrojů (`zonio:261`, bod 4) — otevřené

- **Znění.** Schválit datovou páteř WDI + Eurostat + OECD + ČSÚ + ČNB ARAD + GDELT; V-Dem jen s oddělenými daty (ShareAlike); IMF, ACLED a FRED s copyrightem vyloučit (`research/claude/zonio-whatif-integration-20261123.md:261`).
- **Doporučení.** Potvrdit navrženou páteř (WDI, Eurostat, OECD, ČSÚ, ČNB ARAD, GDELT), držet V-Dem odděleně kvůli ShareAlike a vyloučit zdroje s omezujícím copyrightem (IMF, ACLED, FRED), pokud pro ně není výslovná licence.
- **Dopad na architekturu.** Určuje povolené zdroje dat pro vědeckou a ekonomickou vrstvu a licenční oddělení datových sad (souvisí s OQ-33 a politikou CC0 v Dílně).

### Kompatibilita verzí modelů před implementací perzistence (`gpt04:1524`) — otevřené

- **Znění.** Samostatné rozhodnutí o kompatibilitě verzí modelů před implementací perzistence (`research/gpt/gpt04.md:1524`).
- **Doporučení.** Stanovit pravidla dopředné/zpětné kompatibility schémat komponent, `modelRef` a migračních adaptérů při načítání starších snapshotů a replayi (nejblíže OQ-24 a ADR-015).
- **Dopad na architekturu.** Určuje, zda starší checkpointy po změně verze modelu používají původní profil běhu, explicitní migraci, nebo přibližnou rekonstrukci.

## Odpovědi uživatele 2026-11-25 (13:00, přes dohled)

Doslova: „1. Ano / 2. Ne / 3. Ano / 4. Ano / 5. Vyřešíme večer, potřebuji podrobnosti nebo návrh / 6. Nejsem u pc“. Čísla jsou body „Pro uživatele“ z konce relace s review WI-022.

- **1 Ano:** kontrakt `PLANET_SECTOR` přijat, hash bázového sektoru = bitová shoda pod `runtime_profile`. Rozhodnuto -> D-033.
- **2 Ne:** RG-237 zůstává `blocked`. Neobchází se, generátor se nekopíruje bez historie.
- **3 Ano:** RZ-04 -> D-034, RZ-06 -> D-035.
- **4 Ano:** WI-008 zrušen (pool nemá stav „zrušeno“, proto `blocked` s důvodem; vyřazen z brány M2).
- **5 Večer:** zdroj dat a licence pro vektory V1 (OQ-33, USER-001) zůstává otevřený. Návrh: `agent_pool/shared/navrh-V1-casova-data.md`.
- **6:** jízda WI-017 dnes zatím ne.

## Odpovědi uživatele 2026-11-25 (13:40, přes dohled)

Doslova: „Ohledně otázek- upřesním znovu: / 1. Dílna musí existovat ve dvou realitách, jedna realita je frontend pro zonio, musí umožnit manipulaci s časem. Druhá (herní varianta) reflektuje herní čas serveru. Proto má mít dílna časovou kapsli. Pokud pro manipulaci času stačí 1 realita (zrychlené běhy chytají longterm bugy)- tak stačí 1 realita. / 2. Obojí / 3. Ano / 4. Ano“. Body 2–4 odpovídají na otázky `agent_pool/shared/navrh-V1-casova-data.md`; bod 1 na otázku 1 (varianta A/B/C) neodpovídá, upřesňuje Dílnu.

- **1 Dílna:** -> D-038. Dvě reality, manipulace času v realitě 1 (frontend pro zonio), realita 2 = herní čas serveru.
  - Odvozeno orchestrátorem, ne slova uživatele: „časová kapsle“ = oddělení času Dílny od času světa. Druhá věta výroku a D-029 dávají herní Dílně čas serveru, poslední věta říká, že manipulace stačí v jedné realitě. Kapsle tedy připadá na realitu 1 (tam běží zrychlené simulace zonio, které chytají dlouhodobé chyby); v realitě 2 z výroku žádná bublina neplyne a RZ-03 zůstává uzavřený. Je to výklad: řekne-li uživatel, že kapsle má být uvnitř herní Dílny, mění se D-029.
- **2 Obojí:** USER-001 -> D-037.
- **3 Ano, 4 Ano:** -> D-036 (stažení na D:, data s licencí BSD a public domain v repu s licenčním záznamem u každé sady).
- **Nerozhodnuto:** varianta A/B/C, a tedy zda se porovnání se SPICE a JPL (`research/gpt/gpt01.md:1260`) smí odložit. Společná část všech variant (ERFA + přestupné sekundy) je zadaná jako WI-026. Rozhodnuto týž den -> D-039 (varianta A).

## Odpovědi uživatele 2026-11-25 (13:50, přes dohled)

Doslova: „Varianta A, beru doporučení. Časovou bublinu/kapsli vynecháme- uděláme 2 reality.“

- **Varianta A:** -> D-039. Porovnání se SPICE a JPL se odkládá k nebeské mechanice. Doporučení návrhu zní „Teď A“, B s nebeskou mechanikou, C až po ověření licence IERS.
- **Bez bubliny a kapsle:** -> D-040. Výklad kapsle v D-038 tím odpadá, D-029 se nemění.

## Odpovědi uživatele 2026-11-25 (po 14:13, přes dohled)

Doslova: „1. Rust na disk D, disk C čeká fyzická výměna (kondice 85%, je na konci životnosti- proto je zákaz zápisu. Mazání z disku C je ještě horší, než zápis) / 2. Ano / 3. Ano“

- **1 rustfmt na D:** -> D-041 (varianta B). Zákaz zápisu a mazání na disku C: -> PD-007 (`.planning/what-if/docs/decisions.md`).
- **2 Ano:** -> D-042. Po schválení WI-026 ADR-001 bez podmínky vektorů a ADR-002 `Accepted`; relativistická konvence a IERS otevřené. WI-026 schválen 2026-11-25, obě změny provedeny.
- **3 Ano:** -> D-043. Potvrzený návrh dohledu na otázku uživatele „fyziku přesouváme na server, takže jak vyřešíme běh pro zonio sim? Při zrychleném běhu bude spousta zrychlených dotazů (kolize, gravitace....) nebo si pro zonio vezmeme fixní pravidla a serveru se ta realita nedotkne?“. Podrobnosti v D-043 jsou slova dohledu, uživatel odpověděl jen „Ano“.

## Odpovědi uživatele 2026-11-27 (~13:10, přes dohled)

Doslova: „1. Ano, opět logická věc, kterou měl orchestrátor pustit. 2. Chci v dílně sestavovat jednotky, takže potřebujeme obousměrnou interakci. Z backendu sim sestavovat jednotky ve hře, ze hry stavět jednotky do sim.“

- **1 Rebuild `*_candidate.exe`:** -> D-044 (bod 1). Přebuildit `fw_twin_grow_led_v4_candidate.exe` (a další `*_candidate.exe` pro A/B) v `zonio_app` ze shodného FW schématu a pustit živý A/B běh (`WI-036`); commit jen lokálně, bez pushe. Výtka uživatele (stálé pravidlo): logický navazující krok v ose schváleného směru orchestrátor založí a pustí sám a jen ho nahlásí; `WAIT_USER` jen pro směr produktu, peníze, licence, push a outward akce.
- **2 Obousměrné sestavování jednotek v Dílně:** -> D-044 (bod 2). Rozšiřuje D-019 a D-043 pro Realitu 1: (a) jednotka sestavená v Zonio sim (backend) se objeví/sestaví ve hře, (b) jednotka postavená ve hře se vytvoří v Zonio sim. Výklad dohledu (ne doslovná slova uživatele): čtecí část Reality 1 zůstává, autorita stavu zůstává v Zonio sim (hra posílá požadavek a čte výsledek přes existující API/AI Bridge povrch `zonio_app`, bez nového obchvatu; idempotence). Zápisový kontrakt a rozpad ticketů připraví `WI-037` (`ADR-017`).

## Odpovědi uživatele 2026-11-28 (elektro validace WI-041/WI-042, R1–R3, priorita, WI-017; přeneseno doslova z orchestrator-state.md 2026-11-29)

- **Elektro review přes chat (uživatel 2026-11-28, částečná validace WI-041/WI-042; WI-043 zůstává `blocked`):**
  - Doslova: „Zonio sim obsahuje fve s bojlerem (solax cloud bridge + bojler fw) i solax cloud simulaci. To nám trochu komplikuje vlastnictví. Elektřinu resp fyziku bych nechal jako backend službu pro what_if, kompatibilní se sim. Sim fve je potřeba upgradovat - máme jen 1 měnič, chybí paralel settings atd... Mptt cívky dáme různé rozsahy, 1x400A nebude stačit na celý mrakodrap. Ohledně hladin VN souhlasím s tvojí úpravou 22kV -> 0.4kV. Generátory do NN mrakodrapu, v případě závady na trafu/odstávky VN by generátory byly k ničemu.“
  - Výklad: (1) elektro fyzika = samostatná backend služba What If, kompatibilní se Zonio sim (`zonio_app/vanilla_v1.11/solax_project` – fyzika PV/baterie/síť, Solax Cloud mock; bojler v `simulace/home`); (2) upgrade Zonio FVE sim (více měničů, paralelní režim) = práce v zonio lane; (3) katalog MTP s více převody, více měřicích míst; (4) areál 110/22 kV, budova distribuční trafa 22/0,4 kV; (5) generátory vyvedeny do nn budovy (záložní napájení při výpadku trafa/VN), ne na VN.
  - Otevřené zbylé body: A1, A3–A6, B1–B8, C2–C5 (viz chat 2026-11-28) + nové otázky k nn generátorům a hranici služby vs. solax sim.
  - *(Překonáno 2026-12-05, D-051: D1 neplatí — bod 8 „Zonio sim jsou součástí backend RUST serveru, do hry nemíchat!“, autorita PV/baterie zůstává v Zonio backendu; D2 platí jen mimo FVE; E3/E4 nahrazuje bod 4 (generátory běží stále, FVE přes den hlavní zdroj, grid vyrovnává špičky). Nový rozpad zapracuje WI-095.)* **Navazující verdikt (uživatel 2026-11-28, doslova „Ok, souhlasím“):** přijaty návrhy D1 (fyzika PV/baterie se přesune ze `solax_project/simulator.js` do elektro služby What If; `solax_project` zůstane fasádou Cloud API/měniče), D2 (služba v C# vedle `WhatIf.Workshop.Server`, Zonio přes MQTT/HTTP; Rust jádro planety beze změny), D3 (bojler zůstává v Home Sim jako spotřebič), E1 (nn sekce = trafo 22/0,4 kV + generátor + SZN/ATS, soustrojí ~2–2,5 MVA, přípojnicové systémy), E2 (4pólový ATS), E3/E4 v1: generátory jen záloha, FVE při ostrovním provozu omezena dle generátoru (`návrh`), paralel se sítí ne.
  - **Validace A + B (uživatel 2026-11-28, doslova):** „A. Ok / B1. A / B2. 2A / B3. Spíná OR- to je ve schématu / B4. Reálný fail safe při problému ve VN/práci na VN- viz podmínky distribuce / B5. OR slouží pro spínání bojleru/tuv, viz. připojovací podmínky (hdo u fve slouží jako N0%). / B6. Záleží jestli jsou spotřebiče blokované. / B7. Ok / B8. Ano / B9. Ok“
    - A1–A7 přijaty dle návrhu z chatu (TN-C→TN-S s cos φ a nesymetrií; B/C, gG, RCD 30/300 mA, u FVE typ B; SPD ve v2; multimetr/klešťák/sled fází/Zs/RCD ve v1; sloup = zákaz, ucpávka/plnění = revizní vada; zjednodušená tabulka průřezů; selektivita jen In ve v1).
    - PDF ČEZ staženy se souhlasem (B8) do git-ignored `artifacts/tmp/cez-ppnn/` (+ `.txt` přes `pdftotext`). Ověřená fakta (PPnn od 1. 9. 2025, aktualizace VP_B 1. 8. 2026): přímé měření do hlavního jističe **80 A** vč., nad 80 A nepřímé s MTP (`pripojovaci_podminky_nn.txt:1161,1179`); MTP `XXX/5 A`, třída `0,5 S`, primár = hodnota hlavního jističe, řada 100/125/150/160/200/250/300/400/500/600/750/1000 A a násobky ×10, výměna při jističi ≤ 50 % primáru (Tabulka 4, `:1187-1226`); FU01 = pojistkový odpínač 2 A gG (`schema_5.txt` legenda, `:1243`); vodiče MTP–ZS do 5 m: proud 4 mm², napětí 2,5 mm², PE k S1 4 mm², ovládací 1–1,5 mm² (`:1249-1275`); OR = elektromagnetické výkonové relé, cívka 230 V AC ≤ 100 mA, galvanické oddělení, blokuje přes stykač (`:1278-1291`); AKU a TUV = dva samostatné stykače, cívky na stejné fázi (VP_B); BS = výstupní kontakt ELM pro blokované spotřebiče (legenda schématu 5); HDO u nepřímého měření napájen ze ZS, výstupní kontakty na nulový ovládací vodič, omezení 0/100 % Pi (`:1498-1525`); VP_03: K1 `b` = 100 %, `a` = 0 %; nad 100 kW ŘJ uživatele + telemetrie VP_02 místo HDO (`:1418-1419`); Q(U)/P(U) dle VP_08 (`:1502-1503`).
  - **Upřesnění (uživatel 2026-11-28, doslova):** „K cívkám nepřímého měření- 2.5mm do 5m délky, 4mm nad 5m délky. B4 na heo se "pozor zpětný proud" nedává- každý N vodič je na straně rozvaděče živý, pokud je uzavřený okruh- je to logické. Když hdo ztratí napájení, tak je v klidovém stavu- rozepnuto. Střildač má i režim backup- takže vstup do sítě řeší vazební stykač.“
    - Výklad pro model: K1 HDO bez napájení = klidový stav rozepnuto (žádný povel na `N0%`); ovládací N vodič je při uzavřeném okruhu živý (solver i nástroje ho musí brát jako živý, ne jako „nulu“); měnič má backup/EPS režim a od sítě se odpojuje vazebním stykačem (fail-safe při poruše/práci na VN řeší měnič, ne HDO); tabulku „Pozor zpětný proud“ u HDO nemodelovat (uživatel).
    - *(Překonáno 2026-12-05, D-051: bod 10 — výklad míchal napěťové a proudové obvody před/za ZS a PE/PEN ukostření traf; opravenou tabulku dělá WI-095.)* Rozpor k potvrzení: průřezy MTP–ELM – uživatel „2,5 mm² do 5 m, 4 mm² nad 5 m“ vs. ČEZ PPnn Tab. 5 (jen „do 5 m včetně“: proudový 4 mm², napěťový 2,5 mm²; nad 5 m tabulka nic neuvádí). Do odpovědi držet obě a nedělat z nich fakt.
  - **Závěr validace (uživatel 2026-11-28, doslova):** „Kromě c7 ok, mám zkušenosti jen s master-slave bez paralel boxu. Potřebujeme research. Backup bude průběžný na světla a servery+IoT, generátory pak oživí zbytek.“
    - *(Překonáno 2026-12-05, D-051: průřezy viz bod 10 a WI-095; „2–3× 10–15 kW“ nahrazuje bod 5 — nejsilnější hybridy SolaX Ultra, baterie TriplePower max podle bodu 7.)* Přijato: průřezy MTP–ELM jako parametr podle distributora (ČEZ do 5 m: proud 4 mm², napětí 2,5 mm²; delší vedení: pravidlo uživatele 2,5 → 4 mm² nad 5 m), C2–C6 a F1–F3 dle návrhu z chatu (paralel SolaX master/slave 2–3× 10–15 kW + bojler; SunCalc + oblačnost; DC strana bez oblouku; veličiny pro Zonio vč. vazebního stykače/backupu/ATS; limit přetoků jedním master měřením; > 100 kW ŘJ + VP_02 až v2; Q(U)/P(U) ve v1 – VP_08 smí být staženo; tarifní HDO NT/VT + blokování AKU/TUV + ATC ve v1).
    - C7 otevřené → do research R1: backup/EPS v SolaX master/slave **bez** paralel boxu (uživatel zná jen tuto topologii), chování backupu při běžícím generátoru.
    - *(Překonáno 2026-12-05, D-051: bod 4 — průchozí backup z FVE se ruší, servery drží online UPS (bod 3), baterie FVE v záloze pro výpadek gridu.)* Topologie záloh: backup FVE průběžně napájí osvětlení, servery a IoT; generátory přes ATS oživí zbytek. Research R1 ověří, zda „průběžný“ backup SolaX splní přepínací čas pro servery (jinak UPS), a koordinaci backup ↔ generátor.
    - *(Překonáno 2026-12-05, D-050: uživatel „elektro není validované, zonio sim integrace není hotová“; WI-043 zůstává blokovaný.)* **GATE elektro prošel (WI-041 + WI-042 validováno uživatelem 2026-11-28).** Další krok orchestrátora: založit R1/R2 (research), rozpadnout WI-043 na E1–E4 (+ E-FVE, přepojení `solax_project`) s acceptance criteria podle tohoto zápisu, `pool.py retry WI-043` a briefy. Implementační tickety závislé na R1 (FVE/backup/paralel) nechat čekat na R1.
  - Schváleno založit dva **research** tickety (gate se jich netýká): (R1) FVE + kontrakt elektro služba ↔ `solax_project`, paralelní měniče SolaX, nn sekce s generátory; (R2) upgrade FVE v Zonio sim – více měničů + paralelní režim (zonio lane, `zonio_app` jen read-only z what_if; implementace v zonio lane až po research). Spuštění workerů podle běžných pravidel.
  - **R1–R3 upřesněno uživatelem 2026-11-28** (doslova: „Na řešení se shodneme- takhle jsem myslel integraci. Zapiš R1,2,3, včetně potřebných upgradů plan makeru.“; plan_maker uživatel: „má chyby ve výpočtu délek kabelů, ale to je kosmetická vada. Je jen 2D na vizuál, 3D na výpočty.“). Všechny tři jsou **Research** (gate se jich netýká, 3 research = 1 slot).
    - *(Překonáno 2026-12-05, D-051: (a) a (c) nahrazují body 8 a 4 — fyzika FVE v Zonio Rust backendu, ne v elektro službě What If; backup přes UPS. Účinný návrh: `research/claude/wi095-elektro-r4-odpovedi-20261205.md` (WI-095).)* **R1 — FVE, backup a kontrakt elektro služby.** (a) Kontrakt backend elektro služba What If ↔ `zonio_app/vanilla_v1.11/solax_project` (Solax Cloud mock zůstává fasádou API; fyzika v elektro službě). (b) C7: SolaX master/slave **bez** paralel boxu (uživatel zná jen tuto topologii) – limity počtu měničů, synchronizace, chování EPS/backup. (c) Backup průběžně na světla + servery + IoT: přepínací čas EPS vs. požadavek serverů (jinak UPS), koordinace backup ↔ generátory přes ATS na nn budovy, vazební stykač (vstup do sítě). (d) Výstup: návrh DTO/API a seznam implementačních ticketů (E-FVE, přepojení `solax_project`). Zdroje: SolaX manuály (stažení = souhlas uživatele per research-rules §4), ČEZ PPnn v `artifacts/tmp/cez-ppnn/`.
    - *(Překonáno 2026-12-05, D-051: cíl R2 platí (bod 8: upgrade Zonio backendu na multi-inverter); přepojení na elektro službu What If (Z4) odpadá; verze Solax Cloud sim (bod 9, „myslím že v7“) ověří WI-095.)* **R2 — upgrade FVE v Zonio sim.** Rozbor `SolaxSimulatorV5` (dnes 1 měnič 6 kW, baterie 10 kWh) → více měničů, paralelní nastavení (master/slave), stringy/MPPT, sdílená baterie vs. per měnič, kompatibilita Solax Cloud mocku a Home Sim (bojler). Výstup: plán změn pro zonio lane (`zonio_app` z what_if jen read-only), závislost na kontraktu z R1.
    - *(Otevřeno 2026-12-05, D-051 bod 11: zda plan_maker použít, portovat, nebo vyřadit, posuzuje WI-096; do té doby R3 není závazný.)* **R3 — plan_maker ↔ elektro DTO.** Integrace: `zonio_app/simulace/plan_maker` zůstává 2D editor/vizuál v Zonio; výpočty (3D) dělá backend elektro služba, plan_maker ji volá; what_if a plan_maker sdílejí formát. Rozsah researche: mapování `plan-editor-v2` JSON → `ElectroComponentDef`/`ElectroTerminalDef`/`ElectroRouteSegmentDef`/`ElectroCableDef` (symbols → komponenty, `connector` → svorka, `routes.points` → segmenty, `circuits` → vývody) a zpět; návrh API výpočtu délek. **Potřebné upgrady plan_makeru (implementace v zonio lane po R3):**
      1. Export/import DTO z WI-041 (obousměrně; výkres z what_if otevřitelný v plan_makeru).
      2. Body tras se souřadnicí Z (3D polyline) místo výšek odvozených z typu přístroje; 2D zobrazení zůstává.
      3. Výpočet délek přesunout do elektro služby; plan_maker jen zobrazuje výkaz. Opravit známé chyby (`public/modules/09-material.js`): průběžný přístroj počítá jen 1 svislý úsek místo 2 (sestup + výstup, `countedDevices`); pevný `switchboardDropM` 3 m nezávislý na výšce rozvaděče/trasy; chybí přechod výšky trasy přívod (3 m) → propoj (0,5 m).
      4. Datový model doplnit: typ/průřez kabelu, počet žil, fáze L1–L3, jištění okruhu, svorky po vodičích (dnes 1 `connector` na symbol), vazba na rozvaděč/vývod.
      5. Opravit cestu v `server.js:8` (`../../v1.11` → `../../vanilla_v1.11`; nález `research/gemini/zonio-lab-reality1-20261126.md:29`, ověřeno 2026-11-28: `server.js:8` `rootDir = path.resolve(__dirname, '..', '..', 'v1.11')`) – jinak `default-home`/`home-3d` vrací 404/500.
      6. **Rozhraní pro AI agenty** (uživatel 2026-11-28 schválil doplnění; model: graf s invariantem „vazby *napájí* tvoří v každém provozním stavu strom“, příčné vrstvy ovládání HDO/OR, alternativní napájení síť/EPS/ATS, PE/pospojení, fyzické trasy/žlaby): (a) deterministický validátor pravidel s přesnými hláškami (Ib ≤ In ≤ Iz, úbytek napětí, Zs, selektivita, RCD na zásuvkových okruzích, průřezy k MTP podle distributora) – agent iteruje podle výstupu; (b) operace místo editace JSON (`add_circuit`, `place_device`, `route`, `compute`) + dotazy („co napájí X“, „co je za FA3“); (c) stromový textový výpis s ID uzlů do kontextu agenta. Navazuje: šablony typických okruhů jako podstromy; GraphRAG jen pro znalosti (norma/PPnn/manuály → pravidla s citací), ne pro samotnou instalaci.
    - Závislosti: R2 a R3 navazují na kontrakt z R1 (R3 může běžet souběžně, DTO jsou z WI-041). Rozpad WI-043 (E1–E4 + E-FVE + přepojení `solax_project` + E-planmaker) až s výstupy R1–R3.
- **Priorita a stopka (uživatel 2026-11-28, doslova, platí NAD verdiktem WI-017 níže):** „agy je na 16%, zítra ve 4-5h ráno má claude weekly reset. Tyhle tickety mají stopku, priorita je zonio sim IoT lab s fve a elektro částí.“
  - Výklad: rework WI-017 (hala, trať, motokára, patra) **nezakládat ani nespouštět**; verdikt jízdy jen uložit (follow-ups), WI-017 nechat stát.
  - Priorita: Zonio simulace / IoT lab (dílna se skutečným FW přes MQTT/API) s FVE a elektro částí.
  - Elektro: research a plán ano; implementace (WI-043 a další) dál blokovaná do ruční validace uživatelem (WI-041/WI-042) – nevydávat.
  - Kvóty: agy podle uživatele na 16 %; týdenní reset Claude nejbližší ráno ~4–5 h (zápis po půlnoci 28. 11., ověřit panelem /usage) -> do resetu přednostně agy.
- **WI-017 verdikt jízdy (uživatel 2026-11-28, doslova):** „Chce to širší zatáčky ve vnější části, vnitřní zmenšit a členitější trať. Nemáme model motokáry, auto je moc velké. Přesah do dalšícho patra, podjezdy a nadjezdy přidají efekt.“
  - Výklad: jízda proběhla, WI-017 **neschválit** -> rework (nebo navazující ticket, pokud rozsah přesahuje WI-017).
  - Trať: vnější zatáčky rozšířit, vnitřní zmenšit (užší), celkově členitější layout.
  - Vozidlo: chybí model motokáry, současné auto je pro halu příliš velké -> zajistit/zmenšit model motokáry (jen CC0).
  - Výškový rozměr: trať přes více pater haly s podjezdy a nadjezdy (pozor na kontrakt haly bez sloupů a 800 m délky; upravit akceptaci s odůvodněním).

## Odpovědi uživatele 2026-11-29 (převzetí orchestrace, Claude Opus 5.5)

- Doslova (výběr): „Gemini workflow předvedla slabé výsledky. Integrace zonia prakticky nefunguje. Crafting table (stůl) je textura bez funkce, esp weather je koule, spawn jednotek a přiřazení funkcí asi také ne, resp tlačítka nic nedělají, zpětnou vazbu nemám. Ze zonia jsem zvyklý na konzoli, logy a komentáře jako součást kodu, z l2j na admin panel a příkazy. Když bude vlevo dole chat panel na příkazy + vyskakovací okna, bude to pro mě top. Ten ingame panel je strašný. Chybí světla, žaluzie. Jednotka nic neměří, pravděpodobně svět nečte hodnoty ze zonio home sim. Při volbě otevřít dashboard se otevře google chrome (default browser) a server odmítá spojení.“
- „1. Chci orchestrátorům povolit subagenty pro plnění orchestrace 2. založit cleanup (hledání rozporů a duplikací v mem vrstvě) a QA skilly/nástroje/agenty. Gemini pipeline ukázala nedostatky prostředí. Proveď research.“ → PD-008 (subagenti), WI-054 (cleanup), WI-055 (QA), PD-009 návrh (funkční akceptace), nálezy `research/claude/env-gaps-20261129.md`.
- „Bylo málo místa na disku, provedli jsme úklid. Zálohu máme na githubu. what_if je již oddělené od NightRacer. Projekty navzájem sdílí společné funkce (bez kn5 personal use only částí).“
- „Znalosti projektů si načti přes levnější agenty (sonnet a haiku podle náročnosti), hlubší research/práce přes ticket. A máme opravdu hodně nástrojů a znalostí s refactory a údržbou repa v /zonio_app“ → PD-008; zonio nástroje se používají na místě (env-gaps §4).
- Upřesnění uživatele 2026-12-02 ~14:50 a 2026-12-03 (původní záznam výše zůstává): povolení subagentů v orchestraci nahrazeno — orchestrace přímo přes Opus bez paralelních subagentů (PD-008, D-048, D-049).

## Odpovědi uživatele 2026-11-29 (odpověď na decisions inbox)

- Doslova: „Souhlasím se vším, kn5 ve what_if je chyba, resp kn5 je nightracer only. Bezpečně odebrt s ohledem na oba projekty. Nejdříve potřebuji vyřešit mem vrstvu, potom herní tickety.“
- Výklad (body 1–7 z odpovědi orchestrátora 2026-11-29): (1) PD-009 přijato; (2) runner Claude pro W3 tickety; (3) sada příkazů konzole z briefu WI-056 přijata, „přiřazení funkce“ = vazba jednotky na zařízení Home Sim (`home.bind`); (4) WI-055 smí převzít logiku `local_tools/workshop-lab/play.ps1` do `tools/whatif-workshop/run-lab.ps1`; (5) KN5 je NightRacer only — z what_if bezpečně odebrat bez dopadu na race_game (ticket WI-061); (6) souhlas se stažením manuálů SolaX pro WI-058 (C7); (7) ADR-017 bod 3 Accepted (D-045).
- Pořadí: nejdřív paměťová vrstva (WI-054), potom herní tickety (WI-055, WI-056, WI-057). Job WI-055 zrušen (`pool.py cancel`), worktree zůstává.

## Odpovědi uživatele 2026-12-01 (runner Claude + agy)

- Doslova (relace WI-054): „směrování na agy byl dočasný bypass kvůli claude limitům. Agy je volitelné, podle claude limitů.“
- Doslova (převzetí orchestrace): „Agy bylo vynucené dočasně, cíl je využívat agy a claude workery paralelně, ideálně vytvořit config pro supervizor, který bude vybírat workery dynamicky.“
- Provedení (orchestrátor, ne slova uživatele): pool-supervisor `routing.strategy: spread` + `routing.slots` + `balanceMarginPct` (výchozí od 2026-12-01: prefer Claude, spread); `agent_pool/supervisor.json` what_if přepnut z agy-only na `auto`/`auto`, prefer `claude`, `spread`. Vlastník pravidla: `.claude/skills/wi-orchestrator/references/runner-agy.md` § Kdo volí runner.
- Upřesnění uživatele 2026-12-03 (původní záznam výše zůstává): runner volí pipeline automaticky podle aktuálních limitů, pevný výchozí runner se neuvádí → oddíl „Pokyn uživatele 2026-12-03“, D-049.

## Odpovědi uživatele 2026-12-01 (T17, T22)

- Doslova: „T17 ano, T22 rozhodni, co je pro oba projekty a naší workflow lepší řešení. Potom uprav reference v mem zoně a ADR“
- T17 (provedení orchestrátora): PreToolUse hook nad nástrojem Agent v `.claude/settings.json` (commitnutý, platí i ve worktrees) spouští `D:/workspace/zonio_app/tools/agents/pin-subagent-model.js --agents-dir "$CLAUDE_PROJECT_DIR/.claude/agents"`; subagent bez modelu (ani v definici, ani ve volání) je odmítnut. PD-008 doplněno.
- T22 (rozhodnutí orchestrátora z delegace, ne slova uživatele): ADR-018 — sdílené úložiště `D:/workspace/shared-assets` mimo oba repozitáře, provenance (manifest, licence) zůstává v repozitářích, resolver `tools/assets/store_paths.py`, fáze 1 junctiony na data v race_game (bez přesunu), fáze 2 přesun před vyřazením race_game. Implementace WI-063.


## Odpovědi uživatele 2026-12-01 (směr Dílny: konzole místo panelů, dashboard ve hře)

- Doslova (~16:10, PRIORITA): „Propsaly se do ticketů úpravy směru podle l2j? Resp zrušení bočního panelu, integrace chat okna + příkazy? Dashboard má být ingame obrazovka, otevření prohlížeče je nám k ničemu. Navíc zonio server odmítá připojení, asi kvůli vadnému tokenu.“
- Doslova (~16:20, doplnění k tokenu): „v zonio serveru se musí nastavit env na správnou IP adresu, jinak server nefunguje. V zoniu jsou nástroje pro zjištění IP a nastavení .env. Možná proto server neodpovídá- backend běží, ale není ready...“
- Provedení (orchestrátor 2026-12-01 ~20:40, ne slova uživatele): pravé panely Dílny se **ruší** (ne skrývají), jejich akce jen konzolí — WI-056 (acceptance přepsána, `//panel` zrušen, `//dash` přesunut). Dashboard = herní obrazovka v Dílně s daty ze serveru (fw-lab twin, D-044 hranice `/ai/v1/*`), žádné `Application.OpenURL` — nový ticket WI-066 nad per-unit telemetrií WI-064/065 (rozpad WI-057 A/B). Diagnóza „odmítá připojení“ (token vs. IP v `.env` vs. readiness) — ticket WI-067 (preflight `run-lab.ps1 -Upstream zonio`); `.env` v `zonio_app` z what_if nepřepisovat (zonio lane), přepis dělá uživatel nebo jeho pokyn.

## Odpověď uživatele 2026-12-01 ~22:50 (WI-064: čitelná telemetrie crypto v2)

- Doslova (přes AI dohled): „A“. Kontext otázky (review WI-064): A = zonio lane upraví fw-lab tap na deviceId instance; B = server dešifruje sám; C = změna acceptance (light = `unreadable`).
- Provedení (orchestrátor 2026-12-02 ~01:30, ne slova uživatele): požadavek `agent_pool/shared/requests/ZONIO-REQ-001-fw-lab-tap-deviceid.md`; acceptance WI-064 beze změny (zůstává `review` do živého PASS light); WI-065 odblokován — závislost na WI-064 odebrána, server předmergován z větve `agent/claude/WI-064`, WI-065 se merguje až po WI-064.

## Pokyn uživatele 2026-12-02 ~12:30 (integrace dnešní zonio workflow)

- Doslova (přes AI dohled): „Zásah na straně zonia byl hlubší než se čekalo. Nejsem u pc. Aktivuj pipeline, kromě této session všechny agenty restartuj. Supervizora zapni s promptem: projdi zonio transcripty dneška, pro tuhle workflow je povolení spawnout zonio agenta. Dnešní zonio workflow potřebujeme integrovat do pipeline.“
- Provedení (orchestrátor 2026-12-02 ~13:30, ne slova uživatele): prošlo 6 zonio relací (07:36–10:36): ZONIO-REQ-001 (tap, link-bridge, world binding), twiny na nejnovějším FW (pool `fw-twins-up-to-date-20261202` u nich), migrace peer linků na `topic@chip`, light v4. Zonio agent **nespawnut** — oprava už byla hotová a v `zonio_app` nebylo co zapsat (supervizor navíc subagenty zakazuje). Integrace: postup požadavků `agent_pool/shared/requests/README.md` (vlastník), ZONIO-REQ-001 uzavřen výsledkovým testem what_if, WI-064 a WI-065 schváleny, WI-066 předán, WI-072 připraven; dopady (weather v28, light v4) v briefech a `follow-ups.md`.

## Pokyn uživatele 2026-12-02 ~14:50 (přes AI dohled; plán oprav orchestrátoru a QA)
- Doslova: "Předej orchestrátorovi research/claude/orchestrator-qa-tools-plan-20261202.md - předchozí cleanup mem vrstvy nebyl dostatečný. Změnu workflow doporučuji prozkoumat- pro orchestraci preferuji Oppus (můžeme otestovat Oppus medium). Ohledně subagentů v orchestrační session- testovali jsme a bylo to drahé. Oppus si nastavil Sonnet na high, což bylo ve 4-5 paralelních agentech s 80-100k kontextem dost drahé. Nové tickety nech zablokovat, mem vrstva má přednost."
- Provedení (orchestrátor 2026-12-02 ~16:00, ne slova uživatele): Fáze 1 a 2 plánu = WI-075 (schválen) a WI-076 (rework); `supervisor.json` `orchestrator.model=opus`, `effort=medium` jako test; subagenty v orchestraci nepoužívat, BUG-02 (odblokování subagentů) z Fáze 0 / ZONIO-REQ-002 vypuštěn; BUG-01 a zkrácení `ORCH_RULES` jen k prozkoumání; nové (funkční) tickety se nevydávají, dokud nebude mem vrstva hotová — uvolnění jen na pokyn uživatele.
- Upřesnění uživatele 2026-12-03 (původní záznam výše zůstává): orchestrace přímo přes Opus bez paralelních subagentů, volba runneru pipeline podle aktuálních limitů → oddíl „Pokyn uživatele 2026-12-03“ níže. Účinný stav: PD-004, PD-008; hold: PD-010 (výjimky 17:00 a 19:55).

## Pokyn uživatele 2026-12-02 ~17:00 (přes AI dohled; motokára, local_tools, IP)
- Doslova: „založ tickety pro agy- vytvoření motokáry v blenderu. Ať vypadá hezky, ve hře použít lak z /race_game, motokáru spawnout na dráze a přístup z výtahu. Dílnu chci zapínat z /local_tools a IP měl změnit zonio agent, má k tomu nástroje.“
- Provedení (orchestrátor 2026-12-02 ~17:20, ne slova uživatele): WI-077 (Blender model, headless Blender 5.2), WI-078 (trať z WI-017 do what_if Unity + průchod od výtahu k boxům), WI-079 (motokára ve hře, nasednutí, jízda); runner agy. WI-017 zrušen jako nahrazený (`blocked` ZRUŠENO). „Lak z race_game“ vyložen jako `Assets/Materials/Car/body_paint.mat` (URP Lit, smoothness 0,55), ne KN5 `Kn5Lit` (D-045). Spouštěč `local_tools/workshop-lab/Start-Workshop-Lab.cmd` existuje; brání mu jen IP brokeru → `agent_pool/shared/requests/ZONIO-REQ-003-bench-ip-auto-sync.md` pro zonio lane (supervizor zakazuje orchestrátoru spouštět agenty; předání přes AI dohled).


## Pokyn uživatele 2026-12-02 ~19:55 (přes AI dohled; trať v2)
- Doslova: „Motokáry fungují. Trať bych chtěl s nadjezdy, podjezdy, využít celou výšku patra, klidně propojit 2 patra. Místo zdí umístit nízké sloupce pneumatik, svodidla...“
- Provedení (orchestrátor 2026-12-02 ~20:30, ne slova uživatele): manuální test motokáry WI-077/078/079 = OK. Trať v2 rozpadnuta na WI-080 (model: datově řízená 3D osa `data/workshop/kart-track.v2.json`, ≥ 2 mimoúrovňová křížení, úrovně ~0 / 4,5 / 9 m v 12m patře 5, typy bariér tyres/guardrail, testy, náhled PNG; v1 zůstává default), WI-082 (oracle celého kola s autopilotem, kamera u bariéry, lab `reality1` s výtahem; běží paralelně na v1) a WI-081 (Unity: rampy, mosty, pilíře, pneumatiky a svodidla; závisí na 080 + 082). Propojení se 6. patrem v tomto kole ne — 12m patro 5 už dává tři úrovně; prostup stropem by měnil `building.skyscraper.v0.json` a střelnici (follow-up, na pokyn). Hold 14:50 pro tuto práci zrušen (jako motokára 17:00).

## Pokyn uživatele 2026-12-02 ~20:50 (přes AI dohled; nepálit tokeny na trati v1)
- Doslova: „Worker už po několikáté jede v původní trati, místo aby ji upravil a otestoval.“ a na návrh dohledu: „Ano, napiš to orchestrátorovi. Test již otestované tratě zbytečně pálí tokeny.“
- Provedení (orchestrátor 2026-12-02 ~21:30, ne slova uživatele): WI-080 zrecenzován a schválen hned. WI-081 bez závislosti na WI-082, zúžen na viditelnou trať v2 ve hře (walk + drive oracle, screenshoty), předán (sonnet high, GPU). WI-082 `pool.py block` + závislost na WI-081; kart-lap/kartMaxY/mutant `kart-track-flat` přesunuty do WI-082 a poběží jen na v2. Rozpracované změny WI-082 zůstávají na jeho větvi. Proces agy nezabit (sdílená aplikace od 14:15, nejde přiřadit jen k WI-082).

## Pokyn uživatele 2026-12-02 ~21:20 (přes AI dohled; worker WI-082 zastaven)
- Doslova: „worker jede už 3. jízdu staré trati, orchestrátor ho nekiknul“ a „Ano, připiš to“.
- Provedení (dohled 21:16: worker WI-082 zastaven `pool-supervisor.js stop`; orchestrátor 2026-12-02 ~22:15, ne slova uživatele): WI-081 schválen a zmergován, trať v2 je ve hře a v launcheru. WIP workera WI-082 commitnut beze změny, do větve mergnut `main`, WI-082 vrácen (`retry` + `handoff`) výhradně na trať v2 (brief `## Návrat po WI-081`). Běhy na v1 už nejsou možné — v1 ve hře není.

## Pokyn uživatele 2026-12-03 (předání orchestrátorovi, úklid paměťové vrstvy)
- Zdroj: předání uživatele `project-memory-cleanup-handoff-20261203` (auto-paměť Claude Code relace uživatele, mimo repo) a pokyn v relaci 2026-12-03: „Projdi report, validuj, proveď opravy mem vrstvy.“ Body níže jsou znění předání, ne doslovná slova uživatele.
- (1) Novější pokyn uživatele má při rozporu ke stejné věci přednost; u vlastníka pravidla se vyznačí, které znění nahrazuje.
- (2) Orchestrační relace používá přímo Opus, bez paralelních subagentů. Podle pozorování uživatele stála validace dvou ticketů a release dalších přibližně 14 USD při pěti paralelních Sonnet High agentech s kontextem 60–120 tisíc tokenů na agenta plus orchestrátor; obvyklý přímý běh přes Opus High 4–7 USD. Jde o zkušenost z konkrétní práce. Opus Medium v konfiguraci je test. Samostatní workeři pracují přes tickety.
- (3) Runner Claude vs. agy vybírá pipeline podle aktuálních limitů, které sama odečítá. Odkazy na pevný default nebo pouhý fallback se zkrátí na odkaz na automatickou volbu pipeline. Volba runneru a model orchestrace jsou dvě různé věci.
- (4) W01–W09 jsou smazané a podle PD-002 zakázané. Aktuální zdroje: GPT Final a GPT-01 až GPT-08 (návrhy architektury); audit a integrační dokumenty jen jako rejstřík ID; odkazy na smazané podklady v historických ticketech jsou překonané.
- Provedení (orchestrátor 2026-12-03, ne slova uživatele): PD-004, PD-008 (účinný stav s datem, původní záznam ponechán), PD-002 (srovnané znění), PD-010 (hold z 2026-12-02 ~14:50 jako stálý záznam), `runner-agy.md` § Kdo volí runner; D-048, D-049 v `decisions/DECISION_LOG.md`.

## Odpovědi uživatele 2026-12-05 (audit paměťové vrstvy, otázky 1–5)
- Doslova: „1. Pokud Claude nemá kvotu -> přepnout 2. pokud má problém pouze 1 řešení- orchestrátor může měnit akceptace. Pokud 2 a více, tak je rozhodnutí na mě 3. 083 je další v pořadí- správně 4. research/gpt slouží pro výzkum herních mechanik 5. elektro není validované, zonio sim integrace není hotová- viz serie ticketů 083+“
- Otázky (orchestrátor 2026-12-05): (1) bez kvóty Claude orchestraci čekat, nebo přepnout na agy; (2) platí race_game „Standing mandate“ ke změně acceptance experimentů; (3) hold PD-010 pouští Research, WI-083 jako další; (4) PD-006 vs `research-rules.md` §9; (5) elektro gate WI-043 (`:314` „prošel“ vs `:299`/`:330`).
- Provedení (orchestrátor 2026-12-05, ne slova uživatele): (1) `runner-agy.md` § Kdo volí runner + PD-004; (2) PD-001 účinný stav; (3) PD-010; (4) PD-006 + `research-rules.md` §9; (5) zápis „GATE elektro prošel“ výše označen jako překonaný, WI-043 `block_reason`; D-050.

## Pokyn uživatele 2026-12-05 ~18:30 (PD-010, elektro, WI-084..094)
- Zdroj: relace uživatele s Claude v `D:\workspace`, předáno přes Decisions inbox handoveru. Úvod doslova: „Ok, probereme spolu PD-010, ať může projít WI-043 a následně 084-094.“
- Otázky (položil Claude, shrnutí, ne slova uživatele): 1 PD-010 jen výjimkou pro WI-043+084..094, nebo zrušit; 2 WI-043 souběžně s WI-084..089 (na WI-043 čekají jen WI-090..092); 3 online UPS pro servery za EPS (WI-058 §5.1); 4 v1 EPS přísně oddělená od generátoru (WI-058 §5.2); 5 3× 15 kW bez paralel boxu (WI-058 §5.3); 6 rozpad E1–E4, E-FVE, E-SOLAX (WI-058 §5.4); 7 baterie per měnič (WI-059 §5.1); 8 autorita PV/baterie v elektro službě What If (WI-059 §5.2); 9 SolaxSimulatorV5 jako offline fallback (WI-059 §5.3); 10 průřezy MTP–ELM, ČEZ Tab. 5 vs. pravidlo uživatele (WI-060 §6.2); 11 ZPM-04 v C# serveru, plan_maker jen proxy (WI-060 §6.3); 12 je po bodech 3–11 elektro validované pro v1 jádro WI-043 (bez odpovědi).
- Odpovědi doslova: „1. mem vrstva uklizená, PD-010 zrušit 2. ok 3. ano- server -> ups -> síť -> paralelní zdroje 4. průchozí backup z fve zrušíme, servery podrží UPS. Generátory poběží stále, hlavní zdroj přes den je FVE, zbytek generátory, grid slouží pro vyrovnání špiček. V noci přechod grid + generátory, FVE baterie v záloze na pokrytí výpadku gridu, UPS serverů nám dá prostor k řízení. 5. preferuji kombinaci nejsilnějších solax hybridů řady Ultra, stěny mrakodrapu + střecha poskytují velkou plochu pro panely. 6. ok 7. Tripple power v max konfiguraci 8. nesouhlasím, zonio backend je připravený lépe, stačí upgradovat na multi inverter. Zonio sim jsou součástí backend RUST serveru, do hry nemíchat! 9. myslíš solax cloud sim? Má vyžší verzi, myslím že v7, plánován jako plná součást serveru what_if. 10. tady je zanesená chyba, mícháš napěťové a proudové okruhy před/za zkušební svorkovnicí a PE/PEN ukostření traf. Do 5m délky se vyžaduje 4mm pro PE/PEN ukostření traf, nikdo to v praxi nevyžaduje. 11. plan maker je potřeba prostudovat, jestli a jak použít/portnout... Ve what_if budeme mít konstrukční část- stavění domů, sítí, rozvodů... Plan maker byl prototyp na rychlou tvorbu plánu a výpočtu materiálu pro moje podnikání. Jestli se nehodí- vyřadit.“
- Provedení (orchestrátor 2026-12-05 ~19:00, ne slova uživatele): (1) PD-010 ukončen a `execution_policy.hold` smazán. (2) WI-043 smí běžet souběžně s WI-084..089. WI-043 ale zůstává u brány, dokud odpovědi 3–10 nezapracuje WI-095 (Research, Opus) a bod 11 WI-096 (plan_maker, Research). Bod 12 (validace elektro pro jádro WI-043) uživatel nezodpověděl, proto ho položí orchestrátor po WI-095 s konkrétními otázkami. (3) WI-084 je rozdělený: identita, revize a readiness jdou hned, kritérium dvou sessions a Gate přešlo beze změny do WI-097 (čeká na ZONIO-REQ-004). Body 4, 8 a 9 nahrazují D1/E3 z 2026-11-28 a doporučení R1/R2 pro hranici „Zonio sim v Rust backendu, hra nesimuluje FVE“. Verzi Solax Cloud sim („myslím že v7“) ověří WI-095 v `zonio_app`. D-051.

## Pokyn uživatele 2026-12-05 ~19:10 (úklid paměťové vrstvy)
- Zdroj: relace uživatele s Claude v `D:\workspace`, předaný přes Decisions inbox handoveru. Doslova: „Mem vrstvu je potřeba zase uklidit, kompletně, aby nevznikaly rozpory/větvení pravdy.“
- Provedení (orchestrátor 2026-12-05 ~19:40, ne slova uživatele): Překonaná tvrzení z 2026-11-28 (D1, E3/E4, průřezy, topologie záloh, R1–R3) dostala v § 2026-11-28 poznámku s odkazem na D-051. Text uživatele zůstal beze změny. `wiki/entity/workshop-elektro.md` má účinný stav podle D-051. Konec holdu PD-010 je zapsaný u kopií v `AGENTS.md`, `wi-orchestrator` a `memory-layer-hygiene`. Audit paměťové vrstvy PASS, lint-wiki 0 fatal, RAG 110/110.

## Pokyn uživatele 2026-12-06 ~13:00 (PD-010 obnoven)
- Zdroj: relace uživatele s Claude v `D:\workspace`. Doslova: „D:\workspace\zonio_app\artifacts\memory-benchmark máme mezery v mem vrstvě, PD-010 jsem odblokoval předčasně. Navíc už nějakou dobu ignorujeme knowledge router pro injecting znalostí.“
- Provedení (Claude 2026-12-06, ne slova uživatele): `execution_policy.hold` znovu v `task_pool.json` (PD-010, `since` 2026-12-06T13:00, role Implementation + Architecture, bez výjimek). PD-010 nese odstavec „Obnovení holdu“, kopie v `AGENTS.md` a `wi-orchestrator` jsou opravené. V době obnovy nebyl rozdaný žádný ticket a supervizor what_if neběžel. WI-091..094 (todo) čekají na hold.