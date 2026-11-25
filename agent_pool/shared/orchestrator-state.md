# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 ~14:15 (orchestrátor pod supervizorem, review WI-026 kolo 2): technicky OK, čeká na rozhodnutí uživatele o formátování.**
- **WI-026:** kolo 2 v `agent_pool/shared/reviews/WI-026.md`. Všech 5 nálezů reworku 1 je opravených a nezávisle ověřených (702 000 okamžiků u hranic bez tiché chyby, 11 mutací chycených, vektory na kvantum). Ticket je `review`, větev `743bf65` **není mergnutá ani schválená**: podmínka briefu `cargo fmt --check -p whatif-time` je nesplněná a její vypuštění je změna acceptance. Nové zjištění: `rustfmt 1.9.0` ze staré instalace na C: (msvc, rustc 1.96; toolchain jádra je 1.100) na nových souborech hlásí rozdíly (astro 7, leap 6, testy 32), ve starém `lib.rs` 12. Sondy kola 2: `artifacts/tmp/wi026-review/` (`r2/`, `mut.py`), git-ignored.
- **Zapsáno:** D-039 (V1 varianta A, SPICE/JPL odloženo k nebeské mechanice) a D-040 (bez časové kapsle a bubliny, nahrazuje výklad kapsle v D-038). ADR-001, ADR-002, README ADR, MB §10, UD, wiki a RAG případ `wi-decisions-039-040` srovnané. ADR-002 zůstává `Proposed`, ADR-001 `Accepted (conditional)`, dokud WI-026 neprojde.
- **WI-017** technicky OK, v `review` (čeká na jízdu, nemergováno). **WI-008** `blocked` = zrušen. Žádný jiný připravený ticket. Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Otázka uživatele (nerozhodnuto, dohled odpověděl návrhem):** „fyziku přesouváme na server, takže jak vyřešíme běh pro zonio sim? Při zrychleném běhu bude spousta zrychlených dotazů (kolize, gravitace....) nebo si pro zonio vezmeme fixní pravidla a serveru se ta realita nedotkne?“ Návrh dohledu: druhá možnost. Opora: D-019, ADR-010 b. 0, zonio_app `wiki/entity/fw-twin-world-engine.md` (vlastní model světla/tepla/větrání). Na potvrzení čeká, zatím nezapisovat jako rozhodnutí.
- **Otázky pro uživatele (z review WI-026, zatím bez odpovědi):** (1) **Formátování, blokuje WI-026.** A (doporučeno): podmínku `cargo fmt` z WI-026 vypustit, ticket schválit a celý workspace zformátovat zvlášť. B: povolit stažení `rustfmt` do `D:/tools/rust` (`rustup component add rustfmt`), worker zformátuje nové soubory. C: worker zformátuje nové soubory starší instalací `rustfmt 1.9.0` na C: (nic se nestahuje, ale jiná verze než toolchain jádra). (2) Po schválení WI-026: smí ADR-001 ztratit podmínku vektorů a ADR-002 být `Accepted`? Doporučeno ano; relativistická konvence a IERS zůstanou otevřené body.
- **RG-237 („2. Ne“, 2026-11-25):** zůstává `blocked`, neobcházet (nekopírovat generátor bez historie), race_game pipeline zůstává OFF. Znovu se neptat, dokud se uživatel neozve.
- **Pokyn uživatele 2026-11-25:** „po uvolnění ticketů se má orchestrátor vypnout, po dokončení workerů znovu zavolat -> review -> rework/release ticketů -> vypnout“. Na workery ani měření nečekej s otevřeným oknem.
- **Pokyn uživatele 2026-11-25 (přes dohled):** „Pak potřebuji zablokovat RG tickety a nechat k práci pouze WI“ a „Budeš moje spojka s PC, jsem v práci a tato session je na /remote-control. Zapni supervizor.“ Výklad dohledu: RG tickety `blocked`, jen WI; workery dostává přednostně agy (`launch-line` ke každému handoffu/reworku); uživatel není u PC, jízdu WI-017 teď neudělá („6. Nejsem u pc“), nekonči kvůli ní `WAIT_USER`.
- Datová páteř (zonio:261) a CC0 pro data Dílny: doporučení odložit na F4; D-036 se týká jen dat s licencí BSD a public domain, ne CC-BY / ShareAlike ani herního obsahu.
- Realita 1 (Zonio lab): reality jsou rozhodnuté (D-029, D-038), chybí jen rozsah interaktivity a fyziky. Doptat se až při zakládání ticketu na zobrazovač.
- **`audit/`**: jen rejstřík ID, nebo také zakázaný?
- Dílna: katalog `PROVISIONAL`/`CALIBRATED` v realitě 2.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if`: uživatel 2026-11-24 řekl ne, vše zůstává lokálně.

## Next step
1. **Po odpovědi uživatele na formátování (inbox, otázka 1):**
   - A: zapsat rozhodnutí do DECISION_LOG (další volné D-číslo) a UD, do briefu WI-026 poznámku o vypuštění podmínky; ověřit, že větev je stále `743bf65` (technické brány kola 2 se pak neopakují); `git merge --no-ff agent/claude/WI-026`, `check.ps1` na main, `pool.py approve WI-026 --reviewer claude-opus-orchestrator --evidence agent_pool/shared/reviews/WI-026.md`. Pak wiki `whatif-core-rust` (moduly `astro`, `leap`, data a licence, do `sources:`; past UT1 s dut1 v přestupné sekundě; řádek tabulky `whatif-time`), index, log, RAG případ. Ticket na formátování workspace založit jen, když ho uživatel chce.
   - B / C: merge main do větve, `## Rework 2` = jen formátování `src/astro.rs`, `src/leap.rs`, `tests/v1_vectors.rs` (`lib.rs` beze změny), bez změny chování; `pool.py rework`, `make-prompt.py rework`, `launch-line --model sonnet`. Review: diff jen bílé znaky, brány a `rustfmt --check` nových souborů exit 0.
2. **Po schválení WI-026 a odpovědi uživatele na ADR:** ADR-001/ADR-002, README ADR, DECISION_LOG vazba, MB §3.1 a C-02, PE-002.
3. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
4. **Až uživatel odblokuje RG-237:** založit tickety 1a–5 z `PLANET_SECTOR` §9 v tom pořadí; drobnosti pro ticket 2 jsou ve `follow-ups.md`. Dřív ne.
5. Bez rozhodnutí uživatele nové tickety nezakládat (položky ve `follow-ups.md` jsou drobnosti dokumentů a patří k ticketu, který ty soubory stejně otevře).
