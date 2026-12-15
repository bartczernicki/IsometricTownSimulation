import * as THREE from 'three';
import { box, rounded, cylinder, mesh, beam, sphere, canvasTexture } from './world.js';
import { animateGarden, gardenProp, leaveGarden } from './garden.js';
import { animateBijou, createAdmissionProps } from './bijou.js';
import { mailCart, sortMail } from './night-mail.js';
import { animateNightWalk, leaveNightWalk, curbDrops, sleepingSigns } from './night-walk.js';
import { fightPose, knockoutProps } from './fight.js';

const { lerp, smoothstep, clamp } = THREE.MathUtils;
const down = new THREE.Vector3(0, -1, 0), direction = new THREE.Vector3();
const upper = new THREE.Vector3(), lower = new THREE.Vector3(), inverse = new THREE.Quaternion();

// Solve the two arm segments in shoulder space. The elbow points out and
// down, including when a character reaches across their chest to take a sip.
function reach(person, side, x, y, z) {
    const { torso, arms, elbows } = person;
    const arm = arms[side], lean = torso.rotation.x, c = Math.cos(lean), s = Math.sin(lean);
    const dy = y - torso.position.y;
    direction.set(x / torso.scale.x - arm.position.x, dy * c + z * s - arm.position.y, z * c - dy * s);
    const a = .35, b = .31, d = clamp(direction.length(), a - b + .001, a + b - .001);
    direction.normalize();
    const along = (a * a - b * b + d * d) / (2 * d);
    upper.set(side ? .45 : -.45, -1, -.4);
    upper.addScaledVector(direction, -upper.dot(direction)).normalize()
        .multiplyScalar(Math.sqrt(Math.max(0, a * a - along * along))).addScaledVector(direction, along);
    lower.copy(direction).multiplyScalar(d).sub(upper);
    arm.quaternion.setFromUnitVectors(down, upper.normalize());
    inverse.copy(arm.quaternion).invert();
    elbows[side].quaternion.setFromUnitVectors(down, lower.normalize().applyQuaternion(inverse));
}

function newspaperPage(front) {
    const map = canvasTexture(256, 352, ctx => {
        ctx.fillStyle = '#ffefcf';
        ctx.fillRect(0, 0, 256, 352);
        ctx.fillStyle = '#40382d';
        ctx.font = 'bold 42px Georgia';
        ctx.textAlign = 'center';
        ctx.fillText(front ? 'Daily News' : 'Sports', 128, 42);
        for (const y of [51, 55, 87, 337]) ctx.fillRect(10, y, 236, 2);
        ctx.font = 'bold 19px Georgia';
        ctx.fillText(front ? 'New train stops in town' : 'Home team wins again', 128, 78);
        ctx.fillStyle = '#85775e';
        for (let c = 0; c < 3; c++) for (let r = 0; r < 35; r++) {
            const length = (r + c) % 6 === 5 ? 46 : 71;
            ctx.fillRect(12 + c * 80, 94 + r * 7, length, 3);
        }
        ctx.fillStyle = '#95886e';
        ctx.fillRect(11, 95, 152, 96);
        ctx.fillStyle = '#574e3e';
        ctx.fillRect(22, 137, 129, 38);
        for (let x = 30; x < 140; x += 21) {
            ctx.fillStyle = '#f4dfbd';
            ctx.fillRect(x, 145, 12, 13);
        }
    });
    map.anisotropy = 8;
    return new THREE.MeshStandardMaterial({ map, side: THREE.DoubleSide });
}

// Sliding brass tubes and sticks articulate in the instrument's local space.
function bandInstrument(item, kind) {
    const brass = '#edb645', rim = '#ffdf82';
    if (kind === 'clarinet') {
        const ebony = '#241e25', silver = '#e0ded3';
        const bore = (z, r, length, color) =>
            cylinder(item, color, 0, 0, z, r, length).rotation.x = Math.PI / 2;
        bore(.05, .023, .1, ebony);
        bore(.389, .043, .59, ebony);
        for (const z of [.1, .18, .37, .64]) bore(z, .049, .016, silver);
        for (const z of [.23, .28, .33, .43, .48, .53])
            cylinder(item, silver, 0, .047, z, .018, .017);
        beam(item, silver, [.045, .01, .185], [.045, .01, .62], .009);
        for (let i = 0; i < 6; i++) bore(.68 + i * .024, .044 + i * i * .0024, .028, ebony);
        bore(.814, .109, .015, silver);
        bore(.824, .094, .012, '#171416');
        return;
    }
    if (kind === 'drum') {
        cylinder(item, '#923830', 0, 0, 0, .316, .32);
        for (const side of [-1, 1]) {
            cylinder(item, rim, 0, side * .155, 0, .33, .034);
            const stick = new THREE.Group();
            cylinder(stick, '#dec395', 0, 0, .16, .019, .32).rotation.x = Math.PI / 2;
            sphere(stick, '#fff4cc', 0, 0, .316, .034);
            item.add(stick);
            (item.sticks ??= []).push(stick);
        }
        cylinder(item, '#ffebc9', 0, .169, 0, .304, .012);
        for (let i = 0; i < 12; i++) {
            const a = i * Math.PI / 6, b = a + Math.PI / 6, y = i % 2 ? .15 : -.15;
            beam(item, rim, [.32 * Math.sin(a), y, .32 * Math.cos(a)], [.32 * Math.sin(b), -y, .32 * Math.cos(b)], .013);
        }
        return;
    }
    const long = kind === 'trombone';
    const tube = (parent, x, y, a, b, r = .025) =>
        cylinder(parent, brass, x, y, (a + b) / 2, r, b - a).rotation.x = Math.PI / 2;
    const x = long ? -.13 : 0;
    tube(item, 0, 0, 0, long ? .56 : .48);
    tube(item, x, 0, long ? -.25 : .28, .58, .048);
    for (let i = 0; i < 7; i++) tube(item, x, 0, .55 + i * .023, .58 + i * .023,
        .052 + (long ? .0036 : .0025) * i * i);
    const radius = long ? .18 : .14;
    cylinder(item, '#683a19', x, 0, .72, radius, .015).rotation.x = Math.PI / 2;
    mesh(item, 'torus', rim, x, 0, .734, radius, radius, .095);
    if (long) {
        beam(item, brass, [x, 0, -.24], [0, -.15, -.24], .028);
        tube(item, 0, -.15, -.24, .53);
        item.slide = new THREE.Group();
        item.add(item.slide);
        for (const y of [0, -.15]) tube(item.slide, 0, y, .27, 1.04, .029);
        for (const z of [.32, 1.04]) cylinder(item.slide, rim, 0, -.075, z, .024, .16);
    } else {
        tube(item, 0, -.14, .12, .48);
        for (const z of [.12, .48]) cylinder(item, brass, 0, -.07, z, .025, .14);
        for (const z of [.21, .28, .35]) {
            cylinder(item, brass, 0, -.04, z, .028, .25);
            cylinder(item, rim, 0, .098, z, .032, .027);
        }
    }
}

