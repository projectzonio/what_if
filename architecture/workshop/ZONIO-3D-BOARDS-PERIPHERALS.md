# Zonio Lab (Realita 1) — Inventář ESP desek a periferií (`zrfw` + wiki) a návrh parametrické 3D knihovny

Ticket: `WI-050` (`agent_pool/shared/briefs/WI-050.md`).  
Navazuje na: `architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md` (`WI-037`), `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioUnitAssembler.cs` (`WI-040`), `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioDesk3D.cs` (`WI-032`), `research/claude/wi041-elektro-architecture.md` (`WI-041`).  
Zdroje ze Zonia (čteno read-only z `D:/workspace/zonio_app`): `fw/zrfw/**`, `tools/knowledge/espressif-board-capabilities.v1.json`, `wiki/concept/espressif-board-capability-database.md`, `simulace/fw_twin_cpp/viz/graph_*.json`, `simulace/fw_twin_cpp/viz/server.mjs` a související wiki stránky `D:/workspace/zonio_app/wiki/entity/*.md`.

> **Pravidlo důkazů a nezměřených hodnot (`AGENTS.md`, `wiki/concept/research-evidence.md`):**  
> - Každý fakt o SoC, rodině firmware, desce, GPIO a periferii nese přesnou citaci `D:/workspace/zonio_app/...:řádky` (nebo `what_if/...:řádky`).  
> - Veškeré fyzické rozměry 3D modelů, měřítko na stole v Dílně, poloměry vodičů, rozpočty trojúhelníků a neověřené desky jsou výslovně označené **`návrh, nezměřeno`** / **`provisional`**.

---

## 1. Inventář aktivních rodin v `D:/workspace/zonio_app/fw/zrfw`

Aktivní strom `D:/workspace/zonio_app/fw/zrfw` obsahuje 6 adresářů podle cílového SoC (dočasné `.build/` a `temp/` vynechány): `ESP32/`, `esp32c3/`, `esp32c6/`, `esp32s3/`, `esp8266/`, `exp32s2/` *(pozn.: název složky `exp32s2` je v repozitáři s překlepem `exp` místo `esp`)*.

Mapování na `/api/families` v FW Twin Labu (`D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/server.mjs:87-138,1072`) vychází z definic `viz/graph_<familyId>.json`. Rodiny bez `graph_*.json` nejsou v `/api/families` registrovány jako twin-ready rodina.

### 1.1 `ESP32/` (classic ESP32, Xtensa dual-core)

| Rodina (nejnovější verze) | `DEVICE_TYPE` | `/api/families` (`graph_*.json`) | Periferie a GPIO z kódu (`esp_config.h`) | Stav desky / citace |
| --- | --- | --- | --- | --- |
| `ESP32/ambient_light_controller/v1` | `"esp32-ambient-light-zrfw"` (`:35`) | `ambient_light` (`graph_ambient_light.json`) | 0–10 V PWM dimmer na `PWM_PIN=25` (`1200 Hz`, 12-bit, LEDC), `LED_PIN=2`, `PIN_FIND_GATE=0`; senzor lux přes ESP-NOW/MQTT (`veml7700` vazba) | `ESP32-WROOM` v komentáři (`D:/workspace/zonio_app/fw/zrfw/ESP32/ambient_light_controller/v1/esp_config.h:35,78-91`; `wiki/entity/ambient-light-controller-espnow.md:121`) |
| `ESP32/grow_led_controller/v4` | `"esp32-grow-led-zrfw"` (`:56`) | `grow_led` (`graph_grow_led.json`; legacy `grow_led_v3`) | 0–10 V PWM (MeanWell driver) na `PWM_PIN=16` (`3000 Hz`, 12-bit, LEDC), `LED_PIN=2`, `PIN_FIND_GATE=0`; externí teplota přes MQTT/peer | `ESP32 Wemos D1 Mini` v komentáři (`D:/workspace/zonio_app/fw/zrfw/ESP32/grow_led_controller/v4/esp_config.h:56,99-112`) |
| `ESP32/heatpump_air_air/v1` | `"esp32-heatpump-aa-zrfw"` (`:66`) | `heatpump_aa` (`graph_heatpump_aa.json`, `board: esp32:esp32:esp32`) | 2× 0–10 V PWM: `CAPACITY_PWM_PIN=16`, `FAN_PWM_PIN=17` (`3000 Hz`, 12-bit); 3× relé active-LOW: `ENABLE_RELAY_PIN=18`, `HEAT_RELAY_PIN=19`, `COOL_RELAY_PIN=21`; RS-485 UART2: `RS485_RX_PIN=26`, `RS485_TX_PIN=27`, `RS485_DE_PIN=25` (`9600 baud`); 3× dry contact `INPUT_PULLUP`: `FREEZE_STAT_PIN=32`, `CONDENSATE_PIN=33`, `DEFROST_PIN=34` (input-only); `LED_PIN=2`, `PIN_FIND_GATE=0` | `PROVISIONAL` (`D:/workspace/zonio_app/fw/zrfw/ESP32/heatpump_air_air/v1/esp_config.h:43-50,66,85-129`) |

