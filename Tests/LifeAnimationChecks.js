import * as THREE from 'three';
import { createWorld, pickStory } from '/js/world.js';
import { buildStreetLife } from '/js/street-life.js';
import { updateGarage } from '/js/garage.js';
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
    snapshot.cars.forEach((c, i) => Object.assign(c, { x: i * 5, z: -3, velocity: 1, driving: true, active: i < 6, broken: false, hood: 0 }));
    // The compact fixture trims the production owner roster at resident 30.
    Object.assign(snapshot.cars.find(c => c.kind === 'bicycle'), { ownerId: 12, occupants: [] });
    // The smallest adult still has to reach a nozzle at a fixed world height.
    snapshot.neighbors[2].appearance = { ...snapshot.neighbors[2].appearance, height: .91, width: .79, body: 0 };
    Object.assign(snapshot.neighbors[7], { state: 'hopscotch', walking: false, phase: Math.PI / 6 });
    const scene = new THREE.Scene(), world = createWorld(scene, snapshot.layout);
    const life = createLife(world, snapshot);
    life.animate(0, 0, .25);
    return { scene, world, life, snapshot };
}

// Test between snapshots. The old feedback from the feet to the center of
// the bed disappeared on every completed frame, including while paused.
function checkSleepers(world, life, initial) {
    for (const address of ['home-0', 'home-2']) {
        const next = structuredClone(initial);
        next.speed = 1;
        const room = world.interiors.get(world.storiesById.get(address).id);
        world.revealed = room.id;
        const home = next.apartments.find(r => r.placeId === address && r.unit === 0);
        const id = home.residentId, n = next.neighbors[id], actor = life.people[id];
        Object.assign(n, { inside: true, walking: false });
        Object.assign(home, { occupied: true, sleeping: true, lit: false });
        const bones = [actor.group, actor.torso, actor.head, ...actor.arms, ...actor.legs];
        const pose = () => {
            actor.group.updateWorldMatrix(true, true);
            return bones.flatMap(part => [...part.matrixWorld.elements]);
        };
        life.applySnapshot(next);
        life.animate(.05, 0, .9);
        const resting = pose();
        check(actor.group.visible && actor.interaction.kind === 'asleep' && actor.hat.every(p => !p.visible), 'Bedtime pose');
        for (let t = 1; t <= 4; t++) {
            const fresh = structuredClone(next);
            fresh.elapsed = .2 * t;
            fresh.neighbors[id].phase = t;
            life.applySnapshot(fresh);
            for (let k = 0; k < 4; k++) {
                life.animate(.05, t, .9);
                check(pose().every((value,j) => Math.abs(value - resting[j]) < 1e-7), 'A sleeper moved between updates');
            }
        }
        next.elapsed = 1;
        Object.assign(home, { sleeping: false, lit: true });
        life.applySnapshot(next);
        life.animate(.05, 1, .9);
        check(actor.interaction.kind === 'sitting' && actor.hat.every(p => p.visible), 'Wake did not restore clothes and chair');
        near(actor.group.rotation.x, 0, 'Wake retained bed tilt');
        near(actor.group.rotation.z, 0, 'Wake retained bed roll');
    }
    world.revealed = null;
}

