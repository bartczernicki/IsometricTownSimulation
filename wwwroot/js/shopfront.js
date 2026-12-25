import * as THREE from 'three';
import { box, mesh } from './world.js';

// A separate sheet of glass, not the opaque glowing material in the doors.
// The panes are single-sided, so looking across the room through a second
// window doesn't lay another wash of colour over the scene.
export function windowGlass() {
    return new THREE.MeshStandardMaterial({
        color: '#98c5c2', emissive: '#ffcd88', emissiveIntensity: 0,
        roughness: .23, transparent: true, opacity: .19, depthWrite: false
    });
}

// Wall-local +Z points out to the street. Construct piers and spandrels
// around the cutouts, leaving the actual opening clear behind every pane.
// Slots are [center, width] in left-to-right order. Doors have their own
// frames, and none of the sash details project out into the sidewalk.
export function glazedWall(parent, x, z, yaw, width, height, finish, slots, doors = []) {
    const wall = new THREE.Group();
    wall.position.set(x, 0, z);
    wall.rotation.y = yaw;
    parent.add(wall);
    const { paint, frame, rail, glass, sill, head, depth = .21 } = finish;
    const block = (a, b, low, high) => {
        if (b - a > .001 && high - low > .001)
            box(wall, paint, (a + b) / 2, (low + high) / 2, -depth / 2, b - a, high - low, depth);
    };
    let left = -width / 2;
    const openings = [...slots, ...doors.map(cx => [cx, 1.52, true])].sort((a, b) => a[0] - b[0]);
    for (const [cx, w, door] of openings) {
        const a = cx - w / 2, b = cx + w / 2;
        block(left, a, 0, height);
        left = b;
        block(a, b, door ? 3.15 : head, height);
        if (door) continue;
        block(a, b, 0, sill);
        const h = head - sill, cy = sill + h / 2;
        if (finish.addressPane) finish.addressPane(cx, cy, z + .027, w, h);
        else {
            const pane = mesh(wall, 'plane', glass, cx, cy, .027, w, h);
            pane.castShadow = pane.receiveShadow = false;
        }
        for (const dx of [a, b]) box(wall, frame, dx, cy, .026, .117, h, .151);
        for (const y of [sill, head]) box(wall, frame, cx, y, .033, w + .148, .126, .178);
        box(wall, rail, cx, head - .42, .071, w, .051, .049);
        for (const s of [-1, 1]) {
            box(wall, rail, cx + s * w * .256, head - .21, .068, .047, .415, .053);
            if (w > 3) box(wall, rail, cx + s * w * .19, cy - .21, .07, .055, h - .42, .067);
        }
        box(wall, rail, cx, sill - .073, .06, w + .22, .092, .214);
    }
    block(left, width / 2, 0, height);
    return wall;
}

// Leave the chalkboard wall intact. Low sills let a passerby see the front
// row of desks and the two aisles that lead to the playground.
export function classroomWindows(envelope) {
    const { p, w, d, h, material, openings, walls } = envelope;
    const glass = envelope.glass = windowGlass();
    const style = { paint: material, frame: '#f2deb7', rail: '#628375', glass, sill: .98, head: 3.16 };
    glazedWall(p, 0, d / 2, 0, w, h, style, [[-4.68, 2.04], [-2.34, 2.04], [2.34, 2.04], [4.68, 2.04]], openings);
    p.remove(...walls.splice(0, 2));
    for (const s of [-1, 1])
        glazedWall(p, s * w / 2, .045, s * Math.PI / 2, d - .51, h, { ...style, sill: 1.12 },
            [[-2.53, 2.06], [0, 2.06], [2.53, 2.06]]);
}

// The market has two rows of openings above the same shop floor. Split
// the wall between them so neither row has any solid backing.
export function marketWindows(envelope) {
    const { p, w, d, h, material, openings } = envelope;
    const glass = envelope.glass = windowGlass();
    const style = { paint: material, frame: '#f1d9af', rail: '#466c5d', glass, sill: .91, head: 3.15 };
    const split = 4.75;
    glazedWall(p, 0, d / 2, 0, w, split, style,
        [[-4.87, 2.07], [-2.27, 2.38], [2.27, 2.38], [4.87, 2.07]], openings);
    const upper = glazedWall(p, 0, d / 2, 0, w, h - split,
        { ...style, sill: .29, head: 1.94 }, [[-4.87, 1.5], [0, 1.5], [4.87, 1.5]]);
    upper.position.y = split;
}

