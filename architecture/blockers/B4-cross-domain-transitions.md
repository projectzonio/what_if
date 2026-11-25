# B4 — Přechody mezi doménami, transakce a větvení

**Stav: návrh WI-005 k review.** „Final“ níže znamená `research/gpt/final_for_orchestrator.md`, „GPT-04“ `research/gpt/gpt04.md` atd. Kde výzkum stanoví požadavek bez algoritmu, text uvádí návrh WI-005 s jeho zdrojovým požadavkem. Číselné tolerance, délky oken a kapacity jsou **návrh, nezměřeno** a zůstávají parametry validačního profilu. (Final §7, §8, §9.2.)

## Problém

- Přechod mezi modely mění způsob výpočtu a může ztratit detail. Událost jako náraz nebo oddělení stupně mění fyzický stav a může vytvořit objekt. Vykreslení znovu sestavuje odvozenou reprezentaci. Tyto operace potřebují samostatné události a mohou na sebe kauzálně navazovat. (`research/gpt/final_for_orchestrator.md:224-256`, `research/gpt/final_for_orchestrator.md:364-407`, `research/gpt/final_for_orchestrator.md:726-738`.)
- Dva modely mohou vedle sebe počítat, ale právě jeden smí měnit daný autoritativní stav. Interakce jejich objektů potřebuje vlastní výměnný kontrakt, například při nárazu, aerodynamice nebo přiblížení na dokování. (`research/gpt/final_for_orchestrator.md:391-405`, `research/gpt/final_for_orchestrator.md:680-698`, `research/gpt/gpt08.md:815-846`.)
- Rozdělené vlastnictví komponent dovoluje nezávislé změny. Spotřeba fyzického materiálu a inventáře přesto vyžaduje společnou sémantiku výsledku a obnovy. Stav téhož objektu může navíc existovat ve více větvích s nezávislou historií. (`research/gpt/final_for_orchestrator.md:241-256`, `research/gpt/final_for_orchestrator.md:699-738`.)

## Navržený kontrakt

### Identita, stav a autorita

| Typ | Pole a invariant | Zdroj návrhu |
| --- | --- | --- |
| `StateKey` | `WorldId, BranchId, SubjectId, ComponentId`. Subjekt je `EntityId` nebo `DomainStateId` pro pole. Děděný objekt drží stejné `EntityId`, klon a nově vzniklý objekt dostávají nové. Relace jsou typované, např. `Lineage`, `Attachment`, `Containment`. | GPT-04 §F3, §J2, §J5, GPT-08 §F3, Final §5.4 |
| `ComponentState` | `key, componentRevision, schemaVersion, validFrom, validUntil?, frameRef?, modelRef?, dependencyVector, payloadRef, provenance`. Konzistentní pohled na entitu vybírá kompatibilní revize pro daný `WorldInstant`. Chybějící povinná závislost vrací nedostupný pohled. Verze stavu, strukturální revize, pořadí replikačního streamu a epochy mají vlastní význam. | Final §2.4, §3.5, §3.7, GPT-04 §F12–F13 |
| `WriteAuthority` | `authorityScope, owner, incarnation, ownerEpoch, entityGeneration?, island_generation?, activationId, activeModel, activeFrom`. Na tentýž měnitelný rozsah a okamžik platí jediný zapisovací grant (`island_generation` podle B1:15 a MB §7 K3). Úložiště ověřuje aktuální token, očekávanou revizi a aktivní model při commitu i při publikaci autoritativních následků. Jedinečné `activationId` odliší i opětovné zapnutí stejného modelu. Zároveň se ověřuje regionální fence, pokud je pro operaci vyžadována. | Final §2.3–2.4, §3.4–3.6, §4 C-01, GPT-04 §F11, GPT-08 §F10 |
| `FidelitySpec` | `SimTier, ModelVariant` a verzovaný profil pro prostorové a environmentální rozlišení, časové a interakční schopnosti, doménu/integrátor, konfiguraci a rozpočet chyb. Vykreslovací LOD má vlastní životní cyklus. | Final §2.8, GPT-08 §C3, §F2 |
| `TransitionIntent` | `transitionId, attempt, scope, expectedVersions, expectedAuthority, effectiveInstant, sourceModel, targetModel, mappingVersion, configRef, inputRefs, sourceCheckpointRef, targetCheckpointRef?, lossManifest, conservationReport, errorReport, decisionRef?`. Rozsah zahrnuje všechny společně integrované stavy, které se při přechodu musejí změnit spolu. Časová hranice je na ose větve. Událost může vyvolat přechod, který proběhne na bariéře nebo s deklarovanou výměnou v časovém okně. | Final §2.1, §2.8, §3.4, GPT-08 §F4–F6, §F10–F11 |
| `InteractionSpec` | `interactionId, branch, participants, inputVersions, validityWindow, frame, units, exchangeSchema, interpolationPolicy, resultOwner, affectedKeys, conservationSpec, errorSpec, failurePolicy`. Výsledek má identitu a původ vstupů. Každý účastník uplatní svou část nejvýše jednou a v očekávaném pořadí. | Final §3.3, §5.3, GPT-08 §F6, §F8–F10, GPT-05 §F11 |

