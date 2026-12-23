// Run with --local. Keep time fixed between calls to compare the renderer's
// compact packet with the public full snapshot for exactly the same town.
export async function runLocalSnapshotChecks() {
    const { suspendSimulation, resumeSimulation } = await import('/js/town.js');
    const state = window.__renderState();
    if (state.ownerWorker) throw new Error('LocalSnapshotChecks requires --local');
    if (document.getElementById('randomness')?.valueAsNumber !== .5)
        throw new Error('The behavioral randomness slider should start at 0.5');
    await suspendSimulation();
    const original = state.dotnet.invokeMethodAsync;
    let packet;
    state.dotnet.invokeMethodAsync = async function (method, ...args) {
        const result = await original.call(this, method, ...args);
        if (method === 'AdvanceLocalRenderer') packet = result;
        return result;
    };
    try {
        const encode = new TextEncoder(), runs = [];
        const retained = await state.advance(0), saved = JSON.stringify(retained);
        for (let run = 0; run < 3; run++) {
            let compactMs = 0, fullMs = 0, maxBytes = 0;
            for (let i = 0; i < 30; i++) {
                await state.advance(.05);
                let compact, full;
                // Alternate which transport goes first to balance warm caches.
                for (const small of [i % 2 === 0, i % 2 !== 0]) {
                    const start = performance.now();
                    if (small) {
                        compact = await state.advance(0);
                        compactMs += performance.now() - start;
                    } else {
                        full = await state.dotnet.invokeMethodAsync('Advance', 0);
                        fullMs += performance.now() - start;
                    }
                }
                if (JSON.stringify(compact) !== JSON.stringify(full))
                    throw new Error('Local renderer diverged at ' +
                        Object.keys(full).filter(k => JSON.stringify(full[k]) !== JSON.stringify(compact[k])).join(', '));
                if (!packet || JSON.parse(packet).layout) throw new Error('Local update repeated static metadata');
                maxBytes = Math.max(maxBytes, encode.encode(packet).byteLength);
            }
            if (maxBytes > 85000) throw new Error('Oversized local packet ' + maxBytes);
            runs.push({ compactMs: compactMs / 30, fullMs: fullMs / 30, maxBytes });
        }
        if (JSON.stringify(retained) !== saved) throw new Error('Local snapshot changed after reuse');
        return { runs };
    } finally {
        state.dotnet.invokeMethodAsync = original;
        resumeSimulation();
    }
}
