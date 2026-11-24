# What If — follow-ups (review findings without a ticket)

## Z review WI-006 (2026-11-24)
- B1/B2/B4 citují OQ vypuštěné v USER_DECISIONS (MB §7 K8): B1:82, B2:74, B2:93, B4:113-126. Úklid blokátorů.
- `integration/INTEGRATION_ROADMAP.md` (16 odkazů) a `integration/DEPENDENCY_GRAPH.md` (3) citují zakázané W0N. Přepsat z MB, nebo označit jako zastaralé.
- `architecture/README.md` odkazuje na neexistující soubory a na `audit/W10_ROUND2_PROMPT.md`. Aktualizovat na MB + blokátory.
- Pojmenování K1–K3 (`StreamKey`, `HistoryKey`, generace ostrova) propsat do B2/B3/B4 (wiki `planetary-engine-research` už má).

## Z review WI-015 (2026-11-24)
- race_game `Directory.Build.props` (`ArtifactsPath = artifacts/`) vyřadí zdroje pod `artifacts/` z globu — past pro každý další what_if -> race_game DLL sync (zdroj rozbalovat mimo repo, WI-015 používá `D:/workspace/dev-cache/`).
- race_game `Packages/manifest.json` nemá modul `screencapture`; snímky přes `ReadPixels` (patří do race_game wiki `unity-build-pipeline`).
- Klient Dílny kreslí jen aktuální patro, sloty se nekreslí, WebSocket `occupant-moved` se jen loguje (v0 = jeden hráč).
