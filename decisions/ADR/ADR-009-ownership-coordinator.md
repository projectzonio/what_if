# ADR-009: Ownership Coordinator a fencing

- **Stav:** Proposed (conditional) — podmínky: validace V3 a V5 (MB §9), benchmark Ownership (`research/gpt/final_for_orchestrator.md:893-905`), otevřené pořadí fencingu K9/R7 · DECISION_LOG (`decisions/DECISION_LOG.md`): žádné D (K9/R7 otevřené)
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-012 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-01 epochy vlastnictví, C-05 sémantika migrace (`research/gpt/final_for_orchestrator.md:540-545`, `:564-569`); R7 pořadí fencingu (MB §8)
- **Blokátor:** B1 (grant ostrova), B2 (`AuthorityState`), B3 (`RegionStamp`)
- **Validace:** V3 Autorita, V5 Determinismus a obnova (MB §9)
- **Podklad:** MB §1.1, §2.1, §3.4, §5, §7 (K1–K3, K9), §8 (R7)

## Kontext

- Ownership Coordinator je primární autorita vlastnictví regionů a řídí fencing (Final §1.3, `research/gpt/final_for_orchestrator.md:117`, `:248`; MB §1.1).
- Vlastnictví potřebuje fencing tokeny, identifikátory inkarnace a explicitní generace přenosu (`research/gpt/final_for_orchestrator.md:491`).
- Registr autorit potřebuje atomické změny epoch, aniž by se Node.js stal povinnou závislostí každého ticku. Konkrétní mechanismus konzistence a trvanlivosti vlastnictví ostrova je otevřený (`research/gpt/gpt03.md:915-920`).

## Rozhodnutí (navrhované)

1. **Tři oddělené operace:** `RegionHandoff` (region mění proces), `EntityTransfer` (entita nebo celý ostrov mění regionální vlastnictví), `DomainHandoff` (entita mění doménu bez nutné změny regionu). Nesmí se slít do jedné „migrace“ (Final §3.4, `research/gpt/final_for_orchestrator.md:482-489`; C-05, `:564-569`).
2. **Tři fencingové identity** (C-01): regionální `owner_epoch` (B3 `RegionStamp`, B3:13), grant ostrova `island_generation` + `authority_epoch` (B1:15), `entity_generation` (B1:15, B3:13, B4:19). Každá je instance B2 `AuthorityState.OwnerEpoch` pro svůj `AuthorityKind` (B2:17; MB §2.1 bod 3).
3. **Pojmenování (MB §7):** `StreamKey = (HistoryKey, AuthorityKind, AuthorityId, Generation)`. Regionální proud B3 je případ `AuthorityKind = Region` s doplněnou `Generation` (K1). Generace ostrova se jmenuje `island_generation` (K3). `timeline_id ≡ BranchId` v `HistoryKey` (K2).
4. **Podmíněný commit proti aktuální epoše** pro zápis i publikaci. Historická epocha v záznamu dokládá jen tehdejší oprávnění (MB §2.1 bod 6; B2:17, B2:27; B1:23; B3:13; B4:19).
5. **Lease běží ve `WallClock`.** Warp času lease neruší (`research/gpt/final_for_orchestrator.md:853`; MB §2.1 bod 7; ADR-001).
6. **Fencing účinný při commitu i publikaci** před povolením nových zápisů. Přesný atomický protokol zůstává otevřený (MB §7 K9; B2:72).
7. **Koordinátor není per-tick závislost.** Řídicí rovina (Node.js) drží registr. Autoritativní simulace zůstává v runtime (`research/gpt/gpt03.md:915-920`; `research/gpt/final_for_orchestrator.md:48-104`).
8. **Zamítnuto:** jedna generická operace „migrace“ (MB §4.1).

## Důsledky

- Přenos ostrova je atomický převod grantu s úplným stavem solveru (`research/gpt/final_for_orchestrator.md:491-493`; B1:19, B1:40). Zbývá atomický přenos závislého stavu přes regiony (MB §5 C-05; B4:89).
- Fyzikální autorita ostrova a vlastnictví regionu jsou oddělené (ADR-006). Regionální vlastník nepotvrzuje fyzikální účinek za ostrov (B1:23).
- Benchmark Ownership: obnova lease a režie migrace (`research/gpt/final_for_orchestrator.md:893-905`). Nezměřeno.

## Rozpor ve zdrojích (R7, K9)

Pořadí kroků fencingu při migraci: GPT-07 §F.10 (`research/gpt/gpt07.md:906-927`) a §D.6 (`:399-419`) proti GPT-01 §F.10 (`research/gpt/gpt01.md:1023-1046`). MB nechává rozpor otevřený a požaduje jen účinný fencing při commitu i publikaci (MB §7 K9, §8 R7; B2:72).

## Stav

**Proposed (conditional).** PE-012 je ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:818`). V UD žádné rozhodnutí uživatele přímo neblokuje tento ADR. Přijetí podmiňuje V3 (bez duplicitní autority; `:859-864`), V5 (bez commitu staré epochy; `:871-876`) a uzavření K9/R7. Přijetí dělá jen uživatel.

## Otevřené body

- Šablona doporučovala „fenced ownership s konzistentním registry“. Směr odpovídá bodům 2–7. Konkrétní mechanismus konzistence a trvanlivosti registru `research/gpt` nevybírá (`research/gpt/gpt03.md:915-918`).
- Synchronizace monotónních hodin a prahy driftu mezi uzly vyžadují výzkum infrastruktury (`research/gpt/gpt01.md:1360-1366`).

## Zdroje

- `research/gpt/final_for_orchestrator.md:48-104`, `:117`, `:248`, `:482-493`, `:540-545`, `:564-569`, `:818`, `:853`, `:859-876`, `:893-905`
- `research/gpt/gpt03.md:915-920`; `research/gpt/gpt07.md:399-419`, `:906-927`; `research/gpt/gpt01.md:1023-1046`, `:1360-1366`
- B1:15, B1:19, B1:23, B1:40; B2:17, B2:27, B2:72; B3:13; B4:19, B4:89
- MB §1.1, §2.1, §3.4, §4.1, §5, §7, §8
