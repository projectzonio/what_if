# Master Architecture Baseline — Planetary Engine (návrh WI-006)

**Stav: návrh k review, není formálně přijatý.** Integrovaný zdroj hodnotí architekturu jako koncepčně soudržnou, ale ještě ne dost formálně konzistentní pro přijetí baseline (`research/gpt/final_for_orchestrator.md:1003-1013`). Tento dokument slučuje sdílené kontrakty, kandidátní kontrakty blokátorů B1–B4 a otevřená rozhodnutí uživatele do jednoho místa a vyznačuje, co je rozhodnuto, co čeká na výzkum a co čeká na uživatele. ADR se stávají `Accepted` až rozhodnutím uživatele (`AGENTS.md`, Sources).

## 0. Jak číst

| Zkratka | Soubor |
| --- | --- |
| Final | `research/gpt/final_for_orchestrator.md` |
| GPT-01 … GPT-08 | `research/gpt/gpt01.md` … `research/gpt/gpt08.md` |
| B1 | `architecture/blockers/B1-cross-island-interaction.md` (WI-018, schváleno) |
| B2 | `architecture/blockers/B2-causal-recovery.md` (WI-004) |
| B3 | `architecture/blockers/B3-mutation-activation.md` (WI-019, schváleno) |
| B4 | `architecture/blockers/B4-cross-domain-transitions.md` (WI-005) |
| UD | `decisions/USER_DECISIONS.md` (WI-020, schváleno) |
| IC | `integration/INTERFACE_CONTRACTS.md` (index kontraktů, přepsán ve WI-006) |

- Citace jsou `soubor:řádky` nebo `soubor §sekce`. Tvrzení blokátorů se cituje přes B1–B4, které samy nesou citace do `research/gpt`.
- **Čísla** (kvantum času, epocha, velikost buňky, tolerance, frekvence, rozpočty) jsou **návrh, nezměřeno**, dokud je neověří benchmark brána (Final §8, `research/gpt/final_for_orchestrator.md:893-905`).
- ID C-/NC-/OQ-/INT-/PE- slouží k dohledání tématu. Obsah tvrzení vždy pochází z `research/gpt` nebo z B1–B4.
- Značka **[WI-006]** označuje technické integrační rozhodnutí tohoto dokumentu. Je to návrh k review, ne ADR.

## 1. Ústřední rozhodnutí a hranice vlastnictví

- **Jeden perzistentní logický svět** se sdíleným časovým a prostorovým základem, více specializovanými doménami, nezávisle řízenými fyzikálními ostrovy a distribuovanou regionální autoritou. Soudržný svět nevyžaduje jednu globální smyčku, jeden solver, jednu frekvenci, jedno dělení vlastnictví ani jeden globálně synchronizovaný proces (Final §1.1, `research/gpt/final_for_orchestrator.md:31-47`).
- Odděluje se pět věcí: logická identita, fyzikální stav a jeho reprezentace, autorita nad přechody stavu, numerické vykonávání domén, prezentace a replikace (`research/gpt/final_for_orchestrator.md:36-42`).
- Stack podle logického diagramu: autoritativní runtime v Rustu, Unity jen jako prezentace, Node.js jako control plane, Python pro vědecké nástroje. Diagram je logický, ne nasazovací (Final §1.2, `research/gpt/final_for_orchestrator.md:48-104`).

### 1.1 Primární autorita (Final §1.3, `research/gpt/final_for_orchestrator.md:105-127`)

| Oblast | Primární autorita |
| --- | --- |
| Identita světa a větví | World Runtime |
| Kanonický čas | Time Authority |
| Graf referenčních rámců, planetární geometrie | Spatial Runtime |
| Orientace a orbitální modely těles | Celestial Runtime |
| Gravitační provideři | Gravity Service |
| Skládání a aplikace gravitace, fyzikální integrace | Physics Runtime / autorizovaný solver ostrova |
| Environmentální pole | Environment Runtime |
| Specializované modely vozidel a postav | Entity Mechanics |
| Vlastnictví regionů | Ownership Coordinator |
| Propojené fyzikální systémy | Physics Island Authority |
| Mutace světa | Mutation System |
| Historie | Journal and Persistence |
| Prezentace | Unity |
| Orchestrace | Node.js |
| Vědecká validace | Python |

Vlastnictví regionu nesmí nahrazovat fyzikální autoritu a fyzikální ostrov nesmí nahrazovat prostorové dělení světa (`research/gpt/final_for_orchestrator.md:125-127`).

## 2. Jeden model vlastnictví pro čas, fyziku, mutace a perzistenci

Největší riziko ticketu: čtyři kontrakty postavené každý na jiném modelu vlastnictví mohou fungovat samostatně a přesto vytvořit svět, který nejde spolehlivě obnovit ani vyvíjet (Final §10.1, `research/gpt/final_for_orchestrator.md:989-1001`). Baseline proto zavádí společný slovník, na který se mapují typy B1–B4.

### 2.1 Společná pravidla [WI-006]

1. **Historie.** Každý autoritativní záznam patří do `HistoryKey = (WorldId, BranchId)` (B2:15, B3:13; původně v B3 `BranchKey = (world_id, timeline_id)`, `timeline_id` ≡ `BranchId`) a B4 `WorldId, BranchId` ve `StateKey` (B4:17) jsou tentýž klíč. Důvod: Final §3.1 pojmenovává `WorldId` a `BranchId` (`research/gpt/final_for_orchestrator.md:417-419`).
2. **Proud autority.** `StreamKey = (HistoryKey, AuthorityKind, AuthorityId, Generation)` podle B2:15 a B3:13. `AuthorityKind` ∈ {Region, Island, autoritativní doména, řídicí proud}. Regionální proud B3 (B3:13) používá případ `AuthorityKind = Region` včetně pole `Generation`. B3 i B2 shodně počítají s pokračující sekvencí při výměně vlastníka (B3:13, B2:15).
3. **Tři oddělené fencingové identity** podle Final §3.4–3.5 a C-01 (`research/gpt/final_for_orchestrator.md:491`, `:497-503`, `:539-545`):
   - `owner_epoch` regionu (Ownership Coordinator, B3 `RegionStamp`, B3:13),
   - grant ostrova: `island_generation` + `authority_epoch` (B1 `IslandRef`/`IslandGrant`, B1:15); B4:19 používá též `island_generation` (původně `islandExecutionGeneration`),
   - `entity_generation` pro převod entity (B1:15, B3:13, B4:19).
   Každá z nich je instance B2 `AuthorityState.OwnerEpoch` pro svůj `AuthorityKind` (B2:17). B4 `WriteAuthority` (B4:19) přidává k tokenu aktivní model (`activationId`, `activeModel`, `activeFrom`) a je obecný tvar zapisovacího grantu.
