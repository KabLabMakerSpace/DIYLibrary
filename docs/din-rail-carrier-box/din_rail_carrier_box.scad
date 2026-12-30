// DIN rail carrier box  (v1)
// -----------------------------------------------------------------------------
// A small card cage that clips onto a standard 35 mm (TS35) DIN rail. Carriers
// are thin cards that slide into grooves in the top and bottom walls from the
// open front. Each carrier holds one module: the LM2596 power regulator, the
// 3-pin passive buzzer module, or anything else you add to the module table.
//
// Four printed parts:
//   box      - the card cage. Prints on its back, open front up, no supports.
//   clip     - the DIN rail clip. Screws to the back of the box with two
//              M3 x 12 screws from inside. Prints on its side, no supports.
//   carrier  - one per module (set `module_name`). Prints flat, no supports.
//
// The grooves are `pitch` apart. A carrier sits in one groove, and its module
// faces to the right (+X). A module taller than one pitch simply leaves the
// next groove(s) empty; `slots_needed()` below works out how many.
//
// A carrier is held by a small bump near the front of each bottom groove: push
// the card in until it touches the back, and it drops into the notch in its
// bottom edge. Lift the front tab a little and pull to take it out.
//
// Clip: hook the fixed side (top) over the top edge of the rail, then press
// the bottom onto the rail until the spring latch clicks. To take it off, put
// a small flat screwdriver into the slot beside the latch from the side of the
// clip and lever the latch down, then tilt the box off.
//
// Axes (assembly): X = along the rail (centred), Y = out from the wall
// (the wall is at y = 0), Z = up (the rail's centre line is at z = 0).
//
// NUMBERS MARKED (MEASURE) ARE GUESSES OR STANDARD SIZES. Check them with
// calipers before printing.

/* [What to render] */
part        = "assembly";   // "assembly", "box", "box_print", "clip", "carrier", "carrier_print"
module_name = "lm2596";     // which carrier: "lm2596", "buzzer", "blank"
show_rail   = true;         // ghost DIN rail in the assembly (picture only)
pull_out    = 0;            // assembly: how far the carriers are pulled out (picture only)

/* [Box] */
n_slots  = 7;     // number of grooves (odd keeps the clip screws between grooves)
pitch    = 10;    // groove spacing along the rail
inner_h  = 54;    // inside height, bottom wall to top wall
inner_d  = 36;    // inside depth, back wall to open front
wall_s   = 2.5;   // side walls
wall_tb  = 3.5;   // top and bottom walls (the grooves are cut into these)
back_t   = 3;     // back wall
card_t   = 2;     // carrier thickness
card_play = 0.25; // play each side of a carrier in its groove
g_bot    = 1.5;   // bottom groove depth
g_top    = 2.2;   // top groove depth (deeper, so a card can lift over the bump)
bump_h   = 0.6;   // detent bump height in the bottom groove
bump_from_front = 5; // detent bump position, measured in from the open front
vent_w   = 3;     // vent slots in the top and bottom walls between grooves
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
clip_screw_x = [-8, 12]; // screw positions across the rail (in the clip's own x)

/* [Carriers] */
tab_len  = 10;    // how far a carrier sticks out of the front, to grip it
finger_d = 7;     // finger hole in the tab
label_size = 3.6; // engraved label on the tab
label_depth = 0.6;
standoff_d = 6;   // screw standoffs for boards with mounting holes
standoff_h = 4;
board_pilot = 2.5;// pilot for M3 self-tapping screws into the standoffs (2.2 for M2.5)
rail_raise = 3;   // boards held by edge rails sit this far off the card (solder joints)
pcb_t      = 1.6; // (MEASURE) circuit board thickness
module_gap = 0.5; // minimum air between a module and the next carrier

