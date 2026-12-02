---
type: entity
sources:
  - agent_pool/shared/reviews/WI-064.md
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Console/ConsoleRegistry.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Console/ConsoleActions.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Console/ConsoleCommands.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Console/ConsoleView.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopAutomation.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioLabBeacon.cs
  - src/WhatIf.Workshop.Server/LogTailEndpoint.cs
  - tests/WhatIf.Workshop.Server.Tests/LogTailTests.cs
  - tools/whatif-workshop/oracle/console-basic.json
  - tools/whatif-workshop/oracle/console-readonly.json
  - agent_pool/shared/reviews/WI-056.md
  - agent_pool/shared/reviews/WI-067.md
  - agent_pool/shared/reviews/WI-065.md
  - tools/whatif-workshop/oracle/console-values.json
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioModels.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioUnitAssembler.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Console/Commands/DashCommands.cs
  - agent_pool/shared/reviews/WI-072.md
  - tools/whatif-workshop/oracle/console-values-light.json
updated: 2026-12-02
status: implemented
aliases:
  - konzole Dílny
  - příkazová konzole
  - chat panel
  - //help
  - //values
  - //control
  - //spawn
  - log tail
---

# Dílna: příkazová konzole (WI-056) a preflight Zonio (WI-067)

Součást [[workshop]]; QA postup [[agent-skills]] (skill `wi-qa`).

## Konzole (WI-056, uživatel 2026-11-29 a 2026-12-01)
- **Kde:** chat panel vlevo dole + vyskakovací okno (popup). Enter (mimo dosah dveří výtahu) nebo **F1** (všude) otevře konzoli a uvolní kurzor, chůze stojí; Esc zavře nejdřív popup, pak konzoli. Šipky nahoru/dolů = historie.
- **Kód:** `Console/ConsoleRegistry.cs` (registr, parser s uvozovkami, předalokovaný chat buffer), `ConsoleActions.cs` (jediná servisní vrstva spawn/remove/link/unlink/assign), `ConsoleCommands.cs` (handlery; popis u handleru čte i `//help`), `ConsoleView.cs` (uGUI, popup, kurzor, události Zonia do chatu).
- **Příkazy:** `//help [příkaz]`, `//status`, `//units`, `//spawn <rodina> [slot]`, `//remove <jednotka>` (nejdřív odebere `link_bridge` vazby jednotky), `//link`, `//unlink`, `//assign <jednotka> <home zařízení>` (`home_binding` → `home.bind`; bez HomeBridge „nepodporováno upstreamem“), `//values <jednotka>` (do WI-064/065 jen descriptor + „Telemetrie jednotky zatím není (WI-057)“), `//log [n] [client|server]`, `//tp <patro>`.
- **Odpovědi:** každý příkaz vrátí řádek `OK …` nebo `ERR <důvod>` (např. `ERR read-only: write-upstream-readonly (upstream soak-readonly)`); Realita 2 odmítá Zonio příkazy „Realita 2: Zonio lab není aktivní“.
- **Zrušeno:** pravé panely `ZonioBuildPanel`/`ZonioHudPanel` (soubory smazány), `Application.OpenURL` v klientu; dashboard je herní obrazovka `//dash` (WI-066, [[workshop-dashboard]]).
- **Server:** `GET /v0/log/tail?n=` (`LogTailEndpoint.cs`, 1..500 řádků request logu, jen název souboru, ne cesta).
- **Maják labu:** `ZonioLabBeacon.cs` má popisek „stav labu“ (ne meteostanice).