4. **Verze stavu** zůstávají oddělené: `state_version` (dynamický stav), `structure_revision` (strukturální mutace), `RevisionVector` (regionální a subsystémové prefixy). Globální skalár `world_revision` se jako univerzální verze nepoužívá (Final §3.5, `research/gpt/final_for_orchestrator.md:494-505`; B3:14, B3:22; B4:87).
5. **Každé autoritativní rozhodnutí je `CommitRecord`** (B2:16) se svou `Position`, `EventId`, `WorldInstant`, `OwnerEpoch` a kauzálními rodiči: B1 `ImpactRecord` (B1:18), B3 `MutationCommitted` a rozhodnutí o aktivaci (B3:15, B3:36), B4 rozhodnutí přechodu, `OperationDecision` a `LifecycleEvent` (B4:36, B4:51, B4:60). Díky tomu B2 umí každé z nich zahrnout do kauzálního řezu.
6. **Zápis a publikace** vyžadují podmíněný commit proti aktuální epoše. Historická epocha v záznamu dokládá jen tehdejší oprávnění (B2:17, B2:27; B1:23; B3:13; B4:19).
7. **Čas autorit** je vždy `WorldInstant` na ose větve. Lease a provozní lhůty běží ve `WallClock` (Final §2.1, `research/gpt/final_for_orchestrator.md:148-152`; V1, `:853`).

### 2.2 Mapování čtyř kontraktů

| Kontrakt | Jednotka autority | Fencing | Časový bod commitu | Trvalý záznam | Obnova |
| --- | --- | --- | --- | --- | --- |
| Fyzika (B1) | ostrov (`IslandGrant`) | `authority_epoch` + `island_generation`; regionální epocha samostatně | `impact_at: WorldInstant`, `IslandStep` | `ImpactRecord` = `CommitRecord` | pozdní kontakt po publikaci → B2 (B1:43) |
| Mutace (B3) | region (`RegionStamp`), projekce (`ProjectionStatus`) | `owner_epoch` + fence publikace projekce | `effective_instant = T > W` | `MutationCommitted`, rozhodnutí o aktivaci | samostatná obnova projekce, při spotřebě sousedy B2 (B3:37) |
| Přechody a transakce (B4) | `WriteAuthority` na rozsah | `ownerEpoch` + případně regionální fence + `activationId` | `effectiveInstant` na bariéře | rozhodnutí přechodu, `OperationDecision`, `LifecycleEvent` | cílový checkpoint + replay, fork z řezu B2 (B4:37, B4:67) |
| Perzistence a čas (B2) | libovolný `StreamKey` | `OwnerEpoch` v `AuthorityState` | watermark regionu, pozice v proudu | `CommitRecord`, `Checkpoint`, `BoundaryMessage` | `RecoveryCut` jediným rozhodnutím (B2:39) |

Kontrola: všechny čtyři řádky používají tutéž historii, tentýž čas na ose větve, oddělené epochy podle C-01 a tentýž trvalý záznam. Rozdíly v pojmenování řeší §2.1 a §7.

## 3. Sdílené kontrakty

Úplný index typů, producentů a konzumentů je v IC. Zde je sémantika.

### 3.1 Kanonický čas — PE-001, PE-002, PE-003

- Pojmy: `WorldId`, `BranchId`, `WorldInstant`, `WorldDuration`, `RegionWatermark`, `IslandStep`, `WallClock`, `DomainTick` (Final §3.1, `research/gpt/final_for_orchestrator.md:415-425`).
- Jedna logická časová osa na větev. Regiony mají nezávislé potvrzené watermarky. Ostrov má vlastní posloupnost kroků na sdílené ose, ne vlastní hodiny (Final §2.1, `research/gpt/final_for_orchestrator.md:143-162`; §2.3, `:213-217`).
- Reprezentace `i128 WorldInstant` (Final §3.1, `research/gpt/final_for_orchestrator.md:427`). Epocha J2000 TT a kvantum `q = 1/(1,44 × 10⁹) s` jsou rozhodnuty (D-021; testovací vektory ERFA splněny WI-026, D-042); výkon nezměřen (`:429`). Rozpor s nanosekundami v GPT-01 je v §8 (R1, uzavřeno D-021; UD:16, :81-86).
- Wire protokol smí kódovat čas kompaktně relativně, se stejnou sémantikou (`research/gpt/final_for_orchestrator.md:431`).
- **Watermark [WI-006, přebráno z B3]:** `W` je poslední plně uzavřený kanonický okamžik regionu včetně událostí v tomto okamžiku. Nová účinnost vyžaduje `T > W`. Posun strukturální sekvence sám `W` nezvyšuje (B3:16). Obnova watermark nesnižuje (B2:25, B2:39; Final §3.6, `research/gpt/final_for_orchestrator.md:520`). B1 drží watermark na pokryté hranici, dokud není kontakt uzavřený (B1:24, B1:42).
- **Hranice účinnosti [WI-006]:** změna s okamžikem `T` platí pro výpočet stavu od `t = T`, starý pohled pro `t < T` (B3:28). Na jednom `WorldInstant` může existovat víc verzí stavu, seřazených kauzálním pořadím a pozicí v proudu. Příkladem jsou přednárazový stav a výsledek dopadu (B1:24). Před hranicí publikuje zdroj, od hranice cíl (B4:36).
- Plánovač nevytváří konkurenční reprezentaci času. `SimulationInstant` v GPT-06 je abstraktní a mapuje se na `WorldInstant` (GPT-06 §F.3, `research/gpt/gpt06.md:711-713`).

### 3.2 Prostor — PE-004

- `SpatialState = (FrameId, AnchorId, Cell[i64;3], Local[f64;3])` s explicitními jednotkami a sémantikou transformací rámců (Final §3.2, `research/gpt/final_for_orchestrator.md:432-442`).
- Velikost buňky `2^15 m` je návrh (`:444`). OQ-05 zůstává validačním parametrem (UD:210).
- ECEF je odvozená reprezentace, ne jediný kanonický stav (`:446`).
- Fyzikální stav navíc nese pózu, rychlosti, hmotu a setrvačnost, stav sil a impulsů, časovou platnost, identitu modelu, metadata vlastnictví a verzi. Identita entity přežije i dobu bez aktivní fyzikální reprezentace (`research/gpt/final_for_orchestrator.md:448-457`).

### 3.3 Gravitace a prostředí — PE-005, PE-016

- Samostatné kontrakty `GravitySample`, `EnvironmentSample`, `FrameTransform`, `PhysicalForceContribution`, `WaterSample` (Final §3.3, `research/gpt/final_for_orchestrator.md:458-470`).
- Gravitační provider vrací příspěvky, Spatial Runtime dodává kinematiku rámců, Physics zrychlení skládá a aplikuje **právě jednou** (`:471-475`). Coriolisovo, odstředivé a Eulerovo zrychlení nejsou environmentální gravitační provideři, protože vyplývají z kinematiky rámce (Final §2.2, `:177-183`; C-07, `:579-585`).
- Gravitační dotaz a odpověď: poloha, případně rychlost, rámec, epocha, požadovaná fidelity, tolerance a politika zdrojů. Odpověď vrací zrychlení, volitelně potenciál a gradient, rámec, epochu, pokrytí zdrojů, model a revizi a odhad chyby (GPT-02 §F2, `research/gpt/gpt02.md:419-450`).
- Environment dodává podmínky, ne vlastnictví všech sil: vítr a vlastnosti atmosféry, Entity Mechanics počítá aerodynamickou sílu, Physics ji aplikuje (`research/gpt/final_for_orchestrator.md:477-481`).
- Vzorky mají explicitní časovou platnost a revizi a terénní mutace invaliduje dotčené projekce (V7, `research/gpt/final_for_orchestrator.md:883-887`; B3:44; B4:42).

