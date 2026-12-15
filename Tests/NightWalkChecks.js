function checkSplashes({ snapshot, life, world }, person) {
    const { meshes, apply } = life.groundMarks;
    const index = snapshot.groundMarks.findIndex(m => Math.abs(m.z - person.z - .85) < .01 && Math.abs(m.x - person.x) < .01);
    const mark = snapshot.groundMarks[index], mesh = meshes[index];
    if (!mesh?.visible || mesh.parent !== world.dynamic || mesh.position.x !== mark.x || mesh.position.z !== mark.z ||
        Math.abs(mark.z - person.z - .85) > .01 || Math.abs(mark.x - person.x) > .01 ||
        mesh.material.opacity !== 1 || !mesh.material.map || mesh.material.depthWrite)
        throw new Error('The first splash did not land independently on the pavement');

    // Reuse the pool with staggered ages, including a worker packet with
    // no more stains. Never alter the genuine paused snapshot.
    const fresh = { ...mark, id: mark.id + 1, x: mark.x + 2 };
    try {
        apply([{ ...mark, opacity: .35 }, fresh]);
        if (meshes[0].material.opacity !== .35 || meshes[1].material.opacity !== 1)
            throw new Error('One stain changed the opacity of another');
        apply([fresh]);
        if (meshes[0].position.x !== fresh.x || meshes[0].material.opacity !== 1 || meshes[1].visible)
            throw new Error('Expired stain moved or hid a newer stain');
        apply([]);
        if (meshes.some(m => m.visible)) throw new Error('A stain survived its expiration');
    } finally {
        apply(snapshot.groundMarks);
    }
}

// Stage last call without playing the evening. Visit a patron mid-walk,
// then watch the same held time animate multiple sidewalk sleepers.
export async function runNightWalkChecks() {
    const state = window.__renderState();
    const ui = selector => document.querySelector(selector);
    const wait = ms => new Promise(done => setTimeout(done,ms));
    async function until(fn, message) {
        for (let i=0;i<160;i++) { if (fn()) return; await wait(40); }
        throw new Error(message);
    }
    const choose = (selector,value,kind='change') => {
        const el = ui(selector);
        el.value = value;
        el.dispatchEvent(new Event(kind,{bubbles:true}));
    };
    choose('#bubbles','all');
    ui('.speed button:last-child').click();
    await until(() => state.snapshot.speed === 4, 'Speed did not change');
    ui('.view-dock button').click();
    await until(() => state.snapshot.paused, 'Could not pause before staging');
    const held = state.snapshot.elapsed;
    ui('.cycle-button[aria-pressed="true"]')?.click();
    await until(() => ui('.cycle-button')?.getAttribute('aria-pressed') === 'false', 'Could not hold the clock');
    ui('.events-button').click();
    await until(() => ui('.day-clock'), 'Schedule did not open');
    choose('.day-clock','barclose');
    await until(() => state.snapshot.time === 2 && state.snapshot.moments.some(m => m.kind === 'barclose'), 'No staged last call');
    if (state.snapshot.elapsed !== held) throw new Error('Staging spent simulation time');
    ui('.events-button').click();
    choose('.places-control select','tavern');
    await until(() => state.selected === 'tavern' && !state.viewTween && ui('.directory'), 'Could not visit Ott’s Bar');
    ui('.view-dock button').click();
    await until(() => !state.snapshot.paused, 'Could not resume closing');
    const started = state.snapshot.elapsed;
    const departures = new Set();
    let visible = 0, visited = false, signs;
    for (let i=0; i<120 && state.snapshot.elapsed-started < 95; i++) {
        await maplewood.advanceForInspection(.35);
        for (const m of state.snapshot.moments) {
            if (m.kind !== 'stagger') continue;
            departures.add(m.person);
            const person = state.snapshot.neighbors[m.person];
            const actor = state.life.people[m.person];
            if (!actor.group.visible || person.vehicleId != null || person.inside || person.appearance.category === 'child')
                throw new Error('Invalid departing patron');
            const button = [...document.querySelectorAll('.moment-bubble:not([hidden])')].find(b=>b.items.some(item=>item.id === m.id));
            if (!button) continue;
            visible++;
            if (visited || person.interaction.kind !== 'sick' ||
                !state.snapshot.groundMarks?.some(mark => Math.hypot(mark.x - person.x, mark.z - person.z - .85) < .01)) continue;
            button.click();
            const option = [...document.querySelectorAll('.moment-choices button')].find(b=>b.dataset.id === m.id);
            option?.click();
            await until(() => state.snapshot.paused && ui('.resume-moment') && !state.viewTween, 'Departure did not pause');
            if (!ui('.moment-card').textContent.includes(person.name)) throw new Error('Paused story lost its patron');
            checkSplashes(state, person);
            ui('.resume-moment').click();
            await until(() => !state.snapshot.paused, 'Resume after departure Visit failed');
            visited = true;
            break;
        }
        if (state.snapshot.time !== 2 || state.snapshot.moments.some(m => m.kind === 'arrest')) throw new Error('Staged closing ran the calendar or called patrol');
        const sleepers = state.snapshot.neighbors.filter(n => n.interaction?.kind === 'passedout' && n.interaction.progress > .004);
        if (visited && sleepers.length >= 2 && !state.snapshot.moments.some(m => m.kind === 'barclose')) {
            signs = sleepers.map(n => state.life.people[n.id].activityProp);
            if (new Set(signs).size !== sleepers.length || signs.some(sign => !sign?.visible || sign.children.length !== 3))
                throw new Error('A simultaneous sleeper did not get independent letters');
            break;
        }
    }
    if (!signs) throw new Error('No visitable sickness and concurrent sleep. Walkers ' + departures.size + ', bubble frames ' + visible);
    ui('.view-dock button').click();
    await until(() => state.snapshot.paused, 'Could not pause on the sidewalk');
    const pausedAt = state.snapshot.elapsed, letter = signs[0].children[0].position.clone();
    await maplewood.advanceForInspection(.35);
    if (state.snapshot.elapsed !== pausedAt || !letter.equals(signs[0].children[0].position))
        throw new Error('Sleeping letters moved during a pause');
    if (!ui('#time')) ui('.icon-button').click();
    choose('#time',11,'input');
    await until(() => state.snapshot.time === 11 && signs.every(sign => !sign.visible), 'A seek retained stale sleeping letters');
    return { departures:departures.size, visible, sleepers:signs.length, worker:state.ownerWorker };
}
