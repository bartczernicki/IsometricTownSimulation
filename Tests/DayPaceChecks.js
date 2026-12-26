// A full day through the running browser, including autosaves and random incidents.
// Run alone in a fresh context. At 4× this takes about six real minutes.
export async function runDayPaceChecks() {
    const state = window.__renderState();
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const check = (ok, message) => {
        if (!ok) throw new Error(message + ' at ' + state.snapshot.time);
    };
    const set = (id, value) => {
        const input = document.getElementById(id);
        input.value = value;
        input.dispatchEvent(new Event(input.type === 'range' ? 'input' : 'change', { bubbles: true }));
    };
    const round = value => Math.round(value * 1000) / 1000;
    const heap = () => performance.memory && round(performance.memory.usedJSHeapSize / 1048576);
    check(state.ownerWorker, 'Requires the simulation worker');
    set('quality', 'efficient');
    set('people', 300);
    set('traffic', 80);
    const buttons = document.querySelectorAll('.segmented.speed button');
    [...buttons].find(b => parseFloat(b.textContent) === 4).click();
    const deadline = performance.now() + 15000;
    while (maplewood.diagnostics().people !== 300 || maplewood.agents().speed !== 4 ||
        maplewood.diagnostics().vehicles !== 80) {
        check(performance.now() < deadline, 'Workload failed to start');
        await wait(50);
    }
    await wait(1000);
    const before = await maplewood.lifeMetrics(), initial = maplewood.diagnostics();
    check(before.activeWorkers === 1, 'Use one simulation worker for the comparison');
    const start = performance.now(), gaps = [], jsHeapMiB = [heap()];
    let frame, last, minCars = 80, minMoving = 80, maxMoving = 0, dailyClockWraps = 0;
    let previous = initial;
    const sample = timestamp => {
        if (last !== undefined) gaps.push(timestamp - last);
        last = timestamp;
        frame = requestAnimationFrame(sample);
    };
    frame = requestAnimationFrame(sample);
    try {
        while (previous.elapsed - initial.elapsed < 1440) {
            await wait(1000);
            const d = maplewood.diagnostics();
            check(!document.hidden && !d.errors.length && !d.helperFailure && !document.querySelector('.scene-error'),
                'Simulation interrupted ' + d.errors.join(', '));
            check(d.people === 300 && d.elapsed > previous.elapsed && d.frames > previous.frames &&
                maplewood.agents().speed === 4, 'Workload changed or stalled');
            check(performance.now() - start < 600000, 'Town took over ten minutes to finish one day');
            if (d.time < previous.time) dailyClockWraps++;
            const { cars, neighbors } = state.snapshot;
            const moving = cars.filter(c => c.active && c.driving).length;
            for (const car of cars) {
                if (!car.active) continue;
                check(Number.isFinite(car.x) && Number.isFinite(car.z), 'Invalid car position');
                for (const id of car.occupants) check(neighbors[id].vehicleId === car.id, 'Detached rider ' + id);
            }
            minCars = Math.min(minCars, d.vehicles);
            minMoving = Math.min(minMoving, moving);
            maxMoving = Math.max(maxMoving, moving);
            if (d.elapsed - initial.elapsed >= 240 * jsHeapMiB.length) jsHeapMiB.push(heap());
            previous = d;
        }
    } finally {
        cancelAnimationFrame(frame);
    }
    const seconds = (performance.now() - start) / 1000, after = await maplewood.lifeMetrics();
    const steps = Math.round((after.elapsed - before.elapsed) * 20);
    const { listTowns } = await import('/js/town-storage.js');
    const revision = (await listTowns(1946)).find(t => !t.slot)?.revision;
    check(revision > 1 && !document.querySelector('.memory-notice'), 'Autosave did not keep working');
    gaps.sort((a, b) => a - b);
    check(dailyClockWraps === 1 && minCars > 0 && maxMoving > 0 && steps > 0, 'Missing day cycle or traffic');
    return { seconds: round(seconds), steps, pace: round((previous.elapsed - initial.elapsed) / seconds),
        fps: round((previous.frames - initial.frames) / seconds),
        p95: round(gaps[Math.ceil(gaps.length * .95) - 1]), p99: round(gaps[Math.ceil(gaps.length * .99) - 1]),
        worst: round(gaps.at(-1)), gapsOver100: gaps.filter(g => g > 100).length,
        simulationMsPerStep: round((after.simulationMilliseconds - before.simulationMilliseconds) / steps),
        serializationMsPerStep: round((after.serializationMilliseconds - before.serializationMilliseconds) / steps),
        minCars, minMoving, maxMoving, revision, jsHeapMiB };
}