### 3.4 Distribuovaná autorita a fyzikální ostrovy — PE-006, PE-012, PE-017

- Tři oddělené operace: `RegionHandoff` (region mění proces), `EntityTransfer` (entita nebo celý ostrov mění regionální vlastnictví), `DomainHandoff` (entita mění doménu bez nutné změny regionu). Nesmí se slít do jedné „migrace“ (Final §3.4, `research/gpt/final_for_orchestrator.md:482-489`; C-05, `:563-569`).
- Vlastnictví potřebuje fencing tokeny, identifikátory inkarnace a explicitní generace přenosu. Přenos ostrova nese úplný stav solveru včetně manifoldů a případného warm-startu (`:491-493`).
- Ostrov smí přesahovat regiony a má jednoho autoritativního integrátora pro potvrzený krok (Final §2.3, `research/gpt/final_for_orchestrator.md:204-213`).
- **Interakce nezávislých ostrovů — kandidát B1:** `IslandGrant`, `ContactCandidate`/`BoundaryInput`, `InteractionReservation`, `ImpactRecord`, `IslandTransferState` (B1:13-19). Solver se vybírá podle nejmenšího kanonického ID ostrova v rezervované skupině, ne podle umístění nebo zátěže (B1:30). Souběžné kontakty se uzavírají jako tranzitivní komponenta (B1:31). Výsledek je jeden trvalý commit pro celou skupinu (B1:25, B1:33). Konkrétní hranice vlastnictví mezi regionem a ostrovem je rozpor ve zdrojích (§8 R3).
- Interakce mezi nekompatibilními doménami vyžaduje vlastní kontrakt (B1:45, B4:41).

### 3.5 Entita a stav — PE-007, PE-008

- Entita zůstává týmž logickým objektem při změně solveru, regionu, fidelity, rámce, procesu, Unity reprezentace i větve. Odděluje se trvalá identita, verzovaný autoritativní stav, schopnosti simulace, runtime reprezentace a metadata vlastnictví (Final §2.4, `research/gpt/final_for_orchestrator.md:224-240`).
- Stav je agregát s explicitně vlastněnými podstavy. Každá nezávisle autoritativní část nese verzi a časovou platnost. Jediný globální `state_version` by vytvořil zbytečnou vazbu (`research/gpt/final_for_orchestrator.md:241-256`).
- **Kandidát B4:** `StateKey`, `ComponentState`, `WriteAuthority`, lifecycle `Created → … → Tombstoned` a `LifecycleEvent` (B4:13-24, B4:58-63). Formát a generátor ID entit vyžadují samostatné rozhodnutí (B4:60; GPT-04 §J1, `research/gpt/gpt04.md:1420`).

### 3.6 Plánovač a determinismus — PE-009, PE-010

- Jedna logická doba, více frekvencí vykonávání: pevný krok pro tuhá tělesa, vozidla a postavy, adaptivní integrace pro orbitální mechaniku, událostní řízení pro ekonomiku a gameplay, samostatné plánování replikace (Final §2.6, `research/gpt/final_for_orchestrator.md:293-316`).
- Plánovač koordinuje časové závislosti a způsobilost k výpočtu. Doména deklaruje maximální krok a synchronizační omezení a plánovač je vynucuje. Numerické algoritmy domén nevlastní (`research/gpt/final_for_orchestrator.md:318-327`).
- Každá naplánovaná úloha má explicitní časový kontext: interval, politiku vykonání, vstupy s revizí a časem platnosti, výstup s účinným časem (GPT-06 §F.3, `research/gpt/gpt06.md:658-742`).
- Determinismus: D1 autoritativní pořadí a stav (celý svět), D2 numerická reprodukovatelnost v toleranci (fyzika, věda), D3 bitově shodný replay (vybrané diskrétní systémy) (Final §2.7, `research/gpt/final_for_orchestrator.md:333-339`). Journal neobsahuje každou numerickou operaci. Replay stojí na neměnných událostech, checkpointech, zaznamenaných externích vstupech, doménových záznamech, verzích modelů a tolerancích (`:341-351`). Při D2 se závazné diskrétní výstupy obnovují ze záznamu, ne z přepočtu (B2:28).

### 3.7 Mutace — PE-011

- Tři oddělené fáze: autoritativní commit, konvergence odvozeného stavu, provozní aktivace (Final §2.5, `research/gpt/final_for_orchestrator.md:259-275`). Mutace zapisuje strukturální fakt a revize. Kolize staví Physics, projekce Environment, průjezdnost Navigation, verze publikuje Replication (`:276-290`).
- Bariéry jsou specifické podle závislostí, ne jedna globální bariéra dokončení (`:290`).
- **Kandidát B3:** `RevisionVector`, `MutationCommitted` s `effective_instant = T`, `RegionWatermark`, `ProjectionStatus` (`Pending/Prepared/Active/Degraded/Unavailable`), `ReplicationSnapshot/Delta` (B3:11-18). Fyzikální krok smí použít jen jeden neměnný kompatibilní pohled (B3:27). Chybějící vstup od `T` krok odloží a region drží `W < T` (B3:29).

### 3.8 Perzistence a obnova — PE-013

- Dva mechanismy: autoritativní journal (příkazy, mutace, převody, checkpointy, významné události) a doménové snapshoty s replayem pro spojitý stav. Žádný globální journal všech operací v plovoucí čárce (Final §3.6, `research/gpt/final_for_orchestrator.md:506-511`).
- Obnova vrací konzistentní kauzální řez: epochy, snapshoty regionů, stav ostrovů, zprávy mezi regiony, pozice událostí, pokrok domén a identitu větve. Watermark regionu se nesmí vrátit, zatímco soused zůstane v kauzálně pozdějším stavu (`research/gpt/final_for_orchestrator.md:512-520`).
- **Kandidát B2:** `HistoryKey/StreamKey/Position`, `CommitRecord`, `AuthorityState`, `Checkpoint/DomainProgress`, `BoundaryMessage`, `RecoveryCut` (B2:13-20). Řez se konstruuje uzávěrem spodní meze `L` do pevného bodu `Required` a hledá v intervalu `Required ≤ Cut ≤ U` (B2:35-37). Aktivace proběhne jediným podmíněným řídicím commitem (B2:39). Bez prokazatelného řezu zůstanou dotčené autority nedostupné. Ztrátu a další postup řeší USER-009 (B2:52).

### 3.9 Fidelity, mezidoménové přechody a transakce — PE-014, PE-018

