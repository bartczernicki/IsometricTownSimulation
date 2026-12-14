// Use a fresh page with BrowserChecks --uncapped. Observe the real frame loop
// and the owner's normal update cadence without manually advancing either one.
export async function runFrameCosts() {
    const state = window.__renderState();
    const gl = state.renderer.getContext();
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const round = value => Math.round(value * 1000) / 1000;
    const { advance, life, dynamicModels } = state;
    const animate = life.animate, update = dynamicModels.update, upload = gl.bufferSubData;
    let stats;
    // Count only transfers actually submitted to WebGL. A smaller draw count
    // alone does not reduce the size of an instance buffer upload.
    gl.bufferSubData = function (target, offset, data, start, length) {
        if (stats && target === gl.ARRAY_BUFFER)
            stats.bytes += data.BYTES_PER_ELEMENT ? (length || data.length - (start || 0)) * data.BYTES_PER_ELEMENT : data.byteLength;
        return upload.apply(this, arguments);
    };
    function timed(fn, key) {
        return function () {
            const start = performance.now();
            const result = fn.apply(this, arguments);
            if (stats) stats[key] += performance.now() - start;
            return result;
        };
    }
    life.animate = timed(animate, 'animate');
    dynamicModels.update = timed(update, 'batch');
    state.advance = async seconds => {
        const start = performance.now(), sample = stats;
        const result = await advance(seconds);
        if (sample && sample === stats) sample.latency.push(performance.now() - start);
        return result;
    };
    const percentile = (values, p) => round(values.sort((a, b) => a - b)[Math.ceil(values.length * p) - 1]);
    async function sample(workers) {
        await wait(2500);
        const before = await maplewood.lifeMetrics();
        const a = maplewood.diagnostics(), start = performance.now();
        const gaps = [];
        let last, frame, heap = performance.memory?.usedJSHeapSize, growth = 0, drops = 0;
        const record = now => {
            if (last !== undefined) gaps.push(now - last);
            last = now;
            // Heap decreases indicate possible collections. Growth between
            // samples is a lower bound and excludes the simulation worker.
            if (heap !== undefined) {
                const next = performance.memory.usedJSHeapSize;
                if (next < heap) drops++;
                else growth += next - heap;
                heap = next;
            }
            frame = requestAnimationFrame(record);
        };
        const s = stats = { bytes: 0, batch: 0, animate: 0, latency: [] };
        frame = requestAnimationFrame(record);
        try { await wait(5000); }
        finally { cancelAnimationFrame(frame); stats = null; }
        const b = maplewood.diagnostics(), seconds = (performance.now() - start) / 1000;
        const after = await maplewood.lifeMetrics(), frames = b.frames - a.frames;
        if (document.hidden || b.errors.length || !frames || !s.latency.length || b.elapsed <= a.elapsed ||
            (after?.activeWorkers ?? 0) !== workers || (before?.activeWorkers ?? 0) !== workers ||
            before?.workloadRevision !== after?.workloadRevision || b.weather !== a.weather)
            throw new Error('Frame workload changed or stopped during measurement');
        const perStep = key => after ? round((after[key] - before[key]) / Math.round(20 * (after.elapsed - before.elapsed))) : null;
        return { workers, fps: round(frames / seconds), p95: percentile(gaps, .95), p99: percentile(gaps, .99),
            pace: round((b.elapsed - a.elapsed) / seconds), advanceMs: percentile(s.latency, .5),
            simulation: perStep('simulationMilliseconds'), helpers: perStep('helperMilliseconds'),
            serialize: perStep('serializationMilliseconds'), decode: perStep('decodeMilliseconds'),
            poses: b.poseBatches - a.poseBatches, calls: b.drawCalls, uploadKiB: round(s.bytes / frames / 1024),
            animateMs: round(s.animate / frames), batchMs: round(s.batch / frames),
            heapGrowthMiB: heap === undefined ? null : round(growth / 1048576), drops,
            tier: maplewood.renderQuality().tier, weather: b.weather, people: b.people, cars: b.vehicles };
    }
    try {
        if (!state.ownerWorker) return [await sample(0)];
        if (window.__oneWorker) return [await sample(1)];
        const module = await import('/js/town.js');
        const rows = [await sample(1)];
        await module.configureLifeWorkers(4);
        rows.push(await sample(4));
        return rows;
    } finally {
        state.advance = advance;
        gl.bufferSubData = upload;
        life.animate = animate;
        dynamicModels.update = update;
        if (state.ownerWorker) await (await import('/js/town.js')).configureLifeWorkers(1);
    }
}
