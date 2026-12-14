// Run with and without --gpu. The town times the compute and readback on
// the first shower. Both backends still upload the result to WebGL.
export async function runRainCosts() {
    const { life } = window.__renderState();
    const until = async (test, why) => {
        const end = performance.now() + 15000;
        while (!test()) {
            if (performance.now() > end) throw new Error(why);
            await new Promise(r => setTimeout(r, 40));
        }
    };
    const weather = selector => document.querySelector('.weather button:' + selector).click();
    weather('last-child');
    await until(() => life.rain.visible && !['idle', 'checking'].includes(life.gpu.status), 'Rain probe did not finish');
    const start = life.rain.geometry.attributes.position.version;
    await until(() => life.rain.geometry.attributes.position.version >= start + 10, 'Rain stopped updating');
    const metrics = { ...life.gpu };
    if (metrics.status === 'ready' && !(metrics.gpuMilliseconds < metrics.cpuMilliseconds && metrics.dispatches > 0))
        throw new Error('Slow or inactive rain accelerator was selected');
    if (metrics.status === 'cpu' && metrics.cpuMilliseconds > metrics.gpuMilliseconds)
        throw new Error('Wrong rain backend selected');
    weather('first-child');
    await until(() => !life.rain.visible && !life.puddles.visible && !life.spray.visible && !life.ripples.visible,
        'Clear weather left wet effects behind');
    return metrics;
}