- `FidelityLevel = (SimTier, ModelVariant)` a samostatné pojmy prostorový LOD, environmentální LOD, fyzikální tier, numerická varianta, doména/integrátor (Final §2.8, `research/gpt/final_for_orchestrator.md:380-390`).
- Přechod je verzovaná, časově platná transformace stavu se zdrojovým a cílovým modelem, verzí zdroje, účinným okamžikem, mapováním, zachovanými veličinami, zahozenou informací, mezemi chyby, autoritou a potvrzenou aktivací. Nesmí vytvořit dvě autoritativní reprezentace (`research/gpt/final_for_orchestrator.md:391-405`). Změna reprezentace, přechod fidelity a skutečná fyzikální změna jsou tři různé operace (`:369-377`).
- **Kandidát B4:** `FidelitySpec`, `TransitionIntent`, `InteractionSpec`, bilance s explicitním reziduem a mezí (B4:20-28). Protokol přechodu má jedno obnovitelné rozhodnutí na bariéře (B4:30-37). Výměna mezi modely během interakce: kontakt a dokování, letadlo a atmosféra, jemná a hrubá mřížka (B4:39-43).
- Transakce: `OperationIntent`, `PreparedEffect`, `OperationDecision`. Možné jsou tři režimy: jedna autoritativní transakce, přísná atomická viditelnost s koordinátorem, nebo sága s kompenzacemi a stavem `NeedsReconciliation` (B4:45-56). Výsledek se nikdy neodvozuje z timeoutu (B2:24, B4:54). Umístění ekonomické autority (USER-004) je rozhodnuto D-023: regionální žurnál, v1 bez samostatné služby.

### 3.10 Větvení — PE-019

- Větev je samostatná historie se sdíleným předkem. Otevřené otázky jsou dědění vlastnictví a checkpointů, sdílení ID entit, merge, externí vstupy, značení mutací a povýšení větve (Final §5.4, `research/gpt/final_for_orchestrator.md:699-712`).
- **Sjednocený `ForkRecord` [WI-006]:** B2 (B2:56) a B4 (B4:67) popisují fork shodně, liší se jen pojmenováním. Baseline používá pole B4 `worldId, branchId, parentBranch, forkInstant, parentCutRef, journalFrontiers, dependencyVector, executionProfile, externalInputPolicy`. `parentCutRef` odkazuje na `RecoveryCut` z B2. B2 `ParentRevision` je obsažen v `dependencyVector` a B2 `ChildProfile` ≡ `executionProfile`. Fork vzniká z ověřeného kauzálního řezu rodiče. Dítě dostane čerstvá oprávnění a lease. Replay dítěte stínuje externí efekty (B2:56, B4:67-70).
- Merge a povýšení větve nejsou součástí baseline. První validace používá izolované experimentální větve (B2:73, B4:117).

### 3.11 Replikace a Unity — PE-015

- Unity je prezentační klient. Přijímá verzované autoritativní snapshoty a události, smí predikovat vybrané interakce a nikdy není autoritou trvalého stavu. Replikovaný stav nese světový čas, identitu rámce, revizi a verzi bezpečnou vůči vlastnictví. Predikce se musí smířit i přes změny floating origin (Final §3.7, `research/gpt/final_for_orchestrator.md:521-530`).
- Snapshot a delta nesou větev, autoritu, okamžik, watermark, strukturální kontext a stav inzerovaných projekcí. Mezera v proudu vyvolá resynchronizaci (B3:18, B3:45). Zánik entity replikuje tombstone (B4:63).

### 3.12 Přetížení a selhání — PE-020

- Přetížení musí být kontrakt první třídy, ne implementační detail. Otevřené otázky: rozpočet ostrova, environment nestihne krok fyziky, ztráta koordinátoru, režim jen pro čtení, kdy smí klesnout fidelity, co zastaví simulaci a co jen degraduje prezentaci (Final §5.8, `research/gpt/final_for_orchestrator.md:753-763`).
- B1–B4 shodně uplatňují **fail-closed**: při nedostupném rozhodnutí, grantu nebo povinném vstupu se pozastaví závislé commity a nezávislé operace pokračují (B1:41, B2:50-52, B3:29, B3:37, B4:41). Politiku degradace žádný blokátor nedefinuje. PE-020 zůstává výzkumem.

## 4. Registr PE-001..020

Stavy: **Accepted-conditional** = Final §7 „Conditional“, tedy směr přijatý jako základ za podmínek ve sloupci. Přijetí ostatních ADR čeká na uživatele (přijaté: 001, 002, 008, 010, 013, 016; rozsah v DECISION_LOG) (Final §2, `research/gpt/final_for_orchestrator.md:142`; §10, `:960-961`). **Needs research** = kontrakt chybí nebo existuje jen jako neověřený kandidát. **Rejected** žádné PE nemá. Zamítnuté varianty jsou v §4.1. Zdroj stavu: Final §7, `research/gpt/final_for_orchestrator.md:802-826`.

| PE | Rozhodnutí | Doporučení (Final §7) | Stav | Podmínka / kandidátní kontrakt | Zdroj |
| --- | --- | --- | --- | --- | --- |
| PE-001 | Kanonická časová osa | Jedna logická osa na větev | Accepted-conditional | USER-002 rozhodnuto D-015, D-016 (rychlost na větev 1×) | Final:807, §2.1 `:143-162`; §3.1 zde |
| PE-002 | Reprezentace času | `i128 WorldInstant` | Accepted-conditional | OQ-04 a R1 rozhodnuty D-021 (vektory ERFA splněny WI-026, D-042); zbývá přetečení a wire kód | Final:808, `:427-431`; UD:16, :81-86 |
| PE-003 | Regionální postup | Nezávislé potvrzené watermarky | Accepted-conditional | Definice `W` podle B3:16, monotonie podle B2:25 | Final:809, `:148-151` |
| PE-004 | Prostorové souřadnice | Hierarchie frame/cell/local | Accepted-conditional | OQ-05 velikost buňky (validační parametr) | Final:810, `:432-446`; UD:210 |
| PE-005 | Gravitace | Specializovaní provideři, jednotné skládání | Accepted-conditional | USER-008; znaménkové konvence C-07 | Final:811, `:165-189`, `:579-585` |
| PE-006 | Fyzikální autorita | Nezávislá autorita ostrova | Accepted-conditional | Protokol kontaktu (PE-017) a migrace; rozpor R3 | Final:812, `:190-221` |
| PE-007 | Identita entity | Trvalá, nezávislá na reprezentaci | Accepted-conditional | Formát ID a jedinečnost napříč větvemi (B4:60) | Final:813, `:224-240`, `:726-738` |
| PE-008 | Stav entity | Verzovaný, komponentově vlastněný | Accepted-conditional | Komponentová autorita, INT-06 (B4:18-19) | Final:814, `:241-256` |
| PE-009 | Plánovač | Hierarchický multirate | Accepted-conditional | USER-003 rozhodnuto D-016 (strop 1×), INT-10 vynucení limitů domén | Final:815, `:293-327` |
| PE-010 | Determinismus | Tříúrovňový kontrakt D1–D3 | Accepted-conditional | OQ-32 rozdělení D2/D3; recovery kontrakt | Final:816, `:330-361`; UD:146-151 |
| PE-011 | Mutace | Journal + aktivace podle závislostí | Accepted-conditional | Kandidát B3, validace V4 | Final:817, `:259-290`; B3 |
| PE-012 | Distribuovaná migrace | Oddělené přenosy regionu, entity a domény | Accepted-conditional | Atomický přenos ostrova (C-05), převod nezávislý na backendu (INT-11) | Final:818, `:482-493`; B1:19, B1:40 |
| PE-013 | Obnova | Konzistentní kauzální řez | Needs research | Kandidát B2, validace V5 neprovedena; USER-009 rozhodnuto D-022 | Final:819, `:506-520`; B2 |
| PE-014 | Fidelity | Doménové přechody se zachováním veličin | Accepted-conditional | Kontrakty vazby mezi modely (Final §5.3); kandidát B4 | Final:820, `:364-407`, `:680-698` |
| PE-015 | Replikace | Autoritativní snapshoty s časem a revizí | Accepted-conditional | USER-010 | Final:821, `:521-530` |
| PE-016 | Vazba na prostředí | Verzované časové vzorky | Accepted-conditional | USER-006, USER-007, OQ-18, INT-09 | Final:822, `:458-481` |
| PE-017 | Interakce mezi ostrovy | Explicitní protokol autority interakce | Needs research | Kandidát B1, validace V3 neprovedena | Final:823, `:637-659`; B1 |
| PE-018 | Mezidoménové transakce | Explicitní transakce/sága | Needs research | Kandidát B4, USER-004 (D-023) a USER-005 (D-024) | Final:824, `:713-725`; B4:45-56 |
| PE-019 | Větvení | Identita, historie a replay podle větve | Needs research | `ForkRecord` (§3.10), merge a povýšení otevřené | Final:825, `:699-712`; B2:56; B4:65-70 |
| PE-020 | Přetížení | Explicitní politika degradace a selhání | Needs research | Žádný kandidátní kontrakt | Final:826, `:753-763` |

