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
            if (person.interaction.kind !== 'sick' && i < 150) continue;
            button.click();
            const option = [...document.querySelectorAll('.moment-choices button')].find(b=>b.dataset.id === m.id);
            option?.click();
            await until(() => state.snapshot.paused && ui('.resume-moment') && !state.viewTween, 'Departure did not pause');
            if (!ui('.moment-card').textContent.includes(person.name)) throw new Error('Paused story lost its patron');
            return { departures:departures.size, visible, pose:person.interaction.kind, paused:true };
        }
    }
    throw new Error('No nearby departure bubble. Walkers ' + departures.size + ', bubble frames ' + visible);
}
