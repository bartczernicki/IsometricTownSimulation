import * as THREE from 'three';

// Fresh browser session, clear weather. Exercise the real worker and visit
// command, including the elevated camera target used by the live bubble.
export async function runBalconyChecks() {
    const state = window.__renderState(), { world, life } = state;
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const until = async (test, message) => {
        const end = performance.now() + 15000;
        while (!test()) {
            check(performance.now() < end, message);
            await new Promise(done => setTimeout(done, 50));
        }
    };
    const set = (id, value) => {
        const input = document.getElementById(id);
        input.value = value;
        input.dispatchEvent(new Event('input', { bubbles: true }));
    };
    document.querySelector('.cycle-button[aria-pressed="true"]')?.click();
    set('people', 300);
    await until(() => state.snapshot.neighbors.filter(n => n.active).length === 300, 'Population change failed');
    set('time', 20);
    document.querySelector('.icon-button').click();
    const moments = () => state.snapshot.moments.filter(m => m.kind === 'balcony');
    await until(() => state.snapshot.time === 20 && moments().length, 'No balcony activity at 8 PM');
    const moment = moments()[0];
    await state.dotnet.invokeMethodAsync('VisitMoment', moment.id, state.generation);
    await until(() => state.snapshot.paused && state.environmentSnapshot === state.snapshot &&
        !state.viewTween && document.querySelector('.resume-moment'), 'Balcony visit did not pause');

    const used = new Set();
    for (const item of moments()) {
        const person = state.snapshot.neighbors[item.person], group = life.people[item.person].group;
        const room = state.snapshot.apartments.find(r => r.residentId === item.person);
        const id = person.interaction?.id, spot = world.balconies.get(id);
        check(person.active && person.inside && group.visible && person.interaction.kind === 'balcony' && spot,
            'Missing balcony tenant ' + item.person);
        check(room.occupied && room.lit && !room.sleeping && id.startsWith(room.placeId + '/'),
            'Wrong home or lamp for balcony tenant ' + item.person);
        check(!used.has(id), 'Two people sharing balcony ' + id);
        used.add(id);
        check(group.position.distanceTo(spot) < .001 && Math.abs(group.rotation.y - spot.yaw) < .001,
            'Tenant is off the railing at ' + id);
    }
    const target = life.people[moment.person].group.position.clone();
    target.y += 1.05;
    const center = target.clone().project(state.camera);
    // A phone offsets the view to leave room for the story card.
    const hit = document.elementFromPoint((center.x + 1) * innerWidth / 2, (1 - center.y) * innerHeight / 2);
    check(state.controls.target.distanceTo(target) < .02 && Math.abs(center.z) < 1 &&
        hit && !hit.closest('.story-card') && state.camera.zoom > 5,
        'Camera missed balcony tenant');
    const ray = new THREE.Ray(target, state.camera.position.clone().sub(target).normalize());
    for (const { p, w, h, d, bottom, centerZ } of world.envelopes.values()) {
        const walls = new THREE.Box3(new THREE.Vector3(-w / 2, bottom, centerZ - d / 2),
            new THREE.Vector3(w / 2, bottom + h, centerZ + d / 2)).applyMatrix4(p.matrixWorld);
        check(!ray.intersectsBox(walls), 'Building blocks camera view of balcony');
    }
    return { tenants: used.size, visited: moment.person, zoom: state.camera.zoom };
}
