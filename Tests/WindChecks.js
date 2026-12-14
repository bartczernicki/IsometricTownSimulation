import * as THREE from 'three';
import { createWind, gust } from '/js/wind.js';

// A small deterministic scene checks the actual instanced geometry without
// needing a GPU or a moving camera. It uses the town's Three.js import map.
export function runWindChecks() {
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const layout = { roadX: [-47, -20, 20, 47], roadZ: [-43, -20, 20, 43, 66, 90, 110],
        extensions: [-77, 77].flatMap(x => [{ x, z: 43 }, { x, z: 66 }]) };
    const world = { dynamic: new THREE.Group(), layout, seed: 1946 };
    const { update, leaves, twigs } = createWind(world);
    const snapshot = { weather: 'clear', paused: false, elapsed: 5 };
    const state = { life: { snapshot, elapsed: 5 }, reducedMotion: { matches: false }, quality: 'auto', autoTier: 0 };
    const shapes = [leaves, twigs];
    check(world.dynamic.children.length === 2 && shapes.every(mesh => mesh.isInstancedMesh), 'Expected two wind batches');
    update(state);
    check(shapes.every(mesh => !mesh.visible), 'Debris visible in clear weather');
    snapshot.weather = 'windy';
    const counts = [];
    for (state.autoTier = 0; state.autoTier < 4; state.autoTier++) {
        update(state);
        counts.push(shapes.map(m => m.count));
        for (const mesh of shapes) {
            const matrices = mesh.instanceMatrix.array.subarray(0, mesh.count * 16);
            check(mesh.visible && matrices.every(Number.isFinite), 'Invalid wind transforms');
            for (const z of layout.roadZ)
                check(matrices.some((n, i) => i % 16 === 14 && Math.abs(n - z) < 5), 'Missing wind on street ' + z);
            for (const x of [-77, 77])
                check(matrices.some((n, i) => i % 16 === 12 && Math.abs(n - x) < 5 &&
                    matrices[i+2] >= 40 && matrices[i+2] <= 69), 'Missing wind on avenue ' + x);
        }
    }
    check(counts.every((row, i) => !i || row.every((n, j) => n > 0 && n < counts[i - 1][j])), 'Auto wind densities');
    for (const [quality, tier] of [['efficient', 2], ['full', 0]]) {
        state.quality = quality;
        update(state);
        check(shapes.every((m, i) => m.count === counts[tier][i]), 'Unexpected ' + quality + ' wind density');
    }
    const previous = shapes.map(m => m.instanceMatrix.array.slice());
    state.life.elapsed = snapshot.elapsed += 1 / 60;
    update(state);
    check(gust(3) !== gust(1) && shapes.every((m, i) => m.instanceMatrix.array.some((n, j) => n !== previous[i][j])),
        'No movement in the wind');
    snapshot.paused = true;
    const paused = leaves.instanceMatrix.version;
    state.life.elapsed += 4;
    update(state);
    check(leaves.instanceMatrix.version === paused, 'Motion while paused');
    snapshot.paused = false;
    state.reducedMotion.matches = true;
    update(state);
    const reduced = leaves.instanceMatrix.version;
    state.life.elapsed += 4;
    update(state);
    check(leaves.instanceMatrix.version === reduced, 'Motion with reduced motion enabled');
    for (const weather of ['rain', 'cloudy', 'clear']) {
        snapshot.weather = weather;
        update(state);
        check(shapes.every(m => !m.visible), 'Wind left debris in ' + weather);
    }
    return counts;
}
