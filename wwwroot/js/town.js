import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/addons/postprocessing/RenderPass.js';
import { SSAOPass } from 'three/addons/postprocessing/SSAOPass.js';
import { UnrealBloomPass } from 'three/addons/postprocessing/UnrealBloomPass.js';
import { OutputPass } from 'three/addons/postprocessing/OutputPass.js';
import { createWorld, palette } from './world.js';
import { createLife, batchAnimatedModels } from './life.js';

let town;
let poseWorkers = [], poseGeneration = 0, poseBatches = 0, crowdBatches = 0, directCrowdBatches = 0, poseFailure = '';
let helperComputeMilliseconds = 0;
const lifeOwners = new Set();
let ownerSequence = 0;
const reconnectLifeHelpers = () => lifeOwners.forEach(owner => owner.connectHelpers());
const vector = () => new THREE.Vector3();
const clamp = THREE.MathUtils.clamp;
const smooth = (a, b, x) => { const t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); };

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
            if (!failed && lifeOwners.has(client) && data.epoch === poseGeneration) {
                crowdBatches += data.count; directCrowdBatches += data.count;
                helperComputeMilliseconds += data.computeMilliseconds;
            }
            return;
        }
        if (data.type === 'crowdTimeout' || data.type === 'crowdFailure') {
            if (failed || !lifeOwners.has(client) || data.epoch !== undefined && data.epoch !== poseGeneration) return;
            const workers = poseWorkers; poseWorkers = []; poseGeneration++; poseFailure = data.error || 'Crowding workers timed out.';
            workers.forEach(helper => helper.terminate());
            reconnectLifeHelpers();
            if (town) town.dotnet.invokeMethodAsync('WorkerFailure', `Life helper workers stopped; using local crowding and animation: ${poseFailure}`).catch(reportError);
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
    const client = {
        initialize: seed => json('Initialize', [seed]),
        advance: seconds => json('Advance', [seconds]),
        metrics: () => json('Metrics', []),
        inspect: id => json('Inspect', [id]),
        incidents: () => json('Incidents', []),
        exportMemory: () => call('ExportMemory'),
        importMemory: value => call('ImportMemory', [value]),
        configure: (key, value) => call('Configure', [key, JSON.stringify(value)]),
        focus: (x, z) => call('Focus', [x, z]),
        poses: inputs => json('Poses', [JSON.stringify(inputs)]),
        crowds: (agents, start, end) => json('Crowds', [agents, start, end]),
        drain: () => call('Barrier'),
        connectHelpers: () => {
            if (typeof MessageChannel !== 'function') return;
            const ports = poseWorkers.map(helper => {
                const channel = new MessageChannel();
                helper.attachCrowdPort(channel.port2, ownerId);
                return channel.port1;
            });
            worker.postMessage({ type: 'helpers', epoch: poseGeneration }, ports);
        },
        attachCrowdPort: (port, id) => worker.postMessage({ type: 'crowdPort', ownerId: id }, [port]),
        detachCrowdPort: id => worker.postMessage({ type: 'detachCrowdPort', ownerId: id }),
        terminate: () => {
            if (lifeOwners.delete(client)) poseWorkers.forEach(helper => helper.detachCrowdPort(ownerId));
            fail('The life worker was terminated.'); worker.terminate();
        }
    };
    if (isOwner) { lifeOwners.add(client); client.connectHelpers(); }
    return client;
}

async function distributeCrowding(agents, length) {
    const workers = poseWorkers.slice(), generation = poseGeneration;
    if (!workers.length) return '';
    try {
        const result = await Promise.all(workers.map((worker, i) =>
            worker.crowds(agents, Math.floor(i * length / workers.length), Math.floor((i + 1) * length / workers.length))));
        if (generation !== poseGeneration) return '';
        crowdBatches += workers.length;
        return JSON.stringify(result.flat());
    } catch (error) {
        if (generation === poseGeneration) {
            poseFailure = error.message; poseWorkers = []; poseGeneration++;
            workers.forEach(worker => worker.terminate());
            reconnectLifeHelpers();
            if (town) town.dotnet.invokeMethodAsync('WorkerFailure', `Life helper workers stopped; using local crowding and animation: ${error.message}`).catch(reportError);
        }
        return '';
    }
}

export async function configureLifeWorkers(count) {
    if (!Number.isInteger(count) || count < 1 || count > 8) throw new Error('Choose between 1 and 8 life workers.');
    const staged = [];
    try {
        for (let i = 1; i < count; i++) staged.push(await createLifeWorker(false));
    } catch (error) {
        staged.forEach(worker => worker.terminate());
        throw error;
    }
    const old = poseWorkers;
    poseWorkers = staged; poseGeneration++; poseFailure = '';
    old.forEach(worker => worker.terminate());
    reconnectLifeHelpers();
}

