export async function runWorkerSnapshotChecks() {
    const { createLifeWorker, configureLifeWorkers } = await import('/js/town.js');
    const check = (value, message) => { if (!value) throw new Error(message); };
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
        const first = await owner.advance(0);
        const compact = await owner.advance(.2);
        const metrics = await owner.metrics();
        check(metrics.advanceCalls === 2 && metrics.helperSteps === 0, 'A sole owner should skip all helper calls');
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
        check(supply.visitors.some(v => v.site === 'market' && v.cargo === 2) && supply.cars.length === 80,
            'Supply truck should have a separate visitor slot');
        await owner.configure('traffic', 0);
        check((await owner.advance(0)).visitors.length === 0 && supply.visitors.length > 0,
            'Hidden visitors were retained or an earlier packet was modified');
        return metrics;
    } finally {
        owner.terminate();
        if (previous !== 1) await configureLifeWorkers(previous);
    }
}
