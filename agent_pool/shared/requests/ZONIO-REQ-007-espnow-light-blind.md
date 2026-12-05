# ZONIO-REQ-007 — Nativní ESP-NOW spojení dotykové jednotky se světlem a žaluzií

- Od What If, pro Zonio lane.
- Blokuje akceptaci [WI-089](../briefs/WI-089.md) u obou cílových rodin. Navazuje na kontrakt dotykového twinu ZONIO-REQ-006.

## Stav

- `zonio_app/wiki/entity/ambient-light-controller-espnow.md:62–75,81–109` popisuje nativní ESP-NOW cestu pro ambientní světlo. Stejná schopnost pro dvojici dotyková jednotka → světlo nebo žaluzie v předání doložená nebyla.
- `zonio_app/FW/zrfw/esp8266/d1_relay/light_switch/v4/esp_config.h:125–146` a `FW/zrfw/esp32s3/blind_controller/v1/PROTOCOL.md:8–19` popisují existující MQTT kontexty. Nativní rádiový model je třeba ověřit zvlášť.

## Požadavek

Zpřístupnit a ověřit v simulaci nativní zdrojovou událost, konfiguraci peeru a rádiového kanálu a skutečný přijímací efekt u `light` a `blind`. What If potřebuje potvrzené schopnosti obou konců, čtení konfigurace zpět a pozorovatelnou stopu nativní trasy. Rozlišit odmítnutí nesprávného peeru od nesprávného kanálu.

## Hotovo, když

Reviewer ve What If spustí `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -Upstream viz -Oracle tools/whatif-workshop/oracle/touch-espnow-inspector.json`. Pro obě cílové rodiny světový stisk po nastavení správného peeru a kanálu změní stav přes nativní ESP-NOW. Chybný peer a chybný kanál ve dvou samostatných kontrolách nezmění cílový stav a UI zobrazí důvod. Trace dokládá skutečnou rádiovou trasu bez MQTT fallbacku.