function computeResidentPoses(state, snapshot) {
    if (!poseWorkers.length) return;
    const generation = poseGeneration, workers = poseWorkers.slice();
    const inputs = snapshot.neighbors.filter(person => person.active && !person.inside)
        .map(person => ({ id: person.id, phase: person.phase, walking: person.walking, role: person.role, state: person.state }));
    const batches = workers.map(() => []);
    inputs.forEach((input, i) => batches[i % batches.length].push(input));
    Promise.all(workers.map((worker, i) => worker.poses(batches[i]))).then(results => {
        // Poses are presentation-only: never apply results from an old snapshot or worker pool.
        if (state.disposed || generation !== poseGeneration || state.snapshot !== snapshot) return;
        state.life.applyWorkerPoses(results.flat()); poseBatches += workers.length;
    }).catch(error => {
        if (generation !== poseGeneration || state.disposed) return;
        poseFailure = error.message; poseWorkers = []; poseGeneration++;
        workers.forEach(worker => worker.terminate());
        reconnectLifeHelpers();
        state.dotnet.invokeMethodAsync('WorkerFailure', `Life helper workers stopped; using local crowding and animation: ${error.message}`).catch(reportError);
    });
}

export async function initialize(containerId, dotnet, owner) {
    if (town) dispose();
    const container = document.getElementById(containerId);
    if (!container) throw new Error('The town canvas container is missing.');
    const scene = new THREE.Scene();
    const mobile = container.clientWidth < 700;
    const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: false, powerPreference: 'high-performance' });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, mobile ? 1.25 : 1.5));
    renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    renderer.shadowMap.autoUpdate = false;
    renderer.toneMapping = THREE.ACESFilmicToneMapping; renderer.toneMappingExposure = 1.14;
    renderer.outputColorSpace = THREE.SRGBColorSpace;
    renderer.localClippingEnabled = true;
    renderer.info.autoReset = false;
    container.appendChild(renderer.domElement);
    const camera = new THREE.OrthographicCamera(-100, 100, 75, -75, .1, 700);
    camera.position.set(116, 140, 142);
    const controls = new OrbitControls(camera, renderer.domElement);
    controls.target.set(0, 1.5, 0); controls.enableDamping = true; controls.dampingFactor = .065;
    controls.minZoom = .35; controls.maxZoom = 5; controls.minPolarAngle = .24; controls.maxPolarAngle = Math.PI / 2.25;
    controls.maxTargetRadius = 80; controls.cursor.set(0, 0, 0); controls.autoRotateSpeed = .28;
    controls.screenSpacePanning = true; controls.update();
    const hemi = new THREE.HemisphereLight('#d9e9dc', '#98866c', 2.25); scene.add(hemi);
    const sun = new THREE.DirectionalLight('#fff0cb', 4.1); sun.position.set(-45, 95, 55);
    sun.castShadow = true; sun.shadow.mapSize.set(mobile ? 1024 : 2048, mobile ? 1024 : 2048);
    Object.assign(sun.shadow.camera, { left: -85, right: 85, top: 85, bottom: -85, near: 1, far: 240 });
    sun.shadow.bias = -.0003; sun.shadow.normalBias = .09; sun.shadow.radius = 3; scene.add(sun);
    const moon = new THREE.DirectionalLight('#9cbed5', 0); moon.position.set(40, 90, -35); scene.add(moon);
    const advance = owner ? seconds => owner.advance(seconds) : seconds => dotnet.invokeMethodAsync('Advance', seconds);
    const snapshot = await advance(0);
    const world = createWorld(scene, snapshot.layout);
    controls.target.z = snapshot.layout.centerZ; controls.cursor.z = snapshot.layout.centerZ;
    camera.position.z += snapshot.layout.centerZ;
    controls.maxTargetRadius = 150; controls.update();
    sun.target.position.z = snapshot.layout.centerZ; scene.add(sun.target);
    Object.assign(sun.shadow.camera, { left: -140, right: 140, top: 140, bottom: -140, far: 340 });
    const life = createLife(world, snapshot, status => dotnet.invokeMethodAsync('ComputeStatus', status).catch(reportError));
    world.finishStatics();
    const animatedRoots = world.dynamic.children.filter(object => object.isGroup || world.animated.some(animation => animation.type !== 'neon' && animation.object === object));
    const dynamicModels = batchAnimatedModels(scene, animatedRoots);
    const lampLights = [];
    for (const lamp of world.lamps.filter((_, i) => i % Math.ceil(world.lamps.length / 16) === 0)) {
        const light = new THREE.PointLight('#ffcb74', 0, 13, 2); light.position.set(lamp.x, 4.9, lamp.z); scene.add(light); lampLights.push(light);
    }
    for (const [x, y, z, color] of [[-33, 5, 39, '#ffc777'], [-7, 5, 38, '#ff9d6a'], [2, 3, 1.5, '#90d6cd'], [33, 3, 36, '#ffd58b']]) {
        const light = new THREE.PointLight(color, 0, 16, 2); light.position.set(x, y, z); scene.add(light); lampLights.push(light);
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
    const selection = new THREE.Mesh(new THREE.TorusGeometry(1, .035, 4, 64), new THREE.MeshBasicMaterial({ color: '#f6daa2', transparent: true, opacity: .85, depthTest: false }));
    selection.rotation.x = -Math.PI / 2; selection.visible = false; selection.renderOrder = 10; scene.add(selection);
    const composer = new EffectComposer(renderer);
    composer.addPass(new RenderPass(scene, camera));
    const ao = new SSAOPass(scene, camera, container.clientWidth, container.clientHeight, 12);
    ao.normalMaterial.clippingPlanes = life.train.bounds;
    ao.kernelRadius = 1.1; ao.minDistance = .001; ao.maxDistance = .065; ao.enabled = !mobile; composer.addPass(ao);
    const bloom = new UnrealBloomPass(new THREE.Vector2(container.clientWidth, container.clientHeight), .17, .35, 1.5); composer.addPass(bloom); composer.addPass(new OutputPass());
    const raycaster = new THREE.Raycaster(), pointer = new THREE.Vector2(); raycaster.layers.enable(1);
    town = { container, scene, renderer, camera, controls, world, life, dynamicModels, composer, ao, bloom, dotnet, advance, ownerWorker: !!owner, sun, moon, hemi, lampLights, glowMat, selection, raycaster, pointer, snapshot, quality: 'full', frame: 0, frames: 0, fps: 0, lastFrame: performance.now(), lastStats: performance.now(), lastTick: performance.now(), pendingTick: false, disposed: false, follow: '', selected: '', cinematic: false, viewTween: null, errors: [], clicks: 0, night: 0 };
    town.resize = () => {
        const width = container.clientWidth, height = container.clientHeight, aspect = width / height;
        const size = width < 700 ? 180 : 146;
        camera.left = -size * aspect / 2; camera.right = size * aspect / 2; camera.top = size / 2; camera.bottom = -size / 2;
        if (town.lastWidth === undefined || (town.lastWidth < 700) !== (width < 700)) camera.zoom = overviewZoom(town);
        town.lastWidth = width;
        const ratio = Math.min(window.devicePixelRatio, width < 700 ? 1.25 : 1.5) * (town.quality === 'efficient' ? .75 : 1);
        camera.updateProjectionMatrix(); renderer.setPixelRatio(ratio); renderer.setSize(width, height);
        composer.setPixelRatio(ratio); composer.setSize(width, height);
        ao.enabled = town.quality === 'full' && width >= 900;
        const shadowSize = town.quality === 'efficient' || width < 700 ? 1024 : 2048;
        if (sun.shadow.mapSize.x !== shadowSize) {
            sun.shadow.map?.dispose(); sun.shadow.map = null;
            sun.shadow.mapSize.set(shadowSize, shadowSize); renderer.shadowMap.needsUpdate = true;
        }
        const narrow = width < 700;
        if (town.narrow !== narrow) { town.narrow = narrow; dotnet.invokeMethodAsync('SetNarrowScreen', narrow).catch(reportError); }
    };
    town.observer = new ResizeObserver(town.resize); town.observer.observe(container); town.resize();
    let pointerDown;
    const activePointers = new Set();
    town.onPointerDown = event => {
        activePointers.add(event.pointerId);
        pointerDown = activePointers.size === 1 && event.isPrimary && event.button === 0
            ? { id: event.pointerId, x: event.clientX, y: event.clientY } : null;
    };
    town.onPointerMove = event => {
        if (pointerDown?.id === event.pointerId && Math.hypot(event.clientX - pointerDown.x, event.clientY - pointerDown.y) > 6) pointerDown = null;
    };
    town.onPointerCancel = event => { activePointers.delete(event.pointerId); pointerDown = null; };
    town.onPointerUp = event => {
        const tap = pointerDown, single = activePointers.size === 1 && activePointers.has(event.pointerId);
        activePointers.delete(event.pointerId); pointerDown = null;
        if (!single || !tap || tap.id !== event.pointerId || !event.isPrimary || event.button !== 0 || Math.hypot(event.clientX - tap.x, event.clientY - tap.y) > 6) return;
        const rect = renderer.domElement.getBoundingClientRect();
        pointer.set((event.clientX - rect.left) / rect.width * 2 - 1, -(event.clientY - rect.top) / rect.height * 2 + 1);
        raycaster.setFromCamera(pointer, camera);
        const hits = raycaster.intersectObjects(world.pickables, false).filter(hit => {
            const id = hit.object.userData.storyId, record = world.storiesById.get(id);
            if (!record || !record.object.visible) return false;
            let object = hit.object;
            while (object && object !== record.object) { if (!object.visible) return false; object = object.parent; }
            return true;
        });
        if (hits.length) showStory(hits[0].object.userData.storyId);
    };
    town.onControlsStart = () => { town.follow = ''; town.cinematic = false; controls.autoRotate = false; town.viewTween = null; dotnet.invokeMethodAsync('CameraChanged').catch(reportError); };
    renderer.domElement.addEventListener('pointerdown', town.onPointerDown); renderer.domElement.addEventListener('pointermove', town.onPointerMove);
    renderer.domElement.addEventListener('pointercancel', town.onPointerCancel); renderer.domElement.addEventListener('pointerup', town.onPointerUp); controls.addEventListener('start', town.onControlsStart);
    renderer.domElement.addEventListener('webglcontextlost', event => { event.preventDefault(); reportError(new Error('WebGL context was lost. Reload the miniature to restore the renderer.')); });
    window.maplewood = {
        diagnostics: () => ({ sdk: '.NET 11', renderer: THREE.REVISION, fps: town?.fps, drawCalls: renderer.info.render.calls, triangles: renderer.info.render.triangles, staticBatches: world.drawBatches, dynamicBatches: dynamicModels.count, buildings: world.envelopes.size, landmarks: world.selectable.filter(s => !s.followable && s.kind !== 'MAILBOX').length, stories: world.selectable.length, people: life.snapshot.neighbors.filter(n => n.active).length, vehicles: life.snapshot.cars.filter(c => c.active).length, time: life.snapshot.time, weather: life.snapshot.weather, paused: life.snapshot.paused, follow: town.follow, selected: town.selected, errors: town.errors.slice(), elapsed: life.snapshot.elapsed, frames: town.frames, ownerWorker: town.ownerWorker, poseWorkers: poseWorkers.length, poseBatches, crowdBatches, directCrowdBatches, poseFailure, gpu: { ...life.gpu }, ready: true }),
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
            cancelAnimationFrame(town.frame); tickFrame(performance.now());
            return window.maplewood.diagnostics();
        },
        lifeMetrics: async () => town.ownerMetrics ? town.ownerMetrics() : null,
        districtBounds: () => world.districtBounds ?? [],
        helperMetrics: () => ({ jobs: directCrowdBatches, computeMilliseconds: helperComputeMilliseconds }),
        renderQuality: () => ({ quality: town.quality, pixelRatio: renderer.getPixelRatio(), ao: ao.enabled, shadowSize: sun.shadow.mapSize.x }),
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
    tickFrame(performance.now());
}

