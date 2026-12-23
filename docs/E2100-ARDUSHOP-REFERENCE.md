# ArduShop E2100 product details

This page records the product description, specifications, pinout, and wiring examples from ArduShop's listing for the Mini E2100 scan engine. How to seat the 12-pin cable on the DIYLibrary kiosk, and which supply voltage to use, is in [E2100-FPC.md](E2100-FPC.md). Setup barcodes, including USB and TTL-UART mode, are in the [E2100 Barcode Reading Engine User Manual V1.1.1](E2100-USER-MANUAL-V1.1.1.pdf).

ArduShop lists the supply as 5 V. The numbers below are that listing. The OEM engine specification is 3.3 V DC; the caution is in [E2100-FPC.md](E2100-FPC.md#power).

## Product description

Scanner that can be used for scanning 1D and 2D barcodes.

Development boards have a serial (UART) port that can be used to communicate with the scanner. Below is an example of a connection using only a USB-Serial module; however, the module can easily be replaced with a development board while maintaining the same connection method.

## Technical specifications

| Item | ArduShop listing |
| --- | --- |
| Connection | FPC 12p with 0.5 mm pitch |
| Power supply voltage | 5 V. See the [voltage caution](E2100-FPC.md#power). The OEM E2100 specification is 3.3 V DC |
| Current consumption | 190 mA (max 220 mA) |
| Image sensor | CMOS 640 × 480 |
| Illumination | White LED |
| Aiming | Red LED (line) |
| 1D codes | Codabar, Code39, Code 32, Interleaved 2 of 5, Industrial 2 of 5, Matrix 2 of 5, Code 11, Code 128, UPC-A, UPC-E, EAN-8, EAN-13, MSI, ISSN, ISBN, GS1 DataBar |
| 2D codes | PDF417, MicroPDF417, QR Code, Micro QR, Aztec, Data Matrix |
| Operating temperature | −10 to 60 °C |
| Dimensions | 12.55 × 13 × 28.55 mm |

## Pinout

| Pin | Name | Type | Description |
| --- | --- | --- | --- |
| 1 | NC | | |
| 2 | VCC | DC power supply | 5 V DC |
| 3 | GND | Digital ground | GND |
| 4 | Rx | Input | TTL serial input |
| 5 | Tx | Output | TTL serial output |
| 6 | USB_D- | Input/Output | D− signal |
| 7 | USB_D+ | Input/Output | D+ signal |
| 8 | NC | | |
| 9 | BPR | Output | Buzzer signal output |
| 10 | LED | Output | LED output indicating successful decoding, low-level signal 150 ms |
| 11 | NC | | |
| 12 | TRIG | Input | Input signal to start scanning, low-level signal |

Pin 2 is listed here as 5 V DC because that is what the ArduShop table says. Power guidance for this kiosk is in [E2100-FPC.md](E2100-FPC.md#power).

Pin 9 in the examples below goes to a passive buzzer module's I/O pin. Why that has to be a passive module, and how to build the same beep from a bare buzzer, is in [E2100-BEEP-CIRCUIT.md](E2100-BEEP-CIRCUIT.md).

Pin 12 in the examples below goes to a microswitch. How a Raspberry Pi switches that same pin from software is in [E2100-TRIGGER-CIRCUIT.md](E2100-TRIGGER-CIRCUIT.md).

## Connection example 1: USB-TTL converter

Parts:

- 1× barcode scanner module E2100 RS232 (`AKLVUL_E2100_TTL`)
- 1× USB to serial module HT42B534 GroundStudio (`UVEBZY_AAA`)
- 1× FPC GroundStudio 12-pin module (`UVNCQJ_AAA`)
- 1× passive buzzer module (`DIHMTD_Buzz-pasiv`)
- 1× microswitch (`TXAKQL_3JWD-DBHD-13.5-125`)
- Jumper wires

Wiring:

| FPC pin | Holtek USB-TTL | Buzzer | Switch |
| --- | --- | --- | --- |
| 2 | VCC | VCC | |
| 3 | GND | GND | NO |
| 4 | TXO | | |
| 5 | RXI | | |
| 9 | | I/O | |
| 12 | | | C |

Connect the Holtek USB serial module to a computer and open a serial monitor at 9600 baud (for example the Arduino IDE Serial Monitor). Pressing the button lights the LED until a scan is performed, transmits the code via serial, and turns the LED off until the button is pressed again.

## Connection example 2: Jade U1 and I2C OLED

The Jade U1 is an Uno-compatible development board. Parts:

- 1× barcode scanner module E2100 RS232 (`AKLVUL_E2100_TTL`)
- 1× GroundStudio Jade U1 (`RZUJBN_AAA`)
- 1× FPC GroundStudio 12-pin module (`UVNCQJ_AAA`)
- 1× passive buzzer module (`DIHMTD_Buzz-pasiv`)
- 1× microswitch (`TXAKQL_3JWD-DBHD-13.5-125`)
- 1× 0.96" I2C blue OLED display JMD0.96D-1 (`REANDH_OLED_12C_JMD`)
- Jumper wires

Wiring. "Uno" is the Jade U1 header, numbered as on an Arduino Uno.

| FPC pin | Uno | Display | Buzzer | Switch |
| --- | --- | --- | --- | --- |
| 2 | 5V | VCC | VCC | |
| 3 | GND | GND | GND | NO |
| 4 | 3 | | | |
| 5 | 2 | | | |
| 9 | | | I/O | |
| 12 | | | | C |
| | SDA | SDA | | |
| | SCL | SCL | | |

Upload `E2100-Scanner_SoftwareSerial.ino`. Holding the button lights the LED until a scan is performed, transmits the code via serial, displays it on the OLED, and turns the LED off until the button is held again.

## Package contents

- 1× barcode scanner module E2100 RS232
- 1× 12-pin, 60 mm flexible cable, 0.5 mm pitch

## Product details

| Field | Value |
| --- | --- |
| Product code / reference | `AKLVUL_E2100_TTL` |
| EAN-13 | `6427854003065` |
| Cable length | 6 cm (0.06 m) |
| Pitch | 0.5 mm |
| Communication interface | UART |
| Connector family | FFC/FPC |
| Pin count | 12 |
| Supply voltage | 5 V (ArduShop listing; OEM rating and the kiosk recommendation are in [E2100-FPC.md](E2100-FPC.md#power)) |
| Current consumption | 190 mA (0.19 A) |
| Maximum current consumption | 220 mA (0.22 A) |
| Camera sensor | CMOS |
| Camera resolution | 640 × 480 |
| Logic compatibility | TTL |

## Source

Transcribed from the ArduShop product page. Price, stock, and the shop's EU product-safety legal text stay on that page.

| | |
| --- | --- |
| Title | Modul scanner coduri de bare 1D/2D E2100, UART TTL |
| Product code | `AKLVUL_E2100_TTL` |
| EAN-13 | `6427854003065` |
| URL | <https://ardushop.ro/en/tools/290-modul-scanner-coduri-de-bare-e2100-rs232-6427854003065.html> |
| Retrieved | 2026-12-18 |
