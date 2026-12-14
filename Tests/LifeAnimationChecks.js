import * as THREE from 'three';
import { createWorld, pickStory } from '/js/world.js';
import { buildStreetLife } from '/js/street-life.js';
import { createLife, batchAnimatedModels } from '/js/life.js';
import { advanceRain } from '/js/gpu-rain.js';

function check(value, message) {
    if (!value) throw new Error(message);
}

function near(actual, expected, message) {
    check(Math.abs(actual - expected) < 1e-7, `${message} (${actual} vs ${expected})`);
}

function fixture() {
    const snapshot = structuredClone(maplewood.agents());
    snapshot.neighbors = snapshot.neighbors.slice(0, 30);
    snapshot.cars = snapshot.cars.slice(0, 12);
    Object.assign(snapshot, { weather: 'clear', paused: false, elapsed: 0, speed: 1,
        train: { x: -20, velocity: 2, visible: true } });
    snapshot.neighbors.forEach((n, i) => Object.assign(n, { active: true, inside: false, vehicleId: null, interaction: null,
        walking: true, x: i * 2, z: 5, yaw: Math.PI - .1, state: 'walking', phase: 0, actionProgress: 0 }));
    snapshot.cars.forEach((c, i) => Object.assign(c, { x: i * 5, z: -3, velocity: 1, active: i < 6, broken: false, hood: 0 }));
    // The smallest adult still has to reach a nozzle at a fixed world height.
    snapshot.neighbors[2].appearance = { ...snapshot.neighbors[2].appearance, height: .91, width: .79, body: 0 };
    Object.assign(snapshot.neighbors[7], { state: 'hopscotch', walking: false, phase: Math.PI / 6 });
    const scene = new THREE.Scene(), world = createWorld(scene, snapshot.layout);
    const life = createLife(world, snapshot);
    life.animate(0, 0, .25);
    return { scene, world, life, snapshot };
}

