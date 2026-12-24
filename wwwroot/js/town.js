import { createVisits } from './visits.js';
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/addons/postprocessing/RenderPass.js';
import { SSAOPass } from 'three/addons/postprocessing/SSAOPass.js';
import { UnrealBloomPass } from 'three/addons/postprocessing/UnrealBloomPass.js';
import { OutputPass } from 'three/addons/postprocessing/OutputPass.js';
import { loadQuality, changeQuality, sizeRenderer, sampleQuality, resetQualitySample } from './render-settings.js';
import { updateDebug, refreshLens, inspectLens, hideLensTip } from './developer-lens.js';
import { tuneWorkers } from './worker-tuning.js';
import { WorkerSnapshots } from './worker-snapshots.js';
import { createBubbles, loadBubbles } from './event-bubbles.js';
export { loadQuality, loadBubbles };
import { createWorld, palette, pickStory } from './world.js';
import { createFireflies } from './fireflies.js';
import { createWind, gust } from './wind.js';
import { bindAddresses, directory, markRoom, residentAtWindow, roomView } from './address-book.js';
import { updateNightBlock } from './night-block.js';
import { buildStreetLife, updateStreetLife } from './street-life.js';
import { createLife, batchAnimatedModels } from './life.js';

let town;
let helperWorkers = [], helperGeneration = 0, crowdBatches = 0, directCrowdBatches = 0, helperFailure = '';
let helperComputeMilliseconds = 0;
const lifeOwners = new Set();
let ownerSequence = 0;
const reconnectLifeHelpers = () => lifeOwners.forEach(owner => owner.connectHelpers());
const vector = () => new THREE.Vector3();
const clamp = THREE.MathUtils.clamp;
const smooth = (a, b, x) => { const t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); };

// The normal pass treats every mesh as opaque. Keep drifting effects out of
// the depth buffer, including chimney smoke between the camera and a facade.
class TownOcclusionPass extends SSAOPass {
    constructor(scene, camera, width, height, effects) {
        super(scene, camera, width, height, 12);
        this.effects = effects;
        this.hiddenEffects = [];
        // The stock pass assumes perspective and copies projection matrices
        // only on resize. OrbitControls also changes them when zooming.
        this.ssaoMaterial.defines.PERSPECTIVE_CAMERA = 0;
        this.depthRenderMaterial.defines.PERSPECTIVE_CAMERA = 0;
        this.ssaoMaterial.uniforms.cameraProjectionMatrix.value = camera.projectionMatrix;
        this.ssaoMaterial.uniforms.cameraInverseProjectionMatrix.value = camera.projectionMatrixInverse;
        // Orthographic depth is linear. Limit shading to nearby surfaces
        // so foreground objects cannot darken a wall across the street.
        this.kernelRadius = .72;
        this.minDistance = .14 / (camera.far - camera.near);
        this.maxDistance = 1.9 / (camera.far - camera.near);
        // Blend a little contact shading into the original image. Preserve
        // the brightness of unoccluded pixels when automatic detail changes.
        this.copyMaterial.uniforms.opacity.value = .32;
        this.copyMaterial.blendDst = this.copyMaterial.blendDstAlpha = THREE.OneMinusSrcAlphaFactor;
    }
    render(renderer, writeBuffer, readBuffer) {
        for (const object of this.effects) if (object.visible) {
            this.hiddenEffects.push(object);
            object.visible = false;
        }
        try { super.render(renderer, writeBuffer, readBuffer); }
        finally {
            for (const object of this.hiddenEffects) object.visible = true;
            this.hiddenEffects.length = 0;
        }
    }
}

export async function createLifeWorker(isOwner = true) {
    const ownerId = ++ownerSequence;
    const worker = new Worker(new URL('./life-worker.js', import.meta.url), { type: 'module' });
    const pending = new Map();
    let sequence = 0, failed = false;
    function fail(message) {
        failed = true;
        for (const { reject, timer } of pending.values()) { clearTimeout(timer); reject(new Error(message)); }
        pending.clear();
    }
    worker.addEventListener('error', event => fail(event.message || 'The life worker stopped unexpectedly.'));
    worker.addEventListener('messageerror', () => fail('The life worker returned an unreadable message.'));
    worker.addEventListener('message', ({ data }) => {
        if (data.type === 'crowdCompleted') {
            if (!failed && lifeOwners.has(client) && data.epoch === helperGeneration) {
                crowdBatches += data.count; directCrowdBatches += data.count;
                helperComputeMilliseconds += data.computeMilliseconds;
            }
            return;
        }
        if (data.type === 'crowdTimeout' || data.type === 'crowdFailure') {
            if (failed || !lifeOwners.has(client) || data.epoch !== undefined && data.epoch !== helperGeneration) return;
            const workers = helperWorkers; helperWorkers = []; helperGeneration++; helperFailure = data.error || 'Crowding workers timed out.';
            workers.forEach(helper => helper.terminate());
            reconnectLifeHelpers();
            if (town) town.dotnet.invokeMethodAsync('WorkerFailure', `Life helper workers stopped; using local crowding: ${helperFailure}`).catch(reportError);
            return;
        }
        if (data.type === 'crowd') {
            distributeCrowding(data.agents, data.count).then(result => worker.postMessage({ type: 'crowdResult', requestId: data.requestId, result }));
            return;
        }
        const request = pending.get(data.id);
        if (!request) return;
        pending.delete(data.id); clearTimeout(request.timer);
        if (data.error) request.reject(new Error(data.error)); else request.resolve(data.result);
    });
    function call(method, args = [], extra = {}) {
        if (failed) return Promise.reject(new Error('The life worker is unavailable.'));
        const id = ++sequence;
        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => { pending.delete(id); reject(new Error(`Life worker ${method} timed out.`)); }, 60000);
            pending.set(id, { resolve, reject, timer });
            worker.postMessage({ id, method, args, ...extra });
        });
    }
    try {
        await call('start', [], { dotnetUrl: new URL('../_framework/dotnet.js', import.meta.url).href });
    } catch (error) {
        fail(error.message); worker.terminate(); throw error;
    }
    const json = async (method, args) => JSON.parse(await call(method, args));
    let snapshots, latest, workloadRevision = 0;
    const client = {
        initialize: async seed => {
            await call('Initialize', [seed]);
            snapshots = new WorkerSnapshots();
            latest = undefined;
            workloadRevision++;
        },
        advance: async seconds => {
            const payload = await call('Advance', [seconds, helperWorkers.length > 0]);
            latest = snapshots.decode(payload);
            return latest;
        },
        metrics: async () => ({ ...await json('Metrics', []), decodeMilliseconds: snapshots.decodeMilliseconds,
            workloadRevision, activeWorkers: helperWorkers.length + 1, elapsed: latest?.elapsed,
            speed: latest?.speed, paused: latest?.paused }),
        inspect: (id, detailed = true, graph = false) => json('Inspect', [id, detailed, graph]),
        incidents: () => json('Incidents', []),
        startApartmentFire: id => call('StartApartmentFire', [id]),
        pauseForMoment: id => json('PauseForMoment', [id]),
        exportMemory: () => call('ExportMemory'),
        importMemory: value => { workloadRevision++; return call('ImportMemory', [value]); },
        configure: (key, value) => { workloadRevision++; return call('Configure', [key, JSON.stringify(value)]); },
        focus: (x, z) => call('Focus', [x, z]),
        crowds: (agents, start, end) => json('Crowds', [agents, start, end]),
        drain: () => call('Barrier'),
        connectHelpers: () => {
            if (typeof MessageChannel !== 'function') return;
            const ports = helperWorkers.map(helper => {
                const channel = new MessageChannel();
                helper.attachCrowdPort(channel.port2, ownerId);
                return channel.port1;
            });
            worker.postMessage({ type: 'helpers', epoch: helperGeneration }, ports);
        },
        attachCrowdPort: (port, id) => worker.postMessage({ type: 'crowdPort', ownerId: id }, [port]),
        detachCrowdPort: id => worker.postMessage({ type: 'detachCrowdPort', ownerId: id }),
        terminate: () => {
            if (lifeOwners.delete(client)) helperWorkers.forEach(helper => helper.detachCrowdPort(ownerId));
            fail('The life worker was terminated.'); worker.terminate();
        }
    };
    if (isOwner) { lifeOwners.add(client); client.connectHelpers(); }
    return client;
}

async function distributeCrowding(agents, length) {
    const workers = helperWorkers.slice(), generation = helperGeneration;
    if (!workers.length) return '';
    try {
        const result = await Promise.all(workers.map((worker, i) =>
            worker.crowds(agents, Math.floor(i * length / workers.length), Math.floor((i + 1) * length / workers.length))));
        if (generation !== helperGeneration) return '';
        crowdBatches += workers.length;
        return JSON.stringify(result.flat());
    } catch (error) {
        if (generation === helperGeneration) {
            helperFailure = error.message; helperWorkers = []; helperGeneration++;
            workers.forEach(worker => worker.terminate());
            reconnectLifeHelpers();
            if (town) town.dotnet.invokeMethodAsync('WorkerFailure', `Life helper workers stopped; using local crowding: ${error.message}`).catch(reportError);
        }
        return '';
    }
}

export async function configureLifeWorkers(count, cancelled = () => false) {
    if (!Number.isInteger(count) || count < 1 || count > 8) throw new Error('Choose between 1 and 8 life workers.');
    const staged = [];
    try {
        for (let i = 1; i < count; i++) {
            staged.push(await createLifeWorker(false));
            if (cancelled()) {
                staged.forEach(helper => helper.terminate());
                return;
            }
        }
    } catch (error) {
        staged.forEach(worker => worker.terminate());
        throw error;
    }
    const old = helperWorkers;
    helperWorkers = staged; helperGeneration++; helperFailure = '';
    old.forEach(worker => worker.terminate());
    reconnectLifeHelpers();
}

