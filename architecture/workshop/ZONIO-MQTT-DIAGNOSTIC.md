# ZONIO-MQTT-DIAGNOSTIC (WI-083)

Živá reprodukce a diagnostika řetězce `//spawn` → nativní FW twin → Mosquitto → What If Workshop Server / Unity → Zonio web → nezávislý MQTT klient.

## 1. Revize a prostředí

- `what_if`: `626ffdc7b518311560109ec1e85972091fc7dc75` (větev `agent/claude/WI-083`)
- `zonio_app`: `45fd67c3ea5672346ece2e5fa7692938902abb4c`
- `zonio_app/simulace`: `436eca8368c7eb13fcfb546a61d07bbf419c8c2e`
- `zonio_app/FW`: `3e331d80f13d5069a4129d8a44305cbf5e3c0e3b`
- Klient build stamp: `39d3d4a15626ab81d62f8852801e852fb9d5ed9743025293bbb5be4a26e05f64` (`artifacts/wi015/build/whatif-build-stamp.json`)

### První přerušený článek prostředí (`-Upstream zonio`)

- Příkaz: `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/zonio-preflight.ps1` → **exit 3 (`INVALID RUN`)**
- Výstup: `[zonio-preflight] INVALID RUN (env_ip_mismatch): INVALID RUN: Zonio .env MQTT_BROKER_URL='192.168.1.100' does not match any local IPv4 [172.30.80.1 (vEthernet (Default Switch)), 172.24.112.1 (vEthernet (WSL)), 172.20.10.5 (Wi-Fi)].`
- Stav `zonio-stack status --profile sim`: exit 1 (`zonio-stack status (dev)`, `app: stale pid=16172`).
- Závěr prostředí: Celý stack `-Upstream zonio` (včetně Zonio webu na portu 3000) nelze spustit beze změny `.env` v `zonio_app`, protože **ZONIO-REQ-003** je stále otevřený (`agent_pool/shared/requests/README.md:16`). Diagnostika proto pokračovala z dostupných větví: živý `run-lab.ps1 -Upstream viz` + lokální Mosquitto (`127.0.0.1:1883`) a přímá sonda proti `01b-crypto-layer.js`.

## 2. Živá reprodukce cestou hráče (`-Upstream viz` + Mosquitto)

### 2.1 Výchozí oracle (`console-values-light.json`)

- Příkaz: `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -Upstream viz -Oracle tools/whatif-workshop/oracle/console-values-light.json -NoBuild`
- Výsledek: **PASS** (exit 0, 33/33 kroků, run `20261205-170731-console-values-light`).
- Jednotka: `u_8d119c9ee76e` (`light:i1`), `button press` přepnul `relay OFF -> ON -> OFF`, `//values` potvrdil stav, `//remove` uklidil.

### 2.2 Diagnostický scénář 2× `light` + `blind` (`zonio-mqtt-diag.json`)

- Příkaz: `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -Upstream viz -Oracle tools/whatif-workshop/oracle/zonio-mqtt-diag.json -NoBuild`
- Výsledek: **PASS** (exit 0, 48/48 kroků, run `20261205-170946-zonio-mqtt-diag`, `player.ui.log:1-134`, `server-requests.log:1-10`).
- Pozorované entity:
  1. `light:i1` (`u_4f61fcc5d59f`, slot `f0-s0`): `//spawn light` → `relay OFF` → `//control u_4f61fcc5d59f button press` → `relay ON`, `//values` popup `relay = ON`.
  2. `light:i2` (`u_13b98ee7e784`, slot `f0-s1`): `//spawn light` → `relay OFF` → `//control u_13b98ee7e784 button press` → `relay ON`, `//values` popup `relay = ON`.
  3. `blind:i3` (`u_c0ae3b0dcf67`, slot `f0-s2`): `//spawn blind` → `position 100 % target 100 % travel_ms 2000 ms motion IDLE` → `//control u_c0ae3b0dcf67 button press` → `motion CLOSING` (`70 %` → `20 %`) → druhý `button press` → `motion OPENING` (`15 %` → `65 %` → `100 % IDLE`).

