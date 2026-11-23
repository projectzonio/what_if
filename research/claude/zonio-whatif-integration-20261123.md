# What If × Zonio — hloubkový průzkum (Claude, 2026-11-23)

Navazuje na GPT research `tmp/zonio_integrace.md` (mimo git, vycházel ze zastaralého GitHubu). Tento dokument vychází z **lokálního** stavu `D:\workspace\zonio_app`, `what_if` a `race_game` a z webového průzkumu (zdroje na konci). Stav: **výzkum a návrh**, nic se nespouštělo, žádné tickety; do gitu přidán jen tento dokument (2026-11-23). Všechna čísla bez měření jsou „návrh, nezměřeno“.

## 0. Verdikt v pěti bodech

1. **Jde to a základ už existuje.** FW Twin bench v Zoniu dnes kompiluje *skutečný* firmware (28 harness vstupů), mluví skutečným MQTT a má HTTP/WS API. Hra nemusí obsahovat nic ze Zonia, stačí se připojit jako klient.
2. **Největší technická past je čas.** FW twiny běží v reálném čase (wall clock). Příběh 2006 → současnost potřebuje zrychlený čas. Pracovní hypotéza: dílna jako **bublina reálného času** uvnitř zrychleného světa (sekce 3.1). Řízení času dostane vlastní research (sekce 9).
3. **Druhá past je hráčův kód.** Twin se dnes staví per rodina (`build_*.ps1`, MSVC, Windows exe). Obecná cesta „libovolný sketch hráče → twin“ **neexistuje**, musí vzniknout (sekce 3.2). Kód hráče běží **u hráče na PC** (rozhodnuto 2026-11-23), takže server cizí kód nespouští. Pravidlo důvěry: **klient vlastní rozhodnutí, server vlastní fyziku** (sekce 3.3).
4. **Ekonomiku a politiku lze napojit legálně**, ale ne na všechny zdroje. Páteř: World Bank, Eurostat, OECD, ČSÚ, ČNB ARAD, GDELT. Vyhnout se: IMF (komerční užití jen se svolením), ACLED (firemní licence), FRED série s copyrightem. V-Dem je CC BY-SA, což znamená sdílení odvozeného datasetu pod stejnou licencí.
5. **Herní jednotka je kalibrovaný FW twin, ne skutečný kus** (uživatel, 2026-11-23). Skutečný firmware se nekalibruje. Kalibrují se **hranice**: modely senzorů, aktuátorů, prostředí a časování platformy. Skutečný HW slouží jen ve vývoji jako zdroj kalibrace. Dílna má **offline** a **online** část (sekce 3.7).
6. **ARM desky přes SSH/SFTP jsou levné, pokud nechceš plnou emulaci Raspberry Pi.** Na x86 hostu není KVM pro ARM. Plná emulace systému je pomalá, emulace procesů v uživatelském režimu (arm64 kontejner přes binfmt) stačí na skripty a služby.

## 1. Zadání po upřesnění (uživatel, 2026-11-23)

