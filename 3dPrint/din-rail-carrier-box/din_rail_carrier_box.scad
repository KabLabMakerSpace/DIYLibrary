// DIN rail carrier box  (v2, standing vertical)
// -----------------------------------------------------------------------------
// A small box that clips onto a standard 35 mm (TS35) DIN rail. It stands tall
// on the rail: carriers are flat shelves that slide in from the open front on
// grooves in the two side walls, one above the other. Each carrier holds one
// module on its top face: the LM2596 power regulator, the 3-pin passive buzzer
// module, or anything else you add to the module table.
//
// v2: the box is turned 90 degrees on the clip, so it is tall and narrow along
// the rail and the carriers stack vertically instead of standing side by side.
// The catches were reworked so gravity holds the carriers and the buzzer board.
// v1 (PR 31) had the box wide along the rail with upright cards.
//
// Printed parts:
//   box      - prints on its back, open front up, no supports.
//   clip     - the DIN rail clip. Screws to the back of the box with two
//              M3 x 12 screws from inside. Prints on its side, no supports.
//   carrier  - one per module (set `module_name`). Prints flat, no supports.
//
// The grooves are `pitch` apart. A carrier sits in one pair of grooves with
// its module on top. A module taller than one pitch leaves the groove pair(s)
// above it empty; `slots_needed()` works out how many.
//
// Each groove has a small bump on its floor near the front. Push a carrier in
// until it touches the back: it rides over the bumps and drops so the bumps sit
// in the notches in its side edges. Lift the front tab a little and pull to
// take it out.
//
// Clip: hook the fixed side (top) over the top edge of the rail, then press
// the bottom onto the rail until the spring latch clicks. To take it off, put
// a small flat screwdriver into the slot beside the latch from the side of the
// clip and lever the latch down, then tilt the box off.
//
// Axes (assembly): X = along the rail (centred), Y = out from the wall
// (the wall is at y = 0), Z = up (the rail's centre line is at z = 0).
// The box is modelled as a "cage" first and then turned onto the clip:
// cage x = the stacking direction (becomes Z, up), cage z = across the
// carriers (becomes -X), cage y = Y.
//
// NUMBERS MARKED (MEASURE) ARE GUESSES OR STANDARD SIZES. Check them with
// calipers before printing.

/* [What to render] */
part        = "assembly";   // "assembly", "box", "box_print", "clip", "carrier", "carrier_print"
module_name = "lm2596";     // which carrier: "lm2596", "buzzer", "blank"
show_rail   = true;         // ghost DIN rail in the assembly (picture only)
pull_out    = 0;            // assembly: how far the carriers are pulled out (picture only)

/* [Box] */
n_slots  = 7;     // number of groove pairs (odd keeps the clip screws between them)
pitch    = 10;    // spacing of the groove pairs, bottom to top
inner_h  = 26;    // inside width between the side walls (across a carrier)
inner_d  = 58;    // inside depth, back wall to open front
wall_s   = 2.5;   // top and bottom walls
wall_tb  = 3.5;   // side walls (the grooves are cut into these)
back_t   = 3;     // back wall
card_t   = 2;     // carrier thickness
card_play = 0.25; // play above and below a carrier in its groove
g_side   = 2.0;   // groove depth into each side wall
side_play = 0.4;  // play between a carrier's edge and the bottom of each groove
bump_h   = 0.6;   // catch bump height on each groove floor
bump_from_front = 5; // catch bump position, measured in from the open front
vent_w   = 3;     // vent slots
screw_d  = 3.4;   // clearance for the M3 screws that hold the clip