// Module table. One entry per module:
// [name, label, board width (across the card, along Y), board length (up the
//  card, along Z), height above the board incl. parts, mount type, holes]
// Mount types: "holes" = screw standoffs at `holes` ([across, up] from the
// board's back-bottom corner), "rails" = the board slides down into two grooved
// rails from the top, "none" = plain card.
modules = [
  // LM2596 buck module: 43 x 21 x 13 mm, two M3 holes at opposite corners.
  // (MEASURE) hole positions are a guess (30 x 16 mm apart).
  ["lm2596", "LM2596", 21, 43, 11.4, "holes", [[2.5, 6.5], [18.5, 36.5]]],
  // 3-pin passive buzzer module (KY-006 style): about 19 x 15 mm, no holes.
  // (MEASURE) board size and the height of the buzzer can.
  ["buzzer", "BUZZER", 15, 19, 10, "rails", []],
  ["blank",  "",        0,  0,  0, "none", []],
];

$fn = 48;
eps = 0.01;

// ---------- derived sizes ----------
inner_w = n_slots * pitch;
outer_w = inner_w + 2*wall_s;
outer_h = inner_h + 2*wall_tb;
y_back  = clip_depth;             // back face of the box
y_in    = y_back + back_t;        // inside face of the back wall
y_front = y_in + inner_d;         // open front
z_in0   = -inner_h/2;             // inside of the bottom wall
z_in1   =  inner_h/2;             // inside of the top wall
g_w     = card_t + 2*card_play;   // groove width
card_d  = inner_d;                // carrier depth inside the box
card_h  = inner_h + g_bot + g_top - (bump_h + 0.4);
slot_x  = [for (i = [0 : n_slots - 1]) -inner_w/2 + pitch*(i + 0.5)];
vent_x  = [for (k = [1 : n_slots - 1]) -inner_w/2 + pitch*k];

function mod(name) = modules[search([name], modules)[0]];
function mount_height(m) =
    m[5] == "holes" ? standoff_h + pcb_t + m[4] :
    m[5] == "rails" ? rail_raise + pcb_t + m[4] : 0;
// grooves a carrier with this module takes up (its own plus the empty ones)
function slots_needed(m) = max(1, ceil((card_t + mount_height(m) + module_gap) / pitch));

echo(str("Box outside: ", outer_w, " wide x ", outer_h, " high x ", y_front, " deep from the wall (+", tab_len, " mm carrier tabs)"));
for (m = modules) if (m[0] != "blank")
    echo(str(m[0], ": ", mount_height(m), " mm tall on its carrier, takes ", slots_needed(m), " groove(s)"));

assert(n_slots % 2 == 1, "use an odd n_slots so the clip screws sit between grooves");
assert(card_h > 0);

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
// screw positions in the clip's own (x, z); z = pitch/2 either side of centre
function clip_screws() = [[clip_screw_x[0], clip_w/2 + pitch/2], [clip_screw_x[1], clip_w/2 - pitch/2]];

// clip coordinates -> assembly: X = -(z - clip_w/2), Y = y, Z = x
module clip_to_assembly() {
    multmatrix([[0, 0, -1, clip_w/2], [0, 1, 0, 0], [1, 0, 0, 0], [0, 0, 0, 1]]) children();
}

// ---------- box ----------
module groove_cut(x, top) {
    z0 = top ? z_in1 - eps : z_in0 - g_bot;
    h  = top ? g_top + eps : g_bot + eps;
    translate([x - g_w/2, y_in - eps, z0]) cube([g_w, inner_d + 1, h]);
    // flared mouth at the front so a card finds its groove
    hull() {
        translate([x - g_w/2, y_front - 3, z0]) cube([g_w, eps, h]);
        translate([x - g_w/2 - 0.8, y_front, z0]) cube([g_w + 1.6, 1, h]);
    }
}
module bump(x) {
    // detent ramp on the floor of a bottom groove
    yc = y_front - bump_from_front;
    translate([x - g_w/2 - eps, 0, 0]) rotate([90, 0, 90]) linear_extrude(g_w + 2*eps)
        polygon([[yc - 2, z_in0 - g_bot - eps], [yc + 2, z_in0 - g_bot - eps],
                 [yc + 0.6, z_in0 - g_bot + bump_h], [yc - 0.6, z_in0 - g_bot + bump_h]]);
}
module box() {
    difference() {
        translate([-outer_w/2, y_back, -outer_h/2]) cube([outer_w, back_t + inner_d, outer_h]);
        // inside
        translate([-inner_w/2, y_in, z_in0]) cube([inner_w, inner_d + 1, inner_h]);
        for (x = slot_x) { groove_cut(x, false); groove_cut(x, true); }
        // vents between grooves, top and bottom
        for (x = vent_x) translate([x - vent_w/2, y_in + 4, -outer_h/2 - 1]) cube([vent_w, inner_d - 8, outer_h + 2]);
        // clip screws through the back
        clip_to_assembly() for (s = clip_screws())
            translate([s[0], clip_depth - 1, s[1]]) rotate([-90, 0, 0]) cylinder(d = screw_d, h = back_t + 2);
    }
    for (x = slot_x) bump(x);
}

