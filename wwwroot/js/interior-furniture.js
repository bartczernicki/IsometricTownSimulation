import * as THREE from 'three';
import { beam, box, canvasTexture, cylinder, mesh, rounded, sphere, text } from './world.js';

const walnut = '#633924', oak = '#91603e', maple = '#be8451', pine = '#dba973';
const iron = '#314344', steel = '#798b84', nickel = '#c6cdc2', brass = '#dcaa53';
const tile = '#427771', jade = '#82aca0', ivory = '#f5e6bf', milk = '#fff8df';
const red = '#bb4735', wine = '#86352f', moss = '#507549', navy = '#294665';
const sides = [-1, 1], right = Math.PI / 2;
const bindings = [navy, wine, '#977941', '#387265', ivory, '#a15432', '#684358'];

function group(parent, x, y, z, yaw = 0) {
    const item = new THREE.Group();
    item.position.set(x, y, z);
    item.rotation.y = yaw;
    parent.add(item);
    return item;
}

function chair(p, room, slot, color = oak, width = .77, upholstered = false) {
    const seat = group(p, slot.x, 0, slot.z, slot.yaw);
    const y = slot.seat - room.floor;
    for (const s of sides) {
        const x = (width / 2 - .086) * s;
        box(seat, walnut, x, y / 2 + .19, -.285, .073, y + .38, .073);
        box(seat, walnut, x, y / 2, .252, .073, y, .073);
        if (upholstered) box(seat, maple, x, y + .163, -.07, .09, .076, .56);
    }
    if (upholstered) {
        rounded(seat, color, 0, y - .096, 0, width, .19, .668);
        rounded(seat, color, 0, y + .266, -.34, width, .676, .134).rotation.x = -.097;
        box(seat, brass, 0, y + .58, -.31, width - .102, .025, .027);
    } else {
        box(seat, color, 0, y - .05, 0, width, .101, .652);
        for (const h of [.19, .34]) box(seat, color, 0, y + h, -.32, width, .119, .058);
    }
    return seat;
}

function stool(p, room, slot, color) {
    const y = slot.seat - room.floor;
    const base = group(p, slot.x, 0, slot.z);
    cylinder(base, steel, 0, .042, 0, .244, .084);
    cylinder(base, nickel, 0, y / 2, 0, .078, y - .04);
    cylinder(base, steel, 0, y - .122, 0, .328, .081);
    cylinder(base, color, 0, y - .055, 0, .315, .11);
}

function table(p, x, z, w, d, h = .86, color = maple) {
    const top = group(p, x, 0, z);
    for (const a of sides) for (const b of sides)
        box(top, walnut, a * (w / 2 - .087), (h - .074) / 2, b * (d / 2 - .083), .079, h - .074, .079);
    box(top, color, 0, h - .043, 0, w, .086, d);
    return top;
}

function counter(p, x, z, width, depth = .8, color = oak, top = pine, h = 1) {
    const c = group(p, x, 0, z);
    box(c, walnut, 0, .066, 0, width - .22, .13, depth - .19);
    box(c, color, 0, h / 2, 0, width - .119, h - .18, depth - .078);
    box(c, top, 0, h - .056, 0, width, .112, depth);
    for (const y of [.18, h - .178]) box(c, brass, 0, y, depth / 2 - .032, width - .1, .03, .026);
    const n = Math.max(1, Math.round(width / 1.2));
    for (let i = 1; i < n; i++)
        box(c, walnut, width * (i / n - .5), h / 2, depth / 2 - .024, .035, h - .37, .032);
    return c;
}

function register(p, x, y, z) {
    const till = group(p, x, y, z);
    box(till, walnut, 0, .075, 0, .695, .15, .52);
    box(till, brass, 0, .083, .261, .25, .054, .038);
    rounded(till, tile, 0, .282, -.042, .584, .329, .348);
    box(till, brass, 0, .34, .13, .473, .14, .032);
    box(till, iron, 0, .34, .15, .429, .102, .018);
    for (const k of [-1, 0, 1]) box(till, ivory, k * .104, .34, .161, .068, .067, .009);
    box(till, steel, 0, .495, -.052, .333, .22, .124);
    box(till, ivory, 0, .5, .015, .248, .124, .017);
    cylinder(till, brass, .324, .273, 0, .037, .152, right);
    sphere(till, walnut, .405, .274, 0, .057);
}

function bottle(p, x, y, z, color, h = .332) {
    const item = group(p, x, y, z);
    cylinder(item, color, 0, h * .35, 0, .085, h * .7);
    cylinder(item, ivory, 0, h * .35, 0, .086, h * .262);
    cylinder(item, color, 0, h * .838, 0, .044, h * .325);
    cylinder(item, brass, 0, h, 0, .05, .029);
}

function plate(p, x, y, z, pie = false) {
    cylinder(p, milk, x, y + .022, z, .187, .044);
    cylinder(p, pie ? '#b56236' : '#d7974b', x, y + .065, z, .15, .053);
    sphere(p, pie ? milk : moss, x + .032, y + .111, z, .063, .049, .053);
}

function mug(p, x, y, z, color = milk) {
    cylinder(p, color, x, y + .101, z, .097, .202);
    cylinder(p, '#4b261b', x, y + .204, z, .078, .009);
    mesh(p, 'torus', color, x + .111, y + .111, z, .055, .059, .086);
}

function book(p, x, y, z, k, angle = 0) {
    const cover = group(p, x, y, z, angle);
    box(cover, bindings[k % bindings.length], 0, .044, 0, .401, .088, .276);
    box(cover, ivory, .009, .044, .007, .39, .061, .269);
    box(cover, brass, 0, .09, -.031, .175, .007, .043);
}

function clock(p, x, y, z) {
    cylinder(p, walnut, x, y, z, .41, .115).rotation.x = right;
    cylinder(p, milk, x, y, z + .062, .357, .028).rotation.x = right;
    for (let i = 0; i < 12; i++) {
        const a = i * Math.PI / 6;
        box(p, iron, x + .301 * Math.sin(a), y + .301 * Math.cos(a), z + .081, .019, .055, .019).rotation.z = -a;
    }
    beam(p, iron, [x, y, z + .107], [x - .144, y + .075, z + .107], .019);
    beam(p, iron, [x, y, z + .109], [x + .179, y + .16, z + .109], .011);
}

