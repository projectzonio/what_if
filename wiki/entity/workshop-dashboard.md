---
type: entity
sources:
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Dashboard/ZonioDashboardScreen.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Console/Commands/DashCommands.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Console/ConsoleCommands.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioModels.cs
  - tools/whatif-workshop/oracle/console-dash.json
  - agent_pool/shared/reviews/WI-066.md
  - agent_pool/shared/briefs/WI-066.md
updated: 2026-12-02
status: implemented
aliases:
  - //dash
  - dashboard Dílny
  - herní dashboard Zonio
  - ZonioDashboardScreen
---

# Dílna: herní dashboard Zonio `//dash` (WI-066)

Součást [[workshop]]; příkaz se registruje v konzoli [[workshop-console]], data bere z [[workshop-units]] (telemetrie WI-064), oracle a lab [[workshop-qa-lab]].

## Proč
Uživatel 2026-12-01: „Dashboard má být ingame obrazovka, otevření prohlížeče je nám k ničemu.“ Klient ani server neotevírá prohlížeč (`Application.OpenURL` zrušen ve WI-056).

## Co ukazuje
- **Hlavička:** `Upstream: <connectionState> (<upstreamKind>)`, režim (`syncMode`), stavění (`canAssemble` / důvod read-only), run, stav labu, tick; souhrn `Jednotek | Vazeb | Telemetrie: ok/stale/unreadable/fault`.
- **Karty jednotek** (předalokovaná mřížka 3×4, `MaxCards = 12` — návrh, nezměřeno): `unitId (rodina) [slot] lifecycle`, kvalita a čas telemetrie, metriky a aktuátory přes sdílený `ZonioTelemetryText` (`ZonioModels.cs`; `unreadable`/`fault` bez čísla, nikdy `0`).
- **Patička:** aktivní vazby (max. 6 + počet dalších).
- **Banner:** `UPSTREAM OFFLINE …` bez upstreamu, `Realita 2: …` mimo Realitu 1, „Žádné aktivní jednotky“ při prázdném seznamu.
- Stěnový monitor v Dílně není (brief: volitelný; vyžadoval by změnu `WorkshopBootstrap.cs`).

## Chování a výkon
- `//dash` (`Console/Commands/DashCommands.cs`, registrace `DashCommands.Register(r)` v `ConsoleCommands.CreateDefault()`) přidá komponentu `ZonioDashboardScreen` na bootstrap až při prvním otevření; canvas `DashboardCanvas` (`sortingOrder 25`, nad konzolí).
- Esc / F1 jde cestou konzole (`ConsoleView.HandleKey`): konzole se zavře a vrátí původní `Cursor.lockState`, dashboard se zavře s ní. Tlačítko „Zavřít (Esc)“ dělá totéž.
- Zavřený dashboard: `Update` hned vrací; otevřený přestavuje texty jen při změně `TelemetryVersion` / `UnitsVersion` / `StateVersion`. A/B/A `measure-reality1.ps1` (review): p95 patro 0 +0,2 %, patro 5 +2,8 %, gen0 beze změny.

## Oracle
- `tools/whatif-workshop/oracle/console-dash.json`: `//spawn weather` → `//control {lastUnit} bme temp 18.5` → `//dash` → kontroly `text(DashboardCanvas/Backdrop/…)` (`Upstream: live`, `Card_0` rodina, `Telemetrie: ok`, `temp = 18.5 °C`) → screenshot → Esc (kurzor zamčený) → úklid `//remove`.
- Mutant prázdných dat: env `WHATIF_ORACLE_MUTANT=dash-empty` (alias `empty-data`; `run-lab.ps1 -OracleMutant` ho nemá v `ValidateSet`, nastav env procesu) → FAIL na `Card_0`.
- `-Upstream none` → INVALID RUN už na `waitReady`; stav offline obrazovky ověřil reviewer ad-hoc scénářem (`//dash` bez `requires upstreamLive`), commitnutí jako `console-dash-offline.json` je follow-up.
