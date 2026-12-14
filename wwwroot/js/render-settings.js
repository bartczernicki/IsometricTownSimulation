const storageKey = 'maplewood-render-quality';
export function loadQuality() {
    try {
        const saved = localStorage.getItem(storageKey);
        if (saved === 'full' || saved === 'efficient') return saved;
    } catch { /* Private browsing can block preferences. */ }
    return 'auto';
}

export function changeQuality(state, value) {
    if (!['full', 'efficient', 'auto'].includes(value)) throw new Error('Unknown render detail setting.');
    state.quality = value;
    state.autoTier = state.narrow ? 1 : 0;
    state.trial = null;
    state.noGainAt = 0;
    resetQualitySample(state);
    state.resize();
    try { localStorage.setItem(storageKey, value); } catch { /* Session only. */ }
}

// Probe the formats Three uses for this scene target. MAX_SAMPLES alone does
// not account for half-float color attachments or the depth buffer.
export function supportedSceneSamples(gl) {
    try {
        const info = gl.getExtension('WEBGL_debug_renderer_info');
        // Software rasterizers can expose MSAA at a very high CPU cost.
        if (info && /swiftshader|llvmpipe|softpipe|lavapipe|software rasterizer|microsoft basic render/i
            .test(gl.getParameter(info.UNMASKED_RENDERER_WEBGL))) return [];
        const levels = format => gl.getInternalformatParameter(gl.RENDERBUFFER, format, gl.SAMPLES);
        const color = levels(gl.RGBA16F), depth = levels(gl.DEPTH_COMPONENT24);
        return [4, 2].filter(n => color?.includes(n) && depth?.includes(n));
    } catch {
        return [];
    }
}

export function sceneSamples(levels, pixels, tier, compact, memory) {
    if (tier !== 0 || memory <= 2) return 0;
    const limited = compact || memory <= 4;
    // RGBA16F + depth uses approximately 12 bytes per sample. Budget at
    // most 24 MiB for phones, tablets and low-memory devices, 96 MiB otherwise.
    const budget = (limited ? 24 : 96) * 1024 * 1024;
    return levels.find(n => (!limited || n <= 2) && n * pixels * 12 <= budget) ?? 0;
}

export function sizeRenderer(state, width, height) {
    const {renderer, composer, sun, ao, bloom, quality} = state;
    const narrow = width <= 700 || height <= 500;
    const tier = quality === 'efficient' ? 2 : quality === 'full' ? 0 : state.autoTier;
    const ratio = Math.min(window.devicePixelRatio, narrow ? 1.25 : 1.5) * [1, .9, .75, .625][tier];
    if (renderer.getPixelRatio() !== ratio) {
        renderer.setPixelRatio(ratio);
        composer.setPixelRatio(ratio);
    }
    if (width !== state.renderWidth || height !== state.renderHeight) {
        renderer.setSize(width, height);
        composer.setSize(width, height);
        state.renderWidth = width;
        state.renderHeight = height;
    }
    const target = composer.readBuffer;
    const levels = state.sampleLevels ??= supportedSceneSamples(renderer.getContext());
    const compact = narrow || matchMedia('(pointer: coarse)').matches;
    const samples = sceneSamples(levels, target.width * target.height, tier, compact, navigator.deviceMemory);
    if (target.samples !== samples) {
        target.dispose();
        target.samples = samples;
        target.resolveDepthBuffer = false;
    }
    ao.enabled = tier === 0 && width >= 900;
    bloom.enabled = tier < 3;
    const size = tier === 3 ? 512 : tier >= 2 || narrow ? 1024 : 2048;
    if (sun.shadow.mapSize.x !== size) {
        sun.shadow.map?.dispose();
        sun.shadow.map = null;
        sun.shadow.mapSize.set(size, size);
        renderer.shadowMap.needsUpdate = true;
    }
}

export function resetQualitySample(state) {
    state.sampleStart = 0;
    state.sampleFrames = state.slow = state.fast = 0;
}

// Work in one-second windows. A long recovery interval prevents repeated
// postprocessing target allocations when hovering around the frame budget.
export function sampleQuality(state, now) {
    if (state.quality !== 'auto' || state.snapshot.paused || document.hidden) return;
    if (!state.sampleStart) {
        state.sampleStart = now;
        state.sampleFrames = 0;
        return;
    }
    const elapsed = now - state.sampleStart;
    state.sampleFrames++;
    if (elapsed < 1000) return;
    const interval = elapsed / state.sampleFrames;
    state.sampleStart = now;
    state.sampleFrames = 0;
    // Some displays cap requestAnimationFrame at 30 Hz. If a cheaper tier
    // buys no time, put the detail back and wait for a real change in load.
    if (state.trial) {
        state.trial.samples.push(interval);
        if (state.trial.samples.length < 3) return;
        const { from, samples } = state.trial;
        state.trial = null;
        if (samples.sort((a,b) => a-b)[1] >= from * .94) {
            state.autoTier--;
            state.noGainAt = from;
            state.resize();
            return;
        }
    }
    if (state.noGainAt && interval > state.noGainAt * .8 && interval < state.noGainAt * 1.2) return;
    state.noGainAt = 0;
    state.slow = interval > (state.narrow ? 36 : 23) ? state.slow + 1 : 0;
    state.fast = interval < (state.narrow ? 25 : 18.5) ? state.fast + 1 : 0;
    if (state.slow >= 3 && state.autoTier < 3) {
        state.trial = { from: interval, samples: [] };
        state.autoTier++;
    }
    else if (state.fast >= 12 && state.autoTier > 0) state.autoTier--;
    else return;
    resetQualitySample(state);
    state.resize();
}
