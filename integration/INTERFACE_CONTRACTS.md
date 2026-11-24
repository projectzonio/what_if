# Kontrakty rozhraní: index

Kde je který kontrakt definovaný, kdo ho vytváří a kdo ho používá. Přepsáno ve WI-006 (2026-11-24) jen z `research/gpt` a blokátorů B1–B4. Sémantika a pravidla sjednocení jsou v `architecture/MASTER_BASELINE.md` (dále MB). Všechny kontrakty jsou **návrh**. Čísla jsou „návrh, nezměřeno“.

Zkratky: Final = `research/gpt/final_for_orchestrator.md`; GPT-0N = `research/gpt/gpt0N.md`; B1–B4 = `architecture/blockers/B*.md`; UD = `decisions/USER_DECISIONS.md`. Producent a konzument odpovídají tabulce autorit Final §1.3 (`research/gpt/final_for_orchestrator.md:105-127`).

## 1. Sdílené kontrakty (Final §3)

| Kontrakt | Producent | Konzument | Definice | Otevřené body |
| --- | --- | --- | --- | --- |
| `WorldId`, `BranchId` (`HistoryKey`) | World Runtime | všichni | Final §3.1, `research/gpt/final_for_orchestrator.md:417-419`; B2:15 | `BranchKey`/`timeline_id` z B3 = týž klíč (MB §7 K2) |
| `WorldInstant`, `WorldDuration` | Time Authority | všichni | Final §3.1, `:420-421`, `:427-431`; GPT-01 §F.2 | epocha a kvantum: OQ-04, rozpor MB §8 R1 |
| `RegionWatermark` | regionální autorita | plánovač, obnova, mutace, replikace | Final §3.1, `:422`; B3:16 (definice `W`) | monotonie při obnově B2:25 |
| `IslandStep` | autorita ostrova | B1, obnova | Final §3.1, `:423`; B1:15 | lokální posloupnost na ose větve (MB §8 R2) |
| `WallClock` | provoz | lease, lhůty | Final §3.1, `:424`; §2.1, `:151` | |
| `DomainTick` | plánovač | domény | Final §3.1, `:425` | |
| `SimulationJobContract` | plánovač | domény | GPT-06 §F.3, `research/gpt/gpt06.md:658-742` | `SimulationInstant` = `WorldInstant`; skalární pole MB §8 R6 |
| `SpatialState` (`FrameId, AnchorId, Cell[i64;3], Local[f64;3]`) | Spatial Runtime | fyzika, gravitace, prostředí, klient | Final §3.2, `research/gpt/final_for_orchestrator.md:432-446` | velikost buňky `2^15 m` návrh (OQ-05) |
| `FrameTransform` | Spatial Runtime | Physics, Gravity, klient | Final §3.3, `:465`; §2.2, `:173` | znaménkové konvence (C-07) |
| `GravitySample` (request/response) | Gravity Service | Physics Runtime | Final §3.3, `:461`; GPT-02 §F2, `research/gpt/gpt02.md:419-450` | detailní tělesa USER-008 |
| `PhysicalForceContribution` | Entity Mechanics, Physical Force Provider | Physics Runtime | Final §3.3, `:467`, `:477-481`; GPT-02 §F2 | |
| `EnvironmentSample` | Environment Runtime | Entity Mechanics, Physics | Final §3.3, `:463`, `:477-481` | časová platnost a revize (INT-09), zpětná vazba USER-007 |
| `WaterSample` | Environment Runtime (hydrologie) | plavidla, Physics | Final §3.3, `:469`; B3:44 | vodní bilance (INT-12) |
| `RegionHandoff` | Ownership Coordinator | Distributed Runtime | Final §3.4, `:482-489`; B1:45 | |
| `EntityTransfer` | Ownership Coordinator + autorita ostrova | Distributed Runtime, Physics | Final §3.4, `:486`, `:491-493`; B1:45 | atomický přenos ostrova (C-05) |
| `DomainHandoff` | autorita entity / adaptér přechodu | Physics, Entity Mechanics | Final §3.4, `:487`; B1:45; B4:30-37 | |
| `owner_epoch`, `entity_generation`, `state_version`, `structure_revision` | Ownership Coordinator, autorita ostrova, Physics, Mutation System | všichni zapisující | Final §3.5, `:494-503` | oddělené identity (MB §2.1) |
| `RevisionVector` | Mutation System, projekce | Physics, Environment, Navigation, Replication | Final §3.5, `:502`; B3:14 | protokol kompatibility (C-04) |
| `ReplicationSnapshot`, `ReplicationDelta` | Replication | Unity | Final §3.7, `:521-530`; B3:18 | platformy USER-010 |
| `FidelityLevel (SimTier, ModelVariant)` | adaptér domény | plánovač, Physics, Environment | Final §2.8, `:383-390` | jako součást `FidelitySpec` (B4:20) |

## 2. B1 — interakce mezi ostrovy (PE-017, INT-02, INT-08)