Fyzikální integrátor zapisuje integrovaný stav, mutace strukturální revize a herní doména svá data. Koordinátor vydává či ověřuje fencing. Příkazy mezi doménami nesou očekávané revize a deklarované závislosti. Společná operace řídí viditelnost svých efektů, přičemž účastníci zapisují pouze do svých rozsahů. (Návrh WI-005 podle Final §2.4, §3.4–3.6, §5.5 a GPT-04 §F11.)

### Zachování a chyba

Adaptér deklaruje kontrolní objem a rámec, jednotky a veličiny podle domény, například hmotnost, lineární a úhlovou hybnost, energii, vodu nebo zásobu látky. Pro každou veličinu vykáže stav před a po mapování, orientované toky přes hranici, explicitní zdroje a spotřeby, reziduum a schválenou mez. V součtu propojených objemů se párové přenosy odečtou. Ztráta detailů, rekonstrukční chyba, numerická chyba, změna modelu a fyzický zásah mají oddělené položky. Rozpočet stanoví metriku, absolutní mez, případně relativní mez a referenční měřítko. Překročení meze nebo chybějící důkaz pro povinnou veličinu zamítne kandidáta. (Návrh WI-005 podle Final §2.8, §5.3 a GPT-08 §F7–F9.)

## Protokol

### Přechod fidelity nebo fyzikální domény

1. Vlastník založí trvalý záměr a vymezí dotčený rozsah. Vybere bezpečnou hranici, připne modely a závislosti. U společného kroku ostrova převede celý závislý stav včetně kontaktů, vazeb a potřebných dat solveru, případně přechod odloží. Při současném přesunu regionu nebo entity vyžaduje společné obnovitelné rozhodnutí nebo operace bezpečně seřadí. (Návrh WI-005 podle Final §3.4, GPT-08 §F4–F6, §F10.)
2. Na konzistentním zdrojovém stavu adaptér vytvoří kandidáta bez práva zápisu. Validuje kompatibilitu, pokrytí závislostí, polohu a rychlost ve společném rámci, bilanci a informaci dostupnou pro budoucí rekonstrukci. Adaptér uvede, co nese dál, co odvodil a co odstranil. Při změně vstupních revizí během přípravy znovu pořídí a ověří kandidáta pro zvolenou hranici. (Návrh WI-005 podle Final §2.8, GPT-08 §F5–F9.)
3. Na bariéře autorita podmíněně zapíše jediné obnovitelné rozhodnutí. To současně určuje platný grant, aktivní model, výchozí revizi a dosažitelný checkpoint cíle. Před hranicí patří publikace zdroji, od hranice cíli. Zápis na základě starého grantu, modelu či verzí je zamítnut. Doručení a úklid jsou opakovatelné nad trvalým `transitionId`. In-place změna solveru stále vymění grant modelu. (Návrh WI-005 podle Final §2.8, §3.4–3.6 a GPT-08 §F5, §F10–F11.)
4. Před commitem se kandidát zahodí a případné dočasné zastavení zdroje skončí pokračováním z jeho posledního platného stavu pod aktuálním grantem. Nejasný výsledek vyžaduje nejprve čtení trvalého rozhodnutí. Po commitu se při pádu obnovuje cílový checkpoint s replayem, publikace dotčeného rozsahu může na obnovu počkat. Návrat ke starému modelu je nová řízená transformace aktuálního stavu. Stejný pokus vrací stejný výsledek, nové vstupy či hranice vyžadují nový očíslovaný pokus navázaný na původní záměr. (Návrh WI-005 podle Final §3.6, §8 V6 a GPT-08 §F5, §F10–F11.)