function cinema(room, p) {
    const scarlet = '#af3631';
    for (const slot of room.stations) {
        if (!slot.seat) continue;
        chair(p, room, slot, scarlet, 1.04, true);
    }
    // A little monochrome travelogue painted for the Bijou screen.
    const postcard = canvasTexture(960, 368, ctx => {
        const sky = ctx.createLinearGradient(0, 0, 0, 355);
        sky.addColorStop(0, '#6d7e87');
        sky.addColorStop(1, '#fff5d5');
        ctx.fillStyle = sky;
        ctx.fillRect(0, 0, 960, 368);
        function circle(x, y, radius, fill) {
            ctx.fillStyle = fill;
            ctx.beginPath();
            ctx.arc(x, y, radius, 0, Math.PI * 2);
            ctx.fill();
        }
        circle(703, 107, 58, '#fff6d1');
        for (let row = 0; row < 3; row++) {
            ctx.fillStyle = ['#839193', '#556c70', '#374950'][row];
            ctx.beginPath();
            ctx.moveTo(0, 368);
            for (let x = 0; x <= 990; x += 45)
                ctx.lineTo(x, 161 + row * 51 + 44 * Math.sin(x * .013 + row) + 14 * Math.cos(x * .053 - row));
            ctx.lineTo(960, 368);
            ctx.fill();
        }
        const ink = '#202b30';
        ctx.fillStyle = ink;
        ctx.fillRect(0, 266, 960, 12);
        for (let i = 0; i < 11; i++) {
            ctx.fillRect(96 * i, 275, 11, 100);
            ctx.fillRect(96 * i - 11, 275, 33, 16);
        }
        for (let i = 0; i < 4; i++) {
            const x = 51 + 134 * i;
            ctx.fillStyle = ink;
            ctx.fillRect(x, 202, 123, 49);
            ctx.fillRect(x - 5, 196, 133, 7);
            ctx.fillStyle = '#ffefb8';
            for (let j = 0; j < 7; j++) ctx.fillRect(x + 6 + j * 16, 211, 10, 16);
            for (const k of [17, 107]) circle(x + k, 255, 11, ink);
        }
        ctx.fillRect(586, 179, 63, 71);
        ctx.fillRect(634, 201, 92, 49);
        ctx.fillRect(701, 170, 20, 38);
        ctx.fillRect(696, 165, 30, 8);
        ctx.fillStyle = '#ffefb8';
        ctx.fillRect(597, 189, 24, 21);
        for (const x of [607, 650, 696]) circle(x, 247, 19, ink);
        for (let i = 0; i < 13; i++) circle(710 - i * (16 + i), 149 - i * 7, 14 + i * 1.7, '#edead8a0');
        for (const x of [0, 937]) {
            ctx.fillStyle = ink;
            ctx.fillRect(x, 0, 23, 368);
            ctx.fillStyle = '#d0cdbe';
            for (let y = 6; y < 368; y += 25) ctx.fillRect(x + 7, y, 9, 14);
        }
    });
    const screen = new THREE.MeshBasicMaterial({ map: postcard });
    box(p, iron, 0, 3.03, -4.57, 10.38, 4.12, .224);
    box(p, '#bebeb7', 0, 3.03, -4.452, 10.05, 3.85, .017);
    mesh(p, 'plane', screen, 0, 3.03, -4.426, 10.05, 3.85);
    box(p, walnut, 0, .192, -3.68, 14.26, .381, 1.73);
    box(p, brass, 0, .343, -2.809, 14.22, .044, .051);
    for (const s of sides) {
        for (let k = 0; k < 6; k++)
            cylinder(p, k % 2 ? '#862735' : '#ba4041', s * (5.45 + k * .377), 2.86, -4.28, .257, 4.992);
        for (const y of [1.77, 1.88]) box(p, brass, s * 6.4, y, -4.022, 2.4, .053, .053);
        for (const x of [1.1, 7.16]) box(p, brass, s * x, .008, .4, .055, .015, 6.42);
        for (const z of [-1.21, .647, 2.395]) sphere(p, room.lamps, s * 7.13, .411, z, .072, .084, .125);
    }
    for (let k = -6; k <= 6; k++) sphere(p, scarlet, k * .82, 5.37, -4.25, .526, .326, .239);
    // The cone originates at the projector lens. One additive surface
    // catches the light without a new point light or a post-process pass.
    const projector = group(p, -6.72, 0, 4.51);
    cylinder(projector, iron, 0, 1.492, 0, .076, 2.984);
    box(projector, iron, 0, 3, 0, .513, .51, .74);
    for (const z of [-.22, .307]) {
        cylinder(projector, steel, 0, 3.398, z, .264, .28, right);
        cylinder(projector, iron, 0, 3.398, z, .083, .31, right);
    }
    cylinder(projector, brass, 0, 3, -.455, .159, .238).rotation.x = right;
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute('position', new THREE.Float32BufferAttribute([
        -6.72, 3, 3.93, -4.99, 4.91, -4.42, 4.99, 4.91, -4.42,
        -6.72, 3, 3.93, 4.99, 4.91, -4.42, 4.99, 1.15, -4.42
    ], 3));
    const light = new THREE.MeshBasicMaterial({ color: '#fff5be', transparent: true, opacity: .046,
        blending: THREE.AdditiveBlending, side: THREE.DoubleSide, depthWrite: false });
    p.add(new THREE.Mesh(geometry, light));
    room.show = open => {
        light.visible = open;
        screen.visible = open;
        screen.color.setScalar(1.27);
    };
}

function jukebox(p, room) {
    const boxTop = group(p, -6.67, 0, 1.75, right);
    rounded(boxTop, walnut, 0, .825, 0, 1.424, 1.647, .772);
    cylinder(boxTop, walnut, 0, 1.61, 0, .711, .749).rotation.x = right;
    for (const [r, mat, z] of [[.626, brass, .387], [.568, red, .415], [.49, room.lamps, .443], [.414, iron, .464]])
        cylinder(boxTop, mat, 0, 1.61, z, r, .052).rotation.x = right;
    for (const side of sides) {
        cylinder(boxTop, room.lamps, side * .543, .902, .402, .077, 1.527);
        box(boxTop, brass, side * .35, .644, .43, .047, 1.048, .041);
    }
    box(boxTop, tile, 0, .69, .418, .694, .758, .051);
    for (let i = -3; i <= 3; i++) box(boxTop, brass, i * .095, .68, .456, .029, .696, .034);
    box(boxTop, ivory, 0, 1.46, .487, .712, .45, .042);
    for (let i = -2; i <= 2; i++) box(boxTop, wine, 0, 1.47 + i * .079, .51, .574, .021, .011);
    for (let i = -4; i <= 4; i++) sphere(boxTop, i % 2 ? brass : milk, i * .076, 1.132, .509, .026);
}

