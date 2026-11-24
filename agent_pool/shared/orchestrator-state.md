# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-24 odpoledne (orchestrátor race_game, cross-repo; uživatel: „Priorita jsou WI-xxx tickety“).**
- **WI-006 schválen** (merge `d349f82`, `reviews/WI-006.md`): MASTER_BASELINE + INTERFACE_CONTRACTS jen z `research/gpt`, 7/7 citací, pokrytí PE/C/INT úplné. Nálezy v `follow-ups.md`. Wiki `concept/planetary-engine-research.md` přepsaná na stav baseline.
- **WI-015 schválen** (what_if merge `dd13a61`, race_game merge `9146628d` + oprava `compile-check.ps1` `7816bd3d`). Jízda uživatele: „WI-015 jízda OK, výtah funguje, patra čitelná.“ Wiki `entity/workshop.md` má sekce Unity klient a Čas.
- **USER-002 rozhodnuto uživatelem:** „Simulace mají manipulaci času. what_if jako takový musí mít čas serveru, v časové bublině dílny (mrakodrapu) se řídíme zonio simulací.“ Zapsáno do `decisions/USER_DECISIONS.md` (USER-002 + Dílna T1–T7) a jako doplněk briefu WI-010.
- **WI-010 běží** (Opus, `claude-WI-010`). Doplněk briefu o čase přišel během běhu; při review zkontrolovat, že ADR-001/010 ho mají (část USER-002 smí být Accepted, zbytek Proposed).
- **WI-017 předán** (sonnet, GPU): what_if `claude-WI-017` + race_game `D:/workspace/race_game-worktrees/claude-WI-017` (Library zkopírovaná). Mechanismus v briefu: trať jako model `KartTrack.cs` + test + tag `workshop-v1`, server beze změny, Unity `KartTrackBuilder` v asmdef klienta, auto přes most `Assets/Scripts/WorkshopKart/` (Assembly-CSharp, hranice splitu pro RG-237). Prompt je ruční (`prompts/WI-017.md`, otevřít race_game worktree).
- **WI-011 záměrně neuvolněn** (Rust; jazyk jádra WI-012/ADR-016 otevřený). WI-012 čeká na slot.

## Decisions inbox (user)
- **Jazyk planetárního jádra (WI-012 / ADR-016)** — odblokuje WI-011.
- **MB §10:** OQ-04/PE-002 kvantum času (doporučení i128, kvantum po testovacích vektorech), USER-009 ztráta dat při obnově (potvrzené transakce bez ztráty), USER-004/005 ekonomika v regionálním journalu, stavby v jednom regionu.
- Upřesnění k času: běží čas serveru 1:1 s reálným časem? Jak se bublina Dílny vrací na čas světa (T1–T7, kdy spustit)?
- **`audit/`**: jen rejstřík ID, nebo také zakázaný?
- Dílna: offline/online výklad; CC0-only i pro data.

## Pending from the user
- Push do `projectzonio/what_if` (vše lokální).

## Next step
1. **Review WI-017** až přijde do `review`: test trati (determinismus, uzavřenost, odstupy, skutečná délka vs 800 m), tag `workshop-v1` na commitu větve, race_game `WHATIF_REF`, grep `Kn5|NightRacer|Assembly-CSharp` v `Assets/Scripts/Workshop/` = 0, compile-check 0, m5 P95, snímky. Pak spustit jízdu `tools/whatif-workshop/run-manual.ps1 -Kart` z race_game worktree WI-017, verdikt do `reviews/WI-017.md`. Merge obou větví; tag `workshop-v1` musí ukazovat na commit v what_if main.
2. **Review WI-010**: grep W0N = 0 v `decisions/ADR` + `PE_REGISTER.md`, ADR tabulka bez děr, 5 citací, Accepted jen USER-002 část, ADR-003 opraven podle Final §2.2. Po approve přidat `decisions/PE_REGISTER.md` do `sources:` `concept/planetary-engine-research.md`.
3. WI-012 handoff, jakmile bude slot (research). Další Dílna po WI-017: střelnice / datacentrum (zatím bez ticketu, založit podle WI-016 §6).
4. RG tickety se řídí handoverem race_game. RG-224 (GPU) neběží souběžně s WI-017.