**Doporučení pro uživatele:** PE-013, PE-017 a PE-018 převést na Accepted-conditional až po projití hlavních validačních bran kandidátních kontraktů (B2 V5, B1 V3, B4 V4/V6). Final podmiňuje formální baseline rozhodnutími a validačními kritérii u kritických rozporů (`research/gpt/final_for_orchestrator.md:986-988`). Změna stavu PE je rozhodnutí uživatele.

### 4.1 Zamítnuté varianty (Rejected)

| Varianta | Důvod | Zdroj |
| --- | --- | --- |
| Nezávislé časové souřadnice ostrova | Interakce ostrovů by nešlo konzistentně interpretovat | Final `:153-162`, `:214-217` |
| Univerzální exekuční tick (globální pevná frekvence) | Neslučitelné s adaptivní orbitální integrací, pomalým prostředím a událostním gameplayem | Final `:298-304`, `:327` |
| Globální skalární `world_revision` jako verze veškerého stavu | Regiony commitují nezávisle | Final `:503-505` |
| Jedna generická operace „migrace“ | Region, entita a doména mají odlišné podmínky | Final `:489` |
| Zdánlivé síly jako environmentální gravitační provideři | Dvojí aplikace v rotujícím rámci | Final `:179-183` |
| Region jako náhrada fyzikální autority, ostrov jako náhrada prostorového dělení | Odlišné struktury | Final `:125-127` |
| Jedna univerzální globální bariéra dokončení mutace | Aktivace podle závislostí | Final `:288-290` |
| Unity jako autorita trvalého stavu | Klient je prezentace | Final `:521-526` |

## 5. Kritické rozpory C-01..C-09

Význam C-ID odpovídá registru, který Final §4 přebírá (`research/gpt/final_for_orchestrator.md:532-535`). Kolize jmenného prostoru s GPT dokumenty je v §8 R5.

| ID | Téma | Rozhodnutí v baseline | Zbývá | Zdroj |
| --- | --- | --- | --- | --- |
| C-01 | Epochy vlastnictví | **Rozhodnuto (podmíněně):** regionální `owner_epoch`, grant ostrova jako jednotka převodu, `entity_generation`, každé samostatné pole (§2.1 bod 3) | Validace tokenů a atomický převod; ověřit B1 V3 + B2 V5 | Final `:539-545`; B1:15; B4:19 |
| C-02 | Reprezentace kanonického času | **Rozhodnuto (D-021, D-042):** `i128 WorldInstant`, epocha J2000 TT, kvantum `q = 1/(1,44 × 10⁹) s`, kompaktní relativní kód na drátě | Vektory ERFA + přestupné sekundy splněny (WI-026); zbývá přetečení a wire kód, SPICE/JPL odloženo (D-039) | Final `:547-553`; UD:16, :81-86 |
| C-03 | Pravidla rychlosti času (téma podle rejstříku; Final §4 jej neuvádí) | **Rozhodnuto (D-015, D-016, D-029):** čas serveru 1:1, jedna rychlost na větev (strop = 1×, bez manipulace a bublin ve What If), domény deklarují limit, plánovač vynucuje | Otevřené: reakce na přetížení při 1× (PE-020); Zonio lab realita 1 mimo What If | Final `:318-325`, `:606`, `:832-833`; UD:10, :23-30, :90-95, :220-225 |
| C-04 | Sémantika revizí | **Rozhodnuto (podmíněně):** regionální prefixy + revize subsystémů, `RevisionVector`, žádný globální skalár; výklad `WorldRevision` podle B3:22 | Formální protokol kompatibility revizí: kandidát B3, validace V4 | Final `:555-561`, `:494-505`; B3:14, B3:22 |
| C-05 | Sémantika migrace | **Rozhodnuto (podmíněně):** tři protokoly `RegionHandoff`, `EntityTransfer`, `DomainHandoff` | Atomický přenos ostrova a závislého stavu přes regiony (B1:40, B4:89) | Final `:563-569`, `:482-489`; B1:45 |
| C-06 | Kolize přes hranici regionů | **Rozhodnuto (podmíněně):** lokální halo + explicitní swept dotaz; čas, souběh a pozdní informace řeší protokol B1 | Pokrytí při měnících se trajektoriích, velikost halo, výkon CCD: měření | Final `:571-577`; B1:29-31, B1:63 |
| C-07 | Vlastnictví neinerciálních zrychlení | **Rozhodnuto (podmíněně):** Spatial Runtime dodá kinematiku rámce, Physics aplikuje korekce právě jednou | Znaménkové konvence a validace transformací (V2) | Final `:579-585`, `:177-187` |
| C-08 | Fidelity (téma podle rejstříku; Final §4 jej neuvádí) | **Rozhodnuto (podmíněně):** `FidelityLevel = (SimTier, ModelVariant)` + oddělené LOD, tier, varianta, doména; `FidelitySpec` jako verzovaný profil | Kontrakty vazby mezi modely (Final §5.3), OQ-18 | Final `:380-390`, `:680-698`; B4:20, B4:88 |
| C-09 | Distribuovaná obnova | **Směr rozhodnut; USER-009 rozhodnuto (D-022):** hybridní checkpoint + replay, nulová ztráta potvrzených transakcí, fyzika na poslední kauzální řez + replay; konstrukce řezu = kandidát B2 | Ověření B2 V5 a změření velikosti okna ztráty fyzického stavu | Final `:587-593`; B2:30-52; UD:17, :46-51 |

