import * as THREE from 'three';
import { box, rounded, sphere, cylinder, mesh, beam, material, text, between, choose, palette } from './world.js';
import { createGpuRain } from './gpu-rain.js';

const chrome = material('#c3d0c5', { metalness: .75, roughness: .22 });
const rubber = material('#283b34', { roughness: .92 });
const glass = material('#a1c1b8', { metalness: .4, roughness: .17 });
const headlight = material('#fff0b7', { emissive: '#ffdc85', emissiveIntensity: .15 });
const tailLight = material('#b3392d', { emissive: '#c63021', emissiveIntensity: .12 });
const carColors = ['#43695f', '#8e4f43', '#dab982', '#536c79', '#68877b', '#e1d2b1', '#654d46', '#97a899'];
const skinColors = ['#d6a077', '#be825b', '#dfb78d', '#a16c4d', '#e2b593', '#c18b64'];
const shirts = ['#f0dcb4', '#aebca5', '#9bb1b1', '#dfc391', '#d3b1a2'];
const coats = ['#425b52', '#6d7059', '#5c6975', '#8d7960', '#355265', '#796756'];
const skirts = ['#b86753', '#759289', '#c6986a', '#536d75', '#d4b07a'];
const skirtGeometry = new THREE.CylinderGeometry(.19, .35, .59, 12);
const umbrellaGeometry = new THREE.SphereGeometry(.68, 16, 8, 0, Math.PI * 2, 0, Math.PI / 2);

function wheel(parent, x, y, z, radius = .36) {
    const pivot = new THREE.Group(); pivot.position.set(x, y, z); parent.add(pivot);
    cylinder(pivot, rubber, 0, 0, 0, radius, .22, Math.PI / 2);
    cylinder(pivot, chrome, x > 0 ? .13 : -.13, 0, 0, radius * .58, .03, Math.PI / 2);
    cylinder(pivot, '#f0e0b7', x > 0 ? .15 : -.15, 0, 0, radius * .28, .04, Math.PI / 2);
    box(pivot, '#344b40', x > 0 ? .18 : -.18, 0, 0, .02, radius * .7, .07);
    return pivot;
}

