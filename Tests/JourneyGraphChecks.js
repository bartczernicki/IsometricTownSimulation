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
    const graph = () => el('.journey-graph').innerText;
    const decisions = () => all('.journey-step').map(b => +b.dataset.step);
    const wide = innerWidth >= 900;
    const rect = selector => el(selector).getBoundingClientRect();
    const visible = id => {
        const box = rect(`[data-step="${id}"]`);
        const toolbar = rect('.choice-switch');
        const panel = rect('.story-card');
        return toolbar.top >= panel.top - 1 && box.bottom > toolbar.bottom && box.top < panel.bottom;
    };
    function checkPath(ids, forecast) {
        check(decisions().join() === ids.join(), 'Expected chronological decisions ' + ids);
        check(!el('.journey-earlier, .journey-later, .journey-next'), 'Paging controls are still present');
        const labels = all('.journey-meta strong');
        check(labels.length === ids.length && labels.every((label, i) => label.textContent.trim() === 'Decision ' + (i + 1)),
            'Only recorded decisions should be numbered');
        const cells = all('.journey-card, .journey-future').map(e => e.getBoundingClientRect());
        check(cells.length === ids.length + Number(forecast) && !!el('.journey-future') === forecast,
            'Unexpected forecast in history of length ' + ids.length);
        const turns = all('.journey-turn').filter(e => e.checkVisibility());
        check(turns.length === (wide ? Math.floor((cells.length - 1) / 3) : 0), 'Missing or extra row turns');
        for (let i = 1; i < cells.length; i++) {
            const a = cells[i - 1], b = cells[i];
            if (!wide || i % 3 === 0) {
                check(b.top >= a.bottom && b.left < a.right && b.right > a.left, 'Path should turn down at item ' + i);
                if (wide) {
                    const turn = turns[i / 3 - 1], bounds = turn.getBoundingClientRect();
                    check((i % 6 === 3 ? bounds.left >= a.right - 1 : bounds.right <= a.left + 1) &&
                        bounds.top <= a.bottom && bounds.bottom >= b.top, 'Turn crossed the cards or missed the next row');
                    check(getComputedStyle(turn, '::before').borderTopStyle === (i === ids.length ? 'dashed' : 'solid'),
                        'Only a turn to the forecast should be dashed');
                }
            } else {
                const reversed = Math.floor(i / 3) % 2;
                check(b.top < a.bottom && b.bottom > a.top && (reversed ? b.right < a.left : a.right < b.left),
                    'Wrong direction at item ' + (i + 1));
            }
        }
        const panel = el('.story-card');
        check(panel.scrollWidth <= panel.clientWidth + 1, 'Journey overflows the story');
        check(!el('.journey-graph button button, .journey-step .journey-calculation'),
            'Decision help must be separate from the button that selects the plan');
    }
    function checkDetail(index) {
        const cards = all('.journey-step');
        const columns = wide ? 3 : 1;
        const first = index - index % columns, next = first + columns;
        const detail = rect('.journey-detail');
        check(text('.journey-guide').includes(`Decision ${index + 1} of ${cards.length}`), 'Wrong decision counter');
        check(all('.journey-detail').length === 1 && cards[index].getAttribute('aria-pressed') === 'true',
            'Selected decision should have one explanation');
        check(cards.slice(first, next).every(c => c.closest('.journey-card').getBoundingClientRect().bottom <= detail.top + 1) &&
            (!cards[next] || detail.bottom <= all('.journey-meta')[next].getBoundingClientRect().top + 1),
            'Explanation should sit directly below the selected row');
        if (wide) check(detail.width > 1.5 * cards[index].getBoundingClientRect().width,
            'Explanation was confined to a single decision column');
    }
    const calculation = id => `.journey-node[data-decision-id="${id}"] .journey-calculation`;
    const help = (id, term) => `${calculation(id)} .decision-help-button[aria-label="Help: ${term}"]`;
    const chosen = trace => trace.candidates.find(c => c.affordanceId === trace.selectedAffordanceId);
    const percent = value => (value * 100).toFixed(2) + '%';
    const math = source => source.replaceAll('−', '-').replace(/\s/g, '');
    const temperatureStage = () => el('.journey-detail .decision-stage > .decision-temperature')?.parentElement;
    function checkStages() {
        const plan = el('.journey-detail h3').innerText.split(' · ').slice(1, -1).join(' · ');
        const trace = fixture.history.find(d => selected(d.decisionId)).probabilisticTrace;
        const expected = [
            [`1 · Gather Eligible Activities (${fixture.name})`, 'Eligible'],
            [`2 · Calculate Utility (${plan})`, `Utility (${plan}) = sum of all positive and negative points`],
            ['3 · Calculate Temperature (Town Configuration)', 'Temperature = 0.12 + (0.75 × Behavioral randomness)'],
            [`4 · Calculate Probability (${plan})`, `P(${plan} | Utility Scores, Temperature)`,
                `Weight (${plan}) = exp((utility − highest utility) ÷ temperature)`,
                'Total weight =', `Probability (${plan}) = weight ÷ total weight`],
            ['5 · Perform Random Draw (From all Calculated Probabilities)', 'Range end = range start + probability']
        ];
        const stages = all('.journey-detail .decision-stage');
        check(stages.length === expected.length, 'Expected five separate calculation steps');
        expected.forEach(([heading, ...formulas], i) => {
            const stage = stages[i];
            const visible = [...stage.querySelectorAll('.decision-formula')].filter(f => f.checkVisibility());
            const title = stage.querySelector('h4');
            check(title?.innerText.trim() === heading && title.scrollWidth <= title.clientWidth + 1 &&
                formulas.every(f => visible.some(v => math(v.innerText).includes(math(f)))),
                'Missing heading or visible formula for ' + heading);
            const button = stage.querySelector('.decision-help-button').getBoundingClientRect();
            const label = title.getBoundingClientRect();
            check(button.left >= label.right - 1 && button.right <= stage.getBoundingClientRect().right + 1 &&
                button.top < label.bottom && button.bottom > label.top, 'Help should stay beside ' + heading);
        });
        const condition = stages[3].querySelector(':scope > .decision-conditional');
        const scores = trace.candidateCount === 1 ? 'only eligible activity' : `all ${trace.candidateCount} eligible activities`;
        check(condition?.checkVisibility() && condition.scrollWidth <= condition.clientWidth + 1 &&
            ['The vertical bar | means given', scores, 'temperature of ' + trace.temperature, percent(chosen(trace).probability)]
                .every(value => condition.innerText.includes(value)),
            'Conditional probability should explain the bar and use the recorded inputs and result');
        const info = document.getElementById(el(help(trace.decisionId, 'Probability')).getAttribute('aria-controls'));
        check(info.querySelector('.decision-conditional')?.textContent === condition.textContent,
            'Probability help on the card should explain the same conditions as Step 4');
        check(!/\bchances?\b/i.test(el('.journey-detail').textContent), 'Use probability consistently in the explanation and help');
    }
    function checkTemperature(container, setting, temperature) {
        const source = container?.querySelector(':scope > .decision-temperature');
        check(source?.checkVisibility() && !/slider adds up|halfway/i.test(source.innerText) &&
            source.innerText.includes('Town’s Behavioral randomness configurable setting') &&
            math(source.innerText).includes(`0.12+(0.75×${setting})=${temperature}`) &&
            source.scrollWidth <= source.clientWidth + 1, 'Missing or incorrect temperature source for ' + temperature);
        const values = source.querySelectorAll('dd');
        const inputs = [...source.querySelectorAll('dt')].map((term, i) => term.innerText + ' ' + values[i].innerText);
        for (const [label, value] of [[/minimum/i, '0.12'], [/multiplier/i, '0.75'], [/behavioral randomness/i, setting]])
            check(inputs.some(row => label.test(row) && row.includes(value)), 'Unexplained temperature input ' + value);
        check(container.innerText.includes('highest-scoring option') &&
            source.querySelector('.configure-randomness')?.checkVisibility(), 'Missing explanation or link to the setting');
    }
    function checkExamples(panel, settings, recorded, temperature, probability) {
        const table = panel.querySelector('.decision-illustration');
        const rows = [...table.tBodies[0].rows];
        const marked = rows.filter(row => row.matches('.recorded-setting'));
        check(table.checkVisibility() && table.tHead.rows[0].cells[1].innerText === 'Temperature' &&
            rows.map(row => row.cells[0].firstChild.textContent.trim()).join() === settings.join(),
            'Temperature examples should include the recorded setting once in numeric order');
        check(marked.length === 1 && marked[0].cells[0].innerText.includes('Recorded') &&
            marked[0].cells[0].innerText.startsWith(recorded) && marked[0].cells[1].innerText === temperature &&
            marked[0].cells[2].innerText === probability, 'Wrong historical setting, temperature or probability highlighted');
        for (const label of table.querySelectorAll('thead th, .recorded-setting small')) {
            const range = document.createRange();
            range.selectNodeContents(label);
            check(range.getClientRects().length === 1 && label.scrollWidth <= label.clientWidth + 1,
                'Temperature table label should fit on one line: ' + label.innerText);
        }
    }
    async function checkRandomnessLink(selector, fromHelp) {
        const comparison = el('.journey-detail select')?.value;
        await activate(selector);
        await until(() => el('.control-panel .society-controls')?.open &&
            document.activeElement === el('#randomness'), 'Randomness link failed to open and focus the slider');
        const slider = el('#randomness'), box = slider.getBoundingClientRect();
        check(slider.valueAsNumber === (fromHelp ? .5 : .55) && document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2) === slider,
            'The live slider should be unobstructed and unchanged');
        // Change the live setting once, then restore it on the second visit.
        await window.__journeyKey(fromHelp ? 'ArrowRight' : 'ArrowLeft');
        await until(() => slider.valueAsNumber === (fromHelp ? .55 : .5), 'Could not update the randomness setting');
        if (fromHelp) await activate('.control-panel .decision-return');
        else await window.__journeyKey('Escape');
        await until(() => !el('.control-panel .decision-return')?.checkVisibility() && selected(1149) &&
            el('.journey-detail select')?.value === comparison && el('.journey-resume'),
            'Returning from settings lost the pinned decision or comparison');
        checkTemperature(temperatureStage(), '0.50', '0.495');
    }
    function checkCards(history) {
        for (const {decisionId: id, probabilisticTrace: trace} of history) {
            const block = el(calculation(id));
            if (!trace) {
                check(!block, 'A rule was given invented utility on decision ' + id);
                continue;
            }
            const candidate = chosen(trace);
            check(block?.checkVisibility() && block.scrollWidth <= block.clientWidth + 1,
                'Missing or overflowing score on decision ' + id);
            const values = [...block.querySelectorAll('.journey-factor > b')].map(b => math(b.innerText));
            for (const value of Object.values(candidate.utilityBreakdown)) {
                const term = (value > 0 ? '+' : '') + value.toFixed(3);
                check(values.includes(term), 'Missing signed contribution ' + term + ' on decision ' + id);
            }
            check(math(text(calculation(id) + ' .journey-total-utility')) === candidate.utility.toFixed(3),
                'The card shows the wrong total for decision ' + id);
            const range = percent(trace.intervalStart) + '–' + percent(trace.intervalEnd);
            check([String(trace.temperature), percent(candidate.probability), range, percent(trace.randomDraw)]
                .every(value => values.includes(value)), 'Incorrect sampling numbers on decision ' + id);
            for (const term of ['Utility', 'Temperature', 'Travel cost', 'Probability', 'Random draw'])
                check(el(help(id, term))?.checkVisibility(), 'Missing ' + term + ' help on decision ' + id);
        }
    }
    // Seek the CSS loop so geometry checks don't depend on the frame when the panel opened.
    function checkPointer(scale, track, trace, testMotion) {
        const pointer = scale.querySelector('.draw-pointer');
        const label = scale.querySelector('.draw-label');
        const animations = [...pointer.getAnimations(), ...label.getAnimations()];
        const saved = animations.map(a => ({time: a.currentTime, running: a.playState === 'running'}));
        function positionAt(phase) {
            for (const a of animations) a.currentTime = a.effect.getTiming().duration * phase;
            const bounds = pointer.getBoundingClientRect();
            return (bounds.left + bounds.right) / 2 - track.left;
        }
        const target = trace.randomDraw * track.width;
        try {
            for (const a of animations) a.pause();
            if (testMotion && matchMedia('(prefers-reduced-motion: reduce)').matches) {
                check(!animations.length && !scale.closest('.decision-stage').querySelector('.draw-motion-toggle')?.checkVisibility(),
                    'Reduced motion should show a static draw without playback controls');
            } else if (testMotion) {
                check(animations.length && animations.every((a,i) => saved[i].running && a.effect.getTiming().iterations === Infinity),
                    'The draw should automatically repeat');
                check(positionAt(.09) < .06 * track.width && positionAt(.20) > .94 * track.width &&
                    +getComputedStyle(label).opacity < .1 && positionAt(.31) < .06 * track.width,
                    'The pointer should bounce across the bar before revealing the result');
                check(Math.abs(positionAt(.48) - target) < 1, 'The pointer should land on the recorded draw');
            }
            check(Math.abs(positionAt(.75) - target) < 1 && +getComputedStyle(label).opacity > .99 &&
                label.innerText.includes(percent(trace.randomDraw)) && label.getBoundingClientRect().left >= track.left - 1 &&
                label.getBoundingClientRect().right <= track.right + 1, 'Draw label or pointer is misplaced at rest');
        } finally {
            animations.forEach((a,i) => {
                a.currentTime = saved[i].time;
                if (saved[i].running) a.play();
            });
        }
    }
    function checkDraw(trace, testMotion = false) {
        const root = el('.journey-detail');
        const scale = root.querySelector('.decision-scale');
        const track = scale.querySelector('.draw-track').getBoundingClientRect();
        checkPointer(scale, track, trace, testMotion);
        const bands = [...scale.querySelectorAll('.draw-band')];
        const table = root.querySelector('.draw-key, .ranked-draw');
        const key = table ? [...table.tBodies[0].rows] : [];
        const winner = scale.querySelector('.draw-winner').getBoundingClientRect();
        const x = track.left + trace.randomDraw * track.width;
        check(winner.left <= x + 1 && winner.right >= x - 1, 'The draw must be inside the winning segment');
        const ticks = [...scale.querySelectorAll('.draw-axis span')].filter(t => t.checkVisibility());
        const labels = ticks.map(t => {
            const range = document.createRange();
            range.selectNodeContents(t);
            return range.getBoundingClientRect();
        });
        check((trace.drawRank ? ticks.length >= 2 : ticks.length === 5) &&
            labels.every((r,i) => r.height < 28 && (!i || r.left >= labels[i-1].right)),
            'Draw scale labels should fit on one line without overlapping');
        check(Math.abs(winner.left - track.left - trace.intervalStart * track.width) < 1 &&
            Math.abs(winner.right - track.left - trace.intervalEnd * track.width) < 1,
            'The winning segment must match the recorded bounds');
        if (trace.candidateCount === 1 && !trace.drawRank) {
            check(bands.length === 1 && !table, 'A lone option must fill the bar');
            return;
        }
        check(key.length === bands.length && key.some(row => row.matches('.draw-winner') &&
            row.innerText.includes(chosen(trace).displayName)), 'The draw key must identify the winner');
        check(table.scrollWidth <= root.clientWidth + 1, 'Draw key overflow');
        if (trace.drawRank) {
            check(table.matches('.ranked-draw') && root.querySelectorAll('.decision-weights').length === 1,
                'Ranked decisions need one table for scores, probabilities and ranges');
            let start = 0;
            for (const [i,c] of trace.candidates.entries()) {
                const end = start + c.probability;
                const row = key[i], band = bands[i], rect = band.getBoundingClientRect();
                check(row.innerText.includes(c.displayName) && row.cells[3].innerText === percent(c.probability) &&
                    row.cells[4].innerText === percent(start) + '–' + percent(end) &&
                    row.querySelector('.draw-option b').style.background === band.style.background &&
                    Math.abs(rect.left - track.left - start * track.width) < 1 &&
                    Math.abs(rect.width - c.probability * track.width) < 1,
                    'The bar and table disagree for ' + c.displayName);
                start = end;
            }
            check(key[trace.drawRank - 1].matches('.chosen-weight') && bands[trace.drawRank - 1].matches('.draw-winner'),
                'The highlighted row and segment should match the winner’s rank');
            return;
        }
        check(root.innerText.includes('Earlier decision.') && root.innerText.includes('destination ID order'),
            'Historical draws should explain their original order');
        if (trace.candidateCount > trace.candidates.length) {
            check(bands.length === 3 && key[0].innerText.includes('Other options before') &&
                key[2].innerText.includes('Other options after'), 'Omitted choices were assigned invented positions');
            return;
        }
        const ordered = [...trace.candidates].sort((a,b) => a.affordanceId < b.affordanceId ? -1 : 1);
        let start = 0;
        check(bands.length === ordered.length, 'Missing segments in the full draw');
        ordered.forEach((c,i) => {
            const rect = bands[i].getBoundingClientRect();
            check(Math.abs(rect.left - track.left - start * track.width) < 1 &&
                Math.abs(rect.width - c.probability * track.width) < 1 && key[i].innerText.includes(c.displayName) &&
                key[i].querySelector('.draw-option b').style.background === bands[i].style.background,
                'Incorrect range, draw order or color for ' + c.displayName);
            start += c.probability;
        });
        const leader = trace.candidates[0];
        if (leader.probability > chosen(trace).probability) {
            const reason = root.querySelector('.decision-draw-description').innerText;
            check(reason.includes(leader.displayName) && reason.includes(percent(leader.probability)),
                'The explanation must account for the highest probability even when another option wins');
        }
    }
    function checkEvidence(trace) {
        const id = trace.decisionId, candidate = chosen(trace);
        check(selected(id), 'Wrong decision selected for the explanation');
        checkStages();
        checkDraw(trace);
        const terms = Object.values(candidate.utilityBreakdown).map((value, i) =>
            (value > 0 && i > 0 ? '+' : '') + value.toFixed(4));
        const equation = math(text('.journey-detail .decision-equation'));
        check(equation.includes(terms.join('')) && equation.includes(candidate.utility.toFixed(4)),
            'Recorded factors or total missing from the signed equation on decision ' + id);
        const best = Math.max(...trace.candidates.map(c => c.utility));
        const leader = trace.candidates.find(c => c.utility === best);
        const inputs = el('.journey-detail .weight-inputs');
        check(inputs?.checkVisibility() && math(inputs.innerText).includes(
            math(`Utility ${candidate.utility.toFixed(4)} (${candidate.displayName}) Highest utility ${best.toFixed(4)} (${leader.displayName}) Temperature ${trace.temperature}`)),
            'The weight must identify the selected score, highest-scoring option and recorded temperature');
        if (id === 1214) {
            const range = '0.00342%+1.49%+0.09%+0.18%+0.11%≈1.87%';
            const stage = el('.journey-detail .decision-scale').closest('.decision-stage');
            const detail = document.getElementById(el(help(id, 'Random draw')).getAttribute('aria-controls'));
            check(math(stage.querySelector(':scope > .decision-formula').innerText).includes(range) &&
                math(detail.textContent).includes(range) && stage.querySelector('.draw-key').innerText.includes('<0.01%'),
                'Tiny probabilities need numeric terms in equations and concise bounds in tables');
        }
        checkTemperature(temperatureStage(), '0.50', '0.495');
        const weight = c => Math.exp((c.utility - best) / trace.temperature);
        const sum = trace.candidates.reduce((total, c) => total + weight(c), 0) / (1 - trace.otherProbability);
        const formula = math(text('.journey-detail .decision-softmax'));
        check([candidate.utility.toFixed(4), best.toFixed(4), String(trace.temperature), weight(candidate).toFixed(5),
            sum.toFixed(5), percent(candidate.probability)].every(value => formula.includes(value)),
            'Wrong normalization or probability on decision ' + id);
        const rows = all('.journey-detail .decision-weights tr').map(row => math(row.textContent));
        const weights = rect('.journey-detail .decision-weights');
        check(rect('.journey-detail .decision-weights caption').width >= weights.width * .9,
            'Weights caption is narrower than the table');
        for (const c of trace.candidates) {
            check(rows.some(row => row.includes(math(c.displayName)) &&
                (weight(c) < .000005 || row.includes(weight(c).toFixed(5)))),
                'Missing alternative or weight for ' + c.displayName + ' on decision ' + id);
        }
        if (trace.candidateCount > trace.candidates.length)
            check(rows.some(row => row.includes('<0.01%') && !trace.candidates.some(c => row.includes(math(c.displayName)))),
                'Missing combined probability of the omitted destination');
    }
    // Read a different card's help while a non-default comparison is pinned on Mary's diner.
    async function checkHelp() {
        const selector = help(1214, 'Temperature');
        const button = el(selector);
        const comparison = () => el('.journey-detail select')?.value;
        const before = comparison();
        const retained = () => selected(1149) && comparison() === before && !!el('.journey-resume');
        const tooltip = () => document.getElementById(button.getAttribute('aria-describedby'));
        const content = trigger => document.getElementById(trigger.getAttribute('aria-controls'));
        const open = trigger => trigger.getAttribute('aria-expanded') === 'true' &&
            content(trigger)?.matches('.decision-help-content') && content(trigger).checkVisibility();
        const eligibility = '.journey-detail button[aria-label="Help: Eligible activities"]';
        const first = el(eligibility);
        if (!window.__journeyTap) {
            await window.__journeyHover(eligibility);
            const tip = document.getElementById(first.getAttribute('aria-describedby'));
            await until(() => tip?.checkVisibility() && tip.innerText.includes('activities they know about'),
                'Hover did not explain eligible activities');
        }
        await activate(eligibility);
        await until(() => open(first), 'Could not expand eligibility help');
        check(retained() && content(first).innerText.includes('6 activities') &&
            content(first).innerText.includes('utility score in Step 2') &&
            content(first).scrollWidth <= content(first).clientWidth + 1, 'Eligibility help lost the decision or its recorded count');
        await window.__journeyKey('Escape');
        await until(() => !open(first) && document.activeElement === first, 'Escape did not return focus to eligibility help');
        if (!window.__journeyTap) {
            await window.__journeyHover(selector);
            await until(() => tooltip()?.matches('.decision-help-tooltip[role="tooltip"]') &&
                tooltip().checkVisibility() && tooltip().innerText.trim(), 'Hover did not explain temperature');
            await window.__journeyHover('.journey-history');
            await until(() => !tooltip()?.checkVisibility(), 'Tooltip persisted after pointer left');
            button.focus();
            await until(() => tooltip()?.checkVisibility(), 'Keyboard focus did not explain temperature');
            check(!open(button) && retained(), 'Previewing help opened the full explanation or selected the card');
        }
        await activate(selector);
        await until(() => open(button), 'Could not expand temperature help');
        const panel = content(button);
        checkTemperature(panel, '0.50', '0.495');
        checkExamples(panel, ['0.00', '0.50', '1.00'], '0.50', '0.495', '43.34%');
        check(retained() && !tooltip()?.checkVisibility(), 'Opening help changed the selection or left duplicate help');
        const bounds = panel.getBoundingClientRect();
        check(bounds.left >= -1 && bounds.right <= innerWidth + 1 && panel.scrollWidth <= panel.clientWidth + 1,
            'Expanded help overflows the screen');
        const examples = panel.querySelector('.decision-illustration')?.innerText ?? '';
        check(['31.47%', '43.34%', '38.95%'].every(value => examples.includes(value)),
            'Temperature illustration uses the wrong scores or settings for the reading room');
        await window.__journeyKey('Escape');
        await until(() => !content(button)?.checkVisibility() && document.activeElement === button,
            'Escape did not close help and restore focus');
        check(retained(), 'Escape collapsed the journey or reset the comparison');

        // Mary's playground trace omits a score. Show the recorded probability without extrapolating.
        const partial = help(1294, 'Temperature'), trigger = el(partial);
        if (window.__journeyTap) await activate(partial);
        else trigger.click();
        await until(() => open(trigger), 'Click or tap did not open help');
        check(!content(trigger).querySelector('.decision-illustration') && retained(),
            'Invented probabilities for omitted scores or lost the diner comparison');
        await activate('#' + CSS.escape(content(trigger).id) + ' .decision-help-close');
        await until(() => !content(trigger)?.checkVisibility() && document.activeElement === trigger,
            'Close did not return focus to the help button');
        check(retained(), 'Closing help changed the comparison');

        await activate(selector);
        await until(() => open(button), 'Could not reopen temperature help');
        await checkRandomnessLink('#' + CSS.escape(panel.id) + ' .configure-randomness', true);
        check(!panel.checkVisibility(), 'The help panel stayed open after navigating to the slider');
        await activate(selector);
        await until(() => open(button), 'Could not reopen temperature help after the slider changed');
        checkExamples(panel, ['0.00', '0.50', '1.00'], '0.50', '0.495', '43.34%');
        await window.__journeyKey('Escape');
        await until(() => !open(button), 'Temperature help stayed open after the slider changed');
        await checkRandomnessLink('.journey-detail .decision-stage > .decision-temperature .configure-randomness', false);
    }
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
    checkPath(decisions(), true);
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
        checkPath([1294], true);
        check(all('.forecast-options li').length === 3 &&
            text('.forecast-more summary').includes('15.00%') && text('.forecast-options').includes('40.00%'),
            'Forecast must preserve probabilities and group the remainder');
        await activate('.forecast-more summary');
        await until(() => all('.forecast-option').filter(e => e.checkVisibility()).length === 5, 'Remaining destinations missing');
        const next = {...active, decisionId:2000, simulationTime:420, destination:'Place 0', destinationId:'test-0', probabilisticTrace:null, decisionType:3};
        fixture = {...mary, history:[next, {...mary.history[0], interruptedDecisionId:null}],
            forecast:{...forecast, decisionId:2000, candidates:forecast.candidates.slice(1).map(c=>({...c, probability:c.probability/.6}))}};
        await until(() => selected(2000) && el('[data-after="2000"]'), 'New decision did not advance the live graph');
        checkPath([1294, 2000], true);
        check(el('[data-link="later"]') && !el('[data-link="replacement"]') &&
            !el('[data-option="test-0"]'), 'Ordinary next decision was mistaken for a replacement or retained a stale forecast');
        await activate('[data-step="1294"]');
        await until(() => selected(1294) && el('.journey-resume') && !el('.journey-forecast'), 'Older plan must be pinned without a future estimate');
        fixture = mary;
        const pinnedTime = state().snapshot.elapsed;
        await until(() => state().snapshot.elapsed > pinnedTime + 5, 'Town stopped while reading history');
        checkPath([1294, 2000], false);
        check(selected(1294), 'Reading a historical decision lost the selection');
        await activate('.journey-resume');
        await until(() => selected(1294) && el('[data-link="replacement"]'), 'Failed to return to live');
        checkPath([1149, 1214, 1294], false);
        checkCards(mary.history);
        checkEvidence(mary.history[0].probabilisticTrace);
        const panel = el('.story-card');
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
            checkDetail(decisions().indexOf(id));
            checkEvidence(mary.history.find(d => d.decisionId === id).probabilisticTrace);
            await until(() => document.activeElement === el('.journey-detail h3') &&
                rect('.journey-detail h3').top >= rect('.choice-switch').bottom - 1 &&
                rect('.journey-detail h3').bottom < panel.getBoundingClientRect().bottom, 'Calculation was not revealed');
            await activate('.journey-back');
            await until(() => visible(id) && (window.__journeyTap || el(selector) === document.activeElement),
                'Back to card did not restore the selected decision');
        }
        check(['0.28%','30.03%','8.51%'].every(v => text('.journey-detail').includes(v)), 'Wrong recorded interval');
        const select = el('.journey-detail select');
        select.selectedIndex = 1;
        select.dispatchEvent(new Event('change', {bubbles:true}));
        await until(() => text('.journey-detail table[aria-label="Utility contributions at decision time"] thead th:last-child')
            .includes('Elm Court'), 'Non-default comparison missing');
        checkStages();
        check(math(el('.journey-detail .weight-inputs').innerText).includes(math('Highest utility 0.2882 (Parker’s Fresh Market)')),
            'Changing the comparison changed the source of the highest utility');
        for (const topic of ['Utility', 'Probability']) {
            const trigger = el(`.journey-detail button[aria-label="Help: ${topic}"]`);
            const helpPanel = document.getElementById(trigger.getAttribute('aria-controls'));
            check(helpPanel.textContent.includes(`${topic} (Eat at Zofia’s Diner) =`),
                'The formula in help must name the chosen activity when comparing alternatives');
        }
        await checkHelp();
        checkDraw(mary.history.find(d => d.decisionId === 1149).probabilisticTrace);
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
        // A historical choice at a different setting must keep all four temperature decimals.
        const oldTrace = mary.history[0].probabilisticTrace;
        const standalone = { ...oldTrace, decisionId: 2000, temperature: .1575, candidateCount: 1,
            candidates: [{ ...chosen(oldTrace), probability: 1 }], otherProbability: 0, intervalStart: 0, intervalEnd: 1 };
        fixture = {...mary, history: [{ ...mary.history[0], interruptedDecisionId: null, decisionId: 2000,
            probabilisticTrace: standalone }, ...mary.history]};
        await activate('.journey-refresh');
        await until(() => el('.journey-history').options.length === 4, 'New history missing');
        pick(2000);
        await until(() => selected(2000) && el('.journey-graph'), 'Standalone jumped to another plan');
        checkStages();
        checkTemperature(temperatureStage(), '0.05', '0.1575');
        const temperatureHelp = help(2000, 'Temperature');
        await activate(temperatureHelp);
        const examplePanel = document.getElementById(el(temperatureHelp).getAttribute('aria-controls'));
        await until(() => examplePanel?.checkVisibility(), 'Missing non-default temperature examples');
        checkExamples(examplePanel, ['0.00', '0.05', '0.50', '1.00'], '0.05', '0.1575', '100.00%');
        await window.__journeyKey('Escape');
        await until(() => !examplePanel.checkVisibility(), 'Non-default temperature examples stayed open');
        checkDraw(standalone);
        const factors = all(calculation(2000) + ' .journey-factor');
        const valueFor = label => factors.find(row => row.firstElementChild.innerText === label)?.querySelector(':scope > b')?.innerText;
        check(valueFor('Behavioral randomness') === '0.05' && valueFor('Temperature') === '0.1575' &&
            text('.journey-detail .decision-softmax').includes('0.1575'), 'Card and softmax must use the recorded temperature');
        check(el('[data-link="later"]'), 'Missing ordinary transition');
        await close();

        // Reproduce the 79.27% draw with 12 retained scores and 3 additional destinations.
        const weights = [
            ['bed-0', 'Maple Court · 2, apartment 33', 1], ['newsstand', 'Corner Newsstand', .88071],
            ['theater', 'Bijou Theatre', .49427], ['fountain', 'Founders’ Fountain', .26716],
            ['clock', 'Maplewood Clock Tower', .09115], ['gazebo', 'Saturday Bandstand', .04590],
            ['home-0', 'Maple Court · 2', .03526], ['station', 'Maplewood Station', .00653],
            ['pharmacy', 'Maplewood Pharmacy', .00298], ['barber', 'Frank’s Barber', .00278],
            ['home-1', 'The Bennett home', .00127], ['hardware', 'Harris Hardware', .00062]
        ];
        const sum = weights.reduce((s, item) => s + item[2], .00084);
        const candidates = weights.map(([affordanceId, displayName, w]) => ({
            affordanceId, displayName, utility: 1.055 + .495 * Math.log(w), probability: w / sum,
            reason: '', activity: 'visit'
        }));
        const intervalStart = candidates[0].probability + candidates[1].probability;
        const ranked = {...oldTrace, decisionId: 2001, temperature: .495, candidates,
            candidateCount: 15, otherProbability: .00084 / sum, selectedAffordanceId: 'theater', drawRank: 3,
            randomDraw: .7927, intervalStart, intervalEnd: intervalStart + candidates[2].probability};
        fixture = {...mary, history:[{...active, decisionId: 2001, activity: 'visit',
            destinationId: 'theater', destination: 'Bijou Theatre', probabilisticTrace: ranked}]};
        await activate('.journey-expand');
        await until(() => selected(2001) && el('.ranked-draw'), 'Missing ranked draw');
        checkStages();
        const probabilityMath = math(el('.journey-detail .decision-softmax').innerText);
        const terms = weights.map(([, , w]) => w.toFixed(5)).concat('0.00084');
        check(probabilityMath.includes(terms.join('+') + '≈' + sum.toFixed(5)) &&
            probabilityMath.includes('0.49427÷' + sum.toFixed(5) + '≈17.47%'),
            'The total must include the grouped weight and match the denominator used for probability');
        const header = el('.ranked-draw thead th:nth-child(4)');
        const probability = el('.ranked-draw tbody td:nth-child(4)');
        check(header.checkVisibility() ? header.innerText === 'Probability' :
            getComputedStyle(probability, '::before').content === '"Probability"', 'Missing visible Probability column label');
        const rangeMath = math(el('.journey-detail .decision-scale').closest('.decision-stage').innerText);
        check(rangeMath.includes('35.34%+31.13%≈66.47%') && rangeMath.includes('66.47%+17.47%≈83.94%'),
            'Step 5 must show how both endpoints are calculated without opening help');
        checkDraw(ranked, true);
        if (!matchMedia('(prefers-reduced-motion: reduce)').matches) {
            const toggle = '.journey-detail .decision-stage:has(.decision-scale) .draw-motion-toggle';
            const moving = () => el('.journey-detail .draw-pointer').getAnimations().length > 0;
            await activate(toggle);
            await until(() => !moving(), 'Pausing the replay should stop the pointer');
            checkDraw(ranked);
            await activate(toggle);
            await until(moving, 'The draw did not resume');
        }
        const tail = el('.ranked-draw tbody tr:last-child');
        const boundaries = all('.draw-tick span').filter(t => t.checkVisibility()).map(t => t.innerText);
        check(all('.draw-band').length === 13 && tail.innerText.includes('3 other options') &&
            tail.cells[4].innerText === '99.97%–100.00%' && boundaries.includes('35.34%') &&
            boundaries.includes('66.47%'), 'Show the first two endpoints and group only the final three options');
        const drawHelp = '.journey-detail button[aria-label="Help: Random draw"]';
        await activate(drawHelp);
        const details = document.getElementById(el(drawHelp).getAttribute('aria-controls'));
        await until(() => details?.checkVisibility(), 'Random draw help did not open');
        check(math(details.innerText).includes('66.47%+17.47%≈83.94%') && details.innerText.includes('79.27%'),
            'Draw help should calculate the range of the selected destination');
        await window.__journeyKey('Escape');
        await until(() => !details.checkVisibility(), 'Random draw help did not close');
        await close();

        // Add decisions through both kinds of turn, then reopen with all 16 retained.
        const rule = arthur.history[0];
        const chain = count => ({
            ...mary, forecast:{...forecast, decisionId:99+count},
            history:Array.from({length:count}, (_, i) => ({
                ...rule, residentId:17, decisionId:100+i, interruptedDecisionId:i ? 99+i : null,
                simulationTime:i, outcomeTime:i === count-1 ? null : i+1, outcome:i === count-1 ? 0 : 2,
                outcomeReason:i === count-1 ? null : 'Interrupted by a new plan.'
            })).reverse()
        });
        for (const count of [3, 4, 6, 7, 16]) {
            fixture = chain(count);
            if (count === 3 || count === 16) await activate('.journey-expand');
            const latest = 99 + count;
            await until(() => selected(latest) && el(`[data-after="${latest}"]`), 'Missing forecast after decision ' + count);
            checkPath(fixture.history.map(d => d.decisionId).reverse(), true);
            check(all('[data-link="replacement"]').length === count - 1, 'Missing replacement across a turn');
            if (count === 7) {
                await until(() => visible(latest), 'Live view did not follow the newest decision across a turn');
                panel.scrollTop = 0;
                await new Promise(requestAnimationFrame);
                const before = state().snapshot.elapsed;
                fixture = chain(8);
                await until(() => state().snapshot.elapsed > before + 5, 'Town stopped while scrolling');
                check(panel.scrollTop <= 1, 'Live update pulled the reader away from older decisions');
                await until(() => el('.journey-resume') && selected(latest), 'Reading position was not pinned');
                await activate('.journey-resume');
                await until(() => selected(107) && visible(107), 'Resuming missed a new decision');
                await close();
            }
        }
        await until(() => panel.scrollTop > 0 && visible(115), 'Did not open at the latest decision with the toolbar visible');
        panel.scrollTop = 0;
        await activate('button.journey-live');
        await until(() => visible(115), 'Live shortcut did not reveal the latest decision');
        pick(115);
        await until(() => el('.journey-resume'), 'Latest decision did not pin');
        const requests = calls;
        if (!window.__journeyTap) {
            el('.journey-history').focus();
            for (let id = 100; id <= 106; id++) {
                await window.__journeyKey('Tab');
                check(document.activeElement === el(`[data-step="${id}"]`), 'Tab skipped decision ' + id);
            }
        }
        panel.scrollTop = 0;
        pick(104);
        await until(() => selected(104) && visible(104), 'Picker did not reveal the selected decision');
        checkDetail(4);
        checkPath(fixture.history.map(d => d.decisionId).reverse(), false);
        check(calls === requests, 'Scrolling or selecting a retained decision requested more history');
        await activate('.journey-resume');
        await until(() => selected(115) && visible(115) && el('[data-after="115"]'), 'Back to live did not reveal the latest decision');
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
        check(decisions().join() === '326,454,521' && selected(521), 'Late reply replaced Arthur');
        checkCards(arthur.history);
        const ruleCard = el('[data-step="521"]');
        check(ruleCard.textContent.includes('68.35%') && ruleCard.textContent.includes('68%') &&
            !ruleCard.querySelector('.journey-bar') &&
            !el('.journey-detail :is(.decision-draw, .decision-equation, .decision-weights, .decision-softmax)'),
            'Food rule shown as a sampled choice');
        await activate('[data-step="454"]');
        await until(() => selected(454), 'Arthur’s selected newsstand evidence is missing');
        checkEvidence(arthur.history[1].probabilisticTrace);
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
