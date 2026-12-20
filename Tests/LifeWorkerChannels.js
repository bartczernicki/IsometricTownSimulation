export async function runLifeWorkerChannels() {
    const module = await import('/js/town.js');
    const NativeWorker = window.Worker, workers = [], owners = [];
    window.Worker = class extends NativeWorker {
        constructor(...args) { super(...args); workers.push(this); }
        postMessage(message, ...args) {
            if (message.type === 'helpers') this.epoch = message.epoch;
            return super.postMessage(message, ...args);
        }
    };
    const check = (value, message) => { if (!value) throw new Error(message); };
    try {
        const parallel = await module.createLifeWorker(); owners.push(parallel);
        const nativeOwner = workers[0];
        const serial = await module.createLifeWorker(); owners.push(serial);
        for (const owner of owners) {
            await owner.initialize(2046);
            for (const [key, value] of [['people', 300], ['traffic', 80], ['time', 14], ['eventFrequency', 0]])
                await owner.configure(key, value);
        }
        await module.configureLifeWorkers(4);
        let left, right;
        for (let i = 0; i < 40; i++) left = await parallel.advance(.05);
        const metrics = await parallel.metrics();
        check(metrics.activeWorkers === 4 && metrics.helperSteps === 40,
            'Four-worker parity requires active helpers for all 40 steps');
        const memory = await parallel.exportMemory();
        await module.configureLifeWorkers(1);
        for (let i = 0; i < 40; i++) right = await serial.advance(.05);
        check(JSON.stringify(left) === JSON.stringify(right), 'Direct four-worker snapshots differ from serial');
        check(memory === await serial.exportMemory(), 'Direct four-worker memory differs from serial');

        await module.configureLifeWorkers(3);
        const oldEpoch = nativeOwner.epoch;
        const pending = parallel.advance(.35);
        workers.at(-1).terminate();
        const recovered = await pending;
        check(Math.abs(recovered.elapsed - 2.35) < 1e-8, 'Helper loss did not finish all fixed steps');
        await module.configureLifeWorkers(4);
        nativeOwner.dispatchEvent(new MessageEvent('message', {
            data: { type: 'crowdFailure', epoch: oldEpoch, error: 'Delayed prior-pool failure' }
        }));
        check(maplewood.diagnostics().helperWorkers === 3, 'Stale failure killed the replacement pool');

        const replacement = await module.createLifeWorker(); owners.push(replacement);
        await replacement.initialize(2047);
        const inFlight = parallel.advance(.1);
        await parallel.drain(); await inFlight;
        parallel.terminate();
        nativeOwner.dispatchEvent(new MessageEvent('message', {
            data: { type: 'crowdFailure', epoch: nativeOwner.epoch, error: 'Disposed seed owner' }
        }));
        check(maplewood.diagnostics().helperWorkers === 3, 'Disposed owner killed the current pool');
        check((await replacement.advance(.05)).elapsed === .05, 'Replacement seed owner does not advance');
        return { parity: true, helperLoss: true, staleEpoch: true, replacedOwner: true };
    } finally {
        owners.forEach(owner => owner.terminate());
        window.Worker = NativeWorker;
        await module.configureLifeWorkers(4);
    }
}
