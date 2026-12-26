// Exercise a real morning choice through the inspector, compact card and expanded graph.
// BrowserChecks.cs supplies trusted keyboard and touch events for the isolated test site.
export async function runRoutineGraphChecks() {
    const el = selector => document.querySelector(selector);
    const all = selector => [...document.querySelectorAll(selector)];
    const check = (pass, message) => { if (!pass) throw new Error(message); };
    const until = async (ready, label) => {
        const end = performance.now() + 12000;
        while (!ready()) {
            check(performance.now() < end, 'Timed out waiting for ' + label);
            await new Promise(resolve => setTimeout(resolve, 35));
        }
    };
    const activate = async selector => {
        await until(() => el(selector)?.checkVisibility(), selector);
        if (window.__journeyTap) await window.__journeyTap(selector);
        else {
            el(selector).focus();
            await window.__journeyKey('Enter');
        }
    };
    const owner = window.__journeyOwner();
    if (!owner) el('[aria-label="Dismiss memory notice"]')?.click();
    if (!maplewood.agents().paused) el('[aria-label="Pause or resume simulation"]').click();
    await until(() => maplewood.agents().paused, 'a paused town');

    // Interop caches the bound inspector on first use. Install the wrapper before sampling.
    const inspect = owner?.inspect;
    let fixture;
    if (owner) owner.inspect = async (...args) => {
        const response = await inspect(...args);
        if (fixture && args[0] === fixture.id && args[1]) response.decisionHistory = fixture.history;
        return response;
    };

    async function sample() {
        for (let id = 0; id < 40; id++) {
            const report = await maplewood.intelligence('person-' + id);
            const record = report?.decisionHistory?.find(d => d.routineDraw && d.trigger.rule === 'Morning at home');
            const active = report?.decisionHistory?.find(d => d.outcome === 0);
            if (record && active && report.forecast?.decisionId === active.decisionId)
                return {record, active, report};
        }
        throw new Error('No morning choice alongside an active plan and forecast');
    }
    const {record, active, report} = await sample();
    const trace = record.routineDraw.trace;
    const chosen = trace.candidates[trace.drawRank - 1];
    const percent = n => (100 * n).toFixed(2) + '%';
    const step = '[data-step="' + record.decisionId + '"]';
    const inspector = '.decision-history .decision-entry[data-decision="' + record.decisionId + '"]';
    const node = '.journey-node[data-decision-id="' + record.decisionId + '"]';
    const checkForecast = root => check(el(root + ' .journey-forecast')?.dataset.after === String(active.decisionId),
        'An immediate choice replaced the ongoing plan in the forecast');

    maplewood.select(report.id);
    await until(() => el('.journey-mini .journey-step'), 'compact card');
    check(el('.journey-mini .journey-step').dataset.step === String(active.decisionId), 'Ongoing plan missing');
    checkForecast('.journey-mini');
    await activate('.intelligence-inspector > summary');
    await activate('.decision-history > summary');
    await activate(inspector + ' > summary');
    await until(() => el(inspector + ' .routine-stage'), 'routine in the inspector');
    check(el(inspector).innerText.includes(chosen.displayName) &&
        el(inspector + ' .decision-draw').innerText === percent(trace.randomDraw), 'Inspector lost the actual draw');
    await activate('.intelligence-inspector > summary');
    await activate('.journey-expand');
    await until(() => el(node), 'routine graph card');
    checkForecast('.choice-snapshot');
    const card = el(node);
    check(card.dataset.type === 'RoutineChoice' && card.querySelector('.journey-verb').innerText === record.trigger.rule &&
        card.querySelector('.journey-place').innerText === chosen.displayName &&
        card.querySelector('.journey-chance > b').innerText === percent(chosen.probability) &&
        !card.innerText.includes('No activity draw') && !card.querySelector('[data-link=replacement]'),
        'Routine card mislabeled the winning option or a plan interruption');

    await activate(step);
    const detail = '.journey-detail';
    await until(() => el(detail + ' .routine-stage') && el('.journey-resume'), 'pinned routine evidence');
    const stages = all(detail + ' .decision-stage');
    const first = stages[0];
    check(stages.length === 5 && stages.every(s => s.querySelector('.decision-help-button')) &&
        first.innerText.includes(record.trigger.eligibility) && first.innerText.includes(record.trigger.explanation) &&
        !first.querySelector('.eligibility-charts, .eligibility-settings') && !first.innerText.includes('unavailable'),
        'Missing routine constraints or invented eligibility samples');
    const options = all(detail + ' .routine-options > div');
    check(options.length === trace.candidateCount && options.every((option, i) =>
        option.querySelector('dt').innerText === trace.candidates[i].displayName &&
        option.querySelector('dd').innerText === trace.candidates[i].reason), 'Possible outcomes differ from the record');
    const info = detail + ' .routine-stage .decision-help-button';
    await activate(info);
    const panel = document.getElementById(el(info).getAttribute('aria-controls'));
    await until(() => panel.checkVisibility(), 'routine help');
    check(panel.innerText.includes(record.trigger.rule) && !panel.innerText.includes('No activity passed'),
        'Step 1 help treated a routine as a failed trip');
    await window.__journeyKey('Escape');
    await until(() => !panel.checkVisibility(), 'dismissed routine help');
    check(stages[1].innerText.includes('Utility (' + chosen.displayName + ')') &&
        stages[2].innerText.includes(String(trace.temperature)) &&
        stages[3].innerText.includes('Probability (' + chosen.displayName + ')') &&
        stages[3].innerText.includes(percent(chosen.probability)) &&
        el(detail + ' .decision-draw').innerText === percent(trace.randomDraw), 'Five-step explanation lost recorded inputs');
    const compare = el(detail + ' select');
    const rival = trace.candidates.findLast(c => c !== chosen);
    compare.value = rival.affordanceId;
    compare.dispatchEvent(new Event('change', {bubbles: true}));
    await until(() => stages[1].querySelector('thead').innerText.includes(rival.displayName), 'updated routine comparison');
    const utility = stages[1].querySelector('tfoot td').textContent;
    check(stages[3].querySelector('.weight-inputs dd').textContent === `${utility} (${chosen.displayName})`,
        'The weight must use the chosen option and its Step 2 utility after changing the comparison');

    const rows = all(detail + ' .ranked-draw tbody tr');
    const bands = all(detail + ' .draw-band');
    const track = el(detail + ' .draw-track').getBoundingClientRect();
    check(rows.length === trace.candidateCount && bands.length === rows.length, 'Missing routine outcome or draw range');
    let start = 0;
    for (const [i, candidate] of trace.candidates.entries()) {
        const box = bands[i].getBoundingClientRect();
        check(rows[i].innerText.includes(candidate.displayName) && rows[i].cells[3].innerText === percent(candidate.probability) &&
            rows[i].matches('.chosen-weight') === (candidate === chosen) &&
            bands[i].matches('.draw-winner') === (candidate === chosen) &&
            Math.abs(box.left - track.left - start * track.width) < 1 &&
            Math.abs(box.width - candidate.probability * track.width) < 1, 'Probability range mismatch for ' + candidate.displayName);
        start += candidate.probability;
    }
    const pointer = el(detail + ' .draw-pointer');
    if (!matchMedia('(prefers-reduced-motion: reduce)').matches) {
        check(pointer.getAnimations().some(a => a.effect.getTiming().iterations === Infinity), 'Missing routine replay');
        await activate(detail + ' .draw-motion-toggle');
        await until(() => !pointer.getAnimations().length, 'paused pointer');
    }
    const held = pointer.getBoundingClientRect();
    check(Math.abs(held.left + held.width / 2 - track.left - trace.randomDraw * track.width) < 1,
        'Pointer did not land on the recorded draw');
    // The connecting arrow intentionally extends outside the card. Check its content separately.
    for (const block of [el('.story-card'), card.querySelector('.journey-step'),
        card.querySelector('.journey-calculation'), card.querySelector('.journey-status'), ...stages])
        check(block.scrollWidth <= block.clientWidth + 1,
            block.className + ' overflow ' + block.scrollWidth + '/' + block.clientWidth);
    check(!el('.journey-forecast') && !el(detail + ' .decision-commitment'), 'Pinned choice took credit for the live plan');

    // Keep the real scores, place the instant choice just after an existing plan, then refresh.
    // The same check also covers a pending plan that is no longer the newest record.
    if (owner) {
        const id = Math.max(record.decisionId, active.decisionId + 1);
        const after = {...record, decisionId:id, routineDraw:{trace:{...trace, decisionId:id}}};
        fixture = {id: report.id, history: [after, active]};
        try {
            await activate('.journey-resume');
            await until(() => el('.forecast-plan') && el('[data-link=continuing]'), 'ongoing plan after a routine');
            checkForecast('.choice-snapshot');
            check(!el('.journey-end') && !el('[data-link=replacement]') &&
                el('.forecast-plan').innerText.includes(el('[data-link=continuing] span').innerText),
                'A routine ended the active commitment');
        } finally { fixture = null; owner.inspect = inspect; }
    }
    return {resident:report.id, routine:record.trigger.rule, selected:chosen.displayName, options:rows.length, width:innerWidth};
}
