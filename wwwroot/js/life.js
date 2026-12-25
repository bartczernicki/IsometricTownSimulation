import { updateRoster, interiorPose } from './indoor-life.js';
import { fireDepartment } from './fire-department.js';
import * as THREE from 'three';
import { box, rounded, sphere, cylinder, mesh, beam, material, contactShade, text, between, choose, palette } from './world.js';
import { createVehicleReflections } from './vehicle-reflections.js';
import { createRainEffects } from './rain-effects.js';
import { gust } from './wind.js';
import { createGpuRain, advanceRain } from './gpu-rain.js';
import { createActivityProps, setActivity, animateActivity, animateBall } from './activity-poses.js';
import { createPepper, createStrays } from './strays.js';
import { createGroundMarks } from './ground-marks.js';
import { fitWrecker, createRigging } from './wrecker.js';
import { fitPatrolWagon } from './police-wagon.js';
import { createVisitors, receivingPose } from './visitors.js';

const chrome = material('#c3d0c5', { metalness: .75, roughness: .22 });
const rubber = material('#283b34', { roughness: .92 });
const glass = material('#a1c1b8', { metalness: .4, roughness: .17 });
const headlight = material('#fff0b7', { emissive: '#ffdc85', emissiveIntensity: .15 });
const tailLight = material('#b3392d', { emissive: '#c63021', emissiveIntensity: .12 });
const darkHeadlamp = material('#92a69d', { roughness: .3, metalness: .5 });
const darkTailLamp = material('#682c2b', { roughness: .35 });
const carColors = ['#43695f', '#8e4f43', '#dab982', '#536c79', '#68877b', '#e1d2b1', '#654d46', '#97a899'];
const skinColors = ['#d6a077', '#be825b', '#dfb78d', '#a16c4d', '#e2b593', '#c18b64'];
const shirts = ['#f0dcb4', '#aebca5', '#9bb1b1', '#dfc391', '#d3b1a2'];
const coats = ['#425b52', '#6d7059', '#5c6975', '#8d7960', '#355265', '#796756'];
const skirts = ['#b86753', '#759289', '#c6986a', '#536d75', '#d4b07a'];
const skirtGeometry = new THREE.CylinderGeometry(.19, .35, .59, 12);
const umbrellaGeometry = new THREE.SphereGeometry(.68, 16, 8, 0, Math.PI * 2, 0, Math.PI / 2);

// These two finishes have immutable colors and identical shading within each
// family. Glass, lights, signs and clipped copies retain their own materials.
const carFinish = { roughness: .38, metalness: .18 };
const paintFamilies = new WeakMap();
function painted(color, finish) {
    const source = material(color, finish);
    paintFamilies.set(source, finish === carFinish ? 'enamel' : 'matte');
    return source;
}
function animatedPaintFamily(source) {
    const family = paintFamilies.get(source);
    if (!family || source.transparent || source.map || source.clippingPlanes || source.emissiveMap ||
        source.emissive.r || source.emissive.g || source.emissive.b) return null;
    const enamel = family === 'enamel';
    return source.roughness === (enamel ? carFinish.roughness : .78) &&
        source.metalness === (enamel ? carFinish.metalness : 0) ? family : null;
}

// These meshes move with their joint and never change their local transform.
// Mark only the rigid skin, trim and clothing. Keep the joints, articulated
// props, neck and skirt on the normal pose path, including during room visits.
const rigidParts = new WeakSet();
function bindRigidParts(parent) {
    for (const part of parent.children)
        if (part.isMesh && !part.children.length) rigidParts.add(part);
}

function wheel(parent, x, y, z, radius = .36) {
    const pivot = new THREE.Group(); pivot.position.set(x, y, z); parent.add(pivot);
    cylinder(pivot, rubber, 0, 0, 0, radius, .22, Math.PI / 2);
    cylinder(pivot, chrome, x > 0 ? .13 : -.13, 0, 0, radius * .58, .03, Math.PI / 2);
    cylinder(pivot, '#f0e0b7', x > 0 ? .15 : -.15, 0, 0, radius * .28, .04, Math.PI / 2);
    box(pivot, '#344b40', x > 0 ? .18 : -.18, 0, 0, .02, radius * .7, .07);
    bindRigidParts(pivot);
    return pivot;
}

// The driver normally sits behind opaque bodywork. Only the left sleeve,
// elbow and hand need to come through the window during a traffic delay.
function createDriverArm(group, coupe, sleeve, skin) {
    const arm = new THREE.Group(), elbow = new THREE.Group();
    arm.position.set(0, coupe ? 1.38 : 1.43, coupe ? -.38 : -.19);
    arm.visible = false;
    group.add(arm);
    rounded(arm, sleeve, -.21, 0, 0, .47, .16, .17);
    elbow.position.x = -.42;
    arm.add(elbow);
    rounded(elbow, sleeve, -.15, 0, 0, .36, .14, .15);
    rounded(elbow, '#f0e0b7', -.32, 0, 0, .06, .15, .16);
    rounded(elbow, skin, -.41, 0, 0, .18, .18, .17);
    sphere(elbow, skin, -.39, .07, .05, .066);
    bindRigidParts(arm);
    bindRigidParts(elbow);
    return { arm, elbow };
}