function diner(room, p) {
    counter(p, 0, -.83, 11.87, .758, tile, nickel, 1.036);
    box(p, red, 0, 1.056, -.83, 11.88, .038, .755);
    box(p, ivory, 0, 1.081, -.83, 11.81, .029, .721);
    counter(p, -1.01, -2.705, 10.84, .579, steel, nickel, .98);
    box(p, iron, -2.28, 1.018, -2.643, 2.58, .081, .529);
    for (const x of [-2.84, -2.32, -1.8]) {
        cylinder(p, '#7f4129', x, 1.1, -2.632, .169, .081);
        box(p, '#e7a539', x, 1.157, -2.636, .302, .035, .297, .32);
    }
    box(p, steel, -2.28, 2.697, -2.695, 2.886, .408, .626);
    box(p, nickel, -2.28, 2.45, -2.667, 3.227, .113, .839);
    for (const x of [1.1, 1.6, 2.1]) {
        cylinder(p, nickel, x, 1.355, -2.683, .219, .749);
        cylinder(p, iron, x, 1.731, -2.683, .225, .051);
        cylinder(p, iron, x, 1.182, -2.423, .047, .179).rotation.x = right;
    }
    text(p, 'HOT COFFEE', 1.689, 2.624, -2.97, 3.16, .704, '#fff1c2', '#8c3e33', { serif: true });
    clock(p, 3.66, 2.37, -2.925);
    register(p, 5.26, 1.099, -.85);
    for (const slot of room.stations) {
        if (!slot.seat) continue;
        if (slot.z > 1) chair(p, room, slot, red, 1.202, true);
        else {
            stool(p, room, slot, red);
            plate(p, slot.x, 1.096, -.702);
            mug(p, slot.x + .363, 1.096, -.814);
        }
    }
    for (const x of [-4.74, 4.74]) {
        const h = .877;
        table(p, x, 1.1, .757, 1.215, h, milk);
        for (const side of sides) {
            plate(p, x + .19 * side, h, 1.04);
            bottle(p, x + .106 * side, h, 1.526, side < 0 ? red : brass, .249);
        }
    }
    jukebox(p, room);
}

function school(room, p) {
    box(p, walnut, 0, 2.19, -4.397, 7.41, 2.5, .17);
    box(p, '#264e41', 0, 2.19, -4.302, 7.204, 2.302, .06);
    box(p, oak, 0, 1.024, -4.189, 7.505, .079, .263);
    text(p, 'Aa   Bb   Cc   Dd   Ee', 0, 2.66, -4.26, 6.7, .69, milk, '#264e41', { border: false, serif: true });
    text(p, '5 + 6 = 11      3 × 4 = 12', 0, 1.837, -4.26, 6.45, .629, milk, '#264e41', { border: false });
    box(p, ivory, .9, 1.086, -4.159, .213, .034, .047);
    box(p, steel, 2.49, 1.114, -4.173, .38, .098, .16);
    clock(p, 4.61, 2.67, -4.423);
    const globe = group(p, -4.789, .94, -2.468);
    cylinder(globe, walnut, 0, .039, 0, .247, .078);
    cylinder(globe, brass, 0, .174, 0, .059, .27);
    sphere(globe, '#528492', 0, .567, 0, .356);
    for (const side of sides) sphere(globe, moss, side * .132, .585 + side * .111, .253, .135, .147, .076);
    mesh(globe, 'torus', brass, 0, .567, 0, .418, .418, .131).rotation.y = .62;
    table(p, -3.917, -2.446, 2.445, .652, .94);
    book(p, -3.653, .94, -2.459, 0, -.15);
    sphere(p, red, -3.197, 1.066, -2.452, .139, .124, .131);
    for (const [i, slot] of room.stations.entries()) {
        if (!slot.seat) continue;
        chair(p, room, slot, maple, .648);
        const z = slot.z - .564;
        table(p, slot.x, z, .936, .442, .708, pine);
        book(p, slot.x - .074, .708, z, i, (i % 3 - 1) * .167);
        box(p, brass, slot.x + .283, .725, z, .028, .029, .294, .147);
    }
}

function framedPane(p, x, y, z, width, h, cloth) {
    box(p, ivory, x, y, z, width + .21, h + .24, .091);
    box(p, '#709395', x, y, z + .052, width, h, .027);
    for (const s of sides) {
        box(p, ivory, x + s * width * .233, y, z + .082, .049, h, .028);
        box(p, cloth, x + s * width * .485, y, z + .134, .196, h + .326, .088);
        box(p, brass, x + s * width * .485, y - .237, z + .184, .207, .061, .025);
    }
    box(p, ivory, x, y, z + .081, width, .058, .045);
    box(p, oak, x, y - h / 2 - .111, z + .092, width + .373, .124, .202);
    box(p, cloth, x, y + h / 2 + .1, z + .121, width + .31, .229, .13);
}

function rug(p, x, z, w, d, color) {
    box(p, color, x, .011, z, w, .022, d);
    for (const s of sides) {
        box(p, ivory, x, .026, z + s * (d / 2 - .12), w - .202, .01, .037);
        box(p, ivory, x + s * (w / 2 - .12), .026, z, .037, .01, d - .202);
        for (let a = 0; a < 8; a++) box(p, ivory, x + s * w / 2, .011, z + d * (a - 3.5) / 8, .143, .019, .054);
    }
}

function tap(p, x, y, z) {
    cylinder(p, nickel, x, y + .17, z, .031, .34);
    beam(p, nickel, [x, y + .329, z], [x, y + .329, z + .216], .032);
    cylinder(p, nickel, x, y + .287, z + .219, .037, .112);
}

