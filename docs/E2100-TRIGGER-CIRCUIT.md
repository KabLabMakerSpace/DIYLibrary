# Mini E2100 trigger circuit

Pin 12 (`TRIG`) on the Mini E2100's 12-pin, 0.5 mm FPC is the scan trigger. It is active low: pull the pin to `GND` to start a read. On the DIYLibrary kiosk the engine reads membership cards and book ISBNs. This page is how a Raspberry Pi turns that pin on and off from software, so capture can follow the kiosk page.

Seating the cable, the full pinout, and the 3.3 V power rule are in [E2100-FPC.md](E2100-FPC.md). A beep on pin 9 is in [E2100-BEEP-CIRCUIT.md](E2100-BEEP-CIRCUIT.md). The kiosk still reads the decoded barcode as USB keyboard input; that path is in the [design notes](DESIGN.md). The circuit here only gates whether the engine is allowed to scan.

Leave pin 2 (`VCC`) powered at 3.3 V the whole time. Switch pin 12.

## Why switch pin 12

The engine draws **190 mA typical / 220 mA maximum** at 3.3 V. A Pi GPIO cannot switch that current, and the Pi's 3.3 V pin is a poor place to hang a 250–300 mA load. See [Power](E2100-FPC.md#power).

Cutting pin 2 also drops the USB device. The next power-up has to boot the engine and re-enumerate as a USB HID keyboard, which takes on the order of **1–2 s** before the kiosk can see another scan. Pin 12 changes state immediately. The USB keyboard stays enumerated, and the GPIO only has to drive a transistor base.

## Signal

These figures are from the [E2100 Barcode Reading Engine User Manual V1.1.1](E2100-USER-MANUAL-V1.1.1.pdf), **Chapter 3 Reading mode settings**, printed pages 17–21. In this PDF file the catalog sits in front, so those printed pages are file pages 30–34.

