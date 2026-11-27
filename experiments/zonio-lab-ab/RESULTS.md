# WI-036 — Zonio Lab živé A/B měření (`ab_wi036_live`)

## Shrnutí
Po opravě `build_grow_led_v4.ps1` v `D:/workspace/zonio_app/simulace` (lokální commit `fdfb99a`, bez `git push`) byly přebuilděny `*_candidate.exe` binárky ze shodného FW schématu a proběhlo živé A/B měření `ab_wi036_live` v `tools/zonio-lab/` (`--duration-sec 30 --allow-partial-pass --seed wi036-ab-1`).

Obě větve (`baseline` i `candidate`) prošly Gate configem bez HTTP 500, nasbíraly `observations = 15` (`PARTIAL_PASS`) a celkový verdikt experimentu je **`PASS`**.

---

## Přesné příkazy

### 1. Rebuild `*_candidate.exe` v `D:/workspace/zonio_app/simulace/fw_twin_cpp/`
- `powershell -NoProfile -ExecutionPolicy Bypass -File build_grow_led_v4.ps1 -ExeName fw_twin_grow_led_v4_candidate.exe -ObjSubdir objGrowLedV4Candidate` (exit `0`)
- `powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -ExeName fw_twin_weather_candidate.exe -ObjSubdir objWeatherCandidate` (exit `0`, přebuilděno před odblokováním)

### 2. Živé A/B měření v `tools/zonio-lab/`
```powershell
node tools/zonio-lab/zonio-lab.mjs run-ab --experiment-id ab_wi036_live --duration-sec 30 --allow-partial-pass --seed wi036-ab-1 --out-dir D:/workspace/what_if-worktrees/claude-WI-036/artifacts/zonio-lab/soak-runs
```
(exit `0`, zdroj: `experiments/zonio-lab-ab/summary.json`)

---

## Binárky a SHA-256

| Role | Soubor | Velikost (B) | Čas změny | SHA-256 |
| --- | --- | ---: | --- | --- |
| Baseline FW | `D:\workspace\zonio_app\simulace\fw_twin_cpp\build\fw_twin_grow_led_v4.exe` | 646144 | 2026-10-06 13:33:03 | `ec7bd3e59125d2aa054493d5ea1e6a07cba5232a1d83c8b1e640374c8de484e9` |
| Candidate FW | `D:\workspace\zonio_app\simulace\fw_twin_cpp\build\fw_twin_grow_led_v4_candidate.exe` | 673792 | 2026-11-27 13:27:52 | `37a66156ab63d57cdbfb8a90993c551f247fc6d2202662ac6595e9439dcbdbaa` |
| Baseline Weather | `D:\workspace\zonio_app\simulace\fw_twin_cpp\build\fw_twin_weather.exe` | 630272 | 2026-08-16 14:48:12 | `aad9f4b332557a9c2de29f7887e2cd475019798b9cc94e087da3e47c5dc169fc` |
| Candidate Weather | `D:\workspace\zonio_app\simulace\fw_twin_cpp\build\fw_twin_weather_candidate.exe` | 651776 | 2026-11-27 13:10:12 | `ab9e8038ef98ab20b572d91c7c0df2ae5071b810ed15cc8a57cb635212816780` |

- `contractSha256` (shodný na obou větvích): `dc77ba7dfc915bd32fdab871118b7a2f0720a6c2d094272095691f7df98c3b84`

---

## Výsledky A/B běhu (`experiments/zonio-lab-ab/summary.json`)

- **Experiment ID:** `ab_wi036_live`
- **Seed:** `wi036-ab-1`
- **Idempotency key:** `run_grow_led_v4_feasible_20261127122803_3dc24e0e50fe4d7b__run_grow_led_v4_feasible_20261127122839_615225a346894492`
- **Verdikt:** `PASS` (`failureReasons: []`)

### Větve
| Metrika | Baseline | Candidate | Delta (`candidate - baseline`) |
| --- | --- | --- | --- |
| `runId` | `run_grow_led_v4_feasible_20261127122803_3dc24e0e50fe4d7b` | `run_grow_led_v4_feasible_20261127122839_615225a346894492` | — |
| `verdict` | `PARTIAL_PASS` | `PARTIAL_PASS` | — |
| `observations` | `15` | `15` | `0` |
| `meanTempC` | `22.014243500545184` | `22.014243500545184` | `0` |
| `meanPpfdUmolM2s` | `0` | `0` | `0` (`relMeanPpfdPct: null`) |
| `meanPwmPct` | `0` | `0` | `0` |
| `pwmChangesPerHour` | `0` | `0` | `0` |
| `warnCount` | `0` | `0` | `0` |
| `errorCount` | `0` | `0` | `0` |
| `lostSamples` | `0` | `0` | `0` |
| `safetyPenalty` | `0` | `0` | — |
| `stabilityPenalty` | `6.158654001750581` | `6.159365770987763` | — |
| `yieldNegReward` | `0` | `0` | — |
| `costPenalty` | `0` | `0` | — |
| `eventsSha256` | `8376cce22efec0f4cf1443ad6062fdb346155bd5f30bd491fa7bcd87203eba77` | `1da9e958456288b0d8c6c1527cbf89d3f12663adbb92472eb41a7f837aa3e629` | — |

---

## Meze krátkého 30s běhu a nezměřené položky
- Běh proběhl se zkrácenou délkou `--duration-sec 30 --allow-partial-pass` (`observations = 15` na každé větvi), proto jsou dílčí verdikty větví `PARTIAL_PASS` nikoli plný `PASS` 4,5h soaku.
- Během 30s okna zůstaly `meanPpfdUmolM2s = 0` a `meanPwmPct = 0` (`relMeanPpfdPct: null`).
- Prahy v `summary.json` nesou `provisional: true` („návrh, nezměřeno“, `architecture/workshop/ZONIO-AB-EXPERIMENT-PROTOCOL.md §2.3`).
- Plný 4,5h soak (`16200 s`) nebyl v rámci `WI-036` spuštěn a zůstává nezměřený.