### 1.2 `esp32c3/` (ESP32-C3, RISC-V, 1× I2C controller)

| Rodina (nejnovější verze) | `DEVICE_TYPE` | `/api/families` (`graph_*.json`) | Periferie a GPIO z kódu (`esp_config.h`) | Stav desky / citace |
| --- | --- | --- | --- | --- |
| `esp32c3/contact_sensor/v1` | `"esp32c3-contact-zrfw"` (`:48`) | `contact_c3` (`graph_contact_c3.json`, `board: esp32:esp32:nologo_esp32c3_super_mini`) | Jazýčkový kontakt (reed switch) `REED_PIN=4` (`INPUT_PULLUP` k GND), `LED_PIN=8` (`active LOW`), `PIN_FIND_GATE=9` (BOOT) | `PROVISIONAL` (`D:/workspace/zonio_app/fw/zrfw/esp32c3/contact_sensor/v1/esp_config.h:29-32,48,67-71`) |
| `esp32c3/gt_probe/v4` | `"esp32c3-gt-probe-zrfw"` (`:35`) | *není v `graph_*.json`* | SPI TFT `ST7735` 1.8" (`160x128`, 8 MHz): `TFT_CS=7`, `TFT_RST=6`, `TFT_DC=5`, `TFT_MOSI=4`, `TFT_SCLK=3`, `TFT_BL=10`; `LED_PIN=8`, `PIN_FIND_GATE=9` | Profil `esp32-c3-super-mini-project-profile`, piny TFT z legacy sketche (`D:/workspace/zonio_app/fw/zrfw/esp32c3/gt_probe/v4/esp_config.h:7,35,46-73`) |
| `esp32c3/solax_cloud_bridge/v1` | `"esp32c3-solax-cloud-bridge-zrfw"` (`:70`) | `solax_bridge` (`graph_solax_bridge.json`, `board: esp32:esp32:nologo_esp32c3_super_mini`) | Žádný lokální senzor ani aktuátor (HTTP cloud poll vstup); `LED_PIN=8` (`LED_ON=LOW`), `PIN_FIND_GATE=9` | `ESP32-C3 SuperMini/ProMini` (`D:/workspace/zonio_app/fw/zrfw/esp32c3/solax_cloud_bridge/v1/esp_config.h:11,21-27,70,89-94`) |
| `esp32c3/weather/v4` | `"esp32c3-weather-zrfw"` (`:66`) | `weather_c3` (`graph_weather_c3.json`, `fwDir: .../weather/v1`) | Senzorová I2C větev (`Wire`, `PIN_SENSOR_SDA=8`, `PIN_SENSOR_SCL=9`): `BME280` (`0x76`/`0x77`) + `VEML7700` (`0x10`); displejová I2C větev (`Wire` pin-switch, `PIN_OLED_SDA=4`, `PIN_OLED_SCL=5`): `SSD1306` `128×32` (`0x3C`/`0x3D`); `PIN_FIND_GATE=9` (sdíleno s SCL, číst před `Wire.begin()`), `LED_PIN=2` (`active HIGH`) | Potvrzeno na živém HW (`COM11`, `c3-super-mini-weather-dual-i2c`) (`D:/workspace/zonio_app/fw/zrfw/esp32c3/weather/v4/esp_config.h:14-26,66,73-96`; `espressif-board-capabilities.v1.json:250-266`) |

### 1.3 `esp32c6/` (ESP32-C6, RISC-V, 6× LEDC PWM)

| Rodina (nejnovější verze) | `DEVICE_TYPE` | `/api/families` (`graph_*.json`) | Periferie a GPIO z kódu (`esp_config.h`) | Stav desky / citace |
| --- | --- | --- | --- | --- |
| `esp32c6/config_gate/v4` | `"esp32c6-config-gate-zrfw"` (`:56`) | `configgate` (`graph_configgate.json`, `fwDir: .../config_gate/v1`) | SoftAP `Zonio-Gate` + ESP-NOW autorita + MQTT discovery; `BOOT_BUTTON_PIN=9` (`active LOW`, `INPUT_PULLUP`), `STATUS_LED_PIN=8` | Profil `ESP32-C6` (`D:/workspace/zonio_app/fw/zrfw/esp32c6/config_gate/v4/esp_config.h:56-61`) |
| `esp32c6/greenhouse_vent/v1` | `"esp32c6-greenhouse-vent-zrfw"` (`:47`) | `greenhouse_vent_c6` (`graph_greenhouse_vent_c6.json`, `board: esp32:esp32:esp32c6`) | EC ventilátor: `FAN_PWM_PIN=6` (`25 kHz`, 10-bit LEDC), open-collector tacho `FAN_TACHO_PIN=7` (`INPUT_PULLUP`); `LED_PIN=8`, `PIN_FIND_GATE=9` | `PROVISIONAL` (`D:/workspace/zonio_app/fw/zrfw/esp32c6/greenhouse_vent/v1/esp_config.h:26-30,47,66-72`) |
| `esp32c6/hatchery/v5` | `"esp32c6-hatchery-zrfw"` (`:30`) | `hatchery_c6` (`graph_hatchery_c6.json`, `board: esp32:esp32:esp32c6`, `fwDir: .../hatchery/v1`) | 6× LEDC PWM (`3000 Hz`, 12-bit): `PWM_PIN=10` (slot 0), `SLOT1..5_OUTPUT_PIN` = `11, 3, 18, 19, 20`; 1× binární ON/OFF `SLOT6_OUTPUT_PIN=21`; `LED_PIN=8`, `PIN_FIND_GATE=15`; v databázi desek navíc `oneWire=2`, `i2cSda=6`, `i2cScl=7` | `provisional-board-match` na `esp32-c6-devkitc-1-v1.2` (`D:/workspace/zonio_app/fw/zrfw/esp32c6/hatchery/v5/esp_config.h:30,44-68`; `espressif-board-capabilities.v1.json:274-292`) |

