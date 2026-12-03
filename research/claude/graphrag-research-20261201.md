# Research: GraphRAG-lite a indexace závislostí napříč repozitáři (2026-12-01)

> **Stav (doplněno 2026-12-03, orchestrátor; text níže je historický nález beze změny):** bod 3 o indexaci — překlep cesty Unity `What If`, `rust` mimo `DEFAULT_INPUTS`, `.mjs` mimo `TEXT_EXT` — je **opraven ve WI-068** (review `agent_pool/shared/reviews/WI-068.md` řádek 1 PASS, wiki `wiki/entity/rag-knowledge-tools.md` § Indexace a čerstvost code-graphu). Kódový graf dál pokrývá jen C# (WI-068 přidal jen čerstvost `.cs` grafu, ne hrany Rust/Python/JS).

Zadání: ověřit, jestli agenti indexují závislosti, jestli používají GraphRAG nebo jen RAG/grep, a proč se opakují již vyřešené bugy.

## Shrnutí

1. **Agenti v praxi GraphRAG téměř nepoužívají:** mimo vývojové relace samotného nástroje byl `code-graph-cs.js` / `code-graph.js` spuštěn v `what_if` **0×** (ze 101 měřených běhů Claude + agy), v `race_game` **0×** (ze 426 Claude relací jen 2 vývojové relace nástroje) a v `zonio_app` **1×** (ze 65 relací 5 vývojových + 1 debug).
2. **I při volání `rag-query.js` se graf závislostí spouští jen výjimečně:** v Claude relacích `what_if` vrátila volání `rag-query.js` kartu `Code graph` v **0/20 (0 %)** případů (a přes 60 % Claude relací `rag-query.js` vůbec nespustilo).
3. **V `what_if` je navíc rozbitá indexace části kódu a chybí cross-language závislosti:** `build-rag-index.js` má překlep `'engine-unity/What If/Assets/Scripts'` (s mezerou), takže **141 ze 157** Unity C# skriptů v `engine-unity/WhatIf/Assets/Scripts/` chybí v RAG indexu; `rust` není v `DEFAULT_INPUTS`, `.mjs` není v `TEXT_EXT`, a kódový graf pokrývá jen C# (0 hran pro Rust, Python, JS/MJS ani HTTP/WS/kontraktové vazby).
4. **Vyřešené bugy nemají grafové hrany a hub stránka je ořezává:** opravy a nálezy leží v `reviews/`, `follow-ups.md` a `research/claude/`, které nejsou uzly wiki grafu; a `wiki/entity/workshop.md` má přes 80 `sources:`, ze kterých `rag-query.js` vrací max. `SOURCES_PER_PAGE = 2`.

---

## 1. Empirické měření ze session transcriptů

Zdroje: `~/.claude/projects/` (Claude Code) a `what_if/artifacts/pool-supervisor/runs/*.agy.jsonl` (agy). Počítána pouze skutečná spuštění skriptů (mimo zmínky v `grep`/`cat`/heredocech).

