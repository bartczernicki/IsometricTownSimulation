export async function runInteractionChecks() {
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const until = async (condition, message) => {
        for (let i = 0; i < 80; i++) {
            if (condition()) return;
            await wait(100);
        }
        throw new Error(message);
    };
    const state = window.__renderState();
    const clickWeather = name => [...document.querySelectorAll('.weather button')]
        .find(button => button.textContent.includes(name)).click();

    clickWeather('Rain');
    await until(() => maplewood.diagnostics().weather === 'rain' && state.life.rain.visible &&
        state.life.puddles.visible, 'Rain and puddles did not become visible');
    await until(() => !['idle', 'checking'].includes(state.life.gpu.status), 'No rain backend selected');
    if (!navigator.gpu && state.life.gpu.status !== 'unavailable') throw new Error('Missing CPU fallback');
    const rainBefore = maplewood.animationSamples();
    await wait(500);
    const rainAfter = maplewood.animationSamples();
    if (rainAfter.rainVersion <= rainBefore.rainVersion || rainAfter.rainY === rainBefore.rainY)
        throw new Error('CPU fallback did not animate the rain');
    if (!state.life.people.some(person => person.populationActive && person.umbrella.visible))
        throw new Error('No active resident displayed a rain umbrella');

    clickWeather('Clear');
    await until(() => maplewood.diagnostics().weather === 'clear' && !state.life.rain.visible &&
        !state.life.puddles.visible, 'Rain did not clear');
    maplewood.camera('district');
    await wait(2200);
    const orbit = document.querySelector('.cinema-button');
    orbit.click();
    await until(() => state.controls.autoRotate, 'Orbit did not start before building selection');
    const point = maplewood.project('school'), rect = state.renderer.domElement.getBoundingClientRect();
    if (!point) throw new Error('School projection is missing');
    const options = { bubbles: true, pointerId: 1, isPrimary: true, button: 0,
        clientX: rect.left + point.x, clientY: rect.top + point.y };
    state.renderer.domElement.dispatchEvent(new PointerEvent('pointerdown', options));
    state.renderer.domElement.dispatchEvent(new PointerEvent('pointerup', options));
    await until(() => !!maplewood.diagnostics().selected && !!document.querySelector('.story-card'),
        'A tap on the town did not open a story');
    const picked = maplewood.diagnostics().selected;
    if (picked !== 'school' || state.controls.autoRotate || orbit.getAttribute('aria-pressed') !== 'false')
        throw new Error('Selecting the school did not stop orbit: ' + picked);

    maplewood.select('car-0');
    await until(() => document.querySelector('.story-bottom button')?.textContent.includes('Follow along'),
        'Vehicle story did not open');
    document.querySelector('.story-bottom button').click();
    await until(() => maplewood.diagnostics().follow === 'car-0', 'Vehicle follow did not start');
    await wait(2000);
    if (state.controls.target.distanceTo(state.life.cars[0].group.position) > 3)
        throw new Error('The camera did not follow the selected vehicle');
    document.querySelector('.story-close').click();
    await until(() => !maplewood.diagnostics().selected && !maplewood.diagnostics().follow,
        'Closing the story did not clear selection and follow');
    if (maplewood.diagnostics().errors.length) throw new Error(JSON.stringify(maplewood.diagnostics().errors));
    maplewood.camera('overview');
    await wait(2000);
    return { rain: state.life.gpu, umbrellas: true, weatherRestore: true, picked, vehicleFollow: true, close: true };
}