function makeProp(kind, pages) {
    const item = new THREE.Group();
    if (kind === 'watering' || kind === 'harvest') {
        gardenProp(item, kind);
    } else if (kind === 'trumpet' || kind === 'trombone' || kind === 'drum' || kind === 'clarinet') {
        bandInstrument(item, kind);
    } else if (kind === 'serving' || kind === 'clearing') {
        cylinder(item, '#a6b1a8', 0, 0, 0, .34, .027);
        cylinder(item, '#fff5d9', -.08, .034, 0, .2, .04);
        if (kind === 'serving') {
            sphere(item, '#c68549', -.09, .083, .01, .13, .05, .107);
            sphere(item, '#75a654', -.06, .063, -.1, .084, .035, .054);
        }
        cylinder(item, '#fff7dc', .19, .103, .01, .083, .174);
        cylinder(item, '#603523', .19, .192, .01, .07, .009);
    } else if (kind === 'newspaper') {
        item.folds = pages.map((mat, i) => {
            const fold = new THREE.Group();
            item.add(fold);
            mesh(fold, 'plane', mat, i ? .213 : -.213, 0, 0, .426, .58).rotation.y = Math.PI;
            return fold;
        });
    } else if (kind === 'reading') {
        box(item, '#355f53', 0, 0, 0, .5, .04, .33);
        for (const side of [-1, 1]) {
            box(item, '#f7e7c7', side * .119, .035, 0, .222, .04, .31);
            for (let i = 0; i < 4; i++) box(item, '#ad9675', side * .12, .057, i * .055 - .095, .16, .005, .012);
        }
        item.page = new THREE.Group(); item.add(item.page);
        item.page.position.y = .06;
        box(item.page, '#ffefd0', .11, 0, 0, .22, .006, .31);
    } else if (kind === 'eating') {
        for (const side of [-1, 1]) rounded(item, '#e1b26e', 0, .046 * side, 0, .25, .055, .2);
        box(item, '#66814d', 0, .01, 0, .265, .018, .21);
        box(item, '#ad5840', 0, -.01, 0, .23, .02, .2);
        box(item, '#fff2d3', 0, -.065, 0, .32, .014, .23);
    } else if (kind === 'barclean') {
        rounded(item, '#f4e9cb', 0, 0, 0, .36, .039, .25);
        box(item, '#bf6c55', .097, .02, 0, .026, .005, .236);
    } else if (kind === 'barsetup') {
        cylinder(item, '#a5c9c3', 0, 0, 0, .098, .23);
        cylinder(item, '#e1f5ed', 0, .11, 0, .108, .022);
        cylinder(item, '#f3ecce', 0, -.026, 0, .115, .12);
    } else if (kind === 'sorting') {
        box(item, '#fff2cc', 0, 0, 0, .32, .021, .2);
        box(item, '#a74e38', .112, .013, -.055, .056, .006, .055);
    } else if (kind === 'stocking') {
        sphere(item, '#c5553e', 0, 0, 0, .121, .111, .121);
        sphere(item, '#87a345', .04, .106, .01, .069, .022, .04);
    } else if (kind === 'arranging') {
        box(item, '#ba8b52', 0, 0, 0, .39, .24, .29);
        box(item, '#ead3a4', 0, 0, 0, .063, .246, .294);
    } else if (kind === 'toast' || kind === 'tabletoast' || kind === 'dancetoast' || kind === 'bartender') {
        cylinder(item, '#f3ce70', 0, 0, 0, .094, .218);
        cylinder(item, '#ffeed2', 0, .098, 0, .097, .06);
        cylinder(item, '#b6c1aa', 0, -.11, 0, .098, .026);
        mesh(item, 'torus', '#dccda2', .112, 0, 0, .056, .062, .056);
    } else if (kind === 'drinking' || kind === 'balcony') {
        cylinder(item, '#fbefdc', 0, 0, 0, .105, .18);
        cylinder(item, '#593622', 0, .091, 0, .089, .005);
        mesh(item, 'torus', '#fbefdc', .114, 0, 0, .057, .059, .07);
    } else {
        cylinder(item, '#995738', 0, -.1, 0, .022, .28);
        rounded(item, '#b95542', 0, -.28, 0, .15, .16, .028);
    }
    return item;
}

// Pool by physical capacity, so the mesh count is independent of population.
// Register before instancing and reuse the same props on every animation frame.
export function createActivityProps(world) {
    const pools = createAdmissionProps(world), pages = [newspaperPage(false), newspaperPage(true)];
    pools.nightmail = [mailCart(world)];
    pools.sick = Array.from({ length: 3 }, () => curbDrops(world));
    // At most five of the ten guest seats can pass out at closing.
    pools.passedout = sleepingSigns(world, 5);
    pools.knockout = knockoutProps(world);
    for (const [kind, capacity] of Object.entries({ barclean: 1, barsetup: 1, sorting: 1, stocking: 1, arranging: 1,
        reading: 12, newspaper: 12, eating: 18, drinking: 6, balcony: 12, toast: 4, tabletoast: 4, dancetoast: 2, bartender: 1, sandbox: 2,
        trumpet: 1, trombone: 1, drum: 1, clarinet: 1, serving: 1, clearing: 1, watering: 1, harvest: 1 })) {
        pools[kind] = Array.from({ length: capacity }, () => {
            const item = makeProp(kind, pages);
            item.visible = false;
            world.dynamic.add(item);
            return item;
        });
    }
    return pools;
}