export function createVehicle(world, kind, id, scenery = false, owner = null, visit = null) {
    const group = new THREE.Group(); world.dynamic.add(group);
    const wheels = [], color = kind === 'taxi' ? '#dfb844' : kind === 'police' ? '#2d414b' : kind === 'fire' ? '#b74838' : kind === 'delivery' ? '#758b68' : carColors[id % carColors.length];
    const wrecker = !scenery && kind === 'delivery' && id === 3;
    const body = painted(wrecker ? '#a53c2c' : visit?.color ?? color, carFinish);
    if (kind === 'bicycle') {
        for (const z of [-.8, .8]) {
            const pivot = new THREE.Group(); pivot.position.set(0, .63, z); group.add(pivot);
            const tire = mesh(pivot, 'torus', rubber, 0, 0, 0, .57, .57, .57); tire.rotation.y = Math.PI / 2;
            const rim = mesh(pivot, 'torus', chrome, 0, 0, 0, .5, .5, .2); rim.rotation.y = Math.PI / 2;
            for (let a = 0; a < Math.PI; a += Math.PI / 5) { const spoke = box(pivot, chrome, 0, 0, 0, .025, .98, .018); spoke.rotation.x = a; }
            wheels.push(pivot);
        }
        for (const [a, b] of [[[0, .63, -.8], [0, 1.25, -.35]], [[0, 1.25, -.35], [0, .65, 0]], [[0, .65, 0], [0, .63, -.8]], [[0, 1.25, -.35], [0, 1.3, .65]], [[0, 1.3, .65], [0, .65, 0]], [[0, 1.3, .65], [0, .63, .8]]]) beam(group, '#7b4d43', a, b, .045);
        rounded(group, rubber, 0, 1.32, -.31, .35, .1, .35);
        beam(group, chrome, [0, 1.3, .65], [0, 1.58, .43], .04);
        beam(group, chrome, [-.34, 1.58, .43], [.34, 1.58, .43], .04);
        // The chain spans from the rear wheel to the rail only while locked.
        const lock = new THREE.Group(); lock.visible = false; group.add(lock);
        beam(lock, rubber, [0,.63,-.8], [-.63,.41,-.8], .025);
        beam(lock, rubber, [-.63,.41,-.8], [-1.23,.76,-.8], .025);
        rounded(lock, '#bd9452', -.63,.41,-.8, .11,.14,.09);
        const rider = createCharacter(world, { ...owner, id: owner?.id ?? 85 + id, role: 'cyclist' }, false);
        group.add(rider.group);
        rider.group.position.set(0, 1.37 - .75 * rider.group.scale.y, -.25);
        rider.torso.rotation.x = .43;
        rider.arms.forEach(a => a.rotation.x = -1.34);
        const crank = new THREE.Group(); group.add(crank); crank.position.set(0, .78, -.05);
        const pedals = [-1, 1].map(side => {
            const x = .14 * side;
            beam(crank, chrome, [x,0,0], [x,.16 * side,0], .024);
            return rounded(crank, rubber, x, .16 * side, 0, .15,.04,.17);
        });
        world.register(group, { id: `car-${id}`, name: owner ? `${owner.name}’s bicycle` : 'A Saturday bicycle', kind: 'VEHICLE',
            description: 'A steel frame, a leather saddle and a chain for locking up at the shared bicycle racks.', status: 'Pedaling around Maplewood', followable: true });
        return { group, wheels, kind, rider, crank, pedals, lock, radius: .57 };
    }
    const coupe = kind === 'sedan' && id % 3 === 1, patrol = kind === 'police';
    // Dynamic meshes are batched once by material. Switch the complete lens
    // set per vehicle without mutating the lit material shared with the train.
    const bulbs = new THREE.Group(), lenses = new THREE.Group();
    bulbs.visible = false;
    group.add(bulbs, lenses);
    const flatbed = visit && kind === 'delivery';
    const cabinZ = flatbed ? -.08 : coupe ? -.78 : -.57, cabinLength = flatbed ? 1.12 : coupe ? 1.52 : 2;
    rounded(group, body, 0, .78, 0, 1.9, .76, 4.1);
    const hood = new THREE.Group();
    hood.position.set(0, 1.2, .53);
    group.add(hood);
    rounded(hood, body, 0, .047, .74, 1.7, .16, 1.51);
    const motor = new THREE.Group();
    group.add(motor);
    motor.visible = false;
    box(motor, '#293232', 0, 1.16, 1.31, 1.5, .04, 1.23);
    rounded(motor, '#566a63', 0, 1.25, 1.29, .56, .18, .89);
    cylinder(motor, '#252c2a', 0, 1.39, 1.17, .27, .13);
    for (let i = 0; i < 4; i++) cylinder(motor, chrome, .37, 1.24, 1 + .17 * i, .052, .41, 1.35);
    if (!patrol) {
        rounded(group, body, 0, 1.17, cabinZ, coupe ? 1.57 : 1.68, coupe ? 1.08 : 1.2, cabinLength);
        rounded(group, body, 0, coupe ? 1.75 : 1.83, cabinZ, coupe ? 1.4 : 1.58, .22, flatbed ? 1.21 : coupe ? 1.25 : 1.73);
    }
    if (coupe) rounded(group, body, 0, 1.16, .23, 1.62, .27, .7);
    for (const side of [-1, 1]) {
        for (const z of [-1.3, 1.25]) {
            rounded(group, body, side * .83, .73, z, .48, .57, 1.25);
            wheels.push(wheel(group, side * .96, .39, z));
        }
        if (!patrol) box(group, glass, side * (coupe ? .80 : .86), coupe ? 1.43 : 1.49, cabinZ, .025, coupe ? .47 : .53, flatbed ? .94 : coupe ? 1.25 : 1.5);
        box(group, chrome, side * (coupe ? .82 : .88), 1.17, cabinZ, .06, .035, coupe ? 1.42 : 1.8);
        box(group, body, side * (coupe ? .83 : .9), 1.48, coupe ? -1.3 : -.58, .08, coupe ? .44 : .58, .09);
        box(group, chrome, side * .9, 1.06, coupe ? -.31 : -.65, .03, .04, .26);
        box(group, chrome, side * 1.1, .57, -.05, .22, .1, 1.45);
        sphere(group, body, side * .63, .9, 1.92, .28, .25, .18);
        sphere(lenses, darkHeadlamp, side * .62, .95, 2.065, .18, .17, .055);
        sphere(lenses, darkTailLamp, side * .65, .83, -2.08, .1, .11, .05);
        if (!scenery) {
            sphere(bulbs, headlight, side * .62, .95, 2.065, .18, .17, .055);
            sphere(bulbs, tailLight, side * .65, .83, -2.08, .1, .11, .05);
        }
        beam(group, chrome, [side * .87, 1.45, .13], [side * 1.1, 1.52, .15], .025);
        sphere(group, chrome, side * 1.11, 1.54, .15, .07, .05, .04);
    }
    if (!patrol) {
        const windshield = box(group, glass, 0, coupe ? 1.45 : 1.5, coupe ? .05 : .49, coupe ? 1.28 : 1.4, coupe ? .5 : .58, .055);
        windshield.rotation.x = coupe ? -.4 : -.29;
        const rear = box(group, glass, 0, coupe ? 1.43 : 1.52, flatbed ? -.65 : -1.53, coupe ? 1.1 : 1.3, coupe ? .4 : .48, .05);
        rear.rotation.x = coupe ? .48 : .27;
    }
    box(group, chrome, 0, coupe ? 1.45 : 1.49, coupe ? .12 : .55, .05, coupe ? .51 : .6, .055);
    rounded(group, chrome, 0, .58, 2.11, 1.98, .18, .16);
    rounded(group, chrome, 0, .57, -2.13, 1.98, .18, .15);
    rounded(group, '#36483e', 0, .91, 2.03, .95, .48, .07);
    for (let y = .74; y < 1.13; y += .075) box(group, chrome, 0, y, 2.08, .87, .026, .04);
    box(hood, chrome, 0, .125, .74, .028, .032, 1.44);
    sphere(hood, chrome, 0, .143, 1.17, .055, .11, .08);
    box(group, '#c8cbb0', 0, .4, 2.12, .45, .15, .03);
    const driverParts = [sphere(group, skinColors[(owner?.id ?? id) % skinColors.length], -.42, 1.47, .06, .14, .18, .14)];
    driverParts.push(cylinder(group, owner?.female ? '#64513e' : '#8d8066', -.42, 1.65, .06, owner?.female ? .15 : .2, .06));
    driverParts.push(sphere(group, owner?.female ? '#64513e' : '#8d8066', -.42, 1.7, .06, .14, .08, .15));
    if (kind === 'taxi') {
        rounded(group, '#e9d2a0', 0, 2.08, -.55, .6, .3, .35);
        box(group, '#384e42', 0, 2.12, -.35, .46, .1, .035);
        for (const side of [-1, 1]) for (let k = 0; k < 9; k++) box(group, k % 2 ? '#eee0b6' : '#30493f', side * .91, 1.05, -1.3 + k * .2, .02, .14, .2);
    }
    const wagon = patrol ? fitPatrolWagon(group, body, chrome, driverParts, skinColors) : null;
    const driverArm = scenery || visit ? null : createDriverArm(group, coupe,
        painted(patrol ? '#354d61' : coats[(owner?.id ?? id) % coats.length]), driverParts[0].material);
    if (flatbed) {
        box(group, body, 0, .85, -1.61, 1.87, .59, 2.02);
        box(group, '#9b734a', 0, 1.18, -1.65, 1.88, .12, 2.01);
        for (const side of [-1, 1]) {
            for (const z of [-.76, -2.52]) box(group, '#775538', .91 * side, 1.48, z, .07, .59, .09);
            box(group, '#c89c69', .91 * side, 1.35, -1.65, .08, .18, 1.96);
            text(group, visit.label, side * .97, 1.36, -1.65, 1.86, .36, '#fff1d1', visit.color, { serif: true }).rotation.y = side * Math.PI / 2;
        }
        box(group, '#b88b57', 0, 1.38, -2.59, 1.84, .34, .08);
    } else if (kind === 'delivery' || kind === 'fire') {
        rounded(group, body, 0, 1.1, -1.4, 2, 1, 2.3);
        box(group, '#806847', 0, 1.53, -1.6, 1.8, .13, 2);
        if (wrecker) fitWrecker(group);
        else if (kind === 'delivery') {
            for (const side of [-1, 1]) for (const y of [1.5, 1.8]) box(group, '#bfa272', side * .92, y, -1.55, .09, .17, 2.2);
            for (let i = 0; i < 5; i++) world.helpers.crate(group, (i % 2 - .5) * .75, 1.6 + Math.floor(i / 4) * .8, -1 - Math.floor(i / 2) * .7);
        } else {
            if (visit?.pump) {
                for (const side of [-1, 1]) {
                    box(group, '#3f4c48', side * 1.01, 1.13, -1.46, .06, .66, 1.87);
                    for (const z of [-2, -1.45, -.9]) {
                        cylinder(group, '#d3b573', side * 1.065, 1.24, z, .16, .085, Math.PI / 2);
                        cylinder(group, chrome, side * 1.1, 1.24, z, .12, .09, Math.PI / 2);
                        sphere(group, '#bb4633', side * 1.095, .98, z, .074);
                    }
                }
            } else {
                for (const side of [-1, 1]) box(group, chrome, side * .86, 2.2, -.9, .08, .08, 3.5);
                for (let k = 0; k < 10; k++) box(group, chrome, 0, 2.2, .6 - k * .3, 1.8, .07, .07);
            }
            for (let k = 0; k < 3; k++) { const hose = mesh(group, 'torus', '#b4a47d', 0, 1.95 + k * .08, -1.5, .68, .68, .4); hose.rotation.x = Math.PI / 2; }
            cylinder(group, '#b84937', .9, 1.37, -1.7, .16, 1); sphere(group, '#e1be72', -.7, 1.83, -.4, .17);
        }
    }
    const names = { taxi: 'Maplewood Yellow Cab', police: 'Maplewood police wagon', fire: 'Maplewood Engine No. 1', delivery: 'Parker’s delivery truck', sedan: ['A 1941 family sedan', 'A Sunday coupe', 'A well-loved 1938 sedan'][id % 3], bicycle: 'A Saturday bicycle' };
    const descriptions = { taxi: 'The meter is running, but the driver never rushes a conversation. The station and Zofia’s Diner are the busiest stops today.', police: 'The day and night shifts share this two-tone wagon. A red beacon marks calls from the station. Two passengers can ride behind the driver.', fire: 'Polished brass, wooden ladders, and a proud volunteer crew. Engine No. 1 is out for its Saturday equipment run.', delivery: 'Wooden crates of peaches and groceries make their way from the station to Main Street. Nothing arrives in plastic in 1946.', sedan: 'Rounded fenders, a split windshield, whitewall details, and a horizontal chrome grille. Fuel rationing is over; a family road trip is possible again.', bicycle: 'No engine required. A neighbor pedals between the park and the corner store.' };
    world.register(group, { id: visit ? `visitor-${id}` : scenery ? `parked-${id}` : `car-${id}`,
        name: visit?.name ?? (coupe ? 'A 1940 two-door coupe' : names[kind]), kind: scenery ? 'PARKED SCENERY' : 'VEHICLE',
        description: visit?.description ?? (coupe ? 'A shorter, two-door cabin, a long rounded hood, and a sloping rear window give this little coupe its jaunty profile. It is freshly polished for a Saturday drive.' : descriptions[kind]),
        status: scenery ? 'A parked diorama detail · no simulated driver' : 'On the road', followable: !scenery });
    if (wrecker) Object.assign(world.storiesById.get('car-3'), {
        name: 'Miller’s tow truck', description: 'A steel boom, a hand winch and a pair of chains bring stranded motorists’ cars back to the two repair bays at Miller’s.'
    });
    if (scenery) driverParts.forEach(part => { part.visible = false; });
    return { group, wheels, kind, radius: .36, hood, motor, driverParts, driverArm, bulbs, lenses, wagon };
}

// Bake the rigid parts of a face once in head space. Each resident still
// moves and scales the whole head, and hats and hair remain independent.
function faceTemplate(parts) {
    const shape = new THREE.BufferGeometry();
    const sphere = new THREE.SphereGeometry(1, 16, 12);
    for (const [name, attribute] of Object.entries(sphere.attributes))
        shape.setAttribute(name, new THREE.BufferAttribute(new Float32Array(attribute.array.length * parts.length), attribute.itemSize));
    const index = new Uint16Array(sphere.index.count * parts.length);
    parts.forEach(([x, y, z, sx, sy = sx, sz = sx], part) => {
        const transform = new THREE.Matrix4().makeScale(sx, sy, sz).setPosition(x, y, z);
        const piece = sphere.clone().applyMatrix4(transform);
        for (const [name, attribute] of Object.entries(piece.attributes))
            shape.attributes[name].array.set(attribute.array, part * attribute.array.length);
        const offset = part * sphere.attributes.position.count;
        for (let i = 0; i < sphere.index.count; i++)
            index[part * sphere.index.count + i] = offset + sphere.index.array[i];
    });
    return shape.setIndex(new THREE.BufferAttribute(index, 1));
}
const faceGeometry = faceTemplate([
    [0, 0, 0, .19, .235, .175], [0, -.025, .18, .047, .044, .063],
    [-.18, -.015, 0, .038, .065, .045], [.18, -.015, 0, .038, .065, .045]
]);
const eyeGeometry = faceTemplate([[-.067, .026, .158, .018], [.067, .026, .158, .018]]);

