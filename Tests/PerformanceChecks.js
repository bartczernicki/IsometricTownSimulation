// Run in a fresh browser context with worker tuning disabled. Exercise the real Blazor
// controls and the ordinary animation loop. No synthetic advances or forced frame draws.
export async function runPerformanceChecks() {
    const find = selector => document.querySelector(selector);
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const check = (ok, reason) => { if (!ok) throw new Error(reason); };
    const round = value => Math.round(value * 1000) / 1000;
    const until = async (test, label, timeout = 10000) => {
        const start = performance.now();
        while (!test()) {
            check(performance.now() - start < timeout, 'Timed out waiting for ' + label);
            await wait(30);
        }
    };
    const set = (id, value) => {
        const control = document.getElementById(id);
        if (control.value === String(value)) return;
        check(!control.disabled, id + ' control is unavailable');
        control.value = String(value);
        control.dispatchEvent(new Event(control.type === 'range' ? 'input' : 'change', { bubbles: true }));
    };
    const pause = async value => {
        if (maplewood.agents().paused !== value) find('[aria-label="Pause or resume simulation"]').click();
        await until(() => maplewood.agents().paused === value, 'pause setting');
    };
    const workers = async count => {
        set('workers', count);
        await until(() => !find('#workers').disabled && (maplewood.diagnostics().helperWorkers ?? maplewood.diagnostics().poseWorkers) + 1 === count,
            count + ' life workers', 60000);
    };
    const pace = async speed => {
        if (maplewood.agents().speed === speed) return null;
        const button = [...document.querySelectorAll('.segmented.speed button')].find(b => parseFloat(b.textContent) === speed);
        const start = performance.now();
        button.click();
        await until(() => maplewood.agents().speed === speed, speed + '× pace');
        return round(performance.now() - start);
    };
    const errors = [];
    const report = e => errors.push(String(e.message || e.reason));
    const healthy = () => {
        const state = maplewood.diagnostics();
        check(!document.hidden, 'Keep the benchmark in the foreground');
        check(!errors.length && !state.errors.length && !(state.helperFailure ?? state.poseFailure) && !find('.scene-error'),
            [...errors, ...state.errors, (state.helperFailure ?? state.poseFailure), find('.scene-error')?.textContent].filter(Boolean).join(', '));
    };
    const sample = async (count, people, cars, speed) => {
        const paceResponseMs = await pace(speed);
        await wait(500);
        const gaps = [];
        let frame, last;
        const record = timestamp => {
            if (last !== undefined) gaps.push(timestamp - last);
            last = timestamp;
            frame = requestAnimationFrame(record);
        };
        const before = await maplewood.lifeMetrics();
        const a = maplewood.diagnostics();
        const start = performance.now();
        frame = requestAnimationFrame(record);
        try { await wait(3500); }
        finally { cancelAnimationFrame(frame); }
        const seconds = (performance.now() - start) / 1000;
        const b = maplewood.diagnostics();
        const after = await maplewood.lifeMetrics();
        healthy();
        const steps = Math.round((after.elapsed - before.elapsed) * 20);
        const calls = after.advanceCalls - before.advanceCalls;
        const perStep = key => round((after[key] - before[key]) / steps);
        const simulated = b.elapsed - a.elapsed;
        check(steps > 0 && calls > 0 && simulated > 0 && b.frames > a.frames, 'Town failed to advance or render');
        check(before.activeWorkers === count && after.activeWorkers === count && a.people === people && b.people === people &&
            b.vehicles <= cars && before.speed === speed && after.speed === speed, 'Workload changed during measurement');
        check(count === 1 ? after.helperSteps === before.helperSteps : after.helperSteps > before.helperSteps,
            'Unexpected helper activity');
        gaps.sort((x, y) => x - y);
        return {
            workers: count, people, cars, activeCars: b.vehicles, speed, seconds: round(seconds),
            simulatedSeconds: round(simulated), pace: round(simulated / seconds),
            targetPercent: round(100 * simulated / seconds / speed), fps: round((b.frames - a.frames) / seconds),
            p95FrameGapMs: gaps.length ? round(gaps[Math.ceil(gaps.length * .95) - 1]) : null,
            p99FrameGapMs: gaps.length ? round(gaps[Math.ceil(gaps.length * .99) - 1]) : null,
            frameGaps: gaps.length, paceResponseMs, steps, calls,
            msPerStep: { simulation: perStep('simulationMilliseconds'), helperWait: perStep('helperMilliseconds'),
                serialize: perStep('serializationMilliseconds'), decode: perStep('decodeMilliseconds') },
            bytesPerUpdate: Math.round((after.snapshotBytes - before.snapshotBytes) / calls),
            jsHeapMiB: performance.memory ? round(performance.memory.usedJSHeapSize / 1048576) : null,
            drawCalls: b.drawCalls, weather: b.weather
        };
    };

    await until(() => !find('.control-panel').inert, 'town controls');
    check(maplewood.diagnostics().ownerWorker, 'Worker mode is required for the worker comparison');
    const collapsed = !find('#workers');
    if (collapsed) find('.panel-heading').click();
    await until(() => find('#workers') && !find('#workers').disabled, 'manual worker selection', 60000);
    const saved = Object.fromEntries(['people', 'traffic', 'eventFrequency', 'debug', 'workers', 'quality']
        .map(id => [id, document.getElementById(id).value]));
    const { paused, speed } = maplewood.agents();
    window.addEventListener('error', report);
    window.addEventListener('unhandledrejection', report);
    try {
        await pause(false);
        set('quality', 'efficient');
        set('debug', 'none');
        set('eventFrequency', 0);
        const rows = [];
        // Focused paired run for the decision inspector. Both windows use the same
        // one-worker, maximum-density town. Keep the first sampled decision pinned.
        if (window.__oneWorker) {
            await workers(1);
            set('people', 300);
            set('traffic', 80);
            await until(() => maplewood.diagnostics().people === 300, 'dense town');
            rows.push(await sample(1, 300, 80, 4));
            maplewood.select('person-6');
            await until(() => find('.journey-expand'), 'resident story');
            find('.journey-expand').click();
            await until(() => find('.journey-detail'), 'decision history');
            const choice = find('.journey-node:has(.journey-calculation) .journey-step');
            check(choice, 'No sampled decision for the inspector');
            choice.click();
            await until(() => find('.journey-detail .decision-scale'), 'recorded decision');
            if (find('#baseRecall')) await until(() => find('.eligibility-summary'), 'Step 1 evidence');
            rows.push(await sample(1, 300, 80, 4));
            check(find('.journey-detail .decision-scale'), 'Lost the recorded decision');
            return { rows, evidence: !!find('.eligibility-summary') };
        }
        for (const count of [1, 2, 4]) {
            await workers(count);
            // End the single-worker sweep at the default density, then hold it fixed.
            const densities = count === 1 ? [[0, 0], [120, 30], [300, 80], [240, 60]] : [[240, 60]];
            for (const [people, cars] of densities) {
                set('people', people);
                set('traffic', cars);
                await until(() => maplewood.diagnostics().people === people &&
                    maplewood.diagnostics().vehicles <= cars, 'population and vehicle settings');
                for (const rate of [1, 4]) rows.push(await sample(count, people, cars, rate));
            }
        }
        const gl = find('#town-canvas canvas').getContext('webgl2');
        const gpu = gl.getExtension('WEBGL_debug_renderer_info');
        return { renderer: gl.getParameter(gpu?.UNMASKED_RENDERER_WEBGL || gl.RENDERER),
            viewport: [innerWidth, innerHeight], quality: maplewood.renderQuality(),
            heapScope: 'Browser-reported JavaScript heap, excludes total worker and GPU memory', rows };
    } finally {
        window.removeEventListener('error', report);
        window.removeEventListener('unhandledrejection', report);
        await workers(+saved.workers);
        for (const id of ['quality', 'debug', 'eventFrequency', 'people', 'traffic']) set(id, saved[id]);
        await pace(speed);
        await until(() => maplewood.diagnostics().people === +saved.people, 'original density');
        await pause(paused);
        if (collapsed) find('.panel-heading').click();
    }
}