function placeProp(person, x, y, z, tilt) {
    const prop = person.activityProp;
    if (!prop) return;
    const root = person.group;
    prop.visible = true;
    prop.scale.copy(root.scale);
    prop.position.set(x, y, z).multiply(root.scale).applyQuaternion(root.quaternion).add(root.position);
    prop.quaternion.copy(root.quaternion);
    prop.rotateX(tilt);
}

export function setActivity(person, pose, reset, pools, counts) {
    // An aisle is an ordinary walk inside a cutaway building.
    const next = pose.interaction?.kind === 'aisle' ? null : pose.interaction;
    const engaged = !!next || pose.state === 'Pumping gasoline';
    const hatHidden = !!person.activityProp?.cap || person.interaction?.kind === 'asleep';
    if (person.interaction?.id.startsWith('day/allotment/') && person.interaction.id !== next?.id) leaveGarden(person);
    if (person.interaction?.id.startsWith('nightwalk/') && person.interaction.id !== next?.id) leaveNightWalk(person);
    if (person.engaged) person.group.rotation.x = 0;
    if (!engaged && person.engaged) {
        for (const joint of person.shins) joint.rotation.x = 0;
        for (const joint of person.elbows) joint.rotation.set(0, 0, 0);
        for (const arm of person.arms) arm.rotation.set(0, 0, 0);
        person.torso.rotation.x = 0;
        if (person.dress) adjustDress(person, 0);
        if (person.prop) person.prop.visible = person.role !== 'postal';
    }
    person.engaged = engaged;
    person.activityProp = null;
    if (engaged) {
        if (person.prop) person.prop.visible = false;
        if (person.waterStream) person.waterStream.visible = false;
    }
    if (next) {
        const previous = person.displayInteraction;
        person.startInteraction = !reset && person.interaction?.id === next.id && person.interaction.kind === next.kind && (previous <= next.progress || next.kind === 'closing')
            ? previous : next.progress;
        let kind = next.kind;
        if (kind === 'reading' && pose.carriedItem === 'newspaper') kind = 'newspaper';
        if (kind === 'mailwatch') kind = 'nightmail';
        if (kind === 'doorman') kind = 'usher';
        if (kind === 'queue') kind = 'ticket';
        const pool = pools[kind];
        if (pool && pose.active && counts[kind] < pool.length)
            person.activityProp = pool[counts[kind]++];
    }
    const wearingCap = !!person.activityProp?.cap;
    if (wearingCap) person.activityProp.stand.set(next.x, 0, next.z);
    // Return the outdoor hat when the resident wakes or leaves the room.
    const hideHat = wearingCap || next?.kind === 'asleep';
    if (hatHidden !== hideHat) for (const part of person.hat) part.visible = !hideHat;
    person.interaction = next;
}

function adjustDress(person, amount) {
    const skirt = person.dress;
    skirt.position.set(0, .72 + .1 * amount, .18 * amount);
    skirt.rotation.x = -Math.PI / 2 * amount;
    skirt.scale.z = 1 - .58 * amount;
}

function sit(person, top, amount, thigh = -1.54, knee = 1.52) {
    // The model's hips are at 0.75. Account for the underside of the
    // thighs and for the resident's individual height when meeting the seat.
    const { group, legs, shins } = person;
    group.position.y = lerp(group.position.y, top - .675 * group.scale.y, amount);
    for (let i = 0; i < 2; i++) {
        legs[i].rotation.x = thigh * amount;
        shins[i].rotation.x = knee * amount;
    }
    if (person.dress) adjustDress(person, amount);
}

function gesture(person, time) {
    const hand = Math.sin(time * 3.8);
    reach(person, 1, .35, 1.22 + hand * .15, .42);
    reach(person, 0, -.24, .94 + Math.sin(time * 2.1) * .08, .31);
    person.head.rotation.x = .065 * Math.sin(time * 3);
}

function relax(person, kind, p, time) {
    const sip = .5 - .5 * Math.cos(p * Math.PI * 6);
    if (kind === 'reading') {
        person.head.rotation.x = .39 + .05 * Math.sin(time * 1.1);
        person.head.rotation.y = .1 * Math.sin(time * 2.5);
        if (person.activityProp?.folds) {
            const rustle = Math.sin(time * 2.1) * .035;
            const fold = .26 + .72 * (1 - smoothstep(Math.min(p, 1 - p), 0, .09)) + rustle;
            const lift = 1.25 + rustle;
            for (let i = 0; i < 2; i++) {
                const side = i ? 1 : -1;
                person.activityProp.folds[i].rotation.y = side * fold;
                reach(person, i, side * .385 * Math.cos(fold), lift - .1, .49 - .385 * Math.sin(fold));
            }
            placeProp(person, 0, lift, .54, .37 + rustle);
            return;
        }
        const turn = smoothstep((p * 4) % 1, .67, .95);
        if (person.activityProp) person.activityProp.page.rotation.z = Math.PI * turn;
        placeProp(person, 0, 1.1, .43, -.58);
        reach(person, 0, -.23, 1.11, .42);
        reach(person, 1, .22 - .12 * Math.sin(Math.PI * turn), 1.11 + .14 * Math.sin(Math.PI * turn), .42);
    } else if (kind === 'eating' || kind === 'drinking') {
        const drink = kind === 'drinking';
        const x = lerp(.17, .035, sip), y = lerp(1.07, drink ? 1.425 : 1.47, sip), z = lerp(.49, .265, sip);
        placeProp(person, x, y, z, drink ? -.55 * sip : -.15 * sip);
        reach(person, 1, x + .11, y, z);
        if (drink) reach(person, 0, -.24, .92, .36);
        else reach(person, 0, x - .12, y - .015, z);
        person.head.rotation.x = lerp(.2, drink ? -.12 : .03, sip);
    } else if (kind === 'talking') {
        gesture(person, time);
    } else {
        person.head.rotation.y = Math.sin(time * .82) * (kind === 'waiting' ? .52 : .22);
        reach(person, 0, -.18, .94, .32);
        reach(person, 1, .18, .94, .32);
    }
}