## Oracle konzole
- Kroky `key` (stejný vstup jako klávesnice přes `ConsoleView.HandleKey`), `type` (text do vstupu; `{lastUnit} {prevUnit} {lastLink} {lastSlot}`), `teleport`; kontroly `consoleOpen popupOpen popupTitle~ popup~ chat~ inputText consolePending commands` (`WorkshopAutomation.cs`).
- Scénáře `tools/whatif-workshop/oracle/console-{basic,keys-errors,links,readonly,reality2,beacon}.json`; mutant `create-no-listener` (= rozbitý `//spawn`, alias `spawn-broken`) musí dát FAIL, `-Upstream none` INVALID RUN.
- Read-only běh (T19): mock `MOCK_READONLY=1` na portu 4175 + `run-lab.ps1 -Upstream viz` (přepínač `-MockReadOnly` přidává WI-067 rework).
- Limit: oracle neposílá OS klávesy — reálné psaní ověřuje uživatel.
- Výkon: konzole **není** zdrojem gen0 kolekcí (WI-065 bisect); byl jím IMGUI text HUD, opraveno WI-070 ([[workshop-client]] § HUD). Od WI-070 se spodní nápověda HUD při otevřené konzoli nekreslí.

## Preflight `-Upstream zonio` (WI-067, v reworku)
- `tools/whatif-workshop/zonio-preflight.ps1`: fáze `env` porovná host z `MQTT_BROKER_URL` v `zonio_app/vanilla_v1.11/.env` s lokálními IPv4 (nesoulad = INVALID RUN + `sync-bench-ip.js --dry-run` / `--ip`), fáze `post` klasifikuje TCP/TLS/401/403/ready do `preflight.json`. `.env` nikdy nepřepisuje.
- Past (měřeno 2026-12-01): Windows vrací `ConnectionRefused` na zavřený loopback port až po ~2,05 s — sonda s timeoutem 2000 ms hlásí mylně `timeout` (týká se i serverového `DashboardProbe`).
- **Data pro `//values` a `//control` (`WI-064`):** telemetrie a `POST /v0/zonio/units/{id}/control` na serveru — [[workshop-units]] § Per-unit telemetrie; od ZONIO-REQ-001 (2026-12-02) jsou čitelné i crypto v2 rodiny (`light`, `blind`, `contact_c3`, `ambient_light`), takže scénář `console-values-unreadable.json` byl ve `WI-072` smazán a nahrazen `console-values-light.json` (relé `ON`/`OFF`).
- **`//values` a `//control` v klientu (`WI-065`, review `agent_pool/shared/reviews/WI-065.md`):** `//control <jednotka> <fw příkaz…>` pošle jeden `fw.control` přes server (odpověď = HTTP stav, účinek až v telemetrii); `//values <jednotka>` otevře popup s popisem jednotky a blokem `Telemetrie: <kvalita> čas …` + metriky/aktuátory. Štítek jednotky (`ZonioUnitAssembler`) se přestaví jen při změně `ZonioWorkshopClient.TelemetryVersion` (WS `zonio-unit-telemetry`), ne per frame. Formátovač `ZonioTelemetryText` (`ZonioModels.cs`) — `unreadable`/`fault` bez čísla, `stale` označený, nikdy `0`; jediný, další obrazovky (`//dash` WI-066) ho sdílí. Oracle `console-values.json` (spawn weather → `//control … bme temp 18.5` → štítek a `//values` 18.5 °C, mutant `values-ignore-telemetry`). Štítek mimo budovu opravil WI-072 (níže).
- **Jednotka na slotu + štítek v záběru (`WI-072`, review `agent_pool/shared/reviews/WI-072.md`):** klient i server ukládají v `placement` roh slotu (`f0-s0` = `(0,0,0)`, uvnitř fasády). `ZonioUnitAssembler.ResolveUnitPosition` najde `SlotDef` podle `placement.slotId` a leží-li surová pozice mimo vnitřek slotu (okraj `0.5 m`, návrh, nezměřeno), postaví desku do středu slotu; UI log `unit pos <id> slot=… pos=(…) slotRect=[…] inside=true|false`. Oracle `console-values.json` kontroluje `inside=true` a krokem `teleport` k `f0-s0` fotí štítek (`temp 18.5 °C`); mutant `WHATIF_ORACLE_MUTANT=placement-ignore-slot` FAIL. `console-values-light.json`: `//spawn light` → `//control … button press` → štítek a `//values` `relay ON`, druhý stisk `OFF`, kvalita `ok`. Sjednocení placement na střed slotu i na serveru: `agent_pool/shared/follow-ups.md` § „Z review WI-072“. Data jednotek: [[workshop-units]]; lab: [[workshop-qa-lab]].
