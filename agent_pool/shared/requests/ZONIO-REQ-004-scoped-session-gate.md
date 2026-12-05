# ZONIO-REQ-004 — Lifecycle pojmenované session a jednoznačná korelace Gate

- Od What If, pro Zonio lane.
- Blokuje scoped lifecycle a Gate akceptaci [WI-084](../briefs/WI-084.md), pokud existující rozhraní nepokryje celý řetězec.
- Připraveno k předání po reprodukci WI-083, která upřesní chybějící operace.

## Stav

- `zonio_app/simulace/fw_twin_cpp/viz/session-registry.mjs:4–32` popisuje oddělené sessions na sdíleném brokeru. `viz/server.mjs:696–699,1039–1086,1215–1244` rozlišuje default AI Bridge od scoped snapshotu a streamu.
- `viz/ai-routes.mjs:165–230,371–390` obsluhuje lab operace a pending Gate. Dostupnost kombinace session, generace a konkrétního twinu ověří WI-083 proti aktuální implementaci.
- `what_if/src/WhatIf.Workshop.Server/ZonioControlClient.cs:673–688,967–989` čeká na pending MAC. Souběžná korelace není zatím doložená běžícím scénářem.

## Požadavek

Zpřístupnit chybějící operace tak, aby What If přenesl vybranou session v celém lifecycle (mount, config/Gate, control, remove, snapshot/events) a ověřil generaci běhu. Navázat na existující scoped snapshot a stream. Pending MAC a schéma musí jít spárovat s konkrétním mountnutým twinem před konfigurací. Zachovat explicitní režim `default`, rozlišit neznámou session či generaci a respektovat sandboxový topic, limit FW a syntetickou MAC.

## Hotovo, když

Reviewer What If spustí `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -Upstream viz -Oracle tools/whatif-workshop/oracle/zonio-spawn-identity.json` po dodání ve WI-084 a ověří dvě současně mountnuté jednotky stejné rodiny, opačné pořadí pending registrace, dvě sessions a restart labu. Konfigurace i následná reakce musí patřit správné MAC a generaci, starý či cizí požadavek musí být odmítnutý a cizí twin se nezmění.

## Upřesnění z WI-083 (orchestrátor, 2026-12-05)

Měřeno v `architecture/workshop/ZONIO-MQTT-DIAGNOSTIC.md` §5 (review `../reviews/WI-083.md`):
- What If dnes předpokládá session `default` (`viz/server.mjs:696`). Snapshot `viz` nevrací `chipId`, `baseTopic` ani `deviceId` v nonce, a na brokeru zůstávají cizí retained zprávy. Z toho plyne, co má scoped snapshot doplnit.
- Mapování `light/N` ↔ `simInstanceId` ↔ `chipId` závisí na pořadí spawnu. Mezi dvěma běhy sondy se `blind` posunul z `i3` na `i2`. Korelace musí proto jít přes identitu z lifecycle, ne přes pořadí.
- Read model What If značí `online` před první MQTT zprávou. Na straně What If to opraví WI-084 (`mount accepted` → `mqtt ready` → `online`), Zonio k tomu potřebuje rozlišit mount a MQTT ready ve snapshotu nebo v událostech.