function swingRide(world, person, p) {
    const { bearing, drop } = world.playground;
    const beat = p * Math.PI * 8, amplitude = Math.sin(Math.PI * p);
    const angle = .61 * Math.sin(beat) * amplitude;
    const { position, scale } = person.group;
    world.swing.rotation.x = -angle;
    position.x = bearing.x;
    position.z = bearing.z + drop * Math.sin(angle);
    sit(person, bearing.y - drop * Math.cos(angle), 1, -1.5 - angle * .34, 1 - angle * .85);
    const pump = amplitude * Math.cos(beat);
    person.torso.rotation.x = -.16 - angle * .32 - pump * .1;
    for (const knee of person.shins) knee.rotation.x = 1 - angle * .85 - pump * .26;
    for (let i = 0; i < 2; i++) {
        const lift = .58 * scale.y;
        reach(person, i, (i ? .34 : -.34) / scale.x, .675 + lift / scale.y, -lift * Math.tan(angle) / scale.z);
    }
}

function rideSlide(world, person, p) {
    const { chute, ground } = world.playground;
    const climb = Math.min(1, p / .55), descent = clamp((p - .66) / .28, 0, 1) ** 2;
    const sitDown = smoothstep(p, .55, .66), stand = smoothstep(p, .94, 1);
    const surface = lerp(chute.top, chute.bottom, descent) + .075;
    if (p < .55) {
        person.group.position.y = lerp(ground, chute.top, climb) + .07;
        person.torso.rotation.x = .22;
        for (let i = 0; i < 2; i++) {
            const step = Math.sin(climb * 5 * Math.PI + i * Math.PI);
            person.legs[i].rotation.x = -.36 - step * .48;
            person.shins[i].rotation.x = .55 + step * .35;
            reach(person, i, i ? .36 : -.36, 1.36 + .29 * step, .4);
        }
    } else {
        person.group.position.y = lerp(surface, ground, stand);
        const slope = chute.slope * (1 - smoothstep(descent, .47, 1));
        sit(person, surface, sitDown * (1 - stand), -1.55 + slope, 1.32 - 1.26 * slope);
        person.torso.rotation.x = -.15 * sitDown;
        person.head.rotation.x = .12 * sitDown - .19 * Math.sin(descent * Math.PI);
        for (let i = 0; i < 2; i++) reach(person, i, i ? .45 : -.45, .98 + .25 * descent, .25);
    }
}

// One ball follows both hands, even when display frames interpolate several
// simulation ticks. Each two-second exchange includes a catch and wind-up.
export function animateBall(ball, players) {
    const [a, b] = players;
    ball.visible = !!(a?.group.visible && b?.group.visible);
    if (!ball.visible) return;
    const beat = a.displayInteraction * 10;
    const thrower = Math.floor(beat) % 2;
    const start = players[thrower].hand, end = players[1 - thrower].hand;
    const flight = clamp((beat % 1 - .25) / .62, 0, 1);
    ball.position.lerpVectors(start, end, flight);
    ball.position.y += 4 * 1.38 * flight * (1 - flight);
}

function playCatch(person, p, side) {
    const phase = (p * 10 + side) % 2;
    const throwMotion = smoothstep(phase, .02, .25) * (1 - smoothstep(phase, .25, .6));
    const receive = smoothstep(phase, 1.35, 1.85) * (1 - smoothstep(phase, 1.85, 2));
    const y = 1.01 + throwMotion * .35 + receive * .17, z = .31 + throwMotion * .31 + receive * .23;
    person.group.position.y = .465;
    person.torso.rotation.x = .18 * throwMotion - .07 * receive;
    for (let i = 0; i < 2; i++) reach(person, i, (i ? 1 : -1) * .106, y, z);
    const { position, scale, quaternion } = person.group;
    (person.hand ??= new THREE.Vector3()).set(0, y, z).multiply(scale).applyQuaternion(quaternion).add(position);
    person.head.rotation.x = -.42 * Math.max(0, Math.sin((phase % 1 - .25) * Math.PI / .62));
}

function playHopscotch(person, p, side) {
    const beat = p * 36 - side * 18;
    const jump = beat % 1;
    person.group.position.y = .48;
    if (beat <= 0 || beat >= 16) {
        const clap = .06 + .17 * Math.abs(Math.sin(beat * 2));
        for (let i = 0; i < 2; i++) reach(person, i, i ? clap : -clap, 1.19, .39);
        person.head.rotation.y = side ? -.54 : .28;
        return;
    }
    const height = 4 * jump * (1 - jump);
    const row = Math.round(Math.min(beat, 16 - beat));
    person.group.position.y += height * .27;
    person.torso.rotation.x = .22 - height * .13;
    person.head.rotation.x = .32;
    for (let i = 0; i < 2; i++) {
        const raised = row !== 3 && row !== 6 && i === row % 2;
        person.legs[i].rotation.x = raised ? -.7 : -.21 * height;
        person.shins[i].rotation.x = raised ? 1.28 : .38 * height;
        reach(person, i, (i ? 1 : -1) * (.56 + height * .24), 1.02 + height * .26, .16);
    }
}

function clap(person, beat) {
    const spread = .05 + .24 * Math.abs(Math.sin(beat));
    for (let i = 0; i < 2; i++) reach(person, i, i ? spread : -spread, person.torso.position.y + .49, .36);
    person.head.rotation.x = -.1 + .09 * Math.sin(beat * 2);
}

