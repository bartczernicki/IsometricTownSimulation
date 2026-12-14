export function advanceRain(points, delta) {
    for (let offset = 0; offset < points.length; offset += 6) {
        points[offset + 1] -= delta;
        points[offset + 4] -= delta;
        if (points[offset + 1] < .5) {
            points[offset + 1] = 28;
            points[offset + 4] = 28.9;
        }
    }
}

export async function createGpuRain(points, changed, failed) {
    if (!navigator.gpu) throw new Error('WebGPU is not available in this browser or secure context.');
    const adapter = await navigator.gpu.requestAdapter({ powerPreference: 'high-performance' });
    if (!adapter) throw new Error('No WebGPU adapter is available.');
    if (adapter.isFallbackAdapter || adapter.info?.isFallbackAdapter) throw new Error('Only a software WebGPU adapter is available.');
    const device = await adapter.requestDevice();
    const shader = device.createShaderModule({ code: `
        struct Parameters { delta: f32, count: u32, padding: vec2<u32> }
        @group(0) @binding(0) var<storage, read_write> points: array<f32>;
        @group(0) @binding(1) var<uniform> parameters: Parameters;
        @compute @workgroup_size(64)
        fn main(@builtin(global_invocation_id) id: vec3<u32>) {
            if (id.x >= parameters.count) { return; }
            let index = id.x * 6u;
            let y = points[index + 1u] - parameters.delta;
            if (y < 0.5) {
                points[index + 1u] = 28.0;
                points[index + 4u] = 28.9;
            } else {
                points[index + 1u] = y;
                points[index + 4u] = points[index + 4u] - parameters.delta;
            }
        }` });
    let storage, readback, parameters;
    try {
        const pipeline = await device.createComputePipelineAsync({ layout: 'auto', compute: { module: shader, entryPoint: 'main' } });
        storage = device.createBuffer({ size: points.byteLength, usage: GPUBufferUsage.STORAGE | GPUBufferUsage.COPY_DST | GPUBufferUsage.COPY_SRC });
        readback = device.createBuffer({ size: points.byteLength, usage: GPUBufferUsage.COPY_DST | GPUBufferUsage.MAP_READ });
        parameters = device.createBuffer({ size: 16, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
        device.queue.writeBuffer(storage, 0, points);
        const group = device.createBindGroup({ layout: pipeline.getBindGroupLayout(0), entries: [
            { binding: 0, resource: { buffer: storage } }, { binding: 1, resource: { buffer: parameters } }
        ] });
        const status = { status: 'ready', dispatches: 0, adapter: adapter.info?.description || adapter.info?.device || 'WebGPU adapter' };
        const values = new ArrayBuffer(16), view = new DataView(values);
        view.setUint32(4, points.length / 6, true);
        async function compute(delta, output) {
            view.setFloat32(0, delta, true);
            device.queue.writeBuffer(parameters, 0, values);
            const encoder = device.createCommandEncoder();
            const pass = encoder.beginComputePass(); pass.setPipeline(pipeline); pass.setBindGroup(0, group);
            pass.dispatchWorkgroups(Math.ceil(points.length / 6 / 64)); pass.end();
            encoder.copyBufferToBuffer(storage, 0, readback, 0, points.byteLength);
            device.queue.submit([encoder.finish()]);
            await readback.mapAsync(GPUMapMode.READ);
            try { output.set(new Float32Array(readback.getMappedRange())); }
            finally { readback.unmap(); }
        }
        // A WebGL scene needs the positions back on the CPU. Include the
        // transfer in the comparison, keeping the live drops on their own clock.
        const sample = points.slice(), step = .3;
        for (let i = 0; i < 4; i++) advanceRain(sample, step);
        const startCpu = performance.now();
        for (let i = 0; i < 24; i++) advanceRain(sample, step);
        status.cpuMilliseconds = (performance.now() - startCpu) / 24;
        await compute(step, sample);
        const startGpu = performance.now();
        for (let i = 0; i < 4; i++) await compute(step, sample);
        status.gpuMilliseconds = (performance.now() - startGpu) / 4;
        if (status.gpuMilliseconds >= status.cpuMilliseconds) {
            status.status = 'cpu';
            device.destroy();
            return { status, dispose() {} };
        }
        // The CPU continued animating during the asynchronous probe.
        device.queue.writeBuffer(storage, 0, points);
        let pending = 0, inFlight = 0, busy = false, disposed = false;
        function stop(error) {
            if (disposed) return;
            disposed = true; status.status = 'failed'; status.error = error?.message ?? String(error);
            failed(status.error, inFlight + pending); inFlight = pending = 0;
            device.destroy();
        }
        device.lost.then(info => { if (!disposed) stop(new Error(info.message || 'WebGPU device was lost.')); });
        async function dispatch() {
            if (busy || disposed || pending <= 0) return;
            busy = true; inFlight = pending; pending = 0;
            try {
                await compute(inFlight, sample);
                if (disposed) return;
                points.set(sample);
                status.dispatches++; inFlight = 0; changed();
            } catch (error) { stop(error); }
            finally { busy = false; if (!disposed && pending > 0) void dispatch(); }
        }
        return {
            status,
            step(delta) { if (!disposed) { pending += delta; void dispatch(); } },
            dispose() { if (!disposed) { disposed = true; device.destroy(); } }
        };
    } catch (error) {
        storage?.destroy(); readback?.destroy(); parameters?.destroy(); device.destroy(); throw error;
    }
}