export async function chooseWorkers(owner) {
    const state = town;
    const cancelled = () => town !== state || state.disposed || state.suspended;
    const count = await tuneWorkers(owner, configureLifeWorkers, cancelled);
    return count ?? (helperWorkers.length + 1);
}

export async function initialize(containerId, dotnet, owner, quality = 'auto', localSnapshot = null, seed = 1946) {
    const previous = town;
    // A seed switch supplies the first packet from the staged host. Its decoder
    // stays with this renderer so rollback can resume the old packet sequence.
    const local = owner ? null : new WorkerSnapshots();
    const advance = owner ? seconds => owner.advance(seconds)
        : async seconds => local.decode(await dotnet.invokeMethodAsync('AdvanceLocalRenderer', seconds));
    const snapshot = localSnapshot == null ? await advance(0) : local.decode(localSnapshot);
    const loading = async (text, step) => {
        await dotnet.invokeMethodAsync('Loading', text, step);
        await new Promise(resolve => setTimeout(resolve, 0));
    };
    await loading('Building Main Street…', 3);
    const container = document.getElementById(containerId);
    if (!container) throw new Error('The town canvas container is missing.');
    const scene = new THREE.Scene();
    const mobile = container.clientWidth <= 700 || container.clientHeight <= 500;
    // The canvas receives a single full-screen triangle. Multisample the scene instead.
    const renderer = new THREE.WebGLRenderer({ antialias: false, alpha: false, powerPreference: 'high-performance' });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, mobile ? 1.25 : 1.5));
    renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    renderer.shadowMap.autoUpdate = false;
    renderer.toneMapping = THREE.ACESFilmicToneMapping; renderer.toneMappingExposure = 1.14;
    renderer.outputColorSpace = THREE.SRGBColorSpace;
    renderer.localClippingEnabled = true;
    renderer.info.autoReset = false;

    const camera = new THREE.OrthographicCamera(-100, 100, 75, -75, .1, 700);
    camera.position.set(116, 140, 142);
    const controls = new OrbitControls(camera, renderer.domElement);
    controls.target.set(0, 1.5, 0); controls.enableDamping = true; controls.dampingFactor = .065;
    controls.minZoom = .35; controls.maxZoom = 12; controls.minPolarAngle = .24; controls.maxPolarAngle = Math.PI / 2.25;
    controls.maxTargetRadius = 80; controls.cursor.set(0, 0, 0); controls.autoRotateSpeed = .28;
    controls.screenSpacePanning = true; controls.update();
    const hemi = new THREE.HemisphereLight('#d9e9dc', '#98866c', 2.25); scene.add(hemi);
    const sun = new THREE.DirectionalLight('#fff0cb', 4.1); sun.position.set(-45, 95, 55);
    sun.castShadow = true; sun.shadow.mapSize.set(mobile ? 1024 : 2048, mobile ? 1024 : 2048);
    Object.assign(sun.shadow.camera, { left: -85, right: 85, top: 85, bottom: -85, near: 1, far: 240 });
    sun.shadow.bias = -.0003; sun.shadow.normalBias = .09; sun.shadow.radius = 3; scene.add(sun);
    const moon = new THREE.DirectionalLight('#9cbed5', 0); moon.position.set(40, 90, -35); scene.add(moon);
    const world = createWorld(scene, snapshot.layout);
    world.seed = seed;
    world.fireflies = createFireflies(world);
    world.wind = createWind(world);
    buildStreetLife(world, snapshot);
    controls.target.z = snapshot.layout.centerZ; controls.cursor.z = snapshot.layout.centerZ;
    camera.position.z += snapshot.layout.centerZ;
    controls.maxTargetRadius = 150; controls.update();
    sun.target.position.z = snapshot.layout.centerZ; scene.add(sun.target);
    Object.assign(sun.shadow.camera, { left: -140, right: 140, top: 140, bottom: -140, far: 340 });
    await loading('Welcoming the neighbors…', 4);
    const life = createLife(world, snapshot, status => dotnet.invokeMethodAsync('ComputeStatus', status).catch(reportError));
    world.finishStatics();
    bindAddresses(scene, world, snapshot);
    // The fire effect owns its instanced meshes and sprites. Keep that subtree
    // attached to the scene when articulated models are moved into batches.
    const animatedRoots = world.dynamic.children.filter(object => object !== life.brigade?.fx.root &&
        (object.isGroup || world.animated.some(animation => animation.type !== 'neon' && animation.object === object)));
    const dynamicModels = batchAnimatedModels(scene, animatedRoots);
    world.cloudLayer = dynamicModels.group.children.find(mesh => mesh.material === world.clouds[0].material);
    world.cloudLayer.castShadow = world.cloudLayer.receiveShadow = false;
    const lampLights = [];
    for (const lamp of world.lamps.filter((_, i) => i % Math.ceil(world.lamps.length / 16) === 0)) {
        const light = new THREE.PointLight('#ffcb74', 0, 13, 2); light.position.set(lamp.x, 4.9, lamp.z); scene.add(light); lampLights.push(light);
    }
    for (const [x, y, z, color] of [[-33, 4.75, -46.72, '#ffcd8e'], [-33, 5, 39, '#ffc777'], [-7, 5, 38, '#ff9d6a'], [2, 3, 1.5, '#90d6cd'], [33, 3, 36, '#ffd58b']]) {
        const light = new THREE.PointLight(color, 0, 16, 2); light.position.set(x, y, z); scene.add(light); lampLights.push(light);
        if (x === -33 && z === 39 && world.marquee) world.marquee.light = light;
    }
    // The warm pool under each lamp gives the model a gentle, hand-painted night glow.
    const glowTexture = (() => {
        const c = document.createElement('canvas'); c.width = c.height = 64; const ctx = c.getContext('2d');
        const gradient = ctx.createRadialGradient(32, 32, 1, 32, 32, 31); gradient.addColorStop(0, '#ffca7a90'); gradient.addColorStop(.4, '#ffca7a35'); gradient.addColorStop(1, '#ffca7a00'); ctx.fillStyle = gradient; ctx.fillRect(0, 0, 64, 64);
        return new THREE.CanvasTexture(c);
    })();
    const glowMat = new THREE.MeshBasicMaterial({ map: glowTexture, transparent: true, opacity: 0, depthWrite: false });
    const glow = new THREE.InstancedMesh(new THREE.PlaneGeometry(10, 10), glowMat, world.lamps.length); const dummy = new THREE.Object3D();
    world.lamps.forEach((lamp, i) => { dummy.position.set(lamp.x, .445, lamp.z); dummy.rotation.x = -Math.PI / 2; dummy.updateMatrix(); glow.setMatrixAt(i, dummy.matrix); }); scene.add(glow);
    // Ink under gold stays legible on both pale sidewalks and dark streets.
    const selection = new THREE.Group();
    for (const [width, color, order] of [[.15, '#253e36', 10], [.075, '#ffdc87', 11]]) {
        const ring = new THREE.Mesh(new THREE.RingGeometry(1 - width, 1 + width, 48),
            new THREE.MeshBasicMaterial({ color, transparent: true, opacity: .9, depthTest: false, depthWrite: false }));
        ring.renderOrder = order;
        selection.add(ring);
    }
    selection.rotation.x = -Math.PI / 2; selection.visible = false; scene.add(selection);
    const composer = new EffectComposer(renderer);
    composer.addPass(new RenderPass(scene, camera));
    const ao = new TownOcclusionPass(scene, camera, container.clientWidth, container.clientHeight,
        [world.cloudLayer, life.smoke, life.exhaust, glow]);
    ao.normalMaterial.clippingPlanes = life.train.bounds;
    ao.enabled = !mobile; composer.addPass(ao);
    const bloom = new UnrealBloomPass(new THREE.Vector2(container.clientWidth, container.clientHeight), .17, .35, 1.5);
    composer.addPass(bloom);
    // Render, occlusion and bloom all use the same scene buffer. Keep it for
    // the next frame instead of allocating a second multisampled target.
    const output = new OutputPass();
    output.needsSwap = false;
    composer.addPass(output);
    const raycaster = new THREE.Raycaster(), pointer = new THREE.Vector2(); raycaster.layers.enable(1);
    town = { container, scene, renderer, camera, controls, world, life, dynamicModels, composer, ao, bloom, dotnet, advance, ownerWorker: !!owner, sun, moon, hemi, lampLights, glowMat, selection, raycaster, pointer, snapshot, quality: 'full', frame: 0, frames: 0, fps: 0, lastFrame: performance.now(), lastStats: performance.now(), lastTick: performance.now(), pendingTick: false, disposed: false, follow: '', selected: '', cinematic: false, viewTween: null, errors: [], clicks: 0, night: 0 };
    const state = town;
    // The normal pass must only contain physical surfaces.
    const ambientPass = ao.render.bind(ao);
    ao.render = (...args) => {
        const lens = state.debugGroup;
        if (!lens) return ambientPass(...args);
        lens.visible = false;
        try { return ambientPass(...args); }
        finally { lens.visible = true; }
    };
    Object.assign(state, {
        quality, autoTier: mobile ? 1 : 0, tracking: vector(), reducedMotion: matchMedia('(prefers-reduced-motion: reduce)'),
        lastFrameCount: 0, lastFocus: performance.now(), generation: previous ? previous.generation + 1 : 0,
        forceStats: true, suspended: !!previous, eventPoint: null,
        requestedClock: 0, appliedClock: 0,
        fountainClock: (previous, current, changed) => dotnet.invokeMethod('FountainDisplayDuration',
            previous?.time ?? null, previous?.elapsed ?? 0, current.time, current.elapsed, changed)
    });
    resetQualitySample(state);
    state.resize = () => {
        const width = container.clientWidth, height = container.clientHeight;
        if (!width || !height || state.disposed) return;
        const narrow = width <= 700 || height <= 500;
        const size = narrow ? 180 : 146;
        const sheet = narrow || state.visitFrame ? document.querySelector('.story-card')?.getBoundingClientRect() : null;
        const side = sheet && sheet.right < width / 2;
        let lift = sheet && !side ? Math.min(height * .3, (height - sheet.top) * .43) : 0;
        const atOverview = state.narrow === undefined || Math.abs(camera.zoom - overviewZoom(state)) < .001;
        let shift = side ? sheet.right / 2 : 0;
        camera.left = -size * width / height / 2;
        camera.right = -camera.left;
        camera.top = size / 2;
        camera.bottom = -camera.top;
        controls.minZoom = Math.min(.35, overviewZoom(state));
        if (atOverview && !state.follow && !state.viewTween) camera.zoom = overviewZoom(state);
        if (state.narrow !== narrow) {
            state.narrow = narrow;
            dotnet.invokeMethodAsync('SetNarrowScreen', narrow).catch(reportError);
        }
        // A screen-space offset keeps the subject in the free part of the
        // viewport at every zoom, including when Follow moves in closer.
        if (state.visitFrame && sheet) {
            const fit = fitVisit(state, sheet, width, height);
            if (fit.scale > 0) {
                ({ shift, lift } = fit);
                if (state.viewTween) state.viewTween.toZoom = fit.zoom;
                else camera.zoom = fit.zoom;
            }
        }
        if (sheet) camera.setViewOffset(width, height, -shift, lift, width, height);
        else camera.clearViewOffset();
        sizeRenderer(state, width, height);
        wake(state);
    };
    state.observer = new ResizeObserver(state.resize);
    state.observer.observe(container);
    state.observer.observe(document.querySelector('.control-panel'));
    state.sheetObserver = new MutationObserver(() => {
        const sheet = document.querySelector('.story-card');
        if (sheet === state.sheet) return;
        if (state.sheet) state.observer.unobserve(state.sheet);
        state.sheet = sheet;
        if (sheet) state.observer.observe(sheet);
        state.resize();
    });
    state.sheetObserver.observe(container.parentElement, { childList: true });
    state.resize();
    setListeners(state);
    state.visits = createVisits(state, () => wake(state), transition, focusWindow,
        () => state.dotnet.invokeMethodAsync('Shortcut', 'Escape').catch(reportError));
    let pointerDown;
    const activePointers = new Set();
    const stopTracking = () => {
        state.follow = '';
        setCinematic(state, false);
        dotnet.invokeMethodAsync('CameraChanged').catch(reportError);
    };
    town.onControlsStart = () => {
        state.visits.hide();
        wake(state);
        state.visitFrame = state.viewTween = null;
        // OrbitControls also starts on wheel and pinch zoom. Only a drag or a picked story ends orbit.
        if (state.follow) stopTracking();
    };
    town.onPointerDown = event => {
        if (state.visits.apartment) return;
        hideLensTip(state);
        activePointers.add(event.pointerId);
        pointerDown = activePointers.size === 1 && event.isPrimary && (event.button === 0 || event.button === 2)
            ? { id: event.pointerId, x: event.clientX, y: event.clientY } : null;
    };
    renderer.domElement.addEventListener('pointerleave', event => {
        state.visits.clearPreview();
        if (event.pointerType === 'mouse') hideLensTip(state);
    }, { signal: state.listeners.signal });
    town.onPointerMove = event => {
        if (!activePointers.size && event.pointerType !== 'touch') {
            inspectLens(state, event);
            state.visits.move(event);
        }
        if (pointerDown?.id === event.pointerId && Math.hypot(event.clientX - pointerDown.x, event.clientY - pointerDown.y) > 6) {
            pointerDown = null;
            state.visits.hide();
            if (state.cinematic) stopTracking();
        }
    };
    town.onPointerCancel = event => { activePointers.delete(event.pointerId); pointerDown = null; };
    town.onPointerUp = event => {
        const tap = pointerDown, single = activePointers.size === 1 && activePointers.has(event.pointerId);
        activePointers.delete(event.pointerId); pointerDown = null;
        if (!single || !tap || tap.id !== event.pointerId || !event.isPrimary || event.button !== 0 || Math.hypot(event.clientX - tap.x, event.clientY - tap.y) > 6) return;
        const rect = renderer.domElement.getBoundingClientRect();
        pointer.set((event.clientX - rect.left) / rect.width * 2 - 1, -(event.clientY - rect.top) / rect.height * 2 + 1);
        raycaster.setFromCamera(pointer, camera);
        const id = pickStory(world, raycaster);
        const resident = residentAtWindow(state, id);
        if (resident != null) {
            showStory('person-' + resident);
            if (state.world.address.byResident[resident].bedrooms) state.visits.open(resident);
            else focusWindow(resident);
        } else if (id) showStory(id);
        else inspectLens(state, event);
    };
    renderer.domElement.addEventListener('pointerdown', town.onPointerDown); renderer.domElement.addEventListener('pointermove', town.onPointerMove);
    renderer.domElement.addEventListener('pointercancel', town.onPointerCancel); renderer.domElement.addEventListener('pointerup', town.onPointerUp); controls.addEventListener('start', town.onControlsStart);
    renderer.domElement.addEventListener('webglcontextlost', event => {
        event.preventDefault();
        if (state === town && !state.disposed) reportError(new Error('WebGL context was lost. Reload the miniature to restore the renderer.'));
    }, { signal: state.listeners.signal });
    window.maplewood = {
        diagnostics: () => ({ sdk: '.NET 11', renderer: THREE.REVISION, fps: town?.fps, drawCalls: renderer.info.render.calls, triangles: renderer.info.render.triangles, staticBatches: world.drawBatches, dynamicBatches: dynamicModels.count, buildings: world.envelopes.size, landmarks: world.selectable.filter(s => !s.followable && s.kind !== 'MAILBOX').length, stories: world.selectable.length, people: life.snapshot.neighbors.filter(n => n.active).length, vehicles: life.snapshot.cars.filter(c => c.active).length, time: life.snapshot.time, weather: life.snapshot.weather, paused: life.snapshot.paused, follow: town.follow, selected: town.selected, errors: town.errors.slice(), elapsed: life.snapshot.elapsed, frames: town.frames, ownerWorker: town.ownerWorker, helperWorkers: helperWorkers.length, helperFailure, crowdBatches, directCrowdBatches,
            // Existing diagnostics clients can keep reading the original names.
            poseWorkers: helperWorkers.length, poseFailure: helperFailure, poseBatches: 0, gpu: { ...life.gpu }, ready: true }),
        agents: () => life.snapshot,
        intelligence: id => dotnet.invokeMethodAsync('GetIntelligence', id),
        incidents: () => dotnet.invokeMethodAsync('GetIncidents'),
        renderedAgents: () => ({ cars: life.cars.map((c, id) => ({ id, active: c.active, x: c.group.position.x, z: c.group.position.z, yaw: c.group.rotation.y })), neighbors: life.people.map((n, id) => ({ id, active: n.populationActive, visible: n.group.visible, x: n.group.position.x, z: n.group.position.z, yaw: n.group.rotation.y })) }),
        select: showStory,
        camera: view => configure('view', view),
        project: id => { const record = world.storiesById.get(id); if (!record) return null; record.object.updateWorldMatrix(true, false); const p = record.object.getWorldPosition(vector()).add(new THREE.Vector3(0, record.kind === 'VEHICLE' ? 1 : 1.4, 0)).project(camera); return { x: (p.x + 1) / 2 * container.clientWidth, y: (-p.y + 1) / 2 * container.clientHeight }; },
        capture: () => { renderer.shadowMap.needsUpdate = sun.intensity > 0; composer.render(); return renderer.domElement.toDataURL('image/png'); },
        advanceForInspection: async seconds => {
            const snapshot = await town.advance(seconds);
            life.applySnapshot(snapshot); town.snapshot = snapshot;
            updateDebug(town, snapshot.debug);
            cancelAnimationFrame(town.frame); tickFrame(performance.now());
            return window.maplewood.diagnostics();
        },
        lifeMetrics: async () => town.ownerMetrics ? town.ownerMetrics() : null,
        districtBounds: () => world.districtBounds ?? [],
        helperMetrics: () => ({ jobs: directCrowdBatches, computeMilliseconds: helperComputeMilliseconds }),
        renderQuality: () => ({ quality: town.quality, tier: town.quality === 'auto' ? town.autoTier : null, bloom: bloom.enabled, pixelRatio: renderer.getPixelRatio(), samples: composer.readBuffer.samples, ao: ao.enabled, shadowSize: sun.shadow.mapSize.x }),
        animationSamples: () => ({ awning: world.animated.find(a => a.type === 'awning')?.object.rotation.x, flower: world.animated.find(a => a.type === 'flower')?.object.rotation.z, ripple: world.animated.find(a => a.type === 'ripple')?.object.scale.x, door: world.doors[0].leaf.rotation.y, flag: world.animated.find(a => a.type === 'flag')?.object.geometry.attributes.position.getZ(4), train: life.train.group.position.x, trainVelocity: life.train.velocity, rainY: life.rain.geometry.attributes.position.array[1], rainVersion: life.rain.geometry.attributes.position.version, gardenerDroplets: life.droplets.count, birds: life.birds.filter(b => b.roof).map(b => ({ state: b.state, position: b.group.position.toArray(), wing: b.wings[0].rotation.z })), workers: { rose: life.people[1].prop.rotation.x, roseState: life.people[1].state, ed: life.people[2].torso.rotation.x, edState: life.people[2].state } }),
        doorClearances: () => world.doors.map(door => {
            const outward = new THREE.Vector3(0, 0, 1).applyQuaternion(door.baseRotation);
            const origin = door.position.clone().addScaledVector(outward, 1.5); origin.y += 1.5;
            const check = new THREE.Raycaster(origin, outward.negate(), 0, 4);
            const hits = check.intersectObjects(world.staticBatches.children, false);
            return { x: door.position.x, z: door.position.z, angle: door.leaf.rotation.y, firstStaticHit: hits[0]?.distance ?? null };
        }),
        postalPresentation: () => life.people.filter(person => person.role === 'postal').map(person => {
            person.group.updateMatrixWorld(true); const letter = person.prop.getWorldPosition(new THREE.Vector3());
            const slot = world.mailboxes.slice().sort((a, b) => a.distanceTo(letter) - b.distanceTo(letter))[0];
            return { id: person.id, state: person.state, progress: person.actionProgress, visible: person.prop.visible, letter: letter.toArray(), slot: slot.toArray(), distance: slot.distanceTo(letter) };
        })
    };
    town.ownerMetrics = owner ? () => owner.metrics() : null;
    updateDebug(state, snapshot.debug);
    container.appendChild(renderer.domElement);
    state.wakeBubbles = () => wake(state);
    state.bubbles = createBubbles(state, reportError, id => configure('story', id));
    if (previous?.placeNames) configure('placeNames', true);
    if (!previous) {
        state.lastFrame = state.lastTick = state.lastStats = performance.now();
        queueAdvance(state);
        wake(state);
    }
    return census(state);
}

