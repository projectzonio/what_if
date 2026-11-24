# B1 — Autorita interakce mezi nezávisle vlastněnými physics islands

- Ticket: WI-002 (Research, sonnet). Datum: 2026-11-24. Stav: **návrh k review**, není ADR; ADR se stává `Accepted` až po rozhodnutí uživatele (AGENTS.md, Scope).
- Pokrývá: PE-017 (final §7, ř. 823), INT-08 (final ř. 604), INT-11 (final ř. 607), C-05, C-06 (audit/CONFLICTS.md ř. 89–90); dotýká se C-01 (ř. 85), C-09.
- Konvence citací: `soubor:řádky` je číslo řádku v repu, `§` je sekce zdroje. Zdroje se čtou odzadu (AGENTS.md): final → GPT-03 → supplementy → originály → audit.
- **Čísla.** Tento dokument nezavádí žádnou číselnou hodnotu. Parametry jsou symbolické (`N_persist`, `skew_max`, `t_dwell`, …). Hodnoty ze zdrojů jsou citované jako „návrh, nezměřeno“ (zdroje je samy označují `návrh`/`odhad`). Jejich změření je benchmark gate (final §8, ř. 893–905).
- Zkratky zdrojů: **F** = `research/gpt/final_for_orchestrator.md`; **G3** = `research/gpt/gpt03.md`; **W02s/W05s/W09s** = `research/worker-0N/w0N-supplement-01.md`; **W02o/W05o/W09o** = `w0N-original.md`; **C-xx/NC-xx/OQ-xx** = `audit/CONFLICTS.md`, `audit/OPEN_QUESTIONS.md`.

---

## 1. Problém

### 1.1 Zadání blokátoru

F §5.1 (ř. 637–660): GPT-03 řeší autoritu *jednoho* spojeného islandu, ale ne střet dvou nezávisle vlastněných islandů (vlak u procesu A × náklaďák u procesu B, oba už samostatně pokročily). Otevřené otázky: (1) kdo vlastní náraz, (2) kdo určí okamžik srážky, (3) kdo commitne impuls, (4) co při neshodě na kontaktním manifoldu. Požadavek: „explicitní interaction authority mechanism s deterministickou arbitráží a časově kvalifikovaným záznamem nárazu“, **bez globální fyzikální autority** (F ř. 657–659). F §2.3 (ř. 219–221) to opakuje: single-owner pravidlo pro spojené constrainty kolize *mezi* islandy neřeší; PIAM se přijímá podmíněně a vyžaduje island-to-island kontaktní protokol a protokol migrace islandu.

### 1.2 Co zdroje už říkají

| Téma | Zdroj | Obsah |
| --- | --- | --- |
| Island = jednotka autority; jeden vlastník na committed krok | G3:30, G3:54–62 (pravidla 1–7); W02s:13–16 (D-201–D-204) | Island může přesahovat regiony, nesmí ho integrovat dva procesy. Region migrace neprenáší fyzikální autoritu (G3:57). |
| Ghost nikdy není autorita, nesmí commitnout impuls | G3:152, G3:507–518; W02s:18, W02s:128 (I-4) | Ghost slouží broadphase, kandidátům kontaktu, predikci. |
| Kontakt mezi islandy s různými vlastníky: arbitráž | G3:59, G3:559–579; W02s:19 (D-207), W02s:210–218 (§4.4) | G3: každý nový kontakt → registry vybere jednoho vlastníka, poražený island se přenese. W02s: přechodný náraz = `ImpactEvent`, trvalý kontakt = merge. |
| Detekce spekulativně, commit jediným procesem | G3:579 | „Collision detection can be performed speculatively by multiple processes. Only one process may commit the physical contact response.“ |
| Merge/split islandů | G3:549–598; W02s:136–145 (§4.1), W02s:155–164 (stavy) | Merge okamžitě, split zpožděně (W02s:17, D-205). |
| Migrace islandu na hranici ticku | G3:533–547; W02s:182–208 (§4.3); W05s:298–308 (§4.3) | Zmrazit → serializovat → atomicky epoch+1 → aktivovat. Snapshot nese manifoldy a warm-start impulsy (W02s:197, W02s:206). |
| Mezi-regionální CCD | W02s:245–254 (§4.7); W09s:292–301 (§4.8); C-06 (CONFLICTS ř. 90) | W02: CCD dělá vlastník pohybujícího se tělesa uvnitř halo. W09: swept dotaz, nejdřívější `t_hit`, deterministický tie-break. C-06 zní „doplňují se“, zapsat jako jedno pravidlo. |
| Čas | F §2.1 (ř. 143–162), F ř. 213–216; W09s:13–26 (D1–D14), W09s:187–193 | Island nemá vlastní časovou osu světa, jen exekuční posloupnost na sdílené ose. Cross-region interakce používají konzervativní synchronizaci s lookahead. Pozdní fyzikální zpráva je porušení protokolu (W09s:19, D7). |
| Tři operace nesmí splynout | F §3.4 (ř. 482–492); C-05 (CONFLICTS ř. 89) | `RegionHandoff`, `EntityTransfer`, `DomainHandoff`. Island přenáší včetně constraint manifoldů a warm-startu (F ř. 492). |
| Migrace nezávislá na solveru | F INT-11 (ř. 607); G3:874–882 (J.1) | Kontrakt nesmí záviset na interní reprezentaci backendu. W02s:312 (N-203): kontrakt migrace W09 §11.3 nemá `island_id`, `island_version`, manifoldy, warm-start. |

