import * as THREE from 'three';
import { animateActivity, createActivityProps, setActivity } from '/js/activity-poses.js';
import { createCharacter } from '/js/life.js';

// Sample the entire gesture independently of frame rate, including the
// instant the perforation tears and the shortest and tallest adult rigs.
function walkThrough() {
    const world = { dynamic: new THREE.Group() };
    const props = createActivityProps(world);
    const small = { height: .91, width: .79, body: 0, head: 1 };
    const large = { height: 1.13, width: 1.27, body: 3, head: 2 };
    let frames = 0;
    for (const appearance of [small, large]) {
        const staff = createCharacter(world, { id: 24, role: 'walker', appearance }, false);
        const visitor = createCharacter(world, { id: 25, role: 'walker', female: true,
            appearance: appearance === small ? large : small }, false);
        const hand = (actor, i) => actor.elbows[i].localToWorld(new THREE.Vector3(0, -.31, .02));
        const position = part => part.getWorldPosition(new THREE.Vector3());
        const pair = [staff, visitor];
        const pose = (p, waiting = false) => {
            const counts = { ticket: 0, usher: 0 };
            for (const [i, a] of pair.entries()) {
                const kind = waiting ? (i ? 'queue' : 'doorman') : (i ? 'ticket' : 'usher');
                // Give both actors different walking tolerances near their marks.
                const interaction = { kind, id: 'day/theater/' + a.id, progress: p,
                    x: i ? -32.79 : -33.87, z: i ? 38.17 : 38.21, yaw: (i ? -1 : 1) * Math.PI / 2 };
                setActivity(a, { active: true, interaction }, !p, props, counts);
                animateActivity(world, a, 1);
            }
            frames++;
        };
        for (const waiting of [true, false]) for (let tick = 0; tick <= 100; tick++) {
            const p = tick / 100;
            pose(p, waiting);
            const usher = staff.activityProp, patron = visitor.activityProp;
            check(usher.visible && patron.visible, 'Props hidden during an admission');
            check(position(usher.cap).distanceTo(position(staff.head)) < .001 &&
                staff.hat.every(part => !part.visible), 'Usher cap slipped or covered a hat');
            check(patron.slip.localToWorld(new THREE.Vector3(.252, 0, 0)).distanceTo(hand(visitor, 1)) < .065,
                'Customer dropped the ticket at ' + p);
            if (waiting) {
                check(!usher.stub.visible && patron.stub.visible, 'Wrong person holding a waiting ticket');
                continue;
            }
            if (p >= .27 && p <= .74)
                check(usher.stub.localToWorld(new THREE.Vector3(-.145, 0, 0)).distanceTo(hand(staff, 0)) < .07,
                    'Usher dropped the stub at ' + p);
            if (p >= .27 && p <= .45) {
                check(patron.stub.visible !== usher.stub.visible, 'Duplicate or missing ticket stub');
                check(position(usher.stub).distanceTo(position(patron.slip)) < .001, 'Handoff pieces separated before tear');
            }
            if (p === .56)
                check(position(usher.stub).distanceTo(position(patron.slip)) > .18, 'Ticket never tore');
            if (p === .73)
                check(hand(staff, 1).y > position(staff.head).y, 'Missing welcoming flourish');
            if (p === .8) {
                check(!usher.stub.visible && !patron.stub.visible, 'Stub never pocketed');
                check(hand(staff, 1).z < 37.7, 'Usher did not point to the door');
            }
        }
        for (const a of pair) {
            setActivity(a, { active: true, interaction: null }, true, props, {});
            check(!a.activityProp && a.hat.every(part => part.visible), 'Resident did not resume ordinary attire');
        }
        // The owner flips the existing signs at the very same venue.
        const board = new THREE.Group();
        world.venues = new Map([['theater', { boards: [board] }]]);
        for (const kind of ['opening', 'closing']) for (const progress of [.1, .9]) {
            const interaction = { kind, id: 'day/theater/' + staff.id, progress };
            setActivity(staff, { active: true, interaction }, true, props, {});
            animateActivity(world, staff, 1);
            check(!staff.activityProp && board.rotation.x === (progress < .5 ? Math.PI : 0),
                'Ticket exchange interrupted the ' + kind + ' sign');
        }
    }
    return frames;
}

function check(value, message) {
    if (!value) throw new Error(message);
}