**Nález z klientského oracle (pro WI-084):**
- Při prvním běhu `zonio-mqtt-diag` (run `20261205-170855-zonio-mqtt-diag`, **FAIL** na kroku 26) se ukázalo, že po `//spawn light` druhé jednotky Unity přestaví všechny štítky a zapíše do `player.ui.log` řádek `unit label u_4f61...: light:i1 | ... relay ON` dřív, než dorazí první telemetrie pro `light:i2` (`[zastaralé] bez dat`). Kontrola `uiLog~relay ON` v oracle proto falešně zasáhla první jednotku, zatímco `//values u_516b7a10f47e` otevřel popup se stavem `zastaralé (stale)` (telemetrie pro `i2` dorazila až o 5 s později).

## 3. Identita, broker, session a publikace FW (živá MQTT sonda)

Sonda `tools/whatif-workshop/zonio-mqtt-probe.mjs` (commitnutý vzorový log `agent_pool/agents/claude/logs/WI-083-mqtt-probe.json`, čerstvé běhy zapisují do `artifacts/tmp/zonio-mqtt-probe/<runId>/probe-result.json`) spustila `viz/server.mjs` + `WhatIf.Workshop.Server` nad stejným Mosquittem (`127.0.0.1:1883`) a vytvořila 2× `light` + 1× `blind` přes `POST /v0/zonio/units`. Mapování `light/1` / `light/2` / `blind/1` ↔ `simInstanceId` (`i1..i3`) a `chipId` závisí na pořadí spawnu v konkrétním běhu (níže hodnoty z prvního běhu; v opakovaném běhu např. `light/1` = `i1` / `0xB00001`, `light/2` = `i2` / `0xB00002`, `blind/1` = `i3` / `0xB00003`):

| Veličina | `blind` (`i1` v 1. běhu) | `light` #1 (`i2` v 1. běhu) | `light` #2 (`i3` v 1. běhu) | Zdroj |
| --- | --- | --- | --- | --- |
| `unitId` | `u_d25f6ab8e718` | `u_d5bba544ed83` | `u_d11117642683` | `WI-083-mqtt-probe.json` |
| `simInstanceId` | `i1` | `i2` | `i3` | `viz/server.mjs:417` |
| `sessionId` | `default` | `default` | `default` | `viz/server.mjs:696-708` |
| Generace běhu (`runId`) | `run_20261205_..._default` | `run_20261205_..._default` | `run_20261205_..._default` | `POST /v0/zonio/units` |
| Syntetický `chipId` (`viz`) | `0xB00001` (`11534337`) | `0xB00002` (`11534338`) | `0xB00003` (`11534339`) | `viz/server.mjs:442` |
| Skutečný `deviceId` v FW nonce | `0xB0000100` (`chipId << 8` přes `getEfuseMac() >> 16`) | `0xB00002` | `0xB00003` | `Arduino.cpp:612`, `blind_controller/v1/v1.ino:8-16` |
| `baseTopic` | `zonio/sim/fw_twin/blind/1` | `zonio/sim/fw_twin/light/1` | `zonio/sim/fw_twin/light/2` | `viz/server.mjs:418,459` |
| Crypto protokol | `aes-ctr-hmac-v2` (`deviceId = chipId << 8`) | `aes-ctr-hmac-v2` (`deviceId = chipId`) | `aes-ctr-hmac-v2` (`deviceId = chipId`) | `viz/mqtt-codec.mjs:19-48` |
| Skutečné FW publikace | `/status` (116 B), `/state` (24 B), `/position` (65 B) | `/status` (189 B), `/state` (23 B) | `/status` (189 B), `/state` (23 B) | `WI-083-mqtt-probe.json` |