export function createCharacter(world, data, register = true) {
    const group = new THREE.Group(); if (register) world.dynamic.add(group);
    const id = data.id, role = data.role, female = data.female;
    const appearance = data.appearance, uniform = ['mechanic', 'officer', 'postal'].includes(role), dress = female && !uniform;
    const skin = painted(skinColors[id % skinColors.length]), shirt = painted(role === 'officer' || role === 'postal' ? '#627d8b' : shirts[id % shirts.length]);
    const coat = painted(role === 'firefighter' ? '#1d3546' : role === 'officer' ? '#354d61' : role === 'mechanic' ? '#637c79' : coats[id % coats.length]);
    const skirt = painted(skirts[id % skirts.length]); const hair = painted(['#66513e', '#473d31', '#aa8855', '#7a6047', '#bca78b'][appearance?.hair ?? id % 5]);
    const torso = new THREE.Group(); torso.position.y = .88; group.add(torso);
    // The skirt covers the hips. A jacket needs a lower hem to meet the
    // trouser legs while the player rocks to the beat.
    rounded(torso, female ? shirt : coat, 0, dress ? .25 : .16, 0, .43, dress ? .56 : .74, .27);
    torso.scale.x = [ .91, 1, 1.13, 1.24 ][appearance?.body ?? 1];
    if (appearance?.body === 3) rounded(torso, female ? shirt : coat, 0, .07, .02, .48, .32, .31);
    if (!female) {
        box(torso, shirt, 0, .28, .147, .21, .47, .025);
        box(torso, '#856c53', 0, .33, .166, .045, .34, .025);
        for (const s of [-1, 1]) { const lapel = box(torso, coat, s * .09, .33, .17, .07, .31, .035); lapel.rotation.z = s * .2; }
        if (id % 3 === 0 || role === 'mechanic') for (const s of [-1, 1]) box(torso, '#856e50', s * .13, .24, .166, .035, .49, .035);
        for (let k = 0; k < 3; k++) sphere(torso, '#d8c099', .04, .03 + k * .1, .17, .016);
    }
    let skirtMesh = null;
    if (dress) {
        skirtMesh = new THREE.Mesh(skirtGeometry, skirt); skirtMesh.position.y = .72; skirtMesh.castShadow = true; group.add(skirtMesh);
        box(torso, '#f2deba', 0, .49, .143, .15, .06, .02);
        if (id % 3 === 0) box(torso, '#e5d9b8', 0, -.03, .18, .28, .38, .04);
    }
    const legs = [], arms = [], shins = [], elbows = [];
    for (const s of [-1, 1]) {
        const leg = new THREE.Group(); leg.position.set(s * .12, .75, 0); group.add(leg);
        rounded(leg, dress ? skin : coat, 0, -.25, 0, .14, .48, .17);
        const shin = new THREE.Group(); shin.position.y = -.46; leg.add(shin);
        rounded(shin, dress ? skin : coat, 0, -.13, 0, .12, .3, .14);
        const footwear = appearance?.footwear ?? 0;
        rounded(shin, ['#493e31', '#303c38', '#796347', '#d4ceaf'][footwear], 0, -.3, .05, .17, .13, .28);
        box(shin, '#41473c', 0, -.36, .05, .18, .025, .29);
        if (footwear === 2) rounded(shin, '#796347', 0, -.2, 0, .145, .23, .17);
        if (footwear === 3 || appearance?.category === 'child') rounded(shin, '#e9dfbd', 0, -.17, 0, .125, .15, .145);
        if (footwear === 1) for (const y of [-.28, -.32]) box(shin, '#b9aa8b', 0, y, .194, .08, .018, .018);
        leg.scale.y = .94 + (appearance?.legs ?? 1) * .06;
        legs.push(leg); shins.push(shin);
        const arm = new THREE.Group(); arm.position.set(s * .27, .43, 0); torso.add(arm);
        rounded(arm, female ? shirt : coat, 0, -.18, 0, .14, .36, .16);
        const elbow = new THREE.Group(); elbow.position.y = -.35; arm.add(elbow);
        rounded(elbow, female ? skin : coat, 0, -.13, .015, .12, .28, .13);
        sphere(elbow, skin, 0, -.31, .02, .08, .09, .075);
        arms.push(arm); elbows.push(elbow);
    }
    const head = new THREE.Group(); head.position.y = 1.54; group.add(head);
    head.scale.set(...[[1, 1, 1], [.9, 1.13, .95], [1.13, .91, 1.06], [1.04, 1.06, .9]][appearance?.head ?? 0]);
    const neck = cylinder(group, skin, 0, 1.42, 0, .065, .17);
    const face = new THREE.Mesh(faceGeometry, skin), eyes = new THREE.Mesh(eyeGeometry, material('#394137'));
    face.castShadow = face.receiveShadow = eyes.castShadow = eyes.receiveShadow = true;
    head.add(face, eyes);
    sphere(head, hair, 0, .11, -.025, .194, .145, .175);
    if (female) sphere(head, hair, 0, -.045, -.16, .15, .13, .07);
    const hatStart = head.children.length;
    if (role === 'firefighter') {
        cylinder(head, '#a12e24', 0, .2, -.045, .31, .052);
        sphere(head, '#be3e2c', 0, .26, 0, .224, .15, .237);
        box(head, '#eeba4e', 0, .31, .227, .14, .16, .036);
        box(torso, '#e7bd59', 0, .1, 0, .45, .053, .32);
        for (const arm of arms) box(arm, '#e7bd59', 0, -.28, 0, .155, .06, .175);
    } else if (female) {
        if (id % 2) { cylinder(head, '#d4b883', 0, .2, 0, .29, .05); sphere(head, '#d4b883', 0, .27, 0, .2, .12, .19); box(head, '#7c6953', 0, .235, .19, .23, .035, .03); }
    } else {
        const hat = role === 'officer' || role === 'postal' ? '#354e61' : role === 'mechanic' ? '#747e64' : '#9a8b69';
        cylinder(head, hat, 0, .2, 0, .265, .045);
        rounded(head, hat, 0, .29, -.015, .35, .2, .33);
        box(head, '#5a5845', 0, .225, .163, .31, .04, .025);
        if (role === 'officer') sphere(head, '#dbc581', 0, .28, .18, .06, .075, .025);
    }
    for (const bone of [head, torso, ...arms, ...elbows, ...legs, ...shins]) bindRigidParts(bone);
    let prop = null, waterStream = null;
    if (role === 'newsboy') {
        arms[1].rotation.x = -1; arms[1].rotation.z = -.2;
        prop = new THREE.Group(); group.add(prop); prop.position.set(.35, 1.03, .43);
        text(prop, 'DAILY NEWS', 0, 0, 0, .58, .43, '#415446', '#e9dab8', { size: 43, serif: true });
        box(prop, '#ddd1ad', 0, -.24, -.03, .65, .15, .4);
        rounded(group, '#987b50', -.3, .72, 0, .28, .5, .23);
    }
    if (role === 'sweeper') {
        arms[1].rotation.x = -.6; prop = new THREE.Group(); group.add(prop); prop.position.set(.4, .8, .35);
        cylinder(prop, '#a89061', 0, 0, 0, .025, 1.6); rounded(prop, '#b99b5c', 0, -.75, 0, .32, .35, .16);
        for (let k = 0; k < 6; k++) box(prop, '#8d7745', -.14 + k * .055, -.86, .09, .016, .21, .02);
    }
    if (role === 'gardener') {
        arms[1].rotation.x = -.65; prop = new THREE.Group(); prop.position.set(.38, .73, .3); group.add(prop);
        cylinder(prop, '#81968a', 0, 0, 0, .19, .32);
        const handle = mesh(prop, 'torus', '#81968a', 0, .14, 0, .19, .23, .19); handle.rotation.y = Math.PI / 2;
        beam(prop, '#81968a', [.14, .03, 0], [.48, -.13, .05], .045);
        waterStream = new THREE.Group(); prop.add(waterStream);
        for (let k = 0; k < 5; k++) beam(waterStream, '#c2e3d4', [.48, -.13, .05], [.65 + k * .018, -.65, .05 + k * .035], .006);
    }
    if (role === 'postal') {
        rounded(group, '#a18a63', .3, .83, -.02, .27, .5, .25); beam(group, '#b0966d', [-.22, 1.28, .17], [.29, .87, .17], .022);
        prop = new THREE.Group(); prop.position.set(.28, .93, .3); group.add(prop);
        box(prop, '#f0e2be', 0, 0, 0, .29, .025, .2); box(prop, '#ae5b49', .095, .018, -.05, .045, .01, .045);
        prop.visible = false;
    }
    if (role === 'mechanic') { arms[0].rotation.x = -.8; arms[1].rotation.x = -.8; prop = box(group, chrome, -.3, .9, .5, .04, .05, .29); }
    if (role === 'cyclist') { legs.forEach((l, i) => { l.rotation.x = -1.2; shins[i].rotation.x = 1.2; }); torso.rotation.x = .04; group.position.y = -.15; }
    if (appearance) group.scale.set(appearance.width * appearance.height, appearance.height, appearance.width * appearance.height);
    else if (['hopscotch', 'chase', 'newsboy'].includes(role)) group.scale.setScalar(.78);
    const carried = new Map();
    for (const item of ['shopping-bag', 'bread', 'book', 'schoolbook', 'toolbox', 'newspaper']) {
        const held = new THREE.Group(); elbows[1].add(held); held.position.set(0, -.3, .13);
        if (item === 'shopping-bag' || item === 'bread') {
            rounded(held, '#b69360', 0, -.24, 0, .36, .4, .23);
            const handle = mesh(held, 'torus', '#917747', 0, -.01, 0, .12, .11, .05);
            handle.rotation.y = 0;
            if (item === 'bread') for (const x of [-.075, .075]) rounded(held, '#d8ad63', x, .04, 0, .11, .3, .12);
        } else if (item === 'newspaper') {
            box(held, '#eddfc2', 0, -.1, 0, .32, .42, .07);
            box(held, '#605b4d', 0, .043, .038, .27, .05, .008);
            box(held, '#a19276', 0, -.15, .038, .27, .225, .008);
        } else if (item === 'toolbox') {
            rounded(held, '#925844', 0, -.18, 0, .43, .26, .24);
            box(held, '#bea779', 0, -.04, 0, .2, .045, .035);
            box(held, '#bea779', 0, -.18, .13, .05, .07, .025);
        } else {
            rounded(held, item === 'book' ? '#6f8878' : '#a5664d', 0, -.1, 0, .3, .4, .08);
            box(held, '#e6dab9', 0, -.1, .046, .25, .36, .02);
            box(held, '#c8b38b', -.11, -.1, .057, .025, .34, .01);
        }
        held.visible = false; carried.set(item, held);
    }
    const umbrella = new THREE.Group(); umbrella.position.set(.23, 1.25, 0); group.add(umbrella);
    cylinder(umbrella, '#7c7458', 0, .5, 0, .018, 1.15);
    const canopy = new THREE.Mesh(umbrellaGeometry, material(choose(['#a76355', '#c5ad75', '#5c817b']), { side: THREE.DoubleSide }));
    canopy.position.y = .97; canopy.scale.y = .4; umbrella.add(canopy); umbrella.visible = false;
    if (register) world.register(group, {
        id: `person-${id}`, name: data.name, kind: 'NEIGHBOR',
        description: ({
            newsboy: `${data.name} is saving the newspaper money for a bicycle. “Extra, extra!” Every headline is worth a nickel.`,
            sweeper: `${data.name} sweeps a stretch of pavement, stops to chat with a passing neighbor, then starts on the next block.`,
            mechanic: `${data.name} can tell a tired engine by ear. The garage is busy with families getting ready for a summer drive.`,
            officer: `${data.name} knows the busy corners by heart. A raised hand gives the schoolchildren time to cross.`,
            gardener: `${data.name} tends the flower beds every Saturday. The marigolds get a drink before the heat of the afternoon.`,
            seated: 'A café table, two cups of coffee, and nowhere in particular to be. These are the small luxuries of a peaceful summer.',
            hopscotch: `${data.name} has a pocketful of chalk and one lucky pebble. The trick is to finish the hopscotch grid without stepping on a line.`,
            chase: 'The park is an entire country when you are eight. The rules of today’s game change whenever someone gets caught.',
            dogowner: `Pepper never passes the bakery without slowing down. ${data.name} pretends not to notice.`,
            postal: 'Three-cent stamps carry big news. The afternoon mail route visits the shops, the square, and a porch or two.'
        })[role] || 'A neighbor with a Saturday to spend. A stroll through the square, a stop at the shops, and perhaps a conversation along the way.',
        status: 'Enjoying the afternoon', followable: true
    });
    return { group, legs, shins, arms, elbows, torso, neck, head, hat: head.children.slice(hatStart), dress: skirtMesh, prop, waterStream, umbrella, carried, role, id };
}

