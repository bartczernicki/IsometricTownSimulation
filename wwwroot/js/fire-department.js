import * as THREE from 'three';
import { box, cylinder, sphere, canvasTexture } from './world.js';

const { lerp, smoothstep } = THREE.MathUtils;
const up = new THREE.Vector3(0, 1, 0);
const vec = (x, y, z) => new THREE.Vector3(x, y, z);

// Shared geometry keeps the cost of a fire independent of the number of tenants.
function effects(parent) {
    const root = new THREE.Group();
    parent.add(root);
    const dummy = new THREE.Object3D(), color = new THREE.Color();
    function particles(count, meshMaterial) {
        const cloud = new THREE.InstancedMesh(new THREE.SphereGeometry(1, 8, 6), meshMaterial, count);
        cloud.frustumCulled = false;
        cloud.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
        root.add(cloud);
        return cloud;
    }
    const flame = particles(96, new THREE.MeshBasicMaterial({ toneMapped: false }));
    // Taper the tips so the moving tongues of fire join at each sill.
    const points = flame.geometry.attributes.position;
    for (let i = 0; i < points.count; i++) {
        const y = points.getY(i), width = 1 - .67 * y;
        points.setXYZ(i, points.getX(i) * width + .32 * y * y, y, points.getZ(i) * width);
    }
    const smoke = particles(64, new THREE.MeshStandardMaterial({ transparent: true, opacity: .42, depthWrite: false }));
    const spray = particles(84, new THREE.MeshBasicMaterial({ color: '#c3f2ff', transparent: true, opacity: .78 }));
    const texture = canvasTexture(64, 64, ctx => {
        const g = ctx.createRadialGradient(32, 32, 0, 32, 32, 32);
        g.addColorStop(0, '#ff942abb');
        g.addColorStop(1, '#ff5f0000');
        ctx.fillStyle = g;
        ctx.fillRect(0, 0, 64, 64);
    });
    const glows = Array.from({ length: 12 }, () => {
        const sprite = new THREE.Sprite(new THREE.SpriteMaterial({ map: texture, blending: THREE.AdditiveBlending, depthWrite: false }));
        root.add(sprite);
        return sprite;
    });
    function put(batch, n, x, y, z, w, h, tint) {
        dummy.position.set(x, y, z);
        dummy.scale.set(w, h, w);
        dummy.updateMatrix();
        batch.setMatrixAt(n, dummy.matrix);
        if (tint) batch.setColorAt(n, color.set(tint));
    }
    function flush(batch, count) {
        batch.count = count;
        batch.instanceMatrix.needsUpdate = true;
        if (batch.instanceColor) batch.instanceColor.needsUpdate = true;
    }
    function line(radius, paint) {
        const pipe = cylinder(root, paint, 0, 0, 0, radius, 1);
        pipe.castShadow = false;
        return (a, b) => {
            pipe.position.lerpVectors(a, b, .5);
            const delta = b.clone().sub(a);
            pipe.scale.y = delta.length();
            pipe.quaternion.setFromUnitVectors(up, delta.normalize());
        };
    }
    // The articulated boom reaches over the parking strip and holds the
    // ladder upright with its foot on the pavement.
    const boom = line(.18, '#ad3827'), extension = line(.13, '#d3ac67');
    const hinge = sphere(root, '#d5a851', 0, 0, 0, .24);
    function support(truck, foot, rail, reach) {
        hinge.visible = reach > 0;
        if (!hinge.visible) {
            boom(truck, truck);
            extension(truck, truck);
            return;
        }
        const mount = truck.clone().add(vec(0, 2.32, 0));
        const joint = foot.clone().lerp(rail, Math.min(reach, 2.8 / (rail.y - foot.y)));
        hinge.position.lerpVectors(mount, joint, .54);
        hinge.position.y += .6;
        boom(mount, hinge.position);
        extension(hinge.position, joint);
    }
    const hose = [line(.057, '#b59b63'), line(.057, '#b59b63')];
    const ladder = new THREE.Group();
    root.add(ladder);
    for (const s of [-1, 1]) box(ladder, '#d4b278', s * .36, .5, 0, .08, 1, .1);
    for (let j = 1; j < 25; j++) box(ladder, '#dee3dc', 0, j / 25, 0, .7, .006, .06);
    return { root, ladder, hose, support, draw(f, time, panes, nozzle, end, reduced) {
        const size = (.24 + .76 * smoothstep(f.age, 0, 38)) * (1 - Math.max(0, f.water) ** 1.65);
        const count = Math.ceil(12 * size);
        let flames = 0;
        for (let i = 0; i < glows.length; i++) {
            const g = glows[i];
            g.visible = i < count;
            if (!g.visible) continue;
            const p = panes[i], strength = Math.min(1, size * 12 - i);
            g.position.copy(p);
            g.scale.setScalar(4.4 * strength);
            for (let j = 0; j < 8; j++) {
                const phase = (time * (reduced ? .55 : 1.45) + .381 * j + .33 * i) % 1;
                const radius = (.17 + .32 * (1 - phase)) * strength;
                put(flame, flames++, p.x + .38 * Math.cos(j * 9 + phase), p.y - .7 + phase * (1.45 + size),
                    p.z + .4 * Math.sin(j * 7 + phase), radius, radius * (2.15 + phase),
                    phase < .31 ? '#fff196' : phase < .62 ? '#ffad21' : '#f14a16');
            }
        }
        flush(flame, flames);
        let clouds = 0;
        for (let j = 0; j < 64 && count; j++) {
            const p = panes[j % count], u = (time * .17 + .618 * j) % 1;
            const r = (.35 + u * 1.85) * Math.sqrt(size) * (1 - smoothstep(u, .72, 1));
            put(smoke, clouds++, p.x + u * u * 4 + .82 * Math.sin(j) * u, p.y + 1 + u * 11,
                p.z + Math.cos(j) * u * 1.4, r, r * 1.1, f.water > .8 ? '#eee4d7' : u < .55 ? '#484645' : '#807b79');
        }
        flush(smoke, clouds);
        let drops = 0;
        if (f.water >= 0 && f.water < 1) {
            // Direct the stream at exposed windows, never through the building.
            let aim = panes[Math.floor(time / 3) % count];
            if (Math.abs(aim.x) > 28.5) {
                const front = panes.find(p => Math.abs(p.x) < 28.5);
                aim = vec(front.x, aim.y, aim.z);
            }
            hose[0](end, vec(nozzle.x, .51, nozzle.z));
            hose[1](vec(nozzle.x, .51, nozzle.z), nozzle);
            for (let j = 0; j < 84; j++) {
                const u = (time * 1.08 + j / 84) % 1;
                const r = .052 + u * .066;
                put(spray, drops++, lerp(nozzle.x, aim.x, u), lerp(nozzle.y, aim.y, u) + 7 * u * (1 - u),
                    lerp(nozzle.z, aim.z, u) + Math.sin(j * 2.5) * u * u * .21, r, r * 1.34);
            }
        } else for (const segment of hose) segment(end, end);
        flush(spray, drops);
    }};
}

