import * as THREE from 'three';

// Two overlapping pulses keep smoke, cloth and tree crowns responding to
// the same gust. The clock is simulation time, independent of frame rate.
export function gust(t) {
    return 1.15 * (.5 + .31 * Math.sin(.83 * t) + .19 * Math.sin(1.62 * t + .52));
}

function leaf() {
    // Fold the two halves around a raised central vein. A tumbling leaf
    // still catches light as it turns edge-on to the camera.
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute([
        -.16, 0, 0, -.07, -.012, .074, .05, -.005, .08, .175, .016, 0,
        .05, -.005, -.08, -.07, -.012, -.074, 0, .03, 0
    ], 3));
    g.setIndex([0, 1, 6, 1, 2, 6, 2, 3, 6, 3, 4, 6, 4, 5, 6, 5, 0, 6]);
    g.computeVertexNormals();
    return g;
}

function branch() {
    const outline = new THREE.Shape();
    outline.moveTo(-.37, -.03);
    for (const [x, y] of [[-.37, .03], [-.13, .045], [.1, .24], [.12, .22], [-.06, .038],
        [.11, .02], [.36, .07], [.37, .04], [.12, -.018], [.26, -.13], [.24, -.15], [.05, -.02]])
        outline.lineTo(x, y);
    outline.closePath();
    return new THREE.ExtrudeGeometry(outline, { depth: .026, bevelEnabled: false }).rotateX(-Math.PI / 2);
}

const leafColors = ['#d2be5f', '#809747', '#b3bf62', '#c28040', '#91a94d'];
const woodColors = ['#956c42', '#bea16b', '#80583b'];
const leafCounts = [325, 221, 130, 78], branchCounts = [52, 39, 26, 13];

export function createWind(world) {
    const { roadX, roadZ, extensions = [] } = world.layout;
    // Follow the two longer roads toward the tunnels and the short avenues
    // connecting them. Keep the other routes within the original board.
    const streets = [];
    function street(east, road, route) {
        const start = Math.min(...route) - 3;
        streets.push({ east, road, start, span: Math.max(...route) + 3 - start });
    }
    for (const z of roadZ) street(true, z, [...roadX, ...extensions.filter(p => p.z === z).map(p => p.x)]);
    for (const x of roadX) street(false, x, roadZ);
    for (const x of new Set(extensions.map(p => p.x)))
        street(false, x, extensions.filter(p => p.x === x).map(p => p.z));
    const pose = new THREE.Object3D();
    const paint = new THREE.MeshStandardMaterial({ roughness: .94, side: THREE.DoubleSide });
    const leaves = new THREE.InstancedMesh(leaf(), paint, leafCounts[0]);
    const twigs = new THREE.InstancedMesh(branch(), paint, branchCounts[0]);

    // Interleave every horizontal and vertical street so all quality tiers
    // reach the northern blocks. Use a private seed to leave scenery and
    // resident generation untouched. Only the two matrix buffers change.
    let seed = world.seed ?? 1946;
    const random = () => (seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0) / 4294967296;
    function prepare(mesh, colors) {
        mesh.visible = mesh.frustumCulled = false;
        mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
        world.dynamic.add(mesh);
        const tint = new THREE.Color();
        return Array.from({ length: mesh.count }, (_, i) => {
            const { east, road, start, span } = streets[i % streets.length];
            mesh.setColorAt(i, tint.set(colors[Math.floor(random() * colors.length)]));
            return {
                east, start, span, road: road + (random() - .5) * 7.4,
                fraction: random(), phase: random() * 6.28, size: .7 + random() * .76,
                speed: (.68 + random() * .68) * (east ? 1 : .81)
            };
        });
    }
    const leafData = prepare(leaves, leafColors), twigData = prepare(twigs, woodColors);

    function move(mesh, particles, count, drift, strength, heavy) {
        mesh.count = count;
        for (let i = 0; i < count; i++) {
            const p = particles[i];
            const d = drift * p.speed * (heavy ? .54 : 1);
            const along = (p.fraction * p.span + d) % p.span;
            const curl = Math.sin(d * .85 + p.phase);
            const hop = Math.max(0, Math.sin(d * 1.26 + p.phase));
            const across = p.road + curl * (heavy ? .25 : .87);
            // Strong gusts loft the smaller leaves while sticks skip along the road.
            const lift = .12 + strength * (.8 + Math.max(0, 1.1 - p.size) * 1.6);
            const rise = heavy ? .085 * hop : lift * hop + .075 * Math.abs(curl);
            pose.position.set(p.east ? p.start + along : across, .47 + rise, p.east ? across : p.start + along);
            pose.rotation.set(heavy ? .13 * hop : .86 * curl, p.phase + d * .67, heavy ? .1 * hop : hop * 2.2);
            const edge = Math.min(1, along, p.span - along);
            pose.scale.setScalar(p.size * edge);
            pose.updateMatrix();
            mesh.setMatrixAt(i, pose.matrix);
        }
        mesh.instanceMatrix.clearUpdateRanges();
        mesh.instanceMatrix.addUpdateRange(0, count * 16);
        mesh.instanceMatrix.needsUpdate = true;
    }

    let lastTier, lastTime;
    function update({ life, quality, autoTier, reducedMotion }) {
        const { weather, elapsed, paused } = life.snapshot;
        leaves.visible = twigs.visible = weather === 'windy';
        if (!leaves.visible) return;
        const tier = quality === 'auto' ? autoTier : quality === 'efficient' ? 2 : 0;
        const t = reducedMotion.matches ? 0 : paused ? elapsed : life.elapsed;
        if (lastTier === tier && lastTime === t) return;
        lastTier = tier;
        lastTime = t;
        // Integrate the varying wind speed analytically. Multiplying elapsed
        // time by the current gust would make debris jump or reverse course.
        const drift = t * 3 + 1.52 * (1 - Math.cos(.83 * t)) + .48 * (1 - Math.cos(1.62 * t + .52));
        const strength = gust(t);
        move(leaves, leafData, leafCounts[tier], drift, strength, false);
        move(twigs, twigData, branchCounts[tier], drift, strength, true);
    }
    return { leaves, twigs, update };
}
