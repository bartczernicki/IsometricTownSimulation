// Runs against the isolated site served by BrowserChecks.cs. No fixture is included in a published town.
export async function runJourneyGraphChecks() {
    const el = selector => document.querySelector(selector);
    const all = selector => [...document.querySelectorAll(selector)];
    const text = selector => el(selector)?.textContent ?? '';
    const check = (condition, message) => { if (!condition) throw new Error(message); };
    const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
    async function until(test, message) {
        const limit = performance.now() + 12000;
        while (!test()) {
            check(performance.now() < limit, message + ' ' + text('.journey-message'));
            await delay(35);
        }
    }
    const state = () => window.__renderState();
    const activate = async selector => {
        await until(() => el(selector), 'Missing ' + selector);
        if (window.__journeyTap) await window.__journeyTap(selector);
        else {
            el(selector).focus();
            await window.__journeyKey('Enter');
        }
    };
    const pick = id => {
        const menu = el('.journey-history');
        menu.value = id;
        menu.dispatchEvent(new Event('change', { bubbles: true }));
    };
    const selected = id => text('.journey-detail h3').includes('#' + id + ' ');
    const graph = () => text('.journey-graph');
    const steps = () => all('.journey-step').map(b => +b.dataset.step);
    const close = async () => {
        await activate('.journey-close');
        await until(() => !el('.choice-snapshot'), 'Panel stayed open');
    };

    // Both sizes follow the active commitment until a historical plan is selected.
    if (!state().ownerWorker) {
        // The local fallback announces itself in a dismissible notice over the story area.
        await activate('[aria-label="Dismiss memory notice"]');
        await until(() => !el('.memory-notice'), 'Local processing notice stayed open');
    }
    if (!el('.speed button')) el('.icon-button').click();
    await until(() => el('.speed button'), 'No pace controls');
    el('.speed button:last-child').click();
    await until(() => state().snapshot.speed === 4 && state().snapshot.elapsed > 5, 'Clock did not reach 4×');
    const owner = window.__journeyOwner();
    let calls = 0, fixture, pending, fail = false;
    if (owner) {
        const inspect = owner.inspect;
        owner.inspect = async (id, detailed, graph) => {
            if (!detailed) return inspect(id, false, graph);
            calls++;
            if (fail) throw new Error('Simulated refresh failure');
            if (pending) await pending;
            const result = await inspect(id, true, graph);
            if (fixture && id === 'person-' + fixture.residentId) {
                result.decisionHistory = fixture.history;
                result.forecast = fixture.forecast ?? null;
            }
            return result;
        };
    }
    maplewood.select('person-17');
    await until(() => el('.journey-mini .journey-step') && el('.journey-forecast'), 'No live compact graph');
    const card = el('.story-card');
    check(el('.journey-mini .decision-priority') && !el('.decision-preview'), 'Compact graph must include priority and replace live choices');
    check(card.scrollWidth <= card.clientWidth + 1, 'Compact journey overflows the story');
    await activate('.journey-expand');
    await until(() => el('.journey-detail') && el('.journey-forecast'), 'No live expanded graph');
    const time = state().snapshot.elapsed, first = calls;
    await until(() => state().snapshot.elapsed >= time + 3 && (!owner || calls > first), 'Expanded graph stopped refreshing');
    await close();

    if (owner) {
        const getFixture = name => fetch('/fixtures/' + name + '.json').then(r => r.json());
        const mary = await getFixture('MaryHarris');
        const arthur = await getFixture('ArthurClark');
        const active = {...mary.history[0], interruptedDecisionId:null, outcome:0, outcomeTime:null, outcomeReason:null};
        const forecast = {
            decisionId: active.decisionId, explanation:'Estimates after this activity, if free to choose.',
            candidates:[.4,.3,.15,.1,.05].map((probability,i) => ({
                probability, affordanceId:'test-'+i, displayName:'Place '+i, activity:'read'
            }))
        };
        fixture = {...mary, history:[active], forecast};
        await activate('.journey-expand');
        await until(() => selected(1294) && el('.journey-forecast'), 'Single-plan graph unavailable');
        check(steps().join() === '1294' && all('.forecast-options li').length === 3 &&
            text('.forecast-more summary').includes('15.00%') && text('.forecast-options').includes('40.00%'),
            'Forecast must preserve probabilities and group the remainder');
        await activate('.forecast-more summary');
        await until(() => all('.forecast-option').filter(e => e.checkVisibility()).length === 5, 'Remaining destinations missing');
        const next = {...active, decisionId:2000, simulationTime:420, destination:'Place 0', destinationId:'test-0', probabilisticTrace:null, decisionType:3};
        fixture = {...mary, history:[next, {...mary.history[0], interruptedDecisionId:null}],
            forecast:{...forecast, decisionId:2000, candidates:forecast.candidates.slice(1).map(c=>({...c, probability:c.probability/.6}))}};
        await until(() => selected(2000) && el('[data-after="2000"]'), 'New decision did not advance the live graph');
        check(steps().join() === '1294,2000' && el('[data-link="later"]') && !el('[data-link="replacement"]') &&
            !el('[data-option="test-0"]'), 'Ordinary next step was mistaken for a replacement or retained a stale forecast');
        await activate('[data-step="1294"]');
        await until(() => selected(1294) && el('.journey-resume') && !el('.journey-forecast'), 'Older plan must be pinned without a future estimate');
        fixture = mary;
        const pinnedTime = state().snapshot.elapsed;
        await until(() => state().snapshot.elapsed > pinnedTime + 5, 'Town stopped while reading history');
        check(steps().join() === '1294,2000' && selected(1294), 'Reading a historical decision lost the selection');
        await activate('.journey-resume');
        await until(() => selected(1294) && el('[data-link="replacement"]'), 'Failed to return to live');
        await until(() => steps().join() === '1149,1214,1294', 'Wrong links');
        const panel = el('.story-card');
        check(panel.scrollWidth <= panel.clientWidth + 1, 'Journey overflows the story');
        const boxes = all('.journey-step').map(e => e.getBoundingClientRect());
        check(innerWidth >= 900 ? boxes[1].left > boxes[0].right : boxes[1].top > boxes[0].bottom, 'Wrong layout');
        const evidence = ['29.75%', '57.13%', '1.49%', '43.34%', '52.33%', '4.29%', '91.46%', '65.8', '13.12%', '4.33%', '4.25%'];
        check(evidence.every(v => graph().includes(v)), 'Missing evidence in Mary’s path');
        if (!window.__journeyTap) {
            el('.journey-history').focus();
            await window.__journeyKey('Tab');
            check(document.activeElement === el('.journey-step'), 'Tab skipped first choice');
        }
        for (const id of [1214, 1149]) {
            const selector = '[data-step="' + id + '"]';
            await activate(selector);
            await until(() => selected(id), 'Selection did not change');
            check(steps().length === 3 && el(selector).getAttribute('aria-pressed') === 'true', 'Selection lost');
            if (!window.__journeyTap) check(el(selector) === document.activeElement, 'Focus lost');
        }
        check(['0.28%','30.03%','8.51%'].every(v => text('.journey-detail').includes(v)), 'Wrong recorded interval');
        const select = el('.journey-detail select');
        select.selectedIndex = 1;
        select.dispatchEvent(new Event('change', {bubbles:true}));
        await activate('.journey-rival');
        await until(() => select.value === 'market', 'Rival selection failed');
        check(selected(1149), 'Comparison changed decision');
        fail = true;
        await activate('.journey-refresh');
        await until(() => text('.journey-message').includes('failed'), 'No refresh error');
        check(selected(1149), 'Refresh error discarded selection');
        fail = false;
        await activate('.journey-refresh');
        await until(() => !text('.journey-message') && selected(1149), 'Selection lost on refresh');
        fixture = {...mary, history: mary.history.slice(0, 2)};
        await activate('.journey-refresh');
        await until(() => selected(1294) && text('.journey-message').includes('newest'), 'Expiry not explained');
        check(text('.choice-snapshot').includes('Earlier decision unavailable.'), 'Earlier history not marked');
        fixture = {...mary, history: [{ ...mary.history[0], interruptedDecisionId: null, decisionId: 2000 }, ...mary.history]};
        await activate('.journey-refresh');
        await until(() => el('.journey-history').options.length === 4, 'New history missing');
        pick(2000);
        await until(() => selected(2000) && el('.journey-graph'), 'Standalone jumped to another plan');
        check(el('[data-link="later"]'), 'Missing ordinary transition');
        await activate('.journey-resume');

        // Exercise the full window with adjacent rule changes at known times.
        const rule = arthur.history[0];
        const history = Array.from({length:16}, (_, i) => ({
            ...rule, residentId:17, decisionId:100+i, interruptedDecisionId:i ? 99+i : null,
            simulationTime:i, outcomeTime:i+1, outcome:i === 15 ? 1 : 2
        })).reverse();
        fixture = {...mary, history};
        await activate('.journey-refresh');
        await until(() => selected(115), 'Long chain missing');
        pick(115);
        await until(() => el('.journey-resume'), 'Latest decision did not pin');
        const requests = calls;
        const visited = new Set(steps());
        for (const direction of ['earlier', 'later']) {
            const button = '.journey-' + direction;
            for (let page = 0; el(button).getAttribute('aria-disabled') !== 'true'; page++) {
                check(page < 8, 'Paging loop');
                const before = steps().join();
                await activate(button);
                await until(() => steps().join() !== before, 'Page unchanged');
                check(steps().length <= 3, 'Too many steps per page');
                steps().forEach(id => visited.add(id));
            }
        }
        check(visited.size === 16 && calls === requests, 'Long chain lost steps or requested more history');
        await close();

        let release;
        pending = new Promise(resolve => { release = resolve; });
        el('.why-choice').click();
        await until(() => el('.journey-refresh')?.disabled, 'Expected loading indicator');
        await close();
        release();
        pending = null;
        await delay(250);
        check(!el('.choice-snapshot'), 'Late inspection reopened the panel');

        pending = new Promise(resolve => { release = resolve; });
        el('.journey-expand').click();
        await until(() => el('.journey-refresh')?.disabled, 'Missing pending switch');
        fixture = arthur;
        maplewood.select('person-168');
        await until(() => !el('.choice-snapshot') && el('.journey-expand') && text('.story-card h2').includes('Arthur'), 'Resident not cleared');
        pending = null;
        await activate('.journey-expand');
        await until(() => selected(521), 'Arthur missing');
        release();
        await delay(250);
        check(steps().join() === '326,454,521' && selected(521), 'Late reply replaced Arthur');
        const ruleCard = el('[data-step="521"]');
        check(ruleCard.textContent.includes('68.35%') && ruleCard.textContent.includes('68%') &&
            !ruleCard.querySelector('.journey-bar') && !el('.journey-detail .decision-draw'), 'Food rule shown as a draw');
    } else {
        maplewood.select('person-168');
        await until(() => text('.story-card h2').includes('Arthur') && el('.journey-expand'), 'Switch to Arthur failed');
        await activate('.journey-expand');
        await until(() => el('.journey-history'), 'No local history');
    }

    // A seed change destroys both views, even when the old panel is open.
    if (!el('#seed')) el('.icon-button').click();
    await until(() => el('#seed'), 'Missing seed setting');
    const old = state();
    el('#seed').value = '2046';
    el('#seed').dispatchEvent(new Event('change', { bubbles: true }));
    await until(() => state() !== old && !state().suspended && !el('.scene-loading'), 'Seed switch did not complete');
    check(!el('.choice-snapshot') && !el('.story-card'), 'Seed switch retained a stale journey');
    return { worker: !!owner, width:innerWidth, fourTimes:true, referenceCases:!!owner, requests:calls };
}