/* [DIN rail clip (TS35)] */
rail_w = 35.0;   // (MEASURE) rail width
rail_h = 7.5;    // (MEASURE) rail depth, wall to front face (7.5 or 15 for TS35)
rail_t = 1.0;    // (MEASURE) thickness of the rail's flanges
fit    = 0.25;   // play between the clip and the rail on each face
clip_w     = 20;   // clip width along the rail
clip_depth = 26;   // wall to the back of the box (room for the spring)
hook_wall  = 2.5;  // thickness of the fixed hook's wall
lip_reach  = 1.6;  // how far each lip reaches behind a flange
lip_t      = 1.8;  // lip thickness
beam_t     = 1.6;  // spring thickness: thicker = stiffer, more likely to crack
beam_w     = 8;    // spring width along the rail
pry_gap    = 3.0;  // screwdriver slot beside the latch
flex_gap   = 3.0;  // room for the latch to bend outward
pilot_d    = 2.6;  // pilot hole for M3 screws threading into the clip
pilot_depth = 11;  // how deep those holes go
clip_screw_x = [-5, 5]; // screw heights on the box (the clip's own x), between shelves

/* [Carriers] */
tab_len  = 10;    // how far a carrier sticks out of the front, to grip it
finger_d = 7;     // finger hole in the tab
label_size = 1.8; // engraved label on the tab
label_depth = 0.6;
standoff_d = 6;   // screw standoffs for boards with mounting holes
standoff_h = 4;
board_pilot = 2.5;// pilot for M3 self-tapping screws into the standoffs (2.2 for M2.5)
rail_raise = 3;   // boards held by edge rails sit this far off the card (solder joints)
pcb_t      = 1.6; // (MEASURE) circuit board thickness
catch_h    = 0.3; // small ramp at the open end of the buzzer rails
module_gap = 0.5; // minimum air between a module and the carrier above

// Module table. One entry per module:
// [name, label, board width (front to back on the carrier), board length
//  (across the carrier, left to right), height above the board incl. parts,
//  mount type, holes]
// Mount types: "holes" = screw standoffs at `holes` ([front-back, across] from
// the board's back-right corner), "rails" = the board slides into two grooved
// rails from the left and stops on a bar, "none" = plain card.
modules = [
  // LM2596 buck module: 43 x 21 x 13 mm, two M3 holes at opposite corners.
  // Turned so the 21 mm side is across the carrier and the 43 mm side is front to back.
  // (MEASURE) hole positions are a guess (30 x 16 mm apart).
  ["lm2596", "LM2596", 43, 21, 11.4, "holes", [[6.5, 2.5], [36.5, 18.5]]],
  // 3-pin passive buzzer module (KY-006 style): about 19 x 15 mm, no holes.
  // (MEASURE) board size and the height of the buzzer can.
  ["buzzer", "BUZZER", 15, 19, 10, "rails", []],
  ["blank",  "",        0,  0,  0, "none", []],
];

$fn = 48;
eps = 0.01;

// ---------- derived sizes (cage frame) ----------
inner_w = n_slots * pitch;        // inside height of the box (stacking direction)
outer_w = inner_w + 2*wall_s;
outer_h = inner_h + 2*wall_tb;
y_back  = clip_depth;             // back face of the box
y_in    = y_back + back_t;        // inside face of the back wall
y_front = y_in + inner_d;         // open front
z_in0   = -inner_h/2;             // inside of one side wall
z_in1   =  inner_h/2;             // inside of the other side wall
g_w     = card_t + 2*card_play + bump_h;  // groove height: room to lift over the bump
card_d  = inner_d;                // carrier depth inside the box
card_h  = inner_h + 2*(g_side - side_play);   // carrier width across
slot_x  = [for (i = [0 : n_slots - 1]) -inner_w/2 + pitch*(i + 0.5)];  // groove centres
vent_x  = [for (k = [1 : n_slots - 1]) -inner_w/2 + pitch*k];
vent_z  = [-8, 0, 8];             // vents in the top and bottom walls

function mod(name) = modules[search([name], modules)[0]];
function mount_height(m) =
    m[5] == "holes" ? standoff_h + pcb_t + m[4] :
    m[5] == "rails" ? rail_raise + pcb_t + m[4] : 0;
// groove pairs a carrier with this module takes up (its own plus the empty ones above)
function slots_needed(m) = max(1, ceil((card_t + mount_height(m) + module_gap) / pitch));

echo(str("Box outside: ", outer_h, " wide along the rail x ", outer_w, " high x ", y_front,
         " deep from the wall (+", tab_len, " mm carrier tabs)"));
