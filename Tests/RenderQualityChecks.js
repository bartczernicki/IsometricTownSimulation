import { sampleQuality, resetQualitySample, sceneSamples, supportedSceneSamples } from '/js/render-settings.js';

export function runSceneSampleChecks() {
    const check = (v, message) => { if (!v) throw new Error(message); };
    const probe = (color, depth, device) => supportedSceneSamples({
        RGBA16F: 1, DEPTH_COMPONENT24: 2,
        getExtension: () => device ? { UNMASKED_RENDERER_WEBGL: 3 } : null,
        getParameter: () => device,
        getInternalformatParameter: (_, format) => format === 1 ? color : depth
    });
    const levels = probe(new Int32Array([8, 4, 2]), new Int32Array([2, 4]));
    check(levels.join() === '4,2', 'Renderer identity must be optional');
    check(!probe([4], [2]).length && !probe(null, [4]).length, 'Unsupported framebuffer samples');
    check(probe([4, 2], [2]).join() === '2', 'Both color and depth support are required');
    check(!probe([4, 2], [4, 2], 'ANGLE (Google, SwiftShader Device)').length, 'Software MSAA');
    check(!supportedSceneSamples({ getExtension() { throw new Error('Unavailable'); } }).length,
        'A failed capability query must fall back safely');
    const phone = 390 * 844 * 1.25 ** 2;
    check(sceneSamples(levels, phone, 0, true, 8) === 2 &&
        !sceneSamples([4], phone, 0, true, 8) && !sceneSamples(levels, 1100000, 0, true, 8),
        'Phone sample and memory limits');
    check(!sceneSamples(levels, phone, 0, false, 2) && sceneSamples(levels, phone, 0, false, 4) === 2 &&
        !sceneSamples(levels, 1920 * 1080, 0, false, 4), 'Low-memory limits');
    check(sceneSamples(levels, 1920 * 1080, 0, false) === 4 &&
        sceneSamples(levels, 2560 * 1440, 0, false) === 2 &&
        !sceneSamples(levels, 3840 * 2160, 0, false), 'Physical pixel budget');
    for (const tier of [1, 2, 3]) check(!sceneSamples(levels, phone, tier, false, 8), 'MSAA in reduced tier ' + tier);
    return { sharedFormats: true, memoryLimits: true, softwareFallback: true, adaptiveTiers: true };
}

export function runAutoQualityChecks() {
    const check = (v, message) => { if (!v) throw new Error(message); };
    const simulate = (narrow, intervals, quality = 'auto') => {
        const snapshot = Object.freeze({ paused: false, speed: 4, people: 300, cars: 80 });
        const changes = [];
        const state = { snapshot, narrow, quality, autoTier: narrow ? 1 : 0, resize: () => changes.push(state.autoTier) };
        resetQualitySample(state);
        let now = 1;
        sampleQuality(state, now);
        for (const [seconds, fps] of intervals)
            for (let i = 0; i < seconds * fps; i++) sampleQuality(state, now += 1000 / fps);
        check(state.snapshot === snapshot, 'Auto changed simulation settings');
        return changes.join(',');
    };
    check(simulate(false, [[2, 20], [20, 60]]) === '', 'Brief stalls changed the quality');
    check(simulate(false, [[25, 30]]) === '1,0', 'Capped screen failed to restore quality or kept oscillating');
    check(simulate(true, [[10, 30]]) === '', 'Phone failed to hold steady at 30 Hz');
    check(simulate(false, [[4, 20], [20, 60]]) === '1,0', 'Slow frames and recovery did not change detail');
    check(simulate(true, [[4, 15], [5, 30]]) === '2', 'Useful phone improvement was discarded');
    for (const manual of ['full', 'efficient'])
        check(simulate(false, [[15, 15]], manual) === '', 'Auto overrode ' + manual);
    return { transientStall: true, cappedScreen: true, recovery: true, phone: true, manual: true };
}

export async function runRenderQualityChecks() {
    const check = (v, message) => { if (!v) throw new Error(message); };
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const control = document.getElementById('quality');
    const pause = document.querySelector('[aria-label="Pause or resume simulation"]');
    check(control && pause, 'Quality and pause controls are missing');
    pause.click(); await wait(1200);
    check(maplewood.diagnostics().paused, 'Simulation did not pause');
    const preference = control.value;
    control.value = 'full'; control.dispatchEvent(new Event('change', { bubbles: true }));
    await wait(500);
    const state = window.__renderState(), target = state.composer.readBuffer, levels = state.sampleLevels;
    const compact = state.narrow || matchMedia('(pointer: coarse)').matches;
    const original = maplewood.renderQuality(), baseline = maplewood.capture();
    check(target === state.composer.readBuffer && original.samples ===
        sceneSamples(levels, target.width * target.height, 0, compact, navigator.deviceMemory), 'Unstable scene target');
    try {
        state.sampleLevels = [];
        state.resize();
        check(!maplewood.renderQuality().samples && maplewood.capture().length > 500 &&
            state.renderer.getContext().getError() === 0, 'Single-sample fallback failed');
    } finally {
        state.sampleLevels = levels;
        state.resize();
    }
    control.value = 'efficient'; control.dispatchEvent(new Event('change', { bubbles: true }));
    await wait(800);
    const efficient = maplewood.renderQuality();
    check(efficient.quality === 'efficient' && efficient.pixelRatio === original.pixelRatio * .75 &&
        !efficient.ao && !efficient.samples && efficient.shadowSize === 1024, 'Efficient settings not applied');
    control.value = 'full'; control.dispatchEvent(new Event('change', { bubbles: true }));
    await wait(1200);
    const restored = maplewood.renderQuality();
    check(JSON.stringify(restored) === JSON.stringify(original), 'Full settings not restored');
    const image = maplewood.capture();
    check(image === baseline, 'Full-quality framebuffer did not restore exactly');
    control.value = preference; control.dispatchEvent(new Event('change', { bubbles: true }));
    pause.click();
    return { original, efficient, restored, fullFramebufferRestored: true };
}