function cottage(room, p) {
    const index = Number(room.site.at(-1));
    const upholstery = [tile, '#ae5542', navy][index];
    const kitchen = [jade, '#dbbc6b', '#7fa4b3'][index];
    // Two twin bedrooms with a washroom between them. The low dividers
    // expose the beds without hiding the front room behind full-height walls.
    for (const side of sides) {
        const x = 2.85 * side;
        for (const s of sides) {
            box(p, kitchen, x + s * .815, 2.445, -3.693, .194, 1.88, .089);
            box(p, brass, x + s * .815, 2.208, -3.643, .207, .061, .025);
        }
        box(p, kitchen, x, 3.312, -3.691, 1.981, .229, .13);
        box(p, '#ead6ab', 1.089 * side, .662, -2.17, .144, 1.32, 3.194);
        box(p, oak, 1.089 * side, 1.327, -2.17, .181, .069, 3.238);
        for (const center of [1.667, 4.058]) {
            box(p, '#ead6ab', center * side, .39, -.574, 1.139, .778, .141);
            box(p, oak, center * side, .788, -.574, 1.162, .055, .158);
        }
        box(p, oak, x, .29, -3.163, .645, .582, .566);
        box(p, pine, x, .605, -3.163, .705, .074, .599);
        sphere(p, brass, x, .443, -2.87, .045);
        cylinder(p, brass, x, .818, -3.179, .048, .354);
        cylinder(p, room.lamps, x, 1.036, -3.179, .202, .26);
        rug(p, x, -1.906, .697, 1.458, upholstery);
    }
    for (const [i, slot] of room.stations.entries()) {
        const { x, z, top } = slot.bed;
        const y = top - room.floor;
        const fabric = [upholstery, red, '#4e7763', '#567b9a'][(i + index) % 4];
        box(p, walnut, x, .579, z - 1.218, 1.282, 1.163, .142);
        box(p, maple, x, 1.168, z - 1.218, 1.329, .094, .163);
        box(p, oak, x, y - .356, z, 1.253, .233, 2.409);
        rounded(p, milk, x, y - .13, z, 1.198, .26, 2.424);
        rounded(p, ivory, x, y + .061, z - .898, .779, .139, .417);
        box(p, fabric, x, y + .008, z + .357, 1.222, .026, 1.686);
        for (const side of sides) {
            box(p, fabric, x + side * .603, y - .127, z + .357, .024, .296, 1.688);
            box(p, ivory, x, y + .029, z + .347 + side * .606, 1.225, .012, .078);
            box(p, walnut, x + side * .538, .114, z + 1.06, .109, .236, .12);
        }
    }
    // Enamel tub, cistern, pedestal basin and a mirrored medicine chest.
    box(p, '#95bbb5', 0, .028, -2.119, 2.071, .056, 3.212);
    box(p, ivory, 0, 1.92, -3.697, 1.24, 1.262, .162);
    box(p, '#88b1b4', 0, 1.928, -3.601, 1.055, 1.06, .054);
    rounded(p, milk, -.532, .36, -2.403, .865, .637, 1.985);
    rounded(p, '#9fc2bf', -.532, .686, -2.403, .662, .041, 1.81);
    tap(p, -.532, .688, -3.275);
    rounded(p, ivory, .524, .643, -3.246, .629, .603, .24);
    cylinder(p, milk, .524, .259, -2.828, .307, .461);
    cylinder(p, '#6a8f8d', .524, .494, -2.828, .204, .029);
    cylinder(p, milk, .534, .382, -1.32, .136, .696);
    sphere(p, ivory, .534, .79, -1.32, .381, .122, .311);
    tap(p, .534, .831, -1.566);

    rug(p, -2.784, 1.834, 2.791, 2.894, index === 1 ? tile : '#a24c3e');
    const couch = group(p, -3.82, 0, 1.807, right);
    rounded(couch, upholstery, 0, .222, 0, 2.904, .34, .897);
    rounded(couch, upholstery, 0, .692, -.369, 2.891, .844, .205);
    for (const s of sides) {
        rounded(couch, upholstery, s * .671, .453, 0, 1.269, .157, .754);
        rounded(couch, upholstery, s * 1.386, .563, 0, .211, .608, .937);
        sphere(couch, brass, s * .671, .896, -.263, .043, .048, .024);
    }
    table(p, -2.53, 1.814, .737, .679, .526);
    book(p, -2.572, .53, 1.76, index, .236);
    const radio = group(p, -1.13, 0, 3.299, Math.PI);
    rounded(radio, walnut, 0, .568, 0, .984, 1.123, .533);
    box(radio, pine, 0, .48, .276, .763, .576, .055);
    for (let i = -3; i <= 3; i++) box(radio, oak, .108 * i, .481, .309, .038, .539, .033);
    for (const s of sides) sphere(radio, brass, .32 * s, .927, .303, .073);
    box(radio, room.lamps, 0, .925, .284, .408, .116, .044);
    // A compact galley along the right wall leaves the middle hallway clear.
    const run = group(p, 4.092, 0, 1.681, -right);
    counter(run, .473, 0, 2.579, .797, kitchen, ivory, .944);
    rounded(run, milk, -1.301, 1.022, 0, .968, 2.022, .894);
    box(run, steel, -1.301, 1.399, .457, .916, .042, .035);
    box(run, nickel, -1.645, 1.051, .477, .067, .335, .077);
    box(run, steel, -.195, .965, 0, .771, .05, .598);
    tap(run, -.195, .975, -.328);
    for (const x of [.85, 1.325]) for (const z of [-.157, .157])
        cylinder(run, iron, x, .973, z, .135, .05);
    cylinder(run, wine, .85, 1.082, .157, .182, .189);
    cylinder(run, milk, .85, 1.191, .157, .186, .037);
    table(p, 2.08, 1.734, 1.143, .796, .886, ivory);
    for (const slot of room.stations.slice(2)) chair(p, room, slot);
    for (const s of sides) {
        plate(p, 2.013, .886, 1.734 + .19 * s);
        mug(p, 2.398, .886, 1.734 + .21 * s, kitchen);
    }
}

function luggage(p, x, y, z, color = oak, yaw = 0) {
    const caseBody = group(p, x, y, z, yaw);
    rounded(caseBody, color, 0, .278, 0, .914, .556, .422);
    for (const s of sides) {
        box(caseBody, walnut, .302 * s, .286, 0, .063, .555, .429);
        box(caseBody, brass, .302 * s, .376, .223, .089, .075, .029);
        box(caseBody, brass, .156 * s, .598, 0, .039, .111, .055);
    }
    box(caseBody, walnut, 0, .65, 0, .337, .047, .069);
    box(caseBody, ivory, -.126, .218, .226, .154, .113, .023).rotation.z = .207;
}

