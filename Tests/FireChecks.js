// Exercise the real command bridge in worker and local sessions.
export async function runFireChecks() {
    const state = window.__renderState();
    const ui = selector => document.querySelector(selector);
    const check = (ok, why) => { if (!ok) throw new Error(why); };
    const until = async (test, why) => {
        const end = performance.now() + 15000;
        while (!test()) {
            check(performance.now() < end, why);
            await new Promise(resolve => setTimeout(resolve, 40));
        }
    };
    const pause = ui('.view-dock button');
    if (!state.snapshot.paused) pause.click();
    await until(() => state.snapshot.paused, 'Pause');
    ui('.icon-button').click();
    const elapsed = state.snapshot.elapsed;
    maplewood.select('place-10');
    await until(() => ui('.directory'), 'House card');
    check(!ui('.fire-control'), 'Fire action on a cottage');
    const courts = [...state.world.apartments.keys()].filter(k => /^home-[3-8]$/.test(k)).sort();
    check(courts.length === 6, 'Apartment buildings');
    for (const id of courts) {
        maplewood.select(id);
        await until(() => ui('.story-card h2')?.textContent === state.world.storiesById.get(id).name &&
            ui('.fire-control button:enabled'), 'Fire action on ' + id);
    }
    async function verify(site) {
        await until(() => state.snapshot.fire?.site === site && !state.viewTween &&
            !ui('.story-card') && state.life.brigade.fx.root.visible, 'Start fire at ' + site);
        const { x, z } = state.world.layout.sites.find(s => s.id === site);
        check(Math.hypot(state.controls.target.x - x, state.controls.target.z - z) < .1, 'Fire camera');
        check(state.snapshot.moments.some(m => m.kind === 'fire'), 'Missing live fire event');
    }
    ui('.fire-control button').click();
    await verify('home-8');
    check(state.snapshot.paused && state.snapshot.elapsed === elapsed, 'Paused clock moved');
    ui('.events-button').click();
    await until(() => ui('.events-sheet .fire-control button:disabled') && ui('.fire-control [role=status]'), 'Dispatch lock');
    check(ui('.fire-control select').options.length === 6, 'Missing fire targets');
    ui('.events-button').click();
    maplewood.select('home-5');
    await until(() => ui('.fire-control button:disabled'), 'Busy department on card');
    ui('.story-close').click();
    // A manual clock jump resets temporary incidents, including the call.
    ui('.icon-button').click();
    await until(() => ui('#time'), 'Time slider');
    ui('#time').value = '1';
    ui('#time').dispatchEvent(new Event('input', { bubbles: true }));
    await until(() => state.snapshot.time === 1 && !state.snapshot.fire, 'Reset incident');
    ui('.icon-button').click();
    pause.click();
    await until(() => !state.snapshot.paused, 'Resume');
    ui('.events-button').click();
    await until(() => ui('.events-sheet .fire-control button:enabled'), 'Town Events fire control');
    const picker = ui('.fire-control select');
    check([...picker.options].map(o => o.value).sort().join() === courts.join(), 'Wrong court identifiers');
    picker.value = 'home-5';
    picker.dispatchEvent(new Event('change', { bubbles: true }));
    ui('.fire-control button').click();
    await verify('home-5');
    await until(() => state.snapshot.fire?.age > 0, 'Fire did not advance');
    check(!state.snapshot.paused, 'Fire unexpectedly paused playback');
    return { courts: courts.length, paused: true, running: true };
}
