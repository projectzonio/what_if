# ZONIO-REQ-006 — Samostatný dotykový twin a nativní MQTT reakce cílového FW

- Od What If, pro Zonio lane.
- Blokuje akceptaci [WI-088](../briefs/WI-088.md) pro samostatný zdroj stisku a kompatibilní MQTT vazbu.

## Stav

- `zonio_app/FW/zrfw/esp8266/d1_relay/simple_button/v4/FW_DOCUMENTATION.md:3–8` popisuje MQTT relé bez lokálního tlačítkového vstupu.
- `zonio_app/simulace/fw_twin_cpp/viz/link-bridge.mjs:31–32,149–171` vymezuje povolené triggery a cílové suffixy. Handoff doložil odmítnutí kombinace `press` a `cmd`.
- `zonio_app/FW/zrfw/esp8266/d1_relay/light_switch/v4/mqtt_callback.cpp:78–96` obsahuje příkazy relé. `FW/zrfw/esp32s3/blind_controller/v1/PROTOCOL.md:8–19` popisuje povely a zpětnou vazbu žaluzie.

## Požadavek

Doložit nativní FW twin samostatné dotykové jednotky s fyzickým stimulem a pozorovatelnou událostí stisku. Zpřístupnit podporované kanály, cílové akce a potvrzenou konfiguraci vazby se sandboxovými identitami. Doložit příjem kompatibilním cílovým FW a popsat omezení pro světlo i žaluzii. Retry stisku nebo přepnutí musí zachovat nejvýše jeden účinek.

## Hotovo, když

Reviewer ve What If spustí `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -Upstream viz -Oracle tools/whatif-workshop/oracle/touch-mqtt-inspector.json`. Uloží vazbu přes klikací tabulku, stiskne zdroj ve světě, doloží událost zdrojového twinu, přepravu a účinek cílového FW. Změna cíle a reload ponechají reakci pouze na aktuálním cíli. Lokální stimulace cílového relé je negativní kontrola.
