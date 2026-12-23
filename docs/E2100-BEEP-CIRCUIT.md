# Mini E2100 beep circuit

Pin 9 (`BPR`) on the Mini E2100's 12-pin, 0.5 mm FPC is the beep output. On the DIYLibrary kiosk the engine reads membership cards and book ISBNs. This page is how to turn that pin into a beep you can hear: what the signal is, two ways to drive a passive buzzer, and the setup barcodes that change the tone.

Seating the cable, the full pinout, and the 3.3 V power rule are in [E2100-FPC.md](E2100-FPC.md). ArduShop's examples that already include a passive buzzer module are in [E2100-ARDUSHOP-REFERENCE.md](E2100-ARDUSHOP-REFERENCE.md). The kiosk page also plays a short tone in the browser after a scan; that path is in the [design notes](DESIGN.md). The circuit here is the engine's own buzzer, and it sounds whether or not that page is open. Switching pin 12 so the Pi can enable and disable capture is in [E2100-TRIGGER-CIRCUIT.md](E2100-TRIGGER-CIRCUIT.md).

## Signal

These figures are from the [E2100 Barcode Reading Engine User Manual V1.1.1](E2100-USER-MANUAL-V1.1.1.pdf), **Sound settings**, printed pages 9–11. In this PDF file the catalog sits in front, so those printed pages are file pages 22–24.

Pin 9 (`BPR`) outputs a **3.3 V PWM tone**. For the length of a beep the pin switches at the tone frequency. The duty cycle of that switching is the volume.

- Default frequency is **2.7 kHz**. The frequency barcodes select **2.0 kHz**, **2.4 kHz**, or **2.7 kHz**. The manual says this setting is the frequency of the successful-decoding beep.
- Default volume is **High (35%)**. The same page offers a **20%** duty cycle (the barcode is labeled **Volume in (20)**, the medium step) and **Low volume (10%)**. The tip under those barcodes says the duty cycle can be set from 1 to 50. 35 is the default.
- The engine has a power-on beep, a decode-success beep, a setup-success beep, and a warning beep. The power-on beep and the decode-success beep are **enabled by default**.

Use a **passive** buzzer, and prefer one whose resonant frequency is 2.7 kHz so it matches the default tone. An active buzzer has its own oscillator inside the can. PWM into that oscillator sounds weak or garbled.

Pin 9 is a low-current 3.3 V logic output. A magnetic buzzer is a coil, and that coil draws more current than this pin should source. Drive the buzzer with a transistor. Both circuits below do that. Leave the pin open when no buzzer is fitted.

## Option 1: 3-pin passive buzzer module

This is the easy path. Nothing to solder. Use a passive buzzer breakout rated **3.3 V–5 V** that already has a transistor on the board. ArduShop's E2100 examples use this kind of module (`DIHMTD_Buzz-pasiv`).

| Module pin | Connect to |
| --- | --- |
| `SIG` or `I/O` | Pin 9 `BPR` |
| `GND` | Pin 3 `GND` |
| `VCC` | 3.3 V, or 5 V when the module's transistor accepts a 3.3 V logic level on `SIG` |

`VCC` on the module powers the buzzer. It is a separate rail from the engine. A 5 V feed on that pin can stay there. It must stay off the engine's pin 2. Power for the engine itself is in [E2100-FPC.md](E2100-FPC.md#power). Tie the module ground, the engine ground, and the ground of whichever rail feeds `VCC` together.

```
  Mini E2100 (12-pin FPC)              Passive buzzer module
  +-----------------------+            +-------------------+
  | pin 9  BPR            |----------->| SIG (or I/O)      |
  |                       |            |                   |
  | pin 3  GND            |-----+----->| GND               |
  |                       |     |      |                   |
  | pin 2  3.3V           |<-+  |  +-->| VCC (3.3V or 5V)  |
  +-----------------------+  |  |  |   +-------------------+
                             |  |  |
           engine 3.3V ------+  |  +--- 3.3V (or 5V buzzer rail)
                                |
           supply GND ----------+
```

## Option 2: discrete transistor driver

Use this when the part in your hand is a bare passive magnetic buzzer, with two wires and no driver on a board.

Parts:

- Passive magnetic buzzer, resonant at 2.7 kHz, rated 3.3 V or 5 V.
- NPN transistor: `2N3904`, `2N2222`, or `S8050`.
- `1 kΩ` resistor, in series with the base.
- `1N4148` or `1N4007` diode. The diode goes across the buzzer. A magnetic buzzer is a coil, and the coil produces a voltage spike when the transistor turns off. The diode clamps that spike.

Wiring:

- Pin 9 `BPR` to the `1 kΩ` resistor, and the other end of the resistor to the NPN **base**.
- NPN **emitter** to pin 3 `GND`.
- NPN **collector** to the buzzer `−` and to the diode **anode** (the end without the stripe).
- Buzzer `+` and the diode **cathode** (the striped end) to **3.3 V**. For more volume, use **5 V** on this node instead.

