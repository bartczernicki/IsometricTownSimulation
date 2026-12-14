import * as THREE from 'three';
import { updateInteriors } from './interiors.js';
import { glazedWall, windowGlass } from './shopfront.js';
import { box, rounded, beam, cylinder, sphere, text, mesh } from './world.js';

const oak = '#875335', dark = '#51372c', trim = '#ecd5a0', brass = '#d6aa59';
const iron = '#344d4c', enamel = '#5a8278', linen = '#fff1cd', claret = '#9a3f37';
const floor = .43;

function group(parent, x = 0, y = 0, z = 0) {
    const model = new THREE.Group();
    model.position.set(x, y, z);
    parent.add(model);
    return model;
}

// The actors, their equipment and the lettering need to stay clear of labels
// when the camera looks into a room or yard. Yard picking uses only its floor.
function momentArea(model, kind, width, height, depth) {
    const box = new THREE.Box3(
        new THREE.Vector3(-width / 2, 0, -depth / 2),
        new THREE.Vector3(width / 2, height, depth / 2));
    return { kind, box: box.translate(model.position) };
}

// Just the animals and the laundry flutter. The fence, tubs and gardens join
// the same instance batches as the streets, even when viewed from above.
function courtyards(world, { lamp, fence, tree, flowerBed, crate }) {
    const { statics } = world;
    const yard = group(statics, 33.25, floor, 81.35);
    rounded(yard, '#929d70', 0, -.085, 0, 10.72, .17, 7.12);
    for (const side of [-1, 1]) {
        if (side < 0) {
            // The cats loop between the west fence and the bicycle rail.
            fence(statics, 28.12, 79.63, 3.2, Math.PI / 2);
            fence(statics, 28.12, 83.82, 1.3, Math.PI / 2);
        } else fence(statics, 38.38, 81.25, 6.44, Math.PI / 2);
        flowerBed(statics, 33.25 + side * 4.61, 83.76, .75, 1.27);
        for (const x of [-4.36, 4.36]) {
            cylinder(yard, dark, x, 1.32, -2.33 + side * .91, .075, 2.64);
        }
        beam(yard, dark, [side * 4.36, 1.88, -1.4], [side * 4.36, 2.54, -2], .07);
    }
    box(yard, '#8e6a4c', 0, 1.17, -3.37, 9.05, 2.35, .16);
    for (let i = -9; i <= 9; i++) box(yard, '#b99469', .48 * i, 1.18, -3.24, .055, 2.36, .055);
    box(yard, '#55726a', 0, 2.64, -2.35, 9.24, .15, 2.55).rotation.x = .09;
    for (let i = -9; i <= 9; i++)
        box(yard, '#729383', i * .48, 2.72, -2.35, .05, .05, 2.55).rotation.x = .09;
    box(yard, trim, 0, 2.46, -1.08, 9.26, .18, .1);
    const yellow = new THREE.MeshStandardMaterial({ color: '#fff0bd', emissive: '#ffca82', emissiveIntensity: 1.2 });
    cylinder(yard, '#365454', 0, 2.27, -1.6, .22, .12);
    sphere(yard, yellow, 0, 2.16, -1.6, .13);
    const bowl = group(yard, .78, 0, 1.99);
    cylinder(bowl, '#8f9c98', 0, .085, 0, .295, .16);
    cylinder(bowl, linen, 0, .155, 0, .315, .04);
    cylinder(bowl, '#769596', 0, .182, 0, .27, .017);
    const tub = group(yard, -.22, 0, -.86);
    for (const y of [.15, .54]) cylinder(tub, '#677b79', 0, y, 0, .49, .07);
    cylinder(tub, '#9daaa1', 0, .32, 0, .47, .52);
    cylinder(tub, '#5e7372', 0, .586, 0, .42, .016);
    for (const side of [-1, 1]) box(tub, iron, side * .51, .49, 0, .17, .053, .2);
    rounded(tub, '#eadfca', 0, .56, .34, .56, .13, .45);
    rounded(tub, '#eadfca', 0, .434, .53, .56, .32, .07);
    for (const x of [-4.66, .04]) cylinder(yard, dark, x, 1.33, -.128, .058, 2.66);
    beam(yard, '#b49f7e', [-4.66, 2.49, -.128], [.04, 2.49, -.128], .015);
    for (let i = 0; i < 4; i++) {
        const x = -4.12 + i * 1.07, h = i % 2 ? .79 : 1.17;
        const cloth = group(yard, x, 2.49, -.128);
        const c = [linen, '#e89f76', '#b4c9c0', linen][i];
        box(cloth, c, 0, -h / 2, 0, .87, h, .025);
        for (const y of [-h + .12, -h + .19]) box(cloth, i === 2 ? iron : claret, 0, y, .018, .87, .031, .021);
        for (const s of [-.31, .31]) box(cloth, oak, s, 0, 0, .04, .14, .075);
        world.animated.push({ type: 'laundry', object: cloth, phase: i * .64 });
    }
    lamp(37.83, 83.32);
    world.washLight = new THREE.PointLight('#ffe0a6', 0, 9, 2);
    world.washLight.position.set(33.25, 3.42, 81.55);
    world.dynamic.add(world.washLight);
    world.register(yard, { id: 'wash-yard', entrance: new THREE.Vector3(33.25, .45, 85.08), name: 'Elm Court wash yard', kind: 'COURTYARD',
        momentArea: momentArea(yard, 'strays', 13.7, 2.8, 9),
        description: 'The tenants leave a tin of water beside the tubs. Late at night two cats come down from the shed and a pair of strays nose through the grass.',
        status: 'The night visitors arrive after ten', followable: false }, [9.4, .12, 6.7]);

    const garden = group(statics, -33.25, floor, 81.3);
    rounded(garden, '#9da378', 0, -.07, 0, 10.64, .14, 7.2);
    for (const side of [-1, 1]) fence(statics, -33.25 + side * 5.15, 81.3, 6.35, Math.PI / 2);
    fence(statics, -33.25, 78.04, 9.95, 0);
    for (let i = 0; i < 6; i++) {
        rounded(garden, '#c4b693', 0, .025, 2.89 - i * 1.03, 1.25, .05, .95);
    }
    for (const x of [-3.53, -1.65, 1.65, 3.53]) {
        rounded(garden, oak, x, .111, 0, 1.52, .21, 5.5);
        rounded(garden, '#664f36', x, .22, 0, 1.35, .055, 5.35);
        for (let row = 0; row < 7; row++) {
            const z = row * .75 - 2.35;
            if (x < 0) {
                for (const dx of [-.29, .29]) {
                    for (const angle of [-.69, .69]) sphere(garden, '#5b814e', x + dx, .4, z, .22, .28, .19).rotation.z = angle;
                    sphere(garden, '#95ae66', x + dx, .52, z, .2, .2, .2);
                }
            } else {
                cylinder(garden, '#b19767', x, .88, z, .027, 1.43);
                for (const side of [-1, 1]) {
                    sphere(garden, '#537349', x + side * .18, .76, z, .22, .51, .24).rotation.z = side * -.17;
                    sphere(garden, side * x > 0 ? '#e8a13c' : '#bd5039', x + side * .2, .87 + side * .17, z + .18, .128);
                }
            }
        }
        cylinder(garden, oak, x, .57, 2.68, .036, .92);
        box(garden, trim, x, .87, 2.69, .72, .34, .042);
        sphere(garden, x < 0 ? '#668f4b' : '#c14331', x, .86, 2.722, .114, .108, .028);
    }
    tree(statics, -38.46, 78.42, 4.95);
    crate(garden, -4.54, .04, 2.7);
    lamp(-28.47, 83.75);
    world.register(garden, { id: 'allotment', entrance: new THREE.Vector3(-33.25, .45, 85.08), name: 'The victory plots', kind: 'KITCHEN GARDEN',
        momentArea: momentArea(garden, 'garden', 10.64, 2.4, 7.2),
        description: 'Maple Court kept its wartime gardens. Each family takes a turn with the watering can. The first tomatoes go to the diner.',
        status: 'Cabbages and two kinds of tomatoes', followable: false }, [9.4, 1.2, 6.7]);
}

