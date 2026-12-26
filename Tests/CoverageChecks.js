// Exercise the same snapshot and resident drill-down on the local and worker hosts.
export async function runCoverageChecks() {
    const el = selector => document.querySelector(selector);
    const all = selector => [...document.querySelectorAll(selector)];
    const check = (ok, why) => { if (!ok) throw new Error(why); };
    async function until(test, why) {
        const limit = performance.now() + 12000;
        while (!test()) {
            check(performance.now() < limit, why);
            await new Promise(r => setTimeout(r, 40));
        }
    }
    const set = (selector, value, event) => {
        const input = el(selector);
        input.value = value;
        input.dispatchEvent(new Event(event, { bubbles: true }));
    };
    const modal = () => el('#coverage-dialog[open]');
    const rows = () => all('.coverage-rows button');
    const counts = () => all('.coverage-totals strong').map(n => Number(n.textContent));
    const open = async () => {
        el('.society-controls').open = true;
        el('#decision-coverage').click();
        await until(() => modal() && el('.coverage-time'), 'Missing decision coverage');
        check(modal().scrollWidth <= modal().clientWidth + 1 && modal().matches(':modal'), 'Dialog overflowing or non-modal');
    };
    el('[aria-label="Dismiss memory notice"]')?.click();
    if (!maplewood.agents().paused) el('[aria-label="Pause or resume simulation"]').click();
    await until(() => maplewood.agents().paused, 'Could not pause');
    await open();
    const [choices, none] = counts();
    const rules = Number(el('.coverage-tools option[value=rules]').textContent.match(/\d+/)[0]);
    check(choices > 0 && choices + none === 240 && rules <= none && rows().length === 240, 'Wrong initial counts');
    el('.coverage-totals button:last-child').click();
    await until(() => rows().length === none, 'Missing residents without choices');
    set('.coverage-tools select', 'rules', 'change');
    await until(() => rows().length === rules, 'Wrong rule-only list');
    set('.coverage-tools select', 'all', 'change');
    await until(() => rows().length === 240, 'Missing unfiltered residents');
    const row = rows().find(button => /[1-9]\d* routine/.test(button.textContent));
    const name = row.querySelector('strong').innerText;
    const id = row.dataset.person;
    set('.coverage-tools input', name, 'input');
    await until(() => rows().length && rows().every(b => b.innerText.includes(name)), 'Name filter failed');
    el('#coverage-dialog header button').click();
    await until(() => !el('#coverage-dialog header button').disabled, 'Refresh failed');
    check(counts()[0] === choices && rows()[0].innerText.includes(name), 'Inspecting coverage changed decisions or cleared filters');
    el('.coverage-rows [data-person="' + id + '"]').click();
    await until(() => !modal() && el('.story-card h2')?.innerText.includes(name) && el('.journey-step'), 'Could not inspect resident decisions');
    el('.story-close').click();
    await until(() => !el('.story-card'), 'Could not close story');
    if (el('.control-panel.collapsed')) el('.icon-button').click();
    await until(() => el('#decision-coverage'), 'Could not reopen controls');
    await open();
    el('#coverage-dialog header button:last-child').click();
    await until(() => !modal(), 'Close failed');
    await open();
    await window.__journeyKey('Escape');
    await until(() => !modal(), 'Escape failed');
    await open();
    check(rows().length === 240, 'Dialog did not reopen after Escape');
    el('#coverage-dialog header button:last-child').click();
    await until(() => !modal(), 'Close after Escape failed');
    check(maplewood.agents().paused, 'Coverage changed playback');
    return { width: innerWidth, choices, none, rules, inspected: name };
}