function census(state) {
    const { snapshot } = state;
    let people = 0, outside = 0, home = 0, sleeping = 0, vehicles = 0;
    for (const person of snapshot.neighbors) {
        if (!person.active) continue;
        people++;
        if (!person.inside) outside++;
    }
    for (const room of snapshot.apartments) {
        if (room.occupied) home++;
        if (room.sleeping) sleeping++;
    }
    for (const car of snapshot.cars) if (car.active) vehicles++;
    const fire = snapshot.fire;
    const fireStatus = !fire ? '' : fire.water >= 1 ? 'Trucks returning to the station' :
        (fire.water < 0 ? 'Responding to ' : 'Fighting fire at ') + state.world.storiesById.get(fire.site).name;
    return { people, outside, home, sleeping, vehicles, fireStatus, generation: state.generation,
        time: snapshot.time, elapsed: snapshot.elapsed, weather: snapshot.weather, clockRevision: state.appliedClock };
}

function setCinematic(state, enabled) {
    state.cinematic = state.controls.autoRotate = enabled;
    // Automatic rotation must not build up momentum that outlasts a selection.
    state.controls.enableDamping = !enabled;
}

function showStory(id) {
    const record = town.world.storiesById.get(id);
    if (!record) throw new Error(`No town story exists for ${id}.`);
    id = record.id;
    const room = id.startsWith('person-') ? town.world.visits?.get(Number(id.slice(7)))?.id : null;
    if (town.visits.pinned && town.visits.pinned !== room && town.visits.pinned !== id) town.visits.leave();
    town.windowId = town.followedHome = null;
    town.selected = id; town.follow = ''; town.clicks++;
    if (town.visitFrame) { town.visitFrame = null; town.resize(); }
    town.eventPoint = null;
    town.viewTween = null;
    setCinematic(town, false);
    if (town.narrow) {
        (subject(town, id) ?? record).object.getWorldPosition(town.tracking);
        transition(town.tracking.clone(), Math.max(1.8, town.camera.zoom));
    }
    wake(town);
    town.dotnet.invokeMethodAsync('ShowStory', { id: record.id, name: record.name, kind: record.kind, description: record.description,
        status: record.status, hours: record.hours ?? '', visitors: record.visitors ?? '', followable: record.followable,
        directory: directory(town, id) }).catch(reportError);
}
function reportError(error) {
    console.error('Maplewood:', error);
    if (!town || town.disposed) return;
    const message = error.message || String(error); town.errors.push(message);
    town.dotnet.invokeMethodAsync('ReportFailure', message).catch(e => console.error('Could not report renderer failure:', e));
}
const darkApartment = new THREE.Color('#263f40'), litApartment = new THREE.Color('#efbb65');