function createTrain(world) {
    const group = new THREE.Group(); world.dynamic.add(group);
    const wheels = [], dark = material('#344a42', { metalness: .3, roughness: .55 });
    box(group, '#32493f', 0, .75, 0, 10.2, .4, 2.2);
    const boiler = cylinder(group, dark, 1.5, 1.75, 0, .94, 5.7); boiler.rotation.z = Math.PI / 2;
    for (const x of [-.8, .4, 2, 3.6]) { const band = mesh(group, 'torus', '#ab9c72', x, 1.75, 0, .94, .94, .5); band.rotation.y = Math.PI / 2; }
    cylinder(group, '#344a42', 3.7, 3.1, 0, .24, 1.3);
    cylinder(group, '#6b7160', 3.7, 3.8, 0, .4, .16);
    cylinder(group, '#bca670', 1.2, 2.92, 0, .33, .65);
    sphere(group, '#c7b271', .1, 2.85, 0, .22, .26, .22);
    rounded(group, '#496456', -3, 2.3, 0, 2.1, 2.8, 2.3);
    rounded(group, '#6b7967', -3, 3.78, 0, 2.7, .25, 2.8);
    for (const side of [-1, 1]) {
        box(group, glass, -2.8, 2.8, side * 1.17, 1.1, 1.1, .02);
        for (const x of [-2, -.5, 1, 2.5]) {
            const w = new THREE.Group(); w.position.set(x, .77, side * 1.13); group.add(w);
            cylinder(w, '#354e41', 0, 0, 0, .72, .18); w.children[0].rotation.x = Math.PI / 2;
            const rim = mesh(w, 'torus', '#a79e77', 0, 0, side * .12, .65, .65, .4);
            for (let a = 0; a < Math.PI; a += Math.PI / 4) { const spoke = box(w, '#a79e77', 0, 0, side * .15, .1, 1.2, .045); spoke.rotation.z = a; }
            wheels.push(w);
        }
        box(group, '#b7aa7a', .2, .85, side * 1.3, 5, .12, .12);
    }
    const lamp = cylinder(group, headlight, 4.48, 2.1, 0, .22, .12, Math.PI / 2);
    for (let k = 0; k < 7; k++) beam(group, '#b69a61', [4.9, .55, -.9 + k * .3], [5.8, .35, -.9 + k * .3], .065);
    for (let car = 0; car < 3; car++) {
        const x = -10 - car * 8.4;
        rounded(group, car === 0 ? '#426255' : '#8b5f43', x, 1.9, 0, 7.7, 2.7, 2.5);
        rounded(group, '#5f7060', x, 3.4, 0, 8, .3, 2.8);
        box(group, '#a98e5d', x, 1, 0, 7.9, .14, 2.6);
        for (const side of [-1, 1]) {
            // Half-drawn blinds pick out individual compartments at night.
            const wood = '#473d2e';
            for (const y of [1.44, 2.85]) box(group, wood, x, y, side * 1.272, 7.68, .092, .13);
            for (let k = 0; k < 5; k++) {
                const wx = x - 2.9 + k * 1.45;
                const blind = [.24, .84, .17, .53, .33][(k + car * 3) % 5];
                box(group, glass, wx, 2.15, side * 1.28, 1.02, 1.3, .035);
                box(group, '#b98853', wx, 2.8 - blind / 2, side * 1.304, 1.026, blind, .024);
                for (const y of [2.8 - blind, 1.935]) box(group, wood, wx, y, side * 1.323, 1.042, .04, .029);
            }
        }
        for (const xx of [x - 2.5, x + 2.5]) for (const side of [-1, 1]) { const w = cylinder(group, rubber, xx, .57, side, .4, .16); w.rotation.x = Math.PI / 2; }
    }
    const bounds = [new THREE.Plane(new THREE.Vector3(1, 0, 0), 56), new THREE.Plane(new THREE.Vector3(-1, 0, 0), 56)];
    const clipped = new Map();
    group.traverse(object => {
        if (!object.isMesh) return;
        if (!clipped.has(object.material)) { const copy = object.material.clone(); copy.clippingPlanes = bounds; copy.clipShadows = true; clipped.set(object.material, copy); }
        object.material = clipped.get(object.material);
    });
    world.register(group, { id: 'train', name: 'The 3:15 from Chicago', kind: 'RAILWAY', description: 'A coal-fired steam locomotive pulls three varnished coaches into Maplewood. Mailbags, peaches, and a few long-awaited reunions are aboard.', status: 'Steam service · Maplewood line', followable: true });
    const windows = clipped.get(glass);
    windows.emissive.set('#ffc772');
    windows.emissiveIntensity = 0;
    return { group, wheels, steam: new THREE.Vector3(), bounds, windows, lamp, progress: 0 };
}

const lerp = THREE.MathUtils.lerp;
const angleDelta = (to, from) => Math.atan2(Math.sin(to - from), Math.cos(to - from));
const offsetPoses = new Set(['asleep', 'impact', 'fight', 'knockout', 'recovering', 'standingback',
    'collapse', 'passedout', 'sittingup']);

function movementTarget(actor, pose, reset) {
    const group = actor.group;
    (actor.target ??= new THREE.Vector3()).set(pose.x, pose.interaction?.height ?? .43, pose.z);
    actor.yaw = pose.yaw;
    actor.revision = pose.revision;
    actor.initialized = true;
    if (reset) {
        group.position.copy(actor.target);
        group.rotation.y = pose.yaw;
    }
    (actor.from ??= new THREE.Vector3()).copy(group.position);
    actor.fromYaw = group.rotation.y;
    actor.turn = angleDelta(pose.yaw, actor.fromYaw);
}

// Couple the pedals to wheel travel, including at red lights. Solve each
// knee against its opposite pedal using this resident's actual leg length.
function pedalBicycle(bike) {
    const { rider, crank, pedals } = bike;
    const phase = crank.rotation.x = bike.wheels[0].rotation.x * .46;
    for (let k = 0; k < 2; k++) {
        const pedal = pedals[k];
        pedal.rotation.x = -phase;
        const down = 1.37 - (crank.position.y + pedal.position.y * Math.cos(phase) + .09);
        const forward = crank.position.z + pedal.position.y * Math.sin(phase) + .2;
        const scale = rider.group.scale.y * rider.legs[k].scale.y;
        const upper = .46 * scale, lower = .3 * scale;
        const knee = Math.acos(Math.max(-1, Math.min(1,
            (down * down + forward * forward - upper * upper - lower * lower) / (2 * upper * lower))));
        rider.legs[k].rotation.x = -Math.atan2(forward, down) -
            Math.atan2(lower * Math.sin(knee), upper + lower * Math.cos(knee));
        rider.shins[k].rotation.x = knee;
    }
}

