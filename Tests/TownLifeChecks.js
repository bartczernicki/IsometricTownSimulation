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
    const signs = {};
    for (const [id, venue] of world.venues) signs[id] = venue.signs.length;
    check(Object.keys(signs).length >= 15 && Object.values(signs).every(n => n > 0), 'Missing venue signs ' + JSON.stringify(signs));
    const school = world.venues.get('school');
    await change('time', '11', 'input');
    await until(() => school.open, 'School is closed at 11');
    const version = school.signs[0].version;
    await change('time', '0', 'input');
    await until(() => !school.open, 'School is open at midnight');
    check(school.signs[0].version > version && school.doors.every(d => d.closed) &&
        !world.venues.get('hall').open && school.glass.emissiveIntensity < .08, 'Lights or signs ignored closing');
    maplewood.select('school');
    await until(() => get('.venue-details') && get('.story-status').textContent.includes('Closed'), 'Missing school story');
    check(get('.venue-details').textContent.includes('8 AM') && get('.venue-details').textContent.includes('4 PM'), 'School hours');
    get('.story-close').click();
    await until(() => !get('.story-card'), 'Story did not close');
    await change('time', '14', 'input');
    await until(() => school.open && world.venues.get('hall').open, 'Playground failed to reopen');
    check(world.signals.length === 2 && world.signals.every((signal,i) =>
        signal.phase === town.snapshot.signals[i] &&
        signal.axes.every(axis => axis.filter(m => m.emissiveIntensity > 1).length === 1)), 'Signal lights disagree with simulation');
    const { updateStreetLife } = await import('/js/street-life.js');
    updateStreetLife(world, { ...town.snapshot, signals: ['east-amber', 'clear'] }, town.night);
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