export function fireDepartment(world, vehicle, character) {
    const trucks = world.bayDoors.map((door, i) => {
        const truck = vehicle(world, 'fire', 85 + i, false, null, {
            pump: i === 0,
            name: i ? 'Maplewood Ladder No. 2' : 'Maplewood Engine No. 1',
            description: i ? 'The ladder company brings residents down from upper balconies.' : 'The pump crew works the hose line at apartment fires.'
        });
        truck.lamp = new THREE.MeshBasicMaterial({ color: '#ba2010', toneMapped: false });
        cylinder(truck.group, '#ddbf82', 0, 1.98, .34, .18, .12);
        sphere(truck.group, truck.lamp, 0, 2.14, .34, .154, .18, .154);
        truck.bay = door.position.x;
        return truck;
    });
    const crew = Array.from({ length: 4 }, (_, i) => {
        const actor = character(world, { id: 340 + i, role: 'firefighter', female: false }, false);
        world.dynamic.add(actor.group);
        actor.umbrella.visible = false;
        return actor;
    });
    const fx = effects(world.dynamic);
    let scene, panes;
    function apply(fire, target) {
        if (fire && (!scene || scene.site !== fire.site || scene.unit !== fire.unit)) {
            const windows = world.apartments.get(fire.site).windows;
            const m = new THREE.Matrix4();
            panes = Array.from({ length: windows.count }, (_, j) => {
                windows.getMatrixAt(j, m);
                return vec(0, 0, .34).applyMatrix4(m);
            });
            const origin = panes[fire.unit];
            panes.sort((a,b) => a.distanceToSquared(origin) - b.distanceToSquared(origin));
            // A fire on the far facade spreads around the corner. Show the
            // front windows catching, even from the street-side event camera.
            const face = panes.filter(p => Math.abs(p.x) < 28.5);
            for (const [i, pane] of face.slice(0, 4).entries()) {
                // Include one visible window among the first three, even
                // when the player starts the incident with time paused.
                const target = 2 + i * 2;
                const at = panes.indexOf(pane);
                if (at > target) panes.splice(target, 0, panes.splice(at, 1)[0]);
            }
        }
        scene = fire;
        trucks.forEach((c, i) => {
            const s = fire?.engines[i] ?? { x: c.bay, z: 56.6, yaw: 0, door: 0, duty: 'Ready', velocity: 0 };
            target(c, s, !c.initialized || !fire);
            c.pose = s;
            const door = world.bayDoors[i];
            door.scale.y = 1 - .97 * s.door;
            door.position.y = .43 + 4.45 * s.door;
            world.storiesById.get('visitor-' + (85 + i)).status = s.duty;
        });
        const station = world.storiesById.get('firehouse');
        const ready = trucks.filter(t => t.pose.duty === 'Ready').length;
        station.status = !fire ? 'Ready for calls' : fire.water >= 1 ? 'Returning to quarters' : 'Responding to a fire';
        station.hours = 'Staffed around the clock';
        station.visitors = ready ? (ready * 2) + ' firefighters · ' + ready + (ready === 1 ? ' truck in the bay' : ' trucks in the bays')
            : 'Both crews out on a call';
        fx.root.visible = !!fire && fire.water < 1;
    }
    function animate(time, dt, blend, move, reduced) {
        for (const c of trucks) {
            move(c, blend);
            for (const wheel of c.wheels) wheel.rotation.x += dt * c.pose.velocity / c.radius;
            const active = c.pose.duty !== 'Ready';
            c.driverParts.forEach(part => part.visible = c.pose.duty === 'Responding' || c.pose.duty === 'Returning');
            c.bulbs.visible = active;
            c.lenses.visible = !active;
            c.lamp.color.set(active && (reduced || Math.sin(time * 9) > 0) ? '#ff7455' : '#8b160e');
        }
        const f = scene, ladder = fx.ladder;
        const rail = f && world.balconies.get(f.site + '/' + (f.balcony ? 0 : 1));
        const side = rail ? Math.sign(rail.x) : 1;
        const base = trucks[1].group.position.clone();
        if (rail) base.set(26 * side, .43, rail.z + 1.8);
        const top = rail && vec(rail.x, rail.y, rail.z);
        ladder.visible = !!rail && f.balcony >= 0 && trucks[1].pose.duty === 'On scene' && f.rescue < 16;
        const reach = ladder.visible ? Math.min(smoothstep(f.rescue, 0, 5), 1 - smoothstep(f.rescue, 14, 16)) : 0;
        fx.support(trucks[1].group.position, base, top, reach);
        if (ladder.visible) {
            const length = base.distanceTo(top);
            ladder.position.copy(base);
            ladder.rotation.order = 'YXZ';
            ladder.rotation.y = Math.atan2(top.x - base.x, top.z - base.z);
            ladder.rotation.x = Math.acos((top.y - base.y) / length);
            ladder.scale.y = length * reach;
        }
        for (const [i, person] of crew.entries()) {
            const truck = trucks[i >> 1], duty = truck.pose.duty;
            const group = person.group;
            group.visible = duty === 'Ready' || duty === 'On scene';
            if (!group.visible) continue;
            const home = duty === 'Ready';
            const boarding = home && f && f.water < 1 ? smoothstep(f.age, 0, i < 2 ? 3 : 6.6) : 0;
            if (home) {
                group.position.set(lerp((i < 2 ? -56.4 : -68) + (i % 2 ? 1 : -1), truck.bay + (i % 2 ? 1.44 : -1.44), boarding), .43, lerp(59.57, 56.6, boarding));
                group.rotation.y = boarding ? (i < 2 ? -1.86 : Math.PI) : (i % 2 ? -1 : 1) + .25 * Math.sin(time * .62 + i);
            } else {
                group.position.copy(truck.group.position);
                // Work at the bumpers, clear of the parking strip. The two
                // pump operators share the gap between the stationary trucks.
                group.position.x += side * (i % 2 ? -.5 : .72);
                group.position.z -= Math.cos(truck.pose.yaw) * 3.08;
                group.rotation.y = side * Math.PI / 2;
                if (i === 3 && ladder.visible) {
                    group.position.lerpVectors(base, top, smoothstep(f.rescue, 3, 6) * (1 - smoothstep(f.rescue, 6, 14)));
                    group.position.z += .43;
                    group.rotation.y = ladder.rotation.y;
                }
            }
            for (let k = 0; k < 2; k++) {
                const stride = (k ? 1 : -1) * Math.sin(8 * time);
                person.arms[k].rotation.x = home ? -.14 - stride * (boarding ? .6 : .1) : -1.64 + .19 * stride;
                person.legs[k].rotation.x = boarding || (i === 3 && ladder.visible) ? stride * .51 : 0;
            }
            person.head.rotation.x = home ? .1 : -.42;
        }
        if (fx.root.visible) {
            const nozzle = crew[0].group.position.clone().add(vec(side * .55, 1.27, 0));
            fx.draw(f, time, panes, nozzle, trucks[0].group.position, reduced);
        }
    }
    return { trucks, crew, apply, animate, fx };
}