// One 1.5-second gesture per sustained stop. Use simulation time so pausing
// holds the arm in place and the shake follows the selected clock speed.
function shakeFist(car, age) {
    const reach = THREE.MathUtils.smoothstep(Math.min(age, 1.5 - age), 0, .33);
    const shake = Math.sin((age - .33) * Math.PI * 7) * reach;
    if (car.rider) {
        // The right hand stays on the handlebars and the pedals stay coupled to travel.
        car.rider.arms[0].rotation.z = -1.18 * reach;
        car.rider.elbows[0].rotation.x = -1.56 * reach + .4 * shake;
    } else {
        const { arm, elbow } = car.driverArm;
        arm.visible = reach > 0;
        arm.position.x = -.72 * reach;
        elbow.rotation.z = -1.14 * reach + .34 * shake;
        elbow.rotation.y = .35 * shake;
    }
}

function interpolateMovement(actor, blend) {
    actor.group.position.lerpVectors(actor.from, actor.target, blend);
    const yaw = actor.fromYaw + actor.turn * blend;
    if (actor.group.rotation.y !== yaw) actor.group.rotation.y = yaw;
}

// Compute a visible resident's target once per snapshot, on first use.
// Reuse it while interpolating every frame. Keeping this work here leaves
// the helper queues free for crowd counts that the simulation must await.
function localPose(person) {
    const { phase, walking } = person;
    const run = person.state === 'Running across';
    const cycle = phase * (run ? 8.7 : person.role === 'chase' ? 8 : 5.5);
    const pose = person.localPose ??= {};
    for (let k = 0; k < 2; k++) {
        const stride = walking ? Math.sin(cycle + k * Math.PI) : 0;
        pose[k ? 'leg1' : 'leg0'] = walking ? stride * (run ? .86 : .5) : person.state === 'hopscotch' ?
            Math.sin(phase * 3 + k) * .55 : Math.sin(phase * .6 + k) * .015;
        pose[k ? 'arm1' : 'arm0'] = walking ? -stride * (run ? .81 : .4) : -.08 + Math.sin(phase * .7 + k) * .06;
    }
    pose.torsoY = .88 + (walking ? Math.abs(Math.sin(cycle)) * (run ? .094 : .035) : Math.sin(phase * 1.5) * .008);
    pose.headY = Math.sin(phase * .6) * .16;
    pose.headZ = Math.sin(phase * .4) * .025;
    return pose;
}

function startGesture(person, pose, reset) {
    const from = person.fromPose ??= {};
    from.leg0 = person.legs[0].rotation.x; from.leg1 = person.legs[1].rotation.x;
    from.arm0 = person.arms[0].rotation.x; from.arm1 = person.arms[1].rotation.x;
    from.torsoY = person.torso.position.y;
    from.headY = person.head.rotation.y; from.headZ = person.head.rotation.z;
    person.resetPose = reset;
    person.fromPhase = reset ? pose.phase : person.displayPhase;
    person.fromProgress = reset || person.state !== pose.state ? pose.actionProgress : person.displayProgress;
    person.phase = pose.phase; person.walking = pose.walking; person.state = pose.state;
    person.actionProgress = pose.actionProgress; person.targetPose = null;
    // These role and state checks are constant for the entire snapshot.
    // Keep the gesture phase and its smooth transition on the frame clock.
    person.selling = person.role === 'newsboy' && !pose.walking && /news|selling/i.test(pose.state);
    person.directing = person.role === 'officer' && !pose.walking && /directing|work/i.test(pose.state);
    person.hopping = person.role === 'hopscotch' && !pose.walking && /hopscotch|playing/i.test(pose.state);
}

// At night the sun's shadow pass is off. One batch of soft contact
// shadows grounds the people on the street, train platform and dance floor.
function createFootShadows(world, people) {
    const plane = new THREE.PlaneGeometry(1, 1).rotateX(-Math.PI / 2);
    const shadows = new THREE.InstancedMesh(plane, contactShade(.43), people.length);
    shadows.frustumCulled = false;
    shadows.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    shadows.raycast = () => {};
    world.dynamic.add(shadows);
    const matrix = new THREE.Matrix4();
    return night => {
        let count = 0;
        for (const actor of people) {
            if (!actor.group.visible) continue;
            const { x, y, z } = actor.group.position;
            const pose = actor.interaction;
            const room = pose?.id.startsWith('studio/') || pose?.id.startsWith('tavern/') || pose?.id.startsWith('press/');
            if (!room && night < .04) continue;
            const area = actor.group.scale.x * (room ? 1.14 : 1);
            const deck = x >= -44 && x <= -22 && z < -46.4 && z >= -48.6;
            const ground = actor.indoor ? actor.indoor.floor + .016 : deck ? .864 : room ? (pose.kind === 'swingdance' ? .506 : .472) :
                pose?.kind === 'balcony' ? y + .018 : .446;
            shadows.setMatrixAt(count++, matrix.makeScale(area, 1, area * .81).setPosition(x, ground, z));
        }
        shadows.count = count;
        shadows.visible = count !== 0;
        if (!count) return;
        shadows.material.opacity = .3 + night * .19;
        shadows.instanceMatrix.clearUpdateRanges();
        shadows.instanceMatrix.addUpdateRange(0, count * 16);
        shadows.instanceMatrix.needsUpdate = true;
    };
}