## 6. Integrační rozpory INT-01..12

| ID | Závažnost | Rozhodnutí v baseline | Stav | Zdroj |
| --- | --- | --- | --- | --- |
| INT-01 | Critical | Ostrov = posloupnost kroků na ose větve; synchronizují se jen kauzálně závislé ostrovy | Rozhodnuto (podmíněně); rychlost větve a strop = 1× (D-016, USER-002); chování ostrova, který 1× nestíhá, je otevřené (PE-020) | Final `:597`, `:153-162`; B1:9, B1:60 |
| INT-02 | Critical | Grant ostrova oddělený od regionálního `owner_epoch`; regionální vlastník nemůže potvrdit fyzikální účinek za ostrov | Kandidát B1; hranice region/ostrov je rozpor R3 | Final `:598`; B1:23 |
| INT-03 | Critical | Commit → příprava → aktivace na `T`, bariéra podle závislostí operace | Kandidát B3, validace V4 | Final `:599`, `:610-631`; B3:24-37 |
| INT-04 | High | D1/D2/D3 po doménách; závazné diskrétní výstupy ze záznamu | Rozhodnuto (podmíněně); rozdělení domén **čeká na uživatele (OQ-32)**, bázový sektor D3 rozhodnut (D-033) | Final `:600`, `:333-351`; B2:28 |
| INT-05 | High | Adaptér s bilancí, reziduem a mezí; překročení zamítne kandidáta | Kandidát B4, validace V6; seznam veličin OQ-18 | Final `:601`; B4:26-28 |
| INT-06 | High | `StateKey` na komponentu, `WriteAuthority` na rozsah | Kandidát B4; rozpor R3 (GPT-04 §J3) | Final `:602`, `:241-256`; B4:17-19 |
| INT-07 | High | Obnova pokračuje ve stejné historii, fork z ověřeného řezu rodiče, `ForkRecord` (§3.10) | Kandidát B2/B4; merge a povýšení otevřené | Final `:603`; B2:54-56; B4:65-70 |
| INT-08 | Critical | Rezervace, kanonická volba solveru, jeden `ImpactRecord` | Kandidát B1, validace V3 | Final `:604`, `:637-659`; B1:27-33 |
| INT-09 | High | Vzorky s časovou platností a revizí; chybějící vzorek odloží krok nebo použije předem povolený profil s doloženou chybou | Kandidát B3/B4; zpětná vazba **čeká na uživatele (USER-007)** | Final `:605`; B3:26; B4:42 |
| INT-10 | High | Doména deklaruje maximální krok a omezení, plánovač vynucuje | Rozhodnuto (podmíněně); strop = 1× (D-016, USER-003); chování ostrova, který 1× nestíhá, je otevřené (PE-020) | Final `:606`, `:318-325` |
| INT-11 | High | Převodní schéma nezávislé na backendu + verzovaný doplněk adaptéru; bez ověřeného převodu se nepřepne | Kandidát B1; seznam interních údajů solveru: měření | Final `:607`; B1:19, B1:40, B1:62 |
| INT-12 | High | Začít vodní bilancí prokazatelně dotčené oblasti s okrajovými toky; přenosy se stabilní identitou | Kandidát B3/B4; tolerance a model neměřeny | Final `:608`; B3:44, B3:59; B4:43 |

## 7. Rozpory mezi blokátory a jejich řešení [WI-006]

| # | Rozpor | Řešení v baseline | Dotčené |
| --- | --- | --- | --- |
| K1 | Původně `StreamKey` měl v B2 tvar `(HistoryKey, AuthorityKind, AuthorityId, Generation)` (B2:15), v B3 `(BranchKey, region_id)` | Platí B2; sjednoceno ve WI-023 (B3:13, B3:17: `AuthorityKind = Region` s `Generation`) | B2, B3 |
| K2 | Původně `HistoryKey (WorldId, BranchId)` (B2:15) vs `BranchKey (world_id, timeline_id)` | Jeden klíč, jméno `HistoryKey`, `timeline_id ≡ BranchId`; sjednoceno ve WI-023 (B3:13) | B2, B3, B4 |
| K3 | Generace ostrova: `island_generation` (B1:15), původně `islandExecutionGeneration` v B4, obecně `Generation` (B2:15) | Jeden údaj, jméno z B1; sjednoceno ve WI-023 (B4:19 používá `island_generation`) | B1, B2, B4 |
| K4 | Fork popsán dvakrát: B2:56 a B4:67 | Sjednocený `ForkRecord` (§3.10) | B2, B4 |
| K5 | Autorita interakce: B1 vybírá solver ostrova (B1:30), B4 `InteractionSpec.resultOwner` (B4:22) | Pro samostatné ostrovy je `resultOwner` solver vybraný podle B1. B4 to sám uvádí jako závislost (B4:41) | B1, B4 |
| K6 | Rozhodovací záznamy mají v každém blokátoru vlastní typ | Všechny jsou druhy `CommitRecord` z B2 (§2.1 bod 5) | B1–B4 |
| K7 | Hranice účinnosti: B3 `t < T` starý / `t ≥ T` nový (B3:28), B1 dvě verze na tomtéž okamžiku (B1:24), B4 zdroj publikuje před a cíl od hranice (B4:36) | Slučitelné. Platí pravidlo §3.1 (polootevřený interval a uspořádání verzí uvnitř okamžiku) | B1, B3, B4 |
| K8 | Blokátory odkazovaly na OQ, které UD vypustil (UD:211): B1:82 (OQ-22, 23, 25, 29, 31), B2:74 a B2:93 (OQ-10, 11, 22, 23), B4:113-126 (OQ-09, 10, 11, 17, 20–23, 25–29, 31) | Baseline je nepřebírá; uklizeno ve WI-023 | B1, B2, B4 |
| K9 | Pořadí kroků fencingu: GPT-07 §F.10 vs §D.6 vs GPT-01 §F.10 (B2:72) | Baseline požaduje účinný fencing při commitu i publikaci před povolením nových zápisů (B2:72). Přesný atomický protokol zůstává otevřený | B2 |

Řešení K1–K7 jsou pojmenovací a strukturální sjednocení bez změny chování blokátorů. Chování B1–B4 se nemění.

## 8. Rozpory uvnitř `research/gpt` (obě citace) — doplněk R8 na konci souboru