- **Broker:** `127.0.0.1:1883`, vyžaduje autentizaci (`authConfigured: true`); anonymní klient je odmítnut (`Connection refused: Not authorized`).
- **Pozorování retained zpráv:** Na brokeru leží starší retained zprávy pod `zonio/sim/fw_twin/...` i `zonio/sim/v4/<uuid>/...` z předchozích běhů (`retain: true`). Nově mountnuté twiny publikují s `retain: false`, takže při reconnectu nebo novém odběrateli po spawnu hrozí čtení starého retained stavu nebo žádný stav.
- **Poznámka k `viz` snapshotu:** `/api/sessions/default/snapshot` neexportuje `chipId` (`deviceId`) ani `baseTopic` v položce instance (`chipIdHex: null` při čtení ze snapshotu), takže externí konzument bez znalosti interního vzorce `0xB00000 + globalNum` (`viz/server.mjs:442`) `deviceId` ani nezjistí.

## 4. Ověření klientů a přesné přerušené články

### 4.1 Nezávislý MQTT klient na stejném brokeru (`127.0.0.1:1883`)

| Testovaný krok | Broker ACK | Reakce cílového FW | Stav druhého `light` / read model | Příčina |
| --- | --- | --- | --- | --- |
| Anonymní `connect` | odmítnuto (`Not authorized`) | — | — | Broker vyžaduje přihlašovací údaje z `.env` (`zonio_app`) |
| Plaintext `ON` → `zonio/sim/fw_twin/light/1/cmd` | `PUBACK` | **0 reakce** (`light1StatePublishes: []`) | beze změny | FW vyžaduje `AES-128-CTR + HMAC-SHA256/16` s `SHARED_AES_KEY` |
| Crypto v1 (`deviceId=0`) `ON` → `.../light/1/cmd` | `PUBACK` | **0 reakce** (`light1StatePublishes: []`) | beze změny | FW používá **crypto v2** (`deviceId = chipId = 0xB00002`), nonce s `deviceId=0` odmítne |
| Crypto v2 (`deviceId=0xB00002`) `ON` → `.../light/1/cmd` | `PUBACK` | **PASS:** publikováno `light/1/state` = `"ON"` | `light/2` nedotčeno | Plně funkční po předání správného `deviceId` a `SHARED_AES_KEY` |
| Crypto v2 (`deviceId=0xB00002`) `OFF` → `.../light/1/cmd` | `PUBACK` | **PASS:** publikováno `light/1/state` = `"OFF"` | `light/2` nedotčeno | Dtto |
| Crypto v2 (`deviceId = chipId`, např. `0xB00003`) `SET 50` + `STOP` → `.../blind/1/cmd` (čekání na `status`/`position`, okno 10 s) | `PUBACK` | **0 reakce** | `blind/1` beze změny | **První přerušený článek pro `blind`:** `Arduino.cpp:612` vrací `getEfuseMac() = (chipId << 24) \| 0x001122`, a `blind_controller/v1/v1.ino:8-16` bere `mac >> 16` (`chipId << 8`, tedy `0xB0000300`). S `0xB00003` proto `zrtDecodeServerPayload` v `mqtt_callback.cpp:21-27` paket zahodí (`[MQTT] rejected command payload`). |
| Crypto v2 (`deviceId = chipId`, bez HMAC) `SET 25` → `.../blind/1/position/set` (okno 3 s) | `PUBACK` | **0 reakce** | `blind/1` beze změny | Na rozdíl od tabulky v `PROTOCOL.md:12` má `position_set` v `app_blind_manifest.cpp:9` příznak `ZRT_TOPIC_FLAG_FW_TO_FW` a `mqtt_callback.cpp:14-18` volá `blindDecodePeerPayload(..., zrtDecryptFwPayloadHmac)` (`blind_peer_policy.h:13-21`), která vyžaduje plný HMAC i směr `FW_TO_FW`. |
| Crypto v2 (`deviceId = chipId << 8`, např. `0xB0000300`) `SET 50`, pak `SET 0` + `STOP` → `.../blind/1/cmd` | `PUBACK` | **PASS:** `CLOSING` (`100 -> 50 IDLE`), poté `SET 0` (`50 -> 40`) + `STOP` → `IDLE` (`position: 40, target: 40`) | `light` nedotčeny | Po opravě `deviceId` na `chipId << 8` (`0xB0000300`) FW `blind` plně reaguje i dešifruje `/status`, `/state`, `/position`. |