export function updateSnapshotEnvironment(world, snapshot) {
    if (world.roomState !== snapshot.apartments) updateApartments(world, snapshot.apartments);
    for (const door of world.doors)
        door.customer = snapshot.neighbors.some(person => person.active &&
            (person.state === 'Entering the shop' || person.state === 'Leaving the shop' ||
                person.state === 'Arriving home' || person.state === 'Leaving home') &&
            Math.hypot(person.x - door.position.x, person.z - door.position.z) < 2.1) ||
            snapshot.visitors?.some(({ driver }) => driver?.reception > .5 &&
                Math.hypot(driver.doorX - door.position.x, driver.doorZ - door.position.z) < 1.5);
}

function updateApartments(world, rooms) {
    world.roomState = rooms;
    for (const apartment of world.apartments.values()) {
        apartment.occupied = apartment.sleeping = apartment.lit = 0;
        apartment.next ??= new Uint8Array(apartment.windows.count);
        apartment.next.fill(0);
    }
    for (const room of rooms ?? []) {
        const apartment = world.apartments.get(room.placeId);
        if (!apartment || room.unit < 0 || room.unit >= apartment.next.length) continue;
        apartment.occupied += Number(room.occupied);
        apartment.sleeping += Number(room.sleeping);
        apartment.lit += Number(room.lit);
        apartment.next[room.unit] = Number(room.lit);
    }
    for (const [id, apartment] of world.apartments) {
        const next = apartment.next;
        apartment.displayed ??= new Uint8Array(next.length).fill(255);
        let changed = false;
        for (let unit = 0; unit < next.length; unit++) if (apartment.displayed[unit] !== next[unit]) {
            apartment.windows.setColorAt(unit, next[unit] ? litApartment : darkApartment);
            apartment.displayed[unit] = next[unit]; changed = true;
        }
        if (changed) apartment.windows.instanceColor.needsUpdate = true;
        const story = world.storiesById.get(id);
        if (story) story.status = `${apartment.occupied} home · ${apartment.sleeping} asleep · ${apartment.lit} lit window${apartment.lit === 1 ? '' : 's'}`;
    }
}

// Changing the number of visible lights recompiles every lit material. Queue
// one mesh for each shader we actually drew, only at the first nightfall.
function prepareLampLighting(state) {
    const { renderer, scene, lampLights, camera } = state;
    if (!lampLights.length || !renderer.extensions.has('KHR_parallel_shader_compile')) return;
    const variants = new Map();
    scene.traverseVisible(mesh => {
        if (!mesh.material?.isMeshStandardMaterial) return;
        const program = renderer.properties.get(mesh.material).currentProgram;
        if (program && !variants.has(program)) variants.set(program, mesh);
    });
    if (!variants.size) return;

    // Use the composer's linear output space without touching the displayed image.
    const first = renderer.info.programs.length;
    const target = renderer.getRenderTarget(), planes = renderer.clippingPlanes;
    const refresh = renderer.shadowMap.needsUpdate;
    const scratch = new THREE.WebGLRenderTarget(1, 1);
    try {
        renderer.setRenderTarget(scratch);
        renderer.shadowMap.needsUpdate = false;
        for (const light of lampLights) light.visible = true;
        let train;
        for (const mesh of variants.values()) {
            if (mesh.material.clippingPlanes?.length) train = mesh;
            else renderer.compile(mesh, camera, scene);
        }
        // Three's compile() reads global clipping. Prime the matching plane
        // count for the train's local clipping, then restore the normal pass.
        if (train) {
            const empty = new THREE.Scene();
            renderer.clippingPlanes = train.material.clippingPlanes;
            renderer.render(empty, camera);
            renderer.compile(train, camera, scene);
            renderer.clippingPlanes = planes;
            renderer.render(empty, camera);
        }
    } finally {
        for (const light of lampLights) light.visible = false;
        renderer.clippingPlanes = planes;
        renderer.shadowMap.needsUpdate = refresh;
        renderer.setRenderTarget(target);
        scratch.dispose();
    }

    // Daytime draws can replace material.currentProgram, so check the queued
    // programs themselves. Sky, windows and pools of light change immediately.
    const programs = renderer.info.programs.slice(first);
    if (!programs.length) return;
    state.lampsCompiling = true;
    // Bound the wait even on drivers that never report completion.
    const deadline = performance.now() + 500;
    const finish = () => {
        if (state.disposed) return;
        if (performance.now() < deadline && programs.some(p => p.program && !p.isReady())) {
            requestAnimationFrame(finish);
            return;
        }
        state.lampsCompiling = false;
        if (state.night > 0) {
            for (const light of lampLights) light.visible = true;
            wake(state);
        }
    };
    requestAnimationFrame(finish);
}

