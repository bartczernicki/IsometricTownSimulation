export async function runLightTransitionChecks() {
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const pause = document.querySelector('[aria-label="Pause or resume simulation"]');
    pause.click();
    for (let i = 0; i < 50 && !maplewood.diagnostics().paused; i++) await wait(50);
    if (!maplewood.diagnostics().paused) throw new Error('Could not pause');
    const measurements = [];
    for (const hour of [23, 14, 23, 14, 23, 14]) {
        const frames = []; let running = true;
        const observe = now => { frames.push(now); if (running) requestAnimationFrame(observe); };
        requestAnimationFrame(observe);
        const input = document.getElementById('time');
        input.value = hour; input.dispatchEvent(new Event('input', { bubbles: true }));
        for (let i = 0; i < 100 && maplewood.diagnostics().time !== hour; i++) await wait(50);
        if (maplewood.diagnostics().time !== hour) throw new Error('Clock did not update');
        await wait(700); running = false;
        const gaps = frames.slice(1).map((t, i) => t - frames[i]).sort((a, b) => a - b);
        measurements.push({ hour, maxFrameGap: gaps.at(-1), p95FrameGap: gaps[Math.floor((gaps.length - 1) * .95)] });
    }
    pause.click();
    return measurements;
}