export async function runLifeAnimationChecks() {
    const { world, life, snapshot } = fixture();
    const first = world.selectable[0];
    world.register(new THREE.Group(), { id: first.id });
    check(world.storiesById.get(first.id) === first, 'Registration changed original story');
    for (const id of [0, 1, 2, 3, 4, 7, 10]) {
        const story = world.storiesById.get('person-' + id);
        check(story.name === snapshot.neighbors[id].name && story.description.includes(story.name), 'Story disagrees with resident ' + id);
    }
    const person = life.people[12], car = life.cars[0];
    let frames = 0;
    for (const speed of [1, 4]) for (const fps of [30, 60, 120]) {
        snapshot.speed = speed;
        life.applySnapshot(snapshot); life.animate(0, 0, .25);
        let next = structuredClone(snapshot);
        next.elapsed = .2 * speed;
        next.neighbors[12].x += 2;
        next.neighbors[12].yaw = -Math.PI + .1;
        next.neighbors[12].phase += next.elapsed;
        next.cars[0].x += 1;
        next.train.x += 2;
        life.applySnapshot(next);
        // Interpolate between the two stride endpoints. Applying sine to the
        // interpolated phase instead would change motion at intermediate frames.
        const cycle = next.neighbors[12].phase * (person.role === 'chase' ? 8 : 5.5);
        const targetLeg = Math.sin(cycle) * .5;
        const count = fps / 5;
        for (let i = 1; i <= count + 2; i++) {
            life.animate(1 / fps, i / fps, .25);
            const progress = Math.min(1, i / count);
            near(person.group.position.x, 24 + 2 * progress, 'Walking');
            near(person.group.rotation.y, Math.PI - .1 + .2 * progress, 'Shortest turn');
            near(car.group.position.x, progress, 'Driving');
            near(life.train.group.position.x, -20 + 2 * progress, 'Train movement');
            near(life.elapsed, next.elapsed * progress, 'Presentation clock');
            near(life.birds[0].group.position.x, Math.sin(life.elapsed * .12) * life.birds[0].radius, 'Bird orbit');
            near(person.legs[0].rotation.x, targetLeg * progress, 'Interpolated local pose');
            near(life.people[7].group.position.y, .65, 'Hop height must not accumulate');
            frames++;
        }
        check(life.exhaust.count === 3 * next.cars.filter(c => c.active && c.kind !== 'bicycle').length, 'Inactive exhaust');
        // A slow snapshot can leave several settled frames in a running town.
        // Changing a car at the same time still has to invalidate both emitters.
        const particles = [life.exhaust, life.smoke, life.sparkles, life.droplets];
        const versions = particles.map(p => p.instanceMatrix.version);
        life.animate(1 / fps, 1, .25);
        check(particles.every((p, i) => p.instanceMatrix.version === versions[i]), 'Settled particle upload');
        const stalled = structuredClone(next);
        const engine = stalled.cars.find(c => c.active && c.kind !== 'bicycle');
        const smoke = life.smoke.count, exhaust = life.exhaust.count;
        engine.broken = true;
        life.applySnapshot(stalled); life.animate(0, 1, .25);
        check(life.smoke.count === smoke + 9 && life.exhaust.count === exhaust - 3, 'Same-time breakdown');
        check(life.sparkles.instanceMatrix.version === versions[2], 'Stationary fountain was uploaded');
        next = structuredClone(next);
        next.elapsed += .1 * speed;
        next.neighbors[12].revision = (next.neighbors[12].revision ?? 0) + 1;
        next.neighbors[12].x = 9;
        next.cars[6].active = true; next.cars[6].x = -10;
        next.train.x = -80;
        life.applySnapshot(next);
        life.animate(1 / fps, 1, .25);
        near(person.group.position.x, 9, 'Forced relocation');
        near(life.cars[6].group.position.x, -10, 'Reactivated vehicle');
        near(life.train.group.position.x, -80, 'Train wrap');
        const paused = structuredClone(next);
        paused.paused = true;
        paused.cars[0].x += 1;
        life.applySnapshot(paused); life.animate(1 / fps, 1, .25);
        near(car.group.position.x, paused.cars[0].x, 'Pause commits current frame');
        const version = life.exhaust.instanceMatrix.version;
        life.animate(1 / fps, 2, .25);
        check(life.exhaust.instanceMatrix.version === version, 'Paused particles uploaded unchanged matrices');
    }
    const rain = new Float32Array([0, .6, 0, 0, 1.5, 0, 0, 2, 0, 0, 2.9, 0]);
    advanceRain(rain, .25);
    near(rain[1], 28, 'Rain resets at ground level');
    near(rain[7], 1.75, 'Rain advances');
    life.dispose();
    return { frames, fps: [30, 60, 120], speeds: [1, 4], localPose: true, particles: true, rain: true };
}

