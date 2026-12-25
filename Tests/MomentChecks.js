export async function runMomentChecks() {
    const state = window.__renderState();
    const ui = sel => document.querySelector(sel);
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const until = async (fn, message) => {
        for (let i = 0; i < 160; i++) { if (fn()) return; await wait(50); }
        throw new Error(message);
    };
    const setting = mode => {
        const el = ui('#bubbles');
        el.value = mode;
        el.dispatchEvent(new Event('change', { bubbles: true }));
    };
    const panel = async open => {
        if (open !== !!ui('#bubbles')) ui('.icon-button').click();
        await until(() => open === !!ui('#bubbles'), 'Missing controls');
    };
    const bubble = '.moment-bubble:not([hidden])';
    const weather = () => ui(bubble + '[data-kind=rain]');
    check(ui('#bubbles').value === 'events', 'Default is Town Events');
    ui('.weather button:last-child').click();
    await panel(false);
    await until(weather, 'No live rain bubble');
    check(weather().querySelector('i').textContent === '☂' && weather().querySelector('span').textContent === 'Rain',
        'Rain bubble label or symbol changed');
    const { life } = state;
    check(life.puddles.visible && life.spray.visible && life.ripples.visible && life.spray.count > 100,
        'Storm missing runoff, pools or ripples');
    const rng = life.rain.geometry.attributes.position.array;
    check(rng.some((v, i) => i % 6 === 2 && v > 76), 'Missing district rain');
    const r = weather().getBoundingClientRect();
    check(r.width >= 44 && r.height >= 44 && document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2)?.closest(bubble),
        'Bubble is too small or obstructed');
    const eventId = weather().dataset.id;
    weather().click();
    await until(() => state.snapshot.paused && state.environmentSnapshot === state.snapshot && !state.viewTween && ui('.resume-moment'), 'Bubble did not pause');
    const held = state.snapshot.elapsed, spray = life.spray.instanceMatrix.array.slice();
    await wait(350);
    check(state.snapshot.elapsed === held && spray.every((v,i) => v === life.spray.instanceMatrix.array[i]) && state.camera.zoom > 2, 'Paused town drifted ' + JSON.stringify({ held, elapsed: state.snapshot.elapsed, zoom: state.camera.zoom }));
    ui('.resume-moment').click();
    await until(() => !state.snapshot.paused && weather(), 'Resume did not restore bubbles');
    await panel(true);
    setting('off');
    await until(() => !ui(bubble), 'Off still shows a bubble');
    check(state.snapshot.moments.some(m => m.id === eventId), 'Off deleted the incident');
    ui('.weather button:first-child').click();
    await until(() => !life.puddles.visible && !life.ripples.visible && !life.spray.visible &&
        !state.snapshot.moments.some(m => m.id === eventId), 'Wet effects persisted');
    await state.dotnet.invokeMethodAsync('VisitMoment', eventId, state.generation);
    check(!ui('.moment-card') && !state.snapshot.paused && !state.viewTween, 'Stale Visit paused or moved the camera');
    setting('all');
    await until(() => localStorage.getItem('maplewood.liveBubbles') === 'all', 'Preference lost');
    await panel(false);
    ui('.view-dock button').click();
    await until(() => state.snapshot.paused, 'Pause failed');
    // Deterministic edge and cluster cases, without fabricating simulation state on the owner.
    const original = state.snapshot.moments;
    const { x, z } = state.controls.target;
    const sample = (id, kind, px, pz) => ({ id, kind, x: px, z: pz, title: id });
    state.snapshot.moments = [
        sample('event-test', 'train', 200, 400),
        sample('everyday-hidden', 'reading', -300, 100),
        sample('everyday-visible', 'catch', x, z),
        sample('everyday-second', 'hopscotch', x, z)
    ];
    await wait(150);
    state.bubbles.draw();
    const edge = ui(bubble + '.edge');
    check(edge?.dataset.id === 'event-test' && !ui(bubble + '[data-id=everyday-hidden]'), 'Incorrect offscreen policy');
    const group = ui(bubble + '.everyday');
    check(group?.querySelector('b').textContent === '+1', 'Nearby moments should be grouped');
    group.click();
    check(document.querySelectorAll('.moment-choices button').length === 2, 'Cluster list cannot be opened');
    // Use a controlled draw clock. Each member of a cluster gets its own
    // budget, including a late arrival. Paused time and time off screen are free.
    state.bubbles.draw(0);
    state.bubbles.draw(30000);
    check(ui(bubble + '.edge'), 'Paused bubbles expired');
    state.snapshot.paused = false;
    const speed = state.snapshot.speed;
    state.snapshot.speed = 4;
    state.bubbles.draw(30000);
    state.bubbles.draw(39500);
    state.snapshot.speed = .5;
    state.snapshot.moments = [...state.snapshot.moments, sample('late', 'unknown', x, z)];
    state.bubbles.draw(40000);
    state.bubbles.draw(44999);
    check(ui(bubble + '.edge'), 'Bubble expired early');
    state.bubbles.draw(45000);
    check(!ui(bubble + '.edge') && !ui('.moment-choices') && ui(bubble)?.dataset.id === 'late',
        'Expired members stayed visible or hid the late arrival');
    check(ui(bubble).querySelector('i').textContent === '✦' && ui(bubble).querySelector('span').textContent === 'Event',
        'An unfamiliar moment should use the default bubble');
    check(state.snapshot.moments.some(m => m.id === 'event-test'), 'Expiry removed a live event');
    state.bubbles.draw(55000);
    check(!ui(bubble), 'Late arrival never expired');
    state.snapshot.moments = state.snapshot.moments.map(m => ({ ...m, x, z }));
    state.bubbles.draw(55001);
    check(ui(bubble)?.dataset.id === 'everyday-hidden' && document.querySelectorAll(bubble).length === 1,
        'Time offscreen was charged or spent bubbles reappeared');
    state.snapshot.paused = true;
    state.snapshot.speed = speed;
    state.snapshot.moments = original;
    state.bubbles.draw();
    check(!ui('.moment-choices'), 'Expired cluster stayed open');
    ui('.view-dock button').click();
    await until(() => !state.snapshot.paused, 'Resume failed');
    return { timeout: true, pause: true, stale: true, edge: true, cluster: true, wet: true, worker: state.ownerWorker };
}
