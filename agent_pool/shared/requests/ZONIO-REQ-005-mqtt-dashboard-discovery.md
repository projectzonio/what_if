# ZONIO-REQ-005 — Sandbox identity, discovery a stav pro Zonio web a MQTT dashboard

- Od What If, pro Zonio lane.
- Blokuje externí klienty v [WI-085](../briefs/WI-085.md), pokud WI-083 potvrdí mezeru.
- Připraveno k předání po WI-083. Rozsah vymezí první přerušené místo v měřené trase.

## Stav

- `zonio_app/vanilla_v1.11/src/server/blocks/08-mqtt-socketio.js:394–399` předává `mqtt:publish` backendu. `01b-crypto-layer.js:189–238` odvozuje crypto kontext z topicu a identity. Čtecí proxy obsluhuje `src/server/ai-bridge-routes.js:310–389`.
- `zonio_app/simulace/fw_twin_cpp/viz/server.mjs:314–395,412–466` sleduje sandboxový broker a přiděluje identitu twinu. Dřívější [ZONIO-REQ-001](ZONIO-REQ-001-fw-lab-tap-deviceid.md) řešil lab tap. Přístup externích klientů ke stejnému hernímu spawnu ověří WI-083.

## Požadavek

Ověřit nativní sandboxový resolver a doplnit zjištěnou mezeru. Zonio web a nezávislý klient mají dohledat entitu podle potvrzené session, generace a logického ID. Pokud běžný klient nemá čitelný nativní formát, zpřístupnit verzované normalizované sandbox MQTT schéma nad existujícím Zonio backendem a Mosquittem. Podporované akce vedou do stejného nativního FW. Dát k dispozici metadata, původ a kvalitu stavu, povolené akce, pravidla ACL, zánik retained stavu a výsledek odlišující odeslání od potvrzené reakce. Příkazy se neretainují. Přesné topicy vycházejí z ověření proti stávající infrastruktuře.

## Hotovo, když

Reviewer ve What If zopakuje `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -Upstream zonio -Oracle tools/whatif-workshop/oracle/zonio-external-dashboards.json` a klientské kroky WI-085. Web na telefonu i nezávislý MQTT klient na shodném brokeru najdou herní `light` a `blind`, ovládají ON/OFF, polohu a STOP. Příkaz, cílový FW a čerstvá stavová zpráva souhlasí s Dílnou. Ověřit i pozdní připojení, reconnect, ukončený twin a starý retained stav.
