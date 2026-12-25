export async function runDayNightLightChecks() {
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const lamps = window.__lights();
    const state = window.__renderState(), { world } = state;
    const pause = document.querySelector('[aria-label="Pause or resume simulation"]');
    const check = (v, message) => { if (!v) throw new Error(message); };
    pause.click();
    for (let i = 0; i < 50 && !maplewood.diagnostics().paused; i++) await wait(50);
    check(maplewood.diagnostics().paused, 'Could not pause');
    const moveClock = async value => {
        const input = document.getElementById('time');
        input.value = value; input.dispatchEvent(new Event('input', { bubbles: true }));
        for (let i = 0; i < 100 && state.litHour !== value; i++) await wait(50);
        check(state.litHour === value && maplewood.diagnostics().time === value, 'Clock did not update');
    };
    const setTime = async value => {
        const frames = [], start = performance.now(); let running = true;
        const observe = now => { frames.push(now); if (running) requestAnimationFrame(observe); };
        requestAnimationFrame(observe);
        await moveClock(value);
        await wait(800); running = false;
        const gaps = frames.slice(1).map((t, i) => t - frames[i]);
        return { elapsed: performance.now() - start, maxFrameGap: Math.max(...gaps) };
    };
    const nightTransition = await setTime(23);
    check(lamps.length > 0 && lamps.every(lamp => lamp.visible && lamp.intensity > 0), 'Night lamps did not illuminate');
    // Verify that the rendered batches retained the mutable materials.
    const lights = world.landmarkLights, full = {};
    const counts = { dial: 4, brick: 1, cornice: 5, roof: 1, finial: 1, water: 2, jets: 16,
        platform: 4, stage: 1, bulbs: 6, stone: 1, plaque: 1, uplights: 2 };
    const brightness = name => name === 'platform' ? lights.platform.opacity : lights[name].emissiveIntensity;
    for (const [name, count] of Object.entries(counts)) {
        const batches = world.staticBatches.children.filter(batch => batch.material === lights[name]);
        check(batches.reduce((total, batch) => total + batch.count, 0) === count, 'Lost landmark instances for ' + name);
        full[name] = brightness(name);
        check(full[name] > 0 && lights[name].visible, 'Dark landmark at night: ' + name);
    }
    for (const panel of [lights.dial, lights.plaque])
        check(panel.map && panel.emissiveMap === panel.map, 'Backlight lost the lettering');
    check(lights.brick.emissiveMap && lights.brick.emissiveMap !== lights.brick.map, 'Missing graduated tower light');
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
    // Sample the first lit frame at each hour without extra capture delays.
    for (const hour of [19.5, 0, 6.5, 14]) {
        await moveClock(hour);
        const night = state.night;
        if (hour === 0) check(night === 1, 'Midnight did not reach full light');
        else if (hour === 14) check(night === 0, 'Daylight did not switch off the lights');
        else check(night > 0 && night < 1, 'No gradual light transition at ' + hour);
        check(lights.platform.visible === (night > 0), 'Unexpected platform light at ' + hour);
        for (const [name, peak] of Object.entries(full))
            check(Math.abs(brightness(name) - peak * night) < 1e-6, name + ' missed the light transition at ' + hour);
    }
    pause.click();
    return { fullSceneDayPixelsExact: true, restoredNightPixelsExact: true, landmarkTransitions: true, nightTransition, dayTransition };
}
