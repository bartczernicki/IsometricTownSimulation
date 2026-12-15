// Run in a fresh browser context. Exercise the real clock, event list and worker.
export async function runSaturdayChecks() {
    const ui = selector => document.querySelector(selector);
    const state = window.__renderState();
    const wait = ms => new Promise(done => setTimeout(done, ms));
    const until = async (test, message) => {
        const limit = performance.now() + 15000;
        while (!test()) {
            if (performance.now() >= limit) throw new Error(message);
            await wait(50);
        }
    };
    const clock = ui('#time');
    ui('.cycle-button[aria-pressed="true"]')?.click();
    clock.value = '15.5';
    clock.dispatchEvent(new Event('input', { bubbles: true }));
    await until(() => state.snapshot.time === 15.5 &&
        state.snapshot.neighbors.some(n => n.activity === 'pupil'), 'No pupils in the afternoon');
    clock.value = '7.2';
    clock.dispatchEvent(new Event('input', { bubbles: true }));
    await until(() => state.snapshot.moments.some(m => m.kind === 'schoolrun') &&
        state.snapshot.neighbors.some(n => n.activity === 'escort'), 'Backwards clock change missed the school walk');
    for (const [hour, kind] of [[10, 'recess'], [18, 'dinner']]) {
        clock.value = String(hour);
        clock.dispatchEvent(new Event('input', { bubbles: true }));
        await until(() => state.snapshot.time === hour &&
            state.snapshot.moments.filter(m => m.kind === kind).length === 1, 'Missing live scene for ' + kind);
    }
    clock.value = '12';
    clock.dispatchEvent(new Event('input', { bubbles: true }));
    ui('.icon-button').click();
    const lunch = () => state.snapshot.moments.find(m => m.kind === 'lunch');
    await until(lunch, 'Missing noon gathering');
    const id = lunch().id;
    const button = () => [...document.querySelectorAll('.moment-bubble:not([hidden])')].find(b =>
        b.items.some(m => m.id === id));
    await until(button, 'Lunch bubble missing');
    state.bubbles.draw(performance.now() + 16000);
    if (button()) throw new Error('Lunch bubble never expires');
    ui('.events-button').click();
    await until(() => ui('.day-row:enabled'), 'No live row after expiry');
    const rows = document.querySelectorAll('.day-row');
    const rush = [...rows].find(row => row.innerText.includes('The lunch rush'));
    const closing = [...rows].find(row => row.innerText.includes('Ott’s Bar lets out'));
    if (rows.length !== 16 || !rush || rush.disabled || !rush.innerText.includes('12–1 PM') ||
        !closing?.disabled || !closing.innerText.includes('2 AM') ||
        ![...rows].some(row => row.innerText.includes('Recess') && row.innerText.includes('10 AM')) ||
        ![...rows].some(row => row.innerText.includes('The dinner rush') && row.innerText.includes('6–7 PM')) ||
        [...rows].some(row => row.scrollWidth > row.clientWidth + 1 || row.getBoundingClientRect().right > innerWidth + 1))
        throw new Error('Today schedule layout, time or active row');
    rush.click();
    await until(() => ui('.resume-moment') && state.snapshot.paused && !state.viewTween, 'Visit from Today failed');
    if (state.camera.zoom < 5 || lunch()?.id !== id || !ui('.moment-card').innerText.includes('Zofia'))
        throw new Error('Incorrect lunch framing, occurrence or detail');
    ui('.resume-moment').click();
    await until(() => !state.snapshot.paused && !ui('.resume-moment'), 'Unable to resume');
    if (button()) throw new Error('Visit reset bubble budget');
    ui('.events-button').click();
    await until(() => ui('.day-program'), 'Bulletin did not reopen');
    return { today: rows.length, visitAfterExpiry: true, worker: state.ownerWorker };
}
