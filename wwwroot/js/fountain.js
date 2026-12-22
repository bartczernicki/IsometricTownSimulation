import * as THREE from 'three';

// The stone fountain and its normal trickle are static. For the hourly show,
// one pool of droplets traces a crown above the finial and a ring of fans
// around the bottom basin. Both ends of every jet remain over water.
export function createFountainDisplay(parent, origin, story) {
    const jets = 24, samples = 31;
    const spray = new THREE.InstancedMesh(new THREE.SphereGeometry(1, 6, 4),
        new THREE.MeshBasicMaterial({ transparent: true, depthWrite: false }), jets * samples);
    spray.position.copy(origin);
    spray.visible = false;
    spray.frustumCulled = false;
    spray.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    parent.add(spray);
    const sea = new THREE.Color('#78d3d7'), foam = new THREE.Color('#f4ffff');
    const tint = new THREE.Color();
    for (let i = 0; i < spray.count; i++)
        spray.setColorAt(i, tint.lerpColors(sea, foam, i % 5 / 4));
    const drop = new THREE.Object3D(), up = new THREE.Vector3(0, 1, 0), tangent = new THREE.Vector3();
    const smooth = THREE.MathUtils.smoothstep;
    function draw(age) {
        const rise = smooth(age, 0, .86) * (1 - smooth(age, duration - .86, duration));
        const flourish = smooth(age, duration * .54, duration * .74);
        spray.material.opacity = .78 * rise;
        for (let i = 0; i < jets; i++) {
            const crown = i >= 16;
            const angle = i * Math.PI / (crown ? 4 : 8);
            const x = Math.cos(angle), z = Math.sin(angle);
            const pulse = .5 + .5 * Math.sin(5 * age - 3 * angle);
            const lift = rise * (crown ? 2.8 + .78 * pulse + flourish : 1.28 + 1.57 * pulse + .7 * flourish);
            const travel = crown ? 1.06 : 1.13;
            const fall = crown ? 1.13 : 0;
            const run = age * (crown ? .64 : .85) + i * .213;
            for (let j = 0; j < samples; j++) {
                const t = (j / samples + run) % 1;
                const radius = (crown ? .09 : 1.63) + travel * t;
                const y = (crown ? 3.1 : .825) + 4 * lift * t * (1 - t) - fall * t;
                drop.position.set(radius * x, y, radius * z);
                tangent.set(travel * x, 4 * lift * (1 - 2 * t) - fall, travel * z);
                const w = (crown ? .072 : .058) * (1 - .47 * t);
                drop.scale.set(w, w + tangent.length() * (.54 - .35 * t) / samples, w);
                drop.quaternion.setFromUnitVectors(up, tangent.normalize());
                drop.updateMatrix();
                spray.setMatrixAt(i * samples + j, drop.matrix);
            }
        }
        spray.instanceMatrix.needsUpdate = true;
    }

    // Consult the C# schedule only on clock transitions. Interpolate the
    // spray between snapshots using the same elapsed time as the town.
    const normal = story.status;
    let previous, clockRevision, started = 0, duration = 0, lastFrame;
    function update(snapshot, elapsed, fountainClock, revision = 0, reducedMotion = false) {
        if (snapshot !== previous) {
            if (!previous || revision !== clockRevision || snapshot.elapsed < previous.elapsed ||
                (snapshot.elapsed === previous.elapsed && snapshot.time !== previous.time) ||
                Math.floor(snapshot.time) !== Math.floor(previous.time)) {
                const next = fountainClock(previous, snapshot, revision !== clockRevision);
                if (next !== null) {
                    started = snapshot.elapsed;
                    duration = next;
                }
            }
            previous = snapshot;
            clockRevision = revision;
        }
        const age = elapsed - started;
        const active = age >= 0 && age < duration;
        if (active !== spray.visible) {
            spray.visible = active;
            story.status = active ? 'Hourly water display' : normal;
            lastFrame = undefined;
        }
        if (!active) return;
        const frame = reducedMotion ? 2 : age;
        if (frame !== lastFrame) draw(frame);
        lastFrame = frame;
    }
    return { spray, update };
}
