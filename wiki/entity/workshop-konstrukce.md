---
type: entity
sources:
  - research/claude/wi098-konstrukce-model.md
  - agent_pool/shared/reviews/WI-098.md
  - research/claude/wi096-planmaker-konstrukce.md
  - research/claude/wi041-elektro-architecture.md
  - decisions/ADR/ADR-013-world-mutation.md
  - src/WhatIf.Workshop/BuildingModel.cs
  - src/WhatIf.Workshop/BuildingGenerator.cs
  - data/workshop/building.skyscraper.v0.json
updated: 2026-12-05
status: provisional
aliases:
  - dílna konstrukce
  - model konstrukce
  - konstrukční žurnál
  - prostup deskou
  - nosné trasy
  - stavba domů
---

# Dílna Konstrukce: model stavby domů, sítí a rozvodů (`WI-098`, návrh v1)

Research návrh, **ne rozhodnutí**: ADR konstrukce (K0) vznikne až po odpovědích uživatele QK2–QK5. Výchozí rozsah v1 je budova + elektro (Q2 z WI-096 = QK1, výchozí odpověď). Navazuje na [[workshop-elektro]] (WI-041 elektro graf, WI-096 plan_maker) a na mutace světa v ADR-013. Budova sama je popsaná v [[workshop]] a [[workshop-site]].

## Dnešní stav (inventura §1, ověřeno v review)
- `BuildingSpec` → `BuildingDef` je čistá deterministická funkce (`BuildingGenerator.cs:28-105`). Úpravy hráče neexistují.
- Deska je jen číslo `slabThickness`. Zdi, střecha, otvory ani prostupy nejsou prvky. Šachty jsou jen `elevator`/`stair` (`BuildingGenerator.cs:210-213`).
- ID sloupů a slotů jsou pořadová (`f{patro}-c{n}`, `f{patro}-s{n}`, `BuildingGenerator.cs:345,439`), takže při změně specifikace nejsou stabilní. `placement.slotId` v `ZonioUnitRegistry` na nich závisí.

## Návrh modelu v1 (§2)
- Vrstva L0 generovaná (deska, obvodové zdi, zdi jádra, otvory šachet, střecha) + konstrukční žurnál hráčských mutací podle ADR-013: identita, `elementRevision` / `structure_revision`, autorita serveru, Unity jen klient. Globální `world_revision` se nepoužívá.
- Sémantická ID generovaných prvků (budova, patro, zeď/šachta, poloha) s aliasy starých pořadových ID. WI-087 má podle toho tvořit ID otvoru.
- Prostup (`CutPenetration`/`SealPenetration`) patří konstrukci, ne elektro žurnálu WI-041. Toto je rozpor R3 a mění návrh E1/E2 brány WI-043.
- Elektro graf se váže na kotvy, prostupy, nosné trasy a šachty (`riser-*`). Potrubí a datové sítě jsou jen rozšiřitelné místo (`DomainEdge`, K7).
- Výkaz materiálu je odvozená projekce. Pravidla kabelů R1–R7 pocházejí z `plan_maker/09-material.js` a jsou přepsaná na 3D s `y` nahoru. Pro krabice, lišty, zdi a desky pravidla chybí.

## Rozpad (§3), všechno `návrh, nezměřeno`
K0 ADR (uživatel) → K1 DTO + sémantická ID + L0 → K2 žurnál a protokol `/v0/construction/*` → K3 operace → K5b výkaz konstrukce, K6 Unity s výsledkovým testem. Za branou WI-043: K4 vazba elektra a K5a výkaz kabelů (= T1 z WI-096).

## Otevřené otázky uživateli (§5)
QK2 stavba okamžitá / postupná (výchozí okamžitá), QK3 kdo smí měnit budovu (výchozí kdokoli v Dílně), QK4 žurnál v C# serveru Dílny / v Rust jádře (architektonická, výchozí C#), QK5 odebrání se závislostmi odmítnout / kaskáda (výchozí odmítnout).