const eveningSky = new THREE.Color('#d7c2a0'), nightSky = new THREE.Color('#172f36');
const rainSky = new THREE.Color('#829c99'), sunset = new THREE.Color('#f6a86b'), twilight = new THREE.Color('#94b6c5');
function updateLighting(state, hour, weather) {
    if (state.litHour === hour && state.litWeather === weather) return;
    state.litHour = hour;
    state.litWeather = weather;
    const { world, scene, sun, moon, hemi, lampLights, glowMat, bloom, renderer } = state;
    const rain = weather === 'rain', cloudy = rain || weather === 'cloudy';
    const daylight = smooth(5, 8, hour) * (1 - smooth(18, 21.5, hour));
    const golden = Math.max(0, 1 - Math.abs(hour - 18) / 2);
    const night = 1 - daylight; state.night = night;
    const background = scene.background ??= new THREE.Color();
    background.set('#c5d7cd').lerp(eveningSky, golden * .55).lerp(nightSky, night * .95);
    if (rain) background.lerp(rainSky, .4 * daylight);
    scene.fog = scene.fog || new THREE.Fog(background, 190, 480); scene.fog.color.copy(background); scene.fog.near = rain ? 205 : 210; scene.fog.far = rain ? 520 : 550;
    sun.intensity = daylight * (cloudy ? 1.6 : 3.5);
    sun.color.set('#fff0cf').lerp(sunset, golden * .65);
    sun.position.set(-45 + (hour - 15.5) * 4, Math.max(30, 95 - golden * 40), 55);
    hemi.intensity = .7 + daylight * (rain ? 1.25 : 1.55); hemi.color.set('#d9e9dc').lerp(twilight, night);
    moon.intensity = night;
    renderer.toneMappingExposure = 1.08 + night * .12;
    world.windows.forEach(mat => { mat.emissiveIntensity = .04 + night * 1.7; });
    if (night > 0 && !state.lampsPrepared) {
        state.lampsPrepared = true;
        // A town starting at night has no daytime programs to reuse.
        if (state.frames > 1) prepareLampLighting(state);
    }
    lampLights.forEach(light => { light.intensity = night * 16; light.visible = night > 0 && !state.lampsCompiling; });
    glowMat.opacity = night * .7;
    world.roadMaterial.roughness = rain ? .18 : .85; world.roadMaterial.metalness = rain ? .35 : 0; world.roadMaterial.color.set(rain ? '#5c7370' : palette.asphalt);
    world.cloudLayer.material.color.set(rain ? '#82969a' : cloudy ? '#d4d9cb' : '#f9f2da');
    for (const cloud of world.clouds) cloud.object.scale.setScalar(rain ? 1.5 : cloudy ? 1.2 : 1);
    bloom.strength = .13 + night * .24;
}

function updateEnvironment(state, dt) {
    const { world, life } = state;
    const { time: hour, elapsed: t, weather } = life.snapshot;
    const snapshotChanged = state.environmentSnapshot !== life.snapshot;
    if (snapshotChanged) {
        updateLighting(state, hour, weather);
        updateSnapshotEnvironment(world, life.snapshot);
        updateStreetLife(world, life.snapshot, state.night);
        updateNightBlock(world, life.snapshot, state.night);
        state.environmentSnapshot = life.snapshot;
    }
    const night = state.night;
    // A gust bends the town in one direction, with a little local flutter.
    // Retain the ordinary light breeze when a different sky is selected.
    const windy = weather === 'windy' && !state.reducedMotion.matches;
    const push = windy ? gust(t) : 0;
    const wind = windy ? 2.1 + push * 3.15 :
        weather === 'rain' ? 2.1 + Math.sin(t * .85) * .55 : weather === 'cloudy' ? 1.4 : 1;
    if (snapshotChanged) for (const animation of world.animated) {
        const object = animation.object, phase = animation.phase || 0;
        switch (animation.type) {
            case 'awning': object.rotation.x = Math.sin(t * 1.4 + phase) * .018 * wind - .083 * push; break;
            case 'flower': object.rotation.z = Math.sin(t * 1.5 + phase) * .07 * wind - .33 * push; object.rotation.x = Math.sin(t * 1.1 + phase) * .04 + .17 * push; break;
            case 'laundry': object.rotation.x = Math.sin(t * 1.4 + phase) * .13 * wind - .28 * push; object.rotation.z = Math.sin(t + phase) * .07 + .32 * push; break;
            case 'fan': object.rotation.y = t * 4; break;
            case 'pole': object.rotation.y = t * 1.7; break;
            case 'ripple': object.scale.setScalar(1 + Math.sin(t * 1.8 + phase) * .13); break;
            case 'neon': animation.material.emissiveIntensity = object.parent.userData.closed ? 0 :
                .15 + night * (1.15 + Math.sin(t * 17) * .035 + (Math.sin(t * 2.7) > .995 ? -.18 : 0)); break;
            case 'minute': object.quaternion.copy(animation.base); object.rotateZ(-(hour % 1) * Math.PI * 2); break;
            case 'hour': object.quaternion.copy(animation.base); object.rotateZ(-(hour % 12) / 12 * Math.PI * 2); break;
            case 'flag': {
                const positions = object.geometry.attributes.position, base = animation.base;
                for (let i = 0; i < positions.count; i++) positions.setZ(i, Math.sin(base[i * 3] * 2.5 - t * (windy ? 5.1 : 2.2)) * .12 * wind * (base[i * 3] / 2.6 + .5));
                positions.needsUpdate = true; object.geometry.computeVertexNormals(); break;
            }
        }
    }
    if (snapshotChanged) world.trees.forEach(tree => {
        const crown = tree.object;
        tree.restX ??= crown.position.x;
        const bend = push * (.22 + .095 * Math.sin(t * 2.1 + tree.phase));
        crown.position.x = tree.restX + bend;
        crown.rotation.z = Math.sin(t * .9 + tree.phase) * .016 - bend * .45;
        crown.rotation.x = Math.sin(t * .7 + tree.phase) * .008 + push * .048;
    });
    world.doors.forEach(door => {
        const phase = (t + door.phase) % 24;
        const ambient = phase > 17 && phase < 22 ? Math.sin((phase - 17) / 5 * Math.PI) * .75 : 0;
        const angle = door.customer ? 1.2 : door.closed ? 0 : ambient;
        if (!life.snapshot.paused) door.leaf.rotation.y = THREE.MathUtils.lerp(door.leaf.rotation.y, angle, 1 - Math.exp(-dt * life.snapshot.speed * 7));
        else if (door.closed && !door.customer) door.leaf.rotation.y = 0;
    });
    world.clouds.forEach(cloud => { if (!life.snapshot.paused) cloud.object.position.x += dt * life.snapshot.speed * cloud.speed * wind; if (cloud.object.position.x > 100) cloud.object.position.x = -100; cloud.object.visible = night < .8; });
}
function wake(state) {
    if (state && !state.disposed && !state.suspended && !state.frame && !document.hidden)
        state.frame = requestAnimationFrame(tickFrame);
}

function tickFrame(now) {
    if (!town) return;
    town.frame = 0;
    try { renderFrame(now); }
    catch (error) { reportError(error); }
}

function setListeners(state) {
    const { controls, dotnet } = state;
    state.listeners = new AbortController();
    const options = { signal: state.listeners.signal };
    state.onMove = () => wake(state);
    controls.addEventListener('change', state.onMove);
    document.addEventListener('keydown', event => {
        if (event.defaultPrevented || event.altKey || event.ctrlKey || event.metaKey ||
            event.target.closest?.('input,textarea,select,[contenteditable=true]')) return;
        const key = event.key === '=' ? '+' : event.key;
        if (![' ', '+', '-', 'Escape'].includes(key) || key === ' ' && event.target.closest?.('button,summary,a')) return;
        event.preventDefault();
        if (!event.repeat || key === '+' || key === '-') dotnet.invokeMethodAsync('Shortcut', key).catch(reportError);
    }, options);
    document.addEventListener('visibilitychange', () => {
        resetQualitySample(state);
        if (document.hidden) {
            cancelAnimationFrame(state.frame);
            state.frame = 0;
            clearTimeout(state.timer);
            dotnet.invokeMethodAsync('SaveNow').catch(reportError);
        } else {
            state.lastFrame = state.lastTick = state.lastStats = performance.now();
            state.lastFrameCount = state.frames;
            state.forceStats = true;
            queueAdvance(state);
            wake(state);
        }
    }, options);
}

// One outstanding advance at a time. The worker needn't wait for the next
// WebGL frame. Hidden time is excluded, and manual edits also work on pause.
function queueAdvance(state) {
    clearTimeout(state.timer);
    if (state.disposed || state.suspended || state.simulationFailed || document.hidden ||
        state.pendingTick || (state.snapshot.paused && !state.refresh)) return;
    const delay = state.refresh ? 0 : Math.max(0, state.lastTick + 100 - performance.now());
    state.timer = setTimeout(() => {
        if (document.hidden || state.disposed || state.suspended) return;
        const now = performance.now(), refresh = state.refresh;
        const seconds = state.snapshot.paused ? 0 : clamp((now - state.lastTick) / 1000, 0, .35);
        state.refresh = false;
        state.lastTick = now;
        // A clock command queued behind this advance belongs to the next
        // frame. Keep the acknowledgement tied to the snapshot it changed.
        const clockRevision = state.requestedClock;
        state.pendingTick = state.advance(seconds).then(snapshot => {
            if (state.disposed) return;
            if (snapshot.moments !== state.snapshot.moments) {
                const ids = snapshot.moments?.filter(m => m.id.startsWith('event-')).map(m => m.id).join(',');
                if (state.incidentIds !== ids) { state.incidentIds = ids; state.forceStats = true; }
            }
            // Replace the selected vehicle's buttons as soon as someone gets in or out.
            if (state.selected.startsWith('car-')) {
                const i = Number(state.selected.slice(4));
                const before = state.snapshot.cars[i].occupants, after = snapshot.cars[i].occupants;
                if (before.length !== after.length || after.some((id, j) => id !== before[j])) state.forceStats = true;
            }
            state.life.applySnapshot(snapshot);
            state.snapshot = snapshot;
            state.appliedClock = clockRevision;
            if (refresh || snapshot.paused) state.forceStats = true;
            updateDebug(state, snapshot.debug);
            wake(state);
        }).catch(error => {
            if (state.disposed) return;
            state.simulationFailed = true;
            reportError(new Error('Life simulation stopped. Reload to restore saved memories. ' + error.message));
        }).finally(() => {
            state.pendingTick = null;
            queueAdvance(state);
        });
    }, delay);
}

