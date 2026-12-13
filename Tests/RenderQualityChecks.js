export async function runRenderQualityChecks() {
    const check = (v, message) => { if (!v) throw new Error(message); };
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const control = document.getElementById('quality');
    const pause = document.querySelector('[aria-label="Pause or resume simulation"]');
    check(control && pause, 'Quality and pause controls are missing');
    pause.click(); await wait(1200);
    check(maplewood.diagnostics().paused, 'Simulation did not pause');
    const original = maplewood.renderQuality(), baseline = maplewood.capture();
    control.value = 'efficient'; control.dispatchEvent(new Event('change', { bubbles: true }));
    await wait(800);
    const efficient = maplewood.renderQuality();
    check(efficient.quality === 'efficient' && efficient.pixelRatio === original.pixelRatio * .75 &&
        !efficient.ao && efficient.shadowSize === 1024, 'Efficient settings not applied');
    control.value = 'full'; control.dispatchEvent(new Event('change', { bubbles: true }));
    await wait(1200);
    const restored = maplewood.renderQuality();
    check(JSON.stringify(restored) === JSON.stringify(original), 'Full settings not restored');
    const image = maplewood.capture();
    check(image === baseline, 'Full-quality framebuffer did not restore exactly');
    pause.click();
    return { original, efficient, restored, fullFramebufferRestored: true };
}