function showStory(id) {
    const record = town.world.storiesById.get(id);
    if (!record) throw new Error(`No town story exists for ${id}.`);
    town.selected = id; town.follow = ''; town.clicks++;
    town.dotnet.invokeMethodAsync('ShowStory', { id: record.id, name: record.name, kind: record.kind, description: record.description, status: record.status, followable: record.followable }).catch(reportError);
}
function reportError(error) {
    console.error('Maplewood:', error);
    if (!town || town.disposed) return;
    const message = error.message || String(error); town.errors.push(message);
    town.dotnet.invokeMethodAsync('ReportFailure', message).catch(e => console.error('Could not report renderer failure:', e));
}
const darkApartment = new THREE.Color('#263f40'), litApartment = new THREE.Color('#efbb65');

export function updateSnapshotEnvironment(world, snapshot) {
    for (const [id, apartment] of world.apartments) {
        apartment.occupied = apartment.sleeping = apartment.lit = 0;
        const next = new Uint8Array(36);
        for (const room of snapshot.apartments ?? []) if (room.placeId === id && room.unit >= 0 && room.unit < 36) {
            apartment.occupied += Number(room.occupied); apartment.sleeping += Number(room.sleeping); apartment.lit += Number(room.lit);
            next[room.unit] = Number(room.lit);
        }
        if (!apartment.displayed) { apartment.displayed = new Uint8Array(36); apartment.displayed.fill(255); }
        let changed = false;
        for (let unit = 0; unit < 36; unit++) if (apartment.displayed[unit] !== next[unit]) {
            apartment.windows.setColorAt(unit, next[unit] ? litApartment : darkApartment);
            apartment.displayed[unit] = next[unit]; changed = true;
        }
        if (changed) apartment.windows.instanceColor.needsUpdate = true;
        const story = world.storiesById.get(id);
        if (story) story.status = `${apartment.occupied} home · ${apartment.sleeping} asleep · ${apartment.lit} lit windows`;
    }
    for (const door of world.doors)
        door.customer = snapshot.neighbors.some(person => person.active &&
            (person.state === 'Entering the shop' || person.state === 'Leaving the shop') &&
            Math.hypot(person.x - door.position.x, person.z - door.position.z) < 2.1);
}

