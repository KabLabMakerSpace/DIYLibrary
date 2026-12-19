# Mini E2100 screen mount

A 3D printable mount that holds the Mini E2100 scan engine on top of the kiosk's 7" DSI touch screen, with the screen in portrait.

![The mount on the short top edge of the screen, seen from the back: the scanner sits in the open back of the cradle with its ribbon coming off near the left end, and the two screw holes are in the back plate](e2100_mount_preview.png)

![The mount from the front: the scanner window looks out through a frame that points down 45 degrees](e2100_mount_preview_front.png)

## Files

- [e2100_screen_mount.stl](e2100_screen_mount.stl): ready to print.
- [e2100_screen_mount.scad](e2100_screen_mount.scad): the OpenSCAD source. Every size is a variable at the top of the file.

## How it fits

- A 100 mm bar sits on the short top edge of the screen. It screws into the two threaded mounting points on the back of the screen at that end, with M2.5 x 6 mm screws from behind.
- The cradle on top points the scanner's window forward and down 45 degrees (`tilt`), toward a card or book held in front of the screen.
- The cradle is open at the back. Drop the scanner in from behind, **window first**, with the side that has the FPC connector facing you. It slides down onto a frame (two side lips, a 1 mm sill and a 1 mm top lip) and gravity holds it there. A roof covers the top, so the scanner can only sit with its window pointing down.
- The FPC ribbon leaves through the open back, wherever the connector sits. On this module the connector is near the left end (as you face the screen), and nothing is in its way. Run the ribbon over the back of the bar and down behind the screen. See [E2100-FPC.md](../E2100-FPC.md) for the wiring.

The earlier version (v3) was open on top with a cable slot in the centre of the back wall. Its pocket was almost square, so the scanner fitted window-up just as easily, which aimed it 45 degrees up.

## Printing

Print the STL as it is laid out, flat on its back plate. It needs no supports: the roof and the window frame overhang at 45 degrees. PLA or PETG, 0.2 mm layers, 3 or more walls, 20% infill or more.

## Measure before printing

The screen sizes come from a generic 7" 800x480 DSI panel, not this exact screen, so check them with calipers and change the variables in the .scad file:

| Variable | Default | What to measure |
| --- | --- | --- |
| `mount_w` | 100 | Width of the screen's short edge |
| `hole_dx` | 80 | Centre-to-centre spacing of the two threaded points on that edge |
| `hole_from_top` | 5 | How far those points sit below the edge |
| `post_depth` | 7 | Front of the glass to the face of the threaded points |
| `screw_d` | 2.5 | Screw size (2.5 for M2.5, 3 for M3) |
| `sc_w`, `sc_d`, `sc_h` | 28.6, 13, 12.6 | Scanner width, depth and height (the listing gives 28.55 x 13 x 12.55 mm) |

Export a new STL from OpenSCAD with F6, then File > Export > STL.
