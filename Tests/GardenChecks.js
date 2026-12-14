import * as THREE from 'three';

// Runs against the real appointments and the shared pool of animated props.
export async function runGardenChecks() {
    const state = window.__renderState(), { life } = state;
    const ui = selector => document.querySelector(selector);
    const wait = ms => new Promise(done => setTimeout(done, ms));
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    async function until(test, message) {
        const end = performance.now() + 40000;
        while (!test()) {
            check(performance.now() < end, message);
            await wait(25);
        }
    }
    async function panel(open) {
        if (open !== !!ui('#time')) ui('.icon-button').click();
        await until(() => open === !!ui('#time'), 'Missing clock');
    }
    async function clock(hour) {
        const input = ui('#time');
        input.value = hour;
        input.dispatchEvent(new Event('input', { bubbles: true }));
        await until(() => state.snapshot.time === hour, 'Unable to change time');
    }
    const event = () => state.snapshot.moments.find(m => m.kind === 'garden');
    const actor = kind => life.people.find(a => a.interaction?.kind === kind &&
        a.interaction.id.startsWith('day/allotment/') && a.group.visible && a.activityProp?.visible);
    ui('.cycle-button[aria-pressed="true"]')?.click();
    await clock(9.4);
    check(!event(), 'The garden opened early');
    ui('.speed button:last-child').click();
    await clock(10);
    await until(() => event() && actor('watering') && actor('harvest'), 'Missing residents at the garden');
    const gardener = actor('watering'), picker = actor('harvest');
    const water = gardener.activityProp, harvest = picker.activityProp;
    check(gardener !== picker && gardener.group.position.distanceTo({ x: -33.46, y: .48, z: 80.45 }) < .09 &&
        picker.group.position.distanceTo({ x: -33.04, y: .48, z: 82.7 }) < .09, 'Wrong garden paths');
    check(!gardener.prop?.visible && !gardener.waterStream?.visible, 'Duplicate watering can');
    const hand = (actor, i) => actor.elbows[i].localToWorld(new THREE.Vector3(0, -.31, .02));
    const picked = new Set(), delivered = new Set();
    let pouring = false, upright = false;
    await until(() => {
        if (!water.visible || !harvest.visible) return false;
        for (const a of [gardener, picker]) {
            const collar = a.torso.localToWorld(new THREE.Vector3(0, .54, 0));
            check(collar.distanceTo(a.neck.getWorldPosition(new THREE.Vector3())) < .01 &&
                collar.distanceTo(a.head.getWorldPosition(new THREE.Vector3())) < .17,
                'Head separated from the shoulders');
        }
        check(water.can.localToWorld(new THREE.Vector3(-.145, .362, .016)).distanceTo(hand(gardener, 0)) < .12 &&
            water.can.localToWorld(new THREE.Vector3(.095, .014, -.338)).distanceTo(hand(gardener, 1)) < .12,
            'Hands left the watering can');
        if (water.spray.visible) {
            pouring = true;
            for (const drop of water.drops) {
                const pos = drop.getWorldPosition(new THREE.Vector3());
                check(pos.x < -34.3 && pos.x > -35.6 && pos.y > .9 && pos.y < 2.1 &&
                    Math.abs(pos.z - 80.45) < .8, 'Water missed the cabbage bed');
            }
        } else upright = true;
        const progress = picker.displayInteraction * 2;
        const index = Math.floor(progress) % 2, p = progress % 1;
        check(harvest.fruit[index].visible && harvest.fruit[index].scale.x === 1, 'Missing ripe tomato');
        const fruit = harvest.fruit[index].getWorldPosition(new THREE.Vector3());
        if (p > .31 && p < .59) {
            check(fruit.distanceTo(hand(picker, 1)) < .19, 'Detached tomato during transfer');
            picked.add(index);
        }
        if (p > .76 && p < .91) {
            check(fruit.distanceTo(harvest.basket.getWorldPosition(new THREE.Vector3())) < .19, 'Missed basket');
            delivered.add(index);
        }
        return pouring && upright && picked.size === 2 && delivered.size === 2 && water.spray.visible;
    }, 'Missing pour or tomato transfer');
    ui('.speed button:nth-child(2)').click();
    await panel(false);
    await state.dotnet.invokeMethodAsync('VisitMoment', event().id, state.generation);
    await until(() => state.snapshot.paused && !state.viewTween && ui('.resume-moment') &&
        state.environmentSnapshot === state.snapshot, 'Garden visit did not pause');
    const pose = () => [water.can, ...water.drops, harvest.basket, ...harvest.fruit]
        .flatMap(part => part.matrixWorld.elements);
    const held = pose();
    await wait(300);
    check(pose().every((n, i) => n === held[i]), 'Garden animation moved during pause');
    for (const a of [gardener, picker]) {
        const center = a.torso.getWorldPosition(new THREE.Vector3()).project(state.camera);
        check(Math.abs(center.x) < .95 && Math.abs(center.y) < .95, 'Garden resident outside camera');
    }
    ui('.resume-moment').click();
    await until(() => !state.snapshot.paused, 'Garden visit did not resume');
    await panel(true);
    ui('.weather button:last-child').click();
    await until(() => state.snapshot.weather === 'rain' && !event() && !water.visible && !harvest.visible,
        'Garden event or props survived a shower');
    for (const a of [gardener, picker])
        check(a.head.position.y === 1.54 && a.head.position.z === 0 && a.neck.rotation.x === 0,
            'Resident kept leaning after leaving the garden');
    await clock(11);
    ui('.weather button:first-child').click();
    await until(() => state.snapshot.weather === 'clear', 'Clear weather did not return');
    check(!event() && !actor('watering') && !actor('harvest'), 'Garden work continued past eleven');
    return { pouring, delivered: delivered.size, paused: true, weatherClearedProps: true };
}