### 4.2 Zonio web (`01b-crypto-layer.js`)

Přímé volání `resolveCryptoContext` a `mqttDecrypt` z `D:/workspace/zonio_app/vanilla_v1.11/src/server/blocks/01b-crypto-layer.js:189-237` nad živým paketem `zonio/sim/fw_twin/light/1/state`:
- `resolveCryptoContext('zonio/sim/fw_twin/light/1/state')` vrátilo:
  `{ ok: true, protocol: "aes-ctr-hmac-v1", deviceId: 0, keyScheme: "fleet", controller: null }`
- `resolveCryptoContext('zonio/sim/fw_twin/blind/1/position')` vrátilo totéž (`protocol: "aes-ctr-hmac-v1", deviceId: 0, controller: null`).
- `mqttDecrypt(payload, 'zonio/sim/fw_twin/light/1/state')` vrátilo:
  `{ ok: true, hmacVerified: true, deviceIdUsed: 0, payload: "Ws" }` (binární nesmysl místo `"ON"`/`"OFF"`!).
- **Důvod:** `01b-crypto-layer.js:212` hledá vlastníka topicu výhradně v `controllers.db` (`cache.controllers`). Seeded twiny ze `fw.mount` v `controllers.db` nejsou, takže Zonio web tiše spadne zpět na `v1 (deviceId=0)` — HMAC projde (sdílený `SHARED_AES_KEY`), ale dešifrovaný stav je binární smetí a odchozí `mqtt:publish` příkaz z webu (`deviceId=0`) FW ignoruje.

## 5. Rozlišení tříd příčin a hranice pro WI-084 / WI-085

| Třída příčiny | Stav v reprodukci | Rozhodnutí / hranice |
| --- | --- | --- |
| **Prostředí (`-Upstream zonio`)** | **PŘERUŠENO (1. článek pro `-Upstream zonio`):** `.env` `MQTT_BROKER_URL=192.168.1.100` neodpovídá lokální IPv4. | Vyžaduje **ZONIO-REQ-003** před live akceptací `-Upstream zonio`. |
| **Liveness / publikace FW** | **OK:** Seeded `light` i `blind` se po `fw.mount` reálně připojí k Mosquittu a publikují šifrovaný stav. | Nechybí publikace; chybí rozlišení `mount accepted` vs `MQTT ready` v read modelu (`ZonioUnitRegistry` značí `online` před první telemetrií). |
| **Dekódování a šifrování** | **PŘERUŠENO (1. funkční článek pro externí klienty):** Twiny mluví **crypto v2** (`deviceId = 0xB00000 + n`), ale `01b-crypto-layer.js` bez záznamu v `controllers.db` používá `v1 (deviceId=0)`. Obecný MQTT klient nemá klíč ani `deviceId`. | Vyžaduje **ZONIO-REQ-005** (sandboxový resolver identity v Zonio webu + normalizované sandboxové MQTT rozhraní nad Zonio backendem pro obecné klienty). |
| **Discovery & session** | **PŘERUŠENO:** What If předpokládá `default` session (`viz/server.mjs:696`), `viz` snapshot nevrací `chipId`/`baseTopic`, a na brokeru zůstávají cizí retained zprávy. | Vyžaduje **ZONIO-REQ-004** (scoped session lifecycle, generace běhu, korelace Gate MAC, čistý snapshot metadat) pro **WI-084**. |
| **Mapování příkazů** | **OK pro crypto v2**, **CHYBÍ pro obecný dashboard:** Natívní FW přijímá `ON`/`OFF` (`light`) a `OPEN`/`CLOSE`/`STOP`/`SET n` (`blind`). Obecný dashboard potřebuje normalizovaný command topic (bez retain) a potvrzení efektu oddělené od broker `PUBACK`. | Součást kontraktu pro **ZONIO-REQ-005** a **WI-085**. |
| **Read model What If** | **PARTIAL:** Po spawnu značí `online` ještě před první MQTT zprávou (`[zastaralé] bez dat`); po první zprávě aktualizuje správně podle `simInstanceId`. | Opravit stavový automat v **WI-084** (`mount accepted` → `mqtt ready` → `online`). |

