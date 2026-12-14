export async function runNightShadowChecks() {
    const state = window.__renderState(), wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const check = (v, message) => { if (!v) throw new Error(message); };
    const pause = document.querySelector('[aria-label="Pause or resume simulation"]');
    pause.click();
    for (let i = 0; i < 50 && !maplewood.diagnostics().paused; i++) await wait(50);
    check(maplewood.diagnostics().paused, 'Could not pause');
    const time = async value => {
        const input = document.getElementById('time');
        input.value = value; input.dispatchEvent(new Event('input', { bubbles: true }));
        for (let i = 0; i < 100 && maplewood.diagnostics().time !== value; i++) await wait(50);
        check(maplewood.diagnostics().time === value, 'Clock did not update');
        await wait(300);
    };
    const render = force => {
        state.renderer.info.reset();
        state.renderer.shadowMap.needsUpdate = force;
        state.composer.render();
        return { calls: state.renderer.info.render.calls, pixels: state.renderer.domElement.toDataURL('image/png') };
    };
    await time(23);
    check(state.sun.intensity === 0, 'Fixture must use an unlit sun');
    const normal = render(true), stale = render(false);
    check(normal.pixels === stale.pixels && stale.calls < normal.calls, 'Stale night shadow changed pixels or was not skipped');
    state.sun.shadow.map.dispose(); state.sun.shadow.map = null;
    const withoutMap = render(false), restoredMap = render(true);
    check(withoutMap.pixels === restoredMap.pixels, 'Initial night without a shadow map differs');
    let firstLitExact = false;
    const draw = state.composer.render.bind(state.composer);
    state.composer.render = (...args) => {
        if (state.sun.intensity <= 0) return draw(...args);
        state.composer.render = draw;
        draw(...args);
        const actual = state.renderer.domElement.toDataURL('image/png');
        firstLitExact = actual === render(true).pixels;
    };
    await time(21.4);
    check(state.sun.intensity > 0 && state.sun.shadow.map, 'First lit frame did not restore the shadow map');
    check(firstLitExact, 'First lit frame used a stale shadow');
    await time(18);
    const daytime = render(false), daytimeRefresh = render(true);
    check(daytime.pixels === daytimeRefresh.pixels, 'Daytime shadow was not refreshed');
    pause.click();
    return { fullNightPixelsExact: true, noInitialMapPixelsExact: true, firstLitFrameExact: true,
        daytimePixelsExact: true, nightCallsWithShadow: normal.calls, nightCallsWithoutShadow: stale.calls };
}
