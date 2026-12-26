// Checks real records from a complete simulated day, including a native → browser save transfer.
// Generate the local fixture with --routines 1 --memory-output Tests/bin/routine-day.json.
export async function runRoutineDayChecks() {
    const owner = window.__journeyOwner();
    const el = selector => document.querySelector(selector);
    const all = selector => [...document.querySelectorAll(selector)];
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    async function until(test, reason) {
        const deadline = performance.now() + 12000;
        while (!test()) {
            check(performance.now() < deadline, reason);
            await new Promise(resolve => setTimeout(resolve, 30));
        }
    }
    if (!maplewood.agents().paused) el('[aria-label="Pause or resume simulation"]').click();
    await until(() => maplewood.agents().paused, 'Could not pause');
    const response = await fetch('/fixtures/routine-day.json');
    check(response.ok, 'Run --routines 1 --memory-output Tests/bin/routine-day.json first');
    const data = await response.text();
    await owner.importMemory(data);
    const coverage = await owner.coverage();
    check(coverage.residents.length === 240 && !coverage.partial, 'Coverage lost on import');
    const expected = new Set(['Morning at home', 'Evening at home', 'Work attendance', 'Work break',
        'School attendance', 'After school', 'Lunch invitation', 'Dinner invitation', 'Garden invitation', 'On call']);
    const records = new Map();
    let graphs = 0, decisions = 0, samples = 0;
    for (const row of coverage.residents) {
        const report = await owner.inspect('person-' + row.id, true, true);
        const history = report.decisionHistory;
        const count = row.freeDraws + row.routines + row.rules + row.social + row.waits;
        check(history.length === Math.min(count, 16), 'Incomplete retained history for ' + row.name);
        graphs++;
        decisions += history.length;
        for (const entry of history) {
            const trace = entry.routineDraw?.trace ?? entry.probabilisticTrace;
            if (!trace) continue;
            samples++;
            const selected = trace.candidates.find(c => c.affordanceId === trace.selectedAffordanceId);
            check(selected && trace.randomDraw >= trace.intervalStart && trace.randomDraw <= trace.intervalEnd &&
                Math.abs(trace.intervalEnd - trace.intervalStart - selected.probability) < 1e-12, 'Bad range on #' + entry.decisionId);
            if (!entry.routineDraw) continue;
            if (!records.has(entry.trigger.rule)) records.set(entry.trigger.rule, entry);
            expected.delete(entry.trigger.rule);
        }
    }
    check(!expected.size, 'Missing routine examples ' + [...expected].join(', '));
    const percent = n => (100 * n).toFixed(2) + '%';
    for (const [name, entry] of records) {
        const id = entry.decisionId;
        const trace = entry.routineDraw.trace;
        const selected = trace.candidates[trace.drawRank - 1];
        const node = '.journey-node[data-decision-id="' + id + '"]';
        const step = node + ' .journey-step';
        maplewood.select('person-' + entry.residentId);
        await until(() => el('.journey-expand'), 'No story for ' + name);
        el('.journey-expand').click();
        await until(() => el(step), 'No card for ' + name);
        el(step).click();
        await until(() => el(step)?.matches('[aria-pressed=true]') && el('.journey-detail .routine-stage'), 'Cannot select ' + name);
        const panel = el('.story-card');
        const evidence = el('.journey-detail');
        const ranges = all('.journey-detail .draw-band');
        check(evidence.querySelectorAll('.decision-stage').length === 5 &&
            evidence.innerText.includes(entry.trigger.eligibility) && evidence.innerText.includes(selected.displayName) &&
            evidence.querySelector('.decision-draw')?.innerText === percent(trace.randomDraw) &&
            ranges.length === trace.candidates.length && ranges[trace.drawRank - 1].matches('.draw-winner') &&
            evidence.querySelector('.chosen-weight')?.innerText.includes(percent(selected.probability)),
            'Displayed calculation differs from the recorded draw for ' + name);
        check(panel.scrollWidth <= panel.clientWidth + 1, 'Overflow for ' + name);
        el('.story-close').click();
        await until(() => !el('.story-card'), 'Cannot close ' + name);
    }
    const saved = await owner.exportMemory();
    await owner.importMemory(saved);
    const reloaded = await owner.coverage();
    check(JSON.stringify(reloaded.residents) === JSON.stringify(coverage.residents), 'Inspecting decisions changed counts');
    return {graphs, decisions, samples, categories:[...records.keys()], width:innerWidth};
}
