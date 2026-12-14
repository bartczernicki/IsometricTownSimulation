import * as THREE from 'three';
import { canvasTexture, material, mesh } from './world.js';

const { clamp, smoothstep } = THREE.MathUtils;
const offsets = [.27, -.87, .92, -.32];

// Stay in the planted margins, away from the benches and garden path.
// The last two strips run north to south alongside the vegetable beds.
function grassMargins(world) {
    const patches = [
        { x: -7.4, z: 6.95 }, { x: 4.6, z: 8.46 }, { x: 4.12, z: -4.44 }
    ];
    if (world.storiesById.has('allotment'))
        patches.push({ x: -37.92, z: 81.15, garden: true }, { x: -28.62, z: 80.56, garden: true });
    // Shared cone geometry joins the existing static batches. The offsets
    // are deterministic and don't consume any of the town's random stream.
    const grass = material('#85a853', { emissive: '#81a65b', emissiveIntensity: .14 });
    for (const { x, z, garden } of patches) for (let tuft = 0; tuft < 5; tuft++) {
        const along = (tuft - 2) * .4 + .08 * Math.cos(tuft * 3.7);
        const across = (garden ? .12 : .19) * Math.sin(tuft * 2.3 + x);
        const blades = 3 + tuft % 3;
        for (let blade = 0; blade < blades; blade++) {
            const tilt = (blade - (blades - 1) / 2) * .31;
            const height = .274 + .107 * Math.cos(blade * 7.9 + tuft * 2.23);
            const leaf = mesh(world.statics, 'cone', grass,
                x + (garden ? across : along) - tilt * .14,
                (garden ? .42 : .46) + height * .44,
                z + (garden ? along : across), .047, height, .033);
            leaf.rotation.set(.35 * Math.sin(blade * 4.2 + tuft), tuft * .83, tilt);
            leaf.castShadow = false;
        }
    }
    return patches;
}

export function createFireflies(world) {
    const patches = grassMargins(world);
    const texture = canvasTexture(64, 64, ctx => {
        const glow = ctx.createRadialGradient(32, 32, 0, 32, 32, 32);
        glow.addColorStop(0, '#fffde3');
        glow.addColorStop(.13, '#f6ff9e');
        glow.addColorStop(.23, '#e8ff6d92');
        glow.addColorStop(.48, '#d4ed4a30');
        glow.addColorStop(1, '#c4ea4200');
        ctx.fillStyle = glow;
        ctx.fillRect(0, 0, 64, 64);
    });
    const geometry = new THREE.BufferGeometry();
    const attribute = () => new THREE.BufferAttribute(new Float32Array(patches.length * 4 * 3), 3)
        .setUsage(THREE.DynamicDrawUsage);
    const positions = attribute(), colors = attribute();
    geometry.setAttribute('position', positions);
    geometry.setAttribute('color', colors);
    geometry.boundingSphere = new THREE.Sphere().setFromPoints(patches.map(p => new THREE.Vector3(p.x, 1.4, p.z)));
    geometry.boundingSphere.radius += 3;
    const glow = new THREE.PointsMaterial({
        map: texture, vertexColors: true, transparent: true, blending: THREE.AdditiveBlending,
        sizeAttenuation: false, depthWrite: false
    });
    const points = new THREE.Points(geometry, glow);
    points.visible = false;
    world.dynamic.add(points);

    let lastTime;
    function update({ life, camera, renderHeight, quality, autoTier, reducedMotion }) {
        const { time: hour, weather, paused } = life.snapshot;
        const dusk = smoothstep(hour, 18.8, 20.15) * (1 - smoothstep(hour, 22.15, 23.95));
        points.visible = weather !== 'rain' && dusk > 0;
        if (!points.visible) return;
        const tier = quality === 'full' ? 0 : quality === 'efficient' ? 2 : autoTier;
        // Interleave each patch's visitors so a smaller budget still covers
        // the whole park. Keep the core legible when zooming a paused town.
        const count = patches.length * Math.max(1, 4 - tier);
        glow.size = clamp(5 + .32 * renderHeight * camera.zoom / (camera.top - camera.bottom), 7, 22);
        glow.opacity = dusk * (weather === 'cloudy' ? .67 : .9) * (.57 + .43 * smoothstep(camera.zoom, .9, 3));
        const t = reducedMotion.matches ? 0 : paused ? life.snapshot.elapsed : life.elapsed;
        if (lastTime === t && geometry.drawRange.count === count) return;
        lastTime = t;
        geometry.setDrawRange(0, count);
        for (let i = 0; i < count; i++) {
            const patch = patches[i % patches.length];
            const slot = Math.floor(i / patches.length);
            const phase = i * 2.39996 + slot * 2.7, flight = t * (.27 + .037 * (i % 6));
            const along = offsets[slot] + .25 * Math.sin(flight + phase);
            const across = (patch.garden ? .36 : .57) * Math.cos(flight * 1.37 + phase);
            const height = (patch.garden ? 1.52 : 1.33) + .33 * Math.sin(1.87 * flight + phase)
                + .13 * Math.cos(flight * .91 + i);
            positions.setXYZ(i, patch.x + (patch.garden ? across : along), height,
                patch.z + (patch.garden ? along : across));
            const pulse = .5 + .5 * Math.sin(t * (.74 + .047 * (i % 7)) + phase);
            const brightness = .12 + 1.21 * pulse * pulse;
            colors.setXYZ(i, brightness, brightness, brightness);
        }
        positions.needsUpdate = colors.needsUpdate = true;
    }
    return { points, update };
}