function nightPose(person, p, time) {
    const { group, torso, head, legs, shins, interaction: { kind, id } } = person;
    const beat = p * Math.PI * 12;
    // Keys, typewriter, bundles and the bar top are in room coordinates.
    // Use the actor's own proportions to place wrists at the correct height.
    function touch(side, x, height, z) {
        reach(person, side, x / group.scale.x, (height + .43 - group.position.y) / group.scale.y, z / group.scale.z);
    }
    if (kind === 'piano' || kind === 'typing') {
        const keys = kind === 'piano';
        sit(person, keys ? 1.063 : .97, 1);
        torso.rotation.x = .18 + .061 * Math.cos(beat);
        head.rotation.x = .25 + .13 * Math.sin(beat);
        head.rotation.y = .24 * Math.sin(beat / 3);
        for (let side = 0; side < 2; side++) {
            const x = (side ? 1 : -1) * (keys ? .265 : .114) + Math.sin(beat * .5 + side) * (keys ? .166 : .046);
            const lift = .068 * Math.max(0, Math.sin(beat * (side ? 2 : 3)));
            touch(side, x, (keys ? 1.13 : 1.24) + lift, keys ? .464 : .5);
        }
    } else if (kind === 'barsetup' || kind === 'barclean') {
        const cleaning = kind === 'barclean';
        const sweep = Math.sin(time * (cleaning ? 3.4 : 2.1));
        const x = cleaning ? .07 + .32 * sweep : .05;
        const z = cleaning ? .75 + .11 * Math.cos(time * 3.4) : .44;
        const y = cleaning ? 1.326 : 1.47 + .084 * sweep;
        torso.rotation.x = cleaning ? .28 : .1;
        head.rotation.set(.24, x * .63, 0);
        legs[0].rotation.x = person.walking ? Math.sin(time * 7) * .14 : 0;
        legs[1].rotation.x = -legs[0].rotation.x;
        placeProp(person, x / group.scale.x, (y + .43 - group.position.y) / group.scale.y, z / group.scale.z,
            cleaning ? 0 : .32 * Math.cos(time * 4));
        touch(0, cleaning ? -.32 : x - .1, cleaning ? 1.36 : y - .03, cleaning ? .55 : z);
        touch(1, cleaning ? x : x + .09, y + (cleaning ? .04 : .065 * Math.sin(time * 4)), z);
    } else if (kind === 'bartender' || kind === 'toast') {
        const serving = kind === 'bartender';
        if (!serving) sit(person, 1.2, 1, -1.37, 1.62);
        // A glass changes hands halfway across the counter. Both models use
        // this same world-space point despite their different heights and yaw.
        const counter = (1.725 - group.position.y) / group.scale.y + .125;
        const halfway = .955 / group.scale.z;
        if (p === 0) {
            if (person.activityProp) person.activityProp.visible = false;
            if (serving && person.walking) {
                legs[0].rotation.x = .23 * Math.sin(8 * time);
                legs[1].rotation.x = -legs[0].rotation.x;
            }
            head.rotation.y = .48 * Math.sin(time * 1.6);
            touch(0, -.245, 1.369, .55);
            touch(1, .25, 1.37, .53);
        } else if (serving) {
            const slide = smoothstep(p, .46, .97);
            const x = .15 * (1 - slide), z = lerp(.53, halfway, slide);
            const y = counter + .13 * Math.sin(Math.PI * smoothstep(p, 0, .49));
            torso.rotation.x = .16 + .19 * slide;
            head.rotation.x = .28;
            placeProp(person, x, y, z, .13 * Math.sin(p * 12) * (1 - slide));
            reach(person, 1, x + .09, y, z);
            reach(person, 0, x - .094 - .19 * slide, y + .04, lerp(z, .55, slide));
        } else {
            const draw = smoothstep(p, 0, .16);
            const sip = smoothstep(p, .18, .29) - smoothstep(p, .33, .45)
                + smoothstep(p, .61, .74) - smoothstep(p, .8, .94);
            const x = draw * lerp(.19, .05, sip), y = lerp(counter, 1.483, sip);
            const z = lerp(halfway, lerp(.54, .279, sip), draw);
            torso.rotation.x = .07 + .22 * (1 - draw) - .1 * sip;
            head.rotation.y = .38 * Math.sin(time) * (1 - sip);
            head.rotation.x = -.17 * sip;
            placeProp(person, x, y, z, -.68 * sip);
            reach(person, 1, x + .09, y, z);
            touch(0, -.245, 1.369, .55);
        }
    } else if (kind === 'tabletoast' || kind === 'dancetoast') {
        if (kind === 'tabletoast') sit(person, .97, 1);
        const sip = smoothstep(p, .14, .39) - smoothstep(p, .66, .93);
        const y = lerp(1.12, 1.47, sip), z = lerp(.47, .27, sip);
        head.rotation.x = -.15 * sip;
        placeProp(person, .06, y, z, -.66 * sip);
        reach(person, 1, .16, y, z);
        touch(0, -.2, 1.08, .35);
    } else if (kind === 'supper') {
        sit(person, .97, 1);
        const eat = smoothstep(p, .31, .42) * (1 - smoothstep(p, .53, .66));
        torso.rotation.x = .09 + .14 * eat;
        head.rotation.x = .12 + .17 * eat;
        head.rotation.y = .08 * Math.sin(beat);
        touch(0, -.189, 1.122, .472);
        reach(person, 1, lerp(.061, .01, eat), lerp(1.23, 1.445, eat), lerp(.57, .25, eat));
    } else if (kind === 'swingdance') {
        // Both dancers share the same step and opposite orientation so their
        // joined hands stay together as they rock to and fro.
        const side = Number(id.split('/').at(-1)) % 2 === 0 ? 1 : -1;
        const step = Math.sin(beat * .5), bounce = Math.abs(Math.sin(beat));
        group.position.z += .218 * step;
        group.position.y += .04 + .073 * bounce;
        group.position.x += side * .071 * Math.cos(beat);
        torso.rotation.x = .04 + .12 * Math.sin(beat);
        head.rotation.x = -.07 + .102 * Math.cos(beat * 2);
        head.rotation.y = side * .121 * step;
        for (let i = 0; i < 2; i++) {
            const swing = (i ? 1 : -1) * Math.sin(beat);
            legs[i].rotation.x = -.27 * swing;
            shins[i].rotation.x = Math.max(0, swing) * .41;
            touch(i, i ? .34 : -.34, 1.27 + side * (i ? 1 : -1) * .28 * step, .479 - .071 * Math.cos(beat));
        }
    } else if (kind === 'printing') {
        torso.rotation.x = .17 + .144 * Math.sin(beat / 3);
        head.rotation.y = .49 * Math.sin(beat / 3);
        head.rotation.x = .17;
        touch(0, -.32, 1.137, .586);
        touch(1, .447, 1.13 + .244 * Math.sin(beat / 3), .497);
    } else if (kind === 'bundling') {
        const tie = .5 + .5 * Math.sin(beat / 2);
        torso.rotation.x = .247 + .18 * tie;
        head.rotation.x = .327 - .071 * tie;
        for (let i = 0; i < 2; i++) touch(i, (i ? 1 : -1) * (.29 - .22 * tie), 1.3 + .067 * Math.cos(beat), .541);
    } else return false;
    return true;
}

