import * as THREE from 'three';
import { updateSnapshotEnvironment } from '/js/town.js';

export function runHousingChecks() {
    const state = window.__renderState(), { world } = state;
    const rooms = state.snapshot.apartments;
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const color = new THREE.Color(), matrix = new THREE.Matrix4();
    const bright = new THREE.Color('#efbb65'), dim = new THREE.Color('#263f40');
    check(rooms.length === 300 && world.apartments.size === 9, 'Each potential resident needs one address');
    check(new Set(rooms.map(r => r.residentId)).size === rooms.length, 'Duplicate resident');
    check(new Set(rooms.map(r => r.placeId + '/' + r.unit)).size === rooms.length, 'Shared room index');
    const panes = new Set();
    for (const room of rooms) {
        const home = world.apartments.get(room.placeId);
        check(home && room.unit >= 0 && room.unit < home.windows.count, 'Address missing a pane');
        home.windows.getMatrixAt(room.unit, matrix);
        const position = new THREE.Vector3().setFromMatrixPosition(matrix);
        check(matrix.determinant() > 0 && position.y > 0, 'Invalid window placement');
        panes.add(position.toArray().map(n => n.toFixed(3)).join('/'));
    }
    check(panes.size === 300, 'Overlapping panes');
    for (let i = 0; i < 3; i++) {
        const cottage = world.storiesById.get('home-' + i);
        check(cottage?.id === 'place-' + (i + 10) && cottage.kind === 'HOME', 'Missing cottage story');
        const site = world.layout.cottages[i], home = cottage.object;
        const occupied = world.envelopes.get(home).fixed;
        const front = new THREE.Vector3(site.facingX, 0, site.facingZ);
        const gate = home.position.clone().addScaledVector(front, site.sidewalk);
        const door = world.doors.find(d => d.building === home).position;
        check(Math.abs((door.x - gate.x) * front.z - (door.z - gate.z) * front.x) < .01,
            'Door misses the garden gate at ' + site.family);
        // Include the raised border of each flower bed, the pickets, and
        // the side garden. The path itself is a flat strip at foot level.
        for (const part of occupied) {
            const bounds = new THREE.Box3().setFromObject(part);
            if (bounds.isEmpty() || bounds.max.y < .6) continue;
            const outside = i === 2
                ? bounds.max.z < gate.z - .35 && bounds.min.z > -37.9 + .35
                : bounds.min.x > gate.x + .35 && bounds.min.z > -14.9 + .35 && bounds.max.z < 14.9 - .35;
            check(outside, `Garden or fence on a through sidewalk at ${site.family} (${part.position.toArray()}) ` +
                `from ${bounds.min.toArray()} to ${bounds.max.toArray()}`);
        }
        const stand = world.layout.mailStops[i], slot = world.mailboxes[i];
        check(Math.hypot(slot.x - stand.x + .61 * stand.facingX, slot.z - stand.z + .61 * stand.facingZ) < .01,
            'Unreachable mailbox at ' + site.family);
    }
    check(world.balconies.size === 12, 'Two balconies per apartment court');
    for (let i = 3; i < 9; i++) {
        const id = 'home-' + i, site = world.layout.sites.find(s => s.id === id);
        const building = world.storiesById.get(id).object;
        const entrance = world.doors.find(d => d.building === building);
        check(entrance && Math.hypot(entrance.position.x - site.x, entrance.position.z - site.z) < .001,
            'The walking route must end at the front door of ' + id);
        const windows = world.apartments.get(id).windows;
        check(windows.count === 48 && site.width > 5.5 && site.depth > 10, 'Court dimensions for ' + id);
        // A pane can be unique yet buried inside a wider facade. Test the
        // exterior offset and pick each unit from its own side of the block.
        for (let unit = 0; unit < windows.count; unit++) {
            windows.getMatrixAt(unit, matrix);
            const position = new THREE.Vector3().setFromMatrixPosition(matrix);
            const local = building.worldToLocal(position.clone());
            const offset = Math.max(Math.abs(local.x) - site.width / 2, Math.abs(local.z) - site.depth / 2);
            const normal = new THREE.Vector3(0, 0, 1).transformDirection(matrix);
            const ray = new THREE.Raycaster(position.addScaledVector(normal, 2), normal.negate(), 0, 3);
            check(offset > .05 && offset < .3 && ray.intersectObject(windows, false)[0]?.instanceId === unit,
                'Exterior pane selection for ' + id + '/' + unit);
        }
        for (let j = 0; j < 2; j++) {
            const spot = world.balconies.get(id + '/' + j);
            check(spot && Math.abs(spot.y - (4.35 + 6 * j)) < .001 &&
                Math.abs(spot.yaw - Math.PI / 2 * site.facingX) < .001 &&
                Math.abs(spot.x - site.x - .92 * site.facingX) < .001 &&
                Math.abs(spot.z - site.z) < .001, 'Balcony alignment for ' + id);
        }
    }
    // Exercise every address, including high-numbered units and downstairs
    // cottage rooms. Turning off a whole building must erase every light.
    const apply = apartments => updateSnapshotEnvironment(world, { neighbors: state.snapshot.neighbors, apartments });
    const verify = apartments => {
        for (const r of apartments) {
            const expected = r.lit ? bright : dim;
            world.apartments.get(r.placeId).windows.getColorAt(r.unit, color);
            check(Math.max(Math.abs(color.r - expected.r), Math.abs(color.g - expected.g), Math.abs(color.b - expected.b)) < 1e-6,
                'Lamp disagrees with room ' + r.placeId + '/' + r.unit);
        }
    };
    try {
        for (let pass = 0; pass < 3; pass++) {
            const test = rooms.map(r => {
                const phase = (r.unit + pass) % 3;
                return { ...r, occupied: phase !== 0, sleeping: phase === 2, lit: phase === 1 };
            });
            apply(test);
            verify(test);
            for (const [id, home] of world.apartments)
                check(home.lit === test.filter(r => r.placeId === id && r.lit).length, 'Resident count for ' + id);
        }
        apply([]);
        verify(rooms.map(r => ({ ...r, lit: false })));
    } finally {
        apply(rooms);
    }
    verify(rooms);
    return { windows: panes.size, houses: world.apartments.size, balconies: world.balconies.size };
}