| Kontrakt | Producent | Konzument | Definice | Otevřené body |
| --- | --- | --- | --- | --- |
| `IslandRef`, `IslandGrant` | registr grantů | solver ostrova, obnova | B1:15 | `island_generation` = B4 `islandExecutionGeneration` (MB §7 K3) |
| `ContactCandidate`, `BoundaryInput` | vlastníci ostrovů (halo + swept dotaz) | vybraný solver | B1:16 | velikost halo, lookahead: měření (B1:63) |
| `InteractionReservation` | registr grantů | účastníci, vybraný solver | B1:17 | |
| `ImpactRecord` | vybraný solver výsledného ostrova | původní vlastníci, replikace, journal | B1:18 | druh `CommitRecord` (MB §2.1) |
| `IslandTransferState` | odchozí vlastník ostrova | cílový vlastník | B1:19, B1:40 | převod nezávislý na backendu (INT-11, B1:62) |

## 3. B2 — kauzální obnova (PE-013, C-09, INT-07)

| Kontrakt | Producent | Konzument | Definice | Otevřené body |
| --- | --- | --- | --- | --- |
| `HistoryKey`, `StreamKey`, `Position` | Journal and Persistence | B1, B3, B4, obnova | B2:15 | `StreamKey` B3 = případ `AuthorityKind = Region` (MB §7 K1) |
| `CommitRecord` | každá autorita | obnova, replay | B2:16 | |
| `AuthorityState` | Ownership Coordinator, registr grantů | obnova, úložiště | B2:17 | pořadí fencingu (MB §7 K9) |
| `Checkpoint`, `DomainProgress` | regiony, ostrovy, domény | obnova | B2:18 | retence OQ-24 |
| `BoundaryMessage` | odesílající region/ostrov | přijímající region/ostrov | B2:19 | |
| `RecoveryCut` | řízení obnovy | všechny obnovované autority | B2:20, B2:30-39 | USER-009, výpočetní cena: měření |

## 4. B3 — aktivace mutací (PE-011, INT-03, C-04)

| Kontrakt | Producent | Konzument | Definice | Otevřené body |
| --- | --- | --- | --- | --- |
| `RegionStamp` | regionální autorita | Mutation System, projekce | B3:13 | |
| `MutationCommitted` | Mutation System | Physics, Environment, Navigation, Replication, Persistence | B3:15 | přeshraniční stavby USER-005 |
| `ProjectionStatus` | vlastník projekce (Physics, Environment, Navigation) | solver, plánovač, replikace | B3:17 | |
| manifest závislostí / bariéra | Mutation System + vlastníci projekcí | Physics, Navigation, Environment | B3:26-29 | |

## 5. B4 — přechody, transakce, lifecycle, větve (PE-014, PE-018, PE-019, INT-05, INT-06)

| Kontrakt | Producent | Konzument | Definice | Otevřené body |
| --- | --- | --- | --- | --- |
| `StateKey`, `ComponentState` | vlastník komponenty | všichni čtenáři stavu | B4:17-18 | |
| `WriteAuthority` | Ownership Coordinator / registr grantů | úložiště, Physics, adaptéry | B4:19 | obecný tvar grantu (MB §2.1) |
| `FidelitySpec` | adaptér domény | plánovač, přechody | B4:20 | |
| `TransitionIntent` | vlastník přechodu | adaptér, journal, obnova | B4:21, B4:30-37 | |
| `InteractionSpec` | vlastník interakce | účastníci | B4:22, B4:39-43 | pro samostatné ostrovy `resultOwner` z B1 (MB §7 K5) |
| `OperationIntent`, `PreparedEffect`, `OperationDecision` | vlastník operace / koordinátor | účastníci, obnova | B4:45-56 | ekonomická autorita USER-004 |
| `LifecycleEvent` | vlastník identity entity | replikace, persistence | B4:60-63 | formát ID (GPT-04 §J1) |
| `ForkRecord` | World Runtime | obnova, replay, větev | B4:67; B2:56 | sjednocený tvar MB §3.10; merge a povýšení otevřené |

## 6. Glosář (návrh)

| Pojem | Význam | Zdroj |
| --- | --- | --- |
| region | prostorové a výpočetní dělení | Final `:207` |
| region owner | regionální vykonávání a koordinace | Final `:208` |
| physics island | propojený fyzikální stav a integrace vazeb, smí přesahovat regiony | Final `:210`, `:213` |
| process | místo vykonávání, ne logická identita | Final `:211` |
| domain | sada modelů a integrátor pro část simulace | Final `:390`; B4:20 |
| fidelity | `(SimTier, ModelVariant)`, oddělená od LOD | Final `:383-390` |
| LOD | prostorová nebo environmentální úroveň detailu, vykreslovací LOD má vlastní životní cyklus | Final `:386-387`; B4:20 |
| `DomainHandoff` | entita mění doménu, region nemusí | Final `:487` |
| `EntityTransfer` | entita nebo celý ostrov mění regionální vlastnictví | Final `:486` |
| `RegionHandoff` | region mění vykonávající proces | Final `:485` |
| watermark | poslední plně uzavřený okamžik regionu včetně jeho událostí | B3:16 |
| kauzální řez | vektor pozic proudů uzavřený na předchůdce a rodiče | B2:24, B2:36 |
| effective instant `T` | od `t = T` platí nový pohled | B3:28 |
| D1 / D2 / D3 | autoritativní pořadí / reprodukce v toleranci / bitový replay | Final `:333-338` |
