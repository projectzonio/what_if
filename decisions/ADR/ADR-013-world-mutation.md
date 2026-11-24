# ADR-013: Mutace světa — commit, konvergence, aktivace

- **Stav:** Accepted — USER-005 (první verze: stavby v jednom regionu) a USER-004 (ekonomická transakce v regionálním žurnálu) (`decisions/USER_DECISIONS.md:18-19`); kontrakt B3 zůstává Proposed (conditional) do V4 (viz `## Stav`) · DECISION_LOG (`decisions/DECISION_LOG.md`): D-023, D-024
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-011 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-04 sémantika revizí (`research/gpt/final_for_orchestrator.md:556-561`); INT-03; R4 `WorldRevision` (MB §8)
- **Blokátor:** B3 (`architecture/blockers/B3-mutation-activation.md`, kandidátní kontrakt)
- **Validace:** V4 Mutace — hlavní brána B3:87 (MB §9)
- **Podklad:** MB §2.1 bod 4, §3.7, §5 (C-04), §6 (INT-03), §7 (K1, K2, K7)

## Kontext

- Mutace má tři oddělené fáze: autoritativní commit, konvergence odvozeného stavu a provozní aktivace (Final §2.5, `research/gpt/final_for_orchestrator.md:259-275`).
- Mutace zapisuje strukturální fakt a revize. Kolize staví Physics, projekce Environment, průjezdnost Navigation, verze publikuje Replication (`research/gpt/final_for_orchestrator.md:276-290`).
- **Rozpor ve zdrojích (R4):** GPT-04 uvádí `WorldRevision` v rozsahu světa nebo větve (`research/gpt/gpt04.md:992-1030`) a GPT-05 §F9 „exact world revision“ (`research/gpt/gpt05.md:744-758`). Final §3.5 odmítá univerzální skalár (`research/gpt/final_for_orchestrator.md:494-505`), stejně jako GPT-05 §F6 (`research/gpt/gpt05.md:630-702`). MB přebírá výklad B3:22: `WorldRevision` je strukturální složka `RevisionVector`.

## Rozhodnutí

0. **Rozsah první verze (Accepted — USER-005, USER-004).** První verze přijímá jen stavby v jednom regionu; víceregionální stavba přijde až s obnovitelným transakčním protokolem (PE-018, ADR-014) (`decisions/USER_DECISIONS.md:19`). Ekonomická transakce se potvrzuje v regionálním žurnálu; samostatná ekonomická služba v první verzi není a sága s kompenzací se zavede až při potřebě (`decisions/USER_DECISIONS.md:18`). Ztrátu potvrzených transakcí řeší USER-009 v ADR-008.

1. **Tři fáze, bariéry podle závislostí.** Žádná jedna globální bariéra dokončení (`research/gpt/final_for_orchestrator.md:288-290`; MB §3.7).
2. **Verze zůstávají oddělené:** `state_version` (dynamický stav), `structure_revision` (strukturální mutace), `RevisionVector` (regionální a subsystémové prefixy). Globální `world_revision` se jako univerzální verze nepoužívá (C-04; MB §2.1 bod 4; B3:14, B3:22).
3. **Kandidát B3:** `RevisionVector`, `MutationCommitted` s `effective_instant = T`, `RegionWatermark`, `ProjectionStatus` (`Pending/Prepared/Active/Degraded/Unavailable`), `ReplicationSnapshot/Delta` (B3:11-18).
4. **Účinnost:** `effective_instant = T > W` (B3:16; ADR-010). Starý pohled pro `t < T`, nový od `t = T` (B3:28; MB §7 K7).
5. **Fyzikální krok smí použít jen jeden neměnný kompatibilní pohled** (B3:27). Chybějící vstup od `T` krok odloží a region drží `W < T` (B3:29).
6. **Pojmenování (MB §7):** B3 `BranchKey` je `HistoryKey = (WorldId, BranchId)` s `timeline_id ≡ BranchId` (K2). Regionální `StreamKey` je případ `AuthorityKind = Region` s doplněnou `Generation` (K1). `MutationCommitted` i rozhodnutí o aktivaci jsou druhy `CommitRecord` (K6).
7. **Zamítnuto:** globální skalární `world_revision` jako verze veškerého stavu a jedna univerzální globální bariéra (MB §4.1).

## Důsledky

- Projekce mají vlastní verze a samostatnou obnovu. Při spotřebě sousedy přechází obnova do B2 (B3:37; ADR-008).
- Terénní mutace invaliduje dotčené environmentální projekce (B3:44; ADR-007).
- Mezera v replikačním proudu vyvolá resynchronizaci klienta (B3:45; ADR-011).
- V4 ověřuje: neměnnou identitu a revizi, žádné přepsání novější revize, aktivaci jen v povoleném okamžiku, nezávislou obnovu projekcí a žádný starý collider po bariéře (`research/gpt/final_for_orchestrator.md:865-870`).

## Stav

**Accepted** — USER-005 a USER-004 (rozhodnuto orchestrátorem z delegace uživatele 2026-11-24, `decisions/USER_DECISIONS.md:18-19`; sekce `:60-65`, `:74-79`).

- **Accepted:** bod 0 — stavby jen v jednom regionu; ekonomická transakce v regionálním žurnálu, bez samostatné služby.
- **Zůstává Proposed (conditional):** body 1–7 (tři fáze, verze, kandidát B3) do projití V4. PE-011 je ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:817`).
- **Zůstává Proposed:** víceregionální stavba a mezidoménové transakce (PE-018, ADR-014, B4).

## Otevřené body

- Šablona doporučovala „revision-based transakční model“. Odpovídá bodům 2–3. Víceregionální transakce patří k PE-018 a B4 (MB §3.9).
- Formální protokol kompatibility revizí je kandidát B3 a neprošel V4 (MB §5 C-04).

## Zdroje

- `research/gpt/final_for_orchestrator.md:259-290`, `:494-505`, `:556-561`, `:599`, `:610-631`, `:817`, `:865-870`
- `research/gpt/gpt04.md:992-1030`; `research/gpt/gpt05.md:630-702`, `:744-758`
- B3:11-18, B3:22, B3:27-29, B3:37, B3:44-45, B3:87
- MB §2.1, §3.7, §4.1, §5, §6, §7, §8; `decisions/USER_DECISIONS.md:18-19`, `:60-65`, `:74-79`