### Výměna mezi modely během interakce

- **Kontakt vozidel / dokování.** Na společné bariéře se zkontroluje, zda oba modely poskytnou stav, geometrii či vazby a rozpočet potřebné k bezpečné interakci. Určený vlastník interakce vypočítá jediný výsledek se sadou párových změn. Účastníci aplikují své změny z téhož rozhodnutí. Při samostatných fyzikálních ostrovech je určení vlastníka a atomická aplikace závislost na B1. Když model potřebné vstupy neumí, naplánuje se řízený přechod před kontaktem. Při nedostupné bariéře, nedostatečném pokrytí nebo překročené chybě se zadrží dotčený interakční krok do bezpečného řešení. (Návrh WI-005 podle Final §5.1, §5.3, §8 V3/V6 a GPT-08 §F6–F9.)
- **Letadlo a atmosféra.** Environment poskytne časově verzovaný vzorek s rámcem, jednotkami a nejistotou. Adaptér smí interpolovat ze schváleného intervalu s doloženou chybou. Mechanika vypočte sílu z těchto dat a fyzika ji uplatní jednou. Chybějící validní vzorek vede k odložení kroku nebo k předem povolenému profilu s doloženou chybou. Zpětný tok pro obousměrný režim by byl samostatným verzovaným vstupem a závisí na USER-007. (Návrh WI-005 podle Final §3.3, §5.3, §7.1 a GPT-08 §F8–F9.)
- **Jemná a hrubá mřížka.** Pro časové okno se označí objemy vlastněné jemným modelem, zbylé pokrytí drží hrubý model. Hrubý zdroj dodá okrajové podmínky, jemný vrátí agregované toky; trojice identita hranice, okno a položka toku umožní deduplikaci i korekci hrubého odhadu. Po dokončení okna se publikuje kompatibilní sada stavů a bilance. Při chybě se pracuje z posledního potvrzeného okna a přepočítá se stejná výměna nebo použije předem schválená bezpečná degradace. (Návrh WI-005 podle Final §5.3, §8 V7 a GPT-08 §F6, §F8–F11.)

### Transakce inventáře a fyzických zdrojů

| Typ | Pole a invariant | Zdroj návrhu |
| --- | --- | --- |
| `OperationIntent` | `opId, branch, inputFingerprint, participants, expectedVersions, effectiveInstant, causation, effects, policy`. Efekt jmenuje vlastníka, dotčený stav, množství, závislosti a klasifikaci vratnosti; opakování stejného ID s jiným obsahem je chyba. | Final §5.2, §5.5, GPT-05 §F11, §J3 |
| `PreparedEffect` | `opId, effectId, resourceKey, reservationRef, expectedVersion, authorityToken, visibilityDependency, compensationRef?`. Připravená spotřeba rezervuje dostupnou zásobu. Příjemce ji může zveřejnit po splnění deklarované podmínky commitu a aktivace. | Final §5.2, §5.5, GPT-05 §F10–F11 |
| `OperationDecision` | `opId, outcome, decisionRef, participantReceipts, completionState`. Trvalé rozhodnutí striktního commitu je jediné. Pokrok ságy se skládá z trvalých potvrzení jednotlivých kroků a kompenzací. | Final §3.6, §5.5, GPT-05 §F11, §J3 |