export async function runBijouChecks() {
    const frames = walkThrough();
    const state = window.__renderState(), { life, world } = state;
    const selector = query => document.querySelector(query);
    const wait = ms => new Promise(done => setTimeout(done, ms));
    async function until(test, message) {
        const end = performance.now() + 35000;
        while (!test()) {
            check(performance.now() < end, message);
            await wait(25);
        }
    }
    async function time(hour) {
        const clock = selector('#time');
        clock.value = hour;
        clock.dispatchEvent(new Event('input', { bubbles: true }));
        await until(() => state.snapshot.time === hour && state.environmentSnapshot === state.snapshot, 'Clock did not update');
    }
    const event = () => state.snapshot.moments.find(m => m.kind === 'bijou');
    const actor = kind => life.people.find(a => a.interaction?.kind === kind && a.group.visible && a.activityProp?.visible);
    const { marquee } = world;
    check(state.lampLights.includes(marquee.light), 'Marquee added an independent lamp');
    selector('.cycle-button[aria-pressed="true"]')?.click();
    await time(12.9);
    check(!world.venues.get('theater').open && marquee.bulbs.emissiveIntensity === 0 &&
        marquee.panels.every(p => p.emissiveIntensity === 0), 'Marquee lit before opening');
    await time(13);
    check(world.venues.get('theater').open && marquee.bulbs.emissiveIntensity > 1 &&
        marquee.panels.every(p => p.emissiveIntensity > 0) && !marquee.pool.opacity &&
        !marquee.light.intensity, 'Wrong matinee lighting');
    await time(18.8);
    check(!event(), 'Evening admission started early');
    await time(19.5);
    await until(() => event() && actor('usher') && actor('ticket') && actor('queue'), 'No ticket exchange');
    check(marquee.pool.visible && marquee.pool.opacity > 0 && marquee.light.intensity > state.night * 16,
        'No light over the line');
    const staff = actor('usher'), first = actor('ticket'), queue = actor('queue');
    check(first !== queue && queue.activityProp.stub.visible && !staff.umbrella.visible &&
        queue.group.position.x > first.group.position.x && queue.group.position.z === first.group.position.z,
        'Queue does not line up with the door');
    await until(() => actor('ticket')?.displayInteraction > .25, 'No exchange');
    selector('.icon-button').click();
    await state.dotnet.invokeMethodAsync('VisitMoment', event().id, state.generation);
    await until(() => state.snapshot.paused && !state.viewTween && selector('.resume-moment') &&
        state.environmentSnapshot === state.snapshot, 'Theater visit did not pause');
    const visitor = actor('ticket');
    check(visitor && actor('usher') === staff && staff.displayInteraction === visitor.displayInteraction,
        'Handoff clocks diverged');
    const frozen = () => [staff.activityProp.cap, visitor.activityProp.slip, staff.elbows[0], visitor.elbows[1]]
        .flatMap(node => node.matrixWorld.elements);
    const initial = frozen();
    await wait(250);
    check(initial.every((n, i) => n === frozen()[i]), 'Admission continued while paused');

    // The apartments across the street are tall enough to hide the theater
    // even when both actors are centered in the camera.
    const ray = new THREE.Raycaster();
    for (const part of [staff.head, visitor.head, visitor.activityProp.slip]) {
        const target = part.getWorldPosition(new THREE.Vector3());
        const screen = target.clone().project(state.camera);
        check(Math.abs(screen.x) < .94 && Math.abs(screen.y) < .94, 'Actor outside theater camera');
        ray.setFromCamera(screen, state.camera);
        ray.far = ray.ray.origin.distanceTo(target) - .06;
        check(ray.intersectObject(world.statics, true).length === 0, 'Scenery blocked the ticket exchange');
    }
    selector('.resume-moment').click();
    await until(() => !state.snapshot.paused && actor('ticket') && actor('ticket') !== visitor,
        'Next customer never reached the usher');
    check(!visitor.activityProp, 'A ticket remained in hand after admission');
    selector('.icon-button').click();
    await until(() => selector('#time'), 'No clock after leaving the theater');
    await time(20);
    await until(() => !event() && !actor('ticket') && !actor('queue') && !actor('usher') && !actor('doorman'),
        'Ticket sales continued past 8 PM');
    check(staff.hat.every(part => part.visible), 'Usher kept the uniform');
    await time(23);
    check(!world.venues.get('theater').open && !marquee.pool.opacity && !marquee.bulbs.emissiveIntensity &&
        marquee.panels.every(p => !p.emissiveIntensity) && marquee.light.intensity === 16,
        'Marquee lights survived closing or the street lamp went out');
    return { frames, paused: true, lineMoved: true, afterHours: true };
}
