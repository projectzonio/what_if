# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 (orchestrátor pod supervizorem, po odpovědích uživatele ve 13:40): odpovědi zapsané, WI-026 předán.**
- **Zapsáno:** D-036 (data s licencí BSD a public domain v repu s licenčním záznamem, stažení na D:; část OQ-33), D-037 (USER-001: reálná i fiktivní tělesa), D-038 (Dílna ve dvou realitách, časová kapsle). ADR-001, ADR-002, README ADR, PE_REGISTER, MB, B1–B4, PLANET_SECTOR, wiki a RAG případ `wi-decisions-036-038` jsou srovnané. ADR-002 zůstává `Proposed`, ADR-001 `Accepted (conditional)`.
- **Časová kapsle:** odvozeno, ne slova uživatele: kapsle = oddělený čas reality 1 (frontend zonio); v realitě 2 bublina neplyne, RZ-03 zůstává uzavřený. Zdůvodnění v UD „Odpovědi uživatele 2026-11-25 (13:40)“. Otázka uživateli z toho není; opraví-li výklad, mění se D-029.
- **WI-026 předán** (`queued`, model sonnet): časové škály a vektory V1 v `rust/crates/whatif-time/`. Vstupy stažené a zkopírované do worktree `artifacts/tmp/v1-src/`, SHA-256 jsou v briefu. Mechanismus je předem ověřený sondou `artifacts/tmp/v1_oracle.py` (v main checkoutu, mimo git): 16 převodů ERFA přesnými zlomky, 12 v celých kvantech, 4 lineární po zaokrouhlení nejvýš 0,163 q; SHA-1 tabulky přestupných sekund sedí.
- Stažen byl i `erfa-dtdb.c` (jen v main `artifacts/tmp/v1-src/`), do WI-026 nepatří: model TDB−TT se neportuje, rozdíl je vstup.
- Bránu V1 z MB §9 (kauzalita, watermarky, lease) WI-026 neřeší; jsou to jen „vektory V1“ z podmínky D-021. Ani schválením WI-026 se D-021 nestane nepodmíněným, dokud uživatel neodpoví na otázku níže.
- **WI-017** technicky OK, v `review` (čeká na jízdu, nemergováno). **WI-008** `blocked` = zrušen. Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Uživatel 2026-11-25 ~13:50 (přes dohled), doslova:** „Varianta A, beru doporučení. Časovou bublinu/kapsli vynecháme- uděláme 2 reality.“ → V1: varianta A včetně odkladu porovnání se SPICE/JPL je schválená; kapsle ani bublina nebude (platí D-029). Zapsat při příští dávce, WI-026 se tím nemění.
- **Otázka uživatele (nerozhodnuto, dohled odpověděl návrhem):** „fyziku přesouváme na server, takže jak vyřešíme běh pro zonio sim? Při zrychleném běhu bude spousta zrychlených dotazů (kolize, gravitace....) nebo si pro zonio vezmeme fixní pravidla a serveru se ta realita nedotkne?“ Návrh dohledu: druhá možnost. Opora: D-019, ADR-010 b. 0, zonio_app `wiki/entity/fw-twin-world-engine.md` (vlastní model světla/tepla/větrání). Na potvrzení čeká, zatím nezapisovat jako rozhodnutí.
- **Otevřená otázka (jediná nová):** Stačí pro podmínku formátu času vektory ERFA + přestupné sekundy a porovnání se SPICE a JPL (`gpt01.md:1260`) odložit k nebeské mechanice (varianta A, doporučeno), nebo se má CSPICE + `de440s.bsp` (31 MB) přidat hned (varianta B)? WI-026 na odpovědi nezávisí.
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
1. **Review WI-026** (až doběhne): branch-scope, check, hygiene; nezávisle přepočítat CSV proti `artifacts/tmp/v1-src/erfa-t_erfa_c.c` a výsledky přes `v1_oracle.py`; SHA-256 dat z gitu (`git show <větev>:… | sha256sum`); vlastní sonda 27 hranic přestupných sekund a přetečení; kontrola, že v crate není `f64` a že kritérium je rovnost, ne tolerance. OK -> merge `--no-ff`, approve, wiki `whatif-core-rust` (moduly `astro`, `leap`, data a licence, do `sources:`), RAG případ. Vektor neprojde kvůli formátu (ne chybě kódu) -> D-021 se znovu otevírá, předložit uživateli.
2. **Po odpovědi na variantu A/B:** zapsat D-039, upravit ADR-001/ADR-002 (po A a schváleném WI-026 je podmínka vektorů splněná; změnu stavu ADR potvrzuje uživatel odpovědí). B -> nový ticket (CSPICE a `de440s.bsp` mimo git, manifest s hashem a licencí NAIF).
3. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
4. **Až uživatel odblokuje RG-237:** založit tickety 1a–5 z `PLANET_SECTOR` §9 v tom pořadí; drobnosti pro ticket 2 jsou ve `follow-ups.md`. Dřív ne.
5. Bez rozhodnutí uživatele nové tickety nezakládat (položky ve `follow-ups.md` jsou drobnosti dokumentů a patří k ticketu, který ty soubory stejně otevře).
