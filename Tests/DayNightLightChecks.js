export async function runDayNightLightChecks() {
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const lamps = window.__lights();
    const pause = document.querySelector('[aria-label="Pause or resume simulation"]');
    const check = (v, message) => { if (!v) throw new Error(message); };
    pause.click();
    for (let i = 0; i < 50 && !maplewood.diagnostics().paused; i++) await wait(50);
    check(maplewood.diagnostics().paused, 'Could not pause');
    const setTime = async value => {
        const frames = [], start = performance.now(); let running = true;
        const observe = now => { frames.push(now); if (running) requestAnimationFrame(observe); };
        requestAnimationFrame(observe);
        const input = document.getElementById('time');
        input.value = value; input.dispatchEvent(new Event('input', { bubbles: true }));
        for (let i = 0; i < 100 && maplewood.diagnostics().time !== value; i++) await wait(50);
        check(maplewood.diagnostics().time === value, 'Clock did not update');
        await wait(800); running = false;
        const gaps = frames.slice(1).map((t, i) => t - frames[i]);
        return { elapsed: performance.now() - start, maxFrameGap: Math.max(...gaps) };
    };
    const nightTransition = await setTime(23);
    check(lamps.length > 0 && lamps.every(lamp => lamp.visible && lamp.intensity > 0), 'Night lamps did not illuminate');
    const night = maplewood.capture();
    lamps.forEach(lamp => { lamp.visible = false; }); maplewood.capture();
    lamps.forEach(lamp => { lamp.visible = true; });
    check(maplewood.capture() === night, 'Restored night lighting differs');
    const dayTransition = await setTime(14);
    check(lamps.every(lamp => !lamp.visible && lamp.intensity === 0), 'Day lamps were not excluded');
    const day = maplewood.capture();
    lamps.forEach(lamp => { lamp.visible = true; });
    check(maplewood.capture() === day, 'Zero-intensity lamps changed the full scene framebuffer');
    lamps.forEach(lamp => { lamp.visible = false; });
    pause.click();
    return { fullSceneDayPixelsExact: true, restoredNightPixelsExact: true, nightTransition, dayTransition };
}