// The canopy, street facade and upper side panels form a removable roof.
// The back wall and floor stay in the static town. Camera rays pass through
// the open side so every club patron or printer remains individually pickable.
function room(world, site, { door, brick, glassFor, doorLeafOffset }, info) {
    const { x, z } = site;
    const club = site.id === 'tavern';
    const width = club ? 12 : 11, side = width / 2;
    const model = group(world.statics, x, floor, z - 2.6);
    const closed = group(world.dynamic, x, floor, z - 2.6);
    const walls = brick(club ? '#9c5138' : '#c29a71');
    const fascia = club ? '#69282c' : '#254d51', lining = club ? '#793e35' : '#88a09a';
    const wood = club ? dark : iron;
    const lit = new THREE.MeshStandardMaterial({ color: '#ffe3a0', emissive: '#ffc064', emissiveIntensity: 1.4 });
    const glass = windowGlass(), outlets = [];
    const front = 2.6 - doorLeafOffset;
    const sign = (parent, y, z) => {
        box(parent, wood, 0, y, z, width, 1.28, .26);
        for (const shift of [-.57, .57]) box(parent, brass, 0, y + shift, z + .16, width, .065, .07);
        const lettering = text(parent, club ? 'THE NIGHT OWL' : 'MAPLEWOOD DAILY NEWS',
            0, y, z + .143, width - 1.38, 1.02, '#ffebae', fascia, { serif: true, glow: true });
        for (const end of [-1, 1]) {
            const sx = end * (side - .38);
            if (club) {
                for (const direction of [-1, 1]) {
                    cylinder(parent, brass, sx + direction * .117, y + .04, z + .18, .146, .076).rotation.x = Math.PI / 2;
                    sphere(parent, lit, sx + direction * .117, y + .04, z + .25, .11);
                    sphere(parent, wood, sx + direction * .117, y + .04, z + .34, .06);
                }
                mesh(parent, 'cone', brass, sx, y - .143, z + .25, .067, .14, .067).rotation.x = Math.PI;
                for (const direction of [-1, 1])
                    box(parent, brass, sx + direction * .12, y + .24, z + .19, .28, .05, .07).rotation.z = direction * .45;
            } else box(parent, brass, sx, y, z + .18, .29, .29, .062).rotation.z = Math.PI / 4;
        }
        return lettering.material;
    };
    box(model, dark, 0, -.086, 0, width, .17, 5.2);
    for (let i = 0; i < 14; i++) box(model, club ? ['#a55f3c', '#b57045', '#a96541'][i % 3] :
        ['#c0ae8d', '#cfbd9c'][i % 2], 0, .01, -2.41 + i * .37, width - .32, .04, .37);
    box(model, walls, 0, 2.37, -2.49, width, 4.74, .22);
    box(model, lining, 0, 1.83, -2.34, width - .33, 3.65, .11);
    box(model, wood, 0, .5, -2.24, width - .39, .97, .14);
    box(model, brass, 0, 1.02, -2.21, width - .39, .055, .2);
    for (let x = -side + .49; x < side; x += .53) box(model, wood, x, 2.33, -2.274, .033, 2.49, .034);
    const backSign = sign(model, 4.12, -2.34);
    const outsideSign = sign(closed, 4.12, front);
    for (const dir of [-1, 1]) {
        const sx = dir * (side - .13);
        box(model, walls, sx, 1.79, -1.94, .26, 3.59, 1.28);
        box(model, walls, sx, .36, .59, .26, .72, 3.81);
        box(model, trim, sx, .735, .59, .31, .09, 3.87);
        box(closed, walls, sx, 2.17, .59, .26, 2.8, 3.82);
        box(closed, walls, sx, 4.05, .11, .26, 1.1, 4.69);
        const span = side - .88;
        const cx = dir * (.88 + span / 2);
        glazedWall(closed, cx, front + .015, 0, span, 3.54,
            { paint: walls, frame: trim, rail: wood, glass, sill: .99, head: 3.09 }, [[0, span - .88]]);
        box(closed, wood, cx, .86, front + .19, span - .4, .17, .42);
        box(closed, fascia, cx, 3.38, front + .35, span - .4, .21, .78).rotation.x = .21;
        outlets.push(new THREE.Vector3(x + sx, floor + 3.36, z + .52));
        for (const h of [.114, .21, .306])
            box(model, brass, sx, 3.08 + h, -1.22, .27, .045, .21);
        cylinder(model, brass, sx, 2.82, -1.19, .078, .52);
        sphere(model, lit, sx, 2.45, -1.17, .174, .241, .174);
    }
    box(closed, walls, 0, 3.35, front - .09, 1.76, .34, .21);
    box(closed, iron, 0, 4.62, 0, width, .17, 4.84);
    for (const xx of [-side + .22, side - .22]) box(closed, trim, xx, 4.72, 0, .44, .21, 5.12);
    for (const zz of [-2.37, 2.37]) box(closed, trim, 0, 4.78, zz, width + .12, .17, .51);
    for (const xx of [-3.6, 2.84]) {
        box(closed, iron, xx, 4.86, -.63, 1.8, .33, 1.4);
        for (let i = -1; i <= 1; i++) box(closed, '#779497', xx + i * .54, 5.05, -.63, .49, .08, 1.2);
    }
    world.rainOutlets.push(...outlets);
    door(model, 0, front, fascia, glassFor(model), closed);
    const entrance = world.doors.at(-1);
    // Put a second copy of the swinging sign in a low brass easel. It stays
    // readable beside the entrance after the front wall lifts away.
    for (const s of [-1, 1]) beam(model, brass, [-1.35 + s * .31, .05, 2.11], [-1.35 + s * .24, .87, 2.02], .033);
    box(model, oak, -1.35, .63, 2.1, 1.12, .56, .08);
    const easel = text(model, 'OPEN', -1.35, .63, 2.15, 1.05, .5, '#fff1cb', '#235743', { glow: true });
    const story = world.register(model, { ...info, id: site.id, status: '', followable: false,
        momentArea: momentArea(model, club ? 'nightowl' : 'edition', width, 4.78, 5.2) }, [width, 4.83, 5.2]);
    const surface = world.pickables[story.pickStart];
    // Keep the same hover volume even when the selectable wall recedes.
    const proxy = surface.clone();
    world.dynamic.add(proxy);
    const pad = box(world.dynamic, surface.material, x, floor, z - 2.6, width, .08, 5.2);
    pad.layers.set(1);
    pad.castShadow = pad.receiveShadow = false;
    pad.userData.storyId = site.id;
    world.pickables.push(pad);
    story.pickEnd++;
    world.envelopes.set(model, { p: model, w: width, h: 4.78, bottom: 0, centerZ: 0, d: 5.2,
        openings: [0], cutaway: true, walls: [] });
    const light = new THREE.PointLight(club ? '#ffba69' : '#ffd99b', 0, 11, 2);
    light.position.set(x, 4.14, z - 1.52);
    world.dynamic.add(light);
    const room = { model, closed, entrance, easel, surface, lit, backSign, outsideSign, light, id: site.id, x, z,
        site: site.id, width, height: 4.78, depth: 5.2, centerZ: 0, floor, outlets, glass, windowed: true,
        box: story.momentArea.box, proxy, pad, revealed: false, progress: 0 };
    // Shifts, lights and admissions follow the clock. Only an explicit
    // inspection or event visit can lift the building off its occupants.
    room.reveal = (flag, progress = flag ? 1 : 0) => {
        room.progress = THREE.MathUtils.clamp(progress, 0, 1);
        room.revealed = room.progress > 0;
        lift(room);
    };
    world.interiors.set(site.id, room);
    return room;
}