- What If **nemá omezení NightRaceru** (ta byla kvůli KN5). Obsah: assety + Blender MCP, cokoli v mezích zákonů a licencí.
- **Zonio není součástí hry.** Hra potřebuje jen: **MQTT + API FW twinu + nástroje arduino/npm**, dále **ARM desky přes SSH a FTP** (adb volitelně později).
- Už teď se používají skripty, ne všechno běží v Unity.
- **Rozdělení klient/server (uživatel, 2026-11-23, cíl daný):** hráčův kód běží u hráče na PC; server poskytuje simulaci sítě, fyziku a další autoritativní domény. I single-player je rozdělen na **localhost server + klient**. Současné pomocné skripty (Python worldgen, C# planeta, `tools/whatif-*`) jsou základ budoucího serveru, projekt je ve fázi vývoje.
- Příběh: start ±2006 (hlavní postavě 13–14), pokračuje do současnosti a dál; planeta dinosaurů a lidí ~500 př. n. l.; část na planetě v době páry; konstrukční strategie s fyzikou a sítěmi; hráči soupeří v high-tech prostředí se skutečnými programy.

## 2. Co lokálně existuje (ověřeno 2026-11-23)

| Oblast | Co je doloženo | Cesta |
|---|---|---|
| FW twin build | 28 harness vstupů (`main_*.cpp`: weather_c3, grow_led, light, radar, blind, boiler_s2, heatpump_aa, hrv_s3, hvac_s2, solax_bridge, oscilloscope, configgate…). MSVC proti `arduino_shim`, reálný Winsock TCP | `zonio_app/simulace/fw_twin_cpp/harness/`, `build_*.ps1` |
| Arduino shim | `Arduino.h`, `WiFi*`, `WiFiClient(Secure)`, `HTTPClient`, `HTTPUpdate`, `WebServer`, `ESP8266*`, `Preferences`, `EEPROM`, `Wire`, `SPI`, `esp_now`, `esp_timer`, `esp_sleep`, mbedtls/bearssl; stimuly ADC/DAC (`fw_twin_stim.h`); simulovaný AP/STA (`wifi_sim_link`) | `fw_twin_cpp/arduino_shim/` |
| Senzory | Nejsou knihovny senzorů, ale **stimuly** přes oficiální stdin kanál (`bme temp`, `veml lux`, `wifi down`…), „nikdy backdoor do FW“ | `harness/twin_control.h` |
| Izolace instancí | každá instance má sandbox topic `zonio/sim/fw_twin/<family>/<n>`, vlastní NVS, vlastní HTTP port Gate | `CAPABILITIES.md` |
| API | `/ai/v1/health · snapshot · events · summary · runs · chain · control · assert · gate/pending` + app-kompatibilní `/api/fw-twin/*`; WS na mount console (port 4173) | `viz/ai-routes.mjs`, `viz/bridge-read-api.mjs`, `viz/server.mjs` |
| Svět | 2uzlová RC tepelná zóna, model světla LED (PPF→PPFD→lux+teplo), MQTT výstupní a senzorové vazby, faulty senzory | `viz/world/` |
| **Čas** | „FW twiny běží wall-clock → world `time.speed` musí být 1, když je svět navázaný na živé twin procesy (zrychlení jen pro čistě virtuální světy bez FW)“ | `CAPABILITIES.md:121-122` |
| Home Sim | plán domu, vazby jednotka ↔ twin, radar → světlo/žaluzie; outcome oracle | `wiki/entity/home-sim-fw-twin-bridge.md`, `wiki/concept/live-twin-outcome-oracle.md` |
| Toolchain | `arduino-cli` nainstalován (`C:\Program Files\Arduino CLI`), `Arduino15` s knihovnami | lokálně |
| Dohled | `tools/agents/pool-supervisor.js`, `tools/stack/zonio-stack.js` **existují** (GPT je na GitHubu nenašel) | `zonio_app/tools/` |
| What If architektura | `WorldId · BranchId · WorldInstant`, multirate scheduler (ekonomika = event-driven doména), determinismus D1–D3, Rust autorita / Unity jen klient | `research/gpt/final_for_orchestrator.md` §1.2, §2.6, §2.7 |
| What If kód | C# planeta (`src/WhatIf.Planet*`), Python worldgen (`tools/worldgen`), experimenty `tools/whatif-*` | `what_if/` |
| Vzor agentního portu | `nr.py`, `runlog.py`, `oracles.py` (řízení hry skriptem, souhrny, detekce chyb) | `race_game/tools/agent-port/` |

## 3. Klíčová zjištění

### 3.1 Čas: dílna je bublina reálného času

Twin je skutečný firmware, který čte `millis()` z hodin hostitele. Zrychlit ho nejde bez zásahu do shimu, a i pak by se změnilo chování síťových timeoutů a MQTT keepalive. Příběh (2006 → 2026+) ale potřebuje roky za hodiny.

**Návrh:** dvě časové domény podle multirate scheduleru What If (§2.6):

- **Makro doména** (ekonomika, politika, příběh, počasí planety): zrychlená, event-driven.
- **Dílna / zařízení**: `time.speed = 1`. Když je hráč v dílně a twiny běží, makro čas **stojí, nebo běží 1:1**. Makro stav vstupuje do dílny jen jako stimuly (cena elektřiny, teplota, výpadek sítě).
- Skoky v příběhu se dějí **mezi** sezeními v dílně (kapitola = rok). Twiny se mezi skoky zastaví, NVS se uloží, při návratu se obnoví.

Alternativa „virtuální hodiny v shimu“ (krokovaný `millis()`) by umožnila i zrychlení. GPT ji zmiňuje jako „explicitní krokování vybrané native rodiny“. Je to samostatný výzkumný úkol s rizikem rozbití chování FW; nedoporučuju jako první krok.

### 3.2 Hráčův kód → twin a hardware

Dnes: rodina = ručně psaný `build_<family>.ps1` + `harness/main_<family>.cpp` + seznam zdrojů `zrt_sources.ps1`. Hráč ale chce napsat vlastní sketch.

Chybí **obecný builder sketchů**:

1. Sketch (`.ino` + lokální `.h/.cpp`) → stejný sketch se přeloží dvakrát: `arduino-cli compile` pro skutečnou desku a MSVC/clang proti `arduino_shim` pro twin.
2. **Allowlist knihoven**: co shim pokrývá (WiFi, MQTT přes WiFiClient + PubSubClient, HTTP, Preferences, Wire…) projde. Knihovny senzorů se nahradí shim verzemi napojenými na stimulační vrstvu (BME280, VEML7700 a další podle katalogu dílů ve hře).
3. **Katalog dílů ve hře** = mapování „herní senzor/aktuátor“ → stimul/sink v shimu → fyzikální model světa (světlo, teplo, pohyb).

Alternativa bez shimu: **QEMU fork od Espressifu** spouští stejný `.bin` jako skutečný hardware (ESP32 s Xtensa jádrem potřebuje Espressif fork). Výhoda: žádná dvojí kompilace. Nevýhody: omezené periferie a síť přes emulovaný Ethernet; podpora Wi-Fi a C3/S3/C6 je k ověření. **Wokwi** (simulátor s Wi-Fi a MQTT, CLI pro automatizaci) je komerční cloudová služba. Na prototyp je dobrý, jako základ hry ne.

**Doporučení:** shim jako hlavní cesta (už funguje, má Wi-Fi a stimuly), QEMU jako výzkum pro „bitově stejný binár“.

### 3.3 Klient a server: kdo co vlastní (rozhodnuto 2026-11-23)

Hráčův kód (twiny, sketche, npm skripty, ARM kontejnery) běží **na klientovi**. Server ho nikdy nespouští, takže sandbox cizího kódu na serveru odpadá. Single-player je stejná architektura na localhostu.

**Pravidlo důvěry: klient vlastní rozhodnutí, server vlastní fyziku.**

| Směr | Co teče | Kdo je autorita |
|---|---|---|
| server → klient | hodnoty senzorů (světlo, teplota, pohyb, RF prostředí) jako **stimuly** do twinů | server (fyzika světa) |
| klient → server | **příkazy aktuátorů** (LED 80 %, relé ON, motor) z MQTT výstupů twinů | klient (hráčův kód) |
| server | co příkaz ve světě způsobí: omezení výkonem, setrvačností, energií, poškozením | server |

To přesně odpovídá dnešnímu rozdělení v Zoniu: twin dostává senzory přes stdin stimuly (`sensor-injection-binding`) a jeho MQTT výstupy čte svět (`mqtt-output-binding`). V síťové hře jen mezi tyto dvě vazby vstoupí spojení klient–server.

Důsledky:
- **Twiny mohou zůstat Windows-only** (MSVC + Winsock) na hráčově PC. POSIX port shimu není potřeba kvůli serveru, jen kdyby se mělo hrát na Linuxu nebo macOS.
- **Podvádění** v multiplayeru: klient může poslat jen příkaz, server ho omezí fyzikálními limity. Lež o *senzorech* nedává smysl, protože senzory počítá server. Rozumná kontrola na serveru: rychlost příkazů, rozsahy hodnot a ACL na prefix hráče (`world/<id>/player/<id>/#`).
- **Latence** klient–server je ve smyčce regulace (senzor → kód → aktuátor). Na localhostu zanedbatelná, v síti je to herní vlastnost, kterou je potřeba změřit a případně kompenzovat (časové razítko simulace na stimulu i příkazu).
- **Hodnocení soutěže** nestojí na bitové shodě běhů (reálný čas, síť), ale na **outcome oracle** na serveru (Zonio ho má jako koncept): měří se výsledek ve světě (teplota udržena, energie ušetřena, služba dostupná) s tolerancemi.
- Wasm s fuelem (wasmtime) zůstává jako volba pro *serverové* herní skripty a mody, kde je potřeba determinismus D3. Na hráčův kód není potřeba.

### 3.4 ARM desky a další zařízení: na protokolu nezáleží

**Rozhodnuto 2026-11-23 (uživatel):** ARM desky budou různé. SSH, FTP, WebSocket, MQTT, SQLite DB API i ADB jsou rovnocenné. Ve hře lze zapojit prakticky cokoli.

Důsledek pro návrh: **zařízení ve hře = identita + sada protokolových koncových bodů** (`ssh`, `ftp`/`sftp`, `ws`, `mqtt`, `sqlite-api`, `adb`, `http`…), ne pevný typ desky. Server vede v katalogu jen to, kde zařízení ve světě je, jaké má napájení a jak je připojené do simulované sítě. Co uvnitř běží (ESP32 twin, arm64 kontejner, emulátor Androidu, libovolný proces), je věc klienta. Nový typ zařízení = nový záznam v katalogu + adaptér protokolu, žádná změna serveru.

Varianty, jak na klientovi provozovat ARM Linux (podle potřeby desky, ne jako jedna volba):

| Varianta | Co hráč dostane | Cena |
|---|---|---|
| A. arm64 kontejner přes binfmt (qemu-user) + `sshd` | skutečný ARM Linux userland, `apt`, Python, Node, gcc; jednotlivé procesy emulované | nízká, výkon pod nativním (neměřeno) |
| B. plná emulace (QEMU system, image Raspberry Pi OS se zapnutým SSH) | bootuje „skutečná Pi“ i s jádrem | vysoká; **na x86 hostu chybí KVM pro ARM**, běží čistá emulace |
| C. skutečný ARM HW nebo ARM server | nativní rychlost, KVM | hardware / provoz |
| D. x86 kontejner „převlečený“ za desku | rychlé, ale není to ARM | nejnižší, porušuje „skutečné“ |

Rychlost (A) a věrnost (B) se volí podle desky. Plain FTP (`vsftpd`) i SFTP (součást `sshd`) jsou obě v pořádku, FTP se hodí i jako herní prvek staré infrastruktury z roku 2006. adb přes emulátor Androidu nebo Android-x86 / Cuttlefish (neověřeno).

ARM kontejnery běží **u hráče** (Docker Desktop / WSL2 na Windows), stejně jako twiny.

**Simulace sítě na serveru** ve dvou úrovních:

1. **Aplikační (MQTT), první krok.** Veškerý provoz zařízení jde přes broker serveru. Server mezi publikací a doručením aplikuje topologii světa: dosah, latenci, ztráty, výpadek. Stačí pro „hra má MQTT + API“.
2. **IP úroveň, později.** Kvůli SSH/SFTP mezi zařízeními různých hráčů. Klient tuneluje provoz (např. WireGuard) na server a server ho vede přes simulovanou topologii (síťové jmenné prostory + `tc netem`). ns-3 má režim emulace v reálném čase, podle dvou prací z roku 2025 je ale omezený propustností a velikostí topologie. Na herní sítě jsou jmenné prostory a netem praktičtější.

**Rádio:** shim už má simulované RF prostředí (`FWTWIN_WIFI_NETWORKS`) a skutečnou asociační fabriku AP/STA (`wifi_sim_link`, `FWTWIN_WIFI_AP_CTRL_PORT`). To je přirozený vstup pro server: fyzika světa spočítá z polohy zařízení a překážek, které sítě twin „vidí“ a s jakým signálem, a pošle to klientovi jako stimul. Ověřit, jestli jde RF prostředí měnit za běhu.

### 3.5 Ekonomika a politika: skutečná data, fiktivní svět

**Princip:** skutečné časové řady nejsou stav hry, ale **řídicí křivky**. Převádějí se na normalizované indexy (meziroční růst, z-skóre, šoky) a mapují na fiktivní státy s posunutým letopočtem. Postava zažije „svůj rok 2008“, ale bez skutečných jmen.

| Zdroj | Licence / podmínky | Použití |
|---|---|---|
| World Bank WDI | CC BY 4.0 (+ Dataset Terms), komerční užití OK | páteř: HDP, inflace, energie, demografie |
| Eurostat | opakované užití i komerčně s uvedením zdroje; výjimky u dat třetích stran | EU detail |
| OECD | permisivní, komerčně s uvedením zdroje; některé datasety mají omezení | srovnání zemí |
| ČSÚ | CC BY 4.0; **upravená data musí být označena jako upravená** | domácí řady |
| ČNB ARAD | volné užití s uvedením „Zdroj: ČNB ARAD“; zákaz scrapování a přetěžování API | sazby, kurzy |
| GDELT | jakékoli užití včetně komerčního, s citací a odkazem | proud politických událostí |
| V-Dem | CC BY-SA 4.0 (podle webu V-Dem), komerčně OK, **odvozená data pod stejnou licencí** | indexy demokracie; data držet odděleně |
| IMF (WEO) | komerční užití **jen se svolením** | nepoužívat |
| FRED | série s „Copyright“ vyžadují svolení vlastníka; API nedává oprávnění | jen série bez copyrightu, ověřit každou |
| ACLED | komerční subjekty potřebují firemní licenci | nepoužívat |

**Model:** začít jednoduchým stock-flow modelem na stát (HDP, ceny, mzdy, energie, nálada voličů) poháněným indexy. Agentní model (ABM) až později. Otevřené kalibrované makro ABM existují (např. BeforeIT od Bank of Italy pod AGPL-3.0, linie Eurace@Unibi), AGPL je ale nutné hlídat při linkování do hry. Doména je event-driven (§2.6 v `final_for_orchestrator.md`), budoucnost po dnešku je **větev** (`BranchId`).

**Skuteční lidé:** fiktivní politici a strany. V EU se osobnostní práva řeší na úrovni států (např. Německo: ústava, občanský zákoník, ochrana jména a podoby). Nová evropská pravidla pro deepfakes hry s reálnými lidmi dál zpřísňují.

### 3.6 Obsah: dinosauři, pára, assety

- **Quaternius Animated LowPoly Dinosaurs**: CC0, rigované, animace idle, walk, run, attack, jump, death; FBX/OBJ/Blend. Dobrý startovní placeholder.
- Poly Haven a ambientCG (už v race_game), Poly Pizza (licence se liší model od modelu, kontrolovat).
- **Blender MCP je vývojový nástroj, ve hře není** (uživatel, 2026-11-23). Používá se na tvorbu vlastního obsahu (procedurální modely přes `bpy`, úpravy, export).
- **Licenční politika obsahu je přísnější než „cokoli legální“:** `asset-library/policy/LICENSING.md` (hra je zamýšlená jako volně a veřejně dostupná) připouští **jen CC0 1.0**; CC-BY, CC-BY-SA i „public domain“ bez právního posouzení jsou vyloučené. Pro obsah tedy platí:
  - Quaternius (CC0) a Poly Haven / ambientCG projdou po ověření na úrovni assetu podle `pipeline/ACQUISITION.md`.
  - Poly Pizza a OpenGameArt jen položky výslovně pod CC0.
  - **Výstupy AI generátorů nejsou CC0**: Hunyuan3D (licence neplatí v EU, UK a Jižní Koreji, a to i pro výstupy), Hyper3D Rodin (komerční užití podle předplatného, vlastnictví výstupů nedohledáno). Do registru neprojdou, dokud se politika nezmění.
  - Vlastní tvorba (Blender ručně nebo přes `bpy`) je first-party, v pořádku.
- **Data nejsou assety:** ekonomické zdroje pod CC BY (World Bank, ČSÚ…) vyžadují uvedení zdroje. Politika CC0 se na ně nevztahuje, potřebují ale vlastní záznam o licenci a obrazovku s uvedením zdrojů. Pokud se politika CC0 chápe i pro data, je to rozhodnutí pro uživatele.
- Parní planeta: fyzika parního stroje (tlak, teplota, účinnost) se hodí do stejného modelu jako tepelná zóna Zonia (RC model). Jen jiná doména, kterou hra vlastní.

### 3.7 Kalibrovaný twin a dílna offline/online (uživatel, 2026-11-23)

**Na hraní je potřeba kalibrovaný FW twin, ne skutečná jednotka.** Skutečný HW je ve vývoji zdroj měření, ve hře se nevyžaduje. Kroky 5 z GPT dokumentu (SHADOW → bench HIL → Real-to-Sim) tím přestávají být herní funkcí a stávají se **vývojovou pipeline, která vyrábí kalibrační profily**.

**Co se kalibruje.** Firmware je skutečný kód, ten se nekalibruje. Kalibruje se všechno na jeho hranici:

| Vrstva | Parametry (příklady) | Kde žije |
|---|---|---|
| Senzor | přenosová funkce, offset, zesílení, kvantizace, zpoždění, šum, saturace, výpadky (VEML7700: lux vs. ozáření, integrační čas) | server (fyzika) |
| Aktuátor | křivka stmívač → výkon, setrvačnost motoru, zpoždění relé, spotřeba | server (fyzika) |
| Prostředí | tepelné UA, kapacita, výměna vzduchu, odrazivost (dnes v Zoniu PROVISIONAL apriorní hodnoty) | server (fyzika) |
| Rádio a síť | RSSI vs. vzdálenost a překážky, doba připojení k Wi-Fi a MQTT, ztráty | server (simulace sítě) |
| Platforma | rychlost smyčky, vzorkování ADC, doba bootu: PC je rychlejší než ESP32, shim to dnes neomezuje | klient (profil shimu) |

Většina kalibrace tak padá na **server**, což sedí s pravidlem „server vlastní fyziku“. Online server profily vynucuje sám. Časování platformy na klientovi vynutit nejde, ovlivňuje ale jen rychlost rozhodování hráčova kódu a server ji může omezit rychlostí příkazů.

**Kalibrační profil** (návrh, `calibration-profile.v1.json` na díl nebo rodinu): id dílu, rozsah hashů FW, referenční HW (deska, senzor, kus), hash měřicí sady + **oddělená validační sada**, parametry, chybové metriky (chyba v jednotkách, latence, chybějící vzorky, hranice měřitelnosti), stav `PROVISIONAL | CALIBRATED`. Metoda podle precedentů v Zoniu:
- `wiki/concept/simulation-site-and-network-realism.md`: pevné měřicí okno, výpadky se vykazují a neinterpolují, neměřené parametry zůstávají `PROVISIONAL` apriorní hodnoty.
- `wiki/concept/csi-sensing-fw-simulation-gap.md`: pořadí **měření → replay → kalibrovaná syntéza**; kalibrační brána musí mít diskriminaci (skill `test-the-test`): profil s prohozenými nebo náhodnými daty jí nesmí projít.

**Dílna offline a online** (výklad, potvrdit):

| | Offline dílna | Online dílna |
|---|---|---|
| Server | localhost | herní svět |
| Díly | katalog včetně `PROVISIONAL` (vývoj, experimenty) | jen `CALIBRATED` z katalogu serveru |
| Čas | časová bublina, lze zastavit makro čas | sdílený čas světa |
| Účel | stavba, programování, ladění, testy proti scénářům | provoz ve světě, ekonomika, soupeření, síť mezi hráči |
| Hodnocení | lokální asserty a scénáře (jako `run-world-scenario.mjs`) | outcome oracle na serveru |

Návrh postavený offline (sketch + rozmístění dílů) se přenese online. Server ověří verze dílů v katalogu a dosadí své kalibrační profily. Twin na klientovi zůstává stejný.

**První kalibrace:** ESP32 + VEML7700 + grow LED (jak navrhuje GPT). Zonio už má scénáře, metriky a referenční tracker pro grow_led soak, chybí měřicí sada ze skutečného kusu.

### 3.8 Obsah za běhu: nové textury bez nového buildu (uživatel, 2026-11-23)

Požadavek: načtení nových textur (a obecně obsahu) **nesmí vyžadovat nový build** klienta.

Dnešní stav: `asset-library/unity/IMPORT_PROFILE.md` počítá s generováním platformních derivátů „during build/import“. To je cesta přes Unity import, tedy build. Je potřeba doplnit **runtime cestu**:

- **Content pack** = složka nebo archiv s manifestem (id assetu z `registry/assets.json`, verze, SHA-256, barevný prostor, PBR role mapy) a soubory: textury PNG nebo KTX2, modely GLB. Klient packy načítá ze složky při startu a umí je **znovu načíst za běhu** (ve vývoji hlídání souborů).
- **Textury za běhu:** PNG/JPG přes Unity `ImageConversion.LoadImage` (jednoduché, ale nekomprimované v paměti GPU); KTX2/Basis Universal (komprimované, transkódované na GPU formát) přes balíček KTX pro Unity. Volba je otázka paměti na iGPU, měřit.
- **Modely za běhu:** glTF/GLB přes glTFast. Import profil ho už zmiňuje, jen pro build/import, ne pro runtime.
- **Materiály** se skládají za běhu ze zdrojových map podle manifestu. Je to v souladu s profilem: katalog drží fakta o zdrojových mapách, ne jeden Unity Material.
- **Server** posílá jen id a verzi assetu, nikdy soubory v herním protokolu. Online: chybějící pack si klient stáhne z distribučního místa a ověří hash. Offline: lokální složka.
- Alternativa uvnitř Unity: Addressables s aktualizací obsahu (content update). Nevyžaduje nový build přehrávače, ale vyžaduje build bundlů v Unity. Na „vlož PNG a je to tam“ je složka s manifestem jednodušší.

Úprava `IMPORT_PROFILE.md` je samostatný úkol asset-library (mimo tento dokument).

## 4. Prior art: v čem je What If jiný

| Hra / nástroj | Co hráč programuje | Rozdíl oproti What If |
|---|---|---|
| Stationeers (IC10) | vlastní MIPS-like jazyk, čipy čtou a zapisují logické proměnné zařízení v síti | herní jazyk, žádný skutečný toolchain |
| Space Engineers | C# skripty v programmable blocku | herní API, žádný firmware |
| Screeps | JavaScript v izolovaných V8, MMO s tiky | herní API, žádný hardware |
| Bitburner | JavaScript / NetScript, hackování sítě serverů | abstraktní síť |
| Wokwi | skutečný firmware ESP32/Arduino v simulátoru s Wi-Fi a MQTT | nástroj, ne hra; cloud a komerční |
| **What If + Zonio twin** | **skutečný Arduino sketch** zkompilovaný pro desku i twin, **skutečné MQTT**, **skutečný ARM Linux přes SSH** | přenositelné na skutečný hardware |

Unikátní hodnota: **co hráč postaví ve hře, funguje i na stole**. To nikdo z uvedených nemá.

## 5. Navržená architektura

```
 ┌──────────────────── SERVER (localhost i v síti) ─────────────────────┐
 │ Makro doména: ekonomika · politika · příběh (zrychlený čas, větve)   │
 │ Svět: planeta, fyzika domu, tepelné a světelné modely, RF prostředí  │
 │ Simulace sítě: broker světa (topologie, latence, ztráty, ACL)        │
 │ Outcome oracle, persistence, autorita (dnes skripty → později Rust)  │
 └──────┬───────────────────────────────▲───────────────────────────────┘
        │ stimuly (senzory, RF, makro)   │ příkazy aktuátorů, MQTT provoz
 ┌──────▼───────────────────────────────┴───────────────────────────────┐
 │ KLIENT (hráčovo PC)                                                  │
 │  Unity: projekce + vstup  ·  terminál ve hře = skutečný lokální shell│
 │  Device Lab adapter (What If):                                       │
 │   - katalog dílů: herní senzor ↔ stimul shimu                        │
 │   - sketch builder: arduino-cli (deska) + shim build (twin)          │
 │   - mount/stop twinů přes API benche, NVS snapshoty                  │
 │   - časová bublina dílny (1×)                                        │
 │  ┌──────────────┐  ┌───────────────────┐  ┌───────────────────────┐  │
 │  │ FW Twin bench│  │ node/npm, mqtt    │  │ ARM desky: arm64      │  │
 │  │ (Zonio, beze │  │ klient, skripty   │  │ kontejnery se sshd    │  │
 │  │ změn, HTTP/WS│  │ hráče             │  │ (SSH/SFTP, adb později)│  │
 │  └──────────────┘  └───────────────────┘  └───────────────────────┘  │
 │  (offline dílna = tentýž klient proti localhost serveru)              │
 └──────────────────────────────────────────────────────────────────────┘
```

Zonio zůstává mimo hru: na klientovi běží bench jako samostatný nástroj, What If drží jen adaptér. Odpovídá to pravidlu What If, že Zonio nástroje se používají na místě a nikdy se nekopírují (`wiki/concept/external-tools-zonio.md`). Skutečná deska není herní prvek. Stejné rozhraní (stimul dovnitř, příkaz ven) se ale ve **vývoji** použije k měření skutečného kusu pro kalibrační profily (sekce 3.7, mimo hru).

**Časová bublina v multiplayeru:** ve sdíleném světě nemůže jeden hráč zastavit makro čas ostatním. Zrychlení příběhu (kapitoly po rocích) proto platí v single-playeru; sdílený svět potřebuje vlastní pravidlo času (např. společný 1× čas a skoky jen mezi sezeními světa). Otevřená otázka návrhu, ne blokátor.

## 6. Fáze (po demu ~2026-12-21)

| Fáze | Obsah | Brána |
|---|---|---|
| F0 Vize | tento dokument → `decisions/` balík USER rozhodnutí, ADR návrhy | uživatel rozhodl sekci 7 |
| F1 Dílna v1 | localhost server (skript: světelný a tepelný model, broker) + klient (adapter nad `/ai/v1/*` a MQTT, projekce v Unity); jedna rodina (grow_led + weather); stimuly server → twin, příkazy twin → server | Unity zavřené ≠ zastavený běh; reconnect pozná nový běh (rozpor kurzoru `eventsSince`, viz GPT §Architektura); server a klient jdou spustit odděleně |
| F2 Sketch builder | stejný sketch → shim build (twin) a `arduino-cli` (kontrola, že jde i na desku); allowlist knihoven; 2 shim senzory | sketch z dílny poběží na twinu; tentýž sketch se přeloží pro ESP32 |
| F2b Kalibrace (vývoj) | `calibration-profile.v1.json`; měření ESP32 + VEML7700 + grow LED → replay → profil; oddělená validační sada; katalog dílů se stavem `PROVISIONAL/CALIBRATED` | profil projde validací na nezávislé sadě; profil s prohozenými daty bránou neprojde |
| F3 Terminál, ARM, síť | terminál ve hře (lokální shell), arm64 deska se SSH/SFTP na klientovi; serverová simulace sítě na úrovni MQTT (topologie, latence, ztráty); RF prostředí ze serveru do `wifi_sim_link` | měření latence a RAM na i3-1215U |
| F4 Ekonomika v0 | jeden fiktivní stát, 3–5 řad (HDP, inflace, energie, sazby) 2006–2025 → indexy → rozpočet dílny a ceny dílů | pipeline ingestu s manifestem licence na každou řadu |
| F5 Příběh a světy | kapitoly po rocích, větev budoucnosti, planeta dinosaurů (CC0 placeholdery), parní planeta | |
| F6 Multiplayer | vzdálený server (stejný kód jako localhost), ACL a limity příkazů, IP tunel pro SSH mezi hráči, pravidlo času sdíleného světa, outcome oracle pro skóre | bezpečnostní review serveru (cizí kód se na něm nespouští) |

## 7. Rozhodnutí pro uživatele

1. ~~Sólo, nebo multiplayer?~~ **Rozhodnuto 2026-11-23:** hráčův kód běží u hráče, server simuluje síť a fyziku, single-player = localhost server + klient, pomocné skripty jsou základ serveru. Cíl je daný.
2. **Řízení času: potřebuje vlastní research** (uživatel, 2026-11-23). Zadání v sekci 9. Časová bublina z §3.1 je jen pracovní hypotéza.
2b. ~~Skutečný HW ve hře?~~ **Rozhodnuto 2026-11-23:** na hraní stačí kalibrovaný twin, skutečný HW jen jako zdroj kalibrace. Dílna má offline a online část. Potvrdit výklad v tabulce sekce 3.7 (offline = localhost a díly `PROVISIONAL`, online = svět a jen `CALIBRATED`).
3. ~~ARM desky?~~ **Rozhodnuto 2026-11-23:** desky různé, protokoly (SSH, FTP, WebSocket, MQTT, SQLite DB API, ADB) rovnocenné, ve hře lze zapojit prakticky cokoli (§3.4).
4. **Datové zdroje:** schválit páteř WDI + Eurostat + OECD + ČSÚ + ČNB ARAD + GDELT; V-Dem jen s oddělenými daty (ShareAlike); IMF, ACLED a FRED s copyrightem vyloučit.
5. ~~Generátory v Blender MCP?~~ **Rozhodnuto 2026-11-23:** Blender MCP ve hře není, je to vývojový nástroj. Výstupy AI generátorů neprojdou politikou CC0 v `asset-library` (§3.6). Obsah se načítá za běhu bez nového buildu (§3.8).
5b. **Otevřené:** platí politika jen CC0 i pro data (ekonomické řady pod CC BY), nebo se data řídí vlastní politikou s uvedením zdrojů?
6. ~~Kam s dokumentem?~~ **Rozhodnuto 2026-11-23:** `research/claude/`. Tickety WI- až po demu.

## 8. Neměřeno (k měření ve F1–F3)

Start a RAM jedné twin instance; kolik twinů utáhne i3-1215U (klient i localhost server na jednom stroji); latence smyčky senzor → kód → aktuátor přes localhost a přes síť; jestli jde RF prostředí twinu měnit za běhu; latence událost → zobrazení; odezva SSH v arm64 kontejneru přes binfmt; propustnost brokeru při N hráčích; pokrytí shimem u běžných Arduino knihoven.

## 9. Zadání researche: řízení času (uživatel, 2026-11-23)

**Proč:** čas se týká všech vrstev najednou a nedá se rozhodnout od stolu. Twiny jsou skutečný FW na hodinách hostitele; příběh potřebuje roky za hodiny; online svět je sdílený; architektura What If už má `WorldInstant` (návrh i128, epocha J2000 TT, nezměřeno), doménové hodiny a multirate scheduler (§2.6) a kauzální bariéry (GPT-05).

**Otázky:**

| # | Otázka | Kde hledat |
|---|---|---|
| T1 | Dá se čas twinu virtualizovat? Které cesty FW závisí na hodinách hostitele: `millis/micros/delay`, `esp_timer`, Wi-Fi a MQTT timeouty, keepalive, NTP/RTC, watchdog. Krokovaný, nebo škálovaný čas v shimu, a za jakou cenu pro věrnost? | `fw_twin_cpp/arduino_shim/src/Arduino.cpp`, `esp_timer.h`, `zonio_runtime/zrt_loop.cpp`; měření na 2–3 rodinách |
| T2 | Pozastavení a obnova twinu: zastavit proces, uložit NVS, obnovit. Jak FW reaguje na skok času (NTP, plánovače, statistiky)? | shim, NVS soubory, `twin_nvs_seed.h` |
| T3 | Vazba zrychlené makro domény na 1× mikro doménu: sample-and-hold, interpolace, injektované události; konzistence přes kauzální bariéry | `final_for_orchestrator.md` §2.5–2.7, GPT-05/06/07 |
| T4 | Sdílený online svět: globální čas, nebo bubliny na hráče (instance), hlasování o zrychlení, zpomalení serveru při přetížení | prior art: EVE Online Time Dilation, KSP time warp (fyzika vs. „on rails“), Paradox rychlosti, Factorio lockstep, MMO instancing |
| T5 | Kalendář příběhu: herní letopočet vs. skutečná data (posun, roky na kapitolu), větev budoucnosti od „dneška“ (`BranchId`) | §3.5 |
| T6 | Synchronizace hodin klient–server: časová razítka simulace na stimulech a příkazech, jitter, kompenzace latence ve smyčce regulace | §3.3; NTP/PTP principy, herní netcode |
| T7 | Astronomie a fyzika: oběžné dráhy, den a noc, roční období při zrychlení (adaptivní integrace vs. analytické dráhy) | W01, W04, GPT-06 |

**Výstup:** `research/claude/time-control-<datum>.md`: matice variant (věrnost × cena × online/offline), doporučení, měřicí plán. Lokální doklady mají přednost před webem. Každé číslo bez měření „návrh, nezměřeno“.
**Brána:** T1 a T2 doložené měřením aspoň na jedné rodině (grow_led nebo weather); T4 s aspoň třemi prior-art vzory a jejich kompromisy; doporučení slučitelné s §3.3 (server vlastní fyziku) a §3.7 (offline/online).

## Zdroje

Lokální: cesty v sekci 2.
Web (2026-11-23):
- World Bank: https://datacatalog.worldbank.org/public-licenses · https://www.worldbank.org/en/about/legal/terms-of-use-for-datasets
- IMF: https://www.imf.org/en/about/copyright-and-terms
- Eurostat: https://ec.europa.eu/eurostat/help/copyright-notice
- OECD (shrnutí SSDE): https://social-science-data-editors.github.io/reference/information/OECD.html
- ČSÚ: https://csu.gov.cz/conditions_for_use_and_further_dissemination
- ČNB ARAD: https://www.cnb.cz/arad/docs/en/guide/rules.html
- FRED: https://fred.stlouisfed.org/legal/
- V-Dem: https://v-dem.net/about/faq · GDELT: https://gdeltcloud.com/data · ACLED: https://acleddata.com/eula
- Screeps: https://docs.screeps.com/architecture.html · https://blog.screeps.com/2017/06/optimizations/ · isolated-vm: https://github.com/laverdet/isolated-vm
- Wasmtime determinismus: https://docs.wasmtime.dev/examples-deterministic-wasm-execution.html
- Firecracker: https://raw.githubusercontent.com/firecracker-microvm/firecracker/main/SPECIFICATION.md · v86: https://github.com/copy/v86
- ESP32 QEMU: https://arxiv.org/abs/2303.10204 · Wokwi: https://docs.espressif.com/projects/esp-idf/en/stable/esp32/third-party-tools/wokwi.html
- ARM emulace: https://hub.docker.com/r/dokmic/rpi · https://github.com/qemus/qemu-arm · https://hub.docker.com/r/tonistiigi/binfmt · https://wiki.debian.org/Arm64Qemu
- ns-3 TapBridge: https://www2.nsnam.org/docs/models/html/tap.html · limity real-time: https://arxiv.org/pdf/2510.27027
- Makro ABM: https://arxiv.org/abs/2409.18760 · https://link.springer.com/doi/10.1007/s00191-018-0594-0
- Stationeers IC10: https://stationeers-wiki.com/Integrated_Circuit_(IC10) · Bitburner: https://www.pcgamer.com/bitburner-is-an-idle-game-about-hacking-that-teaches-real-javascript
- Quaternius: https://quaternius.itch.io/animated-lowpoly-dinosaurs · Poly Pizza: https://poly.pizza/docs/press
- Hunyuan3D licence: https://huggingface.co/tencent/Hunyuan3D-2/blob/main/LICENSE · Hyper3D: https://hyper3d.ai/legal/terms
- Osobnostní práva: https://codozasady.pl/en/p/likenesses-in-computer-games-real-life-people- · https://gamedev.net/news/why-new-eu-deepfake-legislation-means-games-need-to-be-careful-when-featuring-real-world-people-and-locations-r4691/ · https://www.eff.org/deeplinks/2014/07/general-noriega-attacks-activision-how-right-publicity-led-dictator-censor-call
