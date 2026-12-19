// Fully printable DIN rail mount for a Raspberry Pi, board perpendicular to the rail  (v1)
// ----------------------------------------------------------------------------------------
// One printed part: a snap-on clip for standard 35 mm TS35 DIN rail, with a plate
// that holds a Raspberry Pi at right angles to the rail, like the Sequent
// Microsystems "DIN rail kit, perpendicular". The board stands out from the
// rail, so several Pis (or a Pi with HATs) stack side by side along the rail.
//
// The clip has a fixed hook on one side and a flexible latch on the other.
// Hook the fixed side behind one edge of the rail, then press the latch side
// onto the rail until it clicks. To take it off, put a small flat screwdriver
// into the slot beside the latch and twist it, then tilt the mount off.
//
// The Pi screws onto four standoffs with M2.5 screws from the back of the plate
// and M2.5 nuts on top (the only hardware: M2.5 x 12 mm). With a HAT on the Pi,
// the screws go into the HAT's standoffs instead of nuts (M2.5 x 14 mm).
//
// PRINTING: print the STL as exported, flat on the back of the plate. No
// supports. The whole clip is one profile pulled straight up, so the latch
// bends inside the layers, not across them. PETG is the suggested material
// for the latch's flex; PLA works but is more likely to crack after many uses.
// 0.2 mm layers, 3+ walls, 20%+ infill.
//
// Axes (as printed):
//   x = across the rail (the rail's 35 mm width), centred on the rail
//   y = out from the wall: the back of the rail is at y = 0
//   z = along the rail, and up off the print bed
//
// ALL NUMBERS MARKED (MEASURE) ARE STANDARD SIZES, NOT MEASURED. Check them.

/* [What to render] */
part = "mount";        // "mount" = the full part; "clip_test" = just the clip, for a quick fit test
show_context = false;  // true draws a ghost rail and Pi board around the part (for pictures only)

/* [DIN rail (TS35)] */
rail_w = 35.0;   // (MEASURE) rail width
rail_h = 7.5;    // (MEASURE) rail depth, wall to front face (7.5 or 15 for TS35)
rail_t = 1.0;    // (MEASURE) thickness of the rail's flanges
fit    = 0.25;   // play between the clip and the rail on each face

/* [Clip] */
clip_w     = 10;   // clip width along the rail
foot_t     = 4;    // thickness of the foot that sits on the rail's face
hook_wall  = 2.5;  // thickness of the fixed hook's wall
lip_reach  = 1.6;  // how far each lip reaches behind a flange
lip_t      = 1.8;  // lip thickness (wall to flange direction)
beam_t     = 1.8;  // latch spring thickness: thicker = stiffer, more likely to crack
beam_w     = 6;    // latch spring width along the rail (keep it below the Pi's underside)
beam_root  = 24;   // where the latch spring joins the plate (y); higher = longer, softer spring
pry_gap    = 3.0;  // screwdriver slot beside the latch
flex_gap   = 3.0;  // room for the latch to bend outward

/* [Raspberry Pi] */
board = "full";  // "full" = Pi 2, 3, 4, 5, 3A+ (58 x 49 holes); "zero" = Pi Zero, Zero 2 W (58 x 23)
hole_dx    = 58;   // (MEASURE) hole spacing along the board's long edge
hole_dy_full = 49; // (MEASURE) hole spacing across a full-size board
hole_dy_zero = 23; // (MEASURE) hole spacing across a Pi Zero
hole_in    = 3.5;  // (MEASURE) hole centre to the board's long edge
board_gap  = 2.25; // from the top of the foot to the Pi's near edge

/* [Plate and standoffs] */
plate_t    = 3;    // plate thickness
plate_pad  = 4;    // plate margin beyond the holes along the rail direction
standoff_h = 7;    // standoff height above the plate (room for pins under the Pi)
standoff_d = 6;    // standoff outside diameter
screw_d    = 2.5;  // M2.5
hole_clear = 0.3;  // extra so the screw passes freely
head_d     = 5.2;  // screw head recess diameter on the back of the plate (0 = none)
head_h     = 2.0;  // recess depth
window     = true; // cut a window in the middle of the plate (airflow, less plastic)

$fn = 48;
eps = 0.01;

// ---------- derived sizes ----------
hole_dy = board == "zero" ? hole_dy_zero : hole_dy_full;
board_w = hole_dy + 2*hole_in;              // 56 for a full board, 30 for a Zero
fw      = rail_w/2;                         // half the rail width
foot_y0 = rail_h + fit;                     // foot rests here
foot_y1 = foot_y0 + foot_t;
lip_y1  = rail_h - rail_t - fit;            // top face of each lip (bears on the flange)
lip_y0  = lip_y1 - lip_t;
in_x    = fw + fit;                         // inside faces of the hook and the latch
hook_x1 = in_x + hook_wall;
beam_x0 = -in_x - beam_t;                   // outside face of the latch spring
rel_x0  = beam_x0 - flex_gap;               // relief cut around the spring
rel_x1  = -in_x + pry_gap;
board_y0 = foot_y1 + board_gap;             // Pi's near edge
hole_y  = [board_y0 + hole_in, board_y0 + hole_in + hole_dy];
hole_x  = [-hole_dx/2, hole_dx/2];
plate_x = hole_dx/2 + plate_pad;
plate_y1 = board_y0 + board_w;
hole_d  = screw_d + hole_clear;

