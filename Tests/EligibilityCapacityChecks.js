// The native --decision-capacity fixture exercises the same packed format as a long-running town.
export async function runEligibilityCapacityChecks() {
    const owner = window.__journeyOwner();
    const response = await fetch('/fixtures/eligibility-capacity.json');
    if (!response.ok) throw new Error('Generate Tests/bin/eligibility-capacity.json with --decision-capacity --memory-output');
    const native = await response.text();
    await owner.configure('paused', true);
    const start = performance.now();
    await owner.importMemory(native);
    const loaded = performance.now();
    const first = await owner.eligibility(0, 1);
    const saved = await owner.exportMemory();
    const exported = performance.now();
    if (!first?.options?.length || saved.length > 32000000 || !saved.includes('"packedResidents"'))
        throw new Error('The browser did not retain the packed history');
    await owner.importMemory(saved);
    if (JSON.stringify(await owner.eligibility(0, 1)) !== JSON.stringify(first))
        throw new Error('A browser save changed the recorded draws');
    return { characters:saved.length, options:first.options.length,
        importMs:Math.round(loaded-start), inspectAndExportMs:Math.round(exported-loaded) };
}
