// Use ordinary controls and real render frames. This covers the midnight
// wrap and the change of shift at the North End without a synthetic advance.
export async function runMovingNightChecks() {
    const state = window.__renderState();
    const ui = selector => document.querySelector(selector);
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const check = (ok, reason) => { if (!ok) throw new Error(reason); };
    const until = async (test, label) => {
        // Midnight to closing alone takes 30 seconds at 4×.
        const deadline = performance.now() + 60000;
        while (!test()) {
            check(performance.now() < deadline, 'No ' + label);
            await wait(40);
        }
    };
    const input = (id, value) => {
        const el = ui('#' + id);
        el.value = value;
        el.dispatchEvent(new Event('input', { bubbles: true }));
    };
    const live = kind => state.snapshot.moments.find(m => m.kind === kind);
    const census = () => ({
        street: state.snapshot.neighbors.filter(n => n.active && !n.inside).length,
        lit: state.snapshot.apartments.filter(r => r.lit).length,
        asleep: state.snapshot.apartments.filter(r => r.sleeping).length
    });
    ui('.cycle-button[aria-pressed="true"]')?.click();
    input('eventFrequency', 0);
    input('time', 23.6);
    await until(() => state.snapshot.time === 23.6 && live('nightowl'), 'late performance');
    const show = live('nightowl').id;
    const block = state.world.nightBlock;
    ui('.speed button:last-child').click();
    await until(() => state.snapshot.speed === 4, '4x speed');
    ui('.cycle-button').click();
    await until(() => state.snapshot.time > 23.6, 'clock movement');
    ui('.icon-button').click();
    maplewood.camera('northend');
    await until(() => state.snapshot.time < .6 && live('strays'), 'midnight');
    const after = census();
    const start = performance.now(), first = maplewood.diagnostics();
    check(live('nightowl')?.id === show && block.club.open && block.club.closed.visible && state.snapshot.strays.length === 4,
        'Midnight interrupted the club or lost an animal');
    await until(() => live('barclose') && !live('nightowl') && !block.club.open && block.club.closed.visible, 'last call');
    const closing = live('barclose');
    check(state.snapshot.time >= 2 && closing.id !== show && closing.x === -8 && closing.person == null &&
        state.snapshot.neighbors.some(n => n.active && n.interaction?.kind === 'barclean'),
        'Natural closing was not separate from the piano show and owner cleanup');
    await until(() => !live('barclose'), 'the crowd to clear the entrance');
    check(state.snapshot.time < 3, 'The closing stayed live after the crowd cleared');
    await until(() => state.snapshot.time >= 3, '3 AM');
    const quiet = census();
    check(quiet.street < 45 && quiet.asleep > 180 && quiet.lit < after.lit, 'Unexpected 3 AM population or lights');
    const children = state.snapshot.neighbors.filter(n => n.active && !n.inside && n.appearance.category === 'child');
    check(!children.length, 'Children outside at 3 AM ' + JSON.stringify(children.map(n => [n.id,n.x,n.z,n.activity,n.state])));
    await until(() => state.snapshot.time >= 4.5 && live('edition') && block.press.open && block.press.closed.visible, 'first edition');
    const end = maplewood.diagnostics(), seconds = (performance.now() - start) / 1000;
    check(!end.errors.length && !live('strays') && state.snapshot.time < 6.5, 'Night activity did not retire');
    return { after, quiet, morning:census(), fps: (end.frames - first.frames) / seconds,
        pace: (end.elapsed - first.elapsed) / seconds, worker: state.ownerWorker };
}
