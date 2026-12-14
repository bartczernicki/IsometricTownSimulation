import * as THREE from 'three';

// Open a directory via the same story cards used for picking in the town.
export async function runAddressChecks() {
    const state = window.__renderState(), { world } = state;
    const ui = selector => document.querySelector(selector);
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const until = async (test, message) => {
        const limit = performance.now() + 15000;
        while (!test()) { check(performance.now() < limit, message); await wait(40); }
    };
    const set = (id, value) => {
        ui('#' + id).value = value;
        ui('#' + id).dispatchEvent(new Event('input', { bubbles: true }));
    };
    ui('.cycle-button[aria-pressed="true"]')?.click();
    set('people', 300);
    await until(() => state.snapshot.neighbors[299].active, 'Could not enable the full population.');
    set('time', 22);
    ui('.icon-button').click();
    await until(() => state.snapshot.time === 22 && state.snapshot.apartments.filter(room => room.sleeping).length >= 20,
        'Evening did not start.');
    ui('.view-dock button').click();
    await until(() => state.snapshot.paused && state.environmentSnapshot === state.snapshot, 'Evening did not pause.');
    const rooms = state.snapshot.apartments;
    const neighbors = state.snapshot.neighbors;
    check(world.address.byResident.length === 300, 'Missing a window assignment.');
    for (const room of rooms) {
        const entry = world.address.byResident[room.residentId];
        check(entry.unit === room.unit && entry.home === world.storiesById.get(room.placeId), 'Room roster mismatch.');
    }
    for (const [id, size] of [['place-10', 4], ['home-3', 48]]) {
        maplewood.select(id);
        await until(() => ui('.directory summary') && document.querySelectorAll('.directory button').length === size,
            'Missing directory for ' + id);
        ui('.directory summary').click();
        const buttons = [...document.querySelectorAll('.directory button')];
        const doors = world.address.byBuilding.get(id);
        for (let index = 0; index < size; index++) {
            const n = neighbors[doors[index].residentId];
            const room = rooms[n.id];
            const button = buttons[index];
            check(button.textContent.includes(n.name) && !!button.querySelector('.directory-light.on') === room.lit,
                'Directory shows the wrong tenant or light.');
            check(!room.sleeping || button.textContent.includes('Asleep'), 'Missing bedtime.');
        }
        const pick = doors.find(d => rooms[d.residentId].lit) ?? doors[0];
        buttons[pick.unit].click();
        await until(() => ui('.address-links') && state.selected === 'person-' + pick.residentId, 'Directory selection failed.');
        check(ui('.home-address').textContent.includes(pick.home.name), 'Wrong house on the story.');
        ui('.address-links button').click();
        await until(() => !state.viewTween && world.address.mark.visible && state.windowId === pick.residentId, 'Window visit failed.');
        const mark = new THREE.Vector3().setFromMatrixPosition(world.address.mark.matrix);
        const forward = state.camera.position.clone().sub(mark).normalize();
        check(mark.distanceTo(pick.position) < .02 && mark.distanceTo(state.controls.target) < .2 &&
            pick.normal.dot(forward) > .7, 'Camera missed the selected pane.');
        const rect = ui('.story-card').getBoundingClientRect();
        const view = mark.project(state.camera);
        const x = (1 + view.x) * innerWidth / 2;
        const y = (1 - view.y) * innerHeight / 2;
        check(x > 0 && x < innerWidth && y > 0 && y < innerHeight &&
            (x < rect.left || x > rect.right || y < rect.top || y > rect.bottom), 'Story panel hides the window.');
        // One tap on a different pane of the same facade must select the
        // resident assigned to that instance, even when their lamp is off.
        if (id === 'home-3') {
            const canvas = state.renderer.domElement;
            const next = doors.filter(other => other !== pick && other.normal.dot(pick.normal) > .99)
                .sort((a, b) => a.position.distanceTo(pick.position) - b.position.distanceTo(pick.position))
                .map(other => {
                    const pt = other.position.clone().project(state.camera);
                    return { other, clientX: (1 + pt.x) * innerWidth / 2, clientY: (1 - pt.y) * innerHeight / 2 };
                }).find(p => document.elementFromPoint(p.clientX, p.clientY) === canvas);
            check(next, 'No second window in reach');
            const event = { bubbles: true, pointerId: 1, isPrimary: true, button: 0, clientX: next.clientX, clientY: next.clientY };
            for (const type of ['pointerdown', 'pointerup']) canvas.dispatchEvent(new PointerEvent(type, event));
            const expected = next.other.residentId;
            await until(() => !state.viewTween && state.windowId === expected && state.selected === 'person-' + expected &&
                ui('.story-card h2')?.textContent.includes(neighbors[expected].name), 'Tapped pane opened the wrong address');
        }
        ui('.address-links button:last-child').click();
        await until(() => state.selected === id && ui('.directory summary') && !world.address.mark.visible, 'Return to residence failed.');
    }
    const sleeper = rooms.find(a => a.sleeping && a.placeId === 'home-3');
    check(sleeper, 'No example sleeper.');
    maplewood.select('person-' + sleeper.residentId);
    await until(() => ui('.home-address')?.textContent.includes('Asleep'), 'Missing sleeping status.');
    await until(() => /\d(?::\d\d)?\s(?:PM|AM)/.test(ui('.story-card > p').textContent),
        'No personal evening routine for sleeping resident');
    ui('.address-links button').click();
    await until(() => !state.viewTween && state.windowId === sleeper.residentId, 'Sleeping window visit failed.');
    return { rooms: world.address.byResident.length, courts: world.address.byBuilding.size, selected: state.selected };
}