function updateEnvironment(state, dt) {
    const { world, life, scene, sun, moon, hemi, lampLights, glowMat, bloom, renderer } = state;
    const hour = life.snapshot.time, t = life.snapshot.elapsed, rain = life.snapshot.weather === 'rain', cloudy = life.snapshot.weather !== 'clear';
    const daylight = smooth(5, 8, hour) * (1 - smooth(18, 21.5, hour));
    const golden = Math.max(0, 1 - Math.abs(hour - 18) / 2);
    const night = 1 - daylight; state.night = night;
    const background = new THREE.Color('#c5d7cd').lerp(new THREE.Color('#d7c2a0'), golden * .55).lerp(new THREE.Color('#172f36'), night * .95);
    if (rain) background.lerp(new THREE.Color('#829c99'), .4 * daylight);
    scene.background = background;
    scene.fog = scene.fog || new THREE.Fog(background, 190, 480); scene.fog.color.copy(background); scene.fog.near = rain ? 205 : 210; scene.fog.far = rain ? 520 : 550;
    sun.intensity = daylight * (cloudy ? 1.6 : 3.5);
    sun.color.set('#fff0cf').lerp(new THREE.Color('#f6a86b'), golden * .65);
    sun.position.set(-45 + (hour - 15.5) * 4, Math.max(30, 95 - golden * 40), 55);
    hemi.intensity = .7 + daylight * (rain ? 1.25 : 1.55); hemi.color.set('#d9e9dc').lerp(new THREE.Color('#94b6c5'), night);
    moon.intensity = night;
    renderer.toneMappingExposure = 1.08 + night * .12;
    world.windows.forEach(mat => { mat.emissiveIntensity = .04 + night * 1.7; });
    // Snapshot-derived decorations need updating only when the simulation publishes new state.
    const snapshotChanged = state.environmentSnapshot !== life.snapshot;
    if (snapshotChanged) {
        updateSnapshotEnvironment(world, life.snapshot);
        state.environmentSnapshot = life.snapshot;
    }
    lampLights.forEach(light => { light.intensity = night * 16; light.visible = night > 0; });
    glowMat.opacity = night * .7;
    world.roadMaterial.roughness = rain ? .18 : .85; world.roadMaterial.metalness = rain ? .35 : 0; world.roadMaterial.color.set(rain ? '#5c7370' : palette.asphalt);
    bloom.strength = .13 + night * .24;
    if (snapshotChanged) for (const animation of world.animated) {
        const object = animation.object, phase = animation.phase || 0;
        switch (animation.type) {
            case 'awning': object.rotation.x = Math.sin(t * 1.4 + phase) * .018; break;
            case 'flower': object.rotation.z = Math.sin(t * 1.5 + phase) * .07; object.rotation.x = Math.sin(t * 1.1 + phase) * .04; break;
            case 'laundry': object.rotation.x = Math.sin(t * 1.4 + phase) * .13; object.rotation.z = Math.sin(t + phase) * .07; break;
            case 'fan': object.rotation.y = t * 4; break;
            case 'pole': object.rotation.y = t * 1.7; break;
            case 'ripple': object.scale.setScalar(1 + Math.sin(t * 1.8 + phase) * .13); break;
            case 'neon': animation.material.emissiveIntensity = .15 + night * (1.15 + Math.sin(t * 17) * .035 + (Math.sin(t * 2.7) > .995 ? -.18 : 0)); break;
            case 'minute': object.quaternion.copy(animation.base); object.rotateZ(-(hour % 1) * Math.PI * 2); break;
            case 'hour': object.quaternion.copy(animation.base); object.rotateZ(-(hour % 12) / 12 * Math.PI * 2); break;
            case 'flag': {
                const positions = object.geometry.attributes.position, base = animation.base;
                for (let i = 0; i < positions.count; i++) positions.setZ(i, Math.sin(base[i * 3] * 2.5 - t * 2.2) * .12 * (base[i * 3] / 2.6 + .5));
                positions.needsUpdate = true; object.geometry.computeVertexNormals(); break;
            }
        }
    }
    if (snapshotChanged) world.trees.forEach(tree => { tree.object.rotation.z = Math.sin(t * .9 + tree.phase) * .016; tree.object.rotation.x = Math.sin(t * .7 + tree.phase) * .008; });
    world.doors.forEach(door => {
        const phase = (t + door.phase) % 24;
        const ambient = phase > 17 && phase < 22 ? Math.sin((phase - 17) / 5 * Math.PI) * .75 : 0;
        const angle = door.customer ? 1.2 : ambient;
        if (!life.snapshot.paused) door.leaf.rotation.y = THREE.MathUtils.lerp(door.leaf.rotation.y, angle, 1 - Math.exp(-dt * life.snapshot.speed * 7));
    });
    world.clouds.forEach(cloud => { if (!life.snapshot.paused) cloud.object.position.x += dt * life.snapshot.speed * cloud.speed; if (cloud.object.position.x > 100) cloud.object.position.x = -100; cloud.object.visible = night < .8; });
}
function tickFrame(now) {
    try { renderFrame(now); }
    catch (error) { reportError(error); }
}
function renderFrame(now) {
    const state = town; if (!state || state.disposed) return;
    const dt = Math.min(Math.max(0, (now - state.lastFrame) / 1000), .05); state.lastFrame = Math.max(now, state.lastFrame); state.frames++;
    state.renderer.info.reset();
    // Keep at most one snapshot request in flight; a seed change invalidates its eventual response.
    if (!state.simulationFailed && !state.pendingTick && now - state.lastTick >= 100) {
        const seconds = Math.min((now - state.lastTick) / 1000, .35); state.lastTick = now; state.pendingTick = true;
        const generation = state.generation ?? 0;
        state.advance(seconds).then(snapshot => {
            if (state.disposed) return;
            if ((state.generation ?? 0) !== generation) { state.pendingTick = false; return; }
            state.life.applySnapshot(snapshot); state.snapshot = snapshot; state.pendingTick = false;
            computeResidentPoses(state, snapshot);
            updateDebug(state, snapshot.debug);
        }).catch(error => {
            state.pendingTick = false;
            if (state.disposed || (state.generation ?? 0) !== generation) return;
            state.simulationFailed = true;
            reportError(new Error(`Life simulation stopped: ${error.message || error}. Reload to restore saved memories; in-flight trips restart.`));
        });
    }
    // Render and interpolate the latest committed snapshot while the next simulation request runs.
    updateEnvironment(state, dt); state.life.animate(dt, now / 1000, state.night);
    state.dynamicModels.update();
    if (state.follow) {
        const record = state.world.storiesById.get(state.follow);
        if (record) {
            const target = record.object.position.clone().add(new THREE.Vector3(0, 1, 0)), delta = target.clone().sub(state.controls.target).multiplyScalar(1 - Math.exp(-dt * 3));
            state.controls.target.add(delta); state.camera.position.add(delta);
        }
    }
    if (state.viewTween) {
        const tween = state.viewTween; const u = smooth(0, 1, (now - tween.start) / 1600);
        state.controls.target.lerpVectors(tween.fromTarget, tween.toTarget, u);
        state.camera.position.lerpVectors(tween.fromPosition, tween.toPosition, u); state.camera.zoom = THREE.MathUtils.lerp(tween.fromZoom, tween.toZoom, u); state.camera.updateProjectionMatrix();
        if (u >= 1) state.viewTween = null;
    }
    state.controls.update();
    const exploring = state.camera.zoom > (state.container.clientWidth < 700 ? .8 : 1.4);
    if (exploring !== state.exploring) { state.exploring = exploring; state.dotnet.invokeMethodAsync('SetExploring', exploring).catch(reportError); }
    if (state.selected) {
        const record = state.world.storiesById.get(state.selected);
        if (record && record.object.visible) { record.object.updateWorldMatrix(true, false); state.selection.position.copy(record.object.getWorldPosition(vector())); state.selection.position.y = .5; state.selection.scale.setScalar(record.kind === 'VEHICLE' || record.kind === 'NEIGHBOR' ? 1.2 : 3.5); state.selection.visible = true; }
        else state.selection.visible = false;
    } else state.selection.visible = false;
    // The SSAO normal pass shares this frame's shadow map; an unlit sun needs no update.
    state.renderer.shadowMap.needsUpdate = state.sun.intensity > 0;
    state.composer.render();
    if (now - state.lastStats > 2500) {
        state.fps = Math.round((state.frames - (state.lastFrameCount || 0)) / ((now - state.lastStats) / 1000)); state.lastFrameCount = state.frames; state.lastStats = now;
        state.dotnet.invokeMethodAsync('UpdateStats', { people: state.snapshot.neighbors.filter(n => n.active).length, vehicles: state.snapshot.cars.filter(c => c.active).length, time: state.snapshot.time, elapsed: state.snapshot.elapsed, generation: state.generation ?? 0 }).catch(reportError);
        const focusX = Math.round(state.controls.target.x / 4) * 4, focusZ = Math.round(state.controls.target.z / 4) * 4;
        if (focusX !== state.focusX || focusZ !== state.focusZ) {
            state.focusX = focusX; state.focusZ = focusZ;
            state.dotnet.invokeMethodAsync('SetSimulationFocus', focusX, focusZ).catch(reportError);
        }
    }
    state.frame = requestAnimationFrame(tickFrame);
}
function updateDebug(state, view) {
    if (!view && !state.debugGroup) return;
    if (view && state.debugMode === view.mode && state.snapshot.elapsed - (state.debugAt ?? -1) < .5) return;
    state.debugAt = state.snapshot.elapsed; state.debugMode = view?.mode ?? 'none';
    if (state.debugGroup) {
        state.debugGroup.traverse(object => { if (object.isMesh || object.isLineSegments) { object.geometry.dispose(); object.material.dispose(); } });
        state.debugGroup.removeFromParent(); state.debugGroup = null;
    }
    if (!view) return;
    const group = new THREE.Group(); state.scene.add(group); state.debugGroup = group;
    const positions = [], colors = [];
    for (const line of view.lines) {
        positions.push(line.x1, .65, line.z1, line.x2, .65, line.z2);
        const color = new THREE.Color(line.color); colors.push(color.r, color.g, color.b, color.r, color.g, color.b);
    }
    if (positions.length) {
        const geometry = new THREE.BufferGeometry();
        geometry.setAttribute('position', new THREE.Float32BufferAttribute(positions, 3));
        geometry.setAttribute('color', new THREE.Float32BufferAttribute(colors, 3));
        const lines = new THREE.LineSegments(geometry, new THREE.LineBasicMaterial({ vertexColors: true, transparent: true, opacity: .8, depthTest: false }));
        lines.renderOrder = 20; group.add(lines);
    }
    if (view.markers.length) {
        const rings = new THREE.InstancedMesh(new THREE.RingGeometry(.97, 1, 40), new THREE.MeshBasicMaterial({ transparent: true, opacity: .55, side: THREE.DoubleSide, depthTest: false }), view.markers.length);
        const dummy = new THREE.Object3D(); dummy.rotation.x = -Math.PI / 2;
        view.markers.forEach((marker, index) => {
            dummy.position.set(marker.x, .66, marker.z); dummy.scale.setScalar(marker.radius); dummy.updateMatrix();
            rings.setMatrixAt(index, dummy.matrix); rings.setColorAt(index, new THREE.Color(marker.color));
        });
        rings.frustumCulled = false; rings.renderOrder = 20; group.add(rings);
    }
}
let memoryDatabase;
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
        transaction.objectStore('memories').put(json, seed);
        transaction.oncomplete = () => resolve();
        transaction.onerror = () => reject(transaction.error);
        transaction.onabort = () => reject(transaction.error ?? new Error('Memory storage was interrupted.'));
    });
}
export async function loadMemory(seed) {
    const database = await openMemoryDatabase();
    const saved = await new Promise((resolve, reject) => {
        const request = database.transaction('memories', 'readonly').objectStore('memories').get(seed);
        request.onsuccess = () => resolve(request.result ?? null);
        request.onerror = () => reject(request.error);
    });
    if (saved !== null) return saved;
    const key = `maplewood-society-v1-${seed}`, legacy = localStorage.getItem(key);
    if (legacy !== null) { await saveMemory(seed, legacy); localStorage.removeItem(key); }
    return legacy;
}
export async function resetSimulation(owner) {
    if (!town) return;
    town.generation = (town.generation ?? 0) + 1; town.lastTick = performance.now();
    town.ownerWorker = !!owner;
    town.advance = owner ? seconds => owner.advance(seconds) : seconds => town.dotnet.invokeMethodAsync('Advance', seconds);
    town.ownerMetrics = owner ? () => owner.metrics() : null;
    const snapshot = await town.advance(0);
    town.life.cars.forEach(car => { car.initialized = false; });
    town.life.people.forEach(person => { person.initialized = false; });
    town.life.applySnapshot(snapshot); town.snapshot = snapshot; town.selected = ''; town.follow = '';
    town.debugAt = -1;
    updateDebug(town, snapshot.debug);
}
function transition(target, zoom, offset = new THREE.Vector3(65, 74, 80)) {
    const state = town; state.follow = ''; state.cinematic = false; state.controls.autoRotate = false;
    state.viewTween = { start: performance.now(), fromTarget: state.controls.target.clone(), toTarget: target, fromPosition: state.camera.position.clone(), toPosition: target.clone().add(offset), fromZoom: state.camera.zoom, toZoom: zoom };
}
function overviewZoom(state) {
    return Math.min(.77, (state.camera.right - state.camera.left) / 280);
}
export function configure(key, value) {
    if (!town) throw new Error('The town renderer is not initialized.');
    switch (key) {
        case 'quality':
            if (value !== 'full' && value !== 'efficient') throw new Error('Unknown render detail setting.');
            town.quality = value; town.resize(); break;
        case 'cinematic': town.cinematic = value; town.follow = ''; town.controls.autoRotate = value; break;
        case 'follow':
            town.follow = value; town.controls.autoRotate = false; town.cinematic = false;
            if (value) { town.camera.zoom = Math.max(2.7, town.camera.zoom); town.camera.updateProjectionMatrix(); }
            break;
        case 'clearSelection': town.selected = ''; town.selection.visible = false; break;
        case 'zoom': town.camera.zoom = clamp(town.camera.zoom * value, .35, 5); town.camera.updateProjectionMatrix(); break;
        case 'visit': {
            const record = town.world.storiesById.get(value);
            if (record) { record.object.updateWorldMatrix(true, false); transition(record.object.getWorldPosition(vector()).add(new THREE.Vector3(0, 2, 0)), 2.8); } break;
        }
        case 'view':
            town.follow = ''; town.cinematic = false; town.controls.autoRotate = false;
            if (value === 'overview') transition(new THREE.Vector3(0, 1.5, town.world.layout.centerZ), overviewZoom(town), new THREE.Vector3(116, 140, 142));
            else if (value === 'square') transition(new THREE.Vector3(0, 2, 0), 2.65);
            else if (value === 'mainstreet') transition(new THREE.Vector3(-30, 3, 0), 2.75, new THREE.Vector3(70, 62, 65));
            else if (value === 'station') transition(new THREE.Vector3(-28, 3, -43), 2.75, new THREE.Vector3(60, 60, 65));
            else if (value === 'district') {
                const rows = town.world.layout.roadZ;
                transition(new THREE.Vector3(0, 3, (rows[3] + rows.at(-1)) / 2), 1.6, new THREE.Vector3(80, 86, 96));
            }
            break;
    }
}
export function dispose() {
    if (!town) return;
    town.disposed = true; cancelAnimationFrame(town.frame); town.observer.disconnect();
    town.renderer.domElement.removeEventListener('pointerdown', town.onPointerDown); town.renderer.domElement.removeEventListener('pointermove', town.onPointerMove);
    town.renderer.domElement.removeEventListener('pointercancel', town.onPointerCancel); town.renderer.domElement.removeEventListener('pointerup', town.onPointerUp);
    town.controls.removeEventListener('start', town.onControlsStart); town.controls.dispose();
    const geometries = new Set(), materials = new Set(), textures = new Set();
    const collect = root => root.traverse(object => { if (object.geometry) geometries.add(object.geometry); for (const mat of Array.isArray(object.material) ? object.material : object.material ? [object.material] : []) { materials.add(mat); for (const value of Object.values(mat)) if (value?.isTexture) textures.add(value); } });
    collect(town.scene); town.dynamicModels.sources.forEach(collect);
    textures.forEach(t => t.dispose()); geometries.forEach(g => g.dispose()); materials.forEach(m => m.dispose());
    town.life.dispose(); town.composer.dispose(); town.ao.dispose(); town.bloom.dispose(); town.renderer.dispose(); town.renderer.domElement.remove(); town = null; delete window.maplewood;
    poseGeneration++; poseWorkers.forEach(worker => worker.terminate()); poseWorkers = [];
}