### 1.4 `esp32s3/` (ESP32-S3)

| Rodina (nejnovější verze) | `DEVICE_TYPE` | `/api/families` (`graph_*.json`) | Periferie a GPIO z kódu (`esp_config.h`) | Stav desky / citace |
| --- | --- | --- | --- | --- |
| `esp32s3/blind_controller/v1` | `"esp32s3-blind-zrfw"` (`:14`) | `blind` (`graph_blind.json`) | 2× relé (rolety, `active LOW`): `RELAY_DOWN_PIN=3`, `RELAY_UP_PIN=4`; tlačítko `BTN_PIN=5` (`active HIGH`); `LED_PIN=2`, `PIN_FIND_GATE=0` | `esp_config.h` neuvádí obchodní desku (`D:/workspace/zonio_app/fw/zrfw/esp32s3/blind_controller/v1/esp_config.h:14,33-40`) |
| `esp32s3/csi_node/v1` | `"esp32s3-csi-node-zrfw"` (`:48`) | *není v `graph_*.json`* | Žádný externí senzor ani aktuátor (rádiové Wi-Fi CSI + ESP-NOW stimulus); `LED_PIN=2`, `PIN_FIND_GATE=0` | `S3 DevKit` v capture rigu (`D:/workspace/zonio_app/fw/zrfw/esp32s3/csi_node/v1/esp_config.h:48,56-59`; `wiki/entity/csi-capture-rig.md:35-36`) |
| `esp32s3/hrv_controller/v1` | `"esp32s3-hrv-zrfw"` (`:47`) | `hrv_s3` (`graph_hrv_s3.json`, `board: esp32:esp32:esp32s3`) | 2× ventilátor PWM (`25 kHz`, 10-bit LEDC): `SUPPLY_PWM_PIN=4`, `EXTRACT_PWM_PIN=5`; 2× tacho `INPUT_PULLUP`: `SUPPLY_TACHO_PIN=6`, `EXTRACT_TACHO_PIN=7`; bypass klapka relé `BYPASS_PIN=15` (`HIGH = open`); `LED_PIN=2`, `PIN_FIND_GATE=0` | `PROVISIONAL` (`D:/workspace/zonio_app/fw/zrfw/esp32s3/hrv_controller/v1/esp_config.h:25-30,47,66-76`) |

### 1.5 `esp8266/` (ESP8266, Wemos D1 Mini)