function railway(room, p) {
    counter(p, 0, -2.08, 5.94, .823, oak, pine);
    for (const side of sides) {
        const x = side * 1.25;
        box(p, walnut, x, 2.313, -2.08, 2.42, .135, .16);
        for (let i = -6; i <= 6; i++) {
            const height = Math.abs(i) < 3 ? .841 : 1.268;
            cylinder(p, brass, x + i * .179, 2.261 - height / 2, -2.08, .017, height);
        }
        for (const shift of sides) box(p, walnut, x + shift * 1.17, 1.69, -2.08, .127, 1.371, .166);
        text(p, side < 0 ? 'TICKETS' : 'BAGGAGE', x, 2.57, -1.982, 2.4, .508,
            ivory, tile, { serif: true });
        box(p, milk, x, 1.036, -1.941, .411, .071, .247);
        const bench = group(p, side * 4.41, 0, 1.36, Math.PI);
        for (const s of sides) {
            box(bench, iron, s * 1.54, .285, 0, .104, .538, .571);
            box(bench, iron, s * 1.54, .778, -.319, .097, .75, .071);
        }
        for (const row of [-1, 0, 1]) {
            box(bench, maple, 0, .486, row * .219, 3.86, .104, .204);
            box(bench, oak, 0, .921 + row * .168, -.32, 3.861, .147, .074);
        }
        luggage(p, 6.79 * side, 0, -1.17, wine, -.112 * side);
        luggage(p, 6.62 * side, 0, -.618, maple, .179 * side);
        luggage(p, 5.624 * side, 0, -1.087, navy, .245 * side);
    }
    clock(p, 0, 3.428, -3.844);
    text(p, 'DEPARTURES\nCHICAGO   3:15', 4.81, 2.326, -3.908, 4.396, 1.681, ivory, iron, { meter: true });
    framedPane(p, -4.812, 2.246, -3.945, 3.137, 1.949, jade);
}

function scale(p, x, y, z) {
    const base = group(p, x, y, z);
    box(base, tile, 0, .082, 0, .742, .16, .517);
    cylinder(base, tile, 0, .374, 0, .303, .325).rotation.x = right;
    cylinder(base, ivory, 0, .374, .174, .239, .037).rotation.x = right;
    box(base, red, .038, .431, .205, .026, .219, .021).rotation.z = -.576;
    cylinder(base, nickel, 0, .69, 0, .382, .079);
    sphere(base, moss, -.117, .821, .033, .11);
    sphere(base, red, .109, .833, -.086, .114);
}

function produce(p, x, z, w, d, type = 0) {
    const display = group(p, x, 0, z);
    box(display, oak, 0, .346, 0, w, .693, d);
    for (const y of [.183, .421, .664, .787]) {
        for (const s of sides) {
            box(display, pine, s * w / 2, y, 0, .067, .128, d + .048);
            box(display, maple, 0, y, s * d / 2, w, .128, .06);
        }
    }
    const colors = [['#bd402e', '#d04d2a'], ['#9fba53', '#749e45'], ['#edac3b', '#ed913b'], ['#b86338', '#cb8d51']];
    const nx = Math.max(2, Math.floor(w / .321)), nz = Math.floor(d / .328);
    for (let i = 0; i < nx; i++) for (let j = 0; j < nz; j++) {
        const offset = (i * 17 + j * 5) % 3;
        const fx = ((i + .5) / nx - .5) * w, fz = ((j + .5) / nz - .5) * d;
        sphere(display, colors[type][offset % 2], fx, .827 + .029 * offset, fz, .157, .138, .143);
        if (type < 2 && i % 2 === j % 2) sphere(display, moss, fx + .032, .97 + .029 * offset, fz, .074, .032, .036);
    }
}

function market(room, p) {
    if (room.site === 'cooperative') {
        counter(p, .58, -1.949, 1.846, .485);
        scale(p, 1.015, 1, -1.938);
        text(p, 'SUNRISE', 0, 2.693, -3.709, 2.66, .61, ivory, tile, { serif: true });
        for (const side of sides) {
            produce(p, side * 1.48, -.563, .492, 1.464, side < 0 ? 1 : 2);
            produce(p, side * 1.48, 1.431, .492, 1.483, side < 0 ? 3 : 0);
        }
        return;
    }
    counter(p, 0, -2.302, 5.461, .786, tile);
    scale(p, -1.409, 1, -2.294);
    register(p, 1.376, 1, -2.285);
    text(p, 'FARM FRESH', 0, 2.769, -4.709, 5.29, .79, milk, tile, { serif: true });
    for (const s of sides) {
        produce(p, s * 3.356, .26, 1.296, 1.484, s < 0 ? 1 : 0);
        produce(p, s * 3.356, 2.24, 1.296, 1.484, s < 0 ? 3 : 2);
        framedPane(p, s * 4.041, 2.258, -4.697, 1.97, 1.744, jade);
        for (const z of [-2.61, -.462, 1.677]) produce(p, s * 5.87, z, .681, 1.848, s < 0 ? 2 : 1);
    }
}

function shelves(p, x, z, width, rows, stock, yaw = 0) {
    const c = group(p, x, 0, z, yaw);
    const pitch = .591;
    const h = .761 + rows * pitch;
    box(c, walnut, 0, h / 2, -.183, width, h, .106);
    box(c, oak, 0, .338, 0, width, .676, .452);
    for (const s of sides) {
        box(c, maple, s * (width / 2 - .038), h / 2, 0, .075, h, .451);
        sphere(c, brass, s * .19, .472, .247, .039);
    }
    for (let i = 0; i <= rows; i++) {
        const y = .734 + i * pitch;
        box(c, maple, 0, y - .038, 0, width + .082, .074, .531);
        if (i === rows) break;
        const n = Math.floor((width - .112) / (stock === 'books' ? .172 : stock === 'bottles' ? .293 : .397));
        const step = (width - .167) / n;
        for (let j = 0; j < n; j++) {
            const left = (j - (n - 1) / 2) * step;
            const k = i * 13 + j * 5;
            const height = .354 + .038 * (k % 5);
            const color = bindings[k % bindings.length];
            switch (stock) {
                case 'books':
                    box(c, color, left, y + height / 2, .052, step * .938, height, .324);
                    box(c, k % 3 ? brass : milk, left, y + height * .66, .218, step * .744, .028, .015);
                    break;
                case 'bottles':
                    bottle(c, left, y, .084, [jade, '#a46132', moss, milk, tile][(j + 2 * i) % 5], height);
                    break;
                case 'paint':
                    cylinder(c, color, left, y + .174, .054, .171, .347);
                    cylinder(c, nickel, left, y + .354, .054, .176, .043);
                    box(c, ivory, left, y + .167, .218, .171, .108, .032);
                    break;
                default:
                    box(c, color, left, y + height / 2, .063, step * .884, height, .323);
                    box(c, color === ivory ? tile : ivory, left, y + height * .61, .226, step * .651, .103, .019);
            }
        }
    }
}

function bread(p, x, y, z, yaw, seed) {
    const loaf = group(p, x, y, z, yaw);
    sphere(loaf, ['#d39047', '#c77c35', '#dba45a'][seed % 3], 0, .116, 0, .157, .124, .29);
    for (const mark of [-.131, 0, .131])
        box(loaf, '#f3d58d', 0, .236 - Math.abs(mark) * .18, mark, .132, .012, .023, .516);
}

