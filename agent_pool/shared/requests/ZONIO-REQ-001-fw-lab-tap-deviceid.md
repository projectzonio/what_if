# ZONIO-REQ-001 — fw-lab MQTT tap: dešifrovat crypto v2 s deviceId instance

- **Od:** what_if orchestrátor, 2026-12-01 (verdikt uživatele „A“ k WI-064, `agent_pool/shared/orchestrator-state.md` § Decisions inbox).
- **Pro:** zonio lane (repo `D:/workspace/zonio_app`; what_if do něj nezapisuje). Předává uživatel / AI dohled — `zonio_app` nemá pool v pool-supervisoru.
- **Blokuje:** WI-064 acceptance 1 a 3 (`light` relay ON/OFF čitelně), živý PASS `tools/whatif-workshop/telemetry-check.ps1`.

## Stav (ověřeno 2026-12-01, `zonio_app` read-only)
- `simulace/fw_twin_cpp/viz/server.mjs:332` — tap volá `decodeForDisplay(payload)` bez deviceId (v review WI-064 to byl řádek `:323`, soubor se mezitím posunul).
- `simulace/fw_twin_cpp/viz/mqtt-codec.mjs:76-85` — `decodeForDisplay(payload, key = SHARED_AES_KEY, deviceId = 0)`; s deviceId 0 crypto v2 payload nedešifruje → `{ plain: null, enc: 'binary' }`.
- `simulace/fw_twin_cpp/viz/test/mqtt-codec-v2.test.mjs:27-30` — v2 bez deviceId → `null` (chování je testované, ne náhoda).
- Dotčené rodiny (crypto v2): `light`, `blind`, `contact_c3`, `ambient_light`. Weather (v1) je čitelný už teď.

## Požadavek
1. Tap v `viz/server.mjs` volá `decodeForDisplay(payload, key, deviceId)` s deviceId instance, která topic vlastní (FW ho hlásí v logu `[SEC] crypto v2, deviceId 0x…`; instance je známa z `instanceId`/topic `zonio/sim/fw_twin/<family>/<n>`).
2. Test v `viz/test/`: v2 payload z instance s deviceId ≠ 0 → `plain` čitelný; neznámá instance → dál `null` (nikdy tichý nesmysl).
3. Tvar události `mqtt.publish` (`data: { topic, enc, plain, len, retain }`) beze změny — what_if server WI-064 ho čte tak, jak je.

## Hotovo, když
`run-lab.ps1 -Upstream viz` + `telemetry-check.ps1` (what_if) ukáže u `light` po `button press` relay ON/OFF s `telemetryQuality=ok`. Reviewer what_if to spustí sám (PD-009) a pak WI-064 schválí.

## Uzavřeno 2026-12-02 (orchestrátor what_if)
- **Zonio:** simulace `8aadd31` (tap `mountInstance()` zachytí `[SEC] crypto v2, deviceId 0x…` → `inst.deviceId`, `decodeForDisplay` zkusí deviceId vlastníka, pak 0), `de94804` (stejná mezera v `link-bridge.mjs` a `world/mqtt-output-binding.mjs`). Zonio wiki `wiki/concept/crypto-protocol-v2-chip-id-nonce.md` § „FW Twin Lab MQTT tap“ (zonio_app `5b30ee2`, `c373457`). Obojí na HEAD simulace `436eca8` (`git merge-base --is-ancestor 8aadd31 HEAD`).
- **Výsledkový test (reviewer sám):** `telemetry-check.ps1 -CheckStale` ve worktree WI-064 → exit 0 `VERDICT PASS` (`light relay OFF -> ON; quality=ok`, weather `temp=25.5 ok`, stale 13,3 s). WI-064 schválen (`agent_pool/shared/reviews/WI-064.md`).
- **Dopady zpět:** weather je v labu dnes v28 (crypto v2) a parser ho čte; light v4 (`8280b9b`) zrušil vlastní `<base>/presence|lux` a lab `link-bridge` radar→light je s v4 mrtvý (zonio wiki, otevřené u nich) — relevantní pro tickety, které linkují světlo (WI-066/WI-072 brief). Postup požadavků: `agent_pool/shared/requests/README.md`.