| Rodina (nejnovější verze) | `DEVICE_TYPE` | `/api/families` (`graph_*.json`) | Periferie a GPIO z kódu (`esp_config.h`) | Stav desky / citace |
| --- | --- | --- | --- | --- |
| `esp8266/base_validation/v6` | `"esp8266-base-zrfw"` (`:31`) | *není v `graph_*.json`* | Opt-in (`BASE_ENABLE_STATUS_LED=0`, `BASE_ENABLE_GATE_BUTTON=0`), výchozí piny `LED_PIN=2`, `PIN_FIND_GATE=0` | Fallback bez board záznamu (`D:/workspace/zonio_app/fw/zrfw/esp8266/base_validation/v6/esp_config.h:7,31,39-48`) |
| `esp8266/d1_relay/light_switch/v3` | `"d1-8266-relay-light-zrfw"` (`:32`) | `light` (`graph_light.json`) | Relé `RELAY_PIN=D1` (`GPIO5`, `HIGH=ON`), dotykové tlačítko `BTN_PIN=D2` (`GPIO4`, `HIGH=pressed`), `LED_PIN=2` (`active LOW`), `PIN_FIND_GATE=D6` (`GPIO12`) | `D1 Mini` (`D:/workspace/zonio_app/fw/zrfw/esp8266/d1_relay/light_switch/v3/esp_config.h:4,32,65-73`) |
| `esp8266/d1_relay/simple_button/v4` | `"d1-8266-simple-btn-zrfw"` (`:26`) | `simple_button` (`graph_simple_button.json`, `fwDir: .../v2`) | Relé `RELAY_PIN=D1` (`HIGH=ON`), `LED_PIN=2`, `PIN_FIND_GATE=D6` (ovládané přes MQTT) | `ESP8266 D1 Mini` (`D:/workspace/zonio_app/fw/zrfw/esp8266/d1_relay/simple_button/v4/esp_config.h:3,26,55-60`) |
| `esp8266/weather/bme280_only/v5` | `"d1-8266-bme280-zrfw"` (`:46`) | *není v `graph_*.json`* | I2C `BME280` (`0x76`/`0x77`): `I2C_SDA=D2`, `I2C_SCL=D1`; `LED_PIN=2`, `PIN_FIND_GATE=12` | D1 Mini piny (`D:/workspace/zonio_app/fw/zrfw/esp8266/weather/bme280_only/v5/esp_config.h:46,88-94`) |
| `esp8266/weather/veml_bme/veml_bme_zrt_v28` | `"d1-8266-bme-veml-zrfw"` (`:53`) | `weather` (`graph_weather.json`, `fwDir: .../veml_bme_zrt_v14`) | I2C `BME280` (`0x76`/`0x77`) + `VEML7700` (`0x10`): `I2C_SDA=D2`, `I2C_SCL=D1`; `LED_PIN=2`, `PIN_FIND_GATE=12` | Potvrzeno na `Wemos D1 mini clone (CH340, COM6)` (`D:/workspace/zonio_app/fw/zrfw/esp8266/weather/veml_bme/veml_bme_zrt_v28/esp_config.h:53,116-123`; `wiki/entity/physical-gate-weather-bringup.md:31`) |

### 1.6 `exp32s2/` (ESP32-S2, WEMOS/LOLIN S2 Mini)

| Rodina (nejnovější verze) | `DEVICE_TYPE` | `/api/families` (`graph_*.json`) | Periferie a GPIO z kódu (`esp_config.h`) | Stav desky / citace |
| --- | --- | --- | --- | --- |
| `exp32s2/boiler_controller/v1` | `"s2mini-boiler-zrfw"` (`:54`) | `boiler_s2` (`graph_boiler_s2.json`, `board: esp32:esp32:lolin_s2_mini`) | Bez lokálních silových pinů (řídí vzdáleně přes MQTT); `LED_PIN=15` (`LED_ON=LOW`), `PIN_FIND_GATE=0` | `lolin_s2_mini` (`D:/workspace/zonio_app/fw/zrfw/exp32s2/boiler_controller/v1/esp_config.h:17-20,54,73-77`) |
| `exp32s2/gate_probe/v8` | `"esp32s2-gate-probe-zrfw"` (`:12`) | *není v `graph_*.json`* | Bez senzorů (Wi-Fi/MQTT kurýr k AP Config Gate); `PIN_FIND_GATE=0`, `LED_PIN=15` | `Lolin/Wemos S2 mini` (`D:/workspace/zonio_app/fw/zrfw/exp32s2/gate_probe/v8/esp_config.h:12,34-38`) |
| `exp32s2/hvac_controller/v1` | `"s2mini-hvac-zrfw"` (`:50`) | `hvac_s2` (`graph_hvac_s2.json`, `board: esp32:esp32:lolin_s2_mini`) | 2× relé (`active LOW`): `HEAT_RELAY_PIN=7`, `COOL_RELAY_PIN=9`; 1× ventilátor PWM `FAN_PWM_PIN=11` (`25 kHz`, 10-bit LEDC); 2× dry contact `INPUT_PULLUP`: `FREEZE_STAT_PIN=12`, `CONDENSATE_PIN=13`; `LED_PIN=15`, `PIN_FIND_GATE=0` | `PROVISIONAL`, `lolin_s2_mini` (`D:/workspace/zonio_app/fw/zrfw/exp32s2/hvac_controller/v1/esp_config.h:29-34,50,69-80`) |
| `exp32s2/oscilloscope/v2` | `"oscilloscope"` (`:20`) | *není v `graph_*.json`* | 12-bit ADC vstup `PIN_ADC=1` (`A0`, ~1 kHz fast lane); volitelná relé rozsahu `PIN_RANGE_0=4`, `PIN_RANGE_1=5` (nepoužito); `LED_PIN=15`, `PIN_FIND_GATE=0` | `Wemos S2 Mini` (`D:/workspace/zonio_app/fw/zrfw/exp32s2/oscilloscope/v2/esp_config.h:20,54-63`) |
| `exp32s2/pwm_tester/v2` | `"pwm_tester"` (`:12`) | `pwm_tester_s2` (`graph_pwm_tester_s2.json`, `board: esp32:esp32:lolin_s2_mini`, `fwDir: .../v1`) | 6× PWM vstup `PIN_SLOT0..5_INPUT = 1..6` + 1× binární vstup `PIN_SLOT6_INPUT=7`; `PIN_FIND_GATE=0`, `LED_PIN=15` | `lolin_s2_mini` (`D:/workspace/zonio_app/fw/zrfw/exp32s2/pwm_tester/v2/esp_config.h:12,31-42`; `espressif-board-capabilities.v1.json:304-318`) |
| `exp32s2/radar/v5` | `"s2-radar-ld2402-zrfw"` (`:20`) | `radar` (`graph_radar.json`, `fwDir: .../radar/v4`) | Radar `LD2402`/`LD2404` přes UART + digitální IO: `PIN_RX=37`, `PIN_TX=39`, `PIN_IO=5`; `LED_PIN=15`, `PIN_FIND_GATE=0` | `Wemos S2 Mini` (`D:/workspace/zonio_app/fw/zrfw/exp32s2/radar/v5/esp_config.h:20,62,69-74`) |

