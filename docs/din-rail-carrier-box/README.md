# DIN rail carrier box

A 3D printable box that clips onto a standard 35 mm (TS35) DIN rail. It stands tall on the rail. Carriers are flat shelves that slide in from the open front on grooves in the two side walls, one above the other, and each carrier holds one module on its top face. There are carriers for the LM2596 power regulator and for the 3-pin passive buzzer module (see [E2100-BEEP-CIRCUIT.md](../E2100-BEEP-CIRCUIT.md)), plus a blank one.

![The box standing tall on a DIN rail, with the buzzer carrier and the LM2596 carrier stacked one above the other and pulled part way out of the open front](preview_assembly.png)

![Side view: the clip hooks over the top edge of the rail, the spring latch holds the bottom edge, and the shelves stack from the bottom of the box to the top](preview_side.png)

![The LM2596 carrier with its two screw standoffs and the finger hole and label on its tab](preview_carrier_lm2596.png)

![The buzzer carrier: the board slides in between the two rails from the open end and stops on the bar at the other end](preview_carrier_buzzer.png)

## Files

| File | What it is | Print it |
| --- | --- | --- |
| [din_rail_box.stl](din_rail_box.stl) | The box, 26 mm inside width (33 mm outside) along the rail and 75 mm tall, 7 shelf positions | On its back, open front up |
| [din_rail_clip.stl](din_rail_clip.stl) | The DIN rail clip | On its side, as exported |
| [carrier_lm2596.stl](carrier_lm2596.stl) | Carrier for the LM2596 buck regulator | Flat, standoffs up |
| [carrier_buzzer.stl](carrier_buzzer.stl) | Carrier for the passive buzzer module | Flat, rails up |
| [carrier_blank.stl](carrier_blank.stl) | Plain carrier to drill or glue onto | Flat |
| [din_rail_carrier_box.scad](din_rail_carrier_box.scad) | The OpenSCAD source. Every size is a variable at the top | |

None of the parts need supports. PETG is the better choice for the clip, because its latch is a spring. PLA is fine for the rest. 0.2 mm layers, 3 or more walls, 20% infill or more.

## How it goes together

1. Screw the clip to the back of the box with two **M3 x 12** screws from inside the box. The holes in the clip are pilot holes, so the screws cut their own thread. The latch side of the clip goes down.
2. Hook the top of the clip over the top edge of the rail, then press the bottom onto the rail until the latch clicks. To take it off, put a small flat screwdriver into the slot beside the latch from the side of the clip, lever the latch down and tilt the box off.
3. Fit each module to its carrier:
   - **LM2596**: two M3 screws (6 mm) through the board's corner holes into the standoffs.
   - **Buzzer**: slide the board in between the two rails from the open end until it stops on the bar at the other end. It rides over a small ramp at the open end, and in the box its own weight keeps it behind that ramp. Put the header end at the open end.
4. Slide a carrier onto any pair of grooves from the front, module on top, and push until it touches the back. It lifts over a small bump in each groove near the front and drops into place. To take it out, lift the tab a little and pull.

The shelf positions are 10 mm apart. A carrier with its module needs two of them (its own and an empty one above it), so the box takes up to three of these carriers. The top position can only take a blank carrier. Wires come out of the open front between the carriers. Vent slots in the side walls and in the top and bottom let the regulator's heat rise out.

The box is 26 mm wide inside, between the side walls, so a carrier can hold a board up to about 25 mm across. That covers most small Arduino and Raspberry Pi breakout modules. The outside of the box is 33 mm along the rail. The carriers use the same groove clearances as before, so they still slide into the box. The finger hole and label sit side by side on the narrower tab.

The box stands 87 mm out from the wall, and the carrier tabs add 10 mm.

Version history: v1 (PR 31) was wide along the rail, with the carriers standing upright side by side. v2 (PR 32) turns the box 90 degrees on the clip so it stands tall and the carriers stack as shelves. v3 (this one) narrows the inside width to 26 mm, turns the LM2596 so its 21 mm side is across the carrier, and deepens the box so that board still fits.

## Measure before printing

The repo doesn't give sizes for these modules, so the carrier sizes come from common listings. Check them with calipers and change the values in the .scad file:

| Variable | Default | What to measure |
| --- | --- | --- |
| LM2596 entry in `modules` | 43 x 21 mm, holes at [6.5, 2.5] and [36.5, 18.5] | Board depth (front to back) and width, and where its two holes sit from the board's back right corner. The board is turned so its 21 mm side is across the carrier. The hole positions are a guess (30 x 16 mm apart, at opposite corners) |
| buzzer entry in `modules` | 15 x 19 mm, 10 mm tall | Board width (the edges that go into the rails) and length, and the height of the buzzer can |
| `pcb_t` | 1.6 | Board thickness, for the buzzer rails |
| `rail_h` | 7.5 | Depth of your rail (7.5 or 15 mm) |
| `board_pilot` | 2.5 | Pilot hole in the standoffs (2.5 for M3 screws, 2.2 for M2.5) |

To add another module, add a line to `modules` with its board size, its height and either its hole positions (`"holes"`) or `"rails"` if it has no holes. Then set `part = "carrier_print"` and `module_name` to its name, press F6 and export the STL. The console prints how many shelf positions each module takes.

Before printing the whole set, print the clip on its own and try it on the rail. If the latch is too stiff or too loose, change `beam_t` (thickness of the spring) or `fit`.
