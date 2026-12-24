export async function runWorkerSnapshotChecks() {
    const { createLifeWorker, configureLifeWorkers } = await import('/js/town.js');
    const check = (value, message) => { if (!value) throw new Error(message); };
    const { WorkerSnapshots } = await import('/js/worker-snapshots.js');
    const stream = new WorkerSnapshots();
    stream.decode(JSON.stringify({ layout: {}, cars: [{ id: 0, kind: 'bicycle', ownerId: 85 }], neighbors: [] }));
    const blocked = stream.decode(JSON.stringify({ sequence: 1, neighbors: [],
        cars: [[0, 0, 0, 0, 'Following traffic', true, 0, [85], false, 1, 9]] })).cars[0];
    check(blocked.frustrated && blocked.driving && !blocked.boarding && !blocked.responding && blocked.occupants[0] === 85,
        'A traffic gesture must preserve rider and light state');
    const previous = maplewood.diagnostics().poseWorkers + 1;
    const owner = await createLifeWorker();
    try {
        await configureLifeWorkers(1);
        const start = async seed => {
            await owner.initialize(seed);
            await owner.configure('traffic', 80);
            await owner.configure('people', 300);
        };
        await start(2046);
        check(JSON.parse(await owner.exportMemory()).randomness === .5,
            'A fresh worker should use the default behavioral randomness of 0.5');
        const first = await owner.advance(0);
        const compact = await owner.advance(.2);
        const metrics = await owner.metrics();
        check(metrics.advanceCalls === 2 && metrics.helperSteps === 0, 'A sole owner should skip all helper calls');
        check(metrics.helperMilliseconds === 0 && Number.isFinite(metrics.advanceMilliseconds) &&
            metrics.simulationMilliseconds === metrics.advanceMilliseconds && Number.isFinite(metrics.serializationMilliseconds),
            'Missing or inconsistent worker timing metrics');
        check(metrics.snapshotBytes === metrics.firstSnapshotBytes + metrics.lastSnapshotBytes &&
            metrics.maxUpdateBytes === metrics.lastSnapshotBytes && metrics.debugUpdates === 0,
            'Snapshot metrics should cover one full frame and one ordinary update');
        check(metrics.firstSnapshotBytes > metrics.lastSnapshotBytes && metrics.lastSnapshotBytes < 85000,
            'Ordinary update exceeds transport budget');
        check(compact !== first && compact.cars[0] !== first.cars[0] && compact.neighbors[0] !== first.neighbors[0],
            'A new update modified an older snapshot');
        // The same step as the first request produces the uncompressed authoritative reference.
        await start(2046);
        const full = await owner.advance(.2);
        if (JSON.stringify(compact) !== JSON.stringify(full)) {
            const difference = Object.keys(full).find(k => JSON.stringify(compact[k]) !== JSON.stringify(full[k]));
            const i = Array.isArray(full[difference]) ? full[difference].findIndex((v,j) =>
                JSON.stringify(v) !== JSON.stringify(compact[difference]?.[j])) : -1;
            const value = s => JSON.stringify(i < 0 ? s[difference] : s[difference]?.[i]);
            throw new Error(`Compact mismatch in ${difference}[${i}] ${value(compact)} vs ${value(full)}`);
        }
        await owner.configure('debug', 'intentions');
        const debug = (await owner.advance(0)).debug;
        check(debug?.mode === 'intentions' && debug === (await owner.advance(.1)).debug, 'Missing or duplicated debug data');
        await owner.configure('debug', 'none');
        check((await owner.advance(0)).debug === null, 'Disabled overlay was retained');
        await owner.configure('people', 0);
        check((await owner.advance(0)).neighbors.every(n => !n.active), 'Old density leaked into a new update');
        await start(1946);
        const next = await owner.advance(0);
        check(JSON.stringify(next.neighbors[0].appearance) !== JSON.stringify(first.neighbors[0].appearance),
            'Seed replacement retained old identities');
        check((await owner.advance(.1)).neighbors[0].appearance === next.neighbors[0].appearance, 'Wrong seed metadata');
        await owner.configure('time', 5);
        const supply = await owner.advance(.2);
        const truck = supply.visitors.find(v => v.site === 'market');
        check(supply.cars.length === 80 && truck?.id >= supply.cars.length,
            'Supply truck should have a separate visitor slot');
        check(Number.isInteger(truck.cargo) && truck.cargo >= 1 && truck.cargo <= 4 && truck.cargo === truck.totalCargo,
            'Incoming supply truck should carry its entire manifest');
        await owner.configure('traffic', 0);
        check((await owner.advance(0)).visitors.length === 0 && supply.visitors.length > 0,
            'Hidden visitors were retained or an earlier packet was modified');
        const report = await owner.inspect('person-0');
        check(report?.id === 'person-0' && report.sections.some(s => s.rows.some(r => r.label && r.value)),
            'Worker inspection lost nested report rows');
        check(await owner.inspect('parked-92') === null, 'Scenery should have no inspection report');

        const counts = await owner.crowds('[0,0,1,"4",0,1,10,0,1]', 1, 3);
        check(JSON.stringify(counts) === '[2,1]', 'Worker lost numeric inputs or crowd slice order');
        const missing = await owner.crowds('null', 0, 0).then(() => '', error => error.message);
        check(missing.includes('Crowding observations are missing.'), 'Missing observations should be rejected');

        await owner.configure('weather', 'rain');
        const shower = (await owner.advance(.25)).moments.find(m => m.kind === 'rain');
        check(shower && (await owner.incidents()).some(i => i.id === shower.id && i.resolved === false),
            'Missing active rain incident');
        const visit = await owner.pauseForMoment(shower.id);
        check(visit?.townEvent === true && visit.title === shower.title && visit.facing === null,
            'Worker lost rain visit details');
        await owner.configure('clearWeather', true);
        await owner.configure('paused', false);
        check(await owner.pauseForMoment(shower.id) === null, 'Expired shower should have no visit');
        return metrics;
    } finally {
        owner.terminate();
        if (previous !== 1) await configureLifeWorkers(previous);
    }
}