function breadRack(p, x, z, yaw = 0) {
    const rack = group(p, x, 0, z, yaw);
    for (const s of sides) for (const t of sides)
        box(rack, walnut, s * 1.097, 1.324, t * .255, .084, 2.646, .084);
    for (let i = 0; i < 4; i++) {
        const y = .468 + i * .566;
        const shelf = group(rack, 0, y, 0);
        shelf.rotation.x = .12;
        box(shelf, pine, 0, 0, 0, 2.214, .077, .697);
        box(shelf, maple, 0, .089, .333, 2.221, .149, .041);
        for (let j = 0; j < 5; j++) bread(shelf, (j - 2) * .398, .046, -.013, (j % 3 - 1) * .111, i + j);
    }
}

function bakery(room, p) {
    const oven = group(p, -2.19, 0, -3.603);
    rounded(oven, iron, 0, 1.403, 0, 2.885, 2.805, .742);
    cylinder(oven, steel, .789, 3.338, 0, .217, 1.26);
    for (const y of [.962, 2.085]) {
        rounded(oven, steel, 0, y, .389, 2.505, .945, .143);
        box(oven, walnut, 0, y, .469, 2.175, .595, .035);
        for (let i = -3; i <= 3; i++) sphere(oven, '#d79342', i * .279, y - .087, .484, .132, .124, .026);
        box(oven, brass, 0, y - .343, .501, 1.689, .064, .083);
    }
    breadRack(p, .941, -3.553);
    breadRack(p, -3.665, 1.041, right);
    counter(p, -.682, -1.324, 5.897);
    for (let i = 0; i < 4; i++) bread(p, -.706 + i * .414, 1, -1.331, -.116, i);
    for (const x of [-2.577, -1.745]) {
        sphere(p, jade, x, 1.113, -1.339, .294, .194, .294);
        cylinder(p, milk, x, 1.228, -1.339, .272, .056);
        beam(p, maple, [x, 1.187, -1.337], [x + .188, 1.572, -1.337], .028);
    }
    register(p, 1.653, 1, -1.324);
    // The pastry case is shallow enough for the path from the door behind it.
    counter(p, -1.416, 3.326, 3.827, .74, jade, ivory, .863);
    for (let i = 0; i < 7; i++) plate(p, -2.921 + i * .49, .867, 3.29, true);
    for (const x of [-3.154, .314]) cylinder(p, brass, x, 1.139, 3.527, .024, .535);
    box(p, '#b1cfc1', -1.425, 1.388, 3.55, 3.576, .064, .333);
}

function barber(room, p) {
    counter(p, -.604, -2.888, 6.228, .934, tile, ivory, .953);
    for (const slot of room.stations) {
        if (!slot.seat) continue;
        const x = slot.x;
        box(p, walnut, x, 2.153, -3.877, 2.306, 2.418, .23);
        box(p, brass, x, 2.153, -3.74, 2.181, 2.27, .064);
        box(p, '#95bdbe', x, 2.153, -3.686, 2.053, 2.156, .061);
        for (const shift of [-.234, -.029])
            box(p, '#d2e3d3', x + shift, 2.155, -3.638, .083, 2.256, .024).rotation.z = -.561;
        for (const s of sides) for (const y of [1.357, 2.201, 3.024])
            sphere(p, room.lamps, x + s * 1.081, y, -3.611, .091);
        sphere(p, milk, x, 1.031, -2.938, .446, .155, .297);
        cylinder(p, '#629996', x, 1.154, -2.938, .185, .056);
        tap(p, x, 1.083, -3.178);
        bottle(p, x - .728, .953, -2.771, moss, .451);
        bottle(p, x - .991, .953, -2.794, '#c98346');
        for (let i = 0; i < 3; i++)
            rounded(p, i === 1 ? jade : milk, x + .824, 1.012 + .102 * i, -2.934, .579, .105, .473);
        const seat = group(p, x, 0, slot.z, slot.yaw);
        cylinder(seat, nickel, 0, .055, 0, .447, .101);
        cylinder(seat, iron, 0, .296, 0, .16, .442);
        rounded(seat, wine, 0, .547, 0, .826, .204, .713);
        rounded(seat, wine, 0, .929, -.37, .782, .751, .162);
        box(seat, nickel, 0, 1.352, -.39, .137, .314, .127);
        rounded(seat, ivory, 0, 1.509, -.318, .452, .189, .233);
        for (const s of sides) {
            box(seat, nickel, s * .433, .687, 0, .067, .347, .145);
            rounded(seat, milk, s * .433, .853, 0, .152, .106, .614);
            beam(seat, nickel, [s * .305, .564, .26], [s * .305, .181, .74], .033);
        }
        box(seat, iron, 0, .166, .752, .777, .09, .254);
    }
    // Low waiting bench, coat tree and a stack of freshly folded towels.
    table(p, -1.245, 3.536, 3.937, .614, .55);
    box(p, maple, -1.245, .853, 3.843, 3.961, .545, .123);
    for (let i = 0; i < 3; i++) book(p, -2.423, .553 + i * .091, 3.537, i, i * .109);
    cylinder(p, walnut, -3.731, 1.013, 2.727, .059, 2.025);
    for (const s of sides) beam(p, oak, [-3.731, 1.599, 2.727], [-3.731 + s * .214, 1.973, 2.727], .035);
    cylinder(p, walnut, -3.731, .044, 2.727, .274, .088);
}

function pharmacy(room, p) {
    for (const x of [-2.357, .061, 2.483]) shelves(p, x, -3.723, 2.331, 4, 'bottles');
    text(p, 'PRESCRIPTIONS', 0, 3.631, -3.925, 4.59, .626, milk, tile, { serif: true });
    counter(p, -.683, -1.323, 5.901, .773, jade, milk, .938);
    for (const slot of room.stations) {
        if (!slot.seat) continue;
        stool(p, room, slot, red);
        const glass = group(p, slot.x, .938, -1.151);
        cylinder(glass, '#df9a76', 0, .18, 0, .092, .356);
        sphere(glass, milk, 0, .363, 0, .103, .054, .104);
        cylinder(glass, red, .038, .445, 0, .013, .29, -.302);
    }
    for (let i = -2; i <= 2; i++) {
        const x = i * .394 - .663;
        cylinder(p, nickel, x, 1.204, -1.589, .065, .525);
        cylinder(p, nickel, x, 1.454, -1.471, .056, .259).rotation.x = right;
        sphere(p, i % 2 ? wine : brass, x, 1.576, -1.559, .078);
    }
    shelves(p, -3.89, 1.73, 3.123, 3, 'boxes', right);
}