export function createVehicle(world, kind, id, scenery = false, owner = null) {
    const group = new THREE.Group(); world.dynamic.add(group);
    const wheels = [], color = kind === 'taxi' ? '#dfb844' : kind === 'police' ? '#2d414b' : kind === 'fire' ? '#b74838' : kind === 'delivery' ? '#758b68' : carColors[id % carColors.length];
    const body = material(color, { roughness: .38, metalness: .18 });
    if (kind === 'bicycle') {
        for (const z of [-.8, .8]) {
            const pivot = new THREE.Group(); pivot.position.set(0, .63, z); group.add(pivot);
            const tire = mesh(pivot, 'torus', rubber, 0, 0, 0, .57, .57, .57); tire.rotation.y = Math.PI / 2;
            const rim = mesh(pivot, 'torus', chrome, 0, 0, 0, .5, .5, .2); rim.rotation.y = Math.PI / 2;
            for (let a = 0; a < Math.PI; a += Math.PI / 5) { const spoke = box(pivot, chrome, 0, 0, 0, .025, .98, .018); spoke.rotation.x = a; }
            wheels.push(pivot);
        }
        for (const [a, b] of [[[0, .63, -.8], [0, 1.25, -.35]], [[0, 1.25, -.35], [0, .65, 0]], [[0, .65, 0], [0, .63, -.8]], [[0, 1.25, -.35], [0, 1.3, .65]], [[0, 1.3, .65], [0, .65, 0]], [[0, 1.3, .65], [0, .63, .8]]]) beam(group, '#7b4d43', a, b, .045);
        box(group, rubber, 0, 1.35, -.35, .35, .1, .35); beam(group, chrome, [0, 1.3, .65], [0, 1.6, .6], .04); beam(group, chrome, [-.33, 1.6, .6], [.33, 1.6, .6], .04);
        const rider = createCharacter(world, { id: owner?.id ?? 85 + id, name: owner?.name ?? 'A Saturday cyclist', role: 'cyclist', female: owner?.female ?? false }, false); group.add(rider.group); rider.group.position.set(0, 1.3, -.25); rider.group.scale.setScalar(.8); rider.torso.rotation.x = .27; rider.arms.forEach(a => a.rotation.x = -1.3);
        world.register(group, { id: `car-${id}`, name: 'A Saturday bicycle', kind: 'VEHICLE', description: 'A neighbor pedals between the park and the corner store. A steel frame, a comfortable saddle, and no gasoline required.', status: 'Pedaling around Maplewood', followable: true });
        return { group, wheels, kind, rider, radius: .57 };
    }
    const coupe = kind === 'sedan' && id % 3 === 1;
    const cabinZ = coupe ? -.78 : -.57, cabinLength = coupe ? 1.52 : 2;
    rounded(group, body, 0, .78, 0, 1.9, .76, 4.1);
    const hood = rounded(group, body, 0, 1.05, 1.2, 1.7, .47, 1.65);
    rounded(group, body, 0, 1.17, cabinZ, coupe ? 1.57 : 1.68, coupe ? 1.08 : 1.2, cabinLength);
    rounded(group, body, 0, coupe ? 1.75 : 1.83, cabinZ, coupe ? 1.4 : 1.58, .22, coupe ? 1.25 : 1.73);
    if (coupe) rounded(group, body, 0, 1.16, .23, 1.62, .27, .7);
    for (const side of [-1, 1]) {
        for (const z of [-1.3, 1.25]) {
            rounded(group, body, side * .83, .73, z, .48, .57, 1.25);
            wheels.push(wheel(group, side * .96, .39, z));
        }
        box(group, glass, side * (coupe ? .80 : .86), coupe ? 1.43 : 1.49, cabinZ, .025, coupe ? .47 : .53, coupe ? 1.25 : 1.5);
        box(group, chrome, side * (coupe ? .82 : .88), 1.17, cabinZ, .06, .035, coupe ? 1.42 : 1.8);
        box(group, body, side * (coupe ? .83 : .9), 1.48, coupe ? -1.3 : -.58, .08, coupe ? .44 : .58, .09);
        box(group, chrome, side * .9, 1.06, coupe ? -.31 : -.65, .03, .04, .26);
        box(group, chrome, side * 1.1, .57, -.05, .22, .1, 1.45);
        sphere(group, body, side * .63, .9, 1.92, .28, .25, .18);
        sphere(group, headlight, side * .62, .95, 2.065, .18, .17, .055);
        sphere(group, tailLight, side * .65, .83, -2.08, .1, .11, .05);
        beam(group, chrome, [side * .87, 1.45, .13], [side * 1.1, 1.52, .15], .025);
        sphere(group, chrome, side * 1.11, 1.54, .15, .07, .05, .04);
    }
    const windshield = box(group, glass, 0, coupe ? 1.45 : 1.5, coupe ? .05 : .49, coupe ? 1.28 : 1.4, coupe ? .5 : .58, .055); windshield.rotation.x = coupe ? -.4 : -.29;
    box(group, chrome, 0, coupe ? 1.45 : 1.49, coupe ? .12 : .55, .05, coupe ? .51 : .6, .055);
    const rear = box(group, glass, 0, coupe ? 1.43 : 1.52, -1.53, coupe ? 1.1 : 1.3, coupe ? .4 : .48, .05); rear.rotation.x = coupe ? .48 : .27;
    rounded(group, chrome, 0, .58, 2.11, 1.98, .18, .16);
    rounded(group, chrome, 0, .57, -2.13, 1.98, .18, .15);
    rounded(group, '#36483e', 0, .91, 2.03, .95, .48, .07);
    for (let y = .74; y < 1.13; y += .075) box(group, chrome, 0, y, 2.08, .87, .026, .04);
    box(group, chrome, 0, 1.23, 1.2, .028, .04, 1.5);
    sphere(group, chrome, 0, 1.29, 1.7, .055, .11, .08);
    box(group, '#c8cbb0', 0, .4, 2.12, .45, .15, .03);
    const driverParts = [sphere(group, skinColors[(owner?.id ?? id) % skinColors.length], -.42, 1.47, .06, .14, .18, .14)];
    driverParts.push(cylinder(group, owner?.female ? '#64513e' : '#8d8066', -.42, 1.65, .06, owner?.female ? .15 : .2, .06));
    driverParts.push(sphere(group, owner?.female ? '#64513e' : '#8d8066', -.42, 1.7, .06, .14, .08, .15));
    if (kind === 'taxi') {
        rounded(group, '#e9d2a0', 0, 2.08, -.55, .6, .3, .35);
        box(group, '#384e42', 0, 2.12, -.35, .46, .1, .035);
        for (const side of [-1, 1]) for (let k = 0; k < 9; k++) box(group, k % 2 ? '#eee0b6' : '#30493f', side * .91, 1.05, -1.3 + k * .2, .02, .14, .2);
    }
    if (kind === 'police') {
        for (const side of [-1, 1]) { box(group, '#e6dbc0', side * .911, .95, -.5, .025, .45, 1.2); sphere(group, '#bcaa61', side * .931, .95, -.5, .025, .16, .16); }
        cylinder(group, '#d8d7bc', 0, 2.03, -.5, .15, .15); sphere(group, tailLight, 0, 2.19, -.5, .13, .17, .13);
    }
    if (kind === 'delivery' || kind === 'fire') {
        rounded(group, body, 0, 1.1, -1.4, 2, 1, 2.3);
        box(group, '#806847', 0, 1.53, -1.6, 1.8, .13, 2);
        if (kind === 'delivery') {
            for (const side of [-1, 1]) for (const y of [1.5, 1.8]) box(group, '#bfa272', side * .92, y, -1.55, .09, .17, 2.2);
            for (let i = 0; i < 5; i++) world.helpers.crate(group, (i % 2 - .5) * .75, 1.6 + Math.floor(i / 4) * .8, -1 - Math.floor(i / 2) * .7);
        } else {
            for (const side of [-1, 1]) {
                box(group, chrome, side * .86, 2.2, -.9, .08, .08, 3.5);
                for (let k = 0; k < 10; k++) box(group, chrome, 0, 2.2, .6 - k * .3, 1.8, .07, .07);
            }
            for (let k = 0; k < 3; k++) { const hose = mesh(group, 'torus', '#b4a47d', 0, 1.95 + k * .08, -1.5, .68, .68, .4); hose.rotation.x = Math.PI / 2; }
            cylinder(group, '#b84937', .9, 1.37, -1.7, .16, 1); sphere(group, '#e1be72', -.7, 1.83, -.4, .17);
        }
    }
    const names = { taxi: 'Maplewood Yellow Cab', police: 'Officer Cooper’s patrol car', fire: 'Maplewood Engine No. 1', delivery: 'Whitman’s delivery truck', sedan: ['A 1941 family sedan', 'A Sunday coupe', 'A well-loved 1938 sedan'][id % 3], bicycle: 'A Saturday bicycle' };
    const descriptions = { taxi: 'The meter is running, but the driver never rushes a conversation. The station and Zofia’s Diner are the busiest stops today.', police: 'A black-and-cream patrol car with a single red beacon. Its most pressing duty today: keeping the children safe at the crossing.', fire: 'Polished brass, wooden ladders, and a proud volunteer crew. Engine No. 1 is out for its Saturday equipment run.', delivery: 'Wooden crates of peaches and groceries make their way from the station to Main Street. Nothing arrives in plastic in 1946.', sedan: 'Rounded fenders, a split windshield, whitewall details, and a horizontal chrome grille. Fuel rationing is over; a family road trip is possible again.', bicycle: 'No engine required. A neighbor pedals between the park and the corner store.' };
    world.register(group, { id: scenery ? `parked-${id}` : `car-${id}`, name: coupe ? 'A 1940 two-door coupe' : names[kind], kind: scenery ? 'PARKED SCENERY' : 'VEHICLE', description: coupe ? 'A shorter, two-door cabin, a long rounded hood, and a sloping rear window give this little coupe its jaunty profile. It is freshly polished for a Saturday drive.' : descriptions[kind], status: scenery ? 'A parked diorama detail · no simulated driver' : 'On the road', followable: !scenery });
    if (scenery) driverParts.forEach(part => { part.visible = false; });
    return { group, wheels, kind, radius: .36, hood, driverParts };
}

