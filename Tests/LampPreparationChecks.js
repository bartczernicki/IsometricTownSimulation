// This fixture instruments the real WebGL
// renderer, including the fallback on devices without parallel compilation.
export async function runLampPreparationChecks() {
    const state = window.__renderState(), { renderer, lampLights } = state;
    const check = (value, message) => { if (!value) throw new Error(message); };
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const until = async (test, message) => {
        const deadline = performance.now() + 10000;
        while (!test()) {
            check(performance.now() < deadline, message);
            await wait(20);
        }
    };
    const setTime = async hour => {
        const field = document.getElementById('time');
        field.value = hour;
        field.dispatchEvent(new Event('input', { bubbles: true }));
        await until(() => state.litHour === hour, 'Clock did not render');
    };
    const pause = document.querySelector('[aria-label="Pause or resume simulation"]');
    pause.click();
    await until(() => state.snapshot.paused, 'Could not pause');
    // Dawn already uses lamps. Begin in daylight with preparation pending.
    await setTime(12);
    await until(() => !state.lampsCompiling, 'Dawn lighting never settled');
    state.lampsPrepared = false;
    const allowed = renderer.extensions.has('KHR_parallel_shader_compile');
    const compile = renderer.compile, has = renderer.extensions.has;
    const target = renderer.getRenderTarget(), planes = renderer.clippingPlanes;
    let calls = 0;
    renderer.compile = function (...args) { calls++; return compile.apply(this, args); };
    try {
        await setTime(13);
        check(!state.lampsPrepared && calls === 0, 'Night shaders prepared in daylight');
        await setTime(23);
        const queued = calls;
        check(state.lampsPrepared && (allowed ? queued > 0 : queued === 0), 'Wrong preparation mode');
        check(renderer.getRenderTarget() === target && renderer.clippingPlanes === planes,
            'Preparation changed the scene target or clipping planes');

        // Turn back before the driver necessarily finishes. A late completion
        // must not switch the lamps on after a second time change.
        await setTime(14);
        await until(() => !state.lampsCompiling, 'Night lighting never settled');
        check(lampLights.every(light => !light.visible && !light.intensity), 'Stale lamps after rewind');
        await setTime(23);
        check(calls === queued && lampLights.every(light => light.visible && light.intensity > 0),
            'Repeat nightfall prepared again or missed a light');
        await wait(300);
        const frames = state.frames;
        await wait(300);
        check(state.frames === frames, 'Paused lamp preparation kept rendering');

        await setTime(12);
        state.lampsPrepared = false;
        renderer.extensions.has = name => name !== 'KHR_parallel_shader_compile' && has.call(renderer.extensions, name);
        await setTime(23);
        check(calls === queued && !state.lampsCompiling && lampLights.every(light => light.visible),
            'Unsupported drivers must draw directly');
        check(renderer.getContext().getError() === 0, 'WebGL error during light switch');
        return { parallel: allowed, queued, rewind: true, idle: true, fallback: true };
    } finally {
        renderer.compile = compile;
        renderer.extensions.has = has;
        pause.click();
    }
}