### 1.3 Mezery, které tento dokument zavírá

1. G3 i W02s mají *dva různé* pravidla pro výběr vlastníka a nikde není řečeno, na jakých datech se rozhodnutí dělá, aby obě strany došly ke stejnému výsledku (viz §7, rozpory R1, R2).
2. Nikdo neurčuje, **kdy** (ve `WorldInstant`) k nárazu došlo a jak se to slučuje s konzervativní synchronizací W09 (R3, R4).
3. Souběžné nárazy (jedno těleso, dva soupeři; řetěz tří islandů) nemají pravidlo pořadí nezávislé na umístění procesů; W09s `order_key` závisí na `src_region` (R5).
4. Zpožděná informace o srážce je u W09 „porušení protokolu“, u W02 „zpoždění do 1 kroku“ (R3).
5. Migrace uprostřed kontaktu: ledger rozpracovaných interakcí není součástí žádného snapshotu (INT-11, N-203).

---

## 2. Navržený kontrakt

Vše níže je **návrh** (pseudokód, nikoli existující API). Názvy polí navazují na zdroje; nová pole jsou označena.

### 2.1 Identity a časové osy (vazba na C-01, F §3.1, F §3.5)

| Pole | Význam | Zdroj |
| --- | --- | --- |
| `island_id` | stabilní identita islandu | G3:402–423; W02s:51+ |
| `owner_epoch` | fencing token vlastníka; roste při migraci a recovery | F ř. 497; W05s:151 |
| `island_generation` | mění se **jen při merge/split** (topologie); migrace ji nemění | G3:410; F §3.4 |
| `entity_generation` | +1 při `EntityTransfer` | W05s:152, W05s:304 |
| `state_version` | revize fyzikálního stavu entity | F ř. 499 |
| `WorldInstant` | jediná časová osa; **všechna časová razítka tohoto protokolu** | F ř. 158–162, F §3.1 |
| `IslandStep` | exekuční posloupnost islandu; **není** čas | F ř. 422 (tabulka kontraktu času) |

Pozn. k C-01: W02s:13, W02s:119 (I-1) chtějí `entity.owner_epoch == island_epoch`, W05s:151–153 drží epochu regionu a `entity_generation` zvlášť, F C-01 (ř. 547–553) žádá tři oddělená pole. Tento dokument používá `owner_epoch` + `island_generation` + `entity_generation` jako **provizorní** schéma; konečné rozhodnutí patří do řešení C-01 (mimo WI-002, viz §5).

### 2.2 `GhostBody` (rozšíření W02s:102–107)

```text
GhostBody {                       // read-only pohled na těleso cizího islandu
  entity_id, source_island, island_generation,          // generation je NOVÉ pole
  source_epoch, state_version,
  sample_instant: WorldInstant,
  state_6d, shape, velocity_bound,
  mass, mass_state_version,                              // NOVÉ: mass jde do arbitrážní báze
  valid_until: WorldInstant,
}
```

Ghost je zdrojem **spekulativní** detekce a nonautoritativní extrapolace (W09s:14, D2; W09s:216). Nikdy není vstupem autoritativního kontaktu (viz IA-3).

### 2.3 `ArbiterBasis` a čistá funkce arbitra

Problém (R1): W02s:215 tvrdí, že pravidlo „vlastník těžšího tělesa“ je deterministické na obou stranách, protože hmotnost znají z ghostu i z vlastních dat. To platí jen když obě strany vidí **stejnou verzi hmotnosti**. Hmotnost se může změnit (náklad, palivo) mezi vzorkem a okamžikem rozhodnutí.

Návrh: arbitr se nepočítá z „aktuálních“ dat, ale z **zmrazené báze potvrzené oběma stranami při otevření okna interakce** (§3.2):

```text
ArbiterBasis {                    // oba vlastníci ji potvrdí (ACK) před prvním autoritativním kontaktem
  pair_key: (entity_a, entity_b),                       // entity_a < entity_b
  island_a, generation_a, mass_a, mass_state_version_a,
  island_b, generation_b, mass_b, mass_state_version_b,
}

arbiter(basis) = vlastník tělesa s větší hmotností;
                 při shodě těleso s nižším entity_id                // W02s:215
```

Funkce nepoužívá zátěž, topologii sítě ani stav registru, takže nezávisí na umístění procesů (V3, F ř. 864). Pokud některá strana ACK neodešle, kontakt zůstává neautoritativní (IA-3) a okno se chová jako `BoundaryStale` (W02s:226).

### 2.4 `ContactRecord` — časově kvalifikovaný záznam nárazu

Toto je „temporally qualified impact record“ z F ř. 657. Zapisuje ho **výhradně arbitr**, do svého journalu (D1 úroveň, F ř. 336).