export function settingsChanged(clockRevision = 0) {
    if (!town) return;
    if (clockRevision) town.requestedClock = clockRevision;
    town.refresh = true;
    queueAdvance(town);
}

function subject(state, id) {
    if (id.startsWith('person-')) {
        const person = state.snapshot.neighbors[Number(id.slice(7))];
        if (!person?.active) return null;
        if (person.vehicleId != null) return state.world.storiesById.get('car-' + person.vehicleId);
    }
    const record = state.world.storiesById.get(id);
    return record && (record.object.visible || id.startsWith('person-')) ? record : null;
}

function renderFrame(now) {
    const state = town;
    if (!state || state.disposed || state.suspended || document.hidden) return;
    const dt = clamp((now - state.lastFrame) / 1000, 0, .05);
    state.lastFrame = Math.max(now, state.lastFrame);
    state.frames++;
    state.renderer.info.reset();
    sampleQuality(state, now);
    const changedRoom = state.visits.update(dt);
    const animate = !state.snapshot.paused || state.environmentSnapshot !== state.snapshot || changedRoom;
    if (animate) {
        updateEnvironment(state, dt);
        state.life.animate(dt, now / 1000, state.night,
            state.quality === 'efficient' || (state.quality === 'auto' && state.autoTier >= 2), state.reducedMotion.matches);
        state.world.fountain.update(state.life.snapshot, state.life.elapsed, state.fountainClock,
            state.appliedClock, state.reducedMotion.matches);
    }
    if (state.follow) {
        const record = subject(state, state.follow);
        if (record) {
            const id = state.follow.startsWith('person-') ? Number(state.follow.slice(7)) : -1;
            const atWindow = state.snapshot.apartments?.[id]?.occupied &&
                state.snapshot.neighbors[id].interaction?.kind !== 'balcony';
            if (atWindow && state.followedHome !== id) {
                const follow = state.follow;
                focusWindow(id, false);
                state.follow = follow;
            }
            state.followedHome = atWindow ? id : null;
            const delta = state.tracking.copy(atWindow ? state.world.address.byResident[id].position : record.object.position);
            if (!atWindow) delta.y += 1;
            delta.sub(state.controls.target);
            if (!state.viewTween && delta.lengthSq() > .0001) {
                delta.multiplyScalar(1 - Math.exp(-dt * 5));
                state.controls.target.add(delta);
                state.camera.position.add(delta);
                wake(state);
            }
        } else {
            state.follow = '';
            state.dotnet.invokeMethodAsync('CameraChanged').catch(reportError);
        }
    }
    if (state.viewTween) {
        const tween = state.viewTween;
        const u = state.reducedMotion.matches ? 1 : smooth(0, 1, (now - tween.start) / 1100);
        state.controls.target.lerpVectors(tween.fromTarget, tween.toTarget, u);
        state.camera.position.lerpVectors(tween.fromPosition, tween.toPosition, u);
        state.camera.zoom = THREE.MathUtils.lerp(tween.fromZoom, tween.toZoom, u);
        state.camera.updateProjectionMatrix();
        if (u >= 1) state.viewTween = null;
    }
    state.controls.update(dt);
    // The apartment view uses its own camera. Defer town instance uploads
    // until the player returns, including camera-facing effects during pause.
    if (!state.visits.apartment && (state.life.faceStars(state.camera) || animate)) state.dynamicModels.update();
    // Close-up signs and residents stay in view even while panning a paused town.
    const clouds = state.world.cloudLayer;
    clouds.material.opacity = (state.litWeather === 'rain' ? .35 : .48) * (1 - smooth(1.2, 3.6, state.camera.zoom));
    clouds.visible = clouds.count > 0 && clouds.material.opacity > .001;
    state.world.fireflies.update(state);
    state.world.wind.update(state);
    const exploring = !!state.destination || state.camera.zoom > (state.narrow ? .8 : 1.4);
    if (exploring !== state.exploring) {
        state.exploring = exploring;
        state.dotnet.invokeMethodAsync('SetExploring', exploring).catch(reportError);
    }
    const selected = state.world.storiesById.get(state.selected);
    const marker = state.selected && subject(state, state.selected);
    if (!markRoom(state) && (marker || state.eventPoint)) {
        if (marker?.entrance) state.selection.position.copy(marker.entrance);
        else if (marker) marker.object.getWorldPosition(state.selection.position);
        else state.selection.position.copy(state.eventPoint);
        const onBalcony = state.selected.startsWith('person-') &&
            state.snapshot.neighbors[Number(state.selected.slice(7))]?.interaction?.kind === 'balcony';
        state.selection.position.y = onBalcony ? marker.object.position.y + .09 : .55;
        const pixel = (state.camera.top - state.camera.bottom) / (state.renderHeight * state.camera.zoom);
        state.selection.scale.setScalar(Math.max(12 * pixel, marker?.entrance ? 1.05 : marker?.followable ? 1.2 : state.eventPoint ? 1.6 : 3.5));
        for (const ring of state.selection.children) ring.material.depthTest = !!state.eventPoint || !!marker?.entrance || !!state.debugView;
        state.selection.visible = true;
    } else state.selection.visible = false;
    state.renderer.shadowMap.needsUpdate = state.sun.intensity > 0 &&
        (animate || state.renderer.shadowMap.needsUpdate || !state.sun.shadow.map);
    refreshLens(state);
    if (state.visits.apartment) state.visits.apartment.draw();
    else {
        state.composer.render();
        state.bubbles.draw();
    }
    if (state.forceStats || now - state.lastStats >= 1200) {
        if (now - state.lastStats > 400) {
            state.fps = Math.round((state.frames - state.lastFrameCount) * 1000 / (now - state.lastStats));
            state.lastFrameCount = state.frames;
            state.lastStats = now;
        }
        state.forceStats = false;
        const snapshot = state.snapshot;
        state.dotnet.invokeMethodAsync('UpdateStats', {
            ...census(state),
            directory: directory(state, state.selected),
            emptyLens: snapshot.debug && !snapshot.debug.lines.length && !snapshot.debug.markers.length ? snapshot.debug.mode : '',
            selectedId: state.selected, visitors: selected?.visitors ?? '',
            selectedStatus: selected && !marker ? 'Currently away' : selected?.status ?? ''
        }).catch(reportError);
    }
    if (now - state.lastFocus > 2500) {
        state.lastFocus = now;
        const x = Math.round(state.controls.target.x / 4) * 4, z = Math.round(state.controls.target.z / 4) * 4;
        if (x !== state.focusX || z !== state.focusZ) {
            state.focusX = x; state.focusZ = z;
            state.dotnet.invokeMethodAsync('SetSimulationFocus', x, z).catch(reportError);
        }
    }
    if (!state.snapshot.paused || state.cinematic || state.viewTween) wake(state);
}

let memoryDatabase;
// Keep version keys alongside numeric seed keys so old memory JSON remains readable.
const memoryVersions = new Map();
function openMemoryDatabase() {
    memoryDatabase ??= new Promise((resolve, reject) => {
        const request = indexedDB.open('maplewood-society', 1);
        request.onupgradeneeded = () => request.result.createObjectStore('memories');
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => { memoryDatabase = null; reject(request.error); };
        request.onblocked = () => { memoryDatabase = null; reject(new Error('Close another Maplewood tab to upgrade local memory storage.')); };
    });
    return memoryDatabase;
}
export async function saveMemory(seed, json) {
    const database = await openMemoryDatabase();
    await new Promise((resolve, reject) => {
        const transaction = database.transaction('memories', 'readwrite');
        const store = transaction.objectStore('memories');
        const key = 'revision-' + seed, expected = memoryVersions.get(seed) ?? 0;
        const version = store.get(key);
        version.onsuccess = () => {
            if ((version.result ?? 0) !== expected) {
                reject(new Error('Another tab saved this town. Reload to use the newer history.'));
                transaction.abort();
                return;
            }
            try {
                store.put(json, seed);
                store.put(expected + 1, key);
            } catch (error) {
                reject(error);
                transaction.abort();
            }
        };
        transaction.oncomplete = () => { memoryVersions.set(seed, expected + 1); resolve(); };
        transaction.onerror = () => reject(transaction.error);
        transaction.onabort = () => reject(transaction.error ?? new Error('Memory storage was interrupted.'));
    });
}
export async function loadMemory(seed) {
    const database = await openMemoryDatabase();
    const saved = await new Promise((resolve, reject) => {
        const transaction = database.transaction('memories', 'readonly');
        const store = transaction.objectStore('memories');
        const request = store.get(seed), version = store.get('revision-' + seed);
        transaction.oncomplete = () => {
            memoryVersions.set(seed, version.result ?? 0);
            resolve(request.result ?? null);
        };
        transaction.onabort = () => reject(transaction.error ?? new Error('Reading memories was interrupted.'));
    });
    if (saved !== null) return saved;
    const key = `maplewood-society-v1-${seed}`, legacy = localStorage.getItem(key);
    if (legacy !== null) { await saveMemory(seed, legacy); localStorage.removeItem(key); }
    return legacy;
}
export async function restoreWorker(owner, seed) {
    const json = await loadMemory(seed);
    if (json) await owner.importMemory(json);
}
export async function saveWorker(owner, seed) {
    await saveMemory(seed, await owner.exportMemory());
}

