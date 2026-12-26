// Drive the actual clock slider, including the worker queue and rendered poses.
export async function runClockSeekChecks() {
    const state = window.__renderState();
    const ui = selector => document.querySelector(selector);
    const pause = () => ui('[aria-label="Pause or resume simulation"]');
    const cycle = () => ui('.cycle-button');
    const enabled = button => button.getAttribute('aria-pressed') === 'true';
    const active = () => state.snapshot.cars.filter(c => c.active);
    const owners = state.snapshot.cars.map(c => c.ownerId);
    const count = Number(ui('#traffic').value);
    const check = (ok, message) => {
        if (!ok) throw new Error(message + ' at ' + state.snapshot.time);
    };
    const until = async (condition, reason) => {
        const limit = performance.now() + 15000;
        while (!condition()) {
            check(performance.now() < limit, reason);
            await new Promise(resolve => setTimeout(resolve, 30));
        }
    };
    const setPaused = async paused => {
        if (enabled(pause()) !== paused) pause().click();
        await until(() => state.snapshot.paused === paused, 'Pause control stalled');
    };
    const input = (selector, value) => {
        const slider = ui(selector);
        slider.value = String(value);
        for (const name of ['input', 'change']) slider.dispatchEvent(new Event(name, { bubbles: true }));
    };
    const verify = expected => {
        const s = state.snapshot;
        check(active().length === expected, 'Local fleet count changed ' + expected + ' to ' + active().length +
            ', missing ' + s.cars.filter(c => !c.active && c.id < expected).map(c => c.id).join(','));
        for (const car of s.cars) {
            const model = state.life.cars[car.id].group;
            check(model.visible === car.active && car.ownerId === owners[car.id], 'Wrong local visibility or owner ' + car.id);
            if (!car.active) continue;
            if (s.paused)
                check(Math.hypot(model.position.x - car.x, model.position.z - car.z) < .01, 'Stale local pose ' + car.id);
            for (const id of car.occupants) check(s.neighbors[id].vehicleId === car.id, 'Detached occupant ' + id);
        }
        state.life.visitors.fleet.forEach(({ group }, index) => {
            const pose = s.visitors?.find(v => v.id === s.cars.length + index);
            check(group.visible === !!pose, 'Wrong visitor visibility ' + index);
            if (pose && s.paused)
                check(Math.hypot(group.position.x - pose.x, group.position.z - pose.z) < .01, 'Stale visitor pose ' + index);
        });
    };
    const seek = async (hour, expected = count) => {
        const { appliedClock, snapshot: { paused, elapsed } } = state;
        const moving = enabled(cycle());
        input('#time', hour);
        await until(() => state.appliedClock > appliedClock && state.appliedClock === state.requestedClock &&
            state.snapshot.time >= hour && state.snapshot.time < hour + .1, 'Clock slider did not apply ' + hour);
        await until(() => state.environmentSnapshot === state.snapshot, 'Missing render after clock edit');
        check(enabled(cycle()) === moving && state.snapshot.paused === paused, 'Slider changed time controls');
        if (paused) check(state.snapshot.elapsed === elapsed, 'Clock edit spent paused time');
        verify(expected);
        if (hour !== 12 || !expected) return;
        const traffic = state.snapshot.visitors ?? [];
        check(traffic.some(v => v.kind === 'sedan') && traffic.every(v => v.kind !== 'delivery'), 'No active through trip or stale truck');
        const workers = active().filter(c => {
            const owner = state.snapshot.neighbors[c.ownerId];
            return owner.inside && owner.vehicleId == null && owner.activity === 'work';
        }).length;
        check(workers >= 8, 'Workplaces missing commuters');
        return workers;
    };
    await setPaused(false);
    if (!enabled(cycle())) cycle().click();
    await until(() => enabled(cycle()), 'Cannot start clock');
    await seek(5);
    const running = await seek(12);
    await setPaused(true);
    // Drag faster than the worker can return frames in both directions. Only
    // the final response should determine the rendered poses and clock.
    const drag = async (start, end) => {
        const direction = Math.sign(end - start);
        for (let i = start * 10 + direction; i !== end * 10; i += direction) {
            input('#time', i / 10);
            if (i % 4 === 0) await new Promise(requestAnimationFrame);
        }
        const result = await seek(end);
        await new Promise(requestAnimationFrame);
        check(state.snapshot.time === end && state.appliedClock === state.requestedClock, 'Late slider response');
        verify(count);
        return result;
    };
    await drag(12, 5);
    const dawn = active().map(c => [c.x, c.z]);
    const paused = await drag(5, 12);
    const relocated = active().filter(c => Math.hypot(c.x - dawn[c.id][0], c.z - dawn[c.id][1]) > 1).length;
    check(relocated >= 4, 'Car parking did not follow the work shift');
    cycle().click();
    await until(() => !enabled(cycle()), 'Cannot hold clock');
    await seek(23);
    await seek(5);
    const held = await seek(12);
    const car = state.snapshot.visitors.find(v => v.kind === 'sedan');
    const x = car.x, z = car.z;
    await setPaused(false);
    await until(() => state.snapshot.visitors?.some(v => v.id === car.id && Math.hypot(v.x - x, v.z - z) > .1),
        'Through car failed to move at a held hour');
    check(state.snapshot.time === 12, 'Held clock drifted');
    await setPaused(true);
    input('#traffic', 0);
    await until(() => !active().length, 'Cannot disable traffic');
    await seek(5, 0);
    await seek(12, 0);
    check(!state.snapshot.visitors?.length, 'Disabled traffic returned on clock edit');
    input('#traffic', count);
    await seek(5);
    await seek(12);
    cycle().click();
    await setPaused(false);
    return { vehicles: count, running, paused, held, relocated, worker: state.ownerWorker };
}
