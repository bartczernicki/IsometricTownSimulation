import * as THREE from 'three';

export async function runMailChecks() {
    const state = window.__renderState(), { world, life } = state;
    const ui = selector => document.querySelector(selector);
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const check = (ok, reason) => { if (!ok) throw new Error(reason); };
    const until = async (test, reason) => {
        const end = performance.now() + 20000;
        while (!test()) { check(performance.now() < end, reason); await wait(35); }
    };
    const clerk = () => life.people.find(p => p.interaction?.kind === 'mailwatch');
    const arrival = () => state.snapshot.moments.find(m => m.kind === 'train');
    ui('.clock-presets button').click();
    await until(() => state.snapshot.time === 0 && clerk()?.activityProp?.visible, 'No attendant at midnight');
    const employee = clerk(), cart = employee.activityProp, id = employee.id;
    check(employee.role === 'postal' && cart.watch.visible && !cart.packet.visible, 'Incorrect standby pose');
    check(!state.snapshot.apartments[id].occupied && !state.snapshot.apartments[id].lit, 'Postal employee in two places');
    ui('.speed button:last-child').click();
    ui('.icon-button').click();
    await until(() => state.snapshot.speed === 4, 'Speed toggle');
    for (let i = 0; i < 100 && !arrival(); i++) await maplewood.advanceForInspection(.35);
    await until(() => arrival() && employee.interaction?.kind === 'nightmail' && cart.packet.visible &&
        employee.displayInteraction > .10, 'Missing mail arrival');
    check(arrival().title.includes('night mail') && !state.snapshot.moments.some(m => m.kind === 'gathering'),
        'Incorrect station event');
    await state.dotnet.invokeMethodAsync('VisitMoment', arrival().id, state.generation);
    await until(() => ui('.resume-moment') && !state.viewTween && state.snapshot.paused &&
        state.environmentSnapshot === state.snapshot, 'Mail visit did not pause');
    check(ui('.moment-card').textContent.includes(state.snapshot.neighbors[id].name), 'Missing employee story');
    const packet = () => cart.packet.position.toArray();
    const before = packet();
    await wait(175);
    check(packet().every((x,i) => x === before[i]) && !cart.watch.visible, 'Bundle moved on pause');
    const ray = new THREE.Raycaster();
    for (const part of [employee.head, cart.packet]) {
        const target = part.getWorldPosition(new THREE.Vector3());
        const screen = target.clone().project(state.camera);
        check(Math.abs(screen.x) < .95 && Math.abs(screen.y) < .95, 'Packet or head outside frame');
        ray.setFromCamera(screen, state.camera);
        ray.far = ray.ray.origin.distanceTo(target) - .06;
        check(ray.intersectObject(world.statics, true).length === 0, 'Station canopy blocks the clerk');
    }
    check(life.train.windows.emissiveIntensity > .6 && life.train.group.visible, 'Night train unlit');
    return { clerk: id, arrival: arrival().title, mail: packet() };
}
