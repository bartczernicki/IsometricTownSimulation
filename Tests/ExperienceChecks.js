// Run in an isolated browser profile. This fixture intentionally exercises local saves.
export async function runExperienceChecks() {
    const ui = selector => document.querySelector(selector);
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const until = async (test, message, timeout = 8000) => {
        const end = performance.now() + timeout;
        while (!test()) {
            check(performance.now() < end, message);
            await wait(40);
        }
    };
    const key = key => document.body.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
    const state = () => window.__renderState();
    const narrow = innerWidth <= 700 || innerHeight <= 500;
    const openSettings = async () => {
        if (!ui('#people')) ui('.icon-button').click();
        await until(() => ui('#people'), 'Missing settings');
    };
    const change = (id, value, event = 'input') => {
        const input = ui('#' + id);
        input.value = value;
        input.dispatchEvent(new Event(event, { bubbles: true }));
    };
    const fit = selector => {
        const r = ui(selector).getBoundingClientRect();
        check(r.top >= -1 && r.left >= -1 && r.right <= innerWidth + 1 && r.bottom <= innerHeight + 1,
            selector + ' is clipped ' + JSON.stringify(r));
    };
    // The fallback has no worker metrics. Count its actual renderer requests
    // so a hidden or paused town cannot keep serializing snapshots unnoticed.
    let localCalls = 0;
    if (!state().ownerWorker) {
        const advance = state().advance;
        state().advance = seconds => { localCalls++; return advance(seconds); };
    }
    const tickCount = async () => (await maplewood.lifeMetrics())?.advanceCalls ?? localCalls;
    check(maplewood.renderQuality().quality === 'auto', 'Auto must be the initial preference');
    fit('.view-dock');
    fit('.events-button');
    fit('.icon-button');
    if (narrow) {
        check(!ui('#people'), 'Phone settings should start collapsed');
        for (const button of document.querySelectorAll('.view-dock button')) {
            const { width, height } = button.getBoundingClientRect();
            check(width >= 44 && height >= 44, 'Small touch target');
        }
    }
    const orbit = ui('.view-dock .cinema-button');
    check(orbit && !ui('.control-panel .cinema-button') && orbit.dataset.tip === 'Cinematic orbit',
        'Cinematic orbit belongs in the camera dock');
    fit('.cinema-button');
    fit('.places-control');
    check(ui('.places-control span').textContent.includes('More Places') &&
        ui('.places-control select').getAttribute('aria-label') === 'More Places', 'Missing More Places label');
    orbit.click();
    await until(() => state().controls.autoRotate && orbit.getAttribute('aria-pressed') === 'true', 'Orbit did not start');
    const canvas = state().renderer.domElement;
    const orbitZoom = state().camera.zoom;
    const wheel = deltaY => canvas.dispatchEvent(new WheelEvent('wheel', { deltaY, bubbles: true, cancelable: true }));
    wheel(-120);
    check(state().camera.zoom > orbitZoom && state().controls.autoRotate, 'Zooming in interrupted orbit');
    wheel(120);
    const angle = state().controls.getAzimuthalAngle();
    await until(() => state().controls.getAzimuthalAngle() !== angle, 'Camera stopped rotating after zoom');
    check(Math.abs(state().camera.zoom - orbitZoom) < .001 && state().cinematic &&
        state().controls.autoRotate && orbit.getAttribute('aria-pressed') === 'true', 'Zooming out interrupted orbit');
    orbit.click();
    await until(() => !state().controls.autoRotate && orbit.getAttribute('aria-pressed') === 'false', 'Orbit did not stop');
    await openSettings();
    key(' ');
    await until(() => maplewood.agents().paused, 'Keyboard did not pause');
    await wait(600);
    const frozen = maplewood.diagnostics(), initialCalls = await tickCount();
    await wait(600);
    check(maplewood.diagnostics().frames === frozen.frames && await tickCount() === initialCalls, 'Idle paused scene still working');
    const zoom = state().camera.zoom;
    const start = performance.now();
    key('+');
    await until(() => state().camera.zoom > zoom, 'Zoom unavailable during pause');
    const zoomMs = Math.round(performance.now() - start);
    for (let i = 1; i <= 85; i++) change('people', i);
    await until(() => maplewood.diagnostics().people === 85, 'Final slider input lost while paused');
    if (initialCalls != null) check(await tickCount() <= initialCalls + 2, 'Slider sent redundant updates');
    change('people', 240);
    await until(() => maplewood.diagnostics().people === 240, 'Density did not restore');
    const t = maplewood.diagnostics().elapsed;
    const cycle = () => ui('.cycle-button').getAttribute('aria-pressed') === 'true';
    check(cycle(), 'Expected the clock to run by default');
    ui('.cycle-button').click();
    await until(() => !cycle(), 'Could not hold the clock');
    ui('.cycle-button').click();
    await until(cycle, 'Could not start the clock');
    for (const hour of [2.2, 18.3, 15.1, 11.5]) change('time', hour);
    await until(() => maplewood.diagnostics().time === 11.5, 'Final clock edit lost');
    check(cycle() && Number(ui('#time').value) === 11.5, 'Slider changed the clock mode or drifted after a stats refresh');
    ui('.clock-presets button:first-child').click();
    await until(() => !cycle(), 'A clock preset failed to hold the hour');
    change('time', 14);
    await until(() => maplewood.diagnostics().time === 14, 'Clock edit lost');
    check(maplewood.diagnostics().elapsed === t, 'Time progressed during pause');
    check(!cycle(), 'Editing the time restarted the clock');
    const chooseSky = name => [...document.querySelectorAll('.weather button')].find(b => b.textContent.includes(name)).click();
    chooseSky('Rain');
    await until(() => state().life.puddles.visible && state().snapshot.moments.some(m => m.kind === 'rain'),
        'Paused rain failed to start');
    chooseSky('Windy');
    await until(() => state().world.wind.leaves.visible && !state().life.puddles.visible &&
        !state().life.rain.visible && !state().snapshot.moments.some(m => m.kind === 'rain'),
        'Windy did not clear paused rain');
    check(maplewood.diagnostics().elapsed === t && !state().life.people.some(p => p.umbrella.visible),
        'Weather edits advanced the clock or left umbrellas behind');
    ui('.weather button:last-child').click();
    key(' ');
    await until(() => maplewood.diagnostics().weather === 'rain' && Number(ui('.events-button strong').innerText) > 0, 'Missing event count');
    ui('.events-button').click();
    await until(() => ui('.event-visit'), 'Missing incident list');
    if (narrow) check(!ui('#people'), 'Settings cover the event list');
    fit('.events-sheet');
    const rain = () => [...document.querySelectorAll('.incident:not(.resolved)')].find(el => el.querySelector('strong').innerText === 'Rain');
    await until(() => rain()?.innerText.includes('Town-wide'), 'Missing town-wide rain event');
    const nearby = [...document.querySelectorAll('.incident:not(.resolved)')].find(el => el.querySelector('strong').innerText !== 'Rain');
    if (nearby) {
        const incident = (await maplewood.incidents()).find(e => e.title === nearby.querySelector('h4').innerText);
        nearby.querySelector('button').click();
        // At 2 PM the scheduled dance class opens the studio interior.
        const studio = incident.kind === 'studio' && state().world.interiors.get('studio');
        await until(() => !ui('.events-sheet') && (studio ? state().visits.room === studio : state().eventPoint),
            'Missing event location');
        await until(() => !state().viewTween, 'Event camera failed to settle');
        const target = state().controls.target;
        const location = studio ? studio.box.getCenter(target.clone()) : incident;
        check(Math.hypot(target.x - location.x, target.z - location.z) < .01, 'Camera missed event location');
        ui('.events-button').click();
        await until(rain, 'Could not reopen event list');
    }
    rain().querySelector('button').click();
    await until(() => !ui('.events-sheet'), 'Visit did not return to town');
    await until(() => !state().viewTween && !state().eventPoint && state().camera.zoom > 2 && state().snapshot.paused, 'Rain visit did not pause at street level');
    ui('.resume-moment').click();
    await until(() => !state().snapshot.paused && !ui('.moment-card'), 'Resume did not release the moment');
    orbit.click();
    await until(() => state().controls.autoRotate, 'Orbit did not restart before resident selection');
    maplewood.select('person-0');
    await until(() => ui('.story-now'), 'No live resident summary');
    check(!state().controls.autoRotate && orbit.getAttribute('aria-pressed') === 'false', 'Selecting a person left orbit active');
    fit('.story-card');
    check(ui('.story-card h2').innerText === maplewood.agents().neighbors[0].name, 'Incorrect story name');
    const inspector = ui('.intelligence-inspector');
    check(!inspector.open && !ui('.inspector-section'), 'Closed inspector still built the detailed report');
    inspector.querySelector('summary').click();
    await until(() => inspector.open && ui('.inspector-section'), 'Inspector details did not load');
    inspector.querySelector('summary').click();
    await until(() => !inspector.open && !ui('.inspector-section'), 'Closed inspector kept rendering detailed rows');
    ui('.story-bottom button').click();
    await until(() => maplewood.diagnostics().follow === 'person-0', 'Follow did not start');
    key('Escape');
    await until(() => !ui('.story-card') && !maplewood.diagnostics().follow, 'Escape left stale selection');

    // Residents start thinking on staggered intervals. Fast local rendering can
    // finish the interactions above before a single sedan owner has had a turn.
    await until(() => state().snapshot.elapsed >= 2, 'First resident decision cycle');
    // Keep the selected decisions stable across the API calls and DOM checks.
    key(' ');
    await until(() => state().snapshot.paused, 'Could not pause for inspection');
    let trace, rule, previewOwner, choices = [];
    for (let id = 0; id < 40 && !(trace && rule && choices.length > 5); id++) {
        const report = await maplewood.intelligence('person-' + id);
        trace ??= report.decisionHistory.find(d => d.probabilisticTrace?.candidates.length >= 3)?.probabilisticTrace;
        if (report.currentDecision && !report.currentDecision.probabilisticTrace) rule ??= report.currentDecision;
        const rows = report.forecast?.candidates ?? [];
        if (report.currentDecision && rows.length > choices.length) {
            previewOwner = report.currentDecision;
            choices = rows;
        }
    }
    check(trace && rule && previewOwner, 'Missing a recorded draw, rule-based commitment or live forecast');
    maplewood.select('person-' + rule.residentId);
    await until(() => ui('.intelligence-inspector'), 'Missing inspector for a rule-based commitment');
    ui('.intelligence-inspector > summary').click();
    await until(() => ui('.current-decision[open]'), 'Current decision did not open');
    const current = ui('.current-decision');
    check(ui('.inspector-section') === current && current.dataset.decision === String(rule.decisionId) &&
        current.querySelector('.decision-type') && current.textContent.includes(rule.trigger.explanation) &&
        !current.querySelector('.decision-scale, .decision-equation, .decision-weights, .decision-softmax'),
        'Current decision must lead with the actual rule and no softmax draw');
    check(current.querySelector('.decision-commitment')?.textContent.includes(rule.commitment.phase),
        'Missing current commitment phase');
    check(document.querySelectorAll(`[data-decision="${rule.decisionId}"]`).length === 1,
        'Continuing the same commitment duplicated the history entry');
    check(!ui('.decision-preview') && ui('.journey-mini .journey-forecast'),
        'The resident graph must replace the separate Live choices section');
    key('Escape');
    await until(() => !ui('.story-card'), 'Escape left the inspector open');
    maplewood.select('person-' + previewOwner.residentId);
    await until(() => ui('.journey-forecast'), 'Compact forecast missing');
    const preview = ui('.journey-forecast');
    check(preview.dataset.after === String(previewOwner.decisionId), 'Forecast attached to the wrong commitment');
    const visibleChoices = () => [...preview.querySelectorAll('.forecast-option')].filter(row => row.checkVisibility());
    check(visibleChoices().length === Math.min(3, choices.length), 'Expected the three likeliest choices first');
    const more = preview.querySelector('.forecast-more');
    if (choices.length > 3) {
        check(more && !more.open, 'Extra choices should start collapsed');
        more.querySelector('summary').click();
    }
    const rows = visibleChoices();
    const bars = preview.querySelectorAll('.journey-bar i');
    const percent = value => (value * 100).toFixed(2) + '%';
    const chanceLabel = value => value > 0 && value < .00005 ? '<0.01%' :
        value >= .99995 && value < 1 ? '>99.99%' : percent(value);
    const near = (css, value) => Math.abs(parseFloat(css) / 100 - value) < .00001;
    check(rows.length === choices.length && bars.length === choices.length, 'Missing choices or chance bars');
    choices.forEach(({ affordanceId, displayName, probability }, i) => {
        const chance = rows[i].querySelector('b').textContent.trim();
        check(rows[i].dataset.option === affordanceId && rows[i].querySelector('span').textContent.includes(displayName) &&
            chance === chanceLabel(probability) && near(bars[i].style.width, probability), 'Missing destination, probability or matching bar');
        check(!i || choices[i - 1].probability >= probability, 'Forecast should be sorted by likelihood');
    });
    check(preview.scrollWidth <= preview.clientWidth + 1, 'Forecast overflows the story card');
    check(ui('.journey-mini .journey-step').dataset.step === String(previewOwner.decisionId), 'Forecast replaced the active decision');
    key('Escape');
    await until(() => !ui('.story-card'), 'Escape left the preview open');

    // A car shows its owner's live choices even though resident cards use the journey forecast.
    let vehicle, live, ownerDecision;
    for (const car of state().snapshot.cars) {
        if (!car.active || car.kind !== 'sedan') continue;
        vehicle = await maplewood.intelligence('car-' + car.id);
        live = vehicle.sections.find(s => s.title === 'Live choices')?.rows;
        ownerDecision = vehicle.decisionHistory?.find(d => d.probabilisticTrace);
        if (live?.length > 5 && ownerDecision) break;
    }
    check(live?.length > 5 && ownerDecision, 'No active sedan with a recorded draw and more than five choices');
    maplewood.select(vehicle.id);
    await until(() => ui('.intelligence-inspector'), 'Missing vehicle inspector');
    ui('.intelligence-inspector > summary').click();
    await until(() => ui('.decision-preview'), 'Vehicle inspector lost the owner’s live choices');
    const titles = [...document.querySelectorAll('.inspector-section > summary')];
    check(titles.filter(s => s.textContent === 'Remembered decisions').length === 1, 'Expected one decision history');
    const extra = ui('.decision-preview .more-choices');
    const total = live.slice(5).reduce((sum, row) => sum + row.fraction, 0);
    check(document.querySelectorAll('.decision-preview > .inspector-row').length === 5 && extra && !extra.open &&
        extra.querySelectorAll('.inspector-row').length === live.length - 5 &&
        extra.querySelector('summary').textContent === `${live.length - 5} more ${live.length === 6 ? 'choice' : 'choices'} · ${chanceLabel(total)} total`,
        'Incorrect vehicle choice preview, overflow count or combined probability');
    const ownerEntry = ui(`[data-decision="${ownerDecision.decisionId}"]`);
    const ownerName = state().snapshot.neighbors[ownerDecision.residentId].name;
    if (!ownerEntry.open) ownerEntry.querySelector('summary').click();
    await until(() => ownerEntry.querySelector('.decision-stage h4')?.textContent === `1 · Gather Eligible Activities (${ownerName})`,
        'The vehicle inspector should name the resident who made the decision');
    key('Escape');
    await until(() => !ui('.story-card'), 'Escape left the vehicle inspector open');

    maplewood.select('person-' + trace.residentId);
    await until(() => ui('.intelligence-inspector'), 'Missing inspector for resident with a decision');
    ui('.intelligence-inspector > summary').click();
    const decision = () => ui(`[data-decision="${trace.decisionId}"]`);
    await until(decision, 'The inspector dropped the recorded decision');
    const section = decision().closest('.inspector-section');
    if (!section.open) section.querySelector('summary').click();
    if (!decision().open) decision().querySelector('summary').click();
    const comparison = 'table[aria-label="Utility contributions at decision time"]';
    await until(() => decision()?.open && decision().querySelector(comparison), 'The decision did not expand');
    const box = decision();
    await until(() => box.querySelector('.eligibility-winner'), 'Inspector did not load the recorded Step 1 results');
    check(Number(box.querySelector('.eligibility-summary dl div:last-child dd')?.textContent) === trace.candidateCount,
        'Inspector eligibility count differs from the selected decision');
    const residentName = state().snapshot.neighbors[trace.residentId].name;
    check(box.querySelector('.decision-stage h4')?.innerText === `1 · Gather Eligible Activities (${residentName})` &&
        box.querySelector('.decision-stage > .decision-conditional')?.innerText.includes('The vertical bar | means given'),
        'The inspector should identify the resident and explain conditional probability');
    const select = box.querySelector('select');
    const interval = box.querySelector('.decision-scale .draw-winner');
    const draw = box.querySelector('.decision-draw-description');
    check(box.dataset.type === 'ProbabilisticChoice' &&
        draw?.querySelector('.decision-draw')?.textContent === percent(trace.randomDraw) &&
        draw.textContent.includes(percent(trace.intervalStart) + '–' + percent(trace.intervalEnd)),
        'The draw and winning interval must use percentages with two decimal places');
    check([...box.querySelectorAll(`:scope > summary strong span, ${comparison} tfoot tr:last-child td, option`)].every(
        cell => /\d+\.\d{2}%$/.test(cell.textContent.trim())), 'Expected two decimal places on every candidate probability');
    const pointer = box.querySelector('.draw-pointer');
    const trackWidth = box.querySelector('.draw-track').getBoundingClientRect().width;
    check(Math.abs(parseFloat(getComputedStyle(pointer).left) - trace.randomDraw * trackWidth) < 1 &&
        near(interval.style.left, trace.intervalStart) && near(interval.style.width, trace.intervalEnd - trace.intervalStart),
        'The displayed draw or range differs from the recorded sample');
    const chosen = trace.candidates.find(c => c.affordanceId === trace.selectedAffordanceId);
    const winnerRow = box.querySelector('.ranked-draw tbody .draw-winner');
    check(trace.drawRank > 0 && winnerRow?.querySelector('.draw-option b').textContent === String(trace.drawRank) &&
        winnerRow.textContent.includes(chosen.displayName) &&
        winnerRow.querySelector('.draw-bounds').textContent === percent(trace.intervalStart) + '–' + percent(trace.intervalEnd),
        'A new decision must show its recorded rank and winning range in the probability table');
    const result = box.querySelector('.decision-softmax > div:last-child strong')?.textContent;
    check(box.querySelector('.decision-equation') && box.querySelector('.decision-weights') &&
        result?.endsWith('%') && Math.abs(Number(result.slice(0, -1)) - chosen.probability * 100) <= .005 &&
        !box.querySelector('button button, summary .decision-help-button'),
        'The inspector should explain the recorded choice without nesting help inside other controls');
    const alternatives = trace.candidates.filter(c => c.affordanceId !== trace.selectedAffordanceId);
    check(select.options.length === alternatives.length && select.value === alternatives[0].affordanceId &&
        box.querySelector(`${comparison} tbody tr`), 'Missing comparison against the most likely alternative');
    const alternate = alternatives[1];
    select.value = alternate.affordanceId;
    select.dispatchEvent(new Event('change', { bubbles: true }));
    await until(() => box.querySelector(`${comparison} thead th:last-child`).textContent === (alternate.displayName ?? alternate.affordanceId),
        'Changing the comparison left the previous destination on screen');
    const help = box.querySelector('.decision-help-button[aria-label="Help: Temperature"]');
    check(help, 'Missing help in the inspector');
    help.click();
    const popup = () => document.getElementById(help.getAttribute('aria-controls'));
    await until(() => popup()?.checkVisibility(), 'Inspector help did not open');
    popup().querySelector('.decision-help-close').click();
    await until(() => !popup()?.checkVisibility(), 'Inspector help did not close');
    check(decision()?.open && select.value === alternate.affordanceId, 'Inspector help reset the comparison or collapsed the decision');
    const configure = box.querySelector('.decision-stage > .decision-temperature .configure-randomness');
    const controlsWereOpen = !!ui('#randomness');
    configure.click();
    await until(() => ui('.society-controls')?.open && ui('#randomness') === document.activeElement,
        'Inspector did not focus Behavioral randomness');
    ui('.decision-return').click();
    await until(() => !ui('.decision-return') && document.activeElement === configure,
        'Back to decision did not restore inspector focus');
    check(!!ui('#randomness') === controlsWereOpen && decision()?.open && select.value === alternate.affordanceId,
        'Returning from town controls changed the previous panel or inspector state');
    check(box.scrollWidth <= box.clientWidth + 1, 'Decision comparison overflows the story card');
    key('Escape');
    await until(() => !ui('.story-card'), 'Escape left the comparison open');
    key(' ');
    await until(() => !state().snapshot.paused, 'Could not resume after inspection');

    await openSettings();
    ui('.weather button:first-child').click();
    await until(() => maplewood.diagnostics().weather === 'clear', 'Failed to clear rain');
    ui('.events-button').click();
    await until(() => [...document.querySelectorAll('.incident.resolved')].some(card =>
        card.querySelector('strong').innerText === 'Rain' && card.innerText.includes('weather cleared')),
        'The rain outcome did not appear in recent events');
    key('Escape');
    await until(() => !ui('.events-sheet'), 'Escape did not close events');
    await openSettings();
    const before = state(), appearance = JSON.stringify(maplewood.agents().neighbors[0].appearance);
    const originalPut = IDBObjectStore.prototype.put;
    try {
        IDBObjectStore.prototype.put = function () { throw new DOMException('Test storage failure', 'QuotaExceededError'); };
        change('seed', 2046, 'change');
        await until(() => ui('.memory-notice .retry') && !ui('.scene-loading'), 'Failed save did not stop the switch', 20000);
        check(state() === before && !state().suspended, 'Lost old town after failed save');
    } finally { IDBObjectStore.prototype.put = originalPut; }
    ui('.memory-notice .retry').click();
    await until(() => !ui('.memory-notice'), 'Retry failed');
    change('seed', 2046, 'change');
    await until(() => state() !== before && !ui('.scene-loading') && !state().suspended, 'New seed did not commit', 20000);
    check(JSON.stringify(maplewood.agents().neighbors[0].appearance) !== appearance, 'Old seed appearance retained');
    check(state().life !== before.life && before.disposed && !state().selected && !state().follow, 'Old renderer retained');
    change('seed', 1946, 'change');
    const original = () => ui('#seed-choice .resume-seed[data-slot=""]');
    await until(original, 'The saved seed did not offer a choice');
    check(state().world.seed === 2046, 'Town changed before choosing a save');
    original().click();
    await until(() => state().generation === 2 && !ui('.scene-loading') && !state().suspended, 'Failed to return to saved town', 20000);
    check(JSON.stringify(maplewood.agents().neighbors[0].appearance) === appearance, 'Seed appearance not reproducible');
    check(maplewood.diagnostics().elapsed >= t, 'Lost saved clock');
    Object.defineProperty(document, 'hidden', {configurable: true, value: true});
    try {
        document.dispatchEvent(new Event('visibilitychange'));
        await wait(300);
        const stopped = maplewood.diagnostics();
        await wait(550);
        check(maplewood.diagnostics().frames === stopped.frames && maplewood.diagnostics().elapsed === stopped.elapsed, 'Hidden tab kept running');
    } finally {
        delete document.hidden;
        document.dispatchEvent(new Event('visibilitychange'));
    }
    const resumed = maplewood.diagnostics().elapsed;
    await until(() => maplewood.diagnostics().elapsed > resumed, 'Hidden tab did not resume');
    check(maplewood.diagnostics().elapsed - resumed < .35, 'Hidden time caught up');
    maplewood.select('person-0');
    await until(() => ui('.story-now'), 'Story missing after seed change');
    await wait(400);
    if (narrow) {
        const point = maplewood.project('person-0');
        const sheet = ui('.story-card').getBoundingClientRect();
        check(point.x >= 0 && point.x <= innerWidth && point.y >= 0 && point.y < innerHeight &&
            (point.y < sheet.top || point.x > sheet.right), 'Story obscures its subject');
    }
    return { narrow, zoomMs, decisionComparison: true, commitment: true, preview: true, seedRecovery: true, pausedIdle: true, eventVisit: true, localEventVisit: !!nearby, hiddenTab: true };
}