for (m = modules) if (m[0] != "blank")
    echo(str(m[0], ": ", mount_height(m), " mm tall on its carrier, takes ", slots_needed(m), " groove pair(s)"));

assert(n_slots % 2 == 1, "use an odd n_slots so the clip screws sit between shelves");
assert(card_h > 0);

// cage frame -> assembly: cage x (stacking) becomes Z (up), cage z becomes -X
module cage_to_assembly() { rotate([0, -90, 0]) children(); }

// ---------- DIN rail clip, 2D profile: x across the rail, y out from the wall ----------
fw      = rail_w/2;
foot_y0 = rail_h + fit;
lip_y1  = rail_h - rail_t - fit;
lip_y0  = lip_y1 - lip_t;
in_x    = fw + fit;
hook_x1 = in_x + hook_wall;
beam_x0 = -in_x - beam_t;
rel_x0  = beam_x0 - flex_gap;
rel_x1  = -in_x + pry_gap;
beam_root = clip_depth - 4;

module clip_body_2d() {
    // solid block from the rail face back to the box, minus the latch relief
    difference() {
        translate([rel_x0, foot_y0]) square([hook_x1 - rel_x0, clip_depth - foot_y0]);
        translate([rel_x0 - 1, -1]) square([rel_x1 - rel_x0 + 1, beam_root + 1]);
    }
}
module hook_2d() {
    translate([in_x, lip_y0]) square([hook_wall, foot_y0 - lip_y0 + eps]);
    polygon([[in_x + eps, lip_y0], [in_x - lip_reach + 0.5, lip_y0], [in_x - lip_reach, lip_y0 + 0.5],
             [in_x - lip_reach, lip_y1], [in_x + eps, lip_y1]]);
}
module beam_2d()  { translate([beam_x0, lip_y0]) square([beam_t, beam_root - lip_y0 + 1]); }
module latch_lip_2d() {
    // flat top bears on the flange; the slope meets the rail edge and pushes the spring out
    polygon([[-in_x - eps, lip_y0], [-in_x + lip_reach, lip_y1 - 0.35],
             [-in_x + lip_reach, lip_y1], [-in_x - eps, lip_y1]]);
}

// screw positions in the clip's own (x, z); z = pitch/2 either side of centre
function clip_screws() = [[clip_screw_x[0], clip_w/2 + pitch/2], [clip_screw_x[1], clip_w/2 - pitch/2]];

// The clip in its print orientation: z = along the rail, up off the bed.
module clip() {
    difference() {
        union() {
            linear_extrude(clip_w) { clip_body_2d(); hook_2d(); }
            translate([0, 0, (clip_w - beam_w)/2]) linear_extrude(beam_w) { beam_2d(); latch_lip_2d(); }
        }
        for (s = clip_screws()) translate([s[0], clip_depth + eps, s[1]])
            rotate([90, 0, 0]) cylinder(d = pilot_d, h = pilot_depth);
    }
}

// clip coordinates -> assembly: X = -(z - clip_w/2), Y = y, Z = x
module clip_to_assembly() {
    multmatrix([[0, 0, -1, clip_w/2], [0, 1, 0, 0], [1, 0, 0, 0], [0, 0, 0, 1]]) children();
}