// C# tests the walls. Include individual rendered details here, down to lamp
// bases, pickets and the tires stacked beside the service bays.
function checkStreetClearance(world) {
    const { parkingBays, roadX, roadZ } = world.layout;
    check(parkingBays.length > 80, 'Missing parking layout');
    const parts = [], bounds = new THREE.Box3();
    world.statics.updateMatrixWorld(true);
    world.statics.traverse(part => {
        if (!part.isMesh) return;
        bounds.setFromObject(part);
        const { min, max } = bounds;
        if (min.y > 3.63 || max.y < .58) return;
        parts.push({ x: (min.x + max.x) / 2, z: (min.z + max.z) / 2,
            w: (max.x - min.x) / 2, d: (max.z - min.z) / 2 });
    });
    function clear(objects, id, x, z, fx, fz, length, width) {
        const ax = Math.abs(fx), az = Math.abs(fz);
        for (const p of objects) {
            const dx = p.x - x, dz = p.z - z;
            if (Math.abs(dx) > ax * length + az * width + p.w || Math.abs(dz) > az * length + ax * width + p.d ||
                Math.abs(dx * fx + dz * fz) > length + p.w * ax + p.d * az ||
                Math.abs(dx * fz - dz * fx) > width + p.w * az + p.d * ax) continue;
            throw new Error(`Scenery at ${p.x},${p.z} obstructs ${id}`);
        }
    }
    for (const x of roadX) clear(parts, 'road x=' + x, x, world.layout.centerZ, 0, 1, (roadZ.at(-1) - roadZ[0]) / 2 + 2.86, 2.86);
    for (const z of roadZ) clear(parts, 'road z=' + z, 0, z, 1, 0, roadX.at(-1) + 2.86, 2.86);
    for (const { id, x, z, yaw } of parkingBays) {
        const nearby = parts.filter(p => Math.abs(p.x - x) < p.w + 9 && Math.abs(p.z - z) < p.d + 9);
        const dx = Math.sin(yaw), dz = Math.cos(yaw), horizontal = Math.abs(dx) > .5;
        const offset = Math.min(...(horizontal ? roadZ : roadX).map(v => Math.abs(v - (horizontal ? z : x)))) - 1.65;
        // Sample both directions of TownParking.AddParkingCurve from the bay
        // out to the lane. Enclose the sedan nose and the delivery truck tail.
        for (const dir of [-1, 1]) {
            const at = (along, across) => new THREE.Vector2(x + dx * dir * along + dz * across, z + dz * dir * along - dx * across);
            const path = new THREE.CubicBezierCurve(at(0, 0), at(1, 0), at(.5, offset), at(3.85, offset));
            for (let step = 0; step <= 16; step++) {
                const point = path.getPoint(step / 16), facing = path.getTangent(step / 16).multiplyScalar(dir);
                point.addScaledVector(facing, -.31);
                clear(nearby, 'bay ' + id, point.x, point.y, facing.x, facing.y, 2.56, 1.21);
            }
        }
    }
}

export async function runPickingChecks() {
    const { scene, world, life, snapshot } = fixture();
    buildStreetLife(world, snapshot);
    checkStreetClearance(world);
    world.finishStatics();
    const roots = [...life.people, ...life.cars, ...life.parked, life.train].map(item => item.group);
    const batches = batchAnimatedModels(scene, roots);
    scene.updateMatrixWorld(true);
    const raycaster = new THREE.Raycaster();
    raycaster.layers.enable(1);
    const cast = raycaster.intersectObjects.bind(raycaster);
    let tested = 0, cases = 0;
    raycaster.intersectObjects = (parts, recurse) => {
        tested += parts.length;
        return cast(parts, recurse);
    };
    const compare = (x, z) => {
        raycaster.set(new THREE.Vector3(x, 50, z), new THREE.Vector3(0, -1, 0));
        const expected = cast(world.pickables, false).find(({ object }) => {
            const story = world.storiesById.get(object.userData.storyId);
            if (!story?.object.visible) return false;
            for (let part = object; part && part !== story.object; part = part.parent)
                if (!part.visible) return false;
            return true;
        })?.object.userData.storyId ?? null;
        const actual = pickStory(world, raycaster);
        check(actual === expected, `Pick mismatch at ${x}, ${z}: ${actual} vs ${expected}`);
        cases++;
        return actual;
    };
    for (const n of life.people) compare(n.group.position.x, n.group.position.z);
    for (const car of life.cars) compare(car.group.position.x, car.group.position.z);
    compare(-20, -50); compare(-46, -50);
    check(compare(200, 200) === null, 'A miss must be null');
    const school = world.storiesById.get('school').object.getWorldPosition(new THREE.Vector3());
    check(compare(school.x, school.z) === 'school', 'Building proxy');
    const garage = compare(33, 28.5);
    check(world.storiesById.get(garage)?.name === 'Miller’s Service Station', 'Service station roof');
    for (const pump of world.pumps) {
        life.people[2].group.position.set(pump.x + .96, .43, 35.68);
        life.cars[0].group.position.set(pump.x, .43, 37.6);
        batches.update();
        check(compare(pump.x, pump.z) === garage, 'Pump selects service station');
        check(compare(pump.x + .96, 35.68) === 'person-2', 'Attendant beside pump');
        check(compare(pump.x, 37.6) === 'car-0', 'Vehicle beside pump');
    }
    // A raised character in front of another tests ordering and hidden roots.
    const front = life.people[12].group;
    front.position.set(10, 8, 5); batches.update();
    check(compare(10, 5) === 'person-12', 'Nearest visible character');
    front.visible = false; batches.update();
    check(compare(10, 5) === 'person-5', 'Hidden character');
    const total = world.pickables.length * cases;
    check(tested < total / 2, 'Broad phase failed to skip most articulated meshes');
    life.dispose();
    return { cases, tested, total };
}