export function createLife(world, snapshot, gpuStatusChanged = () => {}) {
    const cars = snapshot.cars.map(pose => createVehicle(world, pose.kind, pose.id, false, snapshot.neighbors[pose.ownerId]));
    const people = snapshot.neighbors.map(pose => createCharacter(world, pose));
    const { bandstand, bandstandRadius } = world.layout;
    const visitors = createVisitors(world, snapshot.cars.length, createVehicle, createCharacter);
    const rigging = createRigging(world, cars);
    const strays = createStrays(world);
    const groundMarks = createGroundMarks(world);
    const brigade = world.bayDoors && fireDepartment(world, createVehicle, createCharacter);
    const props = createActivityProps(world);
    const footShadows = createFootShadows(world, people);
    const players = [null, null];
    const ball = world.catchBall = sphere(world.dynamic, '#dd5d32', 0, 0, 0, .11);
    ball.visible = false;
    const counts = Object.fromEntries(Object.keys(props).map(kind => [kind, 0]));
    const train = createTrain(world);
    const reflections = createVehicleReflections(world, [...cars, ...visitors.fleet, ...(brigade?.trucks ?? [])], train);
    const parked = [];
    for (const { id, x, z, yaw } of snapshot.layout.sceneryCars ?? []) {
        const car = createVehicle(world, 'sedan', id, true); car.group.position.set(x, .43, z); car.group.rotation.y = yaw;
        parked.push(car);
    }
    const pepper = createPepper(world), dog = pepper.dog.group;
    const birds = [];
    for (let i = 0; i < 12; i++) {
        const bird = new THREE.Group(); world.dynamic.add(bird);
        sphere(bird, '#ded9bc', 0, 0, 0, .16, .12, .25);
        sphere(bird, '#c1c2a6', 0, .04, .23, .09);
        for (const side of [-1, 1]) { cylinder(bird, '#9a8052', side * .06, -.15, .03, .009, .065); box(bird, '#9a8052', side * .06, -.185, .06, .025, .015, .09); }
        const wings = [];
        for (const s of [-1, 1]) { const wing = box(bird, '#b0b8a1', s * .25, .015, 0, .45, .035, .17); wings.push(wing); }
        const perches = [[-33, 13.76, 32], [-2, 11.36, -31], [-33, 11.16, 0], [10, 6.46, 32]];
        birds.push({ group: bird, wings, phase: i * 1.6, radius: between(13, 40), roof: i % 3 === 0, perch: new THREE.Vector3(...perches[Math.floor(i / 3) % perches.length]), period: 50 + i * 1.5 });
    }
    const emitters = world.smokeSources.map(s => ({ ...s, phase: between(0, 5) }));
    const smoke = new THREE.InstancedMesh(new THREE.SphereGeometry(1, 8, 6), material('#e5dfc8', { transparent: true, opacity: .24, depthWrite: false }), (emitters.length + 1) * 8 + cars.length * 9);
    smoke.castShadow = false; smoke.receiveShadow = false; smoke.frustumCulled = false; world.dynamic.add(smoke);
    const exhaust = new THREE.InstancedMesh(new THREE.SphereGeometry(1, 6, 4), material('#b5b9a9', { transparent: true, opacity: .2, depthWrite: false }), cars.length * 3); exhaust.frustumCulled = false; world.dynamic.add(exhaust);
    const sparkles = new THREE.InstancedMesh(new THREE.SphereGeometry(.055, 4, 3), material('#edf7df', { emissive: '#d2edda', emissiveIntensity: .45 }), 96); sparkles.frustumCulled = false; world.dynamic.add(sparkles);
    const droplets = new THREE.InstancedMesh(new THREE.SphereGeometry(.025, 5, 4), material('#d1ecdc', { transparent: true, opacity: .75, emissive: '#bddcca', emissiveIntensity: .15 }), 12); droplets.frustumCulled = false; world.dynamic.add(droplets);
    const rainCount = 1800, rainPoints = new Float32Array(rainCount * 6);
    for (let i = 0; i < rainCount; i++) { const x = between(-57, 57), y = between(0, 30), z = world.layout.centerZ + between(-world.layout.depth / 2, world.layout.depth / 2); rainPoints.set([x, y, z, x + .16, y + .9, z + .08], i * 6); }
    const rainGeo = new THREE.BufferGeometry(); rainGeo.setAttribute('position', new THREE.BufferAttribute(rainPoints, 3));
    const rain = new THREE.LineSegments(rainGeo, new THREE.LineBasicMaterial({ color: '#dbebe1', transparent: true, opacity: .35, depthWrite: false })); rain.visible = false; rain.frustumCulled = false; world.dynamic.add(rain);
    const wet = createRainEffects(world, cars);
    const { puddles, spray, ripples } = wet;
    const dummy = new THREE.Object3D(), offset = new THREE.Vector3(), up = new THREE.Vector3(0, 1, 0);
    const fountainOrigin = new THREE.Vector3(2, .45, 1.5);
    emitters.push({ position: train.steam, phase: 0, kind: 'train' });
    for (const particles of [smoke, exhaust, sparkles, droplets]) particles.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    rainGeo.attributes.position.setUsage(THREE.DynamicDrawUsage);
    const life = { cars, visitors, brigade, people, parked, train, reflections, dog, birds, rain, puddles, spray, ripples, droplets, exhaust, sparkles, smoke, groundMarks, headlight, tailLight, snapshot, interpolation: 1, elapsed: snapshot.elapsed,
        gpu: { status: 'idle', dispatches: 0 } };
    // Keep stars and sleeping signs legible when circling a paused scene.
    const headSigns = [...props.knockout, ...props.passedout];
    life.faceStars = camera => {
        let visible = false;
        for (const orbit of headSigns) {
            if (!orbit.visible) continue;
            visible = true;
            for (const star of orbit.children) {
                star.quaternion.copy(camera.quaternion);
                star.rotateZ(star.spin);
            }
        }
        return visible;
    };
    let gpuRain = null, disposed = false;
    function cpuRain(delta) {
        advanceRain(rainPoints, delta);
        rainGeo.attributes.position.needsUpdate = true;
    }
    gpuStatusChanged('Rain acceleration will be tested during the first shower.');
    async function selectRainBackend() {
        life.gpu.status = 'checking';
        try {
            const accelerator = await createGpuRain(rainPoints, () => {
                rainGeo.attributes.position.needsUpdate = true;
            }, (reason, remaining) => {
                if (disposed) return;
                gpuRain = null; life.gpu.status = 'failed'; life.gpu.error = reason;
                if (remaining > 0) cpuRain(remaining);
                gpuStatusChanged('The GPU connection was lost. Rain is running on the CPU.');
            });
            if (disposed) { accelerator.dispose(); return; }
            life.gpu = accelerator.status;
            if (life.gpu.status === 'ready') {
                gpuRain = accelerator;
                gpuStatusChanged('WebGPU is animating the rain.');
            } else if (life.gpu.status === 'cpu') {
                gpuStatusChanged('Rain runs as fast or faster on the CPU here.');
            }
        } catch (error) {
            if (disposed) return;
            life.gpu.status = 'unavailable'; life.gpu.error = error?.message ?? String(error);
            gpuStatusChanged('WebGPU is unavailable. Rain is running on the CPU.');
        }
    }
    life.dispose = () => { disposed = true; gpuRain?.dispose(); };

    let fromTime = snapshot.elapsed, duration = 0, lastRendered = null;
    let snapshotChanged = true, particleTime = NaN;
    const trainStory = world.storiesById.get('train');
    life.applySnapshot = value => {
        snapshotChanged = true;
        const mail = value.time >= 22 || value.time < 6;
        trainStory.name = mail ? 'The night mail from Chicago' : 'The 3:15 from Chicago';
        trainStory.status = value.train?.state === 'AtPlatform' ? (mail ? 'Mail stop at Maplewood' : 'At the platform') :
            value.train?.state === 'Departing' ? 'Leaving Maplewood' : 'Approaching the station';
        // Interpolate from the displayed state, so a slightly early response
        // cannot jump ahead. Never extrapolate beyond a committed snapshot.
        const interval = (value.elapsed - life.snapshot.elapsed) / value.speed;
        duration = !value.paused && !life.snapshot.paused && interval > 0 && interval <= .35 + 1e-6 ? interval : 0;
        fromTime = duration ? life.elapsed : value.elapsed;
        life.interpolation = duration ? 0 : 1;
        train.fromX = train.group.position.x;
        train.reset = !duration || !lastRendered || !train.group.visible ||
            (value.train && (!value.train.visible || Math.abs(value.train.x - train.fromX) > 12));
        life.snapshot = value;
        visitors.apply(value.visitors, duration, movementTarget);
        strays.apply(value.strays, duration, movementTarget);
        groundMarks.apply(value.groundMarks);
        brigade?.apply(value.fire, movementTarget);
        pepper.apply(value.pepper, duration, movementTarget);
        world.concert = value.moments?.some(m => m.kind === 'concert');
        if (world.venues) for (const site of world.venues.values())
            for (const board of site.boards) board.rotation.set(0, 0, 0);
        value.cars.forEach((pose, i) => {
            const car = cars[i];
            const reset = !duration || !car.initialized || !car.active || car.revision !== pose.revision;
            // Keep the latch across pause/resume and changing signal phases.
            // Only movement or a change of trip can start another gesture.
            const stopped = pose.active && pose.driving && !pose.broken && pose.occupants?.length && Math.abs(pose.velocity) < .2;
            if (!stopped || car.revision !== pose.revision || interval < 0) {
                if (car.shakeAt != null) shakeFist(car, 0);
                car.shakeAt = null;
            }
            if (stopped && pose.frustrated) car.shakeAt ??= value.elapsed;
            movementTarget(car, pose, reset);
            car.velocity = pose.velocity; car.active = pose.active;
            car.driving = pose.driving && !pose.broken;
            car.wagon?.load(pose);
            car.broken = pose.broken;
            const job = pose.broken && value.repairs?.find(r => r.vehicleId === pose.id);
            car.smoking = pose.broken && (!job || job.phase === 'Inspect' || job.phase === 'Waiting' || job.phase === 'Responding');
            car.hoodTarget = job?.phase === 'Repair' ? 1 : pose.hood ?? 0;
            if (reset) car.hoodPosition = car.hoodTarget;
            car.fromHood = car.hoodPosition;
            car.group.visible = pose.active;
            if (pose.occupants) {
                car.driverParts?.forEach(part => { part.visible = pose.occupants.length > 0; });
                if (car.rider) {
                    car.rider.group.visible = pose.occupants.includes(pose.ownerId);
                    car.lock.visible = !car.rider.group.visible;
                }
            }
            const story = world.storiesById.get(`car-${pose.id}`); if (story) story.status = pose.status;
        });
        for (const kind in props) {
            for (let i = 0; i < counts[kind]; i++) props[kind][i].visible = false;
            counts[kind] = 0;
        }
        players.fill(null);
        ball.visible = false;
        if (world.swing) {
            world.swing.rotation.x = 0;
            for (const pile of world.playground.piles) pile.visible = false;
        }
        updateRoster(world, value);
        value.neighbors.forEach((pose, i) => {
            const person = people[i];
            const visit = world.visits?.get(i);
            // The diner and Bijou are visible through real window openings.
            // Keep a single actor in the room throughout the facade lift.
            person.indoor = visit?.slot && (visit.room.windowed || visit.id === world.revealed) ? visit.room : null;
            const supplier = visitors.receivers.get(i);
            if (supplier) pose = receivingPose(supplier, pose, person.indoor ? visit : null, interiorPose);
            else if (person.indoor) pose = interiorPose(visit, pose);
            const offset = offsetPoses.has(pose.interaction?.kind);
            const offsetChange = offsetPoses.has(person.interaction?.kind) !== offset;
            if (offsetChange || offset) person.group.rotation.set(0, pose.yaw, 0);
            const reset = offsetChange || !duration || !person.initialized || !person.group.visible || person.revision !== pose.revision || person.vehicleId !== pose.vehicleId;
            // Never carry a heel pivot or a lunge over to the next step.
            movementTarget(person, pose, reset || offset);
            startGesture(person, pose, reset || person.displayPhase === undefined);
            setActivity(person, pose, reset, props, counts);
            person.vehicleId = pose.vehicleId;
            person.populationActive = pose.active;
            if (pose.interaction?.kind === 'catch') players[Number(pose.interaction.id.at(-1))] = person;
            person.carriedItem = pose.carriedItem;
            for (const [item, object] of person.carried) object.visible = (!person.engaged || item === 'schoolbook' && pose.interaction?.kind === 'wave') &&
                !(item === 'newspaper' && person.role === 'newsboy') && pose.carriedItem === item;
            person.group.visible = pose.active && pose.vehicleId == null && pose.interaction?.kind !== 'awaitingExit' &&
                (!pose.inside || !!person.indoor ||
                pose.interaction?.kind === 'balcony' || (pose.activity === 'tavern' || pose.activity === 'press' || pose.activity === 'studio') && !!pose.interaction);
            person.umbrella.visible = !pose.inside && !person.engaged && value.weather === 'rain' && !['mechanic', 'sweeper'].includes(person.role);
            const story = world.storiesById.get(`person-${pose.id}`); if (story) { story.status = pose.state; story.name = pose.name; }
        });
        rain.visible = value.weather === 'rain';
        wet.visible(rain.visible);
    };
    life.applySnapshot(snapshot);
    life.animate = (dt, wallTime, night, reduced = false, reduceMotion = false) => {
        const data = life.snapshot;
        if (data.paused && !snapshotChanged) return;
        const previousBlend = life.interpolation;
        lastRendered = data;
        const blend = life.interpolation = duration ? Math.min(1, life.interpolation + dt / duration) : 1;
        const t = lerp(fromTime, data.elapsed, blend);
        const drift = data.weather === 'windy' ? 1.7 + 3.2 * gust(t) : 0;
        const motionDelta = duration ? Math.max(0, t - life.elapsed) : 0;
        // Animation uses interpolated time. Skip repeated samples only after
        // movement settles. A same-time edit can still move or hide an emitter.
        const clockChanged = particleTime !== t;
        const emittersChanged = clockChanged || snapshotChanged || previousBlend !== blend;
        particleTime = t;
        snapshotChanged = false;
        life.elapsed = t;
        strays.animate(t, blend, interpolateMovement);
        brigade?.animate(t, motionDelta, blend, interpolateMovement, reduced || reduceMotion);
        const smoothing = data.paused ? 1 : 1 - Math.exp(-dt * 16);
        let exhaustCount = 0;
        cars.forEach((car, i) => {
            if (!car.active) return;
            interpolateMovement(car, blend);
            if (car.shakeAt != null) shakeFist(car, reduceMotion ? 0 : t - car.shakeAt);
            if (motionDelta && car.velocity) {
                const roll = car.velocity * motionDelta / car.radius;
                for (const wheel of car.wheels) wheel.rotation.x += roll;
            }
            if (car.rider) {
                if (car.rider.group.visible) pedalBicycle(car);
                return;
            }
            car.bulbs.visible = car.driving && night > .1;
            car.lenses.visible = !car.bulbs.visible;
            car.wagon?.animate(t, motionDelta, reduced || reduceMotion);
            car.hoodPosition = lerp(car.fromHood, car.hoodTarget, blend);
            car.hood.rotation.x = -1.15 * car.hoodPosition;
            car.motor.visible = car.hoodPosition > .085;
            if (!emittersChanged || !car.driving || car.hoodPosition > 0) return;
            for (let k = 0; k < 3; k++) {
                const age = (t * 1.1 + k / 3 + i * .07) % 1;
                offset.set(.3, .24 + age * .4, -2.1 - age * .6).applyAxisAngle(up, car.group.rotation.y);
                dummy.position.copy(car.group.position).add(offset);
                dummy.position.x += drift * age * .24;
                dummy.scale.setScalar(.06 + age * .11); dummy.rotation.set(0, 0, 0); dummy.updateMatrix(); exhaust.setMatrixAt(exhaustCount++, dummy.matrix);
            }
        });
        rigging(data.repairs);
        if (emittersChanged) {
            exhaust.count = exhaustCount;
            uploadSlots(exhaust.instanceMatrix, 0, exhaustCount - 1);
        }
        people.forEach(person => {
            if (!person.group.visible) return;
            if (offsetPoses.has(person.interaction?.kind)) person.group.rotation.set(0, person.yaw, 0);
            interpolateMovement(person, blend);
            const u = person.resetPose ? 1 : blend, walk = person.walking;
            const phase = person.displayPhase = lerp(person.fromPhase, person.phase, u);
            person.displayProgress = lerp(person.fromProgress, person.actionProgress, u);
            // Lift walkers as they step onto either deck, including musicians arriving before the performance.
            const location = person.group.position;
            if (person.indoor) location.y = person.indoor.floor;
            if (location.x >= -44 && location.x <= -22 && location.z < -46.4 && location.z >= -48.6)
                location.y = .85;
            if ((location.x - bandstand.x) ** 2 + (location.z - bandstand.z) ** 2 <= bandstandRadius ** 2)
                location.y = .85;
            if (person.engaged) {
                animateActivity(world, person, u);
                return;
            }
            const from = person.fromPose, to = person.targetPose ??= localPose(person);
            if (person.role !== 'cyclist') {
                for (let k = 0; k < 2; k++) {
                    const leg = person.legs[k], arm = person.arms[k];
                    const legX = k ? lerp(from.leg1, to.leg1, u) : lerp(from.leg0, to.leg0, u);
                    const armX = k ? lerp(from.arm1, to.arm1, u) : lerp(from.arm0, to.arm0, u);
                    if (leg.rotation.x !== legX) leg.rotation.x = legX;
                    if (arm.rotation.x !== armX || arm.rotation.z !== 0) arm.rotation.set(armX, arm.rotation.y, 0);
                }
                person.torso.position.y = lerp(from.torsoY, to.torsoY, u);
            }
            const headY = lerp(from.headY, to.headY, u), headZ = lerp(from.headZ, to.headZ, u);
            if (person.head.rotation.y !== headY || person.head.rotation.z !== headZ) person.head.rotation.set(person.head.rotation.x, headY, headZ);
            person.torso.rotation.x = THREE.MathUtils.lerp(person.torso.rotation.x, person.state === 'Running across' ? .26 : !walk && person.state === 'repairing' ? .28 : 0, smoothing);
            if (!walk && person.state === 'repairing') person.arms.forEach((arm, k) => { arm.rotation.x = -1.1 + Math.sin(phase * 2.5 + k) * .13; });
            if (!walk && (person.state === 'talking' || person.state === 'greeting')) {
                person.arms[1].rotation.x = -.65 + Math.sin(phase * 1.2) * .25;
                person.arms[1].rotation.z = -.2 + Math.sin(phase * .8) * .12;
                person.head.rotation.x = Math.sin(phase * 1.7) * .055;
            } else if (person.state === 'Waiting for Pepper') person.head.rotation.x = .33;
            else if (person.head.rotation.x !== 0) person.head.rotation.x = 0;
            if (person.selling) { person.arms[1].rotation.x = -1.2 + Math.sin(phase * 1.2) * .3; person.prop.rotation.z = Math.sin(phase) * .1; }
            if (person.role === 'sweeper') {
                const working = person.state === 'sweeping';
                person.workWeight = THREE.MathUtils.lerp(person.workWeight ?? (working ? 1 : 0), working ? 1 : 0, 1 - Math.exp(-dt * 9));
                person.prop.rotation.x = THREE.MathUtils.lerp(-.08, Math.sin(phase * 2) * .28, person.workWeight);
                person.arms[1].rotation.x = THREE.MathUtils.lerp(-.12, -.65 + Math.sin(phase * 2) * .2, person.workWeight);
            }
            if (person.role === 'mechanic') {
                const working = person.state === 'repairing';
                person.workWeight = THREE.MathUtils.lerp(person.workWeight ?? (working ? 1 : 0), working ? 1 : 0, 1 - Math.exp(-dt * 9));
                person.torso.rotation.x = THREE.MathUtils.lerp(.05, .3 + Math.sin(phase * 1.6) * .07, person.workWeight);
                person.arms.forEach((a, k) => { a.rotation.x = THREE.MathUtils.lerp(-.14, -1.15 + Math.sin(phase * 2.5 + k) * .13, person.workWeight); });
            }
            if (person.role === 'officer') { person.arms[0].rotation.z = person.directing ? 1.4 + Math.sin(phase * .8) * .2 : 0; }
            if (person.role === 'gardener') { person.prop.rotation.z = person.state === 'watering' ? Math.sin(phase * .5) * .1 : 0; person.arms[1].rotation.x = -.7; person.waterStream.visible = person.state === 'watering'; }
            if (person.hopping) person.group.position.y = person.target.y + Math.max(0, Math.sin(phase * 3)) * .22;
            if (person.role === 'postal') {
                const delivering = person.state === 'Delivering a letter', progress = person.displayProgress || 0;
                person.prop.visible = delivering && progress < .73;
                if (delivering) {
                    const reach = Math.sin(Math.min(1, progress / .5) * Math.PI / 2);
                    const insert = Math.max(0, Math.min(1, (progress - .5) / .23));
                    person.arms[1].rotation.x = -.4 - reach * 1.05; person.arms[1].rotation.z = -.4 * reach;
                    person.prop.position.set(.28 * (1 - reach), .93 + reach * .32, .3 + reach * .31 + insert * .07);
                    person.prop.rotation.x = 0; person.head.rotation.x = .07;
                } else { person.head.rotation.x = 0; person.arms[1].rotation.z = 0; }
            }
        });
        footShadows(night);
        pepper.animate(t, blend, interpolateMovement);
        animateBall(ball, players);
        visitors.animate(people, blend, interpolateMovement, motionDelta, night);
        train.windows.emissiveIntensity = night * .93;
        const trainLoop = t % 120;
        const arrival = Math.min(1, trainLoop / 42), departure = Math.max(0, (trainLoop - 65) / 55);
        const trainX = data.train ? lerp(train.fromX, data.train.x, train.reset ? 1 : blend)
            : (trainLoop < 42 ? -80 + 66 * (2 * arrival - arrival * arrival) : trainLoop < 65 ? -14 : -14 + 154 * departure * departure);
        train.velocity = data.train?.velocity ?? (trainLoop < 42 ? 132 / 42 * (1 - arrival) : trainLoop < 65 ? 0 : 308 / 55 * departure);
        const trainDistance = trainX - train.group.position.x;
        train.group.position.set(trainX, .6, -50); train.group.visible = data.train?.visible ?? trainX < 88;
        if (!train.reset && trainDistance) train.wheels.forEach(w => w.rotation.z -= trainDistance / .72);
        train.steam.set(trainX + 3.7, 4.4, -50);
        // Orbit and wings depend on presentation time. Yaw still eases toward
        // the last target between updates, even when interpolation has finished.
        const turnBlend = 1 - Math.exp(-dt * 6);
        for (let i = 0; i < birds.length; i++) {
            const bird = birds[i];
            if (clockChanged) {
                const a = t * .12 + bird.phase, local = (t + bird.phase * 3) % bird.period;
                const sin = Math.sin(a), cos = Math.cos(a);
                let perchWeight = 0; bird.state = 'flying';
                if (bird.roof && local >= bird.period - 16) {
                    if (local < bird.period - 12) { perchWeight = THREE.MathUtils.smoothstep(local, bird.period - 16, bird.period - 12); bird.state = 'landing'; }
                    else if (local < bird.period - 4) { perchWeight = 1; bird.state = 'perched'; }
                    else { perchWeight = 1 - THREE.MathUtils.smoothstep(local, bird.period - 4, bird.period); bird.state = 'departing'; }
                }
                bird.group.position.set(sin * bird.radius, 16 + Math.sin(a * 1.7 + i) * 2 + i * .5, cos * bird.radius).lerp(bird.perch, perchWeight);
                const yaw = Math.atan2(cos, -sin);
                bird.desiredYaw = yaw + angleDelta(.5 + bird.phase, yaw) * perchWeight;
                const wingAngle = Math.sin(t * 7 + bird.phase) * .65 * (1 - perchWeight) + Math.sin(t * 1.2 + bird.phase) * .025 * perchWeight + perchWeight * .08;
                bird.wings[0].rotation.z = wingAngle;
                bird.wings[1].rotation.z = -wingAngle;
            }
            bird.group.rotation.y += angleDelta(bird.desiredYaw, bird.group.rotation.y) * turnBlend;
        }
        if (emittersChanged) {
            let smokeIndex = 0;
            for (const emitter of emitters) for (let k = 0; k < 8; k++) {
                if (emitter.position.hidden) continue;
                const age = ((t * (emitter.kind === 'train' ? .45 : .18) + emitter.phase + k / 8) % 1);
                dummy.position.copy(emitter.position).add(offset.set(age * 2.1 + Math.sin(age * 6 + k) * .15, age * (emitter.kind === 'grate' ? 2 : 5), age * .6));
                // Older smoke has travelled farther downwind. Keep the
                // source anchored to its chimney or moving locomotive.
                dummy.position.x += drift * age * age;
                dummy.position.z += drift * age * .24;
                // Dissipate the puff before recycling it. From a low rear
                // view a full-size puff can cover several windows at once.
                const size = (.15 + age * (emitter.kind === 'train' ? 1.15 : .7)) *
                    THREE.MathUtils.smoothstep(age, 0, .07) * (1 - THREE.MathUtils.smoothstep(age, .7, 1));
                dummy.rotation.set(age, age, 0); dummy.scale.setScalar(Math.max(.001, size));
                dummy.updateMatrix(); smoke.setMatrixAt(smokeIndex++, dummy.matrix);
            }
            for (const car of cars) {
                if (!car.active || !car.smoking || car.kind === 'bicycle') continue;
                for (let k = 0; k < 9; k++) {
                    const age = (t * .52 + k / 9) % 1;
                    dummy.position.set(.16 * Math.sin(t * 4 + k), 1.37 + age * 3.1, 1.67 + .1 * Math.sin(t + k))
                        .applyQuaternion(car.group.quaternion).add(car.group.position);
                    dummy.position.x += age * age * (.94 + drift * .57);
                    const puff = (.19 + age * .55) * (1 - THREE.MathUtils.smoothstep(age, .76, 1));
                    dummy.scale.set(puff, puff * 1.29, puff);
                    dummy.updateMatrix();
                    smoke.setMatrixAt(smokeIndex++, dummy.matrix);
                }
            }
            smoke.count = smokeIndex;
            uploadSlots(smoke.instanceMatrix, 0, smokeIndex - 1);
            const gardener = people[4];
            droplets.count = gardener.group.visible && !gardener.engaged && gardener.state === 'watering' ? 12 : 0;
            if (droplets.count) gardener.prop.updateWorldMatrix(true, false);
            for (let k = 0; k < droplets.count; k++) {
                const age = (t * 2.2 + k / 12) % 1;
                dummy.position.set(.48 + age * .24, -.13 - age * age * .54, .05 + Math.sin(k * 2.4) * age * .06).applyMatrix4(gardener.prop.matrixWorld);
                dummy.scale.setScalar(.7 + age * .25); dummy.rotation.set(0, 0, 0); dummy.updateMatrix(); droplets.setMatrixAt(k, dummy.matrix);
            }
            uploadSlots(droplets.instanceMatrix, 0, droplets.count - 1);
        }
        if (clockChanged) {
            for (let i = 0; i < 96; i++) {
                const water = world.water[i % world.water.length], u = (t * .5 + i / 96) % 1;
                water.curve.getPoint(u, dummy.position).add(fountainOrigin); dummy.scale.setScalar(.5 + Math.sin(i + t * 3) * .3); dummy.rotation.set(0, 0, 0); dummy.updateMatrix(); sparkles.setMatrixAt(i, dummy.matrix);
            }
            sparkles.instanceMatrix.needsUpdate = true;
        }
        if (rain.visible) {
            wet.animate(t, night, reduced);
            rain.position.x = .54 * Math.sin(t * .85);
            rainGeo.setDrawRange(0, reduced ? 2400 : rainCount * 2);
        }
        if (rain.visible && !data.paused) {
            const delta = dt * data.speed * 18;
            if (life.gpu.status === 'idle') void selectRainBackend();
            if (gpuRain) gpuRain.step(delta); else cpuRain(delta);
        }
        headlight.emissiveIntensity = .1 + night * 2.4;
        tailLight.emissiveIntensity = .15 + night * .7;
        // The locomotive has its own clipped copy of the headlight material.
        train.lamp.material.emissiveIntensity = headlight.emissiveIntensity;
        reflections.update(night, rain.visible);
    };
    return life;
}