export function buildNightBlock(world, sites, helpers) {
    if (!sites.has('tavern')) return;
    courtyards(world, helpers);
    const club = room(world, sites.get('tavern'), helpers, {
        name: 'The Night Owl', kind: 'PIANO BAR',
        description: 'Pull up a stool or share a late supper. The pianist takes requests from nine until two, with just enough floor space for a couple to swing.'
    });
    const press = room(world, sites.get('press'), helpers, {
        name: 'Maplewood Daily News', kind: 'NEWSPAPER',
        description: 'Even before sunrise the morning papers are rolling off the press. Down at the newsstand a nickel buys the whole Saturday edition.'
    });
    world.nightBlock = { club, press };
    furnishClub(world, club);
    furnishPress(world, press);
    helpers.lamp(-14.44, 83.53);
    helpers.lamp(-.67, 83.82);
    helpers.lamp(12.36, 83.9);
    helpers.tree(world.statics, 13.5, 80.63, 4.51);
    helpers.flowerBed(world.statics, 13, 82.24, 1.59, .84);
    helpers.flowerBed(world.statics, -.68, 80.57, 1.08, 1.47);
}

function lift(room) {
    const p = room.progress;
    room.closed.visible = p < 1;
    room.closed.scale.set(1, Math.max(.0001, 1 - p), Math.max(.0001, 1 - p));
    room.closed.position.set(room.x, floor + 4.7 * p, room.z - 2.6 - 2.6 * p);
    room.entrance.pivot.visible = p === 0;
    for (const outlet of room.outlets) outlet.hidden = p > 0;
    room.surface.position.z = room.z - (p ? 5 : 2.6);
    room.surface.scale.z = p ? .35 : 5.2;
    room.surface.updateMatrixWorld(true);
}