---

## 2. Desky a pinové mapy z mem vrstvy Zonia (`wiki/` + `espressif-board-capabilities.v1.json`)

Databáze `D:/workspace/zonio_app/tools/knowledge/espressif-board-capabilities.v1.json` striktně odděluje oficiální fakta Espressif SoC/desek od profilů třetích stran (`espressif-board-capabilities.v1.json:5`).

| ID profilu / desky | Výrobce | SoC | Klasifikace pravdivosti | Ověřená fakta a omezení pinů | Citace |
| --- | --- | --- | --- | --- | --- |
| `esp32-c6-devkitc-1-v1.2` | Espressif | `esp32c6` | **Oficiální deska** (`officialBoard: true`), ale pro `hatchery` jen **`provisional-board-match`** | Vyvedené GPIO: `0–13, 15–23`; rezervované role: `rgbLed:[8]`, `bootButton:[9]`, `usbDMinus:[12]`, `usbDPlus:[13]`, `uart0Tx:[16]`, `uart0Rx:[17]`. LEDC: 6 nezávislých kanálů (`low` mode). | `espressif-board-capabilities.v1.json:120-192,274-302`; `espressif-board-capability-database.md:48-66`; `wiki/entity/hatchery-controller-zrfw.md:133` |
| `lolin-s2-mini-project-profile` | WEMOS / LOLIN | `esp32s2` | **Třetí strana** (`officialBoard: false`), HW měření na jednom kusu (`esptool flash_id`) | Čip `ESP32-S2FNR2` (4 MB flash + 2 MB PSRAM v pouzdře → **GPIO26–32 obsazené**, nedostupné aplikaci); native USB-OTG; LEDC: 8 kanálů (`low`). V kódu rodin: `LED_PIN=15`, `PIN_FIND_GATE=0`. | `espressif-board-capabilities.v1.json:75-88,194-224`; `exp32s2/pwm_tester/v2/esp_config.h:38-39` |
| `esp32-c3-super-mini-project-profile` | generic (bez jednoho výrobce) | `esp32c3` | **Třetí strana** (`officialBoard: false`), `firmware-evidence` na HW (`COM11`) | `availableHeaderGpios` úmyslně chybí (nezadávat odhadnutý header!). Ověřené piny: `bootButton:[9]` (= `PIN_FIND_GATE=9`, sdíleno s `SENSOR_SCL=9`), `SENSOR_SDA=8`, `OLED_SDA=4`, `OLED_SCL=5`; pouze 1× I2C (`Wire`, `Wire1` neexistuje). LEDC: 6 kanálů (`low`). | `espressif-board-capabilities.v1.json:105-118,226-272`; `esp32c3/weather/v4/esp_config.h:14-26` |
| `esp32doit-devkit-v1` / `ESP32 Wemos D1 Mini` / `ESP32-WROOM` | third-party / Espressif | `esp32` | **`provisional` / komentáře v kódu** (bez záznamu v `boards[]` v capability DB) | Oficiálně pro SoC `esp32`: 16 LEDC kanálů (8 high + 8 low). V kódu `zrfw`: `LED_PIN=2`, `PIN_FIND_GATE=0`, `GPIO34` jen vstup (`heatpump_air_air`). | `espressif-board-capabilities.v1.json:58-73`; `wiki/entity/grow-led-controller-esp32.md:395`; `ESP32/heatpump_air_air/v1/esp_config.h:49` |
| `S3 DevKit` (`esp32:esp32:esp32s3`) | Espressif / third-party | `esp32s3` | **`provisional`** (bez záznamu v `boards[]` v capability DB; použito v CSI rigu) | Oficiálně pro SoC `esp32s3`: 8 LEDC kanálů (`low`). V kódu `zrfw`: `LED_PIN=2`, `PIN_FIND_GATE=0`. | `espressif-board-capabilities.v1.json:90-103`; `wiki/entity/csi-capture-rig.md:35-36`; `esp32s3/csi_node/v1/esp_config.h:58-59` |
| `Wemos D1 mini` (clone, CH340) | third-party | `esp8266` | **Fallback** (bez SoC/board záznamu v capability DB; potvrzen `COM6` bringup) | D1 Mini mapování v `zrfw`: `D1=GPIO5`, `D2=GPIO4`, `D6=GPIO12`, `LED_PIN=2` (`active LOW`). POZOR: externí CH340 resetuje desku při otevření sériového portu. | `esp8266/d1_relay/light_switch/v3/esp_config.h:65-68`; `wiki/entity/physical-gate-weather-bringup.md:31`; `wiki/concept/serial-log-as-a-service.md` (`wiki/index.md:168`) |