```text
ContactRecord {
  contact_id,                       // deterministicky z (pair_key, t_impact, feature_id): idempotence
  pair_key, basis_hash,
  arbiter_island, arbiter_generation, arbiter_epoch,
  counter_island, counter_generation, counter_epoch_seen,
  t_impact: WorldInstant,           // okamžik srážky na sdílené ose; NE IslandStep příjemce
  arbiter_island_step,              // exekuční index arbitra v okamžiku commitu (audit)
  counter_sample_instant, counter_state_version,   // z jaké verze protistrany se rozhodovalo
  contact_point, normal, feature_id,
  impulse_on_arbiter, impulse_on_counter,
  class: Transient | Persistent,    // Persistent => následuje merge (§3.5)
  status: Committed | Delivered | Applied | Superseded | Compensated | Rejected,
  model_version, solver_id,         // pro replay (F ř. 347–350)
  order_key,                        // viz §2.5
  payload_hash,                     // W09s:124
}
```

`ImpactEvent` (W02s:109–114) je **doručení** `ContactRecord` protistraně: nese `contact_id`, `arbiter_epoch`, `island_generation` obou stran, `t_impact`, `impulse_on_counter`. Dedupe podle `contact_id` (W02s:216) a podle `(src, channel, seq)` (W09s:24, D12).

### 2.5 Pořadí souběžných kontaktů nezávislé na umístění

W09s:18 (D6) a W09s:232 řadí cross-region události podle `(effective_instant, src_region, channel_seq, event_seq)`. `src_region` je ale vlastnost *umístění* (island po migraci mění region); stejný svět by při jiném rozmístění dal jiné pořadí → porušení V3 „Collision outcomes remain consistent under different process placements“ (F ř. 864).

Návrh: pořadí aplikace **fyzikální** třídy (W09s:134) je

```text
contact_order_key = (t_impact, min(entity_id), max(entity_id), feature_id)
```

Transportní `order_key` z W09 zůstává pro dedupe a logování, ale pro výsledek rozhoduje `contact_order_key`. Hlásím to jako odchylku od W09 D6 (R5), ne jako tiché přepsání.

### 2.6 `InteractionWindow` (páru, ne světa)

```text
InteractionWindow {
  pair_key, basis, state: Opening | Open | Resolving | Closed,
  earliest_contact_bound: WorldInstant,   // dolní mez z velocity_bound a vzdálenosti (W09s:166, vzorec lookahead)
  persistence_counter,                    // kroky souvislého kontaktu, srovnat s N_persist
}
```

Okno omezuje **jen dva dotčené vlastníky**: žádný z nich nesmí posunout committed watermark nad `earliest_contact_bound`, dokud arbitr nevydá `ContactRecord` nebo `NoContact(until)`. Je to přímo lookahead mechanismus W09s:161–185 (`L_AB`, `T_safe`) aplikovaný na pár, nikoli globální lockstep (W09s:16, D4; W09s:267 free-running regiony).

### 2.7 Stav migrace nezávislý na solveru (INT-11)

`IslandSnapshot` (W02s:197) se rozdělí na dvě vrstvy:

```text
IslandSnapshot {
  island_id, island_generation, owner_epoch_next, T: WorldInstant, island_version,
  // A) kanonická vrstva (povinná, nezávislá na backendu)
  members[{entity_id, state_6d, mass, inertia, shape, state_version, entity_generation}],
  edges[{class, endpoints, params}],                    // Rigid | Compliant | Contact (W02s:97–100)
  manifolds[{pair, feature_id, point, normal, accumulated_impulse}],   // kanonický tvar warm-startu
  // B) volitelný opaque blob (jen když cíl má stejný backend a verzi)
  solver_blob: Option<{backend_id, backend_version, bytes}>,
  // C) NOVÉ: ledger interakcí
  interaction_ledger: {
     open_windows[InteractionWindow + basis],
     contact_records_unacked[ContactRecord],            // vydané, ještě nepotvrzené protistranou
     applied_contact_ids[...]                           // dedupe za posledních retention (GVT, W09s:192)
  },
}
```

Pravidla: cíl s jiným backendem **zahodí blob** a warm-start obnoví z `manifolds[].accumulated_impulse`; výsledek je pak aproximace a snapshot ji musí označit (W02s:206: bez warm-startu „jen aproximace“). Jestli to šlo bez ztráty determinismu, je otevřená otázka (G3:876–881, J.1; backend W02o ještě nevybrán, G3:875). Vrstva C je nová a je tím, co v N-203 (W02s:312) chybí.

### 2.8 Invarianty