function lighting(room, open, night, weather, working) {
    room.open = open;
    const light = open ? 1 : working ? .62 : 0;
    room.glass.emissiveIntensity = light * (.05 + night * .34);
    room.lit.emissiveIntensity = light * (.36 + night * 1.62);
    room.outsideSign.emissiveIntensity = .15;
    room.backSign.emissiveIntensity = open ? .1 + night * .58 : 0;
    room.easel.material.emissiveIntensity = open ? .18 + .24 * night : .08;
    room.light.intensity = light * ((weather === 'rain' ? 9 : 3.5) + night * 27);
}

export function updateNightBlock(world, snapshot, night) {
    updateInteriors(world);
    if (!world.nightBlock) return;
    const { club, press } = world.nightBlock;
    for (const room of [club, press]) {
        const shop = world.venues.get(room.id);
        const working = room === club && !shop?.open && snapshot.neighbors.some(n =>
            n.active && n.inside && n.interaction?.id === 'tavern/0');
        lighting(room, shop?.open, night, snapshot.weather, working);
    }
    const running = world.venues.get('press')?.open &&
        snapshot.neighbors.some(n => n.active && n.interaction?.kind === 'printing');
    updatePress(press, running, snapshot.elapsed);
    if (world.washLight) world.washLight.intensity = night * 13;
    const yard = world.storiesById.get('wash-yard');
    const count = snapshot.strays?.length;
    if (yard) yard.status = count ? count + (count === 1 ? ' visitor' : ' visitors') +
        (snapshot.weather === 'rain' ? ' · Under the laundry roof' : ' · Out after dark') : 'The night visitors arrive after ten';
}

