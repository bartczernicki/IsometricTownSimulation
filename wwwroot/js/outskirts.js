import * as THREE from 'three';
import { box, rounded, text, cylinder, sphere } from './world.js';

const stone = '#ebd9b3', iron = '#324e47', brass = '#ce9b4f', red = '#922f25';
export function buildOutskirts(world, { turf, brick, tree, bench, lamp, flowerBed, door }) {
    const p = world.statics;
    for (const side of [-1, 1]) {
        const x = side * 71.6;
        rounded(p, '#284e44', x, -3.1, 57.5, 31.9, 5.8, 53);
        rounded(p, '#af9c74', x, -.55, 57.5, 32, .5, 53.1);
        box(p, turf, x, .002, 57.5, 31.6, .14, 52.8);
        // A footpath behind the angled parking spaces keeps their outside corners on the model.
        box(p, '#d4bc91', side * 62, .14, 33.7, 19, .14, 1.9);
        for (const a of [54, 74, 81]) tree(p, a * side, 35.4, 4 + a % 3);
        lamp(72 * side, 60.1);
        lamp(53 * side, 48.2);
    }
    // Keep floors, equipment and the people using them in place when a
    // visitor lifts the walls. Only the exterior goes into the moving shell.
    function glazing(opacity) {
        return new THREE.MeshStandardMaterial({ color: '#d0ede7', transparent: true, opacity,
            depthWrite: false, roughness: .18, emissive: '#ffe0a1', side: THREE.DoubleSide });
    }
    const pane = glazing(.14), clear = glazing(.045);
    function shell(id, name, description, z, w, d, h, paint, facing) {
        const room = new THREE.Group();
        room.position.set(-62, 0, z);
        room.rotation.y = facing;
        p.add(room);
        const wall = brick(paint), studio = id === 'studio';
        const display = new THREE.Group();
        room.add(display);
        const floor = new THREE.MeshStandardMaterial({ color: studio ? '#cb9360' : '#aaa694',
            roughness: studio ? .42 : .84, emissive: '#ffd291' });
        const lamps = new THREE.MeshStandardMaterial({ color: '#ffebc9', emissive: '#ffe3a5' });
        world.envelopes.set(room, { p: room, w, d, h, centerZ: 0, bottom: 0,
            glass: studio ? clear : pane, openings: [], walls: [], fixed: new Set([display]),
            furnished: { display, paint: floor, lamps } });
        box(display, floor, 0, .24, 0, w, .37, d);
        if (!studio) {
            box(room, wall, 0, h / 2, -d / 2 + .12, w, h, .24);
            for (const sign of [-1, 1]) box(room, wall, sign * (w / 2 - .12), h / 2, .12, .24, h, d - .24);
        }
        box(room, wall, 0, h - .85, d / 2 - .1, w - .48, 1.7, .2);
        box(room, stone, 0, h + .12, 0, w + .34, .24, d + .38);
        box(room, '#43534e', 0, h + .3, 0, w, .14, d);
        for (const side of [-1, 1]) {
            box(room, stone, side * (w / 2 - .08), h + .5, 0, .21, .38, d);
            box(room, stone, 0, h + .5, side * (d / 2 - .08), w, .38, .2);
            box(room, stone, side * w / 2, .76, 0, .17, .62, d);
            for (const dz of [-.46, 0, .46])
                box(room, wall, side * w / 2, h / 2, d * dz, .29, h, .47);
            const vent = new THREE.Group();
            room.add(vent);
            vent.position.set(w * .27 * side, h + .37, -d * .22);
            cylinder(vent, iron, 0, .1, 0, .84, .2);
            cylinder(vent, '#7d8b80', 0, .53, 0, .58, .71);
            for (const y of [.56, .7, .84]) cylinder(vent, iron, 0, y, 0, .65, .056);
            sphere(vent, '#99aaa1', 0, .95, 0, .77, .28, .77);
        }
        for (const x of [-w / 3, 0, w / 3]) {
            cylinder(room, iron, x, h - 1, 0, .045, 2);
            sphere(room, lamps, x, h - 2, 0, .38, .16, .38);
        }
        const story = world.register(room, { id, name, kind: 'BUILDING', description,
            status: id === 'studio' ? 'Swing lessons at 2 PM' : 'Engine and ladder company', followable: false }, [w,h,d]);
        if (studio) story.momentArea = { kind: 'studio', box: world.interiors.get(id).box };
        return room;
    }
    const house = shell('firehouse', 'Maplewood Fire Department',
        'Four firefighters keep the engine and ladder truck ready for calls from Maple and Elm courts.', 55.4, 18, 11, 7, '#a14a35', 0);
    text(house, 'MAPLEWOOD  •  FIRE DEPARTMENT', 0, 6.12, 5.54, 16.9, 1.25, stone, red, { serif: true });
    for (const x of [-8.65, -3, 2.75, 8.65]) box(house, stone, x, 2.8, 5.43, .46, 5.14, .36);
    for (const side of [-1, 1]) {
        const badge = text(house, 'M.F.D.', side * 9.06, 4.2, -2.54, 4.1, 2.37, stone, red, { serif: true });
        badge.rotation.y = side * Math.PI / 2;
        for (const y of [2.91, 5.48]) box(house, stone, side * 9.07, y, -2.54, .12, .21, 4.34);
    }
    for (const x of [-8.65, -3, 2.75, 8.65]) {
        box(house, iron, x, 4.48, 5.7, .34, .12, .43);
        sphere(house, '#ffdc91', x, 4.28, 5.79, .19, .21, .19);
        box(house, red, x, 1.86, 5.66, .26, 2.68, .18);
    }
    // Sliding glazed overhead doors with individual articulated panels.
    world.bayDoors = [-62.125, -68].map((x, i) => {
        const door = new THREE.Group();
        world.dynamic.add(door);
        door.position.set(x, .43, 60.74);
        for (const y of [.07, 1.36, 2.83, 4.53]) box(door, red, 0, y, 0, 5.08, .14, .14);
        for (const u of [-2.48, -1.24, 0, 1.24, 2.48]) box(door, red, u, 2.3, .008, .095, 4.5, .11);
        box(door, pane, 0, 2.3, -.04, 4.92, 4.5, .025).castShadow = false;
        text(door, i ? 'LADDER  2' : 'ENGINE  1', 0, .67, .1, 2.27, .51, stone, red);
        return door;
    });
    world.envelopes.get(house).extras = world.bayDoors;
    box(house, pane, 5.7, 2.75, 5.39, 5.45, 4.87, .04).castShadow = false;
    // Place the selection ring outside the glazed crew entrance, clear of the engine.
    world.storiesById.get('firehouse').entrance = house.localToWorld(new THREE.Vector3(7, .5, 6.54));
    for (const x of [4.7, 6.1, 7.9]) box(house, iron, x, 2.8, 5.43, .12, 4.85, .13);
    for (const y of [.5, 3.5]) box(house, iron, 7, y, 5.43, 1.8, .12, .13);
    box(house, brass, 6.34, 1.68, 5.54, .09, .64, .1);
    const bays = world.envelopes.get(house).furnished.display;
    for (const x of [-6, -.125]) {
        for (const dx of [-2, 2]) box(bays, '#ffe4a6', x + dx, .431, .35, .09, .01, 9.5);
        box(bays, '#ffe4a6', x, .431, -4.4, 4.09, .01, .1);
        // Rear hose racks are visible behind the trucks with the roof lifted.
        for (const y of [.98, 1.69]) {
            box(bays, iron, x, y, -4.8, 4, .11, .89);
            for (const dx of [-1.25, 0, 1.25]) {
                cylinder(bays, '#ccaa73', x + dx, y + .28, -4.8, .49, .45);
                cylinder(bays, iron, x + dx, y + .51, -4.8, .22, .023);
            }
        }
    }
    for (const x of [3.6, 4.8, 6, 7.2]) {
        box(bays, iron, x, 1.7, -4.45, 1.1, 2.6, .9);
        box(bays, brass, x + .34, 1.45, -3.98, .1, .28, .09);
        sphere(bays, '#f5b640', x, 3.11, -4.4, .32, .21, .31);
    }
    box(bays, '#684e3a', 5.85, 1.2, 1.5, 3.4, .19, 1.5);
    for (const x of [4.5, 7.2]) box(bays, iron, x, .79, 1.5, .14, .9, 1.35);
    cylinder(bays, brass, 3.25, 3.57, 2.4, .105, 6.8);
    const studio = shell('studio', 'Maplewood Dance Studio',
        'Music, polished maple floors and a daily swing lesson from two to three.', 75.35, 14, 8.5, 5.7, '#d49776', Math.PI);
    const danceFloor = world.envelopes.get(studio).furnished.display;
    door(studio, 0, 4.25, iron, clear);
    box(studio, clear, 0, 3.68, 4.19, 1.84, .65, .04).castShadow = false;
    text(studio, 'MAPLEWOOD   DANCE   STUDIO', 0, 4.86, 4.31, 13.5, 1.13, '#fff2d8', '#38726e', { serif: true });
    // Glass extends from ankle height to the lintel on all four sides.
    // Keep the lettering above the rear panes and the barres free-standing.
    const brickwork = brick('#d49776');
    function windows(x, z, yaw, span, divisions, header) {
        const wall = new THREE.Group();
        wall.position.set(x, 0, z);
        wall.rotation.y = yaw;
        studio.add(wall);
        if (header) box(wall, brickwork, 0, 4.85, 0, span, 1.7, .2);
        box(wall, stone, 0, .54, 0, span, .26, .25);
        box(wall, clear, 0, 2.32, 0, span, 3.34, .025).castShadow = false;
        for (let k = 0; k <= divisions; k++)
            box(wall, iron, span * (k / divisions - .5), 2.32, 0, .085, 3.42, .11);
        for (const y of [.68, 3.54, 3.99]) box(wall, iron, 0, y, .015, span, .075, .13);
    }
    windows(0, -4.15, Math.PI, 13.64, 6, true);
    text(studio, 'SWING   •   WALTZ     /     DAILY LESSONS AT TWO', 0, 4.86, -4.27,
        13.5, 1.13, '#fff2d8', '#38726e', { serif: true }).rotation.y = Math.PI;
    for (const side of [-1, 1]) {
        windows(side * 3.86, 4.15, 0, 5.92, 3, false);
        windows(side * 6.9, 0, side * Math.PI / 2, 8.31, 4, true);
        for (const z of [-4.12, 4.12]) box(studio, stone, side * 6.86, 2.85, z, .29, 5.7, .3);
        const x = side * 3.45;
        box(danceFloor, brass, x, 1.57, -3.55, 5.4, .1, .1);
        for (const dx of [-2, 2]) {
            cylinder(danceFloor, iron, x + dx, 1, -3.55, .047, 1.15);
            cylinder(danceFloor, brass, x + dx, .46, -3.55, .18, .06);
        }
        box(danceFloor, '#885834', 6.56 * side, .43, 0, .12, .009, 7.71);
        box(danceFloor, '#885834', 0, .43, 3.8 * side, 13, .009, .12);
    }
    for (let i = -9; i <= 9; i++) box(danceFloor, '#b37f50', 0, .427, i * .4, 13, .003, .017);
    box(danceFloor, '#48332e', -5.9, 1.33, -1.65, 1.35, 1.9, 2.4);
    box(danceFloor, '#79513c', -5.9, 2.32, -1.65, 1.45, .095, 2.48);
    for (let j = 0; j < 17; j++) {
        const key = -2.68 + j * .126;
        box(danceFloor, '#ffedc8', -5.12, 1.31, key, .33, .07, .109);
        if (![2, 6].includes(j % 7) && j !== 16) box(danceFloor, '#302923', -5.19, 1.37, key + .063, .19, .06, .056);
    }
    rounded(danceFloor, '#633d32', -4.37, .96, -1.65, .71, .18, 1.52);
    for (const z of [-2.22, -1.08]) box(danceFloor, '#48332e', -4.37, .65, z, .54, .45, .1);
    box(p, '#cdb996', -72.9, .17, 76.9, 7.3, .42, 11);
    box(p, iron, -73, 1.49, 79.7, 3.55, 2.32, 2.02);
    box(p, red, -73, 2.81, 79.7, 4, .34, 2.45);
    text(p, 'DAILY NEWS   3¢', -73, 2.27, 78.64, 3.38, .54, stone, iron).rotation.y = Math.PI;
    for (let i = 0; i < 5; i++) box(p, i % 2 ? '#f6dbba' : '#a4bdba', -74.18 + .59 * i, 1.4, 78.62, .53, .82, .13);
    bench(p, -73, 75.3, Math.PI);
    for (const [x,z] of [[54,51],[56,57],[65,51],[69,57],[70,52],[57,76],[76,79],[83,57],[83,48],[63,79]])
        tree(p, x, z, 5 + (x % 4));
    for (const z of [54.5, 74]) {
        box(p, '#d4bc91', 62, .147, z, 19, .14, 1.55);
        bench(p, 62, z + 1.64, Math.PI);
        flowerBed(p, 66.1, z - 1.41, 3.2, 1.02);
    }
    box(p, '#d4bc91', 60, .145, 54.5, 1.6, .13, 12);
    box(p, '#d4bc91', 60, .145, 72.4, 1.6, .13, 3.4);
}
