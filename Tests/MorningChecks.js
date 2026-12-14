// Check the untouched opening scene, then accelerate the same morning.
export async function runMorningChecks() {
    const state = window.__renderState();
    const ui = selector => document.querySelector(selector);
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const until = async (check, label, timeout = 12000) => {
        const end = performance.now() + timeout;
        while (!check()) {
            if (performance.now() > end) throw new Error('Waiting for ' + label);
            await wait(50);
        }
    };
    if (!ui('#time')) ui('.icon-button').click();
    await until(() => ui('.cycle-button'), 'clock controls');
    const opening = state.snapshot;
    if (opening.weather !== 'windy' || !ui('.weather [aria-pressed="true"]')?.textContent.includes('Windy') ||
        !state.world.wind.leaves.visible || !state.world.wind.twigs.visible)
        throw new Error('Expected Windy selected and visible at startup');
    const waking = opening.apartments.filter(a => a.lit && a.occupied && !a.sleeping).length;
    if (opening.paused || opening.speed !== 1 || Math.abs((opening.time - 6) * 60 - opening.elapsed) > .001 ||
        ui('.cycle-button').getAttribute('aria-pressed') !== 'true' || waking <= opening.neighbors.filter(n => n.active).length / 2)
        throw new Error('Expected a running 6 AM start with most residents waking at home');
    await until(() => state.snapshot.time > opening.time, 'automatic clock movement');
    ui('.speed button:last-child').click();
    await until(() => state.snapshot.speed === 4, '4× speed');
    const drivers = new Set(), cyclists = new Set();
    const unloading = new Set();
    let peak = 0, walkingDog = false;
    await until(() => {
        const { time, elapsed, cars, neighbors } = state.snapshot;
        for (const truck of state.snapshot.visitors ?? []) if (truck.driver) unloading.add(truck.site);
        if (state.snapshot.pepper && state.life.dog.visible && neighbors[10].walking) walkingDog = true;
        if (Math.abs((time - 6) * 60 - elapsed) > .001) throw new Error('Clock drift during rush hour');
        let moving = 0;
        for (const car of cars) {
            if (!car.active || !car.driving || car.velocity <= .2 || !car.occupants.includes(car.ownerId) ||
                neighbors[car.ownerId].activity !== 'work') continue;
            const model = state.life.cars[car.id];
            if (!model.group.visible) throw new Error('Invisible vehicle ' + car.id);
            if (car.kind === 'bicycle') {
                if (!model.rider.group.visible || model.lock.visible) throw new Error('Missing rider ' + car.ownerId);
                cyclists.add(car.id);
            } else if (car.kind === 'sedan') drivers.add(car.id);
            else continue;
            moving++;
        }
        peak = Math.max(peak, moving);
        return time >= 10;
    }, '10 AM', 150000);
    const result = { waking, drivers: drivers.size, cyclists: cyclists.size, peak, walkingDog };
    if (!unloading.has('market') || !unloading.has('diner')) throw new Error('Missing morning supplies');
    if (!walkingDog) throw new Error('Pepper never joined the morning walk');
    if (drivers.size < 16 || cyclists.size < 4 || peak < 4)
        throw new Error('Sparse morning traffic ' + JSON.stringify(result));
    return result;
}
