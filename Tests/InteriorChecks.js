// Exercise the actual Blazor story controls and inspect the same Three objects
// the canvas uses. Run in a fresh desktop, phone or local-owner browser session.
export async function runInteriorChecks() {
    const state = window.__renderState(), { world, visits, camera, controls } = state;
    const ui = selector => document.querySelector(selector);
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const wait = ms => new Promise(resolve => setTimeout(resolve,ms));
    async function until(test, message) {
        const end = performance.now() + 9000;
        while (!test()) { check(performance.now() < end, message); await wait(24); }
    }
    function set(id, value) {
        const el = ui('#' + id);
        el.value = value;
        el.dispatchEvent(new Event('input', { bubbles: true }));
    }
    ui('.cycle-button[aria-pressed="true"]')?.click();
    set('people',300);
    await until(() => state.snapshot.neighbors[299].active, 'Population did not settle');
    set('time',22);
    ui('.icon-button').click();
    await until(() => state.snapshot.time === 22 && state.snapshot.apartments.some(a => a.sleeping), 'Expected sleepers');
    ui('.view-dock button').click();
    await until(() => state.snapshot.paused && state.snapshot === state.environmentSnapshot, 'Pause did not settle');
    const elapsed = state.snapshot.elapsed;
    const reduced = state.reducedMotion;
    state.reducedMotion = {matches:true};
    const canvas = state.renderer.domElement;
    const THREE = await import('three');
    let windows = 0;
    // Look straight through each pane and its surrounding shell. Also
    // trace from the sidewalk to one real station in each furnished room.
    for (const [id, x, z, expected] of [['place-7',1.9,1.14,4], ['place-8',1.97,.19,14],
        ['place-3',.42,-.23,2], ['place-4',.96,.24,2], ['place-5',1.33,-.23,2],
        ['place-6',1.38,.65,3], ['school',3.78,2.95,10],
        ['place-13',4.41,1.36,4], ['market',1.98,2.24,7],
        ['place-10',2.08,2.65,10], ['place-11',2.08,2.65,10], ['place-12',2.08,2.65,10],
        ['tavern',-3.54,.37,2], ['press',-3.51,.39,2]]) {
        const room = world.interiors.get(id);
        if (['place-3','place-4','place-5'].includes(id)) {
            const shell = world.envelopes.get(room.model);
            check(shell.h >= room.height && shell.h < 6, 'Expected a single story at ' + id);
        }
        const address = world.apartments.get(room.site)?.windows;
        const objects = [room.model,room.closed,room.display,address].filter(Boolean);
        check(!room.revealed && objects.every(g => g.visible) && room.glass.transparent &&
            room.glass.opacity > 0 && room.glass.opacity < .4 && !room.glass.depthWrite, 'Wrong street view ' + id);
        const before = windows;
        for (const g of objects) g.updateWorldMatrix(true,true);
        // Probe opaque parts of the rear and side walls from straight on
        // and at a grazing angle. Even a single coincident lining face can
        // alternate with the street material when orbiting the camera.
        if (!room.closed) {
            const { width, depth, centerZ, model } = room;
            function probe(x, y, z, nx, nz) {
                const point = model.localToWorld(new THREE.Vector3(x, y, z));
                for (const angle of [0, .85, -.85]) {
                    const direction = new THREE.Vector3(nx + nz * angle, 0, nz - nx * angle)
                        .transformDirection(model.matrixWorld);
                    const eye = point.clone().addScaledVector(direction, -.35);
                    const hits = new THREE.Raycaster(eye, direction, .34, .368).intersectObjects(objects, true);
                    const layers = new Set(hits.map(h => h.object.id + '/' + h.instanceId));
                    check(layers.size === 1 && Math.abs(hits[0].distance - .35) < .001,
                        'Missing or coplanar wall at ' + [id,x,y,z,angle,layers.size]);
                }
            }
            if (!address) probe(.29, 2.26, centerZ - depth/2, 0, 1);
            for (const side of [-1, 1]) {
                probe(side * (width/2 - .13), 2.26, centerZ - depth/2, 0, 1);
                probe(side * width/2, address ? 1.21 : .83, centerZ + .21, -side, 0);
            }
        }
        for (const g of objects) g.traverse(pane => {
            if (pane.material !== room.glass) return;
            const axis = new THREE.Vector3(0,0,-1).transformDirection(pane.matrixWorld);
            const eye = pane.getWorldPosition(new THREE.Vector3()).addScaledVector(axis,-.36);
            const ray = new THREE.Raycaster(eye,axis,0,.69);
            const hits = ray.intersectObjects(objects,true);
            check(hits.length && hits.every(hit => hit.object === pane), 'Opaque surface behind glass ' + id);
            windows++;
        });
        if (address) {
            check(address.material.transparent && !address.material.depthWrite && address.material.opacity < .4,
                'Opaque cottage windows ' + id);
            const matrix = new THREE.Matrix4();
            for (let unit = 0; unit < address.count; unit++) {
                address.getMatrixAt(unit, matrix);
                const axis = new THREE.Vector3(0,0,-1).transformDirection(matrix);
                const eye = new THREE.Vector3().setFromMatrixPosition(matrix).addScaledVector(axis,-.37);
                const hits = new THREE.Raycaster(eye,axis,0,.72).intersectObjects(objects,true);
                check(hits.length && hits.every(h => h.object === address && h.instanceId === unit),
                    'Blocked or unselectable address ' + id + '/' + unit);
                windows++;
            }
        }
        check(windows - before === expected, 'Missing panes at ' + id);
        const eye = room.model.localToWorld(new THREE.Vector3(x,address ? 2.29 : 1.65,room.depth/2 + 1));
        const axis = new THREE.Vector3(0,0,-1).transformDirection(room.model.matrixWorld);
        const ray = new THREE.Raycaster(eye,axis,0,room.depth/2 + 1 - z);
        const hits = ray.intersectObjects(objects,true);
        check(hits.length && hits.every(hit => hit.object.material === room.glass || hit.object === address), 'No view to the seat at ' + id);
    }
    // The police desk and visitors may never claim an empty cell seat. Test
    // with a separate roster so the real people and their visits stay intact.
    const { updateRoster } = await import('/js/indoor-life.js');
    const desk = world.interiors.get('place-6');
    check(desk.site === 'police' && desk.gate && desk.stations.filter(s => s.cell).length === 4, 'Missing holding cell');
    const office = { stations:desk.stations, gate:new THREE.Group() };
    const fixture = { interiors:new Map([['place-6',office]]) };
    const neighbors = ['visitor','worker','prisoner','prisoner','prisoner','prisoner'].map((kind,id) => ({
        id,active:true,inside:true,interaction:{id:'room/place-6',kind,progress:1}
    }));
    const roster = { neighbors, apartments:neighbors.map(() => ({occupied:false})) };
    neighbors[2].interaction.progress = .4;
    updateRoster(fixture,roster);
    check(office.gate.position.x < 0 && office.seats.filter(s => s.station.cell).every(s => s.actor >= 2) &&
        fixture.visits.get(1).slot.station.staff && !fixture.visits.get(0).slot.station.cell, 'Wrong admission');
    neighbors[2].interaction.progress = 1;
    updateRoster(fixture,roster);
    check(office.gate.position.x === 0 && fixture.visits.get(2).kind === 'sitting', 'Cell gate stayed open');
    neighbors[2].inside = false;
    updateRoster(fixture,roster);
    check(!fixture.visits.has(2) && office.seats.filter(s => s.station.cell && s.actor == null).length === 1,
        'Seat stayed occupied after release');
    async function back() {
        check(!ui('.town-return').hidden, 'Back to town is missing');
        ui('.town-return').click();
        await until(() => !state.selected && !state.viewTween && !visits.apartment && !visits.room, 'Could not leave room');
    }
    async function select(id) {
        maplewood.select(id);
        const story = world.storiesById.get(id);
        await until(() => ui('.story-card h2')?.textContent.includes(story.name) && !state.viewTween, 'Missing card for ' + id);
    }

    // Aim at the center of the school's closed envelope. The pick surface
    // stays put through the lift so a resting pointer cannot flicker it shut.
    const school = world.interiors.get('school');
    school.box.getCenter(controls.target);
    camera.position.copy(controls.target);
    camera.position.y += 130;
    camera.position.z += 55;
    camera.zoom = 4;
    camera.updateProjectionMatrix();
    controls.update();
    camera.updateMatrixWorld();
    const rect = canvas.getBoundingClientRect();
    const pointer = { pointerType:'mouse', pointerId:1, isPrimary:true, buttons:0,
        clientX: rect.x+rect.width/2, clientY:rect.y+rect.height/2 };
    canvas.dispatchEvent(new PointerEvent('pointermove',pointer));
    await wait(110);
    check(!visits.room, 'A passing pointer opened the school');
    await until(() => school.progress === 1 && !ui('.building-tip').hidden, 'No school preview');
    check(/closed/i.test(ui('.building-tip').textContent), 'School did not report closing time');
    canvas.dispatchEvent(new PointerEvent('pointerleave',pointer));
    await until(() => !visits.room && !school.revealed, 'Preview stayed open');

    let actors = 0, seen = 0;
    for (const [id,room] of world.interiors) {
        await select(id);
        ui('.story-bottom button').click();
        await until(() => visits.pinned === id && !state.viewTween && room.progress === 1, 'Could not inspect ' + id);
        check(room.revealed && (!room.stations || room.display?.visible), 'Invisible interior ' + id);
        for (const [resident, visit] of room.occupants ?? []) {
            check(state.snapshot.neighbors[resident].inside, 'Phantom guest');
            check(visit.slot?.actor === resident && state.life.people[resident].group.visible, 'Hidden occupant in ' + id);
            actors++;
        }
        await back();
        check(!room.revealed && (room.closed ? room.closed.visible : room.display.visible === room.windowed),
            'Room did not return to street view ' + id);
        seen++;
    }
    check(seen === 20, 'Incomplete set of furnished rooms');
    const { dwelling } = await import('/js/apartment.js');
    const plans = new Set();
    for (const [id, entries] of world.address.byBuilding) {
        if (entries.length !== 48) continue;
        check(entries.filter(e => e.bedrooms === 2).length === 16, 'Apartment mix changed in ' + id);
        for (const entry of entries) {
            const plan = dwelling(world.seed,id,entry.unit);
            check(plan.bedrooms === entry.bedrooms, 'Directory and apartment disagree');
            plans.add(plan.code);
        }
    }
    check(plans.size === 288, 'Repeated apartment design seed');
    const doors = world.address.byBuilding.get('home-3');
    for (const bedrooms of [1,2]) {
        await select('home-3');
        const choice = doors.find(d => d.bedrooms === bedrooms && state.snapshot.apartments[d.residentId].sleeping)
            ?? doors.find(d => d.bedrooms === bedrooms);
        ui('.directory summary').click();
        document.querySelectorAll('.directory button')[choice.unit].click();
        await until(() => visits.apartment?.id === choice.residentId && ui('.dollhouse span')?.textContent, 'Directory did not open home');
        const inside = visits.apartment;
        check(inside.plan.bedrooms === bedrooms && inside.scene.children.length > 3, 'Wrong apartment layout');
        const occupant = state.snapshot.apartments[inside.id];
        check(inside.actor.group.visible === (occupant.occupied && state.snapshot.neighbors[inside.id].interaction?.kind !== 'balcony'),
            'Wrong occupant visibility');
        check(!occupant.sleeping || ui('.dollhouse span').textContent === 'Asleep', 'Sleeper is awake');
        await back();
        check(!ui('.dollhouse') && controls.enabled, 'Apartment controls leaked into town');
    }
    for (const id of ['place-6', 'place-8', 'school']) {
        const picker = ui('select[aria-label="Visit a place"]');
        picker.value = id;
        picker.dispatchEvent(new Event('change', { bubbles:true }));
        await until(() => visits.pinned === id && !state.viewTween &&
            ui('.story-card h2')?.textContent.includes(world.storiesById.get(id).name), 'Places menu failed for ' + id);
        await back();
    }
    check(elapsed === state.snapshot.elapsed && state.snapshot.paused, 'Looking inside changed the clock');
    state.reducedMotion = reduced;
    return { rooms:seen, windows, actors, apartments:2, plans:plans.size, paused:true };
}
