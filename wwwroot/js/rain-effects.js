import * as THREE from 'three';

// The same patch mesh is stretched along each curb. Vary the shoreline in
// local coordinates so adjoining ripples stay inside each pool.
function waterMaterial() {
    return new THREE.ShaderMaterial({
        transparent: true, depthWrite: false,
        uniforms: { clock: { value: 0 }, night: { value: 0 } },
        vertexShader: `
            varying vec2 patchUv;
            varying float seed;
            void main() {
                patchUv = uv * 2.0 - 1.0;
                seed = instanceMatrix[3].x * 11.0 + instanceMatrix[3].z;
                gl_Position = projectionMatrix * modelViewMatrix * instanceMatrix * vec4(position, 1.0);
            }`,
        fragmentShader: `
            varying vec2 patchUv;
            varying float seed;
            uniform float clock;
            uniform float night;
            void main() {
                vec2 p = patchUv;
                float r = length(p) + 0.07 * sin(p.x * 9.0 + seed) + 0.055 * sin(p.y * 7.0 + p.x * 5.0);
                if (r > 0.86) discard;
                float glint = smoothstep(0.82, 1.0, sin(13.0 * p.y + 0.35 * sin(6.0 * p.x + clock * 2.0) + seed));
                float sky = 0.52 + 0.28 * p.y + 0.14 * sin(8.0 * p.x + seed);
                vec3 color = mix(vec3(0.045,0.095,0.12), vec3(0.28,0.45,0.49), sky);
                color *= 1.0 - night * 0.84;
                color += (glint * 0.08 + smoothstep(0.77, 0.85, r) * 0.12) * mix(vec3(0.8,0.95,1.0), vec3(0.85,0.58,0.22),night);
                gl_FragColor = vec4(color, 0.66);
                #include <tonemapping_fragment>
                #include <colorspace_fragment>
            }`
    });
}

export function createRainEffects(world, cars) {
    const pools = [], { roadX, roadZ } = world.layout;
    const outlets = world.rainOutlets;
    function curbs(roads, crossings, eastWest) {
        for (const road of roads) for (let i = 1; i < crossings.length; i++) {
            const start = crossings[i - 1], span = crossings[i] - start;
            for (const side of [-1, 1]) {
                const across = road + side * 2.59, along = start + span * (.5 + .16 * side);
                pools.push({ x: eastWest ? along : across, z: eastWest ? across : along,
                    y: .401, width: .69 + .32 * Math.abs(Math.cos(road + along)), length: 1.35 + Math.abs(Math.sin(road + along)) * 1.9, eastWest });
            }
        }
    }
    curbs(roadX, roadZ, false);
    curbs(roadZ, roadX, true);
    for (const point of outlets) pools.push({ x: point.x, y: .443, z: point.z, width: .46, length: .71 });
    function batch(geometry, material, count) {
        const mesh = new THREE.InstancedMesh(geometry, material, count);
        mesh.frustumCulled = false;
        mesh.visible = false;
        world.dynamic.add(mesh);
        return mesh;
    }
    const plane = new THREE.PlaneGeometry(2, 2).rotateX(-Math.PI / 2);
    const puddles = batch(plane, waterMaterial(), pools.length);
    const ripples = batch(new THREE.RingGeometry(.91, 1, 22).rotateX(-Math.PI / 2),
        new THREE.MeshBasicMaterial({ color: '#e4faf9', transparent: true, opacity: .6, depthWrite: false }), pools.length * 2);
    const spray = batch(new THREE.OctahedronGeometry(1),
        new THREE.MeshBasicMaterial({ color: '#dbf4f9', transparent: true, opacity: .65, depthWrite: false }),
        outlets.length * 9 + cars.length * 6);
    ripples.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    spray.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    ripples.renderOrder = spray.renderOrder = 2;
    puddles.renderOrder = 1;
    const matrix = new THREE.Matrix4(), wheel = new THREE.Vector3();
    pools.forEach(({ x, y, z, width, length, eastWest }, i) => {
        matrix.makeScale(eastWest ? length : width, 1, eastWest ? width : length).setPosition(x, y, z);
        puddles.setMatrixAt(i, matrix);
    });
    function visible(wet) { puddles.visible = ripples.visible = spray.visible = wet; }
    function animate(time, night, reduced) {
        if (!puddles.visible) return;
        puddles.material.uniforms.clock.value = time;
        puddles.material.uniforms.night.value = night;
        spray.material.opacity = .65 - night * .33;
        ripples.material.opacity = .6 - night * .32;
        let rings = 0, drops = 0;
        for (let i = 0; i < pools.length; i++) {
            const pool = pools[i];
            for (let k = 0; k < (reduced ? 1 : 2); k++) {
                const phase = (time * 1.65 + i * .618 + k * .48) % 1;
                const r = pool.width * (.04 + .37 * phase), drift = k ? -.22 : .18;
                matrix.makeScale(r, 1, r).setPosition(pool.x + (pool.eastWest ? drift : 0),
                    pool.y + .009, pool.z + (pool.eastWest ? 0 : drift));
                ripples.setMatrixAt(rings++, matrix);
            }
        }
        for (let i = 0; i < outlets.length; i++) {
            if (outlets[i].hidden) continue;
            const { x, y, z } = outlets[i];
            const duration = Math.sqrt((y - .44) * 2 / 9.81);
            const count = reduced ? 3 : 6;
            for (let k = 0; k < count; k++) {
                const phase = (time / duration + i * .39 + k / count) % 1;
                const stretch = Math.min(y - .44, .19 + phase * .76);
                const height = y - (y - .44) * phase * phase;
                matrix.makeScale(.055, Math.min(stretch, height - .44, y - height + .1), .055)
                    .setPosition(x + .046 * Math.sin(i + k * 4), height, z);
                spray.setMatrixAt(drops++, matrix);
            }
            for (let k = 0; k < 3; k++) {
                const phase = (time * 3.2 + k / 3 + i * .31) % 1;
                matrix.makeScale(.043, .082, .043).setPosition(x + phase * .32 * Math.cos(k * 2),
                    .44 + .82 * phase * (1 - phase), z + phase * .32 * Math.sin(k * 2));
                spray.setMatrixAt(drops++, matrix);
            }
        }
        for (const car of cars) {
            if (!car.active || Math.abs(car.velocity) < 1 || car.kind === 'bicycle') continue;
            const count = reduced ? 2 : 6;
            for (let k = 0; k < count; k++) {
                const phase = (time * 3.3 + k * .42) % 1;
                wheel.set((k % 2 ? 1 : -1) * (.96 + .55 * phase), .06 + 1.1 * phase * (1 - phase),
                    -1.23 - phase * 1.05).applyQuaternion(car.group.quaternion).add(car.group.position);
                matrix.makeScale(.06, .09, .075).setPosition(wheel);
                spray.setMatrixAt(drops++, matrix);
            }
        }
        ripples.count = rings;
        spray.count = drops;
        ripples.instanceMatrix.needsUpdate = spray.instanceMatrix.needsUpdate = true;
    }
    return { visible, animate, puddles, ripples, spray };
}