export async function runActivityPoseChecks() {
    const { scene, world, life, snapshot } = fixture();
    world.finishStatics();
    const roots = world.dynamic.children.filter(object => object.isGroup);
    const batches = batchAnimatedModels(scene, roots);
    const frame = (p) => {
        const next = structuredClone(snapshot);
        next.paused = true;
        next.elapsed = p * 10;
        const pose = (index, id, kind, x, z, yaw = 0) => {
            const interaction = { id, kind, x, z, yaw, progress: p };
            Object.assign(next.neighbors[index], { x, z, yaw, phase: p * 8, state: kind,
                walking: false, interaction, actionProgress: p });
        };
        pose(23, 'day/gazebo/23', 'trumpet', 6, -9);
        pose(24, 'day/gazebo/24', 'drum', 7, -10);
        pose(25, 'day/gazebo/25', 'trombone', 8, -9);
        pose(26, 'day/gazebo/26', 'applause', 8, -7);
        pose(27, 'day/diner/27', 'serving', -6, 36);
        pose(28, 'day/books/28', 'opening', 2, -26);
        pose(29, 'motor-0', 'inspecting', -1.64, -1.56, Math.PI / 2);
        Object.assign(next.cars[0], { broken: true, hood: p, occupants: [], velocity: 0 });
        pose(12, 'bench-0-0', 'sitting', -6.66, 5.02);
        pose(13, 'bench-0-1', 'reading', -5.34, 5.02);
        pose(14, 'station-bench-0-0', 'waiting', -38.34, -47.12, Math.PI);
        pose(15, 'cafe-0', 'eating', -12.92, 35.65, Math.PI / 2);
        pose(16, 'cafe-1', 'drinking', -11.08, 35.65, -Math.PI / 2);
        pose(17, 'bench-4-0', 'eating', 10.02, 2.66, Math.PI / 2);
        next.neighbors[17].carriedItem = 'bread';
        pose(18, 'bench-1-1', 'reading', 6, 5);
        next.neighbors[18].carriedItem = 'newspaper';
        pose(19, 'catch-0', 'catch', 10.85, 76.25, Math.PI / 2);
        pose(20, 'catch-1', 'catch', 15.55, 76.25, -Math.PI / 2);
        pose(21, 'hopscotch-0', 'hopscotch', 7.65, 74.4);
        pose(22, 'hopscotch-1', 'hopscotch', 9.05, 73.85);
        pose(7, 'swing', 'swing', 3.45, 74.65);
        const descent = THREE.MathUtils.clamp((p - .66) / .28, 0, 1) ** 2;
        pose(8, 'slide', 'slide', 5.45, 73.75 + 1.2 * Math.min(1, p / .55) + 1.35 * descent);
        pose(9, 'sandbox-0', 'sandbox', 3.7, 77.65);
        pose(10, 'hall-0', 'talking', 4.4, 71.1);
        Object.assign(next.neighbors[2], { state: 'Pumping gasoline', walking: false, yaw: 0,
            x: 30.76, z: 35.68, actionProgress: p, carriedItem: 'toolbox' });
        life.applySnapshot(next);
        life.animate(0, 0, 0);
        batches.update();
        for (const object of batches.group.children) {
            check(object.instanceMatrix.array.every(Number.isFinite), 'Non-finite animated matrix');
        }
    };
    const people = life.people;
    const contact = i => people[i].group.position.y + .675 * people[i].group.scale.y;
    frame(.33);
    for (const i of [12, 13, 15, 16, 17]) {
        near(contact(i), .965, 'Seat contact');
        check(people[i].shins.every(s => s.rotation.x > 1.4), 'Bent knees');
    }
    near(contact(14), 1.415, 'Station seat contact');
    near(people[14].group.rotation.y, Math.PI, 'Facing the tracks');
    near(people[15].group.rotation.y, Math.PI / 2, 'Facing table from left');
    near(people[16].group.rotation.y, -Math.PI / 2, 'Facing table from right');
    near(people[10].group.position.y, .43, 'Standing conversation');
    check(people[13].activityProp?.page && people[13].head.rotation.x > .25, 'Looking down at an open book');
    check(people[17].activityProp?.visible && !people[17].carried.get('bread').visible, 'Eating a purchased lunch');
    check(!people[2].prop.visible && !people[2].carried.get('toolbox').visible, 'Service tools stowed');
    const hand = people[2].elbows[1].localToWorld(new THREE.Vector3(0, -.31, 0));
    const grip = people[2].group.position.clone().add(new THREE.Vector3(.43, 1.27, .55));
    check(hand.distanceTo(grip) < .05, 'Hand meets fuel nozzle');
    const cup = people[16].activityProp, lowered = cup.position.y;
    frame(.5);
    check(cup.position.y > lowered + .15, 'Cup rises to mouth');
    check(people[9].activityProp.visible && people[9].shins[0].rotation.x > 1.5, 'Kneeling with a spade');
    check(people[18].activityProp?.folds?.length === 2 && !people[18].carried.get('newspaper').visible,
        'Open newspaper replaces the folded copy');
    frame(.056);
    check(world.catchBall.visible && world.catchBall.position.y > 2 && Math.abs(world.catchBall.position.x - 13.2) < .05,
        'One ball in flight between the two players');
    frame(.1);
    check(world.catchBall.position.distanceTo(people[20].hand) < .01, 'Ball meets the receiver');
    frame(1.5 / 36);
    check(people[21].group.position.y > .7 && people[22].group.position.y < .5, 'First child hops');
    frame(19.5 / 36);
    check(people[22].group.position.y > .7 && people[21].group.position.y < .5, 'Players swap turns');
    const heights = [];
    for (const p of [.1, .25, .5, .68, .82, .94]) {
        frame(p);
        const plank = world.swing.localToWorld(new THREE.Vector3(0, -1.615, 0));
        near(plank.y, contact(7), 'Rider stays on swing');
        near(plank.z, people[7].group.position.z, 'Rider follows ropes');
        heights.push(people[8].group.position.y);
    }
    check(heights[0] < heights[1] && heights[1] < heights[2] &&
        heights[3] > heights[4] && heights[4] > heights[5], 'Climb and descent');
    frame(.7);
    const drum = people[24].activityProp, brass = people[25].activityProp, server = people[27].activityProp;
    check(drum?.sticks.length === 2 && brass?.slide && server?.visible && people[23].activityProp?.visible,
        'Missing instruments or tray');
    near(people[24].group.position.y, .85, 'Drummer at deck height');
    const slide = brass.slide.position.z, stick = drum.sticks[0].rotation.x;
    frame(.4);
    check(slide !== brass.slide.position.z && stick !== drum.sticks[0].rotation.x, 'Instrument articulation');
    check(life.cars[0].hood.rotation.x < -.4 && life.cars[0].motor.visible && people[29].torso.rotation.x > .6,
        'Inspector and motor pose');
    const paused = people[7].group.position.clone();
    life.animate(.1, 1, 0);
    check(paused.equals(people[7].group.position), 'Paused swing drift');
    life.applySnapshot(snapshot); life.animate(0, 0, 0);
    check(!drum.visible && !brass.visible && !server.visible && !life.cars[0].motor.visible &&
        life.cars[0].hood.rotation.x === 0, 'Lingering performance or inspection');
    check(!world.catchBall.visible, 'No abandoned ball after the game');
    near(people[2].group.rotation.x, 0, 'Released attendant');
    check(!cup.visible && !people[13].engaged && people[13].shins[0].rotation.x === 0 &&
        people[2].prop.visible && world.swing.rotation.x === 0, 'Released props and reset joints');
    life.dispose();
    return { band: true, hood: true, seats: 7, pairedGames: true, newspaper: true, playground: true, reading: true, meal: true, pump: true };
}