Pin 12 is the active-low trigger input. The factory reading mode is **Level trigger mode**. The engine enters the reading state while the trigger pin is low. After a successful decode, or after the pin is released, reading ends. The next decode needs the pin to go low again. The aimer stays lit until that happens, then the line goes idle, the same behavior as the momentary button in [E2100-FPC.md](E2100-FPC.md#uart--ttl-wiring).

The other reading modes do not give the Pi page-by-page control of pin 12:

| Mode | Manual heading | What pin 12 does | Use on this kiosk |
| --- | --- | --- | --- |
| Level trigger (default) | Level trigger mode (default), p. 17 | Low starts a read. Success or release ends it. Next read needs a new low. | Yes. This is the mode to keep. |
| Induction trigger | Induction trigger mode, p. 17 | The engine reads when a barcode is presented, until success or the one-read timeout. A new barcode starts another read. | No. Capture is not gated by pin 12. |
| Continuous | Continuous Mode, p. 17–18 | The engine reads all the time after the mode barcode is scanned. | No. The aimer stays on, and pin 12 cannot turn capture off. |
| Command | Command Mode, p. 19 | Start and stop come from serial or HID POS commands. | No. Command mode is not available on USB keyboard (HID). |

**One read timeout** (printed pages 19–20) applies in sense trigger, level trigger, and command mode. The default is **3 s**. Labeled choices are 3 s, 7 s, and 10 s. A custom value is in 0.1 s steps; 0 means the engine stays in the reading state. If a member is slow, the 3 s timeout ends the read even while pin 12 is still low. Drive pin 12 high, then low again, to start another attempt.

**Repeat code interval** (printed pages 20–21) is only for induction trigger and continuous mode. Default **500 ms**. It does not apply in level trigger mode. After the Pi re-arms pin 12, the same barcode can be read again at once. The kiosk already ignores a repeat of the same code within 400 ms.

Sleep mode (printed pages 15–16) is off by default. It is valid only in level trigger and command mode. Leave it off unless you have a reason to let the engine hibernate after pin 12 is released.

## Parts

- Mini E2100 on the 12-pin FPC, powered at 3.3 V, USB `D+` / `D−` to the Pi. Cable and power: [E2100-FPC.md](E2100-FPC.md).
- NPN transistor: `2N3904` or `2N2222`. A `2N7000` N-MOSFET can take the same three nodes (gate, drain, source) when that is the part on the bench.
- `1 kΩ` resistor, in series with the base (or the MOSFET gate).
- `10 kΩ` resistor, from the base (or gate) to `GND`. During Pi boot the GPIO is an input and can float. This pull-down holds the transistor off, so pin 12 stays released and the scanner stays idle.
- One free 3.3 V GPIO. The test snippet below uses **GPIO17** (physical pin 11). Any unused GPIO works. Do not use a 5 V pin.

The `1 kΩ` base resistor keeps the GPIO current near **2.6 mA** (`(3.3 V − 0.7 V) / 1 kΩ`), well inside a Pi GPIO's limit. The collector only has to sink the current that holds pin 12 low.

## Wiring

GPIO **high** turns the transistor on, pulls pin 12 to `GND`, and enables a scan. GPIO **low** turns the transistor off, releases pin 12, and disables capture.

| From | Connect to |
| --- | --- |
| Pi GPIO (GPIO17 in the snippet) | `1 kΩ` resistor |
| Other end of the `1 kΩ` | NPN **base** (MOSFET **gate**) |
| `10 kΩ` resistor | Base (or gate) to common `GND` |
| NPN **collector** (MOSFET **drain**) | Pin 12 `TRIG` |
| NPN **emitter** (MOSFET **source**) | Common `GND` |
| Pin 3 `GND` | Common `GND`, tied to Pi ground |
| Pin 2 `VCC` | Regulated 3.3 V. Leave this powered. |
| Pin 6 `USB_D-`, pin 7 `USB_D+` | USB cable to the Pi |

```
                    Pi GPIO17
                         |
                       1 kΩ
                         |
                         +---- 10 kΩ ---- common GND
                         |
                       |/
   pin 12 TRIG --------|  NPN
                       |\
                         |
                   NPN emitter
                         |
                    common GND
                         |
              +----------+----------+
              |                     |
         pin 3 GND              Pi GND
```

With a `2N7000`, the same drawing uses gate, drain, and source in place of base, collector, and emitter.

The lead order depends on the package. With the flat face toward you and the leads pointing down, a TO-92 `2N3904` is emitter, base, collector from left to right. A `2N2222` in a metal can is a different order. The datasheet for the part in your hand is the check before you solder. Prefer the NPN. A `2N7000` needs a gate voltage above its threshold, and that threshold can sit close to 3.3 V.

When the transistor is off, pin 12 has to sit high. Pulling it to `GND` is what starts a scan. If the aimer stays lit with the GPIO low, add a `10 kΩ` resistor from pin 12 to the 3.3 V rail.

Wire the GPIO to the transistor, and the transistor to pin 12. The `10 kΩ` pull-down is what keeps the scanner idle while the Pi boots and the GPIO is still an input.

## Program the engine

The kiosk reads USB keyboard (HID) mode, with an Enter suffix and no prefix. Defaults already match that: **USB keyboard** is printed page 22, and **Ending character is Enter** is printed page 39. Level trigger mode is the factory reading mode.

If the engine has been switched to another reading mode, put it back before relying on pin 12. Under **Use the setup code** (printed pages 6–7), scan **Startup settings (default)**, then **Level trigger mode (default)** on printed page 17, then **Exit Settings**. With the barcode setup-success beep left at its default, each accepted setting answers with a beep.

Leave induction trigger, continuous mode, and command mode unscanned. Command mode also refuses a later interface change until another reading mode is selected.

After a mode change, power-cycle the module, hold pin 12 low, and try one scan into a text editor before pointing it at the kiosk.

## Page-by-page control

Level trigger mode is single-shot. One low pulse yields at most one decode, or a timeout. Holding the pin low after a successful decode does not start a second read. The pin has to leave the low state and go low again.

That matches the kiosk pages:

- **Home, confirmation, and idle.** GPIO low. Pin 12 released. The engine does not scan a card or a book left in front of the window.
- **Book bag, card scan, and return.** GPIO high. Pin 12 held low. The engine reads one barcode.
- **Several books in one visit.** After each decode, drive the GPIO low, then high again, so pin 12 re-enters the low state. Repeat while the page still wants another book.
- **Timeout with no decode.** After the one-read timeout (3 s by default), the engine stops even though pin 12 is still low. Pulse the GPIO the same way to try again, or release pin 12 if the page has moved on.
- **Leaving the page, or the 30 s idle logout.** GPIO low. Capture stops at once. USB stays up, so the next page can arm pin 12 without waiting for the keyboard to reappear.

The running kiosk still accepts every USB HID scan that arrives. This circuit is the hardware path. A host program on the Pi has to drive the GPIO from the page that is on screen.

## Bench test

Power the engine from 3.3 V, plug USB into the Pi, and open a text editor. GPIO high should light the aimer. A barcode should type into the editor and end with Enter. GPIO low should put the aimer out. A barcode presented after that should type nothing.

`gpioset` from the `gpiod` package. On a Pi 5 the header chip is `gpiochip4`. On a Pi 4 it is `gpiochip0`.

```bash
# Enable capture: GPIO17 high, transistor on, pin 12 low
gpioset gpiochip4 17=1
# Disable capture
gpioset gpiochip4 17=0
```

The same pulse from Python (`python3-gpiozero`):

```python
from gpiozero import OutputDevice
from time import sleep

# active_high: GPIO high turns the NPN on and pulls TRIG low
trig = OutputDevice(17, active_high=True, initial_value=False)

trig.on()          # start one read
sleep(3)
trig.off()         # release TRIG
sleep(0.05)
trig.on()          # re-arm for the next book
```

At the end of a test, drive GPIO17 low, or stop the process so the `10 kΩ` pull-down turns the transistor off. Pin 12 then sits released and the engine stays idle.

## Troubleshooting

Work with the supply unplugged while you move wires. Then power pin 2 from 3.3 V, keep USB connected, and use the bench test above.

**Aimer never lights**

- Confirm pin 2 is on 3.3 V and pin 3 shares ground with the Pi. Power is in [E2100-FPC.md](E2100-FPC.md#power).
- Confirm the transistor pinout. Collector (or drain) goes to pin 12, emitter (or source) to `GND`, base (or gate) toward the GPIO through the `1 kΩ` resistor. A swapped collector and emitter never pulls pin 12 low.
- GPIO high should enable the scan. If you drove the GPIO low expecting a scan, the transistor is still off.
- Confirm the engine is in level trigger mode. Scan **Level trigger mode (default)** on printed page 17.
- A jumper from pin 12 to pin 3 is the cable-guide check. If that lights the aimer and the transistor circuit does not, the fault is in the transistor wiring.

**Aimer stays lit with GPIO low**

- The `10 kΩ` base pull-down may be missing, so a floating GPIO keeps the transistor partly on.
- Pin 12 may be floating high enough to look low. Add `10 kΩ` from pin 12 to 3.3 V.
- Continuous mode or induction trigger mode ignores the idle level of pin 12. Scan **Level trigger mode (default)**.

**First scan works, later scans on the same page do nothing**

- Level trigger mode stops after one decode. Pulse the GPIO low, then high, to re-arm pin 12.
- The one-read timeout may have expired. The default is 3 s. Pulse pin 12 the same way.

**Scan types into the editor only after a delay of a second or two**

- Pin 2 is being switched, or USB is being unplugged. Leave `VCC` and USB connected, and switch pin 12 only.

**No characters, aimer lights**

- The engine may be in TTL-UART or USB CDC mode. Keyboard mode is in [E2100-FPC.md](E2100-FPC.md#interface-mode).

## References

- [E2100 Barcode Reading Engine User Manual V1.1.1](E2100-USER-MANUAL-V1.1.1.pdf). Reading modes, printed pages 17–21 (file pages 30–34). One-read timeout, printed pages 19–20. Repeat code interval, printed pages 20–21. Setup mode is **Startup settings** / **Exit Settings** on printed page 7. USB keyboard is printed page 22. Enter suffix is printed page 39. Sleep mode is printed pages 15–16.
- [E2100-FPC.md](E2100-FPC.md). Cable, pinout, 3.3 V supply for pin 2, and the momentary-button use of pin 12.
- [E2100-BEEP-CIRCUIT.md](E2100-BEEP-CIRCUIT.md). Passive buzzer on pin 9 `BPR`.
- [E2100-ARDUSHOP-REFERENCE.md](E2100-ARDUSHOP-REFERENCE.md). Product pinout. Pin 12 is listed as the low-level scan input.
- [DESIGN.md](DESIGN.md). Kiosk hardware, and the USB keyboard path the scan page reads.