function dayPose(world, person, p, time) {
    const { group, torso, head, activityProp: prop, interaction: { kind, id } } = person;
    const beat = p * Math.PI * 8;
    if (id.startsWith('day/allotment/')) return animateGarden(person, p, reach);
    if (kind === 'ticket' || kind === 'queue' || kind === 'usher' || kind === 'doorman')
        return animateBijou(person, p, reach);
    if (kind === 'balcony') {
        const rail = world.balconies.get(id);
        if (!rail) return false;
        group.position.set(rail.x, rail.y, rail.z);
        group.rotation.y = rail.yaw;
        const sip = smoothstep(p, .28, .39) * (1 - smoothstep(p, .47, .58));
        const breathe = .015 * Math.sin(time * 1.6);
        const x = lerp(.23, .04, sip), y = lerp(1.18 + breathe, 1.5, sip), z = lerp(.38, .275, sip);
        torso.rotation.x = .15 - sip * .13 + breathe;
        head.rotation.y = (1 - sip) * .58 * Math.sin(time * .57);
        head.rotation.x = .15 - .28 * sip;
        placeProp(person, x, y, z, -.61 * sip);
        reach(person, 1, x + .11, y, z);
        reach(person, 0, -.29, .99 / group.scale.y, .45 / group.scale.z);
    } else if (kind === 'applause') {
        if (p > .54) clap(person, beat * 1.45 + time * .14);
        else {
            head.rotation.x = -.22 + .1 * Math.sin(beat);
            for (let i = 0; i < 2; i++) reach(person, i, i ? .28 : -.28, .84, .1);
        }
    } else if (kind === 'skipping') {
        const stride = Math.sin(time * 5.5), hop = Math.abs(stride);
        group.position.y = .43 + .17 * hop;
        for (let i = 0; i < 2; i++) {
            const lift = (i ? 1 : -1) * stride;
            person.legs[i].rotation.x = -.6 * lift;
            person.shins[i].rotation.x = .76 * Math.max(0, lift);
            reach(person, i, i ? .35 : -.35, 1 + .2 * hop, .2 - .2 * lift);
        }
    } else if (kind === 'wave') {
        reach(person, 0, -.26, .89, .18);
        reach(person, 1, .45 + .21 * Math.sin(time * 6), 1.82, .16);
    } else if (kind === 'serving' || kind === 'clearing') {
        const lower = kind === 'clearing' ? .24 : 0;
        torso.rotation.x = .08 + lower;
        placeProp(person, 0, 1.19 - lower, .51 + lower * .34, 0);
        for (let i = 0; i < 2; i++) reach(person, i, i ? .22 : -.22, 1.15 - lower, .46 + lower * .34);
        if (person.walking) for (let i = 0; i < 2; i++) person.legs[i].rotation.x = (i ? 1 : -1) * Math.sin(time * 5.5) * .32;
    } else if ((kind === 'opening' || kind === 'closing') && id.startsWith('day/')) {
        const lift = smoothstep(p, .05, .31) * (1 - smoothstep(p, .62, .9));
        const flip = smoothstep(p, .29, .56);
        const sway = Math.sin((p - .55) * 40) * .14 * (1 - smoothstep(p, .55, 1));
        for (const board of world.venues?.get(id.split('/')[1])?.boards ?? []) {
            board.rotation.x = Math.PI * (1 - flip);
            board.rotation.z = p > .55 ? sway : .09 * lift;
        }
        head.rotation.x = -.15 * lift;
        torso.rotation.x = .08 + .24 * lift;
        reach(person, 0, -.32, .85, .1);
        reach(person, 1, .3 + lift * .2, .86 + .87 * lift, .1 + lift * .48);
    } else if (kind === 'stepping out') {
        // Brace against the car, plant the outside foot and straighten up.
        const rise = smoothstep(p, 0, .78);
        torso.rotation.x = .52 * (1 - rise);
        torso.position.y -= .22 * (1 - rise);
        person.legs[1].rotation.x = -.83 * (1 - rise);
        person.shins[1].rotation.x = 1.16 * (1 - rise);
        head.rotation.y = .94 * (1 - rise);
        reach(person, 1, .64 - .32 * rise, 1.14 - .26 * rise, .15);
        reach(person, 0, -.46, .9, .18);
    } else if (id.startsWith('motor-')) {
        const checking = kind === 'inspecting', lean = checking && p < .56;
        const lift = checking ? 0 : Math.sin(p * Math.PI * .68);
        torso.rotation.x = lean ? .69 : .22 - .15 * lift;
        head.rotation.x = lean ? .25 : -.23 * lift;
        if (checking && p > .76) head.rotation.y = Math.sin((p - .76) * 21) * .94;
        for (let i = 0; i < 2; i++) {
            if (i && checking && p >= .56 && p < .76) reach(person, i, .14 * Math.sin(time * 4), 1.76, .32);
            else if (checking && !lean) reach(person, i, i ? .34 : -.34, .91, .16);
            else reach(person, i, i ? .25 : -.25, 1.17 + lift * .76 + (lean ? .08 * Math.sin(time * 4 + i) : 0), .69);
        }
    } else if (kind === 'drum' || kind === 'trumpet' || kind === 'trombone' || kind === 'clarinet') {
        group.position.y = .85;
        torso.position.y += .027 * Math.sin(beat * 2);
        if (kind === 'drum') {
            placeProp(person, 0, .97, .5, 0);
            head.rotation.x = .14 + .14 * Math.sin(beat);
            for (let i = 0; i < 2; i++) {
                const strike = .5 + .5 * Math.sin(beat * 2 + Math.PI * i);
                const x = i ? .28 : -.28, y = 1.19 + .14 * strike;
                reach(person, i, x, y, .32);
                if (prop) {
                    prop.sticks[i].position.set(x, y - .97, -.18);
                    prop.sticks[i].rotation.set(.07 - .45 * strike, i ? -.64 : .64, 0);
                }
            }
        } else if (kind === 'clarinet') {
            const tilt = 1.03 + .12 * Math.sin(beat / 2), y = torso.position.y + .68;
            head.rotation.x = .16 + .07 * Math.sin(beat / 2);
            placeProp(person, 0, y, .22, tilt);
            for (let i = 0; i < 2; i++) {
                const key = (i ? .485 : .27) + .014 * Math.sin(beat * 2 + i);
                reach(person, i, i ? .046 : -.046, y - Math.sin(tilt) * key, .22 + Math.cos(tilt) * key);
            }
        } else {
            const tilt = -.11 - .12 * Math.sin(beat / 2), slide = .11 + .1 * Math.sin(beat);
            const y = torso.position.y + .69;
            head.rotation.x = tilt;
            placeProp(person, 0, y, .23, tilt);
            if (prop?.slide) prop.slide.position.z = slide;
            reach(person, 0, -.08, y - .09, .43);
            reach(person, 1, .045, y + (prop?.slide ? -.055 : .1), prop?.slide ? .55 + slide : .49);
        }
    } else return false;
    return true;
}