| ID | Invariant | Opora |
| --- | --- | --- |
| IA-1 | Pro dvojici `pair_key` a okamžik `t_impact` existuje nejvýše jeden `ContactRecord` (`contact_id` je deterministický). | G3:782; W02s:126–127 (I-2, I-3); F ř. 863 |
| IA-2 | Autoritativní kontakt vyhodnocuje a commituje pouze `arbiter(basis)`. Druhá strana svůj nález zahodí. | G3:579; W02s:215 |
| IA-3 | Autoritativní kontakt se nikdy nevyhodnocuje proti extrapolovanému ghostu; čeká na `T_safe`. | W09s:216 |
| IA-4 | `t_impact` je `WorldInstant` na sdílené ose; žádné časové razítko tohoto protokolu není v souřadnicích islandu. | F ř. 158–162 |
| IA-5 | Žádný vlastník neposune watermark za `earliest_contact_bound` otevřeného okna, dokud okno není uzavřeno. | W09s:169–173 |
| IA-6 | `ContactRecord` je durable (journal arbitra) dřív, než se odešle `ImpactEvent`. | W09s:311 (output commit), W09s:24 |
| IA-7 | Zpráva se starým `owner_epoch` po commitu migrace nebo se starou `island_generation` po merge/split je odmítnuta; oprava je opětovné doručení téhož `contact_id`. | W09s:18; W05s:193, W05s:306 |
| IA-8 | Island s otevřeným oknem nebo nepotvrzeným `ContactRecord` nemigruje (nejdřív dokončit nebo předat ledger, §3.6). | W02s:208 |
| IA-9 | Merge probíhá jen na hranici kroku a jen přes registry (serializace), nikdy dva soupeřící merge téhož clusteru. | G3:577; I-6 (W02s:130) |
| IA-10 | Součet hybnosti páru je zachován z `ContactRecord` (`impulse_on_arbiter + impulse_on_counter = 0` v kanonickém tvaru); odchylku způsobuje jen zpoždění aplikace, ne záznam. | W02s:216 |

---

## 3. Protokol

Role: **A** = arbitr (`arbiter(basis)`), **K** = protistrana (druhý vlastník), **R** = registry (Ownership Coordinator, W05s:310–328), **J** = journal.

### 3.1 Krok 0 — spekulativní detekce (oba)

Každý vlastník vidí cizí těleso jako `GhostBody` v halo (W02s:214, W02s:224). Broadphase vyrobí kandidátní pár. Neautoritativní: nic se nepíše, jen se zakládá okno (§3.2). Šířka halo/ghost zóny a lookahead jsou ze vzorců W09s:166 a W09s:178 (symbolicky, hodnoty nezměřeny). Tělesa nad `v_max_island` jsou balistická a jdou přes `SweptQuery` (W09s:23 D11, W09s:297–300; W02s:253). Tím je pokryto C-06: **uvnitř halo platí W02 (§4.7), mimo halo W09 (§4.8), pravidlo je jedno** (CONFLICTS ř. 90). V tomto dokumentu se swept dotaz chová jako okno s `earliest_contact_bound` odvozeným z koridoru.

### 3.2 Krok 1 — otevření okna a báze arbitra

1. Vlastník, který pár detekoval první, pošle protistraně `WindowOpen(pair_key, basis_proposed)`.
2. Druhá strana buď potvrdí (`ACK`, pokud sedí její verze hmotnosti), nebo pošle opravenou bázi. Báze se ustálí na vyšším `mass_state_version`; remíza řeší `entity_id`. Bez ACK se kontakt nesmí vyhodnotit autoritativně (IA-2, IA-3).
3. Od ACK platí IA-5: oba vlastníci mají `T_safe` omezené `earliest_contact_bound`. Pokud je omezení delší než lookahead, který by region jinak slíbil (W09s:169), příslušná strana publikuje `promised_until` se sníženou hodnotou (W09s:101).

### 3.3 Krok 2 — rozhodnutí o okamžiku srážky (A)

1. Až `T_safe(A) ≥ t_kandidát` a `ghost(K)` má `sample_instant` s `committed` watermarkem K (ne extrapolace), vyhodnotí A swept test v `[t0, t1]` a získá `t_impact` (nejdřívější `t_hit`; remíza `contact_order_key`, §2.5). Tím se W09 pravidlo „rozhoduje nejdřívější `t_hit`“ (W09s:299) prohlašuje za **pravidlo okamžiku srážky** i pro dvě nezávislé osy islandů.
2. Hermitova interpolace K mezi dvěma committed vzorky (W09s:214) je povolená, extrapolace není (IA-3).
3. A nezvyšuje `island_generation`, ani nemění vlastníky. Výsledkem je `ContactRecord(status=Committed)` zapsaný do J (IA-6).

### 3.4 Krok 3 — impuls a doručení

1. A vyřeší impuls na svých tělesech proti K jako proti kinematickému tělesu s rychlostí z ghostu v `t_impact` (W02s:216). Vlastní stranu aplikuje na svém IslandStep, který `t_impact` obsahuje (zlomkový krok, jako W09s:288 u handoffu).
2. A pošle `ImpactEvent`. K ho aplikuje na svém tělese v `t_impact` (sub-stepping na tento instant) a potvrdí `Applied(contact_id)`. Kdyby K už posunul watermark za `t_impact`, nastane §3.7 (pozdní informace).
3. Duplicita: `contact_id` už je v `applied_contact_ids` → no-op (W02s:216, W09s:24).
4. Odchylka od W02s:216 („aplikuje na začátku nejbližšího kroku“): hlásím jako R3 (viz §7). Jako **degradovaná varianta** s výslovnou chybou hybnosti lze ponechat W02 variantu (aplikace na dalším kroku K), pokud IA-5 nelze dodržet.