function checkMotors(life, initial) {
    const next = structuredClone(initial);
    next.paused = false;
    next.speed = 1;
    // Isolate a cab, a patrol wagon and the locomotive.
    next.visitors = [];
    next.fire = null;
    next.weather = 'clear';
    next.cars.slice(2).forEach(car => car.active = false);
    const [cab, patrol] = life.cars;
    const beams = life.reflections.mesh;
    const apply = night => {
        next.elapsed += .25;
        life.applySnapshot(structuredClone(next));
        life.animate(.25, 0, night);
    };
    Object.assign(next.cars[0], { driving:false, velocity:0, occupants:[] });
    Object.assign(next.cars[1], { driving:true, responding:true, velocity:0, occupants:[3, 16, 17] });
    apply(1);
    check(cab.lenses.visible && !cab.bulbs.visible && life.parked.every(c => !c.bulbs.visible), 'Parked lights');
    check(patrol.bulbs.visible && !patrol.lenses.visible && patrol.wagon.beacon.material.emissiveIntensity > 0,
        'Responding wagon at a red light');
    check(beams.visible && beams.count === 5, 'Stopped wagon headlights, two beacon pools and train');
    near(life.train.lamp.material.emissiveIntensity, life.headlight.emissiveIntensity, 'Clipped locomotive headlamp');
    const pose = new THREE.Matrix4();
    beams.getMatrixAt(4, pose);
    check(pose.elements[8] > 0 && Math.abs(pose.elements[10]) < 1e-5, 'Locomotive beam must follow the rails');
    check(patrol.wagon.seats.every(s => s.passenger.visible), 'Both wagon passengers visible');
    next.train.visible = false;
    Object.assign(next.cars[0], { driving:true, velocity:2, yaw:0 });
    Object.assign(next.cars[1], { driving:false, responding:false, boarding:true, occupants:[] });
    apply(1);
    check(cab.bulbs.visible && !patrol.bulbs.visible && !patrol.wagon.beacon.material.emissiveIntensity,
        'Per-vehicle driving lights');
    check(patrol.wagon.seats.every(s => !s.passenger.visible) && patrol.wagon.doors[0].position.z > -1.26,
        'Wagon doors and passenger visibility');
    check(beams.count === 2, 'Only the cab should cast light');
    beams.getMatrixAt(0, pose);
    const dryLength = pose.elements[10], dryBrightness = beams.instanceColor.getX(0);
    next.weather = 'rain';
    next.cars[0].yaw = Math.PI / 2;
    apply(1);
    beams.getMatrixAt(0, pose);
    check(beams.count === 4 && pose.elements[8] > dryLength && beams.instanceColor.getX(0) > dryBrightness,
        'Wet headlights should turn, brighten and reach farther');
    beams.getMatrixAt(1, pose);
    check(pose.elements[8] < 0 && beams.instanceColor.getX(1) > beams.instanceColor.getY(1) * 4,
        'Red taillight reflection must face backwards');
    next.cars[0].broken = true;
    apply(1);
    check(!beams.visible && !beams.count, 'Broken car still casting light');
    next.cars[0].broken = false;
    next.train.visible = true;
    apply(0);
    check(!cab.bulbs.visible && !beams.visible && !beams.count, 'Daytime headlights');
}

function checkBicycles(life, initial) {
    const i = initial.cars.findIndex(c => c.kind === 'bicycle' && c.active);
    const owner = initial.cars[i].ownerId;
    const bike = life.cars[i], resident = life.people[owner];
    const frame = (elapsed, riding, velocity) => {
        const next = structuredClone(initial);
        next.paused = false; next.elapsed = elapsed; next.speed = 1;
        Object.assign(next.cars[i], { occupants: riding ? [owner] : [], velocity });
        Object.assign(next.neighbors[owner], { inside: riding, vehicleId: riding ? i : null });
        life.applySnapshot(next); life.animate(.1, 0, 0);
    };
    frame(0, false, 0);
    check(!bike.rider.group.visible && resident.group.visible && bike.lock.visible, 'A parked bicycle has its lock and no rider');
    frame(.1, true, 2);
    check(bike.rider.id === owner && bike.rider.group.visible && !resident.group.visible && !bike.lock.visible, 'Only the owner rides');
    near(bike.rider.group.scale.y, resident.group.scale.y, 'Rider retains owner height');
    const before = bike.crank.rotation.x;
    frame(.2, true, 2);
    const riding = bike.crank.rotation.x;
    check(riding > before && bike.rider.shins.every(shin => Number.isFinite(shin.rotation.x)), 'Pedaling follows travel');
    frame(.3, true, 0);
    near(bike.crank.rotation.x, riding, 'A waiting rider stops pedaling');
}

