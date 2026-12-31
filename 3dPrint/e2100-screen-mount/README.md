# Mini E2100 screen mount

A 3D printable mount that holds the Mini E2100 scan engine on top of the kiosk's Raspberry Pi Touch Display 2 (7"), with the screen in portrait.

![The mount from the front: the cradle sits at the front edge of the screen and the scanner window looks out through a frame that points down 60 degrees](e2100_mount_preview_front.png)

![The mount seen from the side: the flat top covers the whole top edge of the screen, the back plate hangs down behind it, and the cradle leans out over the front edge at 60 degrees](e2100_mount_preview_side.png)

![The mount from the back: the two screw holes sit near the ends of the back plate, and the scanner sits in the open back of the cradle with its ribbon coming off near the left end](e2100_mount_preview.png)

## Files

- [e2100_screen_mount.stl](e2100_screen_mount.stl): ready to print.
- [e2100_screen_mount.scad](e2100_screen_mount.scad): the OpenSCAD source. Every size is a variable at the top of the file.

## How it fits

- A 100 mm bar sits on the short top edge of the screen and covers it from the front of the glass to the back (15 mm). A back plate hangs down behind the screen and screws on with M2.5 screws from behind, through two holes 6 mm in from each end.
- The cradle sits at the front edge and points the scanner's window forward and down 60 degrees (`tilt`), toward a card or book held in front of the screen.
- The cradle is open at the back. Drop the scanner in from behind, **window first**, with the side that has the FPC connector facing you. It slides down onto a frame (two side lips, a 1 mm sill and a 1 mm top lip) and gravity holds it there. Two roof rails stop it lifting out through the top; the gap between them is narrower than the scanner.
- The FPC ribbon leaves through the open back, wherever the connector sits. On this module the connector is near the left end (as you face the screen), and nothing is in its way. Run the ribbon over the back of the bar and down behind the screen. See [E2100-FPC.md](../E2100-FPC.md) for the wiring.

Version history: v3 was open on top and its almost square pocket let the scanner sit window-up, aimed 45 degrees up. v4 loaded from the back and aimed 45 degrees down from behind the glass. v5 (this one) is 15 mm deep for the Touch Display 2, keeps the 100 mm width, puts the screw holes near the ends of the bar, and moves the cradle to the front edge at 60 degrees.

## Printing

Print the STL as it is laid out, flat on its back plate. It needs no supports. The only steep overhangs are the 2.5 mm roof rails and the 1.5 mm top edge of the window, which print as short bridges; the wedge under the cradle is kept to 45 degrees. PLA or PETG, 0.2 mm layers, 3 or more walls, 20% infill or more.

## Measure before printing

The screen depth comes from Raspberry Pi's listed outline for the Touch Display 2 (120 x 189.5 x 15 mm). Where the screws go is a guess, so check these with calipers and change the variables in the .scad file:

| Variable | Default | What to measure |
| --- | --- | --- |
| `mount_w` | 100 | Width of the bar along the top edge |
| `hole_from_side` | 6 | How far each screw point sits in from the end of the bar |
| `hole_from_top` | 5 | How far the screw points sit below the edge |
| `post_depth` | 15 | Front of the glass to the face the back plate screws to (the screen's depth if the points are flush with its back) |
| `screw_d` | 2.5 | Screw size (2.5 for M2.5, 3 for M3) |
| `tilt` | 60 | Degrees the scanner window points down |
| `sc_w`, `sc_d`, `sc_h` | 28.6, 13, 12.6 | Scanner width, depth and height (the listing gives 28.55 x 13 x 12.55 mm) |

Export a new STL from OpenSCAD with F6, then File > Export > STL.
