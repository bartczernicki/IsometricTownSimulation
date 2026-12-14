import { configure } from '/js/town.js';

export async function runCloudChecks() {
    const state = window.__renderState(), { camera, world, composer, ao } = state;
    const layer = world.cloudLayer, pause = document.querySelector('[aria-label="Pause or resume simulation"]');
    const time = document.getElementById('time'), initialTime = time.value;
    const paused = state.snapshot.paused, zoom = camera.zoom;
    const check = (ok, error) => { if (!ok) throw new Error(error); };
    const until = async condition => {
        const start = performance.now();
        while (!condition()) {
            check(performance.now() - start < 6000, 'Cloud state did not update');
            await new Promise(resolve => setTimeout(resolve, 40));
        }
    };
    const setTime = hour => {
        time.value = hour;
        time.dispatchEvent(new Event('input', { bubbles: true }));
        return until(() => state.snapshot.time === Number(hour));
    };
    const setZoom = value => {
        const frame = state.frames;
        configure('zoom', value / camera.zoom);
        return until(() => state.frames > frame);
    };
    try {
        if (!paused) pause.click();
        await until(() => state.snapshot.paused);
        await setTime('14');
        await setZoom(1);
        check(layer.visible && layer.count && !layer.castShadow && !layer.receiveShadow,
            'Overview clouds missing or casting opaque shadows');
        let draws = 0, normals = 0;
        const before = layer.onBeforeRender, enabled = ao.enabled;
        try {
            layer.onBeforeRender = (_, scene) => scene.overrideMaterial ? normals++ : draws++;
            ao.enabled = true;
            composer.render();
        } finally {
            layer.onBeforeRender = before;
            ao.enabled = enabled;
        }
        check(draws === 1 && normals === 0 && layer.visible, 'Clouds contaminated the ambient occlusion pass');
        const opacity = layer.material.opacity;
        await setZoom(2.6);
        check(layer.material.opacity > 0 && layer.material.opacity < opacity, 'Clouds did not fade');
        await setZoom(6);
        check(!layer.visible, 'A cloud can still obscure a close-up');
        await setZoom(1);
        check(layer.visible && layer.material.opacity === opacity, 'Clouds failed to return');
        return { draws, normals, pausedZoom: true };
    } finally {
        await setZoom(zoom);
        await setTime(initialTime);
        if (!paused) {
            pause.click();
            await until(() => !state.snapshot.paused);
        }
    }
}
