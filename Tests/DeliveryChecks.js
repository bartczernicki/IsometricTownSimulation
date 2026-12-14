// Use the physical truck, real owner and scheduled bulletin in a fresh session.
export async function runDeliveryChecks() {
    const state = window.__renderState();
    const ui = s => document.querySelector(s);
    const until = async (condition, message) => {
        const end = performance.now() + 14000;
        while (!condition()) {
            if (performance.now() > end) throw new Error(message);
            await new Promise(resolve => setTimeout(resolve, 40));
        }
    };
    ui('.cycle-button[aria-pressed="true"]')?.click();
    const clock = ui('#time');
    clock.value = '5';
    clock.dispatchEvent(new Event('input', { bubbles: true }));
    await until(() => state.snapshot.time === 5, 'Cannot visit 5 AM');
    const start = state.snapshot.elapsed;
    ui('.events-button').click();
    await until(() => ui('.day-clock'), 'Missing morning deliveries');
    const actions = new Set();
    while (state.snapshot.elapsed - start < 75) {
        await maplewood.advanceForInspection(.28);
        const truck = state.snapshot.visitors?.find(c => c.site === 'market');
        if (!truck) continue;
        const car = state.life.visitors.fleet[truck.id - state.snapshot.cars.length];
        if (!car?.group.visible || car.driverParts.some(p => p.visible === !!truck.driver))
            throw new Error('Missing truck or duplicate supplier');
        if (!truck.driver) continue;
        const driver = car.driver;
        if (!driver.person.group.visible || driver.crates.filter(c => c.visible).length !== truck.cargo)
            throw new Error('Truck manifest does not match crates on the street');
        actions.add(truck.driver.action);
        if (truck.driver.action !== 'Handoff' || truck.cargo !== truck.totalCargo || truck.driver.progress < .18) continue;
        const row = () => [...document.querySelectorAll('.day-row:enabled')].find(r => r.textContent.includes('Fresh produce'));
        await until(row, 'Truck at market without delivery event');
        row().click();
        await until(() => state.snapshot.paused && ui('.resume-moment') && !state.viewTween, 'Delivery visit failed');
        const supplier = driver.person.group, owner = state.life.people[truck.driver.owner].group;
        const distance = owner.position.distanceTo(supplier.position);
        if (distance > 1.6 || distance < .6 || !owner.visible || !/crates? received/.test(ui('.moment-card').textContent))
            throw new Error('Handoff missing owner, wrong distance or wrong detail ' + distance);
        if (!actions.has('Carry') || !actions.has('Lift')) throw new Error('Skipped unload animation');
        return { actions: [...actions], distance, worker: state.ownerWorker };
    }
    throw new Error('No delivery at 5 AM ' + [...actions]);
}