| # | Rozpor | Citace A | Citace B | Stav |
| --- | --- | --- | --- | --- |
| R1 | Kvantum kanonického času: `1/(1,44 × 10⁹) s` od J2000 TT vs signed i128 nanosekundy; GPT-06 formát nechává otevřený | Final §3.1, `research/gpt/final_for_orchestrator.md:427-429` | GPT-01 §F.2 a §J.6, `research/gpt/gpt01.md:691`, `:1385-1393`; GPT-06 §J.1, `research/gpt/gpt06.md:1407-1413` | Uzavřeno podmíněně (D-021, V1): J2000 TT a `q = 1/(1,44 × 10⁹) s`; nanosekundy zamítnuty (UD:16) |
| R2 | Ostrov má „vlastní committed simulation timeline“ vs jen lokální posloupnost kroků na sdílené ose | GPT-03 §A pravidlo 7, `research/gpt/gpt03.md:61`; §J.4, `:903-914` | Final §2.1 a §2.3, `research/gpt/final_for_orchestrator.md:153-162`, `:214-217` | Baseline drží Final (zamítnutá varianta §4.1); vyjednání time scale: rychlost větve je 1× (D-016), co s ostrovem, který ji nestíhá, zůstává otevřené (PE-020, B1:60) |
| R3 | Autorita integrovaného fyzikálního stavu: vlastník regionu vs vlastník fyzikálního ostrova přes regiony | GPT-04 §J3, `research/gpt/gpt04.md:1450-1458` | Final §2.3, `research/gpt/final_for_orchestrator.md:204-221` | Baseline drží Final a B1/B4:89 (grant na ostrov, regionální fencing tam, kde je předepsán); hranici ověří B1 V3 |
| R4 | Revize světa: `WorldRevision` v rozsahu světa/větve vs žádný univerzální skalár | GPT-04 §F12, `research/gpt/gpt04.md:992-1030`; GPT-05 §F9 „exact world revision“, `research/gpt/gpt05.md:744-758` | Final §3.5, `research/gpt/final_for_orchestrator.md:494-505`; GPT-05 §F6, `research/gpt/gpt05.md:630-702` | Výklad B3:22: strukturální složka `RevisionVector` |
| R5 | Jmenný prostor C-ID: Final §4 přebírá registr C-01..C-09 (C-01 epochy, C-02 čas, …). GPT dokumenty používají C-0N jako číslo vlastního přiděleného problému a GPT-04 má vlastní C-01..C-08 | Final §4, `research/gpt/final_for_orchestrator.md:532-593` | `research/gpt/gpt02.md:31` (C-02 = gravitace), `research/gpt/gpt03.md:14` (C-03 = regiony vs ostrovy), `research/gpt/gpt04.md:15`, `:206-293`, `research/gpt/gpt05.md:17`, `research/gpt/gpt07.md:13`, `research/gpt/gpt08.md:22` (C-08 = fidelity) | Baseline používá význam podle Final §4; odkazy na GPT uvádějí ID i téma (jako B4:91) |
| R6 | Skalární pole v kontraktu plánovače: `fidelityLevel: number`, `requiredRevision: number` vs dvojice `(SimTier, ModelVariant)` a vektor revizí | GPT-06 §F.3, `research/gpt/gpt06.md:684-700` | Final §2.8, `research/gpt/final_for_orchestrator.md:383`; §3.5, `:497-503` | Baseline: pole plánovače odkazují na `FidelitySpec` a na složku `RevisionVector` vstupu; skalár jen jako lokální pořadí proudu (B3:22) |
| R7 | Pořadí fencingu při migraci | GPT-07 §F.10, `research/gpt/gpt07.md:906-927`; §D.6, `:399-419` | GPT-01 §F.10, `research/gpt/gpt01.md:1023-1046` | Viz K9; otevřené |

## 9. Validační plán a benchmark brány

Přijetí architektury stojí na měřitelných invariantech, ne na sjednocené terminologii (Final §8, `research/gpt/final_for_orchestrator.md:844-847`). Žádný scénář zatím neproběhl.

| Skupina | Invarianty (Final §8) | Hlavní brána kandidátního kontraktu |
| --- | --- | --- |
| V1 Čas | Společná reprezentace, nezávislý postup, kauzální pořadí, ostrov bez vlastní osy, warp neruší lease (ve What If vyloučeno, D-029) (`:848-853`) | B1:89, B2:101, B3:84, B4:134 |
| V2 Prostor | Převody rámců v toleranci, korekce rotace právě jednou, bez skoku na hranici buněk, gravitace bez duplicity a výpadku (`:854-858`) | B1:90, B2:102, B3:85, B4:135 |
| V3 Autorita | Jeden integrátor ostrova, bez duplicitní autority, zachovaný stav solveru, jeden výsledek kolize nezávislý na umístění (`:859-864`) | **B1:88 (hlavní)**, B2:103, B3:86, B4:136 |
| V4 Mutace | Neměnná identita a revize, bez přepsání novější revize, aktivace jen v povoleném okamžiku, nezávislá obnova projekcí, bez starého collideru po bariéře (`:865-870`) | **B3:87 (hlavní)**, B1:91, B2:104, B4:137 |
| V5 Determinismus a obnova | Stabilní pořadí, replay podle garancí, kauzálně konzistentní obnova, bez commitu staré epochy, replay větve nemění rodiče (`:871-876`) | **B2:105 (hlavní)**, B1:92, B3:88, B4:138 |
| V6 Fidelity | Zachované veličiny, chyby v mezích, bez dvou autorit, nezávislé přechody, při selhání platná reprezentace (`:877-882`) | **B4:139 (hlavní)**, B1:93, B2:106, B3:89 |
| V7 Prostředí | Voda a hmota v tolerancích, explicitní platnost vzorků, konzistence na hranicích, invalidace projekcí terénem (`:883-887`) | B1:94, B2:107, B3:90, B4:140 |
| V8 Klient | Unity necommituje, predikce respektuje verze, floating origin nekazí historii, rychlost renderu nemění výsledek (`:888-892`) | B1:95, B2:108, B3:91, B4:141 |

**Benchmark brány** (Final §8, `research/gpt/final_for_orchestrator.md:893-905`). Všechny hodnoty v podkladech zůstávají cíli, dokud se nezměří.

| Oblast | Požadované měření | Stav |
| --- | --- | --- |
| Physics | Velikost ostrova, propustnost solveru, složitost kontaktů | nezměřeno |
| Distribution | Latence synchronizace hranic | nezměřeno |
| Ownership | Obnova lease a režie migrace | nezměřeno |
| Scheduler | Režie plánování při heterogenních frekvencích | nezměřeno |
| Environment | Cena vzorkování a latence projekcí | nezměřeno |
| Persistence | Commit journalu a propustnost obnovy | nezměřeno |
| Fidelity | Cena přechodu a numerická chyba | nezměřeno |
| Networking | Šířka pásma, frekvence snapshotů, cena reconciliace | nezměřeno |

Pořadí ověřování podle Final §10: zmrazit společné základy (čas, prostor, identita, hranice autority), potom fyzikální autorita (B1), časová konzistence a obnova (B2), mutace (B3), fidelity a vazby domén (B4). Až potom aktualizovat ADR a formálně přijmout baseline (`research/gpt/final_for_orchestrator.md:967-988`).

