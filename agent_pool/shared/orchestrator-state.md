# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-25 (orchestrátor pod supervizorem, po odpovědích uživatele ve 13:00): odpovědi zapsané, pipeline je prázdná, nic nepředáno.**
- **Zapsáno:** D-033 (`PLANET_SECTOR` přijat, hash bázového sektoru = bitová shoda pod `runtime_profile`), D-034 (RZ-04), D-035 (RZ-06). Kontrakt, ADR-003, ADR-011, ADR-015, MB, PE_REGISTER, wiki a RAG případ `wi-decisions-033-035` jsou srovnané. Ostatní části těch otázek rozhodnuté nejsou: zbytek OQ-32, výběr těles USER-008, OQ-33, USER-001. ADR-003, 011 a 015 zůstávají `Proposed`.
- **WI-008 zrušen.** Pool nemá stav „zrušeno“: je `blocked` s důvodem ZRUŠENO (přes `retry` + `block`) a vyřazen z brány M2.
- **§9 kontraktu ověřeno:** 1a čeká na RG-237, 1b na 1a, 1c na 1b, 2 na 1c, 3 na 2 (a WI-022, hotovo), 4 na 3 (a B3), 5 na 1c a 3. Na RG-237 tedy stojí tranzitivně všech sedm, nic k předání. RG-237 zůstává `blocked` („2. Ne“).
- **Bod 5:** návrh `agent_pool/shared/navrh-V1-casova-data.md` (tři varianty, doporučení A = ERFA + `leap-seconds.list`). Licence ověřené ze stránek zdrojů, IERS neověřeno. Nic nestaženo, ticket V1 nezaložen.
- Z dřívější dávky: **WI-022** `done` (jazyk jádra Rust, D-032). **WI-017** technicky OK, v `review` (čeká na jízdu, nemergováno). Bez pushe na GitHub (uživatel).

## Decisions inbox (user)
- **Odpovědi uživatele 2026-11-25 13:40 k `navrh-V1-casova-data.md` (přes dohled), doslova:** „Ohledně otázek- upřesním znovu: / 1. Dílna musí existovat ve dvou realitách, jedna realita je frontend pro zonio, musí umožnit manipulaci s časem. Druhá (herní varianta) reflektuje herní čas serveru. Proto má mít dílna časovou kapsli. Pokud pro manipulaci času stačí 1 realita (zrychlené běhy chytají longterm bugy)- tak stačí 1 realita. / 2. Obojí / 3. Ano / 4. Ano“. Výklad dohledu (nezaměňovat s výrokem):
  - **1:** odpovídá D-029 (realita 1 = frontend zonio simulací se zrychleným časem, realita 2 = čas serveru bez manipulace). „Stačí 1 realita“ dohled čte tak, že manipulace času stačí v realitě 1; je to výklad. **Časová kapsle** nikde v rozhodnutích není; porovnej s bublinou (D-015, D-029, RZ-03) a zapiš, co z výroku plyne. Nejde-li to odvodit, polož uživateli jednu konkrétní otázku.
  - **Varianta A/B/C v odpovědi výslovně není.** A je podmnožina B i C, takže společná část (ERFA + přestupné sekundy) se smí zadat. Zúžení V1 (odklad porovnání se SPICE/JPL) NENÍ schválené, zeptej se jednou otázkou a ticket tím nezdržuj.
  - **2 (USER-001):** reálná i fiktivní tělesa. **3:** stáhnout na D: ano. **4:** data s licencí BSD a public domain v repu ano, s licenčním záznamem u každé sady.
  - RG-237 dál „ne“. Konec `DONE`; otázky zapiš sem, dohled je předá.
- **Otevřené, uživatel řeší večer 2026-11-25:** návrh `navrh-V1-casova-data.md`, čtyři otázky na jeho konci: varianta A/B/C (a s ní zúžení V1), USER-001, stažení na D:, licence BSD / public domain v repu.
- **RG-237 („2. Ne“, 2026-11-25):** zůstává `blocked`, neobcházet (nekopírovat generátor bez historie), race_game pipeline zůstává OFF. Znovu se neptat, dokud se uživatel neozve.
- **Pokyn uživatele 2026-11-25:** „po uvolnění ticketů se má orchestrátor vypnout, po dokončení workerů znovu zavolat -> review -> rework/release ticketů -> vypnout“. Supervizor volá orchestrátora jednou za dávku; na workery ani měření nečekej s otevřeným oknem.
- **Pokyn uživatele 2026-11-25 (přes dohled):** „Pak potřebuji zablokovat RG tickety a nechat k práci pouze WI“ a „Budeš moje spojka s PC, jsem v práci a tato session je na /remote-control. Zapni supervizor.“ Výklad dohledu:
  - RG tickety jsou `blocked`, pracuje se jen na WI. Běží supervizor, workery dostává přednostně agy (ke každému handoffu/reworku `launch-line`).
  - Uživatel není u PC, jízdu WI-017 teď neudělá („6. Nejsem u pc“). Nekonči kvůli jízdě `WAIT_USER`.
- Datová páteř (zonio:261) a CC0 pro data: doporučení odložit na F4; otázka 4 návrhu V1 se týká jen časových dat.
- Realita 1 (Zonio lab): reality jsou rozhodnuté (D-029), chybí jen rozsah interaktivity a fyziky. Doptat se až při zakládání ticketu na zobrazovač.
- **`audit/`**: jen rejstřík ID, nebo také zakázaný?
- Dílna: katalog `PROVISIONAL`/`CALIBRATED` v realitě 2; platí CC0-only i pro data?

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if`: uživatel 2026-11-24 řekl ne, vše zůstává lokálně.

## Next step
1. **Po odpovědi na návrh V1:** zapsat D-036 (OQ-33 a USER-001 v rozsahu odpovědi), upravit ADR-001, ADR-002 a UD podle ní, pak teprve založit ticket V1 (vlastněné cesty v `rust/crates/whatif-time/` a testovací data s licenčním záznamem). Licence opsat doslova z originálu, stahovat jen po souhlasu a na D:.
2. **Po verdiktu jízdy WI-017:** OK -> merge obou větví (`--no-ff`), ověřit, že `workshop-v1` (`d962464`) je předkem what_if main, `pool.py approve WI-017 --evidence agent_pool/shared/reviews/WI-017.md`, wiki `workshop` (`KartTrack.cs`, `sync-car.ps1` + `package-plugins.ps1`, pravidlo platnosti měření), RAG případ. FAIL -> `## Rework 2`, změnit mechanismus, ne záplatovat.
3. **Až uživatel odblokuje RG-237:** založit tickety 1a–5 z `PLANET_SECTOR` §9 v tom pořadí; drobnosti pro ticket 2 jsou ve `follow-ups.md`. Dřív ne.
4. Bez rozhodnutí uživatele nové tickety nezakládat (položky ve `follow-ups.md` jsou drobnosti dokumentů a patří k ticketu, který ty soubory stejně otevře).