1. **Jedna autoritativní transakce.** Když owner obou změn a jeho journal podporují společný podmíněný zápis, autorizuje se záměr, kontrolují se očekávané revize a oba efekty vytvoří jeden trvalý výsledek. Odvozené projekce aktivuje B3 při připravenosti. (Návrh WI-005 podle Final §5.2, §5.5 a GPT-05 §F11.)
2. **Více vlastníků, přísná atomická viditelnost.** Účastníci před commitem trvale připraví rezervace a potřebné projekce, pokud je vyžaduje deklarovaná bariéra. Koordinátor poté trvale rozhodne commit nebo abort. Čtení a nové operace respektují rezervace a závislost na rozhodnutí. Při částečné aplikaci čeká publikace společného výsledku a konfliktní zápisy na dokončení. Nejasný stav koordinátora ponechá rezervaci a vyžaduje obnovu rozhodnutí; timeout účastníka sám o sobě nedovolí jednostranný abort. Změna vlastníka vyžaduje obnovu rezervace a aplikaci pod novým platným fencingem. Po commitu se nedokončené efekty opakují se stejným `effectId`. (Návrh WI-005 podle Final §3.6, §5.2, §5.5 a GPT-05 §F11, §J3.)
3. **Sága pro kompenzovatelné efekty.** Například rezervuj inventář, připrav použití materiálu, potvrď rezervaci a dokonči operaci. Každý účastník ukládá efekt a jeho potvrzení pod stabilním klíčem, externí služba musí umět opakování a zjištění výsledku. Před nevratnou fyzickou spotřebou musí být závazek vymahatelný nebo musí být k dispozici přísný transakční režim. Při částečném úspěchu se podle trvalého stavu dokončí zbývající krok nebo se provedou kompenzace v opačném pořadí. Fyzicky proběhlý děj lze napravit novou událostí s vlastní bilancí, pokud ji doména umožňuje. Chyba kompenzace drží stav `NeedsReconciliation`, blokuje konfliktní efekty a zachovává auditní stopu. (Návrh WI-005 podle Final §3.6, §5.5 a GPT-05 §F11, §J3.)
4. **Integrace s aktivací.** Strukturální commit, spotřeba a aktivace mají explicitní závislosti. Fyzikální změnu smí publikovat platný vlastník až na povolené bariéře, s požadovanými revizemi kolizních a environmentálních projekcí. Výběr ekonomického vlastníka (USER-004/OQ-07) je rozhodnut D-023 (regionální žurnál, v1 bez samostatné služby). (Návrh WI-005 podle Final §4.1 INT-03/INT-12, §5.2, §5.5, §7.1.)

### Vznik, změna a zánik entity

`LifecycleEvent` nese `eventId, branch, effectiveInstant, entityId, expectedLifecycleRevision, lineage?, initialStateRefs?, initialAuthorityRefs?, reason, dependencyVector`. Stavy `Created`, `Initializing`, `Active`, `Dormant`, `Suspended`, `Destroyed` a `Tombstoned` popisují logický životní cyklus. Vlastník alokuje identitu trvale pod klíčem vzniku. Opakování stejného eventu a položky dítěte vrací již alokované ID. Alokace ověřuje globální jedinečnost a nepřiděluje dříve použité ID. Formát a generátor ID vyžadují samostatné rozhodnutí. (Návrh WI-005 podle Final §5.6 a GPT-04 §F3–F4, §J1–J2.)

- **Vznik a staging.** Větev připraví povinné komponenty, granty, počáteční stav a typované relace. Aktivace a replikační vznik používají trvalý lifecycle event a závislosti na připravenosti. Při oddělení stupně se společně rozhodne změna rodiče a vznik dítěte s bilancí rozdělené hmotnosti a hybnosti včetně explicitních impulsů. Před commitem přetrvá zdrojový stav, po commitu se obnoví společné rozhodnutí a příslušné granty. (Návrh WI-005 podle Final §5.2, §5.6 a GPT-04 §F4, §F14, GPT-08 §F8.)
- **Uspání a zánik.** Uspaná entita drží přetrvávající stav a identitu. Při zániku se trvale zapíše koncová revize a ukončí granty pro dotčený rozsah. Replikace používá tombstone s větví, identitou, koncovou revizí a časem. Pozdní událost nese zastaralou autoritu nebo revizi a živý stav už nevytvoří. Historie smí odkazovat na tombstone. (Návrh WI-005 podle Final §3.7, §5.6 a GPT-04 §F4, §F11–F14.)

### Větvení, obnova a replay

`ForkRecord` nese `worldId, branchId, parentBranch, forkInstant, parentCutRef, journalFrontiers, dependencyVector, executionProfile, externalInputPolicy`. Fork vznikne z kauzálně platného řezu podle B2. Zdrojové checkpointy a konfigurace mohou sdílet neměnné bloky, nové zápisy používají kontext větve. Děděné entity mají vlastní lifecycle, časové řízení, revize, journal, RNG, projekce i deduplikační prostor, který navazuje na prefix řezu. Aktivní oprávnění a lease dostane větev nově; metadata rodiče v ancestry slouží replayi. (Návrh WI-005 podle Final §2.1, §3.6, §5.4, GPT-01 §D.6, GPT-04 §F14, GPT-05 §J7 a GPT-07 §F.9.)