---

## 3. Parametrický katalog 3D komponent pro Dílnu Reality 1

### 3.1 Měřítko vůči `ZonioDesk3D` a `ZonioUnitAssembler`

V současné scéně Dílny (`engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioDesk3D.cs:22,61-65`) stojí pracovní stůl na `DeskPosition = (67.8, 0, 48.8)` s deskou `1.6 m × 0.08 m × 0.9 m` ve výšce `0.78 m`, zatímco `ZonioUnitAssembler.cs:121-125` kreslí jednotky na podlaze jako podstavec `1.2 × 0.5 × 1.2 m` + válec + kouli.

- **Měřítko vizuálu (`návrh, nezměřeno`):** Pro čitelnost součástek na pracovním stole (`ZonioDesk3D`) i ve slotech na patře navrhujeme jednotný škálovací faktor `VisualScale` (např. `1.0` = reálné metry pro přesné CAD osazení na stole, nebo `4.0`–`8.0` = zvětšený „výukový/dílenský“ režim pro pohled z chůze `WorkshopWalker`, výchozí hodnota **`návrh, nezměřeno`** až do vizuální kontroly v Unity).
- Všechny vnitřní souřadnice komponent v knihovně se definují v reálných milimetrech (`mm`) a převod do Unity metrů provádí jediná konstanta `MmToMeters = 0.001f * VisualScale` (rozteč pinových lišt `2,54 mm` = `0.00254 m` při `VisualScale = 1.0`).

### 3.2 Čtyři třídy parametrických 3D komponent

#### A. Dev boards (`BoardModelSpec`)
Každá vývojová deska se skládá z procedurálních primitiv (sdílené materiály jako v `ZonioUnitAssembler.cs:22-28`, bez externích meshů):
1. **DPS (PCB):** kvádr s barvou podle varianty (zelená/modrá/černá/fialová — `návrh, nezměřeno`), tloušťka `1.6 mm` (`návrh, nezměřeno`).
2. **USB konektor:** `USB-C` (ESP32-C3 SuperMini, LOLIN S2 Mini, ESP32-C6-DevKitC-1, S3 DevKit) nebo `Micro-USB` (Wemos D1 Mini, starší ESP32 DevKit) na hraně `z = -length/2` (`návrh, nezměřeno`).
3. **Wi-Fi / RF modul (stínicí plech + PCB anténa):** kovový kvádr na opačné straně než USB (`návrh, nezměřeno`).
4. **Dvě pinové lišty `2,54 mm`:** levá a pravá řada pinů po `N` pinech s osovou roztečí `pitchMm = 2.54` (`0.00254 m` při `VisualScale = 1.0`); každý pin má vlastní souřadnici svorky v lokálním prostoru desky.
5. **Stavová RGB / LED + BOOT tlačítko:** malý kvádr/kapsle napojená na `lifecycleState` (`provisioning` = žlutá, `online` = zelená, `fault` = červená, `removed` = šedá, shodně s `ZonioUnitAssembler.cs:176-182`).

*Orientační rozměry rodin (`návrh, nezměřeno` — před implementací ověřit proti fyzickým deskám nebo nechat parametrické):*
- `esp32-c3-super-mini`: ~`22.5 × 18.0 mm`, 2×8 pinů (`návrh, nezměřeno`)
- `lolin-s2-mini`: ~`34.3 × 25.4 mm`, 2×16 pinů v dvojřadých lištách (`návrh, nezměřeno`)
- `wemos-d1-mini` (`esp8266`): ~`34.2 × 25.6 mm`, 2×8 pinů (`návrh, nezměřeno`)
- `esp32-c6-devkitc-1` / `esp32-devkit` / `esp32-s3-devkit`: ~`55.0 × 28.0 mm`, 2×15–22 pinů (`návrh, nezměřeno`)

