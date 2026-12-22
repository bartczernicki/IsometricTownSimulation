let exports;
let queue = Promise.resolve(), crowdSequence = 0;
const crowds = new Map();
let helperPorts = [], directHelpers = false, helperGeneration = 0, helperEpoch = 0;
const directRequests = new Map();
const incomingPorts = new Map();

function calculateCrowding(agents, count) {
    if (directHelpers) return directCrowding(agents, count);
    const requestId = ++crowdSequence;
    return new Promise(resolve => {
        const timer = setTimeout(() => { crowds.delete(requestId); self.postMessage({ type: 'crowdTimeout' }); resolve(''); }, 5000);
        crowds.set(requestId, value => { clearTimeout(timer); resolve(value); });
        self.postMessage({ type: 'crowd', requestId, agents, count });
    });
}

async function directCrowding(agents, count) {
    const ports = helperPorts.slice(), generation = helperGeneration, epoch = helperEpoch;
    if (!ports.length) return '';
    try {
        // Helpers return ordered slices of the same observations; a replaced pool invalidates their results.
        const results = await Promise.all(ports.map((port, i) => new Promise((resolve, reject) => {
            const requestId = ++crowdSequence;
            const timer = setTimeout(() => {
                directRequests.delete(requestId);
                reject(new Error('Direct life helper timed out.'));
            }, 5000);
            directRequests.set(requestId, { resolve, reject, timer });
            port.postMessage({ requestId, agents, start: Math.floor(i * count / ports.length),
                end: Math.floor((i + 1) * count / ports.length) });
        })));
        if (generation !== helperGeneration) return '';
        self.postMessage({ type: 'crowdCompleted', count: ports.length, epoch,
            computeMilliseconds: results.reduce((sum, result) => sum + result.computeMilliseconds, 0) });
        return JSON.stringify(results.flatMap(result => result.counts));
    } catch (error) {
        if (generation === helperGeneration) {
            setHelpers([]);
            self.postMessage({ type: 'crowdFailure', error: error.message, epoch });
        }
        return '';
    }
}

function setHelpers(ports, epoch = helperEpoch) {
    helperGeneration++; directHelpers = true;
    helperEpoch = epoch;
    helperPorts.forEach(port => port.close());
    for (const request of directRequests.values()) {
        clearTimeout(request.timer); request.resolve([]);
    }
    directRequests.clear(); helperPorts = ports;
    for (const port of ports) {
        port.onmessage = ({ data }) => {
            const request = directRequests.get(data.requestId);
            if (!request) return;
            directRequests.delete(data.requestId); clearTimeout(request.timer);
            if (data.error) request.reject(new Error(data.error)); else {
                try { request.resolve({ counts: JSON.parse(data.result), computeMilliseconds: data.computeMilliseconds }); }
                catch (error) { request.reject(error); }
            }
        };
        port.start();
    }
}

async function handle({ id, method, args = [], dotnetUrl }) {
    try {
        if (method === 'start') {
            const { dotnet } = await import(dotnetUrl);
            const runtime = await dotnet.create();
            runtime.setModuleImports('life-crowding', { calculateCrowding });
            const assembly = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
            exports = assembly.IsometricTownSimulation?.Workers?.LifeWorker;
            if (!exports) throw new Error(`Life worker exports are unavailable: ${Object.keys(assembly).join(', ')}`);
            self.postMessage({ id, result: true });
            return;
        }
        if (!exports || typeof exports[method] !== 'function') throw new Error(`Unknown life worker command: ${method}`);
        // Direct ports can change while a queued advance waits. Otherwise the sender
        // knows whether fallback postMessage helpers are available.
        if (method === 'Advance' && directHelpers) args[1] = helperPorts.length > 0;
        const result = await exports[method](...args);
        self.postMessage({ id, result });
    } catch (error) {
        self.postMessage({ id, error: error?.message ?? String(error) });
    }
}

self.addEventListener('message', event => {
    if (event.data.type === 'helpers') { setHelpers(event.ports, event.data.epoch); return; }
    if (event.data.type === 'detachCrowdPort') {
        incomingPorts.get(event.data.ownerId)?.close(); incomingPorts.delete(event.data.ownerId); return;
    }
    if (event.data.type === 'crowdPort') {
        const port = event.ports[0];
        incomingPorts.get(event.data.ownerId)?.close();
        incomingPorts.set(event.data.ownerId, port);
        port.onmessage = ({ data }) => {
            queue = queue.then(async () => {
                try {
                    const start = performance.now();
                    const result = await exports.Crowds(data.agents, data.start, data.end);
                    port.postMessage({ requestId: data.requestId, result, computeMilliseconds: performance.now() - start });
                } catch (error) {
                    port.postMessage({ requestId: data.requestId, error: error.message ?? String(error) });
                }
            });
        };
        port.start(); return;
    }
    if (event.data.type === 'crowdResult') {
        const complete = crowds.get(event.data.requestId);
        if (complete) { crowds.delete(event.data.requestId); complete(event.data.result); }
        return;
    }
    // Serialize commands to each WASM runtime so simulation mutations cannot overlap.
    queue = queue.then(() => handle(event.data));
});
