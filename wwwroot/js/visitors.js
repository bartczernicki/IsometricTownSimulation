import * as THREE from 'three';
import { box, sphere, cylinder, rounded, contactShade } from './world.js';

const { lerp, smoothstep } = THREE.MathUtils;
const through = { name: 'Out-of-town motorist', description: 'Passing through Maplewood on the county road.' };
const suppliers = [
    { color: '#3e7152', label: 'VALLEY FARMS', name: 'Valley Farms produce truck',
        description: 'The first fruit and vegetables of the day are on their way to Parker’s Fresh Market.' },
    { color: '#426783', label: 'CLOVER DAIRY', name: 'Clover Dairy truck',
        description: 'Fresh milk, brown eggs and loaves of bread for breakfast at Zofia’s Diner.' },
    { color: '#813f37', label: 'COUNTY SPIRITS', name: 'County Spirits truck',
        description: 'Two cases of liquor for the evening at Ott’s Bar.' }
];

// The same crate travels from the bed into the supplier’s hands and through the door.
function makeCrate(world, index) {
    const crate = new THREE.Group();
    world.dynamic.add(crate);
    box(crate, '#926037', 0, .028, 0, .73, .056, .5);
    for (const side of [-1, 1]) {
        box(crate, '#a77643', side * .34, .17, 0, .048, .31, .5);
        for (const y of [.12, .263]) box(crate, '#daaa6a', 0, y, side * .239, .69, .118, .03);
        for (const end of [-1, 1]) box(crate, '#be8b52', .319 * end, .176, side * .248, .069, .34, .042);
    }
    if (index === 0) {
        for (let i = 0; i < 12; i++) {
            const x = (i % 3 - 1) * .193, z = (Math.floor(i / 3) % 2 - .5) * .21;
            const y = i < 6 ? .167 : .33;
            sphere(crate, i % 3 === 0 ? '#87a448' : i % 2 ? '#d04e30' : '#efa936', x, y, z, .109);
            if (i >= 6) sphere(crate, '#4d8043', x + .031, y + .098, z, .047, .02, .026);
        }
    } else for (let i = 0; i < 6; i++) {
        const x = (i % 3 - 1) * .2, z = (i < 3 ? .105 : -.105);
        if (index === 1 && i >= 3) {
            if (i === 3) rounded(crate, '#d39348', -.14, .32, z, .34, .165, .144);
            else sphere(crate, '#ffe6bb', .145 * (i - 3) - .025, .325, z, .065, .09, .067);
        } else {
            const tint = index === 1 ? '#fdf3d9' : i % 2 ? '#6a391e' : '#345143';
            cylinder(crate, tint, x, .241, z, .085, .39);
            sphere(crate, tint, x, .43, z, .085, .074, .085);
            cylinder(crate, tint, x, .494, z, .042, .15);
            cylinder(crate, index === 1 ? '#da6454' : '#dbb668', x, .573, z, .049, .053);
            cylinder(crate, '#ecd69e', x, .341, z, .087, .086);
        }
    }
    return crate;
}

export function receivingPose(supplier, pose, visit, indoorPose) {
    const { reception: t, doorX: x, doorZ: z, action, phase } = supplier;
    const returning = action === 'ToCab' || action === 'Board' || action === 'Back' && supplier.last;
    const frame = { ...pose, walking: t < 1, phase: phase + t * 18, state: returning ? 'Putting away supplies' : 'Returning to the door' };
    if (visit && t < .76) return indoorPose({ ...visit, kind: 'aisle', progress: 1 - t / .76 }, frame);
    // Walk around the end of the counter via the same aisle as the bartender.
    if (!visit && t < .76) {
        const k = t / .76;
        frame.x = lerp(pose.x, x, Math.min(1, k * 2));
        frame.z = lerp(pose.z, z - 1.15, Math.max(0, k * 2 - 1));
        frame.yaw = (k < .5 ? Math.PI / 2 : 0) + (returning ? Math.PI : 0);
    } else {
        frame.x = x;
        frame.z = z - (1 - t) * 1.15 / .24;
        frame.yaw = returning ? Math.PI : 0;
    }
    frame.interaction = { ...pose.interaction, kind: 'aisle' };
    return frame;
}

function carry(person, lift, reach = 0) {
    for (let i = 0; i < 2; i++) {
        person.arms[i].rotation.set(-.71 * lift - reach * .85, 0, (i ? 1 : -1) * .12 * lift);
        person.elbows[i].rotation.x = -.97 * lift + .4 * reach;
    }
}

