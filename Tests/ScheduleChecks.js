// Exercise the same time picker in a worker and in the main-thread fallback.
export async function runScheduleChecks() {
    const ui = selector => document.querySelector(selector);
    const state = window.__renderState();
    const until = async (test, message) => {
        const end = performance.now() + 15000;
        while (!test()) {
            if (performance.now() > end) throw new Error(message);
            await new Promise(done => setTimeout(done, 40));
        }
    };
    ui('.view-dock button').click();
    await until(() => state.snapshot.paused, 'Pause before changing time');
    const held = state.snapshot.elapsed;
    if (ui('.cycle-button').getAttribute('aria-pressed') !== 'true') ui('.cycle-button').click();
    ui('.events-button').click();
    await until(() => ui('.day-clock') && ui('.day-hint'), 'Missing time picker or paused hint');
    if (ui('.day-clock').options.length !== 15 || !['produce','provisions','liquor'].every(kind =>
        ui('.day-clock option[value="' + kind + '"]')) || ui('.events-sheet').scrollWidth > ui('.events-sheet').clientWidth + 1)
        throw new Error('Missing scheduled stops or horizontal overflow');
    async function choose(kind, hour) {
        const select = ui('.day-clock');
        select.value = kind;
        select.dispatchEvent(new Event('change', { bubbles:true }));
        await until(() => state.snapshot.time === hour && ui('.day-clock')?.value === '' &&
            ui('.cycle-button')?.getAttribute('aria-pressed') !== 'true', 'Failed to hold ' + kind);
        if (!state.snapshot.paused || state.snapshot.elapsed !== held) throw new Error('Time advanced');
    }
    const live = title => [...document.querySelectorAll('.day-row:enabled')].find(row => row.textContent.includes(title));
    await choose('recess', 10);
    await choose('dinner', 18);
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
    live('Ott’s Bar').click();
    await until(() => !state.viewTween && ui('.resume-moment') && ui('.moment-card').textContent.includes('Ott’s Bar'),
        'Visit from schedule failed');
    if (!state.snapshot.paused || state.snapshot.elapsed !== held) throw new Error('Visit triggered motion');
    return { starts:5, held, worker:state.ownerWorker };
}