export function createCharacter(world, data, register = true) {
    const group = new THREE.Group(); if (register) world.dynamic.add(group);
    const id = data.id, role = data.role, female = data.female;
    const appearance = data.appearance, uniform = ['mechanic', 'officer', 'postal'].includes(role), dress = female && !uniform;
    const skin = material(skinColors[id % skinColors.length]), shirt = material(role === 'officer' || role === 'postal' ? '#627d8b' : shirts[id % shirts.length]);
    const coat = material(role === 'officer' ? '#354d61' : role === 'mechanic' ? '#637c79' : coats[id % coats.length]);
    const skirt = material(skirts[id % skirts.length]); const hair = material(['#66513e', '#473d31', '#aa8855', '#7a6047', '#bca78b'][appearance?.hair ?? id % 5]);
    const torso = new THREE.Group(); torso.position.y = .88; group.add(torso);
    rounded(torso, female ? shirt : coat, 0, .25, 0, .43, .56, .27);
    torso.scale.x = [ .91, 1, 1.13, 1.24 ][appearance?.body ?? 1];
    if (appearance?.body === 3) rounded(torso, female ? shirt : coat, 0, .07, .02, .48, .32, .31);
    if (!female) {
        box(torso, shirt, 0, .28, .147, .21, .47, .025);
        box(torso, '#856c53', 0, .33, .166, .045, .34, .025);
        for (const s of [-1, 1]) { const lapel = box(torso, coat, s * .09, .33, .17, .07, .31, .035); lapel.rotation.z = s * .2; }
        if (id % 3 === 0 || role === 'mechanic') for (const s of [-1, 1]) box(torso, '#856e50', s * .13, .24, .166, .035, .49, .035);
        for (let k = 0; k < 3; k++) sphere(torso, '#d8c099', .04, .03 + k * .1, .17, .016);
    }
    if (dress) {
        const skirtMesh = new THREE.Mesh(skirtGeometry, skirt); skirtMesh.position.y = .72; skirtMesh.castShadow = true; group.add(skirtMesh);
        box(torso, '#f2deba', 0, .49, .143, .15, .06, .02);
        if (id % 3 === 0) box(torso, '#e5d9b8', 0, -.03, .18, .28, .38, .04);
    }
    const legs = [], arms = [];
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
        legs.push(leg);
        const arm = new THREE.Group(); arm.position.set(s * .27, .43, 0); torso.add(arm);
        rounded(arm, female ? shirt : coat, 0, -.18, 0, .14, .36, .16);
        const elbow = new THREE.Group(); elbow.position.y = -.35; arm.add(elbow);
        rounded(elbow, female ? skin : coat, 0, -.13, .015, .12, .28, .13);
        sphere(elbow, skin, 0, -.31, .02, .08, .09, .075);
        arms.push(arm);
    }
    const head = new THREE.Group(); head.position.y = 1.54; group.add(head);
    head.scale.set(...[[1, 1, 1], [.9, 1.13, .95], [1.13, .91, 1.06], [1.04, 1.06, .9]][appearance?.head ?? 0]);
    cylinder(group, skin, 0, 1.42, 0, .065, .17);
    sphere(head, skin, 0, 0, 0, .19, .235, .175);
    sphere(head, skin, 0, -.025, .18, .047, .044, .063);
    for (const s of [-1, 1]) { sphere(head, '#394137', s * .067, .026, .158, .018); sphere(head, skin, s * .18, -.015, 0, .038, .065, .045); }
    sphere(head, hair, 0, .11, -.025, .194, .145, .175);
    if (female) {
        sphere(head, hair, 0, -.045, -.16, .15, .13, .07);
        if (id % 2) { cylinder(head, '#d4b883', 0, .2, 0, .29, .05); sphere(head, '#d4b883', 0, .27, 0, .2, .12, .19); box(head, '#7c6953', 0, .235, .19, .23, .035, .03); }
    } else {
        const hat = role === 'officer' || role === 'postal' ? '#354e61' : role === 'mechanic' ? '#747e64' : '#9a8b69';
        cylinder(head, hat, 0, .2, 0, .265, .045);
        rounded(head, hat, 0, .29, -.015, .35, .2, .33);
        box(head, '#5a5845', 0, .225, .163, .31, .04, .025);
        if (role === 'officer') sphere(head, '#dbc581', 0, .28, .18, .06, .075, .025);
    }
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
    if (role === 'mechanic') { arms[0].rotation.x = -.8; arms[1].rotation.x = -.8; box(group, chrome, -.3, .9, .5, .04, .05, .29); }
    if (role === 'seated' || role === 'cyclist') { legs.forEach(l => { l.rotation.x = -1.2; l.children[1].rotation.x = 1.2; }); torso.rotation.x = .04; group.position.y = -.15; }
    if (appearance) group.scale.set(appearance.width * appearance.height, appearance.height, appearance.width * appearance.height);
    else if (['hopscotch', 'chase', 'newsboy'].includes(role)) group.scale.setScalar(.78);
    const carried = new Map();
    for (const item of ['shopping-bag', 'bread', 'book', 'schoolbook', 'toolbox']) {
        const held = new THREE.Group(); arms[1].children[1].add(held); held.position.set(0, -.3, .13);
        if (item === 'shopping-bag' || item === 'bread') {
            rounded(held, '#b69360', 0, -.24, 0, .36, .4, .23);
            const handle = mesh(held, 'torus', '#917747', 0, -.01, 0, .12, .11, .05);
            handle.rotation.y = 0;
            if (item === 'bread') for (const x of [-.075, .075]) rounded(held, '#d8ad63', x, .04, 0, .11, .3, .12);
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
            newsboy: 'Billy is saving his newspaper money for a bicycle. “Extra, extra!” He knows every headline and most of the town’s secrets.',
            sweeper: 'Rose likes the pavement as clean as her bakery. Between customers, she sweeps the flour dust and chats with passing neighbors.',
            mechanic: 'Ed can diagnose a tired engine by ear. Today he is tuning a customer’s coupe before its first long road trip since the war.',
            officer: 'Officer Cooper returned home last November. Today, he trades his patrol car for a sunny corner and helps everyone cross safely.',
            gardener: 'Clara tends the flower beds every Saturday. The marigolds are for her late husband; the roses are for everyone.',
            seated: 'A café table, two cups of coffee, and nowhere in particular to be. These are the small luxuries of a peaceful summer.',
            hopscotch: 'Annie has chalk on her knees and a pebble in her pocket. She is determined to finish the hopscotch grid without stepping on a line.',
            chase: 'The park is an entire country when you are eight. The rules of today’s game change whenever someone gets caught.',
            dogowner: 'Pepper never passes the bakery without slowing down. His owner pretends not to notice.',
            postal: 'Three-cent stamps carry big news. The afternoon mail route visits the shops, the square, and a porch or two.'
        })[role] || 'A neighbor with a Saturday to spend. A stroll through the square, a stop at the shops, and perhaps a conversation along the way.',
        status: 'Enjoying the afternoon', followable: true
    });
    return { group, legs, arms, torso, head, prop, waterStream, umbrella, carried, role, id };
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
    cylinder(group, headlight, 4.48, 2.1, 0, .22, .12, Math.PI / 2);
    for (let k = 0; k < 7; k++) beam(group, '#b69a61', [4.9, .55, -.9 + k * .3], [5.8, .35, -.9 + k * .3], .065);
    for (let car = 0; car < 3; car++) {
        const x = -10 - car * 8.4;
        rounded(group, car === 0 ? '#426255' : '#8b5f43', x, 1.9, 0, 7.7, 2.7, 2.5);
        rounded(group, '#5f7060', x, 3.4, 0, 8, .3, 2.8);
        box(group, '#a98e5d', x, 1, 0, 7.9, .14, 2.6);
        for (const side of [-1, 1]) for (let k = 0; k < 5; k++) box(group, glass, x - 2.9 + k * 1.45, 2.15, side * 1.28, 1.02, 1.3, .035);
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
    return { group, wheels, steam: new THREE.Vector3(), bounds, progress: 0 };
}