## 10. Rozhodnutí uživatele

Stav podle `decisions/DECISION_LOG.md`: rozhodnuto je jen to, co má `D-xxx` (D-015, D-016, D-021..D-024, D-029); ostatní položky zůstávají otevřené. Doporučení jsou převzata z Final §7.1 (`research/gpt/final_for_orchestrator.md:828-842`) a UD.

| ID | Otázka | Doporučení | Blokuje v baseline | Zdroj |
| --- | --- | --- | --- | --- |
| USER-002 / OQ-02 | Jedna rychlost času v multiplayeru? | **Rozhodnuto (D-015, D-016, D-029):** čas serveru 1:1, jedna rychlost na větev, bez bublin ve What If | Uzavřeno (manipulace jen v Zonio labu mimo What If) | UD:10, :23-30, :220-225 |
| USER-009 / OQ-15 | Přijatelná ztráta při obnově | **Rozhodnuto (D-022):** nulová ztráta potvrzených transakcí; fyzika na kauzální řez + replay | Uzavřeno; okno změří B2 V5 | UD:17, :46-51; B2:90 |
| USER-005 / OQ-08 | Stavby přes hranice regionů | **Rozhodnuto (D-024):** první verze jen stavby v jednom regionu | Uzavřeno pro v1 (víceregionální až s PE-018) | UD:19, :60-65 |
| USER-004 / OQ-07 | Kde se potvrzuje ekonomická transakce | **Rozhodnuto (D-023):** regionální žurnál; samostatná služba v1 není | Uzavřeno pro v1 (sága až při potřebě) | UD:18, :74-79; B4:106 |
| OQ-04 | Epocha a kvantum času | **Rozhodnuto (D-021):** `i128 WorldInstant`, J2000 TT, `q = 1/(1,44 × 10⁹) s` | Podmínka splněna (WI-026), zrušena D-042 | UD:16, :81-86 |
| OQ-06 | Autorita kontaktu dvou ostrovů | Otevřené: jedna autorita interakce, jeden výsledek s účinným časem | PE-006, PE-017 | UD:32-37 |
| USER-003 / OQ-03 | Strop zrychlení | **Rozhodnuto (D-016, D-029):** strop = 1× (1:1 s reálným časem, bez manipulace i v kampani) | Uzavřeno | UD:10, :90-95, :220-225 |
| USER-001 / OQ-01 | Reálné a fiktivní světy | **Rozhodnuto (D-037):** obojí, s evidencí původu | PE-004, PE-019 | UD:97-102 |
| USER-008 / OQ-14 | Detailní gravitace | Otevřené: Země, volitelně Měsíc a Mars (kdo skládá: rozhodnuto D-035, Physics) | PE-005 | UD:104-109 |
| USER-006 / OQ-12 | Věrnost meteorologie | Otevřené: výslovný cíl | PE-016 | UD:111-116 |
| USER-007 / OQ-13 | Entity mění atmosféru | Otevřené: začít jednosměrně | PE-016, INT-09 | UD:118-123 |
| USER-010 / OQ-16 | WebGL a mobil | Otevřené: rozhodnout cílové platformy | PE-015 | UD:125-130 |
| OQ-19, OQ-24, OQ-32, OQ-33, OQ-18 | Velké ostrovy, retence, D2/D3, data, zachované veličiny | Otevřené: viz UD (OQ-33: ERFA + přestupné sekundy povoleny D-036, SPICE/JPL odloženo D-039) | PE-006/020, PE-010/013, PE-010/016, PE-014/016 | UD:132-151, :160-172 |
| Větve | Operace odvozených větví | Otevřené: izolované větve; merge a povýšení později | PE-019 | UD:153-158 |

## 11. Připravenost

Hodnocení podle Final §9 (`research/gpt/final_for_orchestrator.md:907-925`): základ dobrý pro identitu světa a čas, prostor a hranici autority Unity. Podmíněně vyřešené jsou gravitace, fyzika, entity, distribuované vlastnictví, mutace a plánování. Determinismus potřebuje recovery kontrakt, fidelity vazbu mezi modely a prostředí validaci. Nedokončené jsou větvení, mezidoménové transakce a selhání a obnova. B1–B4 dodávají kandidátní kontrakty pro čtyři blokátory (`:938-957`), ale žádný z nich zatím neprošel validací. Formální baseline proto zatím **nepřijata**.

## 12. Kontrola konzistence baseline × B1–B4

Provedeno ve WI-006 (příkazy a výsledky jsou v outboxu `agent_pool/agents/claude/outbox/`):

1. **PE stavy:** každé PE-001..020 má v §4 stav z množiny {Accepted-conditional, Needs research, Rejected} a citaci Final §7. Stavy se shodují s Final:807-826 („Conditional“ → Accepted-conditional, „Needs research“ beze změny).
2. **C-01..C-09 a INT-01..12:** každý řádek §5 a §6 má rozhodnutí nebo výslovné „čeká na uživatele“ / kandidátní kontrakt s validační branou.
3. **Typy blokátorů:** každý typ z kontraktních tabulek B1:13-19, B2:13-20, B3:11-18 a B4:15-22, B4:47-51, B4:60, B4:67 je v IC s odkazem na blokátor.
4. **Nový rozpor:** baseline nemění chování žádného blokátoru. Sjednocuje pojmenování (K1–K7) a pro samostatné ostrovy přebírá volbu solveru z B1. Doporučení USER-* v §10 se shodují s B1:69-80, B2:80-91, B3:65-76 a B4:101-112 až na formulaci.
5. **Vypuštěné OQ:** baseline neobsahuje OQ-09, 10, 11, 17, 20–23, 25–29, 31 kromě výčtu v K8.
6. **Čísla:** baseline uvádí jen hodnoty ze zdrojů (`i128`, `q`, J2000 TT, `2^15 m`), všechny jako návrh.
7. **Zakázané zdroje:** kontrolní grep z briefu WI-006 (oddíl „Doplněno 2026-11-24“) nad `architecture/MASTER_BASELINE.md` a `integration/INTERFACE_CONTRACTS.md` vrací 0 řádků. Vzor se zde necituje, aby nenašel sám sebe.

## Doplněk §8: R8 — Kdo skládá gravitaci (RZ-06)

| # | Rozpor | Citace A | Citace B | Stav |
| --- | --- | --- | --- | --- |
| R8 | Kdo skládá gravitaci: Gravity Service vs Physics Runtime | Final §2.2 tabulka, `research/gpt/final_for_orchestrator.md:172` („Gravity composition — Gravity Service“) | Final §1.3 (`:113`), §3.3 (`:475`, „Physics composes and applies“); GPT-02 (`research/gpt/gpt02.md:60`, `:650`, `:754`): W02 (fyzikální runtime, `gpt02:16`) skládá | Uzavřeno D-035 (2026-11-25): skládá jen Physics (MB §1.1, MB:38; ADR-003 bod 2; `decisions/DECISION_LOG.md` D-028, RZ-06) |
