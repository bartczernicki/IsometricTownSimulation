import * as THREE from 'three';
import { pickStory } from '/js/world.js';
import { createStrays } from '/js/strays.js';

// A worker can deliver a new visitor between two render frames. Exercise
// those boundaries synchronously so the test doesn't depend on polling luck.
function checkPoseBoundaries(check) {
    const world = { dynamic: new THREE.Group(), register: (_, story) => story };
    const strays = createStrays(world);
    const animals = [...world.strays.values()];
    const target = a => a.group.position.set(0, .43, 0);
    const stationary = () => {};
    const point = new THREE.Vector3(), scale = new THREE.Vector3();
    let samples = 0;
    function verify(stage, rendered = false) {
        for (const a of animals) {
            if (rendered) check(a.group.visible, 'Missing stray on first frame');
            if (!a.group.visible) continue;
            for (const { paw } of a.legs) {
                check(paw.position.y >= .054, 'Paw below ground ' + stage + ' for stray ' + a.id + ' at ' + paw.position.y);
                paw.getWorldPosition(point);
                paw.getWorldScale(scale);
                check(point.y - scale.y >= .43 - 1e-6, 'Paw intersects yard ' + stage);
                samples++;
            }
        }
    }
    let time = 0;
    for (const action of ['walk', 'trot', 'stretch', 'sniff', 'groom', 'play', 'nap', 'sit', 'drink', 'swat', 'feint', 'chase', 'flee']) {
        for (const progress of [0, .15, .5, .85, 1]) {
            const poses = animals.map(a => ({ id: a.id, action, progress }));
            strays.apply(poses, .2, target);
            verify('before ' + action);
            for (const blend of [0, .25, .5, .75, 1]) {
                strays.animate(time += .05, blend, stationary);
                verify('during ' + action, true);
            }
        }
    }
    strays.apply([], 0, target);
    check(animals.every(a => !a.group.visible), 'Daylight left a visible stray');
    return samples;
}

// Fresh browser session. Observe the simulation's own routes and actions.
export async function runStrayChecks() {
    const state = window.__renderState(), { world } = state;
    const animals = [...world.strays.values()];
    const ui = selector => document.querySelector(selector);
    const wait = ms => new Promise(done => setTimeout(done, ms));
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const boundarySamples = checkPoseBoundaries(check);
    const until = async (test, message) => {
        const end = performance.now() + 20000;
        while (!test()) {
            check(performance.now() < end, message);
            await wait(40);
        }
    };
    const panel = async open => {
        if (open !== !!ui('#time')) ui('.icon-button').click();
        await until(() => open === !!ui('#time'), 'Missing clock');
    };
    async function clock(hour, count) {
        await panel(true);
        ui('#time').value = hour;
        ui('#time').dispatchEvent(new Event('input', { bubbles: true }));
        await until(() => state.snapshot.time === hour && state.snapshot.strays.length === count &&
            animals.filter(a => a.group.visible).length === count, 'Wrong number of strays at hour ' + hour);
    }
    check(animals.length === 4 && animals.every(a => !a.group.visible), 'Unexpected daytime animals');
    ui('.cycle-button[aria-pressed="true"]')?.click();
    await clock(22, 1);
    await clock(23, 3);
    await clock(0, 4);
    const night = () => state.snapshot.moments.find(m => m.kind === 'strays');
    await until(night, 'No midnight event');
    ui('.speed button:last-child').click();
    const seen = new Set(), first = animals.map(a => a.group.position.clone());
    const actions = ['walk', 'trot', 'sit', 'stretch', 'sniff', 'play', 'groom', 'nap', 'drink', 'swat', 'feint', 'chase', 'flee'];
    await until(() => {
        for (const a of animals) {
            const story = world.storiesById.get('stray-' + a.id);
            check(a.group.visible && story.followable && story.status && story.kind === (a.cat ? 'STRAY CAT' : 'STRAY DOG'),
                'Missing live story for ' + a.id);
            for (const part of [a.head, a.body, ...a.legs.map(leg => leg.paw), ...a.tail])
                check(part.matrixWorld.elements.every(Number.isFinite), 'Invalid pose for ' + a.id);
            check(a.legs.every(leg => leg.paw.position.y >= .054), 'Paw below ground');
            if (a.action === 'drink') {
                if (a.progress < .17 || a.progress > .58) continue;
                const tongue = a.tongue.getWorldPosition(new THREE.Vector3());
                check(a.tongue.visible && Math.hypot(tongue.x - 34.03, tongue.z - 83.34) < .27 &&
                    tongue.y > .61 && tongue.y < .8, 'Terrier missed the bowl');
            }
            seen.add(a.action);
        }
        return actions.every(action => seen.has(action)) &&
            animals.every((a, i) => a.group.position.distanceTo(first[i]) > .15);
    }, 'Missing route or activity');
    ui('.speed button:nth-child(2)').click();
    await panel(false);
    await state.dotnet.invokeMethodAsync('VisitMoment', night().id, state.generation);
    await until(() => state.snapshot.paused && !state.viewTween &&
        state.environmentSnapshot === state.snapshot && ui('.resume-moment'), 'Unable to visit the wash yard');
    const pose = () => animals.flatMap(a => [a.group, a.head, ...a.tail, ...a.legs.map(l => l.paw)])
        .flatMap(part => part.matrixWorld.elements);
    const held = pose();
    await wait(300);
    const still = pose();
    check(held.every((n, i) => n === still[i]), 'Animal moved during pause');
    for (const a of animals) {
        const sample = state.snapshot.strays.find(s => s.id === a.id);
        check(a.group.position.distanceTo({ ...sample, y: .43 }) < .001, 'Paused pose drifted from snapshot');
        // Cast from just above the back, clear of the shed roof and laundry.
        const origin = a.body.getWorldPosition(new THREE.Vector3());
        origin.y += .34;
        const ray = new THREE.Raycaster(origin, new THREE.Vector3(0, -1, 0), 0, .65);
        check(pickStory(world, ray) === a.story.id, 'Cannot select ' + a.story.name);
    }
    ui('.resume-moment').click();
    await until(() => !state.snapshot.paused, 'Resume failed');
    maplewood.select('stray-0');
    await until(() => ui('.story-card h2')?.textContent === animals[0].story.name, 'Missing cat story');
    ui('.story-bottom button').click();
    await until(() => state.follow === 'stray-0', 'Follow failed');
    await panel(true);
    ui('.weather button:last-child').click();
    await until(() => state.snapshot.weather === 'rain' && state.snapshot.strays.every(s =>
        s.z === 78.92 && ['sit', 'nap', 'groom'].includes(s.action)), 'Strays did not shelter');
    await clock(6, 0);
    await until(() => !state.follow, 'Still following a hidden stray');
    return { count: animals.length, actions: [...seen], paused: true, shelter: true, boundarySamples };
}