// Indoor props and ordinary outdoor gestures share the same articulated rig.
// Seat heights are absolute, so children also rest on the bench or chair.
export function animateIndoors(person, action, time) {
    const { group, head, torso } = person;
    const { kind, seat, bed } = action;
    const beat = Math.sin(time * 3.2), slow = Math.sin(time * 1.35);
    if (kind === 'asleep') {
        // The character pivot is at its feet. Put the heels at the foot of
        // the mattress and turn the body around its own right axis.
        group.position.y = bed.top + .17 * group.scale.y;
        group.translateZ(.87 * group.scale.y);
        group.rotateX(-Math.PI / 2);
        // Rest against the pillow without the seated idle motion.
        torso.rotation.x = .02;
        head.rotation.set(.04, .22, 0);
        for (const arm of person.arms) arm.rotation.set(-.12, 0, 0);
        for (const elbow of person.elbows) elbow.rotation.set(-.24, 0, 0);
        return;
    }
    if (seat != null) sit(person, seat, 1);
    if (kind === 'reading' || kind === 'eating') {
        relax(person, kind, time / 14, time);
    } else if (kind === 'study') {
        torso.rotation.x = .21;
        head.rotation.x = .31 + .11 * slow;
        reach(person, 0, -.22, 1.15, .41);
        reach(person, 1, .16 + beat * .11, 1.17, .5 + .05 * slow);
    } else if (kind === 'watching' || kind === 'sitting' || kind === 'haircut') {
        head.rotation.x = kind === 'watching' ? -.18 : .04;
        head.rotation.y = slow * (kind === 'sitting' ? .37 : .07);
        for (let i = 0; i < 2; i++) reach(person, i, i ? .19 : -.19, .9, .28);
    } else if (kind === 'teach') {
        reach(person, 1, .4 + .22 * slow, 1.6 + .25 * beat, .26);
        reach(person, 0, -.22, 1.08, .28);
        head.rotation.y = slow * .49;
    } else if (kind === 'sorting' || kind === 'stocking' || kind === 'arranging') {
        const letter = kind === 'sorting';
        const cycle = time * (letter ? 2.55 : 1.64);
        const x = .285 * Math.sin(cycle), lift = Math.cos(cycle) ** 2;
        const y = 1.12 + (letter ? .31 : .21) * lift;
        const z = .61 - .22 * lift, grip = kind === 'arranging' ? .19 : .1;
        head.rotation.set(.34 - lift * .16, x, 0);
        torso.rotation.x = .25 - lift * .16;
        placeProp(person, x, y, z, letter ? lift * .86 : .04 * beat);
        for (let hand = 0; hand < 2; hand++) reach(person, hand, x + (hand ? grip : -grip), y, z);
    } else if (kind === 'breakfast') {
        torso.rotation.x = .22;
        head.rotation.x = .34;
        reach(person, 0, -.21, 1.05, .55);
        reach(person, 1, .12 + beat * .15, 1.15 + slow * .07, .5 + Math.cos(time * 3.2) * .13);
    } else if (kind === 'barber') {
        reach(person, 0, -.11, 1.38, .6);
        reach(person, 1, .15 + .15 * slow, 1.47 + .05 * beat, .68);
        torso.rotation.x = .16;
    } else {
        const work = kind === 'prepare' || kind === 'repair' || kind === 'pack';
        torso.rotation.x = work ? .22 + beat * .07 : .05;
        head.rotation.x = work ? .27 : .03;
        head.rotation.y = work ? .05 : .27 * slow;
        const press = kind === 'prepare' ? beat * .13 : .08 * slow;
        reach(person, 0, -.2, work ? 1.04 : .95, work ? .50 + press : .23);
        reach(person, 1, .19 + slow * .12, work ? 1.06 - .09 * beat : 1.2 + .28 * slow, .55 + press);
    }
}