The NPN keeps a 5 V buzzer rail off the 3.3 V `BPR` pin, as long as the two grounds are the same net. That 5 V rail still stays off pin 2. See [Power](E2100-FPC.md#power).

```
                 3.3 V or 5 V
                       |
          +------------+------------+
          |                         |
     buzzer (+)              diode cathode
                               (striped end)
          |                         |
     buzzer (-)               diode anode
          |                         |
          +------------+------------+
                       |
                 NPN collector
                       |
                     |/
   pin 9 BPR --1 kΩ--|  NPN
                     |\
                       |
                 NPN emitter
                       |
                 pin 3 GND
```

The lead order depends on the package. With the flat face toward you and the leads pointing down, a TO-92 `2N3904` or `S8050` is emitter, base, collector from left to right. A `2N2222` in a metal can is a different order. The datasheet for the part in your hand is the check before you solder.

## Passive piezo disc

A bare passive piezo disc can take the place of the magnetic buzzer in the circuit above. Leave the flyback diode out. A piezo is a capacitor, and the diode is there for a coil. Solder a `1 kΩ`–`10 kΩ` resistor across the disc, from `+` to `−`, so the element discharges on each PWM cycle. The transistor, the base resistor, and the connections to pin 9 and pin 3 stay as drawn.

## Sound settings

The configuration barcodes are under **Sound settings**, printed pages 9–11 of the [user manual](E2100-USER-MANUAL-V1.1.1.pdf) (file pages 22–24).

The engine accepts those barcodes after setup mode is on. Under **Use the setup code** (printed pages 6–7), scan **Startup settings (default)**, then the option barcode, then **Exit Settings**. With the barcode setup-success beep left at its default, each accepted setting answers with a beep.

| Setting | Manual heading | Choices | Default |
| --- | --- | --- | --- |
| Power-on beep | Power-on tone setting (p. 10) | Enabled, Close | Enabled |
| Decode-success beep | Decoding success beep switch (p. 10; **Close** is at the top of p. 11) | Enabled, Close | Enabled |
| Decode-success frequency | Buzzer frequency setting (p. 10) | 2.0 kHz, 2.4 kHz, 2.7 kHz | 2.7 kHz. This is the decode-success beep |
| Decode-success volume | Decoding success beep volume (duty cycle) (p. 11) | Volume High (35), Volume in (20), Low volume (10). Custom range 1–50 | High, 35% duty cycle. Volume in (20) is the 20% medium step |
| Setup-success beep, from a setup barcode | Bar code setting success beep setting (p. 9) | Enabled, Close | Enabled |
| Setup-success beep, from a command | Command setting success beep setting (p. 9) | Open, Off | Off |
| Warning beep | Warning tone setting (p. 11) | Enabled, Close | Enabled. The manual cites upload and transcoding failures |

After a change, power-cycle the module and trigger one scan before judging the new tone. Interface mode, the Enter suffix, and the other setup barcodes are the same manual; the cable guide points at the USB and TTL-UART pages in [E2100-FPC.md](E2100-FPC.md#interface-mode).

## Troubleshooting

Work with the supply unplugged while you move wires, then power the engine from 3.3 V and pull pin 12 (`TRIG`) to pin 3 to force one decode. A Pi transistor driver for that pin is in [E2100-TRIGGER-CIRCUIT.md](E2100-TRIGGER-CIRCUIT.md).

**No sound**

- Confirm the part is a passive buzzer. An active buzzer on this PWM pin stays quiet or sounds garbled.
- Confirm the transistor pinout. Emitter goes to pin 3 `GND`, collector to the buzzer `−`, base toward pin 9 through the `1 kΩ` resistor. A swapped emitter and collector is faint or silent.
- Confirm pin 3, the buzzer-supply ground, and the module ground are one wire.
- Confirm the decode-success beep is still enabled. Scan **Enabled** under Decoding success beep switch (printed page 10). The **Close** barcode for that switch sits at the top of printed page 11, so it is easy to scan by accident.
- On a module, the input may be silk-screened `SIG` or `I/O`. That pin goes to pin 9.

**Faint sound**

- The duty cycle may be Volume in (20%) or Low volume (10%). Volume High (35%) is the louder labeled choice.
- Power the buzzer side from 5 V, through the NPN collector circuit above or through the module's `VCC` pin, with the grounds tied. Pin 9 stays the 3.3 V PWM signal. Leave the engine's pin 2 on 3.3 V. Raising pin 2 to 5 V to chase volume can destroy the engine; see [Power](E2100-FPC.md#power).
- A magnetic buzzer far from 2.7 kHz is quiet at the default tone. Scan the 2.0 kHz or 2.4 kHz barcode, or fit a 2.7 kHz part.
- The diode is across the buzzer, stripe toward the positive rail. A diode in series with the coil, or a reversed diode straight across it, shorts the beep.

## References

- [E2100 Barcode Reading Engine User Manual V1.1.1](E2100-USER-MANUAL-V1.1.1.pdf). Sound settings, printed pages 9–11 (file pages 22–24). Setup mode is **Startup settings** / **Exit Settings** on printed page 7.
- [E2100-FPC.md](E2100-FPC.md). Cable, pinout, and the 3.3 V supply for pin 2.
- [E2100-TRIGGER-CIRCUIT.md](E2100-TRIGGER-CIRCUIT.md). Raspberry Pi switching of pin 12 `TRIG`.
- [E2100-ARDUSHOP-REFERENCE.md](E2100-ARDUSHOP-REFERENCE.md). Product pinout, and the passive buzzer module (`DIHMTD_Buzz-pasiv`) wired to pin 9 in both connection examples.
- [DESIGN.md](DESIGN.md). Kiosk hardware, and the browser tone the scan page plays on its own.
