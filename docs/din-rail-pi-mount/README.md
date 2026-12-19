# DIN rail mount for Raspberry Pi (perpendicular)

A fully 3D printable mount that snaps onto standard 35 mm (TS35) DIN rail and holds a Raspberry Pi at right angles to the rail. It is our own design in the style of the Sequent Microsystems "DIN rail kit, perpendicular", which uses bent steel plates and separate plastic clips. Here the clip and the plate are one printed part.

![The mount on a DIN rail with a Pi board standing out from the wall](preview_in_use.png)

![The part as it prints, flat on its back with the four standoffs up](preview_part.png)

![End view along the rail: the fixed hook on the right, the spring latch and its screwdriver slot on the left](preview_clip_profile.png)

## Files

- [din_rail_pi_mount.stl](din_rail_pi_mount.stl): for full-size boards with the 58 x 49 mm hole pattern (Pi 2, 3, 4, 5 and 3A+).
- [din_rail_pi_mount_zero.stl](din_rail_pi_mount_zero.stl): for the Pi Zero and Zero 2 W (58 x 23 mm holes).
- [din_rail_clip_test.stl](din_rail_clip_test.stl): just the clip, a small quick print to check the fit on your rail before printing the whole mount.
- [din_rail_pi_mount.scad](din_rail_pi_mount.scad): the OpenSCAD source. Every size is a variable at the top of the file.

## How it fits

- The board stands out from the rail, so several mounts sit side by side along the rail, like the Sequent kit.
- One edge of the clip is a fixed hook. The other edge is a latch on a flexible spring, with a sloped face that pushes the spring aside as you press the mount on.
- To fit it: hook the fixed side behind one edge of the rail, then press the latch side onto the rail until it clicks.
- To remove it: put a small flat screwdriver into the slot beside the latch, twist it to push the latch outward, and tilt the mount off the rail.
- The Pi sits on four 7 mm standoffs, which leaves room for pins under the board. The holes are symmetrical, so the Pi can face either way: ports up or down, GPIO header toward the rail or away from it.

## Hardware

The only hardware is four M2.5 screws, put in from the back of the plate, plus four M2.5 nuts when there is no HAT. The back has a 2 mm recess for each screw head.

- Pi on its own: four M2.5 x 12 mm screws and four M2.5 nuts on top of the Pi (the screw passes 3 mm of plate and 7 mm of standoff, less the 2 mm recess, then the 1.6 mm board and a 2 mm nut).
- Pi with a HAT: the screws go into the HAT's female standoffs instead of nuts (M2.5 x 14 mm, so about 4 mm of thread goes into the standoff).
- For a tall stack of HATs, a second mount can hold the top board. Print another one, turn it over so its standoffs face the stack, and screw it to the top HAT. Its latch is then on the other edge of the rail, which works the same.

## Printing

Print the STL as it is laid out, flat on the back of the plate. It needs no supports. The clip is one shape pulled straight up from the bed, so the latch spring bends along the layers, not across them.

- Material: PETG is the suggested choice, because the latch has to flex. PLA works but is more likely to crack after many snaps.
- 0.2 mm layers, 3 or more walls, 20% infill or more.

## Measure before printing

The sizes are standard ones, not measured from a real rail or from the Sequent kit (its page gives no sizes). Print `din_rail_clip_test.stl` first and check that it snaps on and holds. If it doesn't, change the variables in the .scad file:

| Variable | Default | What it does |
| --- | --- | --- |
| `rail_w` | 35 | Rail width |
| `rail_h` | 7.5 | Rail depth from the wall (use 15 for deep TS35 rail) |
| `rail_t` | 1.0 | Thickness of the rail's edges |
| `fit` | 0.25 | Play between clip and rail. Raise it if the clip is too tight, lower it if it rattles |
| `lip_reach` | 1.6 | How far the hook and latch reach behind the rail's edges |
| `beam_t` | 1.8 | Latch spring thickness. Thinner is easier to snap on but weaker |
| `beam_root` | 24 | Length of the latch spring. Longer is softer |
| `standoff_h` | 7 | Gap between the plate and the Pi |
| `board` | "full" | "full" for 58 x 49 mm holes, "zero" for a Pi Zero |

Set `part = "clip_test"` to make the test clip, and `show_context = true` to see a ghost rail and board around the part. Export a new STL from OpenSCAD with F6, then File > Export > STL.