## 6. Určení podmíněných `ZONIO-REQ`

Všechny tři podmíněné požadavky v `agent_pool/shared/requests/` jsou **skutečně potřeba**:
1. **ZONIO-REQ-003** (`sync-bench-ip.js` / `.env` při spuštění): blokuje `-Upstream zonio` v `zonio-preflight.ps1`.
2. **ZONIO-REQ-004** (scoped session + generace běhu + Gate MAC korelace): nutný pro **WI-084** (dnes AI Bridge drží natvrdo `default` session a nevrací `chipId`/`baseTopic` ve snapshotu).
3. **ZONIO-REQ-005** (sandboxový resolver v `01b-crypto-layer.js` + normalizované sandboxové MQTT rozhraní pro obecné dashboardy): nutný pro **WI-085** (dnes Zonio web dekóduje `light/blind` jako `v1` smetí a obecný MQTT klient nemá čitelný kontrakt).

## 7. Návrh normalizovaného sandbox MQTT kontraktu (pro ZONIO-REQ-005 / WI-085)

- **Prefix session a generace:** `zonio/sim/dash/s/<sessionId>/g/<genId>/u/<unitId>/...` (oddělené od nativního `zonio/sim/fw_twin/...`, vše uvnitř `zonio/sim/...`).
- **Discovery & metadata** (`.../meta`, `retain: true`, při `remove`/stopu vyčistit prázdným retained payloadem): `{ schema: "zonio-dash-v1", sessionId, genId, unitId, simInstanceId, family, capabilities, commands }`.
- **Normalizovaný stav** (`.../state`, `retain: true` v rámci generace): `{ ts, quality: "ok"|"stale"|"unreadable", source: "fw-mqtt", values: { relay: "ON"|"OFF" } | { position, target, motion } }`.
- **Příkazy** (`.../cmd`, **bez retain**): JSON `{ cmdId, action: "ON"|"OFF" | "OPEN"|"CLOSE"|"STOP"|"SET", value? }`; adaptér v Zonio backendu přeloží na nativní crypto-v2 rámec pro cílový `chipId` a publikuje `.../cmd/ack` (`accepted` vs `applied` podle potvrzené reakce FW).

## 8. Příkazy pro zopakování nezávislých MQTT kroků

```powershell
# 1. Preflight (prokáže INVALID RUN env_ip_mismatch pro -Upstream zonio, exit 3)
powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/zonio-preflight.ps1

# 2. Živý oracle 2x light + 1x blind proti viz + Mosquitto
powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -Upstream viz -Oracle tools/whatif-workshop/oracle/zonio-mqtt-diag.json -NoBuild

# 3. Nezávislý MQTT odběr (vyžaduje heslo z zonio_app .env; anonymní klient selže s Not authorized)
& "C:\Program Files\mosquitto\mosquitto_sub.exe" -h 127.0.0.1 -p 1883 -u <MQTT_USER> -P <MQTT_PASS> -t "zonio/sim/#" -v

# 4. Kompletní živá sonda (anonymní reject, plaintext/v1 reject, v2 ON/OFF na light/1, blind/1 s chipId vs chipId<<8 a position/set, Zonio web resolver)
node tools/whatif-workshop/zonio-mqtt-probe.mjs
```
