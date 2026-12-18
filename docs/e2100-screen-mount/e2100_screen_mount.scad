// E2100 scan engine mount for a 7" Raspberry Pi DSI touch screen  (v3, portrait)
// -----------------------------------------------------------------------------
// The screen stands in PORTRAIT, so the mount sits on the SHORT edge.
// A bar on that edge screws into the two threaded mounting points on the
// back of the screen at that end. A cradle on top holds the E2100 tilted
// DOWN 45 degrees (adjustable), window facing forward-down.
//
// The cradle is open on top: drop the scanner in from above. Two narrow
// side lips and a sill at the front stop it sliding out of the window side.
// The cable leaves through a slot in the back wall (open on top so the cable
// lays in), then goes over the back of the bar and down behind the screen.
//
// PRINTING: the exported STL lies on its back plate (the flat face that
// touches nothing goes on the bed). No supports needed; the steepest
// overhang is the tilt angle (45 degrees by default).
// PLA or PETG, 0.2 mm layers, 3+ walls, 20%+ infill.
// Screws go in from behind, through the back plate, into the threaded points.
//
// Axes (as designed, before the print rotation):
//   X = along the top (short) edge, centred; Y = depth (negative = toward you);
//   Z = up. The front of the glass is at y = 0, the top edge at z = 0.
//
// ALL NUMBERS MARKED (MEASURE) ARE ESTIMATES. Check them with calipers.

/* [Screen (portrait) and its mounting points] */
mount_w       = 100;   // (MEASURE) width of the screen's short edge; the bar is made this wide
hole_dx       = 80;    // (MEASURE) centre-to-centre spacing of the two threaded points on this edge
hole_from_top = 5;     // (MEASURE) how far those points' centres are below this edge
post_depth    = 7.0;   // (MEASURE) front of the glass to the face of the threaded points
                       //   (if the points are flush with the back, this is the screen thickness)
screw_d       = 2.5;   // (MEASURE) screw size: 2.5 for M2.5, 3 for M3
hole_clear    = 0.3;   // extra hole size so the screw passes freely
head_d        = 5.0;   // screw head diameter, for the optional recess
head_recess   = 0;     // depth of a recess for the screw heads on the back (0 = none)

/* [Bar] */
back_t   = 3.0;   // back plate thickness (screws pass through this)
back_h   = 12;    // back plate height, down from the top edge
bridge_t = 3.0;   // thickness of the bar that sits on the top edge
fit_gap  = 0.3;   // room between the bar and the back of the screen

/* [Optional front lip] */
front_lip = false; // true adds a lip over the front bezel (needs a little support when printing)
lip_h = 4.0;
lip_t = 2.0;

/* [Scanner: E2100] */
sc_w  = 28.6;  // (MEASURE) scanner width, side to side
sc_d  = 13.0;  // (MEASURE) scanner depth, window face to back (cable end)
sc_h  = 12.6;  // (MEASURE) scanner height
sc_clear = 0.3; // clearance on each side of the pocket
tilt  = 45;    // degrees the window points down (0 = straight ahead)
cradle_x = 0;  // cradle position along the bar (0 = centred)

/* [Cradle walls and front retainers] */
side_wall = 2.5; // left and right walls
wall      = 2.0; // back wall
floor_t   = 2.0; // floor under the scanner
win_lip_w = 2.0; // how far each side lip covers the scanner's front face
win_lip_d = 1.5; // thickness of the side lips
win_sill  = 1.0; // height of the sill along the bottom of the window (0 = none)

/* [Scanner cable] */
cable_w  = 10;   // (MEASURE) slot width for the cable (12-pin FPC is about 7 mm wide)
cable_x  = 0;    // slot position across the scanner (0 = centred)
cable_z0 = 1.0;  // slot starts this far above the pocket floor

$fn = 48;
eps = 0.01;

// ----- derived -----
back_y0 = post_depth + fit_gap;      // inner face of the back plate
back_y1 = back_y0 + back_t;          // outer face (goes on the print bed)
pw = sc_w + 2*sc_clear;
pd = sc_d + 2*sc_clear;
ph = sc_h + 2*sc_clear;
box_w = pw + 2*side_wall;            // cradle outer size, in its own tilted frame
box_d = win_lip_d + pd + wall;
box_h = floor_t + ph;                // walls as tall as the scanner; open on top
// place the tilted cradle so its back-bottom corner is flush with the back face
piv_y = back_y1 - box_d*cos(tilt);
piv_z = bridge_t;
bar_y0 = min(front_lip ? -lip_t : 0, piv_y);
hole_d = screw_d + hole_clear;

module tilted() { translate([cradle_x, piv_y, piv_z]) rotate([tilt, 0, 0]) children(); }

module bar() {
    translate([-mount_w/2, bar_y0, 0]) cube([mount_w, back_y1 - bar_y0, bridge_t]);
    difference() {
        translate([-mount_w/2, back_y0, -back_h]) cube([mount_w, back_t, back_h + eps]);
        for (s = [-1, 1]) {
            translate([s*hole_dx/2, back_y0 - 1, -hole_from_top])
                rotate([-90, 0, 0]) cylinder(d = hole_d, h = back_t + 2);
            if (head_recess > 0)
                translate([s*hole_dx/2, back_y1 - head_recess, -hole_from_top])
                    rotate([-90, 0, 0]) cylinder(d = head_d + 0.4, h = head_recess + 1);
        }
    }
    if (front_lip)
        translate([-mount_w/2, -lip_t, -lip_h]) cube([mount_w, lip_t, lip_h + eps]);
}

module cradle_solid() {
    // tilted box joined to the bar by a solid wedge underneath
    hull() {
        tilted() translate([-box_w/2, 0, 0]) cube([box_w, box_d, box_h]);
        translate([cradle_x - box_w/2, piv_y, piv_z - eps]) cube([box_w, back_y1 - piv_y, eps]);
    }
}

module cradle_cuts() {
    tilted() {
        // scanner pocket, open on top
        translate([-pw/2, win_lip_d, floor_t]) cube([pw, pd, ph + 20]);
        // window opening between the side lips, above the sill
        translate([-pw/2 + win_lip_w, -1, floor_t + win_sill])
            cube([pw - 2*win_lip_w, win_lip_d + 1 + eps, ph + 20]);
        // cable slot through the back wall, open on top
        translate([cable_x - cable_w/2, win_lip_d + pd - eps, floor_t + cable_z0])
            cube([cable_w, wall + 2, ph + 20]);
    }
}

module mount() {
    union() {
        bar();
        difference() { cradle_solid(); cradle_cuts(); }
    }
}

// Exported orientation: lying on the back plate, outer face on the bed.
print_orientation = true;
if (print_orientation)
    translate([0, 0, back_y1]) rotate([-90, 0, 0]) mount();
else
    mount();

// Preview helpers: set print_orientation = false and uncomment to see the screen and scanner
// %translate([-mount_w/2, 0, -165]) cube([mount_w, post_depth, 165]);
// %tilted() translate([-sc_w/2, win_lip_d + sc_clear, floor_t + sc_clear]) cube([sc_w, sc_d, sc_h]);
