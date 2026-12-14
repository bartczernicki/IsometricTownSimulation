function checkSplashes({ snapshot, life, world }, person) {
    const { meshes, apply } = life.groundMarks;
    const [mark] = snapshot.groundMarks, [mesh] = meshes;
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

// Hold midnight while the real bartender pours three rounds. A nearby
// everyday bubble must open the departing resident's own paused story.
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
    ui('.cycle-button[aria-pressed="true"]')?.click();
    ui('.clock-presets button').click();
    await until(() => state.snapshot.time === 0 && state.snapshot.moments.some(m=>m.kind === 'nightowl'), 'Midnight show did not start');
    ui('.icon-button').click();
    choose('.places-control select','tavern');
    await until(() => state.selected === 'tavern' && !state.viewTween && ui('.directory'), 'Could not visit the Night Owl');
    const started = state.snapshot.elapsed;
    const departures = new Set();
    let visible = 0;
    for (let i=0; i<240 && state.snapshot.elapsed-started < 85; i++) {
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
            if (person.interaction.kind !== 'sick' || !state.snapshot.groundMarks?.length) continue;
            button.click();
            const option = [...document.querySelectorAll('.moment-choices button')].find(b=>b.dataset.id === m.id);
            option?.click();
            await until(() => state.snapshot.paused && ui('.resume-moment') && !state.viewTween, 'Departure did not pause');
            if (!ui('.moment-card').textContent.includes(person.name)) throw new Error('Paused story lost its patron');
            checkSplashes(state, person);
            return { departures:departures.size, visible, pose:person.interaction.kind, paused:true, stains:true };
        }
    }
    throw new Error('No nearby departure bubble. Walkers ' + departures.size + ', bubble frames ' + visible);
}