function tools(p, x, z, width) {
    const peg = group(p, x, 0, z);
    box(peg, walnut, 0, 2.371, 0, width, 2.219, .14);
    box(peg, oak, 0, 2.363, .079, width - .19, 2.055, .043);
    const n = Math.floor((width - .36) / .58);
    for (let i = 0; i < n; i++) {
        const dx = (i - (n - 1) / 2) * .58;
        const hook = group(peg, dx, 2.276, .159);
        cylinder(hook, nickel, 0, .123, 0, .042, .94);
        if (i % 3 === 0) box(hook, steel, 0, .492, 0, .448, .16, .163);
        else {
            for (const s of sides)
                box(hook, nickel, s * .089, .598, 0, .068, .226, .084).rotation.z = -.35 * s;
            box(hook, nickel, 0, .49, 0, .197, .076, .093);
        }
        cylinder(hook, i % 2 ? red : pine, 0, -.377, 0, .079, .546);
        sphere(hook, brass, 0, .756, -.019, .047);
    }
}

function garage(room, p) {
    // All the floor paint stays at road level, including the inspection
    // rectangles around a real car's wheels. Neither lane has a fixed lift.
    box(p, '#a4aaa0', 0, -.072, room.centerZ, 12, .144, room.depth);
    for (const z of [-4.7, -1.3]) {
        for (const side of sides) {
            box(p, '#eed689', 0, .002, z + side * 1.427, 11.95, .004, .077);
            box(p, '#797e73', 0, .002, z + side * .874, 11.96, .004, .167);
            for (const end of sides) {
                const x = -2.7 + end * 2.453;
                box(p, milk, x, .005, z + side * 1.058, .071, .005, .401);
                box(p, milk, x - end * .237, .005, z + side * 1.218, .527, .005, .08);
            }
        }
        // Slotted drain at the drive-through end.
        box(p, iron, 4.823, .005, z, .329, .005, 2.204);
        for (let i = -7; i <= 7; i++) box(p, steel, 4.823, .009, z + i * .141, .292, .005, .055);
    }
    box(p, iron, 0, .152, -3, 12, .304, .1);
    for (let i = -8; i <= 8; i++) box(p, brass, i * .687, .305, -3, .34, .026, .095);

    // Compress the fittings into the protected thirteen-centimeter rear
    // wall. Tools and reels still have individual relief and silhouettes.
    const rear = group(p, 0, 0, room.centerZ - room.depth / 2 + 6.5);
    box(rear, '#d9d6b7', 0, 1.762, -6.478, 12, 3.524, .044);
    for (const x of [-3.824, .046, 3.867]) {
        const board = group(rear, x, 0, -6.439);
        board.scale.z = .21;
        tools(board, 0, 0, 3.173);
        box(rear, iron, x, .632, -6.428, 3.266, 1.23, .055);
        box(rear, steel, x, 1.23, -6.402, 3.346, .074, .054);
        for (const side of sides) for (let i = 0; i < 4; i++) {
            const drawer = x + side * .806, y = .232 + i * .265;
            box(rear, x > 0 ? tile : red, drawer, y, -6.394, 1.553, .227, .013);
            box(rear, nickel, drawer, y + .046, -6.382, .711, .031, .012);
        }
    }
    for (const side of sides) {
        const x = side * 1.935;
        for (const y of [1.377, 2.478]) {
            cylinder(rear, steel, x, y, -6.436, .238, .035).rotation.x = right;
            for (const r of [.139, .181, .221])
                mesh(rear, 'torus', iron, x, y, -6.404, r, r, .13);
            box(rear, red, x + .19, y - .255, -6.401, .047, .308, .029);
        }
        box(rear, room.lamps, x, 3.277, -6.406, .496, .148, .057);
    }
    // Narrow check-in office facing the pumps. A single clear aisle
    // connects the front door to both counters and the parts shelves.
    box(p, tile, 0, .014, 1.028, 11.946, .028, 1.221);
    box(p, jade, 0, .529, .432, 12, 1.061, .063);
    box(p, pine, 0, 1.099, .463, 11.977, .087, .124);
    for (const side of sides) {
        const counterTop = group(p, 2 * side, 0, .786, -side * right);
        counter(counterTop, 0, 0, .568, .476, oak, ivory, .912);
        if (side < 0) {
            const till = group(counterTop, 0, .912, 0);
            till.scale.setScalar(.68);
            register(till, 0, 0, 0);
        } else {
            book(counterTop, 0, .912, 0, 1, .237);
        }
        const shelf = group(p, side * 4.485, 0, .477);
        box(shelf, walnut, 0, 1.262, -.021, 2.328, 2.452, .096);
        for (const h of [.34, .86, 1.38, 1.9, 2.42]) {
            box(shelf, maple, 0, h, .078, 2.367, .053, .274);
            if (h > 2) continue;
            for (let i = -3; i <= 3; i++) {
                const x = .293 * i;
                cylinder(shelf, (i + side) % 2 ? red : tile, x, h + .202, .084, .099, .351);
                cylinder(shelf, ivory, x, h + .175, .084, .102, .121);
                cylinder(shelf, nickel, x, h + .383, .084, .101, .022);
            }
        }
    }
    clock(p, 4.476, 2.982, .491);
}

function sack(p, x, z, tint, marker) {
    const bag = group(p, x, 0, z);
    sphere(bag, tint, 0, .434, 0, .382, .491, .372);
    cylinder(bag, tint, 0, .882, 0, .144, .232);
    cylinder(bag, walnut, 0, .89, 0, .159, .071);
    box(bag, marker, 0, .499, .366, .321, .211, .045);
}

function postOffice(p) {
    const sorting = group(p, -.015, 0, -3.701);
    box(sorting, walnut, 0, 1.702, -.044, 7.305, 3.36, .307);
    for (let i = -6; i <= 6; i++)
        box(sorting, maple, i * .586, 1.739, .209, .059, 3.213, .352);
    for (let j = 0; j < 7; j++) {
        const y = .448 + j * .453;
        box(sorting, pine, 0, y, .192, 7.282, .052, .445);
        if (j === 6) continue;
        for (let i = 0; i < 12; i++) {
            if ((i + j) % 3 === 0) continue;
            const h = .064 + .042 * ((i * 5 + j * 3) % 6);
            box(sorting, i % 3 ? ivory : '#cfb486', (i - 5.5) * .586, y + .032 + h / 2, .295, .409, h, .218, .117);
        }
    }
    counter(p, -.68, -1.324, 5.997, .83, tile);
    for (const x of [-2.24, .73]) {
        box(p, milk, x, 1.037, -1.239, .518, .072, .332, .093);
        box(p, navy, x + .431, 1.049, -1.39, .273, .086, .206);
        cylinder(p, walnut, x + .431, 1.144, -1.39, .036, .176);
        sphere(p, red, x + .431, 1.242, -1.39, .074, .058, .074);
    }
    for (const z of [.593, 1.635, 2.666]) sack(p, -3.821, z, pine, tile);
    for (const x of [-2.68, -1.409, -.246]) luggage(p, x, 0, 3.202, '#b58a56', .177);
}

