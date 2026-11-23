---
type: entity
sources:
  - research/claude/wi016-megatower-sizing.md
  - agent_pool/shared/briefs/WI-013.md
  - agent_pool/shared/briefs/WI-014.md
  - agent_pool/shared/briefs/WI-015.md
  - agent_pool/shared/reviews/WI-016.md
updated: 2026-11-23
status: provisional
aliases:
  - dílna
  - workshop
  - mrakodrap
  - megatower
  - holá patra
  - velkoměsto
  - motokárová hala
  - střelnice
  - datacentrum
---

# Dílna (Workshop): mrakodrap s holými patry ve velkoměstě Planety 2.0

Fáze W1. Uživatel 2026-11-23: „Mrakodrap ve městě, trafostanice + generátory, rozvodná síť, datová síť, datacentrum... stačí holá patra“; týž den: „Mrakodrap chci obrovský, aby se vešela dráha na motokáru, střelnice, datacentrum.“ Stav: model ve WI-013 (běží), server WI-014 a Unity scéna WI-015 čekají; velikost navrhl research WI-016 (schválen).

## Architektura (rozhodnuto 2026-11-23)
- Model `src/WhatIf.Workshop` (`netstandard2.1`, bez balíčků a Unity typů) sdílí server i Unity jako DLL, stejně jako knihovny [[what-if-planet-runtime]].
- I single-player = localhost server (WI-014, HTTP + WebSocket, protokol v0) + klient; autoritu má server.
- Unity scéna se staví zatím v race_game na whitelistu splitu (ADR-042 v race_game). Viz [[what-if-project]].
- Budova = `BuildingSpec` → `BuildingGenerator` → holá patra (deska, sloupy, jádro, sloty). Pásy pater (`bands[]`) mají vlastní výšku a rastr sloupů. `columnSpacing = 0` znamená halu bez vnitřních sloupů (motokára, střelnice).
- Výtah je teleport (`TeleportElevator`), proto se kreslí jen aktuální patro.
- Moduly se vyměňují přes `ModuleRegistry` a `ModuleSelection` (role → implementace). Hodiny bere z PC (`SystemClock`).

## Velikost (WI-016, všechno návrh, nezměřeno)
- Doporučení: 160 × 120 m, 108 pater, ≈ 415 m. Pásy: technika, 2 patra datacentra, motokárová hala 12 m bez sloupů (trať 800 m), střelnice 10 / 25 / 50 m. Střelnice 300 m se do věže nevejde (potřebuje ≥ 290 m otevřeno k nebi), patří na venkovní parcelu.
- Výška ani půdorys nenarážejí na přesnost floatu (ulp 0,061 mm v 1 km) ani na zakřivení (0,5 mm přes 160 m). Výška je volba uživatele, ne limit.
- Skutečné meze:
  - Budova za `UnloadRadius` 760 m zmizí, protože obsah existuje jen v blízkých sektorech ([[what-if-planet-far-layer]] kreslí jen terén). Potřebuje vlastní landmark LOD a kolider, nezávislé na sektorech. Dohled vrcholu je 72,7 km pro 415 m a 113 km pro 1 km.
  - Velkoměsto zatíží rozpočet stavby sektoru 3 ms. Sektor se sídlem už měřil 3,14 ms (FAIL).
  - Obsah pater.
- Budova je serverový objekt s vlastním rámcem (jedna kotva), ne obsah sektoru. Sektory pod ní dostanou rovnou podložku.

## Velkoměsto
- Dnes existují sídla `Village / Town / City` s poloměry 450 / 900 / 1400 m (`src/WhatIf.Planet.Anchors/Settlements.cs:30-36`, [[what-if-planet-anchors]]).
- Návrh WI-016: třída `Metropolis`, poloměr 2,5 km, bloky 120 m, výškové budovy jako low-poly obálky. Kandidátní místo je spawn `p20_city` (pobřežní nížina, reliéf 2,3 m). Zatím neověřeno, že tam kotva vznikne.

## Měření a navazující práce
- Plán m1..m9 (≤ 1 h): landmark z 10 / 50 / 100 km, cold worst stavby sektoru velkoměsta ≤ 3 ms, P95 v hale ≤ 16,7 ms, far plane, noční okna, kolize letadla. Detail je v research §6.
- Navržené tickety: velkoměsto, umístění věže + landmark, hala v Unity, měřicí běh, venkovní střelnice a parcela trafostanice/generátorů. Založí se po potvrzení velikosti uživatelem.

## Mezery
- Hodnoty near/far/shadow v Unity `Planet/**` (race_game) nejsou zdokumentované.
- Samostatná wiki stránka o sídlech a městech planety chybí.