// Three.js expects component offsets. Merge pending writes when several
// updates happen before a draw, including while a batch is hidden.
function uploadSlots(attribute, first, last) {
    if (first > last) return;
    const start = first * attribute.itemSize, end = (last + 1) * attribute.itemSize;
    const pending = attribute.updateRanges[0];
    if (pending) {
        const limit = Math.max(end, pending.start + pending.count);
        pending.start = Math.min(start, pending.start);
        pending.count = limit - pending.start;
    } else attribute.addUpdateRange(start, end - start);
    attribute.needsUpdate = true;
}

// Animated model transforms stay articulated while repeated parts draw in shared batches.
export function batchAnimatedModels(scene, roots) {
    const batches = new Map(), sources = [], nodes = [];
    for (const root of roots) {
        root.updateMatrixWorld(true);
        const collect = (object, parent) => {
            const node = { object, parent, transform: parent && rigidParts.has(object) ? null : new Float64Array(10).fill(NaN), autoUpdate: object.matrixAutoUpdate, visible: false, changed: true, slot: -1, batch: null, end: 0 };
            nodes.push(node);
            if (object.isMesh && !object.isInstancedMesh && !Array.isArray(object.material)) {
                const family = animatedPaintFamily(object.material);
                const key = object.geometry.uuid + ':' + (family ?? object.material.uuid);
                if (!batches.has(key)) batches.set(key, { geometry: object.geometry, material: object.material, capacity: 0 });
                node.batch = batches.get(key);
                if (object.material !== node.batch.material) node.batch.mixed = true;
                node.batch.capacity++; sources.push(object);
            }
            for (const child of object.children) collect(child, node);
            node.end = nodes.length;
        };
        collect(root, null);
        root.removeFromParent();
    }
    const group = new THREE.Group(); scene.add(group);
    for (const batch of batches.values()) {
        // The shader multiplies instance color by the base in linear space.
        // Use a white clone only when a batch actually has several colors.
        const base = batch.mixed ? batch.material.clone() : batch.material;
        if (batch.mixed) base.color.setRGB(1, 1, 1);
        const instance = new THREE.InstancedMesh(batch.geometry, base, batch.capacity);
        if (batch.mixed) instance.instanceColor = new THREE.InstancedBufferAttribute(
            new Float32Array(batch.capacity * 3), 3).setUsage(THREE.DynamicDrawUsage);
        instance.instanceMatrix.setUsage(THREE.DynamicDrawUsage); instance.frustumCulled = false; instance.castShadow = true; instance.receiveShadow = true;
        group.add(instance); batch.instance = instance;
    }
    const update = () => {
        for (const batch of batches.values()) {
            batch.count = 0;
            batch.firstMatrix = batch.firstColor = batch.capacity;
            batch.lastMatrix = batch.lastColor = -1;
        }
        // Parent-first traversal shares visibility and transform work across every material batch.
        for (let i = 0; i < nodes.length; i++) {
            const node = nodes[i];
            const { object, parent, transform, batch } = node;
            const wasVisible = node.visible;
            node.visible = object.visible && (!parent || parent.visible);
            if (!node.visible) {
                node.slot = -1;
                // Invalidate a subtree once on hiding; skip it until its root returns.
                if (wasVisible) for (let j = i + 1; j < node.end; j++) {
                    nodes[j].visible = false; nodes[j].slot = -1;
                }
                i = node.end - 1;
                continue;
            }
            // updateMatrixWorld captured each rigid part's local matrix when
            // the batch was built. It still inherits every joint movement and
            // visibility change without comparing ten local values per frame.
            if (!transform) {
                node.changed = !wasVisible || parent.changed;
                if (node.changed) object.matrixWorld.multiplyMatrices(parent.object.matrixWorld, object.matrix);
            } else {
                const p = object.position, q = object.quaternion, s = object.scale;
                const localChanged = object.matrixAutoUpdate !== node.autoUpdate || p.x !== transform[0] || p.y !== transform[1] || p.z !== transform[2] ||
                    q.x !== transform[3] || q.y !== transform[4] || q.z !== transform[5] || q.w !== transform[6] ||
                    s.x !== transform[7] || s.y !== transform[8] || s.z !== transform[9];
                if (object.matrixAutoUpdate && localChanged) {
                    object.updateMatrix();
                    transform[0] = p.x; transform[1] = p.y; transform[2] = p.z;
                    transform[3] = q.x; transform[4] = q.y; transform[5] = q.z; transform[6] = q.w;
                    transform[7] = s.x; transform[8] = s.y; transform[9] = s.z;
                }
                node.autoUpdate = object.matrixAutoUpdate;
                node.changed = !wasVisible || localChanged || !object.matrixAutoUpdate || object.matrixWorldNeedsUpdate || !!parent?.changed;
                if (node.changed) {
                    if (parent) object.matrixWorld.multiplyMatrices(parent.object.matrixWorld, object.matrix);
                    else object.matrixWorld.copy(object.matrix);
                    object.matrixWorldNeedsUpdate = false;
                }
            }
            if (batch) {
                const slot = batch.count++;
                if (node.changed || node.slot !== slot) {
                    batch.instance.setMatrixAt(slot, object.matrixWorld);
                    if (slot < batch.firstMatrix) batch.firstMatrix = slot;
                    batch.lastMatrix = slot;
                    // Visibility changes compact the live prefix. Reassign color
                    // when the slot changes, skipping ordinary motion.
                    if (batch.mixed && node.slot !== slot) {
                        batch.instance.setColorAt(slot, object.material.color);
                        if (slot < batch.firstColor) batch.firstColor = slot;
                        batch.lastColor = slot;
                    }
                }
                node.slot = slot;
            }
        }
        for (const batch of batches.values()) {
            batch.instance.count = batch.count; batch.instance.visible = batch.count > 0;
            if (batch.lastMatrix >= 0) uploadSlots(batch.instance.instanceMatrix, batch.firstMatrix, batch.lastMatrix);
            if (batch.lastColor >= 0) uploadSlots(batch.instance.instanceColor, batch.firstColor, batch.lastColor);
        }
    };
    update(); return { update, group, count: batches.size, sources };
}