function unload(car, driver, people, blend, move) {
    const { person, crates, state } = driver;
    const { action, owner, doorX, doorZ } = state;
    const t = lerp(driver.fromProgress, state.progress, blend);
    const phase = lerp(driver.fromPhase, state.phase, blend);
    move(person, blend);
    const body = person.group;
    const step = action === 'Exit' ? 1 - t : action === 'Board' ? t : 0;
    body.position.z += step * .66;
    body.position.y += step * .31;
    const swing = ['ToBed', 'Carry', 'Back', 'ToCab'].includes(action) ? Math.sin(phase) : 0;
    const reach = action === 'Lift' ? smoothstep(t, 0, .37) * (1 - smoothstep(t, .57, 1)) : 0;
    const holding = action === 'Lift' ? smoothstep(t, 0, .35) : action === 'Carry' ? 1 :
        action === 'Handoff' ? 1 - smoothstep(t, .46, .8) : 0;
    const accept = action === 'Handoff' ? smoothstep(t, 0, .49) * (1 - smoothstep(t, .7, 1)) : 0;
    carry(person, holding, reach);
    for (let i = 0; i < 2; i++) {
        const amount = i ? swing : -swing;
        person.legs[i].rotation.x = .45 * amount;
        person.shins[i].rotation.x = Math.max(0, amount) * .37;
        person.arms[i].rotation.x -= .4 * amount * (1 - holding);
    }
    person.torso.rotation.x = .08 * holding + .12 * reach + step * .2;
    person.head.rotation.x = action === 'Carry' ? .19 : 0;
    if (state.reception >= .99) carry(people[owner], accept, .28 * accept);

    // Keep the staged boxes on the running board until the driver reaches up.
    if (holding <= 0 && action !== 'Handoff') return;
    const crate = crates[car.pose.totalCargo - car.pose.cargo];
    const lift = action === 'Lift' ? smoothstep(t, .29, .97) : 1;
    const pass = action === 'Handoff' ? smoothstep(t, .25, 1) : 0;
    const yaw = body.rotation.y;
    crate.position.lerp(new THREE.Vector3(body.position.x + Math.sin(yaw) * .47,
        body.position.y + .856 + .043 * Math.abs(swing), body.position.z + Math.cos(yaw) * .47), lift);
    crate.position.y += Math.sin(Math.PI * lift) * .27;
    crate.position.x = lerp(crate.position.x, doorX, pass);
    crate.position.z = lerp(crate.position.z, doorZ - .68, pass);
    crate.position.y -= .17 * pass;
    crate.rotation.y = lerp(0, yaw, lift);
}

export function createVisitors(world, first, vehicle, character) {
    const fleet = [through, through, ...suppliers].map((info, i) => {
        const cargo = i >= 2, id = first + i;
        const car = vehicle(world, cargo ? 'delivery' : 'sedan', id, false, null, info);
        car.group.visible = false;
        if (cargo) {
            const person = character(world, { id, role: 'supplier' }, false);
            const shadow = new THREE.Mesh(new THREE.PlaneGeometry(.97, .63), contactShade(.33));
            shadow.rotation.x = -Math.PI / 2;
            shadow.position.y = .025;
            person.group.add(shadow);
            world.dynamic.add(person.group);
            person.group.visible = false;
            const crates = Array.from({ length: 4 }, () => makeCrate(world, i - 2));
            for (const box of crates) box.visible = false;
            car.driver = { person, crates };
        }
        return car;
    });
    const receivers = new Map();
    return {
        fleet, receivers,
        apply(poses, duration, target) {
            receivers.clear();
            for (let i = 0; i < fleet.length; i++) {
                const car = fleet[i], driver = car.driver, pose = poses?.find(v => v.id === first + i);
                const reset = !duration || !car.group.visible || car.revision !== pose?.revision;
                car.group.visible = !!pose;
                if (driver) {
                    driver.person.group.visible = !!pose?.driver;
                    driver.crates.forEach((box, index) => box.visible = !!pose && index < pose.totalCargo && index >= pose.totalCargo - pose.cargo);
                }
                car.pose = pose;
                if (!pose) continue;
                target(car, pose, reset);
                world.storiesById.get('visitor-' + pose.id).status = pose.status;
                car.driverParts.forEach(p => p.visible = !pose.driver);
                if (!driver) continue;
                const next = pose.driver, old = driver.state;
                driver.state = next;
                if (!next) continue;
                driver.fromPhase = reset || !old ? next.phase : old.phase;
                driver.fromProgress = reset || old?.action !== next.action ? next.progress : old.progress;
                target(driver.person, next, reset || !old);
                if (next.reception > 0) receivers.set(next.owner, { ...next, last: pose.cargo === 0 });
            }
        },
        animate(people, blend, move, dt, night) {
            for (const car of fleet) {
                if (!car.group.visible) continue;
                move(car, blend);
                for (const wheel of car.wheels) wheel.rotation.x += car.pose.velocity * dt / car.radius;
                car.bulbs.visible = !car.pose.driver && night > .1;
                car.lenses.visible = !car.bulbs.visible;
                if (!car.driver) continue;
                car.driver.crates.forEach((box, i) => {
                    if (!box.visible) return;
                    box.position.set(i < 2 ? -.49 : .49, 1.25, -2.15 + (i % 2) * .7).applyQuaternion(car.group.quaternion).add(car.group.position);
                    box.rotation.y = car.group.rotation.y + Math.PI / 2;
                });
                if (car.driver.state) unload(car, car.driver, people, blend, move);
            }
        }
    };
}