function checkTrafficGestures(life, initial) {
    const bicycle = initial.cars.find(c => c.kind === 'bicycle' && c.active);
    const sedan = initial.cars.find(c => c.kind === 'sedan');
    const { rider, crank } = life.cars[bicycle.id], { arm, elbow } = life.cars[sedan.id].driverArm;
    const apply = (elapsed, frustrated = true, velocity = 0, paused = false, reduceMotion = false) => {
        const frame = structuredClone(initial);
        Object.assign(frame, { elapsed, paused, speed: 1 });
        for (const { id, ownerId } of [bicycle, sedan])
            Object.assign(frame.cars[id], { active: true, occupants: [ownerId], driving: true, velocity, frustrated });
        life.applySnapshot(frame);
        life.animate(.25, 0, .25, false, reduceMotion);
    };
    const resting = () => !arm.visible && rider.arms[0].rotation.z === 0 && rider.elbows[0].rotation.x === 0;
    apply(1, false);
    check(resting(), 'No gestures at a routine light');
    apply(2);
    const pedals = crank.rotation.x;
    apply(2.4);
    check(arm.visible && arm.position.x + elbow.position.x < -.9 && elbow.rotation.z < -.6,
        'Driver extends an arm beyond the left window and raises a fist');
    check(rider.arms[0].rotation.z < -1 && rider.elbows[0].rotation.x < -1 && rider.arms[1].rotation.z === 0,
        'Cyclist raises just the left arm');
    const driverPose = elbow.rotation.z, bikePose = rider.elbows[0].rotation.x;
    apply(2.4, true, 0, true);
    life.animate(1, 10, .25);
    near(elbow.rotation.z, driverPose, 'Pause holds the driver pose');
    near(rider.elbows[0].rotation.x, bikePose, 'Pause holds the rider pose');
    apply(2.54);
    check(Math.abs(elbow.rotation.z - driverPose) > .4 && Math.abs(rider.elbows[0].rotation.x - bikePose) > .4,
        'Both fists shake at the elbow');
    near(crank.rotation.x, pedals, 'A frustrated cyclist stays stopped');
    apply(3.5);
    check(resting(), 'Both return to rest after 1.5 seconds');
    apply(6);
    check(resting(), 'A continued wait cannot loop the animation');
    apply(7, false, 2);
    apply(16);
    apply(16.4, true, 0, false, true);
    check(resting(), 'Reduced motion suppresses gestures');
    apply(16.6);
    check(!resting(), 'A later stop can trigger another gesture');
    apply(16.7, false, 1);
    check(resting(), 'Resuming travel immediately restores both poses');
}

function checkTowing(world, life, snapshot) {
    const frame = structuredClone(snapshot);
    const motor = frame.cars[0], truck = frame.cars[3], rendered = life.cars[0];
    const rig = world.dynamic.getObjectByName('Wrecker bridle');
    frame.paused = true;
    Object.assign(motor, { broken: true, occupants: [], x: 30.3, z: 26.3, yaw: Math.PI / 2 });
    Object.assign(truck, { x: 36.5, z: 26.3, yaw: Math.PI / 2 });
    function show(phase) {
        frame.repairs = phase ? [{ vehicleId: 0, truckId: 3, bay: 0, phase, progress: 1 }] : [];
        life.applySnapshot(frame);
        life.animate(.05, 0, 1);
    }
    show('Inspect');
    check(rendered.smoking && !rig.visible, 'Inspection needs smoke before hookup');
    show('Towing');
    check(!rendered.smoking && rig.visible && rendered.group.rotation.x < -.1 && rendered.group.position.y > .55,
        'Hookup lifts the front axle');
    check(rig.children.slice(0,3).every(p => p.visible && p.scale.y > .3), 'Cable and both chains stay attached');
    show('Repair');
    near(rendered.group.position.y, .43, 'Restored suspension at drop-off');
    near(rendered.group.rotation.x, 0, 'Repaired car rests level');
    check(!rig.visible && rendered.motor.visible, 'Garage repair releases the cable and opens the hood');
    motor.broken = false;
    show(null);
    check(!rendered.motor.visible && !rendered.smoking, 'Motor returned to service');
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
    checkBicycles(life, snapshot);
    checkTrafficGestures(life, snapshot);
    checkTowing(world, life, snapshot);
    checkSleepers(world, life, snapshot);
    checkMotors(life, snapshot);
    life.dispose();
    return { frames, fps: [30, 60, 120], speeds: [1, 4], localPose: true, particles: true, rain: true, towing: true, trafficGestures: true };
}