### 3.5 Krok 4 — přechodný vs. trvalý kontakt

- **Přechodný** (`persistence_counter < N_persist` kroků): hotovo po `Applied`. `N_persist` je v W02s:143 „odhad = 3“ (návrh, nezměřeno).
- **Trvalý** (po `N_persist` nebo nad prahem impulsu, W02s:143): `ContactRecord.class = Persistent` a A pošle `RequestIslandMerge(cluster)` do R (G3:652). R:
  1. serializuje souběžné žádosti stejného clusteru (G3:577; IA-9);
  2. vybere vítězného vlastníka: větší `cost` metrika (počet těles × iterace solveru), shoda → vyšší `owner_epoch`, pak nižší `region_id` (W02s:145). **G3:568–575** uvádí jiná kritéria (zátěž, topologie sítě, stabilita vlastnictví, délka kontaktu, trajektorie) a deterministický tie-breaker `canonical island ID`; jde o rozpor R2, ne o shodu;
  3. poražený island se přenese `EntityTransfer` (C-05: W05 fencing + commit, W02 obsah, W09 `handoff_instant`) s novým `island_generation` a `owner_epoch` (G3:564–566; W05s:298–308);
  4. po commitu merge se `ContactRecord.status = Superseded` a kontakt se řeší jako vnitřní hrana jednoho solveru.
- Nad limitem velikosti (`max_island_bodies`, W02s:241, hodnota „odhad 2 000 těles“, nezměřeno) nelze merge (W02s:218 bod 5): kontakt zůstává `Transient` s impulse exchange v každém kroku (soft coupling) a vlastníci zůstávají. Test VAL-206 (W02s:292) tento případ definuje (dva velké islandy trvale v kontaktu přes hranici), výsledek není změřen, proto je to otevřené (§6).

### 3.6 Migrace uprostřed kontaktu (INT-11)

| Situace | Pravidlo | Opora |
| --- | --- | --- |
| Okno `Opening/Open`, nebo `ContactRecord` v `Committed/Delivered` | Migrace se **odloží** (`Deferred`), dokud okno není `Closed` a záznam `Applied`. Nesmí se tím obejít `t_cooldown`/`t_dwell` (W02s:179). | IA-8; W02s:208 (merge/split ruší migraci) |
| Migrace už běží (`FROZEN`), vznikne kandidátní kontakt | Kontakt se nezaloží autoritativně; okno čeká na `ACTIVATED` nového vlastníka. Spekulativní detekce pokračuje. | W05s:269–283 (stavy); G3:546–548 |
| Nutná migrace (selhání vlastníka, lease vypršela) | Ledger (§2.7 vrstva C) se obnoví z journalu; `ContactRecord` s `status<Applied` se znovu doručí (re-emit + dedupe). | W09s:312–315, W05s:289–293 |
| Merge vyžaduje migraci poraženého islandu | Poražený island přenese svůj ledger do snapshotu; kontakty protistrany, které na něj odkazují, přepíšou `counter_island` podle nového `island_generation` | W02s:208, W02s:119 |
| Event dorazil na starého vlastníka | `FENCED` (stará epocha) → odesílatel provede nový `lookup` (W05s:193) a pošle znovu stejné `contact_id` novému vlastníkovi; platnost drží `island_generation` | IA-7 |
| `island_generation` se mezitím změnila (merge/split) | Event je neplatný; A znovu vyhodnotí pár proti nové topologii (`ContactRecord.status = Rejected`) | W02s:208 |

Přenos stavu je solver-nezávislý díky §2.7: kanonická vrstva A + ledger C jsou povinné, blob B volitelný.

### 3.7 Pozdní informace o srážce

Spouštěč: `ImpactEvent.t_impact < committed_instant(K)` (W09s:228).

| Příčina | Reakce | Opora |
| --- | --- | --- |
| Nedodržený slib lookahead / IA-5 porušena (chyba protokolu) | Třída Physical = **porušení protokolu**: alarm do auditu, K přejde do `Recovering`, nebo se interakce označí `Compensated` (W06). Tichá aplikace je zakázána. | W09s:19 (D7), W09s:134 |
| Zpožděné doručení (ghost starší než `valid_until`) | `BoundaryStale`: kontakt se nevyhodnocuje, strana zpomalí krok nebo pozdrží kontakt | W02s:226 |
| Kompenzace | `ContactRecord.status = Compensated`, aplikace na `committed+ε` s příznakem `late` je **diagnostická cesta**, ne běžný provoz; po vzniku se pár vynutí do okna s kratším krokem nebo do merge | W09s:136 (třída Gameplay), jinak **návrh** |

Politika je otevřená (W09s:381+, O-3; §6 Q3): doporučení v §6.

### 3.8 Souběžné nárazy

