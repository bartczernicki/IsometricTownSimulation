import * as THREE from 'three';
import { backOfSign, box, cylinder, mesh, rounded, text } from './world.js';
import { glazedWall, windowGlass } from './shopfront.js';

const ivory = '#f1e6c8', claret = '#a33e32', red = '#be4934', teal = '#355e59';
const iron = '#34494a', chrome = '#bbc8bd', black = '#293838', gold = '#e7b656';
const sides = [-1, 1], half = Math.PI / 2;
const rise = 3.45, bend = .5, turn = rise + half * bend;
const step = .62, panels = 6;

// The two ends of each section follow the same track, a vertical rise,
// a quarter-circle and then a horizontal run just below the ceiling.
// The track faces outwards along +Z at both ends of the garage.
function roller(distance, point) {
    const angle = THREE.MathUtils.clamp((distance - rise) / bend, 0, half);
    point.set(Math.min(distance, rise) + bend * Math.sin(angle),
        bend * (Math.cos(angle) - 1) - Math.max(0, distance - turn));
}
const lower = new THREE.Vector2(), upper = new THREE.Vector2();
function slideDoor(door, fraction) {
    let distance = fraction * turn;
    roller(distance, lower);
    for (const panel of door.children) {
        roller(distance += step, upper);
        panel.position.set(0, (lower.x + upper.x) / 2, (lower.y + upper.y) / 2);
        panel.rotation.x = Math.atan2(upper.y - lower.y, upper.x - lower.x);
        panel.scale.y = upper.distanceTo(lower) / step;
        lower.copy(upper);
    }
}

function shutter(world, shop, side, z, width, glass) {
    const door = new THREE.Group();
    door.position.set(side * 5.88, -.02, z);
    door.rotation.y = side * half;
    shop.add(door);
    // finishStatics moves each door to the ordinary animated batches,
    // keeping the same mesh references for picking and the roof lift.
    world.animated.push({ type: 'garage-door', object: door });
    for (let i = 0; i < panels; i++) {
        const panel = new THREE.Group();
        door.add(panel);
        if (i === 3) {
            for (const s of sides)
                box(panel, teal, 0, s * .265, 0, width, .09, .077);
            for (const k of [-2, -1, 0, 1, 2])
                box(panel, teal, k * (width - .11) / 4, 0, 0, .11, .451, .077);
            mesh(panel, 'plane', glass, 0, 0, .009, width - .11, .45);
        } else {
            box(panel, i ? ivory : teal, 0, 0, 0, width, i ? step - .007 : step, .07);
            for (const s of sides) {
                box(panel, i ? '#dbcda9' : iron, s * width / 4, 0, .039, width / 2 - .19, .449, .013);
                box(panel, i ? ivory : teal, s * width / 4, 0, .049, width / 2 - .26, .398, .021);
            }
        }
        box(panel, iron, 0, -.3, 0, width, .019, .085);
        for (const s of sides) box(panel, chrome, s * (width / 2 - .072), -.236, .053, .097, .122, .035);
        if (i === 1) {
            for (const s of sides) box(panel, iron, s * .222, 0, .072, .053, .065, .083);
            box(panel, chrome, 0, 0, .118, .51, .055, .039);
        }
    }
    slideDoor(door, 0);
    return door;
}

export function updateGarage(world, repairs) {
    if (!world.garage) return;
    for (const bay of world.garage.bays) {
        const record = repairs?.find(repair => repair.bay === bay.id);
        const progress = THREE.MathUtils.clamp(record?.door ?? 0, 0, 1);
        if (bay.open === progress) continue;
        bay.open = progress;
        for (const door of bay.doors) slideDoor(door, progress);
    }
}

