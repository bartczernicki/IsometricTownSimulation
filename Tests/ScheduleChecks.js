// Exercise the same time picker in a worker and in the main-thread fallback.
export async function runScheduleChecks() {
    const ui = selector => document.querySelector(selector);
    const state = window.__renderState();
    const dayUnfolds = () => ui('.cycle-button')?.getAttribute('aria-pressed');
    const until = async (test, message) => {
        const end = performance.now() + 15000;
        while (!test()) {
            if (performance.now() > end) throw new Error(message);
            await new Promise(done => setTimeout(done, 40));
        }
    };
    async function showControls() {
        if (!ui('.cycle-button')) ui('.icon-button').click();
        await until(() => ui('.cycle-button'), 'Missing clock controls');
    }
    async function setDayUnfolds(value) {
        await showControls();
        if (dayUnfolds() !== String(value)) ui('.cycle-button').click();
        await until(() => dayUnfolds() === String(value), 'Could not set Let the day unfold');
    }
    ui('.view-dock button').click();
    await until(() => state.snapshot.paused, 'Pause before changing time');
    const held = state.snapshot.elapsed;
    await setDayUnfolds(true);
    ui('.events-button').click();
    await until(() => ui('.day-clock') && ui('.day-hint'), 'Missing time picker or paused hint');
    const stops = [...ui('.day-clock').options].filter(option => option.value).map(option => option.value);
    if (stops.length !== 16 || !['produce','provisions','liquor','studio','barclose'].every(kind => stops.includes(kind)) ||
        [...ui('.day-clock').options].find(option => option.value === 'barclose')?.textContent.trim() !== '2 AM · Ott’s Bar lets out')
        throw new Error('Missing scheduled stops');
    if (ui('.events-sheet .fire-control select')?.options.length !== 6 ||
        ui('.events-sheet').scrollWidth > ui('.events-sheet').clientWidth + 1)
        throw new Error('Missing fire targets or horizontal overflow');
    async function choose(kind, hour) {
        if (!ui('.day-clock')) ui('.events-button').click();
        await until(() => ui('.day-clock'), 'Missing time picker');
        const select = ui('.day-clock');
        select.value = kind;
        select.dispatchEvent(new Event('change', { bubbles:true }));
        await until(() => state.snapshot.time === hour && ui('.day-clock')?.value === '', 'Failed to select ' + kind);
        if (!state.snapshot.paused || state.snapshot.elapsed !== held) throw new Error('Time advanced');
    }
    const live = title => [...document.querySelectorAll('.day-row:enabled')].find(row => row.textContent.includes(title));
    await choose('recess', 10);
    await showControls();
    if (dayUnfolds() !== 'true') throw new Error('Choosing recess turned off Let the day unfold');
    await setDayUnfolds(false);
    await choose('dinner', 18);
    await showControls();
    if (dayUnfolds() !== 'false') throw new Error('Choosing dinner turned on Let the day unfold');
    await setDayUnfolds(true);
    await choose('edition', 4.5);
    await until(() => live('first edition'), 'Press did not start');
    await choose('bijou', 19);
    await until(() => live('Tickets'), 'No movie queue');
    await choose('strays', 0);
    await until(() => live('wash yard') && live('Ott’s Bar') && !live('Tickets'), 'Midnight schedule stale');
    if (state.snapshot.neighbors.some(n => n.active && (n.activity === 'moviegoer' || n.activity === 'usher')))
        throw new Error('Cinema duty continued at midnight');
    const id = state.snapshot.moments.find(m => m.kind === 'nightowl').id;
    await choose('strays', 0);
    if (state.snapshot.moments.find(m => m.kind === 'nightowl')?.id !== id)
        throw new Error('Reselecting the same hour repeated the performance');
    await choose('edition', 4.5);
    await choose('barclose', 2);
    await until(() => live('Ott’s Bar lets out') && state.snapshot.moments.some(m => m.kind === 'barclose'), 'No staged closing');
    const closing = state.snapshot.moments.find(m => m.kind === 'barclose');
    const club = () => state.snapshot.neighbors.filter(n => n.active && n.interaction?.id.startsWith('tavern/'));
    const crowd = () => club().map(n => [n.id, n.x, n.z, n.interaction.kind]);
    const before = JSON.stringify(crowd());
    if (closing.x !== -8 || closing.z !== 84.9 || club().length !== 11 ||
        club().some(n => !n.inside || n.appearance.category === 'child' || n.vehicleId != null) ||
        club().filter(n => n.interaction.kind === 'barclean').length !== 1 ||
        state.snapshot.moments.some(m => ['nightowl','stagger','arrest'].includes(m.kind)))
        throw new Error('Skipped evening did not stage only the adult guest crowd and owner.');
    await choose('barclose', 2);
    if (JSON.stringify(crowd()) !== before || state.snapshot.moments.find(m => m.kind === 'barclose')?.id !== closing.id)
        throw new Error('Reselecting closing restaged the crowd.');
    live('Ott’s Bar lets out').click();
    await until(() => state.visitingMoment && !state.viewTween && ui('.resume-moment') &&
        ui('.moment-card').textContent.includes('Ott’s Bar lets out'),
        'Visit from the closing schedule failed');
    if (!state.snapshot.paused || state.snapshot.elapsed !== held || state.camera.position.z <= closing.z ||
        Math.abs(state.controls.target.z - closing.z) > 2)
        throw new Error(`Not a paused exterior Visit: ${state.snapshot.elapsed}/${held}, target ${state.controls.target.z}, camera ${state.camera.position.z}`);
    const guests = club().length - 1;
    ui('.resume-moment').click();
    await until(() => !state.snapshot.paused && state.snapshot.time > 2, 'Clock did not keep unfolding after the Visit');
    return { starts:6, held, guests, worker:state.ownerWorker };
}
