// BrowserChecks injects __renderState into the test page only.
export async function runTownLifeChecks() {
    const town = window.__renderState(), { world } = town;
    const get = selector => document.querySelector(selector);
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const until = async (fn, message) => {
        const start = performance.now();
        while (!fn()) {
            check(performance.now() - start < 6000, message);
            await new Promise(resolve => setTimeout(resolve, 50));
        }
    };
    async function change(id, value, event = 'change') {
        if (!get('#' + id)) get('.icon-button').click();
        await until(() => get('#' + id), 'Missing ' + id);
        const field = get('#' + id);
        field.value = value;
        field.dispatchEvent(new Event(event, { bubbles: true }));
    }
    if (!town.snapshot.paused) get('.view-dock button').click();
    await until(() => town.snapshot.paused, 'Cannot pause');
    const before = town.snapshot.elapsed;
    const THREE = await import('three');
    const { createFountainDisplay } = await import('/js/fountain.js');
    const display = createFountainDisplay(new THREE.Group(), new THREE.Vector3(), {status:'Idle'});
    let scheduleCalls = 0;
    const schedule = (...args) => {
        scheduleCalls++;
        return town.fountainClock(...args);
    };
    const clock = (time, elapsed, revision = 0, reduced = false) =>
        display.update({time,elapsed}, elapsed, schedule, revision, reduced);
    const { spray } = display;
    clock(23.99, 20);
    check(!spray.visible, 'Fountain show started between hours');
    clock(.01, 20.57);
    check(spray.visible, 'Fountain missed midnight');
    clock(.08, 22.57);
    const frame = spray.instanceMatrix.version;
    const top = () => Math.max(...spray.instanceMatrix.array.filter((_,i) => i % 16 === 13));
    check(top() > 5 && spray.instanceMatrix.array.every(Number.isFinite), 'No crown of jets over the square');
    clock(.08, 22.57);
    check(spray.instanceMatrix.version === frame, 'Paused fountain moved');
    clock(.115, 23.57);
    check(spray.instanceMatrix.version > frame, 'Fountain did not animate');
    check(scheduleCalls === 2, 'Repeated schedule checks between clock transitions');
    clock(10, 23.57, 1);
    clock(10, 29.57, 1);
    check(spray.visible && top() > 5, 'Fountain crown faded too soon');
    clock(10, 31.56, 1);
    check(spray.visible, 'Water display cut short on a held hour');
    clock(10, 31.57, 1);
    check(!spray.visible, 'Water display lasted longer than eight seconds');
    clock(10, 32, 1);
    check(!spray.visible, 'Held hour restarted the display');
    clock(8, 32, 2);
    check(spray.visible, 'Clock preset missed the display');
    clock(8.5, 32, 3);
    check(!spray.visible, 'Clock jump kept the old display');
    clock(9, 33, 4, true);
    const reducedFrame = spray.instanceMatrix.version;
    clock(9, 36, 4, true);
    check(spray.visible && top() > 5 && spray.instanceMatrix.version === reducedFrame, 'Reduced-motion fountain moved');
    clock(9, 41, 4, true);
    check(!spray.visible, 'Reduced motion changed the display duration');
    spray.geometry.dispose();
    spray.material.dispose();
    spray.dispose();
    const signs = {};
    for (const [id, venue] of world.venues) signs[id] = venue.signs.length;
    const publicPlaces = ['school','hall','library','post','station','police'];
    check(Object.keys(signs).length >= 15 && publicPlaces.every(id => signs[id] === 0 &&
        world.venues.get(id).boards.length === 0) && Object.entries(signs).every(([id,n]) => publicPlaces.includes(id) || n > 0),
        'Unexpected venue signs ' + JSON.stringify(signs));
    const school = world.venues.get('school'), pharmacy = world.venues.get('pharmacy');
    await change('time', '11', 'input');
    await until(() => school.open && pharmacy.open, 'School or pharmacy is closed at 11');
    const version = pharmacy.signs[0].version;
    await change('time', '0', 'input');
    await until(() => !school.open, 'School is open at midnight');
    check(world.fountain.spray.visible, 'Town clock did not start the midnight display');
    check(!pharmacy.open && pharmacy.signs[0].version > version && school.doors.every(d => d.closed) &&
        !world.venues.get('hall').open && school.glass.emissiveIntensity < .08, 'Lights or signs ignored closing');
    maplewood.select('school');
    await until(() => get('.venue-details') && get('.story-status').textContent.includes('Closed'), 'Missing school story');
    check(get('.venue-details').textContent.includes('8 AM') && get('.venue-details').textContent.includes('4 PM'), 'School hours');
    get('.story-close').click();
    await until(() => !get('.story-card'), 'Story did not close');
    await change('time', '14', 'input');
    await until(() => school.open && world.venues.get('hall').open, 'Playground failed to reopen');
    check(world.signals.length === 4 && world.signals.every((signal,i) =>
        signal.phase === town.snapshot.signals[i] &&
        signal.axes.every(axis => axis.filter(m => m.emissiveIntensity > 1).length === 1)), 'Signal lights disagree with simulation');
    const { updateStreetLife } = await import('/js/street-life.js');
    updateStreetLife(world, { ...town.snapshot, signals: ['east-amber', 'clear', 'east-west', 'north-south'] }, town.night);
    check(world.signals[0].axes[1][1].emissiveIntensity > 1 && world.signals[0].axes[0][0].emissiveIntensity > 1 &&
        world.signals[1].axes.every(axis => axis[0].emissiveIntensity > 1), 'Amber or all-red indication is incorrect');
    const pump = world.pumps[0];
    updateStreetLife(world, { ...town.snapshot, service: { phase:'filling', pumpX:pump.x, progress:.5 } }, town.night);
    check(pump.amount === '06.00' && pump.nozzle.position.z > 2 && world.pumps[1].time < 0, 'Wrong meter or hose');
    updateStreetLife(world, town.snapshot, town.night);
    check(pump.nozzle.position.z < .2, 'Hose did not retract');
    const instances = {};
    for (const mode of ['traffic','social','events','occupancy','intentions','perception','navigation']) {
        await change('debug', mode);
        await until(() => town.debugView?.mode === mode && town.lensFocus !== null && get('.lens-legend'), 'Lens ' + mode);
        const mesh = town.debugGroup;
        instances[mode] = mesh.geometry.instanceCount;
        check(mesh.material.depthTest && !mesh.material.depthWrite && mesh.geometry.isInstancedBufferGeometry, 'Floating lens ' + mode);
        check(mode === 'events' || mode === 'social' || instances[mode] > 1, 'Empty lens ' + mode);
        const r = get('.lens-legend').getBoundingClientRect();
        check(r.left >= 0 && r.top >= 0 && r.right <= innerWidth + 1 && r.bottom <= innerHeight, 'Legend clipped');
        if (mode === 'navigation') {
            const line = town.debugView.lines.find(l => l.kind === 'lane' && Math.abs(l.x1) < 22 && Math.abs(l.z1) < 22);
            const p = town.camera.position.clone().set((line.x1 + line.x2) / 2, .46, (line.z1 + line.z2) / 2).project(town.camera);
            const { inspectLens } = await import('/js/developer-lens.js');
            inspectLens(town, { pointerType: 'touch', clientX: (1+p.x)*innerWidth/2, clientY: (1-p.y)*innerHeight/2 });
            const tip = get('.lens-tip');
            check(tip && !tip.hidden && tip.textContent === line.label, 'Touch label must identify the nearest lane');
            const bounds = tip.getBoundingClientRect();
            check(bounds.left >= 0 && bounds.right <= innerWidth && bounds.top >= 0 && bounds.bottom <= innerHeight, 'Touch label clipped');
        }
        if (mode === 'perception' || mode === 'traffic') {
            const id = mode === 'traffic' ? 'car-0' : town.debugView.markers.find(m => world.storiesById.get(m.subject)?.object.visible).subject;
            maplewood.select(id);
            await until(() => town.focusIndex >= 0 && get('.story-close'), 'No focus for ' + id);
            const ink = town.debugGroup.geometry.attributes.ink;
            check(ink.getW(town.focusIndex) === 1, 'Selection was dimmed');
            get('.story-close').click();
            await until(() => !town.selected && town.focusIndex === -1, 'Selection was retained');
        }
    }
    get('.lens-legend button').click();
    await until(() => !town.debugGroup && !get('.lens-legend') && !get('.lens-tip'), 'Lens not released');
    check(town.snapshot.elapsed === before, 'Inspection advanced the clock');
    return { signs, instances };
}