- **Rozpracované akce.** Řez zaznamená potvrzený journal a kauzálně platné zprávy za letu. Příprava bez rozhodnutí zůstane ve větvi bez účinku a lze ji znovu vyhodnotit s místními pravidly. Pokud operace už má nevratný účinek zahrnutý v řezu, větev musí uchovat jeho odpovídající závazek i deduplikaci; kde nelze navazující stav bezpečně přenést, použije se pozdější úplný řez. Externí vstupy se připnou k záznamu nebo verzovanému datasetu. Historický replay a experimentální větev používají záznamy nebo simulované protistrany pro účinky mimo větev. (Návrh WI-005 podle Final §3.6, §5.4–5.5, §5.7, GPT-07 §F.9 a GPT-08 §F11.)
- **Obnova a publikace.** Obnova větve přehraje její potvrzená rozhodnutí ve správném pořadí a obnoví deduplikační stav i závislosti. Ztracené potvrzení neospravedlňuje nový efekt. Změna modelu při replayi vyžaduje deklarovaný nový profil nebo migraci. Zápisy a snapshoty nesou kontext větve a revize. Politika sloučení a povýšení zůstává otevřená; pokud vznikne, kandidátní změny projdou explicitní validací proti aktuálnímu cíli. (Návrh WI-005 podle Final §3.6–3.7, §5.4, §8 V5, GPT-04 §F14, GPT-07 §F.9 a GPT-08 §F11.)

## Vztah k PE-/INT-/C- ID

| ID | Pokrytí a zdroj |
| --- | --- |
| PE-014, INT-05, C-08, NC-28 | Mapování, ztráta informací, rekonstrukce, bilance a jediný commit. C-08 a NC-28 zde označují otázku fidelity; jméno C-08 má v GPT-04 odlišný význam. Final §2.8, §4.1, §7 a GPT-08 §F4–F9, §Deliverable summary, GPT-04 §C1. |
| PE-007, PE-008, INT-06, NC-34 | Trvalá identita, komponentní rozsah zápisu, samostatné revize, typované relace a lifecycle. Final §2.4, §4.1, §5.6, §7 a GPT-04 §F3–F4, §F11–F12. |
| PE-018, NC-35, OQ-07 | Transakční protokol, sága a částečné selhání. Umístění ekonomické autority (USER-004) je rozhodnuto D-023. Final §5.5, §7–7.1 a GPT-05 §F11. |
| PE-019, INT-07, NC-38 | Kauzální fork a replay s kontextem větve. B2 dodává obnovitelný řez. Final §3.6, §4.1, §5.4, §7 a GPT-07 §F.9. |
| PE-006, PE-012, PE-017, C-01, C-05 | Fencing, doménový přechod, přesun entity a handoff regionu mají odlišné podmínky. B1 dodává arbitráž mezi ostrovy. Final §3.4, §4, §5.1, §7. |
| PE-011, PE-016, INT-03, INT-09, INT-12, C-04 | B3 dodává bezpečnou strukturální aktivaci, environment poskytuje časově platné vzorky a bilanci ovlivněných toků. Final §3.3, §3.5, §4–4.1, §5.2–5.3, §7. |

### Rozpory a rozdílná zobecnění ve zdrojích