// C# tests the walls. Include individual rendered details here, down to lamp
// bases, pickets and the signs beside the service bays.
function checkStreetClearance(world) {
    const { parkingBays, roadX, roadZ } = world.layout;
    const shutters = new Set(world.garage.bays.flatMap(b => b.doors));
    check(parkingBays.length > 80, 'Missing parking layout');
    const parts = [], bounds = new THREE.Box3();
    world.statics.updateMatrixWorld(true);
    world.statics.traverse(part => {
        if (!part.isMesh) return;
        bounds.setFromObject(part);
        const { min, max } = bounds;
        if (min.y > 3.63 || max.y < .58) return;
        parts.push({ shutter: shutters.has(part.parent?.parent), x: (min.x + max.x) / 2, z: (min.z + max.z) / 2,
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
    // Match both cubics in TownRecovery. Ignore only the opening panels,
    // which are checked separately in their actual animated positions.
    const lot = parts.filter(p => !p.shutter && p.x > 17 && p.x < 49 && p.z > 21 && p.z < 39);
    clear(lot, 'tow truck stand', 24.4, 34.7, 0, -1, 2.69, 1.22);
    clear(lot, 'tow truck driver', 26.15, 34.7, 0, -1, .34, .34);
    const v = (x,z) => new THREE.Vector2(x,z);
    for (const z of [26.3,29.7]) {
        const entry = new THREE.CubicBezierCurve(v(21.65,z+4.4),v(21.65,z+2),v(23,z),v(25.2,z));
        const exit = new THREE.CubicBezierCurve(v(39,z),v(43.3,z),v(45.35,z+.85),v(45.35,z+4.5));
        for (let step = 0; step <= 40; step++) {
            clear(lot, 'workshop bay', 25.2 + 13.8*step/40, z, 1, 0, 2.58, 1.22);
            for (const curve of [entry,exit]) {
                const facing = curve.getTangent(step/40);
                const point = curve.getPoint(step/40).addScaledVector(facing,-.31);
                clear(lot, 'workshop approach', point.x, point.y, facing.x, facing.y, 2.58, 1.22);
            }
        }
    }
    const bikeSpaces = world.layout.bikeRacks.flatMap(rack =>
        rack.spaces.map(space => ({ ...space, yaw: rack.yaw, bike: true })));
    check(bikeSpaces.length >= 10, 'Missing shared bicycle racks');
    for (const { id, x, z, yaw, bike } of [...parkingBays, ...bikeSpaces]) {
        const nearby = parts.filter(p => Math.abs(p.x - x) < p.w + 9 && Math.abs(p.z - z) < p.d + 9);
        const dx = Math.sin(yaw), dz = Math.cos(yaw), horizontal = Math.abs(dx) > .5;
        const offset = Math.min(...(horizontal ? roadZ : roadX).map(v => Math.abs(v - (horizontal ? z : x)))) - 1.65;
        // Sample both directions of TownParking.AddParkingCurve from the bay
        // out to the lane. Enclose the sedan nose and the delivery truck tail.
        for (const dir of [-1, 1]) {
            const at = (along, across) => new THREE.Vector2(x + dx * dir * along + dz * across, z + dz * dir * along - dx * across);
            const path = bike
                ? new THREE.CubicBezierCurve(at(0, 0), at(1.7, 0), at(2.6, offset), at(2.95, offset))
                : new THREE.CubicBezierCurve(at(0, 0), at(1, 0), at(.5, offset), at(3.85, offset));
            for (let step = 0; step <= 16; step++) {
                const point = path.getPoint(step / 16), facing = path.getTangent(step / 16).multiplyScalar(dir);
                if (!bike) point.addScaledVector(facing, -.31);
                clear(nearby, (bike ? 'bike slot ' : 'bay ') + id, point.x, point.y, facing.x, facing.y,
                    bike ? 1.45 : 2.56, bike ? .6 : 1.21);
            }
        }
    }
}

function checkWorkshop(world, scene) {
    const room = world.interiors.get('place-9');
    const { bays } = world.garage;
    const doors = bays.flatMap(b => b.doors);
    const animated = batchAnimatedModels(scene, doors);
    check(doors.length === 4 && room.display.visible && room.floor === .43, 'Missing through bay or concrete floor');
    const matrix = new THREE.Matrix4(), bounds = new THREE.Box3();
    for (const batch of room.display.children) {
        batch.geometry.computeBoundingBox();
        for (let i = 0; i < batch.count; i++) {
            batch.getMatrixAt(i,matrix);
            bounds.copy(batch.geometry.boundingBox).applyMatrix4(matrix).applyMatrix4(room.display.matrixWorld);
            if (bounds.max.y <= .45 || bounds.min.y >= 3.63) continue;
            for (const bay of bays) check(bounds.max.z < bay.z - 1.5 || bounds.min.z > bay.z + 1.5,
                'Shop fittings obstruct bay ' + bay.id);
        }
    }
    for (const bay of bays) {
        for (const p of [0, .25, .5, .75, 1]) {
            updateGarage(world,[{ bay:bay.id, door:p }]);
            animated.update();
            for (const other of bays) for (const door of other.doors) {
                bounds.setFromObject(door);
                if (other !== bay || !p) near(bounds.min.y, .43, 'Shutter no longer meets the floor');
                else check(bounds.min.y >= .43 + p*3.63 && bounds.max.y < 4.75, 'Shutter missing the track');
            }
        }
        room.reveal(true);
        check(!room.model.children.some(part => doors.includes(part)) && doors.every(d => !d.visible), 'Shutter left in cutaway');
        room.reveal(false);
        check(doors.every(d => d.visible) && bay.open === 1, 'Inspection changed a reserved bay');
    }
    updateGarage(world, []);
    animated.update();
    check(bays.every(b => b.open === 0), 'Garage door remained open after departure');
}

export async function runPickingChecks() {
    const { scene, world, life, snapshot } = fixture();
    buildStreetLife(world, snapshot);
    checkStreetClearance(world);
    world.finishStatics();
    const roots = [...life.people, ...life.cars, ...life.parked, life.train].map(item => item.group);
    const batches = batchAnimatedModels(scene, roots);
    scene.updateMatrixWorld(true);
    checkWorkshop(world, scene);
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
    const { catchX, catchZ } = world.layout.playground;
    world.finishStatics();
    const roots = world.dynamic.children.filter(object => object.isGroup);
    const batches = batchAnimatedModels(scene, roots);
    const frame = (p, opponent = 'fight', nightWalk = null, gathering = false) => {
        const next = structuredClone(snapshot);
        next.paused = true;
        next.elapsed = p * 10;
        const pose = (index, id, kind, x, z, yaw = 0) => {
            const interaction = { id, kind, x, z, yaw, progress: p };
            Object.assign(next.neighbors[index], { x, z, yaw, phase: p * 8, state: kind,
                walking: false, interaction, actionProgress: p });
        };
        pose(3, 'event-1/-1', 'arrest', -3, 4);
        pose(4, 'event-1/0', 'detained', -3, 5, Math.PI);
        pose(5, 'event-2/0', opponent === 'fight' ? 'fight' : 'standingback', 0, 4, Math.PI / 2);
        pose(6, 'event-2/1', opponent, 1.2, 4, -Math.PI / 2);
        pose(1, 'event-2/watch/1', 'spectator', .6, 6.8, Math.PI);
        pose(23, 'day/gazebo/23', 'trumpet', 6, -9);
        pose(24, 'day/gazebo/24', 'drum', 7, -10);
        pose(25, 'day/gazebo/25', 'trombone', 8, -9);
        pose(11, 'day/gazebo/11', 'clarinet', 9, -9);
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
        pose(19, 'catch-0', 'catch', catchX[0], catchZ, Math.PI / 2);
        pose(20, 'catch-1', 'catch', catchX[1], catchZ, -Math.PI / 2);
        pose(21, 'hopscotch-0', 'hopscotch', 7.65, 74.4);
        pose(22, 'hopscotch-1', 'hopscotch', 9.05, 73.85);
        pose(7, 'swing', 'swing', 3.45, 74.65);
        const descent = THREE.MathUtils.clamp((p - .66) / .28, 0, 1) ** 2;
        pose(8, 'slide', 'slide', 5.45, 73.75 + 1.2 * Math.min(1, p / .55) + 1.35 * descent);
        pose(9, 'sandbox-0', 'sandbox', 3.7, 77.65);
        pose(10, 'hall-0', 'talking', 4.4, 71.1);
        if (gathering) {
            pose(13, 'gathering/13', 'speaking', -4, 4, Math.PI / 4);
            pose(14, 'gathering/14', 'listening', -2, 4, -Math.PI / 2);
            pose(15, 'gathering/15', 'listening', -3, 6, -Math.PI * .85);
        }
        if (nightWalk) for (const [index, id] of [10, 11, 12, 13, 14].entries())
            pose(id, 'nightwalk/bed-' + id, nightWalk, -12.33 + index * 5, 85.66, (index === 0 ? -1 : 1) * Math.PI / 2);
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
    check(people[3].torso.rotation.x > .15 && people[4].head.rotation.x > .25, 'Arrest and detention poses');
    check(people[9].activityProp.visible && people[9].shins[0].rotation.x > 1.5, 'Kneeling with a spade');
    check(people[18].activityProp?.folds?.length === 2 && !people[18].carried.get('newspaper').visible,
        'Open newspaper replaces the folded copy');
    frame(.056);
    check(world.catchBall.visible && world.catchBall.position.y > 2 && Math.abs(world.catchBall.position.x - (catchX[0] + catchX[1]) / 2) < .05,
        'One ball in flight between the two players');
    frame(3.48 / 24);
    check(people[5].torso.rotation.x > .3 && people[6].torso.rotation.x < 0, 'First adult lunges');
    frame(4.48 / 24);
    check(people[6].torso.rotation.x > .3 && people[5].torso.rotation.x < 0, 'Second adult lunges');
    frame(.3, 'knockout');
    const down = people[6], stars = down.activityProp, head = down.head.getWorldPosition(new THREE.Vector3());
    check(head.y < .9 && stars?.visible && stars.children.length === 3 && stars.position.y > head.y + .35 &&
        Math.hypot(stars.position.x - head.x, stars.position.z - head.z) < .01, 'Knockout stars follow head');
    const previousStar = stars.children[0].position.clone();
    const camera = new THREE.OrthographicCamera();
    camera.position.set(-8, 12, -9);
    camera.lookAt(head);
    check(life.faceStars(camera) && stars.children.every(star =>
        star.getWorldDirection(new THREE.Vector3()).dot(camera.getWorldDirection(new THREE.Vector3())) < -.999),
        'Stars turned edge-on after orbiting the camera');
    life.animate(.1, 1, 0);
    check(previousStar.equals(stars.children[0].position), 'Paused knockout moved');
    frame(.32, 'knockout');
    check(!previousStar.equals(stars.children[0].position) &&
        head.distanceTo(down.head.getWorldPosition(new THREE.Vector3())) < .001, 'Orbit or prone pivot drift');
    frame(1, 'recovering');
    check(!stars.visible && !life.faceStars(camera) && down.head.getWorldPosition(new THREE.Vector3()).y > 1.5, 'Knockout did not clear');
    frame(.57, 'fight', 'collapse');
    const guest = people[10], height = () => guest.head.getWorldPosition(new THREE.Vector3()).y;
    const falling = height();
    frame(.22, 'fight', 'passedout');
    const sign = guest.activityProp, letter = sign.children[0].position.clone(), breath = guest.torso.rotation.x;
    const signs = people.slice(10, 15).map(n => n.activityProp);
    check(falling > height() && height() < .9 && new Set(signs).size === 5 &&
        signs.every((z, i) => z?.visible && z.position.distanceTo(people[10 + i].head.getWorldPosition(new THREE.Vector3())) < .001) &&
        life.faceStars(camera), 'Five independent sets of sleep letters');
    life.animate(.1, 1, 0);
    check(letter.equals(sign.children[0].position) && breath === guest.torso.rotation.x, 'Sleep continued while paused');
    frame(.26, 'fight', 'passedout');
    check(!letter.equals(sign.children[0].position) && breath !== guest.torso.rotation.x &&
        sign.position.distanceTo(guest.head.getWorldPosition(new THREE.Vector3())) < .001, 'Breathing or rising sleep letters');
    frame(.47, 'fight', 'sittingup');
    check(signs.every(z => !z.visible) && height() > 1 && height() < 1.7, 'Guests should sit up and lose their letters before standing');
    frame(.1, 'fight', 'stagger');
    check(height() > 1.55 && !life.faceStars(camera), 'Guest did not stand and resume walking');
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
    check(drum?.sticks.length === 2 && brass?.slide && server?.visible && people[23].activityProp?.visible &&
        people[11].activityProp?.visible,
        'Missing instruments or tray');
    near(people[11].group.position.y, .85, 'Clarinetist at deck height');
    near(people[24].group.position.y, .85, 'Drummer at deck height');
    const slide = brass.slide.position.z, stick = drum.sticks[0].rotation.x;
    frame(.4);
    check(slide !== brass.slide.position.z && stick !== drum.sticks[0].rotation.x, 'Instrument articulation');
    check(life.cars[0].hood.rotation.x < -.4 && life.cars[0].motor.visible && people[29].torso.rotation.x > .6,
        'Inspector and motor pose');
    const paused = people[7].group.position.clone();
    life.animate(.1, 1, 0);
    check(paused.equals(people[7].group.position), 'Paused swing drift');
    frame(.11, 'fight', null, true);
    const gesture = people[13].arms[1].quaternion.clone(), nod = people[14].head.rotation.x;
    frame(.16, 'fight', null, true);
    check(!gesture.equals(people[13].arms[1].quaternion) && Math.abs(nod - people[14].head.rotation.x) > .02 &&
        [13, 14, 15].every(i => people[i].shins.every(s => s.rotation.x === 0)),
        'The speaker should gesture and the listeners should nod while standing');
    life.applySnapshot(snapshot); life.animate(0, 0, 0);
    check(!drum.visible && !brass.visible && !server.visible && !life.cars[0].motor.visible &&
        life.cars[0].hood.rotation.x === 0, 'Lingering performance or inspection');
    check(!world.catchBall.visible, 'No abandoned ball after the game');
    near(people[2].group.rotation.x, 0, 'Released attendant');
    check(!cup.visible && !people[13].engaged && people[13].shins[0].rotation.x === 0 &&
        people[2].prop.visible && world.swing.rotation.x === 0, 'Released props and reset joints');
    life.dispose();
    return { band: true, gathering: true, hood: true, seats: 7, pairedGames: true, newspaper: true, playground: true, reading: true, meal: true, pump: true };
}
