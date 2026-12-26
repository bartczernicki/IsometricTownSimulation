// Exercise the actual worker, including the lazy request and Blazor's round trip.
// Use a controlled earlier wait so this test never depends on a rare all-miss event.
export async function runEligibilityBrowserChecks() {
    const el = selector => document.querySelector(selector);
    const all = selector => [...document.querySelectorAll(selector)];
    const check = (value, reason) => { if (!value) throw new Error(reason); };
    const until = async (predicate, label) => {
        const end = performance.now() + 12000;
        while (!predicate()) {
            check(performance.now() < end, 'Timed out waiting for ' + label);
            await new Promise(resolve => setTimeout(resolve, 35));
        }
    };
    const activate = async selector => {
        await until(() => el(selector), selector);
        if (window.__journeyTap) await window.__journeyTap(selector);
        else {
            el(selector).focus();
            await window.__journeyKey('Enter');
        }
    };
    const owner = window.__journeyOwner();
    check(owner, 'Expected the life worker');
    el('.speed button:last-child').click();
    await until(() => maplewood.diagnostics().elapsed > 8, 'first decisions');
    el('[aria-label="Pause or resume simulation"]').click();
    await until(() => maplewood.agents().paused, 'pause');
    async function findDecision() {
        for (let id = 0; id < 120; id++) {
            const person = 'person-' + id;
            const report = await owner.inspect(person, false, true);
            for (const record of report.decisionHistory ?? []) {
                if (!record.hasEligibility || !record.probabilisticTrace || record.decisionId <= 1) continue;
                check(!record.eligibility, 'Compact update sent all Step 1 data');
                const trace = await owner.eligibility(id, record.decisionId);
                const winner = trace.options.find(o => o.id === record.destinationId);
                if (winner?.sample > 0 && winner.recallDraw != null && trace.options.some(o => o.failure))
                    return { person, id, record, trace, winner };
            }
        }
        throw new Error('No decision with two draws found');
    }
    const {person, id, record, trace, winner} = await findDecision();
    const inspect = owner.inspect, eligibility = owner.eligibility;
    const passedRule = 0, overlooked = 12, tooLate = 13; // EligibilityFailure wire values
    const prior = record.decisionId - 1;
    const wait = {decisionId:prior, decisionType:7, simulationTime:0, residentId:id, hasEligibility:true,
        trigger:{rule:'No activity passed',explanation:'Wait until next cycle.'},
        activity:'wait', outcome:1, outcomeTime:0, outcomeReason:'Wait until next cycle.'};
    owner.inspect = async (...args) => {
        const report = await inspect(...args);
        if (args[0] === person && args[1]) {
            report.decisionHistory = [report.decisionHistory.find(r => r.decisionId === record.decisionId), wait];
            report.forecast = null;
        }
        return report;
    };
    const missed = {id:'book',name:'Book shop',activity:'read',failure:overlooked,recallDraw:.93};
    const late = {id:'show',name:'Theatre',activity:'watch',failure:tooLate,nearby:true,mean:30,limit:32,
        constraint:2,normalDraw:1,sample:35.86};
    let calls = 0;
    owner.eligibility = async (resident, decision) => {
        check(resident === id, 'Requested a different resident');
        calls++;
        return decision === prior ? {...trace, options:[missed, late]} : eligibility(resident, decision);
    };
    maplewood.select(person);
    await until(() => el('.journey-mini .journey-step'), 'compact history');
    check(calls === 0, 'Compact history requested full eligibility data');
    await activate('.journey-expand');
    const stage = '.journey-detail .eligibility-stage';
    const chosen = stage + ' .eligibility-winner';
    await until(() => el(chosen), 'winner evidence');
    const summary = all(stage + ' dd').map(node => +node.innerText);
    const passed = trace.options.filter(o => !o.failure).length;
    check(summary.join() === [trace.options.length, trace.options.filter(o => [passedRule,overlooked,tooLate].includes(o.failure)).length,
        trace.options.filter(o => [passedRule,tooLate].includes(o.failure)).length,passed].join() &&
        passed === record.probabilisticTrace.candidateCount, 'Funnel counts differ from engine');
    const labels = all(chosen + ' [role=img]').map(node => node.getAttribute('aria-label'));
    check(labels.length === 2 && labels[0].includes((100 * winner.recallDraw).toFixed(2)) &&
        labels[1].includes(winner.sample.toFixed(2)) && el(chosen).innerText.includes(winner.name),
        'Charts should show the winning option and the recorded draws');
    const reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
    const toggle = stage + ' .draw-motion-toggle';
    // Seek the replay so the assertions are independent of the frame when the chart opened.
    function checkMarker(track, target, animate) {
        const marker = el(track + ' .eligibility-marker');
        check(!!marker === (target != null), 'Only recorded draws should have markers on ' + track);
        if (!marker) return;
        const bounds = el(track).getBoundingClientRect();
        const label = el(track + ' .draw-label');
        const labelBox = label.getBoundingClientRect();
        check(labelBox.left >= bounds.left - 1 && labelBox.right <= bounds.right + 1,
            'Draw label extends past the chart on ' + track);
        const position = () => {
            const box = marker.getBoundingClientRect();
            return (box.left + box.right) / 2 - bounds.left;
        };
        const landed = () => Math.abs(position() - bounds.width * target) < 1;
        const animations = [...marker.getAnimations(), ...label.getAnimations()];
        if (!animate) {
            check(!animations.length && landed() && +getComputedStyle(label).opacity === 1,
                'Expected a static marker and label at the saved draw on ' + track);
            return;
        }
        check(animations.length === 2 && animations.every(a => a.playState === 'running' &&
            a.effect.getTiming().iterations === Infinity && a.effect.getTiming().duration === 5500),
            'Expected the marker and label to repeat on ' + track);
        const times = animations.map(a => a.currentTime);
        const seek = phase => {
            for (const animation of animations) animation.currentTime = phase * animation.effect.getTiming().duration;
            return position();
        };
        try {
            for (const animation of animations) animation.pause();
            check(seek(.09) < 12 && seek(.20) > bounds.width - 12 && seek(.31) < 12 && +getComputedStyle(label).opacity < .1,
                'The pointer should bounce across ' + track);
            for (const phase of [.48, .95, 1.5]) {
                seek(phase);
                check(landed() && +getComputedStyle(label).opacity > .99,
                    'The pointer should settle on the recorded draw on ' + track);
            }
        } finally {
            animations.forEach((animation, i) => {
                animation.currentTime = times[i];
                animation.play();
            });
        }
    }
    function checkDraws(root, option, animate = !reduced) {
        checkMarker(root + ' .eligibility-bar', option.recallDraw, animate);
        const {mean, sample} = option;
        if (sample == null) return checkMarker(root + ' .eligibility-curve', null, animate);
        // The travel chart uses elapsed minutes within the displayed distribution.
        const sigma = Math.sqrt(Math.log1p(trace.travelVariation ** 2));
        const low = Math.min(sample * .95, mean * Math.exp(-3.25 * sigma - sigma * sigma / 2));
        const high = Math.max(sample * 1.05, mean * Math.exp(3.25 * sigma - sigma * sigma / 2));
        checkMarker(root + ' .eligibility-curve', (sample - low) / (high - low), animate);
    }
    checkDraws(chosen, winner);
    if (reduced) {
        check(!el(toggle)?.checkVisibility(), 'Reduced motion should hide the Step 1 animation control');
    } else {
        check(el(toggle)?.checkVisibility(), 'Missing Step 1 playback control');
        await activate(toggle);
        await until(() => all(chosen + ' .eligibility-marker').every(m => !m.getAnimations().length), 'pause both draws');
        checkDraws(chosen, winner, false);
        check(el('.journey-detail .decision-scale .draw-pointer').getAnimations().some(a => a.playState === 'running'),
            'Pausing Step 1 should leave Step 5 playing');
        await activate(toggle);
        await until(() => all(chosen + ' .eligibility-marker').every(m => m.getAnimations().length), 'resume both draws');
        checkDraws(chosen, winner);
    }
    for (const key of ['baseRecall','travelVariation']) {
        await activate(stage + ' [data-setting="' + key + '"]');
        await until(() => document.activeElement === el('#' + key) && el('.society-controls').open, 'focus on ' + key);
        await activate('.control-panel .decision-return');
        await until(() => !el('.control-panel .decision-return') && el(chosen), 'return to decision');
    }
    await activate(stage + ' .eligibility-others > summary');
    await until(() => all(stage + ' .eligibility-option').length === trace.options.length - 1, 'all other options');
    check(calls === 1, 'Unchanged details should use their recorded evidence');
    await activate('[data-step="' + prior + '"]');
    await until(() => el('.journey-detail .eligibility-wait'), 'wait explanation');
    check(all('.journey-detail .decision-stage').length === 1 && !el('.journey-detail .decision-scale'),
        'A wait should stop at Step 1');
    await activate(stage + ' .eligibility-others > summary');
    for (const result of ['Overlooked','TooLate']) {
        const option = stage + ' [data-result="' + result + '"]';
        await activate(option + ' > summary');
        await until(() => el(option + ' .eligibility-travel'), result);
        check(el(option).innerText.includes(result === 'Overlooked' ? 'Skipped' : 'Too late'), 'Missing reason for ' + result);
        checkDraws(option, result === 'Overlooked' ? missed : late);
    }
    await activate('[data-step="' + record.decisionId + '"]');
    await until(() => el(chosen), 'reopened recorded evidence');
    checkDraws(chosen, winner);
    if (!reduced) {
        await activate(toggle);
        await until(() => all(chosen + ' .eligibility-marker').every(m => !m.getAnimations().length), 'hold recorded results');
    }
    const results = all(chosen + ' .draw-label').map(node => node.textContent);
    check(results[0].includes((winner.recallDraw * 100).toFixed(2) + '%') &&
        results[1].includes(winner.sample.toFixed(2) + ' min'), 'Landing labels differ from the recorded draws');
    el(chosen).scrollIntoView({block:'center'});
    for (const node of all(stage + ', ' + stage + ' .eligibility-charts > div'))
        check(node.scrollWidth <= node.clientWidth + 1, 'Step 1 overflows the story card');
    check(labels.join() === all(chosen + ' [role=img]').map(n => n.getAttribute('aria-label')).join(),
        'Reopening the decision changed the draws');
    return {width:innerWidth, resident:id, decision:record.decisionId, summary, labels};
}