| Zdroje | Dopad na návrh |
| --- | --- |
| GPT-04 §F12, `research/gpt/gpt04.md:998-1028`, navrhuje branch/world-scoped `WorldRevision` pro mutace. Final §3.5 a §4 C-04, `research/gpt/final_for_orchestrator.md:494-505` a `research/gpt/final_for_orchestrator.md:555-561`, upřednostňuje revize regionu a subsystému před univerzální skalární revizí. | Publikace B4 používá vektor relevantních závislostí. Případný index mutací větve zůstává samostatným rozhraním k dořešení. |
| GPT-04 §F10 a GPT-08 §F2, `research/gpt/gpt04.md:925-950` a `research/gpt/gpt08.md:658-679`, popisují fidelity různou granularitou. Final §2.8, `research/gpt/final_for_orchestrator.md:380-390`, integruje dvojici `SimTier, ModelVariant` a rozlišuje další osy. | Dvojice patří do verzovaného profilu. Význam tieru je doménový, včetně pravidel pro dormanci. Překlad mezi tierem a profilem je odpovědnost adaptéru. |
| GPT-04 §F11/§J3, `research/gpt/gpt04.md:954-990` a `research/gpt/gpt04.md:1450-1458`, klade důraz na regionálního vlastníka integrovaného stavu. Final §2.3–2.4, `research/gpt/final_for_orchestrator.md:205-217` a `research/gpt/final_for_orchestrator.md:241-256`, přiděluje integraci ostrovu a komponentám samostatné rozsahy. | Návrh váže integrační grant na ostrov a používá regionální fencing tam, kde je předepsán. Atomický převod přes regiony a pravidla tokenů se ověří společně s B1 a B2. |
| GPT-04 §F14, `research/gpt/gpt04.md:1100-1108`, doporučuje copy-on-write či neměnné checkpointy. GPT-05 §J7, `research/gpt/gpt05.md:1153-1160`, specificky nechává otevřené sdílení checkpointů odvozených projekcí po mutaci. | Sdílení kandidátů omezuje návrh na neměnné bloky, které splňují revizní a modelové závislosti. Pravidla, kdy stačí sdílení jednotlivé projekce, zůstávají otevřená. |
| GPT-04 §C1 používá C-08 pro revize, `research/gpt/gpt04.md:285-293`. GPT-08 používá C-08 pro fidelity, `research/gpt/gpt08.md:1576-1582`. | Reference používají současně ID a název tématu. Revize v B4 odkazují na Final C-04. (Final §4 C-04.) |

## Co zůstává otevřené

Výběr protokolu, který umí atomicky publikovat grant a odkaz na checkpoint, forma přenosu připravených rezervací, seznam veličin a metrik podle domény, politika přechodů při souběhu, formát identit a kompatibilita odvozených checkpointů vyžadují integraci s B1–B3 a schválení baseline. Volby sloučení nebo povýšení větve a skutečných externích vstupů zůstávají otevřené. (Final §3.4–3.6, §5.3–5.7, §9.2, GPT-04 §J1, GPT-05 §J3, §J7 a GPT-08 §J.)

### Rozhodnutí uživatele

Rozhodnuté položky nesou D-xxx (USER-001 = D-037, USER-002, 003, 004, 005, 009); otevřené zůstávají USER-006, 007, 008, 010. USER ID jsou ze seznamu Final §7.1. OQ ID propojují rejstřík s příslušným tématem; obsah doporučení vychází z citovaných GPT zdrojů. (Final §7.1.)