export function createLife(world, snapshot, gpuStatusChanged = () => {}) {
    const cars = snapshot.cars.map(pose => createVehicle(world, pose.kind, pose.id, false, snapshot.neighbors[pose.ownerId]));
    const people = snapshot.neighbors.map(pose => createCharacter(world, pose));
    const train = createTrain(world);
    const parked = [];
    for (const [id, x, z, yaw] of [[90, -33, 13, Math.PI / 2], [91, 30.5, 34, -Math.PI / 2], [92, 35.6, 35, Math.PI / 2], [93, 40, -33, 0], [94, -40.5, 32, 0]]) {
        const car = createVehicle(world, 'sedan', id, true); car.group.position.set(x, .43, z); car.group.rotation.y = yaw;
        if (id === 92) {
            const hinge = new THREE.Group(); hinge.position.set(0, 1.05, .38); car.group.add(hinge);
            car.hood.removeFromParent(); hinge.add(car.hood); car.hood.position.set(0, 0, .82); hinge.rotation.x = -.65;
            rounded(car.group, '#3b4b40', 0, 1.19, 1.2, 1.25, .15, 1.2);
            for (let k = 0; k < 4; k++) cylinder(car.group, chrome, -.35 + k * .23, 1.32, 1.25, .07, .2);
            const story = world.storiesById.get('parked-92');
            story.name = 'Ed’s Saturday tune-up'; story.description = 'With the hood propped open, Ed checks the engine before this family sedan takes its first long postwar road trip.'; story.status = 'Parked · engine being serviced';
        }
        parked.push(car);
    }
    const dog = new THREE.Group(); world.dynamic.add(dog);
    rounded(dog, '#8b6d49', 0, .38, 0, .27, .35, .65);
    sphere(dog, '#a0865e', 0, .58, .33, .18, .19, .23);
    sphere(dog, '#554c35', 0, .5, .52, .065);
    for (const s of [-1, 1]) sphere(dog, '#6c593e', s * .15, .59, .31, .06, .15, .1);
    const dogLegs = [];
    for (const x of [-.1, .1]) for (const z of [-.22, .23]) { const leg = box(dog, '#8b6d49', x, .17, z, .08, .32, .09); dogLegs.push(leg); }
    const tail = box(dog, '#8b6d49', 0, .52, -.4, .07, .29, .07); tail.rotation.x = -.7;
    const birds = [];
    for (let i = 0; i < 12; i++) {
        const bird = new THREE.Group(); world.dynamic.add(bird);
        sphere(bird, '#ded9bc', 0, 0, 0, .16, .12, .25);
        sphere(bird, '#c1c2a6', 0, .04, .23, .09);
        for (const side of [-1, 1]) { cylinder(bird, '#9a8052', side * .06, -.15, .03, .009, .065); box(bird, '#9a8052', side * .06, -.185, .06, .025, .015, .09); }
        const wings = [];
        for (const s of [-1, 1]) { const wing = box(bird, '#b0b8a1', s * .25, .015, 0, .45, .035, .17); wings.push(wing); }
        const perches = [[-33, 13.76, 32], [-2, 11.36, -31], [-33, 11.16, 0], [10, 9.96, 32]];
        birds.push({ group: bird, wings, phase: i * 1.6, radius: between(13, 40), roof: i % 3 === 0, perch: new THREE.Vector3(...perches[Math.floor(i / 3) % perches.length]), period: 50 + i * 1.5 });
    }
    const emitters = world.smokeSources.map(s => ({ ...s, phase: between(0, 5) }));
    const smoke = new THREE.InstancedMesh(new THREE.SphereGeometry(1, 8, 6), material('#e5dfc8', { transparent: true, opacity: .24, depthWrite: false }), (emitters.length + 1) * 8);
    smoke.castShadow = false; smoke.receiveShadow = false; smoke.frustumCulled = false; world.dynamic.add(smoke);
    const exhaust = new THREE.InstancedMesh(new THREE.SphereGeometry(1, 6, 4), material('#b5b9a9', { transparent: true, opacity: .2, depthWrite: false }), cars.length * 3); exhaust.frustumCulled = false; world.dynamic.add(exhaust);
    const sparkles = new THREE.InstancedMesh(new THREE.SphereGeometry(.055, 4, 3), material('#edf7df', { emissive: '#d2edda', emissiveIntensity: .45 }), 96); sparkles.frustumCulled = false; world.dynamic.add(sparkles);
    const droplets = new THREE.InstancedMesh(new THREE.SphereGeometry(.025, 5, 4), material('#d1ecdc', { transparent: true, opacity: .75, emissive: '#bddcca', emissiveIntensity: .15 }), 12); droplets.frustumCulled = false; world.dynamic.add(droplets);
    const rainCount = 1800, rainPoints = new Float32Array(rainCount * 6);
    for (let i = 0; i < rainCount; i++) { const x = between(-57, 57), y = between(0, 30), z = between(-56, 56); rainPoints.set([x, y, z, x + .08, y + .9, z + .08], i * 6); }
    const rainGeo = new THREE.BufferGeometry(); rainGeo.setAttribute('position', new THREE.BufferAttribute(rainPoints, 3));
    const rain = new THREE.LineSegments(rainGeo, new THREE.LineBasicMaterial({ color: '#dbebe1', transparent: true, opacity: .35, depthWrite: false })); rain.visible = false; rain.frustumCulled = false; world.dynamic.add(rain);
    const puddleMaterial = material('#789991', { transparent: true, opacity: .38, roughness: .04, metalness: .85 });
    const puddles = new THREE.Group(); world.dynamic.add(puddles);
    const puddleGeometry = new THREE.CircleGeometry(1, 16);
    for (let i = 0; i < 32; i++) {
        const x = choose([-47, -20, 20, 47]) + between(-2.5, 2.5), z = between(-40, 40);
        const p = new THREE.Mesh(puddleGeometry, puddleMaterial); p.rotation.x = -Math.PI / 2; p.position.set(x, .435, z); p.scale.set(between(.4, 1.5), between(.4, 1), 1); puddles.add(p);
    }
    puddles.visible = false;
    const dummy = new THREE.Object3D(), exhaustOffset = new THREE.Vector3(), up = new THREE.Vector3(0, 1, 0);
    const life = { cars, people, parked, train, dog, birds, rain, puddles, droplets, headlight, tailLight, snapshot, interpolation: 0, elapsed: 0,
        gpu: { status: 'checking', dispatches: 0 } };
    let gpuRain = null, disposed = false;
    function cpuRain(delta) {
        for (let i = 0; i < rainCount; i++) {
            const offset = i * 6; rainPoints[offset + 1] -= delta; rainPoints[offset + 4] -= delta;
            if (rainPoints[offset + 1] < .5) { rainPoints[offset + 1] = 28; rainPoints[offset + 4] = 28.9; }
        }
        rainGeo.attributes.position.needsUpdate = true;
    }
    // WebGPU reads particle updates back for WebGL; on failure, the CPU applies any pending motion.
    createGpuRain(rainPoints, () => {
        rainGeo.attributes.position.needsUpdate = true;
        if (gpuRain?.status.dispatches === 1) gpuStatusChanged('WebGPU rain compute active');
    }, (reason, remaining) => {
        gpuRain = null; life.gpu.status = 'failed'; life.gpu.error = reason;
        if (remaining > 0) cpuRain(remaining);
        gpuStatusChanged(`CPU rain fallback: ${reason}`);
    }).then(accelerator => {
        if (disposed) { accelerator.dispose(); return; }
        if (accelerator.status.status !== 'ready') return;
        gpuRain = accelerator; life.gpu = accelerator.status; gpuStatusChanged('WebGPU ready for rain');
    }).catch(error => {
        if (disposed) return;
        life.gpu.status = 'unavailable'; life.gpu.error = error?.message ?? String(error);
        gpuStatusChanged(`CPU rain fallback: ${life.gpu.error}`);
    });
    life.dispose = () => { disposed = true; gpuRain?.dispose(); };

    life.applySnapshot = value => {
        life.snapshot = value;
        value.cars.forEach((pose, i) => {
            const car = cars[i], reappearing = !car.active && pose.active;
            (car.target ??= new THREE.Vector3()).set(pose.x, .43, pose.z); car.yaw = pose.yaw; car.velocity = pose.velocity; car.active = pose.active;
            if (!car.initialized || reappearing || car.revision !== pose.revision) { car.group.position.copy(car.target); car.group.rotation.y = car.yaw; car.initialized = true; }
            car.revision = pose.revision;
            car.group.visible = pose.active;
            if (pose.occupants) {
                car.driverParts?.forEach(part => { part.visible = pose.occupants.length > 0; });
                if (car.rider) car.rider.group.visible = pose.occupants.length > 0;
            }
            const story = world.storiesById.get(`car-${pose.id}`); if (story) story.status = pose.status;
        });
        value.neighbors.forEach((pose, i) => {
            const person = people[i]; (person.target ??= new THREE.Vector3()).set(pose.x, .43, pose.z); person.yaw = pose.yaw; person.phase = pose.phase; person.walking = pose.walking; person.state = pose.state; person.actionProgress = pose.actionProgress; person.workerPose = null;
            if (!person.initialized || (!person.populationActive && pose.active) || person.revision !== pose.revision || person.vehicleId !== pose.vehicleId) { person.group.position.copy(person.target); person.group.rotation.y = pose.yaw; person.initialized = true; }
            person.revision = pose.revision; person.vehicleId = pose.vehicleId;
            person.populationActive = pose.active;
            person.carriedItem = pose.carriedItem;
            for (const [item, object] of person.carried) object.visible = pose.carriedItem === item;
            person.group.visible = pose.active && pose.vehicleId == null && !(pose.inside && pose.state === 'Inside the shop');
            person.umbrella.visible = value.weather === 'rain' && !['mechanic', 'seated', 'sweeper'].includes(person.role);
            const story = world.storiesById.get(`person-${pose.id}`); if (story) { story.status = pose.state; story.name = pose.name; }
        });
        rain.visible = puddles.visible = value.weather === 'rain';
    };
    life.applyWorkerPoses = results => results.forEach(pose => {
        const person = people[pose.id];
        if (person && person.phase === pose.phase) person.workerPose = pose;
    });
    life.applySnapshot(snapshot);
    life.animate = (dt, wallTime, night) => {
        const data = life.snapshot, t = data.elapsed;
        life.elapsed = t;
        const smoothing = 1 - Math.exp(-dt * 16);
        cars.forEach((car, i) => {
            car.group.position.lerp(car.target, smoothing);
            car.group.rotation.y += Math.atan2(Math.sin(car.yaw - car.group.rotation.y), Math.cos(car.yaw - car.group.rotation.y)) * smoothing;
            if (!data.paused) car.wheels.forEach(w => { w.rotation.x += car.velocity * dt * data.speed / car.radius; });
            if (car.rider) car.rider.legs.forEach((leg, k) => { leg.rotation.x = -1.2 + Math.sin(t * 5 + k * Math.PI) * .4; });
            for (let k = 0; k < 3; k++) {
                const age = (t * 1.1 + k / 3 + i * .07) % 1;
                exhaustOffset.set(.3, .24 + age * .4, -2.1 - age * .6).applyAxisAngle(up, car.group.rotation.y);
                dummy.position.copy(car.group.position).add(exhaustOffset); dummy.scale.setScalar(car.active && car.kind !== 'bicycle' ? .06 + age * .11 : 0); dummy.rotation.set(0, 0, 0); dummy.updateMatrix(); exhaust.setMatrixAt(i * 3 + k, dummy.matrix);
            }
        });
        exhaust.instanceMatrix.needsUpdate = true;
        people.forEach(person => {
            if (!person.group.visible) return;
            person.group.position.lerp(person.target, smoothing);
            person.group.rotation.y += Math.atan2(Math.sin(person.yaw - person.group.rotation.y), Math.cos(person.yaw - person.group.rotation.y)) * smoothing;
            const phase = person.phase || 0, walk = person.walking, cycle = phase * (person.role === 'chase' ? 8 : 5.5), workerPose = person.workerPose;
            if (person.role !== 'cyclist') {
                person.legs.forEach((leg, k) => { const x = workerPose ? (k ? workerPose.leg1 : workerPose.leg0) : walk ? Math.sin(cycle + k * Math.PI) * .5 : person.state === 'hopscotch' ? Math.sin(phase * 3 + k) * .55 : Math.sin(phase * .6 + k) * .015; if (leg.rotation.x !== x) leg.rotation.x = x; });
                person.arms.forEach((arm, k) => { const x = workerPose ? (k ? workerPose.arm1 : workerPose.arm0) : walk ? -Math.sin(cycle + k * Math.PI) * .4 : -.08 + Math.sin(phase * .7 + k) * .06; if (arm.rotation.x !== x) arm.rotation.x = x; });
                person.arms.forEach(arm => { if (arm.rotation.z !== 0) arm.rotation.z = 0; });
                person.torso.position.y = workerPose ? workerPose.torsoY : .88 + (walk ? Math.abs(Math.sin(cycle)) * .035 : Math.sin(phase * 1.5) * .008);
            }
            const headY = workerPose ? workerPose.headY : Math.sin(phase * .6) * .16, headZ = workerPose ? workerPose.headZ : Math.sin(phase * .4) * .025;
            if (person.head.rotation.y !== headY || person.head.rotation.z !== headZ) person.head.rotation.set(person.head.rotation.x, headY, headZ);
            person.torso.rotation.x = THREE.MathUtils.lerp(person.torso.rotation.x, !walk && person.state === 'repairing' ? .28 : 0, smoothing);
            if (!walk && person.state === 'repairing') person.arms.forEach((arm, k) => { arm.rotation.x = -1.1 + Math.sin(phase * 2.5 + k) * .13; });
            if (!walk && ['talking', 'greeting'].includes(person.state)) {
                person.arms[1].rotation.x = -.65 + Math.sin(phase * 1.2) * .25;
                person.arms[1].rotation.z = -.2 + Math.sin(phase * .8) * .12;
                person.head.rotation.x = Math.sin(phase * 1.7) * .055;
            } else if (person.head.rotation.x !== 0) person.head.rotation.x = 0;
            if (!walk && person.state === 'seated') { person.group.position.y = .2; person.legs.forEach(leg => { leg.rotation.x = -1.3; }); person.arms[0].rotation.x = -.5 + Math.sin(phase) * .2; }
            if (person.role === 'newsboy' && !walk && /news|selling/i.test(person.state)) { person.arms[1].rotation.x = -1.2 + Math.sin(phase * 1.2) * .3; person.prop.rotation.z = Math.sin(phase) * .1; }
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
            if (person.role === 'officer') { person.arms[0].rotation.z = !walk && /directing|work/i.test(person.state) ? 1.4 + Math.sin(phase * .8) * .2 : 0; }
            if (person.role === 'gardener') { person.prop.rotation.z = person.state === 'watering' ? Math.sin(phase * .5) * .1 : 0; person.arms[1].rotation.x = -.7; person.waterStream.visible = person.state === 'watering'; }
            if (person.role === 'hopscotch' && !walk && /hopscotch|playing/i.test(person.state)) person.group.position.y += Math.max(0, Math.sin(phase * 3)) * .22;
            if (person.role === 'seated' && !walk && /coffee|sitting|conversation/i.test(person.state)) { person.group.position.y = .2; person.legs.forEach(leg => { leg.rotation.x = -1.3; }); person.arms[0].rotation.x = -.5 + Math.sin(phase) * .2; }
            if (person.role === 'postal') {
                const delivering = person.state === 'Delivering a letter', progress = person.actionProgress || 0;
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
        const owner = people[10]; dog.visible = owner.group.visible;
        dog.position.copy(owner.group.position).add(new THREE.Vector3(.65, 0, -.7).applyAxisAngle(new THREE.Vector3(0, 1, 0), owner.group.rotation.y)); dog.rotation.y = owner.group.rotation.y;
        dogLegs.forEach((leg, k) => { leg.rotation.x = owner.walking ? Math.sin(t * 8 + k * Math.PI) * .4 : 0; }); tail.rotation.z = Math.sin(t * 7) * .4;
        const trainLoop = t % 120;
        const arrival = Math.min(1, trainLoop / 42), departure = Math.max(0, (trainLoop - 65) / 55);
        const trainX = data.train?.x ?? (trainLoop < 42 ? -80 + 66 * (2 * arrival - arrival * arrival) : trainLoop < 65 ? -14 : -14 + 154 * departure * departure);
        train.velocity = data.train?.velocity ?? (trainLoop < 42 ? 132 / 42 * (1 - arrival) : trainLoop < 65 ? 0 : 308 / 55 * departure);
        train.group.position.set(trainX, .6, -50); train.group.visible = data.train?.visible ?? trainX < 88;
        if (!data.paused) train.wheels.forEach(w => w.rotation.z -= dt * data.speed * train.velocity / .72);
        train.steam.set(trainX + 3.7, 4.4, -50);
        birds.forEach((bird, i) => {
            const a = t * .12 + bird.phase, local = (t + bird.phase * 3) % bird.period;
            const orbit = new THREE.Vector3(Math.sin(a) * bird.radius, 16 + Math.sin(a * 1.7 + i) * 2 + i * .5, Math.cos(a) * bird.radius);
            const ease = u => { u = Math.max(0, Math.min(1, u)); return u * u * (3 - 2 * u); };
            let perchWeight = 0; bird.state = 'flying';
            if (bird.roof && local >= bird.period - 16) {
                if (local < bird.period - 12) { perchWeight = ease((local - bird.period + 16) / 4); bird.state = 'landing'; }
                else if (local < bird.period - 4) { perchWeight = 1; bird.state = 'perched'; }
                else { perchWeight = 1 - ease((local - bird.period + 4) / 4); bird.state = 'departing'; }
            }
            bird.group.position.copy(orbit).lerp(bird.perch, perchWeight);
            const yaw = Math.atan2(Math.cos(a), -Math.sin(a)), perchYaw = .5 + bird.phase;
            const desiredYaw = yaw + Math.atan2(Math.sin(perchYaw - yaw), Math.cos(perchYaw - yaw)) * perchWeight;
            bird.group.rotation.y += Math.atan2(Math.sin(desiredYaw - bird.group.rotation.y), Math.cos(desiredYaw - bird.group.rotation.y)) * (1 - Math.exp(-dt * 6));
            const wingAngle = Math.sin(t * 7 + bird.phase) * .65 * (1 - perchWeight) + Math.sin(t * 1.2 + bird.phase) * .025 * perchWeight + perchWeight * .08;
            bird.wings.forEach((wing, k) => { wing.rotation.z = wingAngle * (k ? -1 : 1); });
        });
        let smokeIndex = 0;
        for (const emitter of [...emitters, { position: train.steam, phase: 0, kind: 'train' }]) for (let k = 0; k < 8; k++) {
            const age = ((t * (emitter.kind === 'train' ? .45 : .18) + emitter.phase + k / 8) % 1);
            dummy.position.copy(emitter.position).add(new THREE.Vector3(age * 2.1 + Math.sin(age * 6 + k) * .15, age * (emitter.kind === 'grate' ? 2 : 5), age * .6));
            dummy.rotation.set(age, age, 0); dummy.scale.setScalar(.15 + age * (emitter.kind === 'train' ? 1.15 : .7)); dummy.updateMatrix(); smoke.setMatrixAt(smokeIndex++, dummy.matrix);
        }
        smoke.instanceMatrix.needsUpdate = true;
        for (let i = 0; i < 96; i++) {
            const water = world.water[i % world.water.length], u = (t * .5 + i / 96) % 1;
            dummy.position.copy(water.curve.getPoint(u)).add(new THREE.Vector3(2, .45, 1.5)); dummy.scale.setScalar(.5 + Math.sin(i + t * 3) * .3); dummy.rotation.set(0, 0, 0); dummy.updateMatrix(); sparkles.setMatrixAt(i, dummy.matrix);
        }
        sparkles.instanceMatrix.needsUpdate = true;
        const gardener = people[4]; gardener.group.updateMatrixWorld(true);
        droplets.count = gardener.group.visible && gardener.state === 'watering' ? 12 : 0;
        for (let k = 0; k < droplets.count; k++) {
            const age = (t * 2.2 + k / 12) % 1;
            dummy.position.copy(gardener.prop.localToWorld(new THREE.Vector3(.48 + age * .24, -.13 - age * age * .54, .05 + Math.sin(k * 2.4) * age * .06)));
            dummy.scale.setScalar(.7 + age * .25); dummy.rotation.set(0, 0, 0); dummy.updateMatrix(); droplets.setMatrixAt(k, dummy.matrix);
        }
        droplets.instanceMatrix.needsUpdate = true;
        if (rain.visible && !data.paused) {
            const delta = dt * data.speed * 18;
            if (gpuRain) gpuRain.step(delta); else cpuRain(delta);
        }
        headlight.emissiveIntensity = .1 + night * 2.4; tailLight.emissiveIntensity = .15 + night * .7;
    };
    return life;
}

// Animated model transforms stay articulated while repeated parts draw in shared batches.
export function batchAnimatedModels(scene, roots) {
    const batches = new Map(), sources = [], nodes = [];
    for (const root of roots) {
        root.updateMatrixWorld(true);
        const collect = (object, parent) => {
            const node = { object, parent, transform: new Float64Array(10).fill(NaN), autoUpdate: object.matrixAutoUpdate, visible: false, changed: true, slot: -1, batch: null, end: 0 };
            nodes.push(node);
            if (object.isMesh && !object.isInstancedMesh && !Array.isArray(object.material)) {
                const key = object.geometry.uuid + ':' + object.material.uuid;
                if (!batches.has(key)) batches.set(key, { geometry: object.geometry, material: object.material, capacity: 0 });
                node.batch = batches.get(key); node.batch.capacity++; sources.push(object);
            }
            for (const child of object.children) collect(child, node);
            node.end = nodes.length;
        };
        collect(root, null);
        root.removeFromParent();
    }
    const group = new THREE.Group(); scene.add(group);
    for (const batch of batches.values()) {
        const instance = new THREE.InstancedMesh(batch.geometry, batch.material, batch.capacity);
        instance.instanceMatrix.setUsage(THREE.DynamicDrawUsage); instance.frustumCulled = false; instance.castShadow = true; instance.receiveShadow = true;
        group.add(instance); batch.instance = instance;
    }
    const update = () => {
        for (const batch of batches.values()) { batch.count = 0; batch.dirty = false; }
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
            if (batch) {
                const slot = batch.count++;
                if (node.changed || node.slot !== slot) {
                    batch.instance.setMatrixAt(slot, object.matrixWorld); batch.dirty = true;
                }
                node.slot = slot;
            }
        }
        for (const batch of batches.values()) {
            batch.instance.count = batch.count; batch.instance.visible = batch.count > 0;
            if (batch.dirty) batch.instance.instanceMatrix.needsUpdate = true;
        }
    };
    update(); return { update, group, count: batches.size, sources };
}
