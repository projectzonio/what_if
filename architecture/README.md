# Architektura Planetary Engine

Složka drží sjednocenou architekturu Planetary Engine postavenou výhradně nad `research/gpt/` (`final_for_orchestrator.md` a `gpt01..08.md`), kandidátní kontrakty čtyř architektonických blokátorů a protokol Dílny. Rozhodnutí a jejich aktuální stav eviduje `decisions/DECISION_LOG.md`, ADR jsou v `decisions/ADR/`.

## Obsah složky

| Soubor | Obsah | Stav |
| --- | --- | --- |
| `MASTER_BASELINE.md` | Sjednocená architektura: vlastnictví (§2), sdílené kontrakty (§3), registr PE-001..020 (§4), rozpory C-01..09 (§5), INT-01..12 (§6), K1–K9 (§7), R1–R8 (§8), validační plán V1–V8 (§9), rozhodnutí uživatele (§10) | Návrh baseline (WI-006; §5/§8/§10 srovnané s `DECISION_LOG.md` ve WI-023) |
| `blockers/B1-cross-island-interaction.md` | B1: Autorita interakce mezi nezávisle vlastněnými fyzikálními ostrovy (PE-017) | Kandidátní kontrakt (WI-018) |
| `blockers/B2-causal-recovery.md` | B2: Kauzálně konzistentní obnova více regionů (PE-013) | Kandidátní kontrakt (WI-004) |
| `blockers/B3-mutation-activation.md` | B3: Aktivace mutací a závislých fyzikálních reprezentací (PE-011) | Kandidátní kontrakt (WI-019) |
| `blockers/B4-cross-domain-transitions.md` | B4: Přechody mezi doménami, transakce a větvení (PE-014, PE-018, PE-019) | Kandidátní kontrakt (WI-005) |
| `contracts/PLANET_SECTOR.md` | Kontrakt sektoru planety: identita generátoru, obsah, hash po bajtech, životní cyklus, testy T1–T8, navazující tickety | Accepted D-033 (WI-024) |
| `workshop/PROTOCOL-v0.md` | Protokol Dílny v0 | Návrh pro Dílnu |

## Doporučené pořadí čtení

1. `MASTER_BASELINE.md` (§1–§3 pro společný model vlastnictví a kontrakty, §4–§10 pro stavy a otevřené body).
2. `decisions/DECISION_LOG.md` a `decisions/ADR/` pro závazný stav rozhodnutí uživatele.
3. `blockers/B1-cross-island-interaction.md` → `B2-causal-recovery.md` → `B3-mutation-activation.md` → `B4-cross-domain-transitions.md` pro detaily kandidátních kontraktů a validačních scénářů V1–V8.
4. `integration/INTERFACE_CONTRACTS.md` (index kontraktů přepsaný ve WI-006) a `workshop/PROTOCOL-v0.md`.