#### B. Breakout moduly (`PeripheralModuleSpec`)
Kategorie odvozené přímo z aktivních `zrfw` rodin:
1. **Senzory prostředí (`sensor-i2c`):** `BME280` (teplota/vlhkost/tlak, I2C 4-pin `VCC/GND/SCL/SDA`), `VEML7700` (lux, I2C 4-pin).
2. **Přítomnost a kontakt (`sensor-radar`, `sensor-reed`):** `LD2402`/`LD2404` radar modul (PCB + milimetrová anténa + 4/5-pin UART/IO), jazýčkový kontakt (`REED_PIN` + GND).
3. **Displeje (`display-i2c`, `display-spi`):** `SSD1306` OLED `128×32` (I2C 4-pin), `ST7735` 1.8" TFT `160×128` (SPI 8-pin: `VCC, GND, CS, RST, DC, MOSI, SCLK, BL`).
4. **Relé moduly (`actuator-relay-1ch`, `actuator-relay-2ch`, `actuator-relay-3ch`):** malé DPS + modrá relé kostka (1/2/3 ks) + šroubová svorkovnice + `2,54 mm` vstupní lišta (`VCC/GND/IN1..N`).
5. **PWM / MOSFET / 0–10 V drivery a sběrnice (`driver-pwm-010v`, `transceiver-rs485`, `probe-tacho-input`):** DPS + chladič/čip/konektor + `2,54 mm` lišta.

#### C. Breadboard & Perfboard (`ProtoBoardSpec`)
- **Breadboard (`kind: "breadboard"`):** parametrická mřížka otvorů s roztečí `2.54 mm`:
  - `rows` (např. `30` nebo `63` řad `a..e` | středová mezera `7.62 mm` | `f..j` — `návrh, nezměřeno`),
  - horní a spodní napájecí lišta (`+` červená, `-` modrá),
  - elektricky propojené skupiny (každý 5-bodový sloupec `a..e` sdílí uzel `netId`, každá napájecí lišta sdílí uzel `+`/`-`).
- **Perfboard (`kind: "perfboard"`):** parametrická matice `cols × rows` s roztečí `2.54 mm` a měděnými pájecími ploškami (bez předem propojených skupin, případně s volitelnými můstky).

#### D. Dupont vodiče (`DupontWireSpec`)
- Parametrické propojení `sourceTerminalId -> targetTerminalId`:
  - koncovky na obou koncích (`"M"` = pin + plastové pouzdro, `"F"` = plastové pouzdro na header pin),
  - trasa vodiče jako lomená trubka / Bézierův oblouk s pevným počtem segmentů (`segments = 8..12`, `wireRadiusMm = 0.65`, `návrh, nezměřeno`),
  - barevné kódování podle role signálu (`VCC/5V/3V3` = červená, `GND` = černá/modrá, `I2C/SPI/UART/PWM/GPIO` = žlutá/zelená/oranžová/bílá — `návrh, nezměřeno`).
- **Napojení na `ZonioUnitLinkDef` (`ZonioModels.cs:134-145`):**
  - Logické vazby `ZonioUnitLinkDef` (`link_bridge`, `source_topic`, `home_binding`) nadále představují síťovou/MQTT vazbu mezi jednotkami (`ZonioUnitAssembler.cs:143-173`).
  - Lokální drátování mezi deskou, breakout modulem a breadboardem v rámci jedné jednotky (nebo mezi sousedními jednotkami na stole, např. `hatchery` -> `pwm_tester`, `espressif-board-capabilities.v1.json:306`) používá `DupontWireSpec` s odkazy na unikátní ID svorek.

---

## 4. C#-přátelský datový model svorek a komponent (`JsonUtility` + `ElectroTerminalDef`)

Všechna DTO dodržují konvenci `ProtocolModels.cs` a `ZonioModels.cs:9-145`: `[Serializable] public sealed class`, veřejná camelCase pole, bez slovníků (`Dictionary` nepodporuje `UnityEngine.JsonUtility`), s výchozími prázdnými řetězci / poli.

### 4.1 Unikátní ID svorky a sladění s `ElectroTerminalDef`

- **Kanonický formát ID svorky:** `<unitId>:pin:<pinId>` (pro podkomponenty na stole/jednotce `<unitId>:<subComponentId>:pin:<pinId>`), kde `<pinId>` odpovídá `terminalId` z `ElectroTerminalDef` (`research/claude/wi041-elektro-architecture.md:53`): např. `"gpio_8"`, `"gpio_9"`, `"3v3"`, `"gnd"`, `"vin"`, `"sda"`, `"scl"`, `"pwm_0"`, `"relay_in_1"`.
- **Sladění polí s `ElectroTerminalDef` (`research/claude/wi041-elektro-architecture.md:49-59`):** každá svorka nese `pinId` (mapuje se na `terminalId`), `poleRole` (`V+`, `V-`, `GND`, `SIG_A`, `SIG_D`, `PWM`, `ADC`), `direction` (`in`, `out`, `bidir`) a `nominalVoltageV` (`3.3`, `5.0`, `10.0`, `návrh, nezměřeno`).

### 4.2 Navržená DTO schémata (`návrh, nezměřeno`)