assert(beam_w <= plate_t + standoff_h - 3, "beam_w would touch the underside of the Pi");
assert(rel_x0 > -hole_dx/2 + standoff_d/2, "latch relief cuts into a standoff");

// ---------- 2D profile of the clip, x across the rail, y out from the wall ----------
module foot_2d()  { translate([rel_x1 - 1, foot_y0]) square([hook_x1 - rel_x1 + 1, foot_t]); }
module hook_2d() {
    translate([in_x, lip_y0]) square([hook_wall, foot_y1 - lip_y0]);
    // lip behind the flange, with a small chamfer on its tip to help it rock in
    polygon([[in_x + eps, lip_y0], [in_x - lip_reach + 0.5, lip_y0], [in_x - lip_reach, lip_y0 + 0.5],
             [in_x - lip_reach, lip_y1], [in_x + eps, lip_y1]]);
}
module beam_2d()  { translate([beam_x0, lip_y0]) square([beam_t, beam_root - lip_y0 + 1]); }
module latch_lip_2d() {
    // flat top bears on the flange; the sloped bottom meets the rail's edge and
    // pushes the spring outward as the mount is pressed on
    polygon([[-in_x - eps, lip_y0], [-in_x + lip_reach, lip_y1 - 0.35],
             [-in_x + lip_reach, lip_y1], [-in_x - eps, lip_y1]]);
}
module relief_2d() { translate([rel_x0, -1]) square([rel_x1 - rel_x0, beam_root + 1]); }

// ---------- 3D parts (z = along the rail, up off the bed) ----------
module plate() {
    y_from = foot_y1 - eps;
    y_to   = part == "clip_test" ? beam_root + 4 : plate_y1;
    x_half = part == "clip_test" ? hook_x1 : plate_x;
    translate([-x_half, y_from, 0]) cube([2*x_half, y_to - y_from, plate_t]);
}
module gusset() {
    // 45-degree wedge from the wide clip down to the thin plate (prints without support)
    rise = clip_w - plate_t;
    translate([rel_x1 - 1, 0, 0]) rotate([90, 0, 90])
        linear_extrude(hook_x1 - rel_x1 + 1)
            polygon([[foot_y1 - eps, 0], [foot_y1 + rise, 0], [foot_y1 + rise, plate_t], [foot_y1 - eps, clip_w]]);
}
module standoffs() {
    for (x = hole_x, y = hole_y) translate([x, y, 0]) cylinder(d = standoff_d, h = plate_t + standoff_h);
}
module holes() {
    for (x = hole_x, y = hole_y) translate([x, y, 0]) {
        translate([0, 0, -1]) cylinder(d = hole_d, h = plate_t + standoff_h + 2);
        if (head_d > 0) translate([0, 0, -1]) cylinder(d = head_d, h = head_h + 1);
    }
}
module window_cut() {
    wy0 = max(beam_root + 5, hole_y[0] + 5);
    wy1 = hole_y[1] - 5;
    wx  = hole_dx/2 - standoff_d/2 - 2.5;
    r   = 3;
    if (window && wy1 - wy0 > 2*r + 1)
        translate([0, 0, -1]) linear_extrude(plate_t + 2)
            offset(r) offset(-r) translate([-wx, wy0]) square([2*wx, wy1 - wy0]);
}

module mount() {
    union() {
        difference() {
            union() {
                linear_extrude(clip_w) { foot_2d(); hook_2d(); }
                gusset();
                plate();
                if (part != "clip_test") standoffs();
            }
            translate([0, 0, -1]) linear_extrude(clip_w + 2) relief_2d();
            if (part != "clip_test") { holes(); window_cut(); }
        }
        linear_extrude(beam_w) { beam_2d(); latch_lip_2d(); }
        // solid block where the spring meets the plate, so it bends along its length, not at the root
        translate([rel_x0, beam_root, 0]) cube([rel_x1 - rel_x0 + 2, 4, beam_w]);
    }
}

// ---------- ghost rail and Pi, for pictures ----------
module context() {
    // TS35 rail section, running along z
    color("silver", 0.6) translate([0, 0, -40]) linear_extrude(clip_w + 80) {
        translate([-fw + 4, 0]) square([2*fw - 8, rail_t]);                 // back of the hat
        for (s = [-1, 1]) translate([s > 0 ? fw - 4 - rail_t : -fw + 4, 0]) square([rail_t, rail_h]);
        for (s = [-1, 1]) translate([s > 0 ? fw - 4 : -fw, rail_h - rail_t]) square([4, rail_t]);
    }
    // the Pi board, its holes over the standoffs, ports end toward +x
    color("green", 0.5) translate([-hole_dx/2 - hole_in, board_y0, plate_t + standoff_h])
        if (part != "clip_test") cube([board == "zero" ? 65 : 85, board_w, 1.6]);
}

mount();
if (show_context) %context();  // % = preview only, never in the STL
