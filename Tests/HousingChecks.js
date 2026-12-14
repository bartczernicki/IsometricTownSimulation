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
    }
    check(world.balconies.size === 12, 'Two balconies per apartment court');
    for (let i = 3; i < 9; i++) {
        const id = 'home-' + i, site = world.layout.sites.find(s => s.id === id);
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