```csharp
[Serializable]
public sealed class TerminalPinSpec
{
    public string terminalUid = "";      // "<unitId>:pin:<pinId>"
    public string pinId = "";            // např. "gpio_8", "gnd", "3v3"
    public string label = "";            // popis na hedvábném potisku, např. "SDA/8"
    public string poleRole = "SIG_D";    // V+ | V- | GND | SIG_A | SIG_D | PWM | ADC
    public string direction = "bidir";   // in | out | bidir
    public double nominalVoltageV = 3.3; // návrh, nezměřeno
    public float localXMm;
    public float localYMm;
    public float localZMm;
    public string gender = "M";          // M (header pin) | F (socket/hole)
}

[Serializable]
public sealed class BoardModelSpec
{
    public string boardId = "";          // např. "esp32-c3-super-mini-project-profile"
    public string socId = "";            // "esp32" | "esp32s2" | "esp32s3" | "esp32c3" | "esp32c6" | "esp8266"
    public string identityStatus = "provisional"; // official | firmware-evidence | provisional-board-match | provisional
    public string usbKind = "usb-c";     // usb-c | micro-usb | none
    public float widthMm;                // návrh, nezměřeno
    public float lengthMm;               // návrh, nezměřeno
    public float thicknessMm = 1.6f;     // návrh, nezměřeno
    public float pinPitchMm = 2.54f;
    public string pcbColorHex = "#1B5E20";
    public int statusLedGpio = -1;
    public int bootButtonGpio = -1;
    public TerminalPinSpec[] pins = Array.Empty<TerminalPinSpec>();
}

[Serializable]
public sealed class PeripheralModuleSpec
{
    public string moduleId = "";         // např. "bme280-i2c", "veml7700-i2c", "ld2402-radar", "relay-1ch"
    public string category = "";         // sensor-i2c | sensor-radar | sensor-reed | display | relay | pwm-driver | rs485
    public float widthMm;                // návrh, nezměřeno
    public float lengthMm;               // návrh, nezměřeno
    public float heightMm;               // návrh, nezměřeno
    public TerminalPinSpec[] pins = Array.Empty<TerminalPinSpec>();
}

[Serializable]
public sealed class ProtoBoardSpec
{
    public string protoId = "";          // např. "breadboard-400" | "perfboard-50x70"
    public string kind = "breadboard";   // breadboard | perfboard
    public int cols;                     // návrh, nezměřeno
    public int rows;                     // návrh, nezměřeno
    public float pinPitchMm = 2.54f;
    public bool hasPowerRails = true;
    public TerminalPinSpec[] holes = Array.Empty<TerminalPinSpec>();
}

[Serializable]
public sealed class DupontWireSpec
{
    public string wireId = "";
    public string sourceTerminalUid = "";
    public string targetTerminalUid = "";
    public string sourceGender = "F";    // M | F
    public string targetGender = "F";    // M | F
    public string colorHex = "#E53935";  // návrh, nezměřeno
    public float radiusMm = 0.65f;       // návrh, nezměřeno
    public float archHeightMm = 12.0f;   // návrh, nezměřeno
    public string linkedZonioLinkId = ""; // volitelná vazba na ZonioUnitLinkDef.linkId
}
```

---

## 5. Rozpad na navazující implementační tickety

| Pořadí | Ticket (návrh) | Velikost & závislosti | Přesný write scope | Měřicí a akceptační brány |
| --- | --- | --- | --- | --- |
| **1** | **Katalog desek/periferií + DTO (`BoardCatalog`)** | **S**, závisí na `WI-050` | `src/WhatIf.Workshop.Server/ZonioBoardCatalog.cs`, `src/WhatIf.Workshop.Server/ProtocolModels.cs`, `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioModels.cs`, `data/workshop/zonio-boards.v0.json`, `tests/WhatIf.Workshop.Server.Tests/*` | Jednotkové testy mapování všech 6 SoC / aktivních `zrfw` rodin, unikátnost `terminalUid`, `JsonUtility` round-trip, `scripts/check.ps1` exit `0`. |
| **2** | **Procedurální 3D generátor desek, modulů a protoboardů v Unity** | **M**, závisí na Tick. 1 | `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioBoardMeshBuilder.cs`, `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioUnitAssembler.cs`, `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioDesk3D.cs` | Nahrazení podstavce/válce/koule v `ZonioUnitAssembler.cs` parametrickými modely na `ZonioDesk3D`/slotech; sdílené materiály/meshe; **1080p P95 frame-time a `PeakWorkingSet64`** přes `tools/whatif-workshop/measure-reality1-assembly.ps1` bez regrese oproti `WI-040`. |
| **3** | **Dupont vodiče + napojení na lokální zapojení a `ZonioUnitLinkDef`** | **M**, závisí na Tick. 2 | `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioDupontWireRenderer.cs`, `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioUnitAssembler.cs`, `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioBuildPanel.cs`, `tools/whatif-workshop/measure-reality1-assembly.ps1` | Vykreslení `DupontWireSpec` mezi `terminalUid` (vč. `hatchery` -> `pwm_tester` a I2C/relé breakoutů), zachování `ZonioUnitLinkDef` čar mezi vzdálenými jednotkami, **1080p P95 a `PeakWorkingSet64`** brána v Unity. |