export async function suspendSimulation() {
    const state = town;
    state.suspended = true;
    clearTimeout(state.timer);
    cancelAnimationFrame(state.frame);
    state.frame = 0;
    await state.pendingTick;
}

export function resumeSimulation() {
    if (!town) return;
    town.suspended = false;
    town.lastFrame = town.lastTick = town.lastStats = performance.now();
    town.lastFrameCount = town.frames;
    town.forceStats = true;
    queueAdvance(town);
    wake(town);
}

export async function resetSimulation(owner, localSnapshot, seed = 1946) {
    const previous = town, previousApi = window.maplewood;
    try {
        // Build the new seed offscreen. The old renderer remains intact until
        // the replacement has a complete scene, callback set and first pose.
        const initial = await initialize(previous.container.id, previous.dotnet, owner, previous.quality, localSnapshot, seed);
        town.destination = previous.destination;
        town.camera.position.copy(previous.camera.position);
        town.camera.zoom = previous.camera.zoom;
        town.controls.target.copy(previous.controls.target);
        town.camera.updateProjectionMatrix();
        town.controls.update();
        disposeRenderer(previous);
        return initial;
    } catch (error) {
        if (town !== previous) disposeRenderer(town);
        town = previous;
        window.maplewood = previousApi;
        throw error;
    }
}

function transition(target, zoom, offset = new THREE.Vector3(65, 74, 80), area = null) {
    const state = town; state.follow = ''; setCinematic(state, false);
    state.viewTween = { start: performance.now(), fromTarget: state.controls.target.clone(), toTarget: target, fromPosition: state.camera.position.clone(), toPosition: target.clone().add(offset), fromZoom: state.camera.zoom, toZoom: zoom };
    const previous = state.visitFrame;
    state.visitFrame = null;
    if (area) {
        // Project once into camera space. Reuse the bounds when a sheet grows
        // or the screen rotates. Manual zoom and orbit release the framing.
        const rotation = new THREE.Matrix4().lookAt(offset, new THREE.Vector3(), state.camera.up).transpose();
        const bounds = area.box.clone().translate(target.clone().negate()).applyMatrix4(rotation);
        state.visitFrame = { bounds, zoom };
    }
    if (area || previous) state.resize();
}
function overviewZoom(state) {
    // Project the full board instead of cropping the new northern street.
    const depth = state.world.layout.depth;
    const width = Math.abs(state.world.layout.visitorGates?.[0]?.x ?? 57) * 2 + 12;
    const diagonal = Math.max(126 * .775 + depth * .633, width * .775 + 58 * .633 + 44);
    return Math.min(146 / (diagonal * .62 + 47), (state.camera.right - state.camera.left) / (diagonal + 21));
}

// A room or courtyard can fit above a story card on a tablet, beside it
// on a laptop, or only in the strip above a phone sheet. Compare those two
// rectangles in screen pixels, preserving the real world-space event target.
function fitVisit(state, sheet, width, height) {
    const frame = state.visitFrame;
    const bounds = frame.bounds;
    const margin = 10;
    const header = document.querySelector('.masthead').getBoundingClientRect();
    const panel = document.querySelector('.control-panel');
    const controls = panel.getBoundingClientRect();
    const bottom = document.querySelector('.view-dock').getBoundingClientRect().top - margin;
    let top = header.bottom + (state.visitingMoment ? margin : 64);
    let right = width - margin;
    if (controls.height > 0) {
        if (panel.classList.contains('collapsed')) top = Math.max(top, controls.bottom + margin);
        else right = controls.left - margin;
    }
    const unit = height / (state.camera.top - state.camera.bottom);
    const fit = (left, floor) => {
        const scale = Math.min((right - left) / (bounds.max.x - bounds.min.x),
            (floor - top) / (bounds.max.y - bounds.min.y));
        const pixels = clamp(scale, unit, unit * frame.zoom);
        return {
            scale, zoom: pixels / unit,
            shift: (left + right - width - (bounds.min.x + bounds.max.x) * pixels) / 2,
            lift: (height - top - floor - (bounds.min.y + bounds.max.y) * pixels) / 2
        };
    };
    const above = fit(margin, sheet.top - margin);
    const beside = fit(sheet.right + margin, bottom);
    return above.scale > beside.scale ? above : beside;
}
// Evaluate the sight line once per visit. Try the reader's front first, then
// walk around the target if a shop wall would hide the action.
function momentAngle(world, target, facing, breakdown, elevation = 79) {
    const rays = [new THREE.Ray(target)];
    if (breakdown && facing != null) {
        // A clear sight line to the roof can still leave the driver behind a
        // storefront. Check both ends of the curb-side walk at waist height.
        const x = Math.sin(facing), z = Math.cos(facing);
        for (const along of [-.42, 1.44]) {
            rays.push(new THREE.Ray(new THREE.Vector3(
                target.x + x * 1.64 + z * along, 1, target.z + z * 1.64 - x * along)));
        }
    }
    const blocks = [];
    for (const { p, w, h, d, bottom, centerZ } of world.envelopes.values()) {
        const bounds = new THREE.Box3(
            new THREE.Vector3(-w / 2, bottom, centerZ - d / 2),
            new THREE.Vector3(w / 2, bottom + h + 1, centerZ + d / 2)
        ).applyMatrix4(p.matrixWorld);
        if (breakdown) bounds.expandByScalar(.6);
        if (!bounds.containsPoint(target) && bounds.distanceToPoint(target) < 30) blocks.push(bounds);
    }
    for (const turn of [0, -1, 1, -2, 2, 3, -3, 4]) {
        const angle = (facing == null ? .68 : facing + .48) + turn * Math.PI / 4;
        const offset = new THREE.Vector3(Math.sin(angle) * 103, elevation, Math.cos(angle) * 103);
        for (const ray of rays) ray.direction.copy(offset).normalize();
        if (!blocks.some(block => rays.some(ray => ray.intersectsBox(block)))) return offset;
    }
    return new THREE.Vector3(35, 110, 50);
}

function focusWindow(id, pinned = true) {
    const view = roomView(town, id);
    if (!view || !town.snapshot.neighbors[id].active) return;
    town.windowId = pinned ? id : null;
    transition(view.target, town.narrow ? 9 : 11.7, view.offset);
}

function closerLook(id) {
    const record = subject(town, id);
    if (!record) return;
    const point = record.object.getWorldPosition(vector());
    const width = town.camera.right - town.camera.left;
    if (town.visits.pin(id)) return;
    if (town.world.address.byBuilding.has(id)) {
        const court = record.kind === 'APARTMENTS';
        const offset = new THREE.Vector3(34, 45, 103).applyQuaternion(record.object.quaternion);
        point.y += court ? 8.6 : 4.3;
        transition(point, court ? 5.85 : Math.min(7, width / 16), offset);
    } else if (id === 'place-7') {
        transition(new THREE.Vector3(-33, 4.4, 37.7), Math.min(9.1, width / 18.5), new THREE.Vector3(85, 68, 100));
    } else if (record.momentArea) {
        point.y += 1.48;
        transition(point, 11, new THREE.Vector3(13, 59, 103), record.momentArea);
    } else if (id.startsWith('person-')) {
        const index = Number(id.slice(7));
        const n = town.snapshot.neighbors[index];
        const inside = town.world.visits?.get(index);
        if (inside && town.visits.pin(inside.id)) return;
        if (n.interaction?.kind === 'balcony') {
            point.y += 1;
            transition(point, 10, momentAngle(town.world, point, n.interaction.yaw, false, 45));
        } else if (town.snapshot.apartments[index].occupied) focusWindow(index, false);
        else {
            point.y += 1;
            const indoors = n.activity === 'tavern' || n.activity === 'press';
            transition(point, 10, indoors ? new THREE.Vector3(13, 58, 104) : momentAngle(town.world, point, n.yaw, false));
        }
    } else transition(point.add(new THREE.Vector3(0, 2, 0)), 2.8);
}

function focusFire({ x, z }) {
    transition(new THREE.Vector3(x, 6, z), town.narrow ? 2.9 : 4.8, new THREE.Vector3(-Math.sign(x) * 110, 100, 32));
}

// Move only the story sheet and keep keyboard focus on the original control.
export function revealDecision(history) {
    const sheet = history?.closest('.story-card');
    const selected = history?.querySelector('.journey-step[aria-pressed=true]');
    if (!sheet || !selected) return;
    const heading = selected.closest('.journey-node').querySelector('.journey-meta');
    const top = sheet.querySelector('.choice-switch').getBoundingClientRect().bottom + 8;
    const offset = sheet.scrollTop + heading.getBoundingClientRect().top - top;
    // Keep the title and picker visible for short histories when the forecast also fits.
    const target = history.querySelector('.forecast-options, .forecast-note') ?? selected;
    const fits = target.getBoundingClientRect().bottom + sheet.scrollTop <= sheet.getBoundingClientRect().bottom;
    const firstRow = heading.getBoundingClientRect().top === history.querySelector('.journey-meta').getBoundingClientRect().top;
    sheet.scrollTop = firstRow && fits ? 0 : offset;
}

export function viewingCurrentDecision(history) {
    const sheet = history?.closest('.story-card');
    if (!sheet) return false;
    const top = sheet.querySelector('.choice-switch').getBoundingClientRect().bottom;
    const bottom = sheet.getBoundingClientRect().bottom;
    return [...history.querySelectorAll('.journey-step[aria-pressed=true], .journey-future')].some(item => {
        const box = item.getBoundingClientRect();
        return Math.min(box.bottom, bottom) - Math.max(box.top, top) >= Math.min(60, box.height);
    });
}

