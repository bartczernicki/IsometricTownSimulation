import { resumeSimulation } from '/js/town.js';

// Start in a fresh town so both morning commuters can be picked on the road.
export async function runOccupantChecks() {
    const state = window.__renderState();
    const ui = selector => document.querySelector(selector);
    const buttons = () => [...document.querySelectorAll('.on-board button')];
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    async function until(condition, message) {
        const deadline = performance.now() + 12000;
        while (!condition()) {
            check(performance.now() < deadline, message);
            await new Promise(resolve => setTimeout(resolve, 50));
        }
    }
    const toggle = () => ui('.view-dock button').click();
    async function close() {
        ui('.story-close').click();
        await until(() => !state.selected && !ui('.story-card'), 'Story did not close');
    }
    async function pick(car) {
        // Center the camera over the actual saddle or roof, then go through
        // the canvas hit test rather than calling showStory directly.
        const { camera, controls } = state;
        const group = state.life.cars[car.id].group, bike = car.kind === 'bicycle';
        const target = group.localToWorld(group.position.clone().set(0, bike ? 1.32 : 1.8, bike ? -.31 : -.6));
        controls.target.copy(target);
        camera.position.copy(target);
        camera.position.y += 100;
        camera.position.z += 30;
        camera.zoom = 8;
        controls.update();
        camera.updateProjectionMatrix();
        camera.updateMatrixWorld();
        const point = target.project(camera), canvas = state.renderer.domElement;
        const clientX = (1 + point.x) * innerWidth / 2, clientY = (1 - point.y) * innerHeight / 2;
        check(document.elementFromPoint(clientX, clientY) === canvas, 'Vehicle is hidden by the UI');
        for (const type of ['pointerdown', 'pointerup'])
            canvas.dispatchEvent(new PointerEvent(type, { bubbles: true, pointerId: 1, isPrimary: true, button: 0, clientX, clientY }));
        await until(() => state.selected === 'car-' + car.id && ui('.on-board'), 'Missed ' + car.kind + ' ' + car.id);
        check(ui('.story-card h2').textContent === state.world.storiesById.get(state.selected).name,
            'The occupants replaced the vehicle title');
    }
    async function inspect(index, id, role) {
        const button = buttons()[index], person = state.snapshot.neighbors[id];
        check(button?.textContent.includes(person.name) && button.querySelector('small').textContent === role,
            'Incorrect occupant or role for ' + person.name);
        button.scrollIntoView({ block: 'nearest' });
        const rect = button.getBoundingClientRect();
        check(rect.height >= 44 && button.scrollWidth <= button.clientWidth &&
            button.contains(document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2)),
            'Clipped or unreachable occupant');
        button.click();
        await until(() => state.selected === 'person-' + id && ui('.story-card h2')?.textContent.includes(person.name)
            && ui('.journey-mini') && !ui('.on-board'), 'Missing decision journey for ' + person.name);
    }

    ui('.speed button:last-child').click();
    await until(() => state.snapshot.speed === 4, 'Cannot start the morning rush');
    ui('.icon-button[aria-expanded=true]')?.click();
    const driving = kind => state.snapshot.cars.find(c => c.kind === kind && c.driving && c.occupants.includes(c.ownerId));
    for (let i = 0; i < 160 && !(driving('bicycle') && driving('sedan')); i++) await maplewood.advanceForInspection(.35);
    toggle();
    await until(() => state.snapshot.paused && state.environmentSnapshot === state.snapshot, 'Could not pause');
    const bike = driving('bicycle'), sedan = driving('sedan');
    check(bike && sedan, 'No simultaneous car and bicycle commutes');
    await pick(sedan);
    await inspect(0, sedan.ownerId, 'Driver');
    ui('.journey-expand').click();
    await until(() => ui('.journey-context')?.textContent.includes('Resident ' + sedan.ownerId) &&
        ui('.journey-history'), 'Driver decision history did not open');
    await close();
    await pick(bike);
    await inspect(0, bike.ownerId, 'Rider');
    ui('.story-bottom button').click();
    await until(() => state.follow === 'person-' + bike.ownerId, 'Did not follow the rider');
    toggle();
    await until(() => !state.snapshot.paused, 'Could not resume');
    const riding = () => state.snapshot.neighbors[bike.ownerId].vehicleId != null;
    for (let i = 0; i < 200 && riding(); i++) await maplewood.advanceForInspection(.35);
    toggle();
    await until(() => state.snapshot.paused && !riding(), 'Cyclist did not dismount');
    check(state.follow === 'person-' + bike.ownerId && ui('.journey-mini'), 'Lost the resident on dismount');
    await close();
    maplewood.select('car-' + bike.id);
    await until(() => ui('.on-board')?.textContent.includes('No one on board') && ui('.home-address') &&
        ui('.occupation')?.textContent.includes('Owned by ' + state.snapshot.neighbors[bike.ownerId].name),
        'Missing parked bicycle owner or empty state');
    check(!buttons().length, 'Listed the owner of a parked bicycle as a rider');
    await close();

    // Stage a night shift with two passengers in a paused renderer frame.
    // Deliberately put the driver second and change seats while the card is open.
    const saved = state.snapshot;
    const render = frame => {
        state.snapshot = frame;
        state.life.applySnapshot(frame);
        resumeSimulation();
    };
    try {
        const frame = structuredClone(saved);
        const wagon = frame.cars.find(c => c.kind === 'police');
        wagon.occupants = [16, 14, 17];
        for (const id of wagon.occupants) frame.neighbors[id].vehicleId = wagon.id;
        render(frame);
        maplewood.select('car-' + wagon.id);
        await until(() => buttons().length === 3, 'Police wagon did not show every seat');
        check(!ui('.home-address') && buttons()[0].textContent.includes(frame.neighbors[14].name) &&
            buttons()[0].textContent.includes('Driver') && buttons()[1].textContent.includes(frame.neighbors[16].name),
            'Wrong on-duty officer, passenger or police station address');
        const next = structuredClone(frame);
        next.cars[wagon.id].occupants = [14, 17];
        next.neighbors[16].vehicleId = null;
        render(next);
        await until(() => buttons().length === 2, 'Passenger list did not refresh after exit');
        await inspect(1, 17, 'Passenger');
        await close();
    } finally {
        render(saved);
    }
    return { worker: state.ownerWorker, driver: sedan.ownerId, cyclist: bike.ownerId, dismounted: true, policeSeats: 3 };
}