// ---------- carrier ----------
// Carrier coordinates: x = thickness (module on the +x face), y = from the
// card's back edge toward the front, z = up from its bottom edge.
card_z_in0 = g_bot;                 // box floor level on the card
board_yc   = card_d/2;              // module centred on the part inside the box
board_zc   = card_z_in0 + inner_h/2;

module card_2d() {
    r = 3;
    notch_y = card_d - bump_from_front;
    difference() {
        union() {
            square([card_d, card_h]);
            // front tab, inside the box opening's height
            translate([card_d - r, card_z_in0 + 2]) offset(r) offset(-r)
                square([tab_len + r, inner_h - 4]);
        }
        // detent notch for the bump
        polygon([[notch_y - 2.6, -eps], [notch_y + 2.6, -eps], [notch_y + 1.0, bump_h + 0.3], [notch_y - 1.0, bump_h + 0.3]]);
        // finger hole
        translate([card_d + tab_len/2 - 0.5, card_z_in0 + inner_h - 4 - finger_d/2 - 2]) circle(d = finger_d);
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

// Two rails, the board slides down between them from the top and stops on a bar.
module edge_rails(m) {
    w = m[2]; l = m[3];
    slot = pcb_t + 0.4;
    grip = 1.2;                  // how far the groove reaches past the board edge
    rail_wall = 1.6;
    top_z = rail_raise + slot + grip + 0.8;  // rail height off the card
    for (s = [-1, 1]) {
        // rail profile in the card's x-y plane, then run it up the card (z)
        edge = w/2 + 0.3;        // groove bottom, just past the board edge
        translate([0, board_yc, board_zc - l/2 - 2]) linear_extrude(l + 4)
            mirror([0, s < 0 ? 1 : 0])
                polygon([[card_t - eps, edge + rail_wall], [card_t + top_z, edge + rail_wall],
                         [card_t + top_z, edge - grip],
                         [card_t + rail_raise + slot + grip, edge - grip],   // 45 deg ceiling
                         [card_t + rail_raise + slot, edge],
                         [card_t + rail_raise, edge],
                         [card_t + rail_raise, edge - grip],
                         [card_t - eps, edge - grip]]);
    }
    // stop bar under the board
    translate([card_t - eps, board_yc - w/2 - 0.3, board_zc - l/2 - 2])
        cube([rail_raise + slot, w + 0.6, 2]);
}

module label(m) {
    if (len(m[1]) > 0)
        translate([card_t - label_depth, card_d + tab_len/2 - 0.5, card_z_in0 + inner_h/2 - 6])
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

// carrier placed in groove i of the box
module carrier_in_slot(i, name) {
    translate([slot_x[i] - card_t/2, y_in + pull_out, z_in0 - g_bot]) {
        color("orange") carrier(name);
        %board_ghost(mod(name));
    }
}

// ---------- TS35 rail ghost ----------
module rail_ghost() {
    // rail runs along X; profile in the Z-Y plane
    color("silver", 0.6) translate([-outer_w/2 - 20, 0, 0]) rotate([90, 0, 90]) linear_extrude(outer_w + 40)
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
    translate([0, 0, -y_back]) rotate([90, 0, 0]) translate([0, 0, 0]) box();
} else if (part == "clip" || part == "clip_print") {
    clip();
} else if (part == "carrier") {
    carrier(module_name);
} else if (part == "carrier_print") {
    rotate([0, -90, 0]) carrier(module_name);
}