| Rozhodnutí | Doporučení k potvrzení | Zdroj |
| --- | --- | --- |
| USER-001 / OQ-01 · Reálné a fiktivní světy | Podporovat obojí a evidovat původ modelu a dat pro replay. | Final §5.7, §7.1 |
| USER-002 / OQ-02 · Multiplayerový čas | **Rozhodnuto (D-015, D-016):** čas serveru 1:1, jedna rychlost. Původní doporučení: Jedna globální rychlost na větev, samostatné řízení experimentální větve. | Final §2.1, §7.1, GPT-01 §D.6 |
| USER-003 / OQ-03 · Maximální warp | **Rozhodnuto (D-016):** strop 1×. Původní doporučení: Stanovit cíl po síťovém testu a ověření limitů domén. | Final §4.1 INT-10, §7.1 |
| USER-004 / OQ-07 · Autorita ekonomiky | **Rozhodnuto (D-023):** regionální žurnál. Původní doporučení: Regionální journal pro místní transakce, pokud splní požadavky ekonomiky. Pro případ externí služby vyžadovat rezervaci, idempotenci, dohledatelný výsledek a kompenzaci. | Final §5.5, §7.1, GPT-05 §F11 |
| USER-005 / OQ-08 · Přeshraniční stavby | **Rozhodnuto (D-024):** v1 jen stavby v jednom regionu. Původní doporučení: Zpočátku je omezit a rozšířit po ověření transakce a bariéry aktivace. | Final §5.2, §7.1, GPT-05 §F11 |
| USER-006 / OQ-12 · Meteorologie | Vybrat cílovou věrnost a od ní odvodit požadované obousměrné toky a rozpočty chyb. | Final §5.3, §7.1, GPT-08 §F8–F9, §J3 |
| USER-007 / OQ-13 · Změny atmosféry entitami | Začít jednosměrným vzorkováním. Obousměrnost vyžaduje rozhraní toku a bilanci. | Final §3.3, §5.3, §7.1, GPT-08 §F8 |
| USER-008 / OQ-14 · Detail gravitace | Detail pro Zemi, volitelně pro Měsíc a Mars. Další tělesa zjednodušeně s deklarovanou mezí. | Final §2.2, §7.1, §8 V2 |
| USER-009 / OQ-15 · Ztráta při obnově | **Rozhodnuto (D-022):** potvrzené transakce bez ztráty, fyzika na kauzální řez + replay. Původní doporučení: Rozhodnout zvlášť pro potvrzené transakce a spojitý běh. Pro potvrzenou transakci požadovat obnovitelné rozhodnutí i deduplikační stav. | Final §3.6, §7.1, GPT-05 §F11 |
| USER-010 / OQ-16 · Klientské platformy | Rozhodnout o WebGL a mobilu podle cílových klientů. Ověřit kompatibilitu verzování a reconciliace. | Final §3.7, §7.1, §8 V8 |
| Validační parametr · Referenční předání postavy a nástup (UD:211) | Vybrat scénář a explicitně stanovit, zda je nástup fyzická výměna nebo řízené připojení. Pro fyzickou výměnu požadovat bilanci. | Final §5.3, §5.6, GPT-04 §J2, GPT-08 §F8 |
| OQ-18 · První domény a tvrdost konzervace (první domény jako validační parametr, UD:211) | Začít s adaptéry, které mají ověřitelné vstupy a rozpočty. Pro vodu a hmotnost požadovat deklarovanou validační mez; nevyhovující přechod ponechá platný model. | Final §8 V6–V7, GPT-08 §F8–F9, §I3 |
| OQ-24, OQ-32 · Obnova, retence, kauzalita a replay (ztráta žurnálu a kauzální bariéry jako validační parametry, UD:211) | Vyžadovat obnovitelnost potvrzených efektů, držet záznamy po dobu potřebnou k obnově a deduplikaci, omezit šíření operace při nedostupné příčině a určit úroveň determinismu po doménách. Hodnoty a časové limity stanovit podle validačních scénářů. | Final §2.7, §3.6, §8 V5, GPT-05 §F11, GPT-07 §F.9 |
| OQ-33 · Datové zdroje a licence | Volit data po stanovení cíle meteorologie, zaznamenat verzi a licenci. | Final §5.7, §7.1 |
| Sloučení a povýšení větve, vnější účinky větve | Pro první validaci použít izolované experimentální větve; před podporou sloučení a povýšení vyžadovat vlastní pravidla konfliktů, závislostí a oprávnění. | Final §5.4, GPT-04 §F14, GPT-07 §F.9 |

Související rozhodnutí jsou mimo vlastnictví B4. Doporučení pro jejich integraci s B4:

| Téma / OQ | Doporučení k potvrzení a zdroj |
| --- | --- |
| OQ-04, OQ-05, časové konverze, SPICE, rotace a slapy (UD:211) | Pro rozhraní připnout kanonický čas (epocha a kvantum rozhodnuty podmíněně D-021 pro V1), rámec a revizi transformace včetně modelu rotace. Parametry mřížky (OQ-05), časové konverze, použití SPICE, rotace a model slapů zůstávají validační parametry pro trajektorie. Final §2.1–2.2, §3.1–3.3, §5.7, §8 V1–V2. |
| OQ-06, OQ-19, koordinátor a rozhraní solveru (UD:211) | Oddělit regionální epochu, převod entity a exekuci ostrova. Výběr koordinátoru, hranice ostrova a rozhraní solveru doložit testy změny vlastníka a obnovy závislého stavu. Final §2.3, §3.4, §4 C-01/C-05, §5.1, §8 V3. |
| Kolizní projekce a klientská predikce (validační parametry, UD:211) | Při nedostupné povinné kolizní projekci odložit interakci. Fyziku klientské predikce volit podle testu korekcí verzovaných snapshotů. Final §3.7, §5.2, §8 V4/V8. |
| Mez kroku domény (OQ-30, UD:209; k USER-003 viz D-016) a optimistické plánování (validační parametr, UD:211) | Začít s lokálními potvrzenými bariérami na společné časové ose a vynutit bezpečný postup podle limitu domény. Optimistické plánování posoudit podle měření obnovy. Final §2.1, §2.6, §4.1 INT-10, §8 V1/V5. |