export function animateActivity(world, person, blend) {
    const { group, torso, interaction, displayPhase: time } = person;
    const scale = group.scale;
    person.head.rotation.set(.04, Math.sin(time * .7) * .08, 0);
    torso.position.y = .88;
    torso.rotation.x = .055;
    for (let i = 0; i < 2; i++) person.legs[i].rotation.x = person.shins[i].rotation.x = 0;
    if (person.dress) adjustDress(person, 0);
    if (person.state === 'Pumping gasoline') {
        // Lean forward from the ankles so even a short attendant can reach
        // the nozzle. Undo this tilt when converting the grip to model space.
        const lean = .14, c = Math.cos(lean), s = Math.sin(lean);
        group.rotation.x = lean;
        torso.rotation.x = .2;
        person.head.rotation.set(.14, .14, 0);
        reach(person, 1, .43 / scale.x, (1.27 * c + .55 * s) / scale.y, (.55 * c - 1.27 * s) / scale.z);
        reach(person, 0, -.065, 1.17 + .05 * Math.sin(time * 2.1), .45);
        return;
    }
    const { kind, id, progress } = interaction;
    const p = person.displayInteraction = lerp(person.startInteraction, progress, blend);
    if (id.startsWith('evacuation/')) {
        const climbing = kind === 'climb' || kind === 'stairs';
        const wave = Math.sin(time * 6);
        torso.rotation.x = climbing ? .24 : kind === 'help' ? .15 : -.04;
        person.head.rotation.x = kind === 'watchfire' ? -.44 : climbing ? .23 : .07;
        for (let i = 0; i < 2; i++) {
            const s = i ? 1 : -1, stride = person.walking ? Math.sin(time * 6.2) * s : 0;
            person.legs[i].rotation.x = .51 * stride;
            person.shins[i].rotation.x = Math.max(0, -stride) * (climbing ? .88 : .36);
            person.arms[i].rotation.set(kind === 'help' ? -2.7 + wave * .29 :
                kind === 'climb' ? -1.65 + stride * .49 : kind === 'watchfire' && i ? -.78 : -.43 * stride,
                0, kind === 'help' ? s * (.66 + wave * .45) : .18 * s);
            person.elbows[i].rotation.x = kind === 'watchfire' && i ? -1.55 : -.36;
        }
        return;
    }
    if (id.startsWith('room/')) return animateIndoors(person, interaction, time);
    if (kind === 'speaking' || kind === 'listening') {
        if (kind === 'speaking') {
            gesture(person, time);
            person.head.rotation.y = Math.sin(time * 1.4) * .22;
        } else {
            // A pair of small nods, then a pause. Each listener has a different phase.
            const nod = Math.max(0, Math.sin(time * 1.25)) ** 4;
            person.head.rotation.x = .045 + nod * (.08 + .12 * Math.sin(time * 9));
            torso.rotation.x = .05 + .045 * nod;
            reach(person, 0, -.26, .89, .18);
            reach(person, 1, .24, .91 + .04 * nod, .21);
        }
        return;
    }
    if (kind === 'impact' || kind === 'fight' || kind === 'knockout' || kind === 'recovering' || kind === 'standingback' || kind === 'spectator')
        return fightPose(person, p, time, reach);
    if (kind === 'arrest' || kind === 'detained') {
        const officer = kind === 'arrest';
        const gesture = Math.sin(p * Math.PI);
        torso.rotation.x = officer ? .07 + gesture * .11 : .13;
        person.head.rotation.x = officer ? .04 : .3;
        reach(person, 0, -.16, officer ? 1.39 : .93, officer ? .55 : .29);
        reach(person, 1, officer ? .32 : .09, officer ? 1.56 + gesture * .18 : .95, officer ? .46 : .32);
        return;
    }
    if (kind === 'nightmail' || kind === 'mailwatch') return sortMail(person, p, reach);
    if (id.startsWith('nightwalk/')) return animateNightWalk(person, p, time, reach);
    if (id.startsWith('tavern/') || id.startsWith('press/') || id.startsWith('studio/')) {
        if (nightPose(person, p, time)) return;
    }
    if (dayPose(world, person, p, time)) return;
    if (kind === 'catch') playCatch(person, p, Number(id.at(-1)));
    else if (kind === 'hopscotch') playHopscotch(person, p, Number(id.at(-1)));
    else if (kind === 'swing') swingRide(world, person, p);
    else if (kind === 'slide') rideSlide(world, person, p);
    else if (kind === 'sandbox') {
        const dig = Math.sin(time * 3.4);
        const pile = world.playground.piles[Number(id.at(-1))];
        pile.visible = true;
        pile.scale.setScalar(.18 + .82 * smoothstep(p, .04, .93));
        sit(person, world.playground.sand + .43 * scale.y, 1, -.14, 1.63);
        torso.rotation.x = .67; torso.position.y = .76; person.head.rotation.x = .52;
        reach(person, 0, -.31, .64, .34);
        reach(person, 1, .18, .62 + .12 * dig, .54 + .08 * dig);
        placeProp(person, .18, .62 + .12 * dig, .54 + .08 * dig, -.32 + .24 * dig);
    } else if (id.startsWith('hall-')) {
        gesture(person, time);
    } else {
        const station = id.startsWith('station-bench-');
        const seated = smoothstep(p, 0, .045) * (1 - smoothstep(p, .95, 1));
        group.position.y = station ? .85 : .43;
        sit(person, station ? 1.415 : .965, seated);
        if (world.concert && id.startsWith('bench-2-')) clap(person, time * 8);
        else relax(person, kind, p, time);
    }
}