function policeStation(room, p) {
    // The path from the front door turns through the sliding gate at x = -.47.
    // Keep the four seats behind the bars, clear of the entry aisle.
    const bench = group(p, -2.895, 0, -2.72);
    box(bench, oak, 0, .486, 0, 4.8, .108, .693);
    for (const x of [-2.23, 0, 2.23]) {
        box(bench, iron, x, .23, 0, .136, .46, .539);
        box(bench, iron, x, .74, -.33, .088, .599, .079);
    }
    for (const y of [.732, .941]) box(bench, maple, 0, y, -.33, 4.8, .17, .078);
    function bars(parent, left, width, z, n) {
        for (const y of [.122, 2.283])
            box(parent, iron, left + width / 2, y, z, width + .068, .119, .099);
        for (let i = 0; i <= n; i++)
            box(parent, iron, left + i * width / n, 1.177, z, .057, 2.31, .057);
    }
    bars(p, -5.23, 4.006, -.262, 17);
    bars(group(p, .304, 0, -.262, right), 0, 3.75, 0, 14);
    const gate = room.gateSource = new THREE.Group();
    bars(gate, -1.224, 1.528, -.134, 6);
    box(gate, steel, .133, 1.08, -.078, .302, .353, .079);
    sphere(gate, brass, .115, 1.05, -.019, .06);
    text(p, 'HOLDING CELL', -3.05, 2.671, -3.987, 3.37, .56, ivory, navy);

    // The blotter, rotary phone and green-shaded lamp sit at the public desk.
    counter(p, 2.856, -.465, 2.93, .86, walnut, oak);
    book(p, 2.188, 1, -.515, 0, .109);
    box(p, ivory, 3.472, 1.027, -.467, .536, .053, .429, -.21);
    box(p, navy, 3.625, 1.067, -.477, .027, .026, .289, .31);
    rounded(p, iron, 2.833, 1.061, -.49, .444, .136, .323);
    cylinder(p, nickel, 2.833, 1.138, -.507, .113, .028);
    cylinder(p, iron, 2.833, 1.171, -.394, .036, .185);
    rounded(p, iron, 2.833, 1.257, -.394, .533, .075, .081);
    for (const side of sides) sphere(p, iron, 2.833 + side * .231, 1.226, -.394, .076);
    cylinder(p, brass, 4.036, 1.246, -.42, .039, .49);
    rounded(p, tile, 4.036, 1.535, -.42, .447, .174, .208);
    box(p, room.lamps, 4.036, 1.445, -.42, .394, .035, .165);
    clock(p, 4.541, 2.704, -3.938);
    for (const x of [1.13, 2.041, 2.952]) {
        box(p, '#607775', x, .984, -3.617, .875, 1.968, .682);
        for (let i = 0; i < 4; i++) {
            const y = .284 + .46 * i;
            box(p, steel, x, y, -3.251, .802, .408, .056);
            box(p, ivory, x, y + .085, -3.213, .302, .073, .016);
            box(p, iron, x, y - .067, -3.188, .218, .042, .07);
        }
    }
    text(p, 'MAPLEWOOD POLICE', 2.21, 2.723, -3.987, 3.217, .619, ivory, navy, { serif: true });
}

function readingRoom(room, p) {
    for (const slot of room.stations) if (slot.seat) chair(p, room, slot, '#895536', .683);
    if (room.site === 'library') {
        shelves(p, 0, -3.552, 3.19, 4, 'books');
        counter(p, .58, -1.949, 1.846, .485);
        for (const { seat, x, z } of room.stations) {
            if (!seat) continue;
            const s = Math.sign(x);
            table(p, s * 1.562, z, .486, 1.091, .834);
            book(p, s * 1.562, .838, z, s < 0 ? 2 : 5, right);
        }
    } else {
        for (const x of [-2.612, 0, 2.612]) shelves(p, x, -3.722, 2.515, 4, 'books');
        for (const s of sides) shelves(p, s * 4.044, 1.059, 3.841, 4, 'books', s * -right);
        table(p, -.69, -.683, 4.925, .843, .873, maple);
        for (const x of [-2.34, -.69, .96]) book(p, x + .276, .876, -.596, 1, -.307);
        for (const x of [-1.567, .188]) {
            cylinder(p, brass, x, 1.092, -.717, .038, .412);
            rounded(p, tile, x, 1.355, -.717, .52, .209, .229);
            box(p, room.lamps, x, 1.242, -.705, .461, .035, .194);
        }
        shelves(p, -.963, 3.598, 4.89, 1, 'books', Math.PI);
    }
}

function hardware(p) {
    tools(p, -.05, -3.926, 6.448);
    counter(p, -.681, -1.324, 5.936);
    register(p, 1.516, 1, -1.332);
    shelves(p, -3.934, .064, 4.017, 4, 'paint', right);
    shelves(p, -.936, 3.521, 5.179, 1, 'boxes', Math.PI);
    for (const x of [-2.664, -2.126, -1.588]) {
        cylinder(p, x < -2.3 ? jade : red, x, 1.22, -1.276, .187, .442);
        cylinder(p, nickel, x, 1.465, -1.276, .196, .054);
    }
}

export function furnish(room, model) {
    switch (room.site) {
        case 'barber': return barber(room, model);
        case 'pharmacy': return pharmacy(room, model);
        case 'bakery': return bakery(room, model);
        case 'hardware': return hardware(model);
        case 'books':
        case 'library': return readingRoom(room, model);
        case 'post': return postOffice(model);
        case 'police': return policeStation(room, model);
        case 'gas': return garage(room, model);
        case 'diner': return diner(room, model);
        case 'theater': return cinema(room, model);
        case 'school': return school(room, model);
        case 'home-0':
        case 'home-1':
        case 'home-2': return cottage(room, model);
        case 'station': return railway(room, model);
        case 'market':
        case 'cooperative': return market(room, model);
    }
}
