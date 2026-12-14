import * as THREE from 'three';
import { createFireflies } from '/js/fireflies.js';

// Keep the real town clock and preferences untouched while checking all
// times of day, quality levels and a small offscreen patch of the park.
export function runFireflyChecks() {
    const { renderer, world: town } = window.__renderState();
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    check(town.fireflies?.points.parent === town.dynamic, 'Town did not register the fireflies');
    const world = { dynamic: new THREE.Group(), statics: new THREE.Group(), storiesById: new Map([['allotment', {}]]) };
    const { points, update } = createFireflies(world);
    const { geometry, material } = points;
    const { position, color } = geometry.attributes;
    const snapshot = { weather: 'clear', time: 12, elapsed: 2, paused: false };
    const state = { life: { snapshot, elapsed: 2 }, reducedMotion: { matches: false }, quality: 'full',
        autoTier: 0, renderHeight: 800, camera: { top: 73, bottom: -73, zoom: 8 } };
    const at = (hour, weather = 'clear') => {
        snapshot.time = hour;
        snapshot.weather = weather;
        update(state);
        return points.visible ? material.opacity : 0;
    };
    const scene = new THREE.Scene();
    scene.background = new THREE.Color(0);
    scene.add(world.dynamic);
    const camera = new THREE.OrthographicCamera(-2, 2, 2, -2, .1, 20);
    camera.position.set(4.6, 4, 14);
    camera.lookAt(4.6, 1.3, 8.46);
    const previous = renderer.getRenderTarget(), target = new THREE.WebGLRenderTarget(128, 128);
    const pixels = new Uint8Array(128 * 128 * 4);
    const illuminated = () => {
        renderer.setRenderTarget(target);
        renderer.render(scene, camera);
        renderer.readRenderTargetPixels(target, 0, 0, 128, 128, pixels);
        let lit = 0;
        for (let i = 1; i < pixels.length; i += 4) if (pixels[i] > 12) lit++;
        return lit;
    };
    try {
        check(world.dynamic.children.length === 1 && points.isPoints && !material.depthWrite && material.depthTest,
            'Expected a single depth-tested point batch');
        for (const hour of [0, 4, 12, 18, 24]) check(at(hour) === 0, 'Unexpected fireflies at ' + hour);
        const dusk = at(19.3), peak = at(21), late = at(23.5);
        check(dusk > 0 && dusk < peak && late > 0 && late < dusk, 'Missing gradual evening fade');
        check(at(21, 'cloudy') > 0 && material.opacity < peak, 'Cloud cover should dim the glow');
        check(at(21, 'rain') === 0 && illuminated() === 0, 'Fireflies visible in rain');
        at(21);
        const lit = illuminated();
        check(lit > 0 && lit < 128 * 128 / 8, 'Missing or excessive light in the park');
        const counts = [];
        state.quality = 'auto';
        for (state.autoTier = 0; state.autoTier < 4; state.autoTier++) {
            update(state);
            counts.push(geometry.drawRange.count);
            check(position.array.slice(0, geometry.drawRange.count * 3).some((n, i) => i % 3 === 2 && n > 79),
                'Quality scaling dropped the garden');
        }
        check(counts.every((n, i) => n > 0 && (!i || n < counts[i - 1])), 'Unexpected Auto density');
        state.quality = 'efficient';
        update(state);
        check(geometry.drawRange.count === counts[2], 'Efficient density');
        state.quality = 'full';
        update(state);
        check(geometry.drawRange.count === counts[0], 'Full density');
        const start = position.array.slice(), light = color.array.slice();
        state.life.elapsed = snapshot.elapsed += 1 / 60;
        update(state);
        check(position.array.some((n, i) => n !== start[i]) &&
            position.array.every((n, i) => Math.abs(n - start[i]) < .02), 'Unsteady flight');
        check(color.array.some((n, i) => n !== light[i]) &&
            color.array.every((n, i) => Math.abs(n - light[i]) < .025), 'Hard flash');
        snapshot.paused = true;
        const held = position.version, glow = color.version;
        state.life.elapsed += 4;
        update(state);
        check(position.version === held && color.version === glow, 'Fireflies moved while paused');
        snapshot.paused = false;
        state.reducedMotion.matches = true;
        update(state);
        const rest = position.version, dim = color.version;
        state.life.elapsed += 4;
        update(state);
        check(position.version === rest && color.version === dim, 'Reduced motion still animates');
        return { counts, litPixels: lit, paused: true, reducedMotion: true };
    } finally {
        renderer.setRenderTarget(previous);
        target.dispose();
        material.map.dispose();
        material.dispose();
        geometry.dispose();
    }
}
