# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-24 pozdě odpoledne: review WI-010, výsledek Rework 1.** Citace jsou ověřené 6/6, grep W0N = 0 a dry merge je čistý. Worker ale neviděl doplňky briefu, protože přibyly po odbočení větve. Proto je vše `Proposed` a odkazy `USER_DECISIONS.md:NN` jsou posunuté o +16 řádků. Brief dostal `## Rework 1` (main `4ccc960`) s konkrétním seznamem na úrovni ADR. Main je mergnutý do větve (`86b3346`), byl spuštěn `pool.py rework` a prompt je předán uživateli. Nálezy R8, PE-019/020 a B* OQ jsou v `follow-ups.md`.

**2026-11-24 odpoledne (orchestrátor race_game, cross-repo; uživatel: „Priorita jsou WI-xxx tickety“).**
- **WI-006 schválen** (merge `d349f82`, `reviews/WI-006.md`): MASTER_BASELINE + INTERFACE_CONTRACTS jen z `research/gpt`, 7/7 citací, pokrytí PE/C/INT úplné. Nálezy v `follow-ups.md`. Wiki `concept/planetary-engine-research.md` přepsaná na stav baseline.
- **WI-015 schválen** (what_if merge `dd13a61`, race_game merge `9146628d` + oprava `compile-check.ps1` `7816bd3d`). Jízda uživatele: „WI-015 jízda OK, výtah funguje, patra čitelná.“ Wiki `entity/workshop.md` má sekce Unity klient a Čas.
- **USER-002 rozhodnuto uživatelem:** „Simulace mají manipulaci času. what_if jako takový musí mít čas serveru, v časové bublině dílny (mrakodrapu) se řídíme zonio simulací.“ Zapsáno do `decisions/USER_DECISIONS.md` (USER-002 + Dílna T1–T7) a jako doplněk briefu WI-010.
- **WI-010 běží** (Opus, `claude-WI-010`). Doplněk briefu o čase přišel během běhu; při review zkontrolovat, že ADR-001/010 ho mají (část USER-002 smí být Accepted, zbytek Proposed).
- **WI-017 předán** (sonnet, GPU): what_if `claude-WI-017` + race_game `D:/workspace/race_game-worktrees/claude-WI-017` (Library zkopírovaná). Mechanismus v briefu: trať jako model `KartTrack.cs` + test + tag `workshop-v1`, server beze změny, Unity `KartTrackBuilder` v asmdef klienta, auto přes most `Assets/Scripts/WorkshopKart/` (Assembly-CSharp, hranice splitu pro RG-237). Prompt je ruční (`prompts/WI-017.md`, otevřít race_game worktree).
- **WI-011 a WI-012 čekají na WI-021** (toolchain pro WI-011 je připravený).

- **Rozhodnutí uživatele odpoledne** (vše v `decisions/USER_DECISIONS.md` „Rozhodnutí 2026-11-24“): jádro **Rust** (nejdřív řečeno C++, pak odvoláno: „rust jsme už používali na pokus přepisu zonio serveru do rustu, měl by být ok“), čas serveru **1:1**, Dílna **dvojí** (Zonio lab = jen zobrazovač Zonio simulací, které řídí skutečné jednotky; What If = kopie jako základna hráče na čase serveru; specifikaci dodá uživatel „po 5“). OQ-04, USER-004/005/009 rozhodl orchestrátor z research na pokyn uživatele. WI-011 = Rust (`rust/**`, cdylib + C ABI), WI-012 = osud C# kódu vůči Rust jádru, oba závisí na novém **WI-021** (cleanup rozhodnutí z research/gpt + research/claude do `decisions/DECISION_LOG.md`, Opus high, po WI-010). WI-010 dostal druhý doplněk briefu (jazyk Rust).

## Decisions inbox (user)
- (vyřízeno 2026-11-24) Uživatel: „Na D: můžeš stáhnout a nainstalovat vše potřebné.“ Nainstalován Rust 1.100.0 `x86_64-pc-windows-gnu` + clippy do `D:\tools\rust` (rustup-init sha256 ověřen proti oficiálnímu), env `. D:\tools\rust\env.ps1`; MSVC Build Tools zamítnuty, protože by psaly na C: (instalátor, Windows SDK). Sonda cdylib + clippy + P/Invoke OK.
- **Specifikace dvojí Dílny** (uživatel slíbil „po 5“) — pak založit tickety Zonio lab zobrazovače a What If kopie.
- Kdy spustit výzkum T1–T7 (návrat bubliny na čas světa) — v Zonio lab režimu možná zbytečné, ověřit se specifikací.
- **`audit/`**: jen rejstřík ID, nebo také zakázaný?
- Dílna: offline/online výklad; CC0-only i pro data.

## Pending from the user
- Push do `projectzonio/what_if` (vše lokální).

## Next step
1. **Review WI-017** až přijde do `review`: test trati (determinismus, uzavřenost, odstupy, skutečná délka vs 800 m), tag `workshop-v1` na commitu větve, race_game `WHATIF_REF`, grep `Kn5|NightRacer|Assembly-CSharp` v `Assets/Scripts/Workshop/` = 0, compile-check 0, m5 P95, snímky. Pak spustit jízdu `tools/whatif-workshop/run-manual.ps1 -Kart` z race_game worktree WI-017, verdikt do `reviews/WI-017.md`. Merge obou větví; tag `workshop-v1` musí ukazovat na commit v what_if main.
2. **Review WI-010 po Rework 1**: kontroluj jen body z `## Rework 1` v briefu. `grep "Stav:\*\* Accepted"` musí vrátit ADR-001/008/010/013, odkazy na USER_DECISIONS musí sedět na sekce, ADR-014 bez USER-004, Rust v ADR-004/005/015. Struktura a citace jsou už ověřené. Po approve přidat `decisions/PE_REGISTER.md` do `sources:` `concept/planetary-engine-research.md`.
3. Po approve WI-010: handoff **WI-021** (Opus, effort high; brief hotový, doplnit Knowledge pointers z `brief-graph-check.py`). Po WI-021: WI-012 a WI-011. Další Dílna po WI-017: střelnice / datacentrum (zatím bez ticketu, založit podle WI-016 §6).
4. RG tickety se řídí handoverem race_game. RG-224 (GPU) neběží souběžně s WI-017.