export function streetWindows(envelope, rail, slots) {
    const { p, w, d, h, material, openings } = envelope;
    const glass = envelope.glass = windowGlass();
    const style = { paint: material, frame: '#f3dfb1', rail, glass, sill: .91, head: 3.14 };
    glazedWall(p, 0, d / 2, 0, w, h, style, slots, openings);
}

export function cottageWindows(envelope, addressPane) {
    const { p, w, d, material, openings, walls } = envelope;
    const h = envelope.bottom + envelope.h;
    const glass = envelope.glass = windowGlass();
    const style = { paint: material, frame: '#fff0cf', rail: '#eee2bd', glass, sill: 1.91, head: 3.94 };
    p.remove(...walls.splice(0));
    const front = glazedWall(p, 0, d / 2, 0, w, h, { ...style, addressPane },
        [[-3.48, 1.29], [-1.98, 1.29], [1.98, 1.29], [3.48, 1.29]], openings);
    for (let y = .81; y < h; y += .28) {
        if (y > style.sill - .12 && y < style.head + .12) continue;
        if (y < 3.15) for (const s of [-1, 1]) box(front, '#ded9b7', s * 2.8, y, .02, 3.8, .03, .04);
        else box(front, '#ded9b7', 0, y, .02, 9.4, .03, .04);
    }
    for (const s of [-1, 1]) {
        for (const x of [1.03, 4.43]) {
            box(front, '#496b5e', s * x, 2.925, .088, .33, 2.035, .107);
            for (let i = 0; i < 9; i++) box(front, '#749382', s * x, 2.05 + i * .218, .15, .29, .055, .06);
        }
        glazedWall(p, s * w / 2, 0, s * Math.PI / 2, d - .42, h, style, [[-2, 1.57], [2, 1.57]]);
    }
    // Keep the back bedroom windows with the furnished cutaway.
    const rear = glazedWall(p, 0, -d / 2, Math.PI, w, 4.99, { ...style, sill: 2.37 },
        [[-2.85, 1.628], [2.85, 1.628]]);
    box(p, material, 0, (h + 4.99) / 2, -d / 2 + .105, w, h - 4.99, .21);
    return rear;
}

// The cinema lobby and the diner share the real interior with the cutaway.
// Keep the Bijou's three doors, the diner's patio and both signs in place.
export function shopWindows(envelope, diner) {
    const { p, w, d, h, openings, material } = envelope;
    const glass = envelope.glass = windowGlass();
    const style = { paint: material, frame: diner ? '#c6d0c8' : '#f3d7a2', rail: diner ? '#427470' : '#ae7543',
        glass, sill: diner ? 1 : .82, head: 3.12 };
    const front = diner ? [[-5.47, 3.17], [-1.92, 3.47], [1.78, 3.47], [4.64, 1.78]] :
        [[-5.12, 1.32], [-1.75, 1.44], [1.75, 1.44], [5.12, 1.32]];
    glazedWall(p, 0, d / 2, 0, w, h, style, front, openings);
    if (!diner) return;
    // The main kitchen wall doubles as the rear facade and stays in the
    // cutaway. Its windows flank the griddle, clear of the exhaust hood.
    p.remove(...envelope.walls);
    envelope.walls.length = 0;
    for (const s of [-1, 1]) {
        const side = glazedWall(p, s * w / 2, 0, s * Math.PI / 2, d - .42, h, style,
            [[-1.92, 1.69], [0, 1.69], [1.92, 1.69]]);
        for (const y of [.48, .7, 3.37, 4.1]) box(side, '#5e8b88', 0, y, .056, d + .24, .118, .121);
    }
    const kitchen = glazedWall(p, 0, -d / 2, Math.PI, w, 4,
        { ...style, sill: 1.43 }, [[-6.18, 1.38], [-4.58, 1.38], [4.58, 1.38], [6.18, 1.38]]);
    envelope.fixed = new Set([kitchen]);
    box(p, material, 0, (h + 4) / 2, -d / 2 + .108, w, h - 4, .216);
    for (const y of [.48, .7, 1.12, 3.37, 4.1]) box(p, '#5e8b88', 0, y, -d / 2 - .056, w + .24, .118, .121);
}