function stool(room, station, height, upholstered = false) {
    const { x, z, yaw } = station;
    const stool = group(room, x, 0, z);
    stool.rotation.y = yaw;
    cylinder(stool, iron, 0, .085, 0, .3, .085);
    cylinder(stool, brass, 0, height / 2, 0, .063, height - .12);
    cylinder(stool, dark, 0, height - .137, 0, .31, .092);
    cylinder(stool, upholstered ? claret : oak, 0, height - .06, 0, .309, .128);
    if (upholstered) return;
    for (const side of [-1, 1]) cylinder(stool, dark, side * .245, height + .22, -.24, .03, .6);
    rounded(stool, oak, 0, height + .46, -.245, .61, .28, .07);
}

function furnishClub(world, club) {
    const p = club.model;
    const counter = group(p, -3.06, 0, -.57);
    rounded(counter, dark, 0, .62, 0, 4.68, 1.15, .68);
    rounded(counter, oak, 0, 1.22, 0, 4.96, .15, .95);
    for (let i = -2; i <= 2; i++) {
        box(counter, oak, i * .9, .62, .36, .78, .85, .05);
        box(counter, dark, i * .9, .62, .39, .6, .66, .045);
    }
    cylinder(counter, brass, 0, .31, .51, .038, 4.78, Math.PI / 2);
    for (const i of [-1, 1]) box(counter, brass, i * 2.26, .31, .41, .065, .065, .26);
    box(counter, brass, 0, 1.15, .462, 4.75, .048, .048);
    // Back bar, illuminated mirror, brass rails and amber bottle glass.
    const shelves = group(p, -3.07, 0, -2.13);
    rounded(shelves, dark, 0, 2.01, 0, 5.12, 2.69, .23);
    box(shelves, '#75958a', 0, 2.04, .126, 4.77, 2.35, .05);
    for (const x of [-2.3, -.84, .84, 2.3]) box(shelves, brass, x, 2.05, .19, .06, 2.28, .05);
    for (const y of [1.12, 2.09, 3.14]) {
        box(shelves, oak, 0, y, .19, 4.96, .102, .4);
        box(shelves, brass, 0, y, .405, 4.96, .044, .04);
        if (y > 3) continue;
        for (let i = -7; i <= 7; i++) {
            if ((Math.abs(i) === 3 || !i) && y < 2) continue;
            const x = i * .299;
            const h = .34 + .048 * ((i + 7) % 4);
            const bottle = [iron, '#41673f', '#bf6130', claret][(i + (y > 2 ? 11 : 8)) % 4];
            cylinder(shelves, bottle, x, y + .055 + h / 2, .233, .086, h);
            cylinder(shelves, trim, x, y + h * .56, .233, .089, h * .33);
            cylinder(shelves, bottle, x, y + h + .113, .233, .041, .155);
            cylinder(shelves, brass, x, y + h + .197, .233, .047, .038);
        }
    }
    for (let i = 0; i < 3; i++) {
        const x = -1.16 - i * .25;
        cylinder(p, brass, x, 1.5, -.49, .049, .45);
        cylinder(p, iron, x, 1.78, -.49, .042, .17);
        beam(p, brass, [x, 1.68, -.49], [x, 1.61, -.68], .032);
    }
    for (const x of [-4.73, -1.54, .12, 4.7]) {
        cylinder(p, brass, x, 3.1, -1.52, .022, .8);
        beam(p, brass, [x, 3.45, -2.28], [x, 3.45, -1.52], .031);
        mesh(p, 'cone', '#447167', x, 2.79, -1.52, .34, .3, .34);
        sphere(p, club.lit, x, 2.62, -1.52, .22, .127, .22);
    }
    for (const station of world.layout.tavern) {
        if (station.task === 'toast') stool(p, station, .77, true);
        if (station.task === 'supper') stool(p, station, .54);
    }
    for (const [x, z] of [[1.77, -1.12], [3.91, .98]]) {
        cylinder(p, iron, x, .108, z, .395, .134);
        cylinder(p, brass, x, .52, z, .077, .95);
        cylinder(p, dark, x, .96, z, .609, .1);
        cylinder(p, '#f1dbb5', x, 1.019, z, .604, .057);
        for (const s of [-1, 1]) {
            cylinder(p, linen, x + s * .31, 1.08, z, .211, .05);
            cylinder(p, '#b56d38', x + s * .31, 1.134, z, .155, .066);
            sphere(p, '#6d8d4b', x + s * .31, 1.163, z + s * .117, .078, .071, .058);
        }
        cylinder(p, enamel, x, 1.172, z - .26, .069, .258);
        cylinder(p, '#4a7044', x, 1.344, z - .26, .011, .23);
        sphere(p, claret, x, 1.47, z - .26, .087);
    }
    // Upright piano. Its actual keybed is at wrist level.
    const piano = group(p, 4.4, 0, -1.91);
    rounded(piano, dark, 0, .89, 0, 2.08, 1.77, .58);
    box(piano, oak, 0, 1.407, .313, 1.84, .56, .09);
    box(piano, dark, 0, 1.815, 0, 2.18, .073, .68);
    box(piano, dark, 0, .965, .41, 2.02, .14, .52);
    for (const i of [-1, 1]) cylinder(piano, dark, i * .92, .5, .48, .069, .96);
    for (let k = 0; k < 24; k++) {
        const x = (k - 11.5) * .078;
        box(piano, linen, x, 1.054, .52, .074, .068, .313);
        if (![2, 6].includes(k % 7) && k < 23) box(piano, '#261f20', x + .04, 1.103, .444, .042, .054, .194);
    }
    for (const dir of [-1, 1]) {
        const music = group(piano, dir * .203, 1.42, .395);
        music.rotation.y = -dir * .08;
        box(music, linen, 0, 0, 0, .405, .43, .017);
        for (let i = 0; i < 4; i++) box(music, dark, 0, .13 - .081 * i, .011, .3, .013, .004);
    }
    for (const dir of [-1, 1]) box(piano, dark, dir * .345, .315, 1, .081, .58, .41);
    rounded(piano, claret, 0, .57, 1, .987, .124, .45);
    // Dance floor inlay and the brass-framed notice beside the piano.
    box(p, oak, 1.56, .045, .98, 2.04, .028, 1.86);
    for (const s of [-1, 1]) {
        box(p, brass, 1.56 + s * .97, .062, .98, .03, .012, 1.77);
        box(p, brass, 1.56, .062, .98 + s * .87, 1.96, .012, .03);
    }
    box(p, brass, 1.56, .064, .98, .41, .008, .41, Math.PI / 4);
    box(p, brass, 1.88, 2.43, -2.2, 2.48, 1.58, .1);
    text(p, 'SWING NIGHT\n9 PM  •  2 AM', 1.88, 2.43, -2.128, 2.34, 1.45, linen, '#234840', { serif: true, glow: true });
}