// Front office, rear wall and the low center divider are the only fixed
// obstacles at car height. Keep both approaches flush with the roadway.
export function buildGarage(world, shop, door, roofOutlet) {
    const glass = windowGlass();
    const back = world.layout.vehicleObstacles.find(w => w.id === 'garage-back');
    const rear = back.minZ - shop.position.z;
    const envelope = { p: shop, w: 12, h: 4.38, d: 1.7 - rear, bottom: -.02, centerZ: (rear + 1.7) / 2,
        openings: [], walls: [], glass };
    world.envelopes.set(shop, envelope);
    const yard = world.statics;
    const concrete = '#afae98';
    box(yard, concrete, 33.5, .31, 34.98, 15.62, .23, 4.66);
    for (const side of sides) {
        const w = side < 0 ? 3.5 : 4.5;
        const x = side < 0 ? 25.25 : 41.25;
        box(yard, concrete, x, .31, 28.61, w, .238, 8.22);
        for (const z of [24.83, 27.76, 28.25, 31.18])
            box(yard, '#f4d286', x, .43, z, w - .15, .003, .068).castShadow = false;
        for (const z of [26.3, 29.7]) for (const s of sides)
            box(yard, '#ede6cc', x, .43, z + s * .48, w - .18, .003, .038).castShadow = false;
    }
    door(shop, 0, 1.7, claret);
    glazedWall(shop, 0, 1.532, 0, 12, 4.38,
        { paint: ivory, frame: teal, rail: teal, glass, sill: 1.05, head: 3.02, depth: .093 },
        [[-3.34, 4.26], [3.34, 4.26]], [0]);
    for (const s of sides) {
        box(shop, ivory, s * 5.94, 2.16, 1.05, .12, 4.36, 1.3);
        for (const y of [.24, .661, .799]) box(shop, y < .3 ? teal : red,
            s * 3.43, y, 1.556, 5.11, y < .3 ? .51 : .069, .055);
        // The end posts sit entirely within the protected wall strips.
        for (const [z, d] of [[rear + .065,.13],[-3,.1],[.461,.122]]) {
            box(shop, teal, s * 5.899, 1.905, z, .202, 3.85, d);
            for (let k = 0; k < 4; k++) box(shop, gold, s * 5.995, .27 + k * .267, z, .01, .129, d - .013);
        }
        box(shop, ivory, s * 5.91, 4.031, -3.041, .18, .69, 6.918);
        box(shop, teal, s * 5.969, 3.736, -3.05, .066, .092, 6.853);
    }
    world.garage = { bays: [26.3, 29.7].map((z, id) => {
        const doors = [];
        for (const s of sides) {
            const sign = text(shop, 'BAY  ' + (id + 1), s * 6.014, 4, z - 31,
                2.41, .415, ivory, teal, { serif: true });
            sign.rotation.y = s * half;
            doors.push(shutter(world, shop, s, id ? -1.275 : -4.635, id ? 3.34 : 3.16, glass));
        }
        return { id, z, doors, open: 0 };
    }) };
    // Streamlined porcelain fascia, striped eaves and a louvered monitor.
    box(shop, ivory, 0, 3.92, rear + .06, 12, .93, .12);
    rounded(shop, teal, 0, 4.32, -2.4, 12.49, .182, 8.64);
    rounded(shop, red, 0, 4.475, -2.4, 12.44, .14, 8.62);
    box(shop, '#697770', 0, 4.542, -2.4, 12.11, .066, 8.25);
    box(shop, teal, 0, 4.81, -3, 7.41, .574, 1.306);
    for (const s of sides) {
        for (const x of [-3, -1.5, 0, 1.5, 3]) {
            box(shop, '#7fa29c', x, 4.826, -3 + s * .664, 1.364, .368, .035);
            box(shop, ivory, x, 4.826, -3 + s * .686, .045, .376, .026);
        }
        const cap = box(shop, '#a0aaa1', 0, 5.19, -3 + s * .39, 7.72, .096, .824);
        cap.rotation.x = s * .246;
        roofOutlet(shop, shop.localToWorld(new THREE.Vector3(s * 5.87, 4.375, 1.901)));
    }
    box(shop, claret, 0, 3.788, 1.676, 11.86, .915, .203);
    text(shop, 'MILLER’S  SERVICE', 0, 3.788, 1.791, 9.36, .829, ivory, claret, { serif: true });
    for (const s of sides) for (let i = 0; i < 3; i++)
        box(shop, ivory, s * 5.224, 3.788 + (i - 1) * .15, 1.791, .82 - Math.abs(i - 1) * .253, .06, .035);
    // Roof-mounted gas roundel keeps the wrecker stand free of posts.
    const x = 4.81;
    for (const s of sides) cylinder(shop, chrome, x + s * .384, 5.42, .55, .055, 1.77);
    cylinder(shop, claret, x, 6.39, .55, 1.05, .207).rotation.x = half;
    cylinder(shop, ivory, x, 6.39, .55, .955, .231).rotation.x = half;
    cylinder(shop, red, x, 6.39, .55, .91, .255).rotation.x = half;
    const badge = text(shop, 'GAS', x, 6.39, .689, 1.53, .677, ivory, red, { border: false, serif: true });
    backOfSign(badge, .411);
    box(shop, black, x, 5.119, .55, 1.656, .59, .113);
    const price = text(shop, '18¢', x, 5.119, .618, 1.592, .54, teal, ivory);
    backOfSign(price, .482);
    return envelope;
}
