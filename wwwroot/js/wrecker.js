import * as THREE from 'three';
import { box, cylinder, beam, text, mesh, sphere } from './world.js';

const iron = '#384c4d', brass = '#daae58', enamel = '#a53c2c';

// The boom is fixed to the chassis. Only the bridle and the customer's
// front suspension move, so the truck still uses the shared vehicle batches.
export function fitWrecker(group) {
    box(group, iron, 0, 1.65, -1.81, 1.91, .14, 1.44);
    for (const side of [-1, 1]) {
        beam(group, enamel, [side * .74, 1.68, -1.28], [side * .22, 3.01, -2.56], .087);
        beam(group, iron, [side * .74, 1.68, -2.42], [side * .22, 3.01, -2.56], .061);
        box(group, enamel, side * .95, 1.57, -1.72, .15, .51, 1.76);
        const label = text(group, 'MILLER’S', side * 1.034, 1.58, -1.73, 1.64, .39, '#fff1bc', enamel, { size: 52, border: false });
        label.rotation.y = side * Math.PI / 2;
        cylinder(group, brass, side * .22, 3.01, -2.56, .15, .09, Math.PI / 2);
        sphere(group, '#bf4330', side * .77, 1.4, -2.57, .09);
    }
    cylinder(group, iron, 0, 3.01, -2.56, .115, .48, Math.PI / 2);
    cylinder(group, brass, 0, 1.87, -1.95, .22, .62, Math.PI / 2);
    beam(group, iron, [0, 2.08, -1.92], [0, 3.12, -2.56], .033);
    const spare = mesh(group, 'torus', '#27332f', 0, 1.94, -1.55, .41, .41, .86);
    spare.rotation.x = -.25;
    box(group, iron, 0, 1.98, -.62, .47, .1, .26);
    cylinder(group, '#ec9b30', 0, 2.13, -.62, .145, .23);
}

// Attach to the two interpolated cars after both have moved. Reusing the
// three cable meshes avoids per-frame allocations and keeps a paused tow taut.
export function createRigging(world, cars) {
    const rig = new THREE.Group();
    world.dynamic.add(rig);
    const lines = Array.from({ length: 3 }, () => cylinder(rig, iron, 0, 0, 0, .035, 1));
    const hook = sphere(rig, brass, 0, 0, 0, .103);
    const from = new THREE.Vector3(), end = new THREE.Vector3(), direction = new THREE.Vector3();
    const up = new THREE.Vector3(0, 1, 0);
    let lifted;
    rig.name = 'Wrecker bridle';
    function span(line, a, b) {
        direction.subVectors(b, a);
        line.scale.y = direction.length();
        line.position.lerpVectors(a, b, .5);
        line.quaternion.setFromUnitVectors(up, direction.normalize());
    }
    return repairs => {
        const job = repairs?.find(r => r.phase === 'Hitching' || r.phase === 'Towing');
        const motor = job && cars[job.vehicleId];
        if (lifted && lifted !== motor) {
            lifted.group.rotation.set(0, lifted.yaw, 0, 'XYZ');
            lifted.group.position.y = .43;
            lifted = null;
        }
        rig.visible = !!motor;
        if (!motor) return;
        const car = motor.group;
        const truck = cars[job.truckId].group;
        const pull = job.phase === 'Towing' ? 1 : job.progress;
        const lift = Math.max(0, (pull - .65) / .35);
        lifted = motor;
        // Keep the interpolated turn. Only pitch changes when the chains
        // tighten, with the rear axle remaining on the road.
        car.rotation.set(-.125 * lift, car.rotation.y, 0, 'YXZ');
        car.position.y = .43 + .165 * lift;
        from.set(0, 3.03, -2.56).applyQuaternion(truck.quaternion).add(truck.position);
        end.set(0, .63, 2.42).applyQuaternion(car.quaternion).add(car.position);
        const joint = hook.position.lerpVectors(from, end, Math.min(1, .17 + pull * 1.6));
        span(lines[0], from, joint);
        for (let i = 0; i < 2; i++) {
            lines[i + 1].visible = pull > .52;
            end.set(i ? .68 : -.68, .58, 2.14).applyQuaternion(car.quaternion).add(car.position);
            span(lines[i + 1], joint, end);
        }
    };
}