export function configure(key, value) {
    if (!town) throw new Error('The town renderer is not initialized.');
    wake(town);
    if (['cinematic', 'follow', 'clearSelection', 'event', 'view', 'visit'].includes(key)) {
        town.windowId = town.followedHome = null;
    }
    if (['cinematic','event','view','window'].includes(key) || key === 'follow' && value)
        town.visits.leave();
    switch (key) {
        case 'quality':
            changeQuality(town, value); break;
        case 'cinematic': town.viewTween = null; town.follow = ''; setCinematic(town, value); break;
        case 'follow':
            town.viewTween = null; town.follow = value; setCinematic(town, false);
            if (value) { town.camera.zoom = Math.max(2.7, town.camera.zoom); town.camera.updateProjectionMatrix(); }
            break;
        case 'clearSelection':
            town.visitFrame = null; town.selected = ''; town.selection.visible = false;
            town.visits.leave(true); break;
        case 'apartment':
            showStory('person-' + value);
            town.visits.open(value); break;
        case 'bubbles': town.bubbles.set(value); break;
        case 'placeNames': town.bubbles.setNames(town.placeNames = !!value); break;
        case 'endMoment':
            town.visits.event(null);
            town.visitFrame = null; town.visitingMoment = false; town.eventPoint = null; break;
        case 'event': {
            town.bubbles.close();
            town.visitingMoment = true;
            town.selected = '';
            town.eventPoint = null;
            if (value.kind === 'studio') {
                const studio = town.world.interiors.get('studio');
                town.visits.event(studio.id);
                transition(studio.box.getCenter(new THREE.Vector3()), 10, new THREE.Vector3(11, 90, -110), studio);
            } else if (value.kind === 'fire') {
                focusFire(value);
            } else if (value.kind === 'concert') {
                // Keep the quartet between the maple canopy and the hourly jets.
                transition(new THREE.Vector3(value.x, 1.7, value.z + .85), town.narrow ? 8 : 12, new THREE.Vector3(-13, 36, 106));
            } else if (value.kind === 'train' && value.height != null) {
                const span = town.camera.right - town.camera.left;
                transition(new THREE.Vector3(value.x, value.height, value.z), Math.min(11.6, span / 10.6), new THREE.Vector3(26, 104, 105));
            } else if (value.kind === 'bijou') {
                const width = town.camera.right - town.camera.left;
                transition(new THREE.Vector3(value.x + 1.26, 2.78, value.z), Math.min(12, width / 10), new THREE.Vector3(90, 57, 100));
            } else if (['fight', 'arrest'].includes(value.kind) && value.x >= 3 && value.x <= 15 && value.z >= 27 && value.z <= 37.2) {
                const station = town.world.interiors.get('place-6');
                town.visits.event(station.id);
                transition(station.box.getCenter(new THREE.Vector3()), 11, new THREE.Vector3(18, 85, 103), station);
            } else if (value.kind === 'breakdown' && value.x >= 27 && value.x <= 39 && value.z >= 24.5 && value.z <= 31.4) {
                const garage = town.world.interiors.get('place-9');
                town.visits.event(garage.id);
                transition(garage.box.getCenter(new THREE.Vector3()), 12, new THREE.Vector3(31, 109, 91), garage);
            } else if (value.kind === 'nightowl' || value.kind === 'edition' || value.kind === 'strays') {
                const yard = value.kind === 'strays';
                const site = yard ? 'wash-yard' : value.kind === 'nightowl' ? 'tavern' : 'press';
                if (!yard) town.visits.event(site);
                const target = new THREE.Vector3(value.x, yard ? .86 : 1.98, value.z);
                transition(target, 12, new THREE.Vector3(yard ? -7 : 10, yard ? 55 : 51, 103),
                    town.world.storiesById.get(site).momentArea);
            } else if (value.kind === 'barclose') {
                const target = new THREE.Vector3(value.x, 1.4, value.z + .55);
                const sidewalk = new THREE.Box3(new THREE.Vector3(value.x - 4.5, 0, value.z - .1),
                    new THREE.Vector3(value.x + 4.5, 2.4, value.z + 1.5));
                transition(target, 10, momentAngle(town.world, target, value.facing, false, 50), { box: sidewalk });
            } else if (['produce', 'provisions', 'liquor'].includes(value.kind)) {
                const target = new THREE.Vector3(value.x, 1.4, value.z);
                transition(target, 9, momentAngle(town.world, target, value.facing, false, 63));
            } else if (value.kind === 'garden') {
                transition(new THREE.Vector3(value.x, 1.27, value.z), 12, new THREE.Vector3(63, 72, 90),
                    town.world.storiesById.get('allotment').momentArea);
            } else if (value.kind === 'balcony') {
                const target = new THREE.Vector3(value.x, value.height, value.z);
                transition(target, town.narrow ? 9 : 11.5, momentAngle(town.world, target, value.facing, false, 45));
            } else if (value.kind === 'rain') {
                // Town-wide weather has no single actor. Show the roofs and gutters on Main Street.
                transition(new THREE.Vector3(-26, 3, 0), 2.65);
            } else {
                const target = new THREE.Vector3(value.x, value.height ?? 1.4, value.z);
                if (value.townEvent && !['lunch', 'dinner', 'recess', 'schoolrun', 'dismissal', 'fight', 'arrest'].includes(value.kind)) town.eventPoint = target;
                const zoom = value.kind === 'train' ? 2.75 : ['breakdown', 'fight', 'arrest', 'accident'].includes(value.kind) ? 8 :
                    ['lunch', 'dinner', 'recess'].includes(value.kind) ? 7.2 : value.townEvent ? 5 : 8.5;
                transition(target, zoom, momentAngle(town.world, target, value.facing, value.kind === 'breakdown'));
            }
            break;
        }
        case 'zoom':
            if (town.visits.apartment) {
                const camera = town.visits.apartment.camera;
                camera.zoom = clamp(camera.zoom * value,.65,3.5);
                camera.updateProjectionMatrix();
                break;
            }
            town.viewTween = town.visitFrame = null; town.camera.zoom = clamp(town.camera.zoom * value, town.controls.minZoom, town.controls.maxZoom); town.camera.updateProjectionMatrix(); break;
        case 'visit': closerLook(value); break;
        case 'story': showStory(value); closerLook(value); break;
        case 'window': focusWindow(value); break;
        case 'view':
            town.destination = value === 'overview' ? '' : value;
            town.eventPoint = null;
            town.follow = ''; setCinematic(town, false);
            if (value === 'overview') transition(new THREE.Vector3(0, 1.5, town.world.layout.centerZ), overviewZoom(town), new THREE.Vector3(116, 140, 142));
            else if (value === 'square') transition(new THREE.Vector3(0, 2, 0), 2.65);
            else if (value.startsWith('home-')) focusFire(town.world.layout.sites.find(s => s.id === value));
            else if (value === 'mainstreet') transition(new THREE.Vector3(-30, 3, 0), 2.75, new THREE.Vector3(70, 62, 65));
            else if (value === 'firehouse') transition(new THREE.Vector3(-62, 3, 58), town.narrow ? 3.4 : 5.5, new THREE.Vector3(-29, 78, 115));
            else if (value === 'studio') transition(new THREE.Vector3(-62, 2, 74), town.narrow ? 5 : 8, new THREE.Vector3(11, 90, -110));
            else if (value === 'station') transition(new THREE.Vector3(-28, 3, -43), 2.75, new THREE.Vector3(60, 60, 65));
            else if (value === 'district') {
                transition(new THREE.Vector3(1, 3.2, 66), town.narrow ? 1.88 : 2.54, new THREE.Vector3(63, 99, 98));
            } else if (value === 'northend') {
                const span = town.camera.right - town.camera.left;
                // Portrait screens have room for the streets leading up to the block.
                const center = Math.min(86, Math.max(73, 86 * town.container.clientWidth / town.container.clientHeight));
                transition(new THREE.Vector3(0, 3.5, center), Math.min(3.25, span / 87), new THREE.Vector3(12, 88, 106));
            }
            break;
    }
}
export function dispose() {
    if (town) disposeRenderer(town);
    town = null;
    delete window.maplewood;
    helperGeneration++;
    helperWorkers.forEach(worker => worker.terminate());
    helperWorkers = [];
}

function disposeRenderer(town) {
    town.disposed = true;
    updateDebug(town, null);
    clearTimeout(town.timer);
    town.visits?.dispose();
    town.bubbles?.dispose();
    town.listeners?.abort();
    town.controls.removeEventListener('change', town.onMove);
    town.sheetObserver?.disconnect();
    cancelAnimationFrame(town.frame); town.observer.disconnect();
    town.renderer.domElement.removeEventListener('pointerdown', town.onPointerDown); town.renderer.domElement.removeEventListener('pointermove', town.onPointerMove);
    town.renderer.domElement.removeEventListener('pointercancel', town.onPointerCancel); town.renderer.domElement.removeEventListener('pointerup', town.onPointerUp);
    town.controls.removeEventListener('start', town.onControlsStart); town.controls.dispose();
    const geometries = new Set(), materials = new Set(), textures = new Set();
    const collect = root => root.traverse(object => { if (object.isInstancedMesh) object.dispose(); if (object.geometry) geometries.add(object.geometry); for (const mat of Array.isArray(object.material) ? object.material : object.material ? [object.material] : []) { materials.add(mat); for (const value of Object.values(mat)) if (value?.isTexture) textures.add(value); } });
    collect(town.scene); town.dynamicModels.sources.forEach(collect);
    textures.forEach(t => t.dispose()); geometries.forEach(g => g.dispose()); materials.forEach(m => m.dispose());
    town.life.dispose();
    town.composer.passes.forEach(pass => pass.dispose?.());
    town.composer.dispose();
    town.sun.shadow.dispose();
    town.renderer.dispose();
    town.renderer.domElement.remove();
}