1. **Dva různí soupeři jednoho tělesa** (P zasáhne Q i R ve stejném `t_impact`): každý pár má vlastní `ContactRecord`; příjemce aplikuje události pořadí `contact_order_key` (§2.5). Pokud by pořadí měnilo výsledek (řetězené impulsy), prohlašuje se to za **cluster** (další bod).
2. **Cluster ≥ 3 islandů** (Q zasáhne P a R, nebo kontakty na jednom tělese ve stejném `t_impact`): protokol nemá tři soupeřící arbitry. Řídí se pravidlem „soubor souběžných kontaktů se spojitým grafem → okamžitý `RequestIslandMerge` celého clusteru“. R přidělí jednoho vlastníka a clusteru jeden nový `island_generation` (IA-9). Tím se vyhnu pořadí závislému na umístění. Je to návrh W02s:19 (D-207) rozšířený o souběh; hranice „kdy je cluster příliš velký“ je otevřená (G3:883–892, J.2).
3. **Dvě nezávislé dvojice** na stejném vlastníkovi: IslandStep vlastníka je řadí podle `contact_order_key`; nedeterminismus nevzniká, protože jde o disjunktní tělesa.
4. **100 souběžných kontaktů přes hranici**: G3:866 (benchmark scénář) „Merge arbitration“; nezměřeno.

### 3.9 Selhání a retry

| Selže | Stav | Důsledek | Obnova |
| --- | --- | --- | --- |
| A před zápisem `ContactRecord` | okno Open | žádný kontakt, K čeká (`BoundaryStale`) | A se obnoví z checkpointu + journalu (G3:623–630); arbitr je funkce báze, ne vlastníka, takže nový vlastník A bázi znovu potvrdí |
| A po zápisu, před odesláním | `Committed` | event nedoručen | po recovery znovu odeslat (IA-6, re-emit z W09s:312); K dedupuje `contact_id` |
| K po přijetí, před `Applied` | `Delivered` | duplicitní doručení možné | idempotence `contact_id` (W02s:216) |
| K se vrací z partition | K má starou epochu | zprávy `FENCED`; K nesmí commitnout | W05s:295; G3:635–639 |
| A i K v partition | okno Open | obě strany drží watermark ≤ `earliest_contact_bound` | stall je důsledek IA-5; mitigace `skew_max` + migrace „pomalého vlastníka“ (W09s:185); je to otevřená otázka §6 Q6 |
| Registry při merge | MergePending | musí zůstat buď starý, nebo nový topologie, nikdy oba (G3:641–645) | W05s:294: běžící simulace pokračují, nové merge/recovery nelze; po obnově registry se prošlé žádosti abortují |
| Jiný merge téhož clusteru | souběh | druhá žádost je `Rejected` s odkazem na vítěznou | R serializuje (IA-9) |
| Retry | libovolná | žádost se opakuje se **stejným** `contact_id`/`handoff_id` | W05s:296 (idempotence přechodů) |

Retry politika (počet opakování, backoff) nemá ve zdrojích hodnoty a není zde vymýšlena (bez hodnoty, benchmark gate).

---

## 4. Vztah k PE-/INT-/C- ID

| ID | Vztah |
| --- | --- |
| **PE-017** (F ř. 823) „Explicit interaction authority protocol — Needs research“ | Tento dokument je návrh protokolu; status zůstává `Needs research` do review a ADR (rozhoduje uživatel). |
| **PE-006** (F ř. 812) fyzikální autorita | Beze změny: jeden integrátor na island; blokátor řeší vztah *mezi* islandy. |
| **PE-012** (F ř. 818) oddělené transfery | Merge používá `EntityTransfer`; `RegionHandoff` je jiná operace; `DomainHandoff` se uplatní jen když islandy leží v různých solverových doménách (W02s:23 D-211): nejdřív přechod domény (W03/GPT-08), pak kontakt. Mimo tento dokument (B4). |
| **INT-01** (F ř. 597) čas islandu | IA-4: razítka jsou `WorldInstant`; `IslandStep` není časová osa. |
| **INT-02** (F ř. 598) autorita fyziky vs. regionu | `contact_order_key` neobsahuje `region`. |
| **INT-08** (F ř. 604) kolize vs. vlastnictví | Hlavní předmět (§2–§3). |
| **INT-11** (F ř. 607) migrace vs. solver | §2.7, §3.6. |
| **C-01** (CONFLICTS ř. 85) | Provizorní tři pole (§2.1); rozhodnutí C-01 není mým úkolem. |
| **C-05** (CONFLICTS ř. 89) | Merge = `EntityTransfer` (fencing/commit W05, obsah W02, čas W09). `DomainHandoff` oddělen. |
| **C-06** (CONFLICTS ř. 90) | §3.1: jedno pravidlo (halo → W02, mimo → W09) + okno páru + `t_impact`. Zbývající část C-06 „přesná časová arbitráž, souběžné nárazy, pozdní informace“ (F ř. 579–581) řeší §3.3, §3.7, §3.8. |
| **C-09** (CONFLICTS ř. 93; F ř. 587–593) | Pouze rozhraní: `ContactRecord` v journalu + re-emit. Konzistentní řez je blokátor 2 (F ř. 945–957). |
| **NC-25** (CONFLICTS ř. 50) | Zavírá se spolu s C-06. |
| **GPT-03 ADR-DISTPHYS-006** (G3:751) „Island merge and split“ | Tento dokument je podklad. |