| Repo / runner | Relace / běhy | `rag-query.js` (relací / volání) | Vrátilo `Graph neighbors` | Vrátilo `Code graph` kartu | Samostatné `code-graph*.js` | `Grep`/`Glob` / `Read` |
|---|---|---|---|---|---|---|
| `what_if` (Claude, od 2026-11-01) | 36 | 14 / 20 | 8 / 20 (40 %) | **0 / 20 (0 %)** | **0** | 43 / 180 |
| `what_if` (agy supervisor runs) | 65 | 51 / 61 | 54 / 61 (89 %) | 21 / 61 (34 %) | **0** | — / 1 994 |
| `race_game` (Claude, all-time) | 426 | 114 / 293 | 77 / 293 (26 %) | 24 / 293 (8 %) | **2 sessions** *(vývoj nástroje + RG-125)* | 882 / 3 749 |
| `zonio_app` (Claude, all-time) | 65 | 38 / 138 | 19 / 138 (14 %) | **1 / 138 (0,7 %)** | **6 sessions** *(5 vývoj nástroje, 1 debug)* | 1 433 / 1 042 |
| `grade36` (Claude, od 2026-11-01) | 39 | 22 / 54 | 30 / 54 (56 %) | 0 *(C# graf odstraněn v G36-017)* | **0** | 32 / 190 |

Pozorování chování:
- I když `rag-query.js` v `agy` výstupu zobrazil `Code graph` kartu s návodem `- more: node tools/knowledge/code-graph-cs.js <Symbol>` (21×), žádný agent ho nikdy nezavolal.
- V `what_if` `rag-query.js` vrací `Code graph` kartu (`codeGraphCards` v `tools/knowledge/rag-query.js:834-870`) pouze pokud dotaz jmenuje přesný C# symbol nebo je v top-5 výsledcích přímo indexovaný `.cs` soubor. Textové dotazy (české/anglické popisy, `WI-0xx`) zasahují `.md` briefy/tasky, takže `Code graph` karta nevznikne.
- `agent_pool/shared/prompts/worker-rework.md` vůbec neobsahuje pokyn ke spuštění `rag-query.js` ani `code-graph-cs.js`.

---

## 2. Co indexery závislostí skutečně indexují a kde jsou díry

### Wiki graf (`buildWikiGraph` v `build-rag-index.js:480-499`)
- Uzly jsou pouze stránky `wiki/**/*.md` (`what_if`: 32, `race_game`: 61, `zonio_app`: 150, `grade36`: 23); hrany jsou `[[wikilinky]]` a `sources:`.
- `agent_pool/shared/briefs/`, `agent_pool/shared/reviews/`, `agent_pool/shared/follow-ups.md`, `decisions/ADR/` a `research/` **nejsou uzly wiki grafu**.
- Závislosti ticketů v `.planning/what-if/task_pool.json` se indexují jen jako prostý text (`Závislosti: ...` v `poolStatusChunks`), ne jako hrany grafu.

### Kódový graf (`code-graph-cs.js` / `code-graph.js`)
- `what_if` (`tools/knowledge/code-graph-cs.js`) a `race_game`: lexikální C# graf (`call`, `new`, `inherits`, `type-ref`). V `what_if` aktuálně: 367 C# souborů, 4 798 symbolů (3 625 metod, 184 konstruktorů, 848 tříd aj.), 40 714 hran (28 250 resolved). V `race_game`: 468 souborů, 5 757 symbolů, 48 681 hran (34 270 resolved).
- **Jazykové a cross-layer díry:**
  - `code-graph-cs.js` indexuje **jen C#**. **Rust** (`rust/`), **JS/MJS** (`tools/whatif-workshop/mock-zonio-upstream.mjs`, `tools/zonio-lab/*.mjs`), **Python** (`tools/review/`, `tools/worldgen/`) a **GDScript** nemají **žádné** hrany závislostí.
  - V `what_if` (na rozdíl od `zonio_app/tools/rag/code-graph.js`, které má `--key` kontraktovou vrstvu přes C/C++ + JS + MQTT) neexistuje žádný graf mezijazykových/HTTP/WS vazeb (např. Unity `ZonioControlClient.cs` -> `WorkshopServerHost.cs` -> `mock-zonio-upstream.mjs` -> `zonio_app` `fw_twin_cpp` / Home Sim).
  - Lexikální limity C# (`code-graph-cs.js:20-28`): nevidí Unity callbacks (`Update`, `Start`, `OnGUI`), reflexi (`AssemblyLoadContext`), delegáty/eventy, properties, lambdy ani rozlišení typů receiveru.
- `zonio_app`: 33 jednotek, 14 269 symbolů, 29 835 hran (C/C++ + JS funkce a `--key` kontrakty), ale **chybí Rust** (`zonio_app/rust/`) a JS call hrany; navíc `zonio_app/tools/rag/rag-query.js:967-975` zastaralý index **nepřestaví automaticky** (jen varuje po 24 h).

### Konkrétní defekty indexace v `what_if` (ověřeno 2026-12-01)
1. **Překlep v cestě Unity v `tools/knowledge/build-rag-index.js:52-54`:**
   - Uvádí `'engine-unity/What If/Assets/Scripts'` (s mezerou) a `'engine-unity/BenchmarkPlayer/Assets'` (neexistuje), zatímco na disku je `engine-unity/WhatIf` (bez mezery).
   - Důsledek: **141 ze 157 souborů v `engine-unity/WhatIf/Assets/Scripts/` chybí v RAG indexu** (indexovaných je jen 16 citovaných z wiki). Ověřeno dotazem `node tools/knowledge/rag-query.js --query "CarAudio.cs" --top 5` — samotný soubor se nevrátil. (`code-graph-cs.js` prochází `engine-unity` od kořene, takže symboly zná, ale `rag-query.js` bez chunků v indexu k těmto souborům neumí přiřadit výsledek ani kartu obalující metody.)
2. **Chybějící vstupy a přípony v `tools/knowledge/build-rag-index.js:34-79`:**
   - `rust` není v `DEFAULT_INPUTS` (5 `Cargo.toml` chybí; 13 souborů je v indexu jen nepřímo přes `wiki` citace).
   - `.mjs` není v `TEXT_EXT` -> `tools/whatif-workshop/mock-zonio-upstream.mjs` a `tools/zonio-lab/*.mjs` nejsou v indexu vůbec (ověřeno dotazem `mock-zonio-upstream`).
   - `research/` (`10/19`), `audit/` (`2/6`), `integration/` (`3/5`) jsou indexované jen z části (opět jen přes citace ve wiki, přestože `.claude/skills/wi-knowledge/SKILL.md:15` uvádí celý korpus).
3. **Mezery v detekci zastarání (`staleReason` v `tools/knowledge/rag-query.js:1023-1045`):**
   - Kontroluje Git HEAD, `task_pool.json`, `runtime/`, `wiki/`, `.claude/skills/` a 24 h stáří — **nekontroluje necommitnuté změny kódu** v průběhu session.
   - `codeGraphCards()` volá `loadCodeGraph()` bez kontroly `isStale()` z `code-graph-cs.js`.
   - 6 z 12 `what_if-worktrees` nemá vybudovaný `artifacts/knowledge/latest-rag-index.json`.

---

## 3. Proč se opakují již vyřešené bugy

1. **Vyřešené bugy a invarianty nemají grafové vazby na dotčený kód:** nálezy žijí v textových `reviews/*.md`, `follow-ups.md` a `research/claude/*.md`. Neexistuje hrana ze souboru/symbolu na předchozí regresi nebo opravu.
2. **Rozpočtové oříznutí hub stránek (`SOURCES_PER_PAGE = 2`, `SOURCE_NEIGHBOR_BUDGET = 3` v `tools/knowledge/rag-query.js:548-549`):** `wiki/entity/workshop.md:3-113` cituje přes **80 `sources:`**, ale při zásahu stránky `graphNeighbors()` vrátí nejvýš **2** zdroje. Přes 97 % navázaných souborů a review tím z grafové expanze vypadne.
3. **Zastaralá wiki:** `node tools/knowledge/lint-wiki.js` hlásí **22 z 30 stránek jako `STALE`** (`workshop.md` má stále `status: provisional`).
4. **Regresní sada graf nehlídá:** `tools/knowledge/rag-evaluation.v1.json` má **0 / 65** případů na `Code graph` karty (v `race_game` **0 / 75**) a jen **2 / 65** na `Graph neighbors`.

---

## 4. Doporučené kroky pro opravu

1. **Opravit `what_if/tools/knowledge/build-rag-index.js`:**
   - opravit `'engine-unity/What If/Assets/Scripts'` -> `'engine-unity/WhatIf/Assets/Scripts'` (totéž `Editor`) a odstranit neexistující `BenchmarkPlayer`;
   - přidat `'rust'`, `'research'`, `'architecture'`, `'decisions'`, `'integration'` do `DEFAULT_INPUTS`;
   - přidat `.mjs`, `.cjs` do `TEXT_EXT`.
2. **Zkontrolovat zastaralost code-graphu a pokrýt ji evaluací:**
   - v `rag-query.js` kontrolovat `isStale()` pro `latest-code-graph.json` (nebo jej přestavět při změně `.cs`);
   - do `tools/knowledge/rag-evaluation.v1.json` přidat případy ověřující `codeGraph` karty a dosah na `engine-unity/WhatIf/Assets/Scripts/`.
3. **Rozdělit hub stránku `wiki/entity/workshop.md`:** rozdělit na menší entity (klient, server, lab/telemetrie, elektro), aby limit `SOURCES_PER_PAGE = 2` neodřezával související soubory a review.
4. **Vynutit použití grafu v promptech/skillech:** doplnit do `worker-start.md`, `worker-rework.md`, `wi-worker/SKILL.md` (a obdobně v `race_game`/`zonio_app`) explicitní krok před editací kódu: `node tools/knowledge/code-graph-cs.js <Symbol>` pro kontrolu všech volajících a dopadu (v `zonio_app` `code-graph.js <symbol>` / `--key <name>`).

---

## 5. Strategický závěr: má smysl náš RAG/GraphRAG dál vyvíjet?

**Verdikt:** Ano, má smysl systém držet — ale **přepnout textový RAG do režimu údržby** a investovat výhradně do **deterministického grafu dopadu (code/contract graph)** a **automatického „push“ vkládání kontextu do briefů**, nikoli do „chytřejšího RAGu“ ani ručního wiki-grafu.

### Proč komunitní odmítání GraphRAGu na tento systém neplatí
Komunitní kritika míří na **AI-powered GraphRAG** (Microsoft GraphRAG a deriváty): drahá a pomalá LLM extrakce entit při každém indexu, map-reduce LLM volání při každém dotazu a ztrátové sumarizace, které okamžitě zastarávají. Náš systém v `zonio_app` / `race_game` / `what_if` / `grade36` má **0 LLM tokenů** při indexaci i při dotazu, rebuild za **~1–4 s** bez npm závislostí, přesné line-anchored výřezy (`path:start-end`) a regresní evaluaci (`evaluate_rag.py`). Problém tedy není v režii AI GraphRAGu, ale v tom, že agenti graf nepoužívají a že se od něj čeká práce, kterou má dělat jiný typ nástroje.

### Kde je návratnost vs. slepá ulička
- **Vysoká návratnost — deterministický graf dopadu (`code-graph-cs.js`, `code-graph.js --key`):** agenti umí sami výborně `Grep` + `Read` (`race_game` 882 `Grep`/`Glob` a 3 749 `Read`, `zonio_app` 1 433 `Grep`/`Glob` a 1 042 `Read`), takže BM25 nad kódem je často duplicitní. Co `Grep` neumí levně, je dopad změny napříč vrstvami (volající/volaní, `#if` větve, `--key` přes C++/JS/MQTT).
- **Hotové a stačí udržovat — textový BM25 RAG (`rag-query.js`):** má smysl pro CS↔EN dotazy do ADRs/briefů/rozhodnutí, živý stav `task_pool.json` a `Skill cards` (`65/65` v `what_if`). Další ladění BM25/chunkingu má klesající výnos; stačí opravit defekty indexace z §2.
- **Slepá ulička — prevence bugů přes wiki + RAG a ruční údržba velkého wiki-grafu:** spoléhání na to, že agent vyhledá wiki stránku a neudělá chybu, opakovaně selhává (v `what_if` je už **22/30** wiki stránek `STALE` a `workshop.md` má 80+ zdrojů ořezaných limitem `SOURCES_PER_PAGE = 2`). Opakované bugy spolehlivě zastaví až **deterministické regresní/outcome testy a lintery** (`PD-009`, `verify-hygiene.ps1`, `branch-scope.py`), nikoli další textový kontext.

### Směr dalšího vývoje (minimum práce, nejvyšší dopad)
1. **Přechod z „pull“ na „push“ v `brief-graph-check.py` / `make-prompt.py`:** místo čekání, až si agent zavolá `code-graph-cs.js` (0 spuštění v `what_if`), deterministicky při přípravě briefu vypsat pro jeho vlastněné cesty:
   - volající a závislé soubory z `latest-code-graph.json`,
   - dřívější `reviews/*.md` a otevřené položky z `follow-ups.md`, které se těchto cest týkají.
2. **Nezavádět vektorové/LLM vrstvy:** udržet zero-dependency Node/Python pipeline a energii přesunout do regresních a outcome testů.
