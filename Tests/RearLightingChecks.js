// Sample the actual game frames, including automatic detail changes. Read
// immediately after the compositor draws, before WebGL discards the canvas.
export async function runRearLightingChecks() {
    const state = window.__renderState();
    const { camera, controls, composer, renderer, ao } = state;
    const gl = renderer.getContext();
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const ui = selector => document.querySelector(selector);
    const until = async test => {
        const end = performance.now() + 12000;
        while (!test()) {
            check(performance.now() < end, 'Town controls failed to update');
            await new Promise(resolve => setTimeout(resolve, 40));
        }
    };
    const quality = ui('#quality'), clock = ui('#time');
    const original = { target: controls.target.clone(), eye: camera.position.clone(), zoom: camera.zoom,
        quality: quality.value, speed: ui('.speed .active'), cycle: ui('.cycle-button.active'), time: clock.value };
    const render = composer.render;
    const point = controls.target.clone(), bytes = new Uint8Array(8 * 8 * 4);
    function sample(x, y, z) {
        point.set(x, y, z).project(camera);
        const u = Math.round((1 + point.x) * gl.drawingBufferWidth / 2);
        const v = Math.round((1 + point.y) * gl.drawingBufferHeight / 2);
        gl.readPixels(u - 4, v - 4, 8, 8, gl.RGBA, gl.UNSIGNED_BYTE, bytes);
        let sum = 0;
        for (let i = 0; i < bytes.length; i += 4) sum += bytes[i] + bytes[i+1] + bytes[i+2];
        return sum / (64 * 3);
    }
    function change(control, value, event) {
        control.value = value;
        control.dispatchEvent(new Event(event, { bubbles: true }));
    }
    const results = [];
    async function watch(x, z, detail, hour, pace, orbit = false) {
        change(quality, detail, 'change');
        change(clock, hour, 'input');
        ui(pace === 4 ? '.speed button:last-child' : '.speed button:nth-child(2)').click();
        await until(() => state.snapshot.time === hour && state.snapshot.speed === pace && state.quality === detail);
        state.viewTween = null;
        controls.target.set(x, 2.8, z);
        const aim = angle => {
            camera.position.set(x + 200 * Math.sin(angle), 114, z - 200 * Math.cos(angle));
            camera.zoom = 8;
            camera.updateProjectionMatrix();
            controls.update();
        };
        aim(orbit ? -.34 : .1);
        ui('.cycle-button').click();
        await until(() => state.snapshot.time > hour);
        let previous, frames = 0, largest = 0, darkest = 255;
        const start = state.snapshot.time;
        composer.render = function(...args) {
            if (orbit) aim(-.34 + .68 * Math.min(frames, 55) / 55);
            render.apply(this, args);
            // Median over the solid wall keeps a passing bird or a narrow
            // cast shadow from being mistaken for a flash across the facade.
            const patches = [-2, -1, 0, 1, 2].map(dx => sample(x + dx, 2.8, z));
            const light = patches.sort((a,b) => a-b)[2];
            if (previous !== undefined) largest = Math.max(largest, Math.abs(light - previous));
            previous = light;
            darkest = Math.min(darkest, light);
            frames++;
        };
        await until(() => frames >= 90 && state.snapshot.time > start);
        composer.render = render;
        ui('.cycle-button').click();
        await until(() => !ui('.cycle-button.active'));
        check(darkest > 5 && largest < 9, 'Rear brightness jump ' + JSON.stringify({x, hour, largest, darkest}));
        results.push({ x, hour, detail, pace, orbit, frames, largest: +largest.toFixed(2) });
    }
    try {
        check(!state.snapshot.paused && ao.ssaoMaterial.defines.PERSPECTIVE_CAMERA === 0,
            'Expected a running orthographic scene');
        original.cycle?.click();
        await until(() => !ui('.cycle-button.active'));
        await watch(-7, 27.5, 'auto', 7, 1);
        await watch(-7, 27.5, 'full', 13, 4);
        await watch(-7, 27.5, 'full', 18, 1, true);
        await watch(-7, 27.5, 'efficient', 22, 4);
        await watch(9, 27.75, 'full', 13, 1);
        check(ao.ssaoMaterial.uniforms.cameraProjectionMatrix.value.equals(camera.projectionMatrix),
            'Occlusion projection did not track zoom');
        check(gl.getError() === gl.NO_ERROR, 'Rear view caused a WebGL error');
        return results;
    } finally {
        composer.render = render;
        camera.position.copy(original.eye);
        controls.target.copy(original.target);
        camera.zoom = original.zoom;
        camera.updateProjectionMatrix();
        controls.update();
        change(quality, original.quality, 'change');
        change(clock, original.time, 'input');
        original.speed.click();
        if (!!original.cycle !== !!ui('.cycle-button.active')) ui('.cycle-button').click();
    }
}