---

## 5. Rozhodnutí patřící jinam (nerozhoduji je)

Uživatel (F §7.1, ř. 828–840; audit/OPEN_QUESTIONS.md), s doporučením:

| ID | Dotyk s B1 | Doporučení (cizí, existující) | Moje poznámka |
| --- | --- | --- | --- |
| USER-002 / OQ-02 (ř. 12) jedna globální `TimeScale` | G3:620 a J.4 (G3:903–914): merge islandů s nesouladnými časovými škálami. Při jednom globálním `TimeScale` (W09s:20, D8) problém mizí | OPEN_QUESTIONS: „Jedna globální `TimeScale`“ | B1 předpokládá jednu škálu; při per-region škále by merge potřeboval time-policy, kterou zdroje neposkytují |
| USER-003 / OQ-03 (ř. 13) strop warpu | W09s:253–265: plný 60 Hz kontakt přes hranici při warpu nad `s_max` není podporován | „Stanovit po testu sítě“ (F ř. 833) | pásmová okna IA-5 omezují warp stejným vzorcem |
| USER-009 (F ř. 839) přijatelná ztráta dat | IA-6: ztráta posledního `ContactRecord` | „Definovat zvlášť pro transakce a spojitou simulaci“ | do rozhodnutí platí IA-6 jako povinná durabilita; cena je latence (W09s:311) |
| OQ-06 (ř. 16) nositel epochy | §2.1 provizorní | CONFLICTS C-01 | patří k C-01 |

Architektonické ADR k přijetí uživatelem: ADR-DISTPHYS-006 (G3:751), pravidlo arbitra (§2.3), pořadí `contact_order_key` (§2.5, odchylka od W09 D6), clustering souběžných kontaktů (§3.8).

---

## 6. Co zůstává otevřené

1. **Q1 — Arbitr: jedno pravidlo vs. dvě.** §2.3 používá „těžší těleso“ pro přechodný náraz a cost metriku pro merge (R1, R2). Zdroje ho řeší různě. Doporučení: ponechat dvě oddělená rozhodnutí; ADR.
2. **Q2 — Přesný okamžik aplikace u protistrany.** Zlomkový krok (W09s:288) vs. aplikace na dalším kroku (W02s:216). Cena sub-steppingu a chyba hybnosti nejsou změřeny (benchmark gate Physics, Distribution; F ř. 893–903).
3. **Q3 — Politika pozdního fyzikálního eventu.** `Recovering` vs. `Compensated` (W09s:134, O-3 ř. 381+). Doporučení: považovat za defekt, `Compensated` jen jako diagnostickou cestu (§3.7); ADR s W06.
4. **Q4 — Cluster:** pravidlo „merge celého clusteru“ (§3.8) vs. limit velikosti (W02s:241) a soft coupling (W02s:218, VAL-206). Nezměřeno.
5. **Q5 — Interakce mezi různými fidelity/solvery** (F §5.3, ř. 680–698): high-fidelity × zjednodušený objekt, on-rails × rigid. Patří do blokátoru 4.
6. **Q6 — Stall při partition** (IA-5): okno drží oba vlastníky. Mitigace (`skew_max`, null message, W09s:185) je návrh; vliv na dostupnost nezměřen.
7. **Q7 — Rollback.** W02s:314 (N-205): rollback regionu nesouhlasí s odeslanými `ImpactEvent`. Server bez rollbacku (W02s:314); B1 to předpokládá. Potvrdit s W05 (blokátor 2).
8. **Q8 — Backend solveru.** Rapier/Avian/Parry nevybrán (G3:875). Zda lze serializovat plný stav a warm-start, nevím (G3:876–881). Dokud to nevím, je blob `solver_blob` volitelný (§2.7).
9. **Q9 — Branching.** Zda se `ContactRecord` dědí do větve What-If (F §5.4, ř. 699–712) není definováno.
10. **Q10 — Jazyk implementace** (WI-012, ADR-016): kontrakt je neutrální vůči Rust/C#, nic se nepřepisuje.

---

## 7. Rozpory se zdroji (hlášeny, ne řešeny mlčky)