function paper(parent, x, y, z, height = .06) {
    const bundle = group(parent, x, y, z);
    box(bundle, '#f2e6ca', 0, 0, 0, .75, height, .56);
    box(bundle, iron, 0, height / 2 + .008, -.185, .63, .01, .064);
    for (const col of [-1, 0, 1])
        for (let row = 0; row < 4; row++) box(bundle, '#857966', col * .22, height / 2 + .008, -.069 + row * .078, .18, .01, .023);
    if (height > .1) {
        for (let n = 1; n <= 3; n++) box(bundle, '#d9cbb0', 0, (n / 4 - .5) * height, 0, .754, .015, .573);
        box(bundle, dark, 0, 0, 0, .025, height + .048, .59);
        box(bundle, dark, 0, 0, 0, .783, height + .048, .025);
    }
    return bundle;
}

function furnishPress(world, press) {
    const p = press.model;
    // The feed runs left to right from a paper roll, through two toothed
    // cylinders and down a sloped delivery tray to the tying bench.
    const machine = group(p, -3.42, 0, -.98);
    rounded(machine, iron, 0, .34, 0, 3.1, .65, 1.87);
    rounded(machine, enamel, 0, .81, 0, 2.87, .33, 1.82);
    for (const s of [-1, 1]) {
        for (const x of [-.77, .41]) rounded(machine, iron, x, 1.48, s * .78, .26, 1.42, .22);
        rounded(machine, enamel, -.18, 2.13, s * .78, 1.54, .27, .24);
        box(machine, iron, 1.23, .64, s * .67, 1.3, .092, .14);
    }
    cylinder(machine, linen, -1.25, 1.76, 0, .44, 1.27).rotation.x = Math.PI / 2;
    cylinder(machine, dark, -1.25, 1.76, 0, .104, 1.33).rotation.x = Math.PI / 2;
    box(machine, linen, -.83, 1.515, 0, 1.19, .026, 1.04);
    box(machine, linen, .588, 1.381, 0, 1.067, .026, 1).rotation.z = -.234;
    press.drums = [];
    for (let index = 0; index < 2; index++) {
        const y = 1.24 + index * .55;
        const drum = group(world.dynamic, p.position.x - 3.57, floor + y, p.position.z - .98);
        cylinder(drum, '#34433f', 0, 0, 0, .258, 1.44).rotation.x = Math.PI / 2;
        cylinder(drum, brass, 0, 0, .93, .26, .117).rotation.x = Math.PI / 2;
        cylinder(drum, iron, 0, 0, 1.012, .108, .102).rotation.x = Math.PI / 2;
        for (let i = 0; i < 10; i++) {
            const a = i * Math.PI / 5;
            box(drum, brass, Math.cos(a) * .271, Math.sin(a) * .271, .93, .092, .068, .107).rotation.z = a;
        }
        for (const a of [0, Math.PI / 3, -Math.PI / 3]) box(drum, '#82a59a', 0, 0, 0, .54, .018, 1.35).rotation.z = a;
        press.drums.push(drum);
    }
    box(machine, enamel, 1.31, 1.03, 0, 1.33, .115, 1.31).rotation.z = -.267;
    press.sheet = paper(world.dynamic, 0, 0, 0, .025);
    for (const x of [-1.67, 3.94]) {
        const desk = group(p, x, 0, x < 0 ? .49 : .42);
        for (const s of [-1, 1]) box(desk, dark, s * .56, .5, 0, .13, .95, .62);
        box(desk, oak, 0, .95, 0, 1.47, .12, .69);
        paper(desk, .09, 1.12, 0, .205);
        cylinder(desk, '#c68a48', -.47, 1.127, 0, .113, .211);
    }
    for (const seat of world.layout.press) {
        if (seat.task !== 'typing') continue;
        const desk = group(p, seat.x, 0, seat.z + .72);
        desk.rotation.y = Math.PI;
        for (const s of [-1, 1]) box(desk, dark, s * .725, .49, 0, .16, .85, .84);
        rounded(desk, oak, 0, .89, 0, 1.731, .123, .86);
        rounded(desk, iron, 0, 1.046, .137, .644, .213, .44);
        cylinder(desk, '#20272a', 0, 1.26, .03, .083, .8, Math.PI / 2);
        box(desk, linen, 0, 1.41, .015, .465, .351, .021).rotation.x = -.23;
        for (const dx of [-.47, .47]) cylinder(desk, iron, dx, 1.26, .03, .053, .133, Math.PI / 2);
        for (let i = -3; i <= 3; i++) for (const z of [.16, .256]) cylinder(desk, trim, i * .08, 1.172, z, .03, .051);
        cylinder(desk, brass, -.59, 1.22, 0, .029, .56);
        rounded(desk, '#407754', -.59, 1.51, 0, .53, .191, .27);
        box(desk, press.lit, -.59, 1.44, .03, .46, .066, .21);
    }
    for (const station of world.layout.press) if (station.task === 'typing') stool(p, station, .54);
    const notice = group(p, 2.76, 2.71, -2.205);
    box(notice, dark, 0, 0, 0, 4.31, 1.2, .127);
    text(notice, 'SATURDAY   •   FIVE CENTS', 0, 0, .079, 4.21, .85, linen, '#284949', { serif: true, glow: true });
    rounded(p, dark, -2.06, 2.64, -2.19, 3.94, 1.29, .13);
    for (let i = -2; i <= 2; i++) {
        box(p, linen, -2.06 + i * .73, 2.65, -2.096, .667, 1.12, .018);
        for (let r = 0; r < 6; r++)
            box(p, iron, -2.06 + i * .73, 3.08 - r * .162, -2.078, .556, r === 0 ? .112 : .033, .01);
    }
    for (let i = 0; i < 3; i++) paper(p, 1.61, .21 + i * .355, .87, .343).rotation.y = i * .055;
}

function updatePress(press, running, elapsed) {
    const t = running ? elapsed : 0;
    press.drums[0].rotation.z = t * 3.6;
    press.drums[1].rotation.z = Math.PI / 10 - t * 3.6;
    const u = t % 1.82 / 1.82;
    press.sheet.visible = running;
    press.sheet.position.set(press.x - 2.62 + u * 1.02, floor + 1.326 - u * .33, press.z - 3.58 + u * .13);
    press.sheet.rotation.z = -.24 - .33 * u ** 3;
}