## Validační kritéria V1–V8

Níže jsou návrhy testovacích orákul. V6 je přímá brána WI-005. Ostatní skupiny pokrývají integrační scénáře B4. Výsledky, výkonnost a tolerance jsou **návrh, nezměřeno**. (Final §8, GPT-08 §I1–I7.)

| Skupina | Scénář a pozorovatelný výsledek | Zdroj |
| --- | --- | --- |
| V1 · Čas | Zpožděná zpráva nebo změna rychlosti času u bariéry. Stav a efekty zůstanou na ose správné větve a drží kauzální pořadí. Nedoručená závislost drží krok. Změna rychlosti nemění platnost wall-clock lease. | Final §2.1, §8 V1, GPT-08 §F6, §I4 |
| V2 · Prostor a fyzika | Přechod orbitálního modelu na lokální model a zpět. Porovnat polohu a rychlosti ve stejném rámci a okamžiku, deklarované chyby a příspěvky sil. Přepnutí nevytvoří umělý impuls ani duplicitní gravitaci. | Final §3.3, §5.3, §8 V2, GPT-08 §I2 |
| V3 · Autorita | Souběh handoffu a přechodu, opožděný zápis předchozího vlastníka a náraz mezi modely v různých ostrovech. Test počítá platné granty na rozsah a účinky na `interactionId`. Očekává jediný grant pro aktivní rozsah, jediný výsledek a zachovaný stav potřebný pro pokračování solveru. | Final §3.4, §5.1, §8 V3, GPT-08 §I4 |
| V4 · Mutace | Spotřeba materiálu a konstrukce s opožděnou nebo porouchanou kolizní projekcí. Změřit počet trvalých efektů na operaci a ověřit aktivní revizi kolizí před bariérou i po ní. Obnova pracuje se stejným ID, částečný výsledek se nezveřejní mimo deklarovanou politiku. | Final §5.2, §5.5, §8 V4, GPT-05 §F10–F11 |
| V5 · Obnova a větve | Vložit pád a duplicitu mezi rozhodnutí a aplikaci účinků. Fork před a po commitu, stagingu a zániku. Porovnat fronty efektů, RNG a stav journalu s profilem replaye. Ověřit zachování zdrojového prefixu, odmítnutí grantů rodiče a absenci druhého ekonomického efektu. | Final §3.6, §5.4–5.6, §8 V5, GPT-04 §F14, GPT-08 §I4–I5 |
| V6 · Fidelity | Opakovat plný, zjednodušený a dormantní model s nezávislým přechodem jiné komponenty. Zaznamenat hmotnost, hybnost a relevantní energii, kontinuitu, ztracený detail a chybu rekonstrukce. Nadlimitní kandidát nebo pád před commitem zachová zdroj; po trvalém commitu se obnoví cílový model. Během stínového běhu, závodu o commit i obnovy ověřit grant a případný pokus o duplicitní publikaci. | Final §2.8, §8 V6, GPT-04 §I6, GPT-08 §I1, §I4–I5 |
| V7 · Prostředí | Opakovat aktivaci a deaktivaci jemné mřížky, měnit terén v hraničním okně a zpozdit vzorek pro letadlo. Porovnat agregovanou vodu, hmotnost a toky, platnost vzorků a revize projekcí. Ztráta nebo duplikace toku nesmí projít bilanční kontrolou. | Final §3.3, §5.3, §8 V7, GPT-08 §I3 |
| V8 · Klient | Doručit snapshot z předchozího modelu nebo větve po aktivaci či tombstonu a posunout floating origin během predikce. Klient respektuje nástupnické revize, aktualizuje prezentaci a nemá grant k trvalým zápisům. | Final §3.7, §8 V8, GPT-04 §F13 |