| ID | Rozpor | Citace obou stran | Použito v tomto dokumentu |
| --- | --- | --- | --- |
| **R1** | Arbitr „vlastník těžšího tělesa“ je deterministický „protože obě strany znají hmotnosti z ghostu a vlastních dat“ — platí jen při shodné verzi hmotnosti | W02s:215 vs. W02s:105, W02s:224 (ghost nese stav, hmotnost „pro arbitraci“, ale ne její verzi) | zmrazená `ArbiterBasis` (§2.3) |
| **R2** | Výběr vítěze: W02s:145 „větší cost metrika, shoda → vyšší `owner_epoch`, pak nižší `region_id`“ vs. W02s:215 „vlastník těžšího tělesa“ vs. G3:568–575 „zátěž, síť, velikost, stabilita, délka, trajektorie + `island ID` tie-break“, rozhodnutí registrem | W02s:145, W02s:215, G3:568–575 | dvě oddělená pravidla (přechodný = čistá funkce, merge = registry); ADR |
| **R3** | Zpožděná aplikace impulsu: W02s:216 „na začátku nejbližšího kroku, zpoždění do 1 kroku“ vs. W09s:19 (D7), W09s:134: pozdní fyzikální zpráva je porušení protokolu; W09s:288: zlomkový krok | W02s:216 vs. W09s:19, W09s:134, W09s:288 | exact-instant s oknem IA-5, W02 varianta jako degradace (§3.4) |
| **R4** | Čas: G3:61 „island má vlastní committed simulation timeline“ a G3:602–606 „physics_island_time“ vs. F ř. 158–162, F ř. 213–216 „žádné nezávislé hodiny, ostrov má exekuční posloupnost na sdílené ose“ | G3:61, G3:602–606 vs. F ř. 213–216 | F (vyšší vrstva, výslovně přepisuje, F ř. 162) |
| **R5** | Pořadí událostí: W09s:18 `order_key` obsahuje `src_region` (umístění) vs. F ř. 864 (V3: výsledek nezávislý na umístění) | W09s:18, W09s:232 vs. F ř. 864 | `contact_order_key` (§2.5) |
| **R6** | G3:559–567: *každý* cross-island kontakt končí merge vs. W02s:19 (D-207), W02s:216–217: přechodný = impulse exchange, trvalý = merge | G3:559–567 vs. W02s:216–217 | dvouúrovňově (W02), F §5.1 (ř. 657) chce arbitráž + záznam, ne nutně merge |
| **R7** | Epocha: W02s:13, W02s:119 (I-1: `entity.owner_epoch == island_epoch`) vs. W05s:151–153 (region epoch + entity_generation) | tamtéž; F C-01 ř. 553: tři oddělená pole | provizorní tři pole (§2.1), C-01 nechávám otevřené |

---

## 8. Validační kritéria V1–V8 (F §8, ř. 848–892) dotčená blokátorem

Měřitelné invarianty; žádný práh není zde vymyšlen. Scénáře „číselně“ vycházejí z G3:777–787 (správnost) a W02s:287–298 (VAL-2xx); velikosti scénářů jsou „návrh, nezměřeno“ (G3:871).

| V | Bod F | Ověření B1 | Test |
| --- | --- | --- | --- |
| **V1** | F ř. 848–853 | Island nevytváří nezávislou časovou osu; kauzálně závislé události nelze commitnout v neplatném pořadí | Všechna razítka `ContactRecord` jsou `WorldInstant`; `t_impact` ≥ oba `committed` watermarky při commitu je `T_safe`-konzistentní (IA-3, IA-4). Různé frekvence regionů (G3:788). |
| **V2** | F ř. 854–858 | Přechod ghostu přes hranici buňky nedělá diskontinuitu | Ghost konverze frame (W02s:271; N-204 W02s:313); jen dotyk, hlavní vlastník je B1-frames mimo scope |
| **V3** | F ř. 859–864 | (a) jeden autoritativní integrátor na island; (b) region migrace nevytváří duplicitní autoritu; (c) migrace zachová stav solveru; (d) cross-island kolize dává **jeden** autoritativní výsledek; (e) výsledek nezávisí na umístění | (a) G3:834 invarianty; (b) G3:780 + G3:841; (c) round-trip `IslandSnapshot` (kanonická vrstva) s jiným rozmístěním, srovnat `ContactRecord` hash; (d) G3:782 + G3:821–831 (test 4) + IA-1; (e) stejný vstupní log, různé přiřazení islandů procesům, stejný `contact_order_key` a `payload_hash` |
| **V5** | F ř. 871–876 | Stabilní pořadí událostí; žádná stará epocha nemůže commitnout; replay dává stejný výsledek | IA-7; G3:787 (partition); W09s:312 re-emit + hash; replay z `CrossRegionEventLog` (W09s:234) |
| (V4, V6–V8) | | nedotčeny | V4 mutace geometrie, V6 fidelity (blokátor 4), V7 prostředí, V8 klient |

Další testy mimo F §8, převzaté ze zdrojů (W02s:287–298): VAL-202 merge přes hranici, VAL-206 trvalý kontakt velkých islandů, VAL-207 CCD přes hranici, VAL-208 halo invariant, VAL-209 migrace s injektovanou latencí, VAL-210 pád vlastníka při migraci, VAL-211 warm-start přenos, VAL-212 stáří ghostu; souběžné kontakty G3:866, pád vlastníka při migraci G3:868.

---

## 9. Odpověď na riziko z briefu

Brief (`agent_pool/shared/briefs/WI-002.md`, Rizika): „Hrozí, že protokol vyžaduje globální čas.“ Návrh globální čas nepotřebuje: (1) arbitr je čistá funkce `ArbiterBasis`, bez registry; (2) okno IA-5 je pouze párové (W09s:267 free-running regiony); (3) registry se používá jen pro trvalý merge, a to serializovaně na cluster, ne každý tick (G3:920 žádá, aby Node.js nebyl per-tick závislostí); (4) všechna razítka jsou `WorldInstant` sdílené osy (F §2.1).