// ---------- box (built in the cage frame) ----------
module groove_cut(x, top) {
    z0 = top ? z_in1 - eps : z_in0 - g_side;
    h  = g_side + eps;
    x0 = x - g_w/2;
    translate([x0, y_in - eps, z0]) cube([g_w, inner_d + 1, h]);
    // flared mouth at the front so a carrier finds its grooves
    hull() {
        translate([x0, y_front - 3, z0]) cube([g_w, eps, h]);
        translate([x0 - 0.8, y_front, z0]) cube([g_w + 1.6, 1, h]);
    }
}
module bump(x, top) {
    // catch ramp on the floor of a groove (its lower face, cage -x)
    yc = y_front - bump_from_front;
    x0 = x - g_w/2;
    z0 = top ? z_in1 - eps : z_in0 - g_side - eps;
    translate([0, 0, z0]) linear_extrude(g_side + 2*eps)
        polygon([[x0 - eps, yc - 2], [x0 - eps, yc + 2], [x0 + bump_h, yc + 0.6], [x0 + bump_h, yc - 0.6]]);
}
module box_body() {
    difference() {
        translate([-outer_w/2, y_back, -outer_h/2]) cube([outer_w, back_t + inner_d, outer_h]);
        // inside
        translate([-inner_w/2, y_in, z_in0]) cube([inner_w, inner_d + 1, inner_h]);
        for (x = slot_x) { groove_cut(x, false); groove_cut(x, true); }
        // vents in the side walls between grooves
        for (x = vent_x) translate([x - vent_w/2, y_in + 4, -outer_h/2 - 1]) cube([vent_w, inner_d - 8, outer_h + 2]);
        // vents in the top and bottom walls, so warm air can rise through
        for (z = vent_z) translate([-outer_w/2 - 1, y_in + 4, z - vent_w/2]) cube([outer_w + 2, inner_d - 8, vent_w]);
    }
    for (x = slot_x) { bump(x, false); bump(x, true); }
}
// the box in the assembly frame, with the holes for the clip screws
module box() {
    difference() {
        cage_to_assembly() box_body();
        clip_to_assembly() for (s = clip_screws())
            translate([s[0], clip_depth - 1, s[1]]) rotate([-90, 0, 0]) cylinder(d = screw_d, h = back_t + 2);
    }
}

// ---------- carrier ----------
// Carrier coordinates: x = thickness (module on the +x face, which is the top
// in the box), y = from the card's back edge toward the front, z = across.
card_z_in0 = g_side - side_play;    // where the box's inside wall comes on the card
board_yc   = card_d/2;              // module centred on the part inside the box
board_zc   = card_z_in0 + inner_h/2;

module card_2d() {
    r = 3;
    notch_y = card_d - bump_from_front;
    notch_d = g_side - side_play + 0.5;  // a little deeper than the part in the groove
    difference() {
        union() {
            square([card_d, card_h]);
            // front tab, inside the box opening's width
            translate([card_d - r, card_z_in0 + 2]) offset(r) offset(-r)
                square([tab_len + r, inner_h - 4]);
        }
        // notches in both side edges for the catch bumps
        for (z = [-eps, card_h - notch_d]) translate([notch_y - 2.5, z]) square([5, notch_d + eps]);
        // finger hole, toward the right of the narrower tab so the label still fits
        translate([card_d + tab_len/2 - 0.5, card_z_in0 + inner_h - 4 - finger_d/2 - 1.5]) circle(d = finger_d);
    }
}

module standoffs(m) {
    for (h = m[6]) translate([card_t - eps, board_yc - m[2]/2 + h[0], board_zc - m[3]/2 + h[1]])
        rotate([0, 90, 0]) cylinder(d = standoff_d, h = standoff_h + eps);
}
module standoff_holes(m) {
    for (h = m[6]) translate([-1, board_yc - m[2]/2 + h[0], board_zc - m[3]/2 + h[1]])
        rotate([0, 90, 0]) cylinder(d = board_pilot, h = card_t + standoff_h + 2);
}

// Two rails; the board slides in between them from the open end and stops on a bar.
// In the box the open end is on the left and the board lies flat, so its weight
// keeps it behind the small catch ramp at the open end.
module edge_rails(m) {
    w = m[2]; l = m[3];
    slot = pcb_t + 0.4;
    grip = 1.2;                  // how far the groove reaches past the board edge
    rail_wall = 1.6;
    top_z = rail_raise + slot + grip + 0.8;  // rail height off the card
    edge = w/2 + 0.3;            // groove bottom, just past the board edge
    z0 = board_zc - l/2 - 2;     // stop end
    z1 = board_zc + l/2 + 3;     // open end (room for the catch past the board)
    for (s = [-1, 1]) {
        // rail profile in the card's x-y plane, then run it along z
        translate([0, board_yc, z0]) linear_extrude(z1 - z0)
            mirror([0, s < 0 ? 1 : 0])
                polygon([[card_t - eps, edge + rail_wall], [card_t + top_z, edge + rail_wall],
                         [card_t + top_z, edge - grip],
                         [card_t + rail_raise + slot + grip, edge - grip],   // 45 deg ceiling
                         [card_t + rail_raise + slot, edge],
                         [card_t + rail_raise, edge],
                         [card_t + rail_raise, edge - grip],
                         [card_t - eps, edge - grip]]);
        // catch ramp on the groove floor near the open end
        translate([0, board_yc, 0]) mirror([0, s < 0 ? 1 : 0])
            translate([card_t + rail_raise - eps, edge - grip, z1 - 1.2]) rotate([90, 0, 0]) mirror([0, 0, 1])
                linear_extrude(grip + 0.3)
                    polygon([[0, -1], [catch_h, -0.3], [catch_h, 0.3], [0, 1]]);
    }
    // stop bar at the other end
    translate([card_t - eps, board_yc - w/2 - 0.3, z0])
        cube([rail_raise + slot, w + 0.6, 2]);
}

module label(m) {
    if (len(m[1]) > 0)
        translate([card_t - label_depth, card_d + tab_len/2 - 0.5, card_z_in0 + 9.4])
            rotate([90, 0, 90]) linear_extrude(label_depth + 1)
                rotate(90) text(m[1], size = label_size, halign = "center", valign = "center",
                                font = "Liberation Sans:style=Bold");
}

module carrier(name) {
    m = mod(name);
    difference() {
        union() {
            rotate([90, 0, 90]) linear_extrude(card_t) card_2d();
            if (m[5] == "holes") standoffs(m);
            if (m[5] == "rails") edge_rails(m);
        }
        if (m[5] == "holes") standoff_holes(m);
        label(m);
    }
}

// a ghost of the module board, for pictures
module board_ghost(m) {
    lift = m[5] == "holes" ? standoff_h : rail_raise;
    if (m[5] != "none") {
        color("royalblue", 0.8) translate([card_t + lift, board_yc - m[2]/2, board_zc - m[3]/2]) cube([pcb_t, m[2], m[3]]);
        color("dimgray", 0.8) translate([card_t + lift + pcb_t, board_yc - m[2]/2 + 2, board_zc - m[3]/2 + 3])
            cube([m[4], m[2] - 4, m[3] - 6]);
    }
}

// carrier placed on groove pair i (0 = bottom), resting on the groove floors
module carrier_in_slot(i, name) {
    cage_to_assembly()
        translate([slot_x[i] - g_w/2, y_in + pull_out, z_in0 - g_side + side_play]) {
            color("orange") carrier(name);
            %board_ghost(mod(name));
        }
}

// ---------- TS35 rail ghost ----------
module rail_ghost() {
    // rail runs along X; profile in the Z-Y plane
    color("silver", 0.6) translate([-outer_h/2 - 20, 0, 0]) rotate([90, 0, 90]) linear_extrude(outer_h + 40)
        multmatrix([[0, 1, 0, 0], [1, 0, 0, 0], [0, 0, 1, 0], [0, 0, 0, 1]]) {
            translate([-fw + 4, 0]) square([2*fw - 8, rail_t]);
            for (s = [-1, 1]) translate([s > 0 ? fw - 4 - rail_t : -fw + 4, 0]) square([rail_t, rail_h]);
            for (s = [-1, 1]) translate([s > 0 ? fw - 4 : -fw, rail_h - rail_t]) square([4, rail_t]);
        }
}

// ---------- what to render ----------
if (part == "assembly") {
    color("lightgray") box();
    color("gold") clip_to_assembly() clip();
    carrier_in_slot(0, "buzzer");
    carrier_in_slot(slots_needed(mod("buzzer")), "lm2596");
    if (show_rail) %rail_ghost();
} else if (part == "box") {
    box();
} else if (part == "box_print") {
    translate([0, 0, -y_back]) rotate([90, 0, 0]) box();
} else if (part == "clip" || part == "clip_print") {
    clip();
} else if (part == "carrier") {
    carrier(module_name);
} else if (part == "carrier_print") {
    rotate([0, -90, 0]) carrier(module_name);
}
