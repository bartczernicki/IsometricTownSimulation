import * as THREE from 'three';
import { box, cylinder, sphere } from './world.js';
import { interiorLayout } from './interior-layout.js';
import { furnish } from './interior-furniture.js';

const iron = '#365454', brass = '#d4a057', oak = '#8a5535';
const sides = [-1, 1];
const matrix = new THREE.Matrix4(), transform = new THREE.Matrix4();

// Keep the original pick range contiguous. The floor and back wall catch the
// open room without swallowing the real actor silhouettes in front of them.
export function addInteriorPick(world, record, size) {
    const layout = interiorLayout[record.id];
    if (!layout || world.interiors.has(record.id)) return;
    const { height, floor } = layout;
    // Keep the cutaway walls and pick surfaces inside the visible corner facades.
    const shell = world.envelopes.get(record.object);
    const width = shell?.w ?? layout.width;
    const depth = layout.site === 'gas' ? shell.d : layout.depth;
    const centerZ = layout.site === 'gas' ? shell.centerZ : layout.centerZ;
    const model = record.object;
    const mat = world.inspectionMaterial ??= new THREE.MeshBasicMaterial({
        transparent: true, opacity: 0, depthWrite: false, colorWrite: false
    });
    function surface(y, z, h, d, include) {
        const node = box(world.dynamic, mat, 0, y - model.position.y, z, width, h, d);
        model.localToWorld(node.position);
        node.quaternion.copy(model.quaternion);
        node.layers.set(1);
        node.userData.storyId = record.id;
        node.castShadow = node.receiveShadow = false;
        if (include) {
            node.visible = false;
            world.pickables.push(node);
        }
        return node;
    }
    const lid = size ? world.pickables[record.pickStart] : null;
    const pad = surface(floor - .03, centerZ, .06, depth, true);
    const wall = surface(floor + height / 2, centerZ - depth / 2 + .11, height, .22, true);
    const proxy = lid ?? surface(floor + height / 2, centerZ, height, depth, false);
    const bounds = new THREE.Box3(new THREE.Vector3(-width / 2, 0, centerZ - depth / 2),
        new THREE.Vector3(width / 2, height, centerZ + depth / 2));
    const boundsTransform = model.matrixWorld.clone();
    boundsTransform.elements[13] = floor;
    world.interiors.set(record.id, {
        ...layout, width, depth, centerZ, id: record.id, model, box: bounds.applyMatrix4(boundsTransform), proxy, pad, wall, lid,
        windowed: false,
        revealed: false, progress: 0
    });
}

function floorAndWalls(room, group) {
    const { width: w, depth: d, height: h, centerZ, site, lamps } = room;
    // The workshop has a flush concrete deck and open ends for traffic.
    if (site === 'gas') return;
    const diner = site === 'diner', cinema = site === 'theater';
    const z = centerZ - d / 2;
    const paper = cinema ? '#833a38' : diner ? '#68a39d' :
        room.site.startsWith('home-') ? '#dcc099' : '#e5cfac';
    const wood = cinema ? '#4d2430' : diner ? iron : oak;
    const trim = cinema ? brass : '#e8cd98';
    if (site.startsWith('home-')) box(group, '#b9aa8b', 0, -.393, 0, w + .42, .714, d + .31);
    // These parts stay visible inside the closed shell. Keep their outer
    // edges off the facade, even at the corners and along the floor seam.
    // Preserve the finished face behind the range and the depth of the room.
    const inset = .04, width = w - 2 * inset, depth = d - 2 * inset;
    box(group, wood, 0, -.154, centerZ, width, .259, depth);
    const colors = cinema ? ['#922f31', '#9e3835'] :
        ['#b78859', '#c28f5c', '#b8824d', '#c18a53'];
    if (diner) {
        const count = 24, rows = 10;
        for (let i = 0; i < count; i++) for (let j = 0; j < rows; j++)
            box(group, (i + j) % 2 ? '#3c5758' : '#f5e7c6', (i + .5) * width / count - width / 2, -.019,
                z + inset + (j + .5) * depth / rows, width / count, .038, depth / rows).castShadow = false;
    } else {
        const rows = Math.ceil(d / .413);
        for (let i = 0; i < rows; i++)
            box(group, colors[i % colors.length], 0, -.017, z + inset + (i + .5) * depth / rows, width, .034, depth / rows - .008).castShadow = false;
    }
    // Preserve both pairs of windows beside the kitchen range.
    if (!site.startsWith('home-')) box(group, paper, 0, h / 2, z + (.218 + inset) / 2, diner ? 8.08 : width, h, .218 - inset);
    box(group, wood, 0, .48, z + .23, w - .21, .96, .11);
    for (const y of [.08, .99, h - .08]) box(group, trim, 0, y, z + .235, width, .101, .157);
    for (const side of sides) {
        const x = side * (width / 2 - .115);
        box(group, paper, x, .427, centerZ, .194, .854, depth);
        box(group, wood, x, .872, centerZ, .209, .066, depth);
        box(group, wood, x, h / 2, z + .37 + inset / 2, .204, h, .74 - inset);
        box(group, trim, x, h - .045, z + .37 + inset / 2, .23, .094, .74 - inset);
        if (w < 5) continue;
        const sx = side * (w / 2 - .59);
        box(group, wood, sx, h - .92, z + .29, .224, .81, .14);
        cylinder(group, brass, sx, h - .96, z + .43, .099, .58);
        sphere(group, lamps, sx, h - .74, z + .45, .148, .228, .148);
        cylinder(group, brass, sx, h - .52, z + .45, .13, .036);
    }
    box(group, trim, 0, -.063, z + d, w + .05, .13, .126);
}

// Windowed rooms need their furnishings in the street view. All other
// rooms are assembled lazily on first inspection.
function buildRoom(scene, room) {
    const source = new THREE.Group();
    const model = room.display = new THREE.Group();
    model.position.copy(room.model.position);
    model.position.y = room.floor;
    model.quaternion.copy(room.model.quaternion);
    room.paint = new THREE.MeshStandardMaterial({ roughness: .79, emissive: '#ffd090', emissiveIntensity: 0 });
    room.lamps = new THREE.MeshStandardMaterial({ color: '#fff1b9', emissive: '#ffd285', emissiveIntensity: 0 });
    floorAndWalls(room, source);
    furnish(room, source);
    batchFurniture(source, model, room.paint);
    if (room.gateSource) {
        room.gate = new THREE.Group();
        batchFurniture(room.gateSource, room.gate, room.paint);
        model.add(room.gate);
        delete room.gateSource;
    }
    scene.add(model);
}

// Bake fixed furniture once in room-local coordinates. Different wood and
// upholstery colors share a draw, while lamp and sign materials stay separate.
export function batchFurniture(source, model, paint) {
    source.updateMatrixWorld(true);
    const batches = new Map();
    source.traverse(object => {
        if (!object.isMesh) return;
        const mat = object.material;
        const shaded = mat.map || mat.transparent || mat.emissive?.getHex();
        const key = object.geometry.id + '/' + (shaded ? mat.id : 0) + '/' + object.castShadow;
        if (!batches.has(key)) batches.set(key, { mat: shaded ? mat : paint, parts: [] });
        batches.get(key).parts.push(object);
    });
    for (const { mat, parts } of batches.values()) {
        const instance = new THREE.InstancedMesh(parts[0].geometry, mat, parts.length);
        for (let i = 0; i < parts.length; i++) {
            instance.setMatrixAt(i, parts[i].matrixWorld);
            if (mat === paint) instance.setColorAt(i, parts[i].material.color);
        }
        instance.castShadow = parts[0].castShadow;
        instance.receiveShadow = true;
        model.add(instance);
    }
}

function illuminate(world, room) {
    const home = world.apartments.get(room.site);
    const on = home ? home.lit > 0 : room.site === 'firehouse' || !!world.venues?.get(room.site)?.open ||
        !!room.occupants && Array.from(room.occupants.values()).some(guest => guest.preparing);
    if (!room.display?.visible) return;
    const night = world.lightLevel ?? 0;
    if (room.glass) room.glass.emissiveIntensity = on ? .05 + .34 * night : 0;
    room.lamps.emissiveIntensity = on ? .82 + night * 1.65 : 0;
    room.paint.emissiveIntensity = on ? .015 + night * .087 : 0;
    room.show?.(on, night);
}

export function updateInteriors(world) {
    if (!world.interiors) return;
    for (const room of world.interiors.values()) {
        if (room.display?.visible) illuminate(world, room);
    }
}

// Record the existing instance slots instead of giving every building its
// own static draw batches. The source matrices remain the restoration data.
export function prepareInteriors(world, scene) {
    const owners = new WeakMap();
    for (const room of world.interiors.values()) {
        const { model, site, centerZ, height, depth } = room;
        const envelope = world.envelopes.get(model);
        if (!envelope || envelope.cutaway) continue;
        room.windowed = !!envelope.glass;
        if (room.windowed) {
            room.glass = envelope.glass;
            // A furnished shell already has a permanent floor and props
            // in the static batches. Lift only its exterior around them.
            if (envelope.furnished) Object.assign(room, envelope.furnished);
            else buildRoom(scene, room);
            illuminate(world, room);
        }
        const parts = room.parts = [];
        const extras = [...(envelope.extras ?? [])];
        for (const child of model.children) {
            if (envelope.fixed?.has(child)) continue;
            child.traverse(o => owners.set(o, room));
            if (site === 'gas') extras.push(child);
        }
        for (const animation of world.animated) {
            if (animation.type === 'neon') continue;
            if (owners.get(animation.object) === room || animation.building === model) extras.push(animation.object);
        }
        if (envelope.pole) extras.push(envelope.pole);
        for (const door of world.doors) if (door.building === model) extras.push(door.pivot);
        const home = world.apartments.get(site);
        if (home) extras.push(home.windows);
        const hinge = new THREE.Vector3(0, height, centerZ - depth / 2).applyMatrix4(model.matrixWorld);
        const rotate = Math.abs(Math.sin(model.rotation.y)) > .5;
        room.reveal = (flag, progress = flag ? 1 : 0) => {
            const p = THREE.MathUtils.clamp(progress, 0, 1);
            if (room.progress === p) return;
            room.progress = p;
            const active = p > 0;
            if (room.revealed !== active) {
                if (active && !room.display) buildRoom(scene, room);
                room.revealed = active;
                room.display.visible = active || room.windowed;
                room.pad.visible = room.wall.visible = active;
                if (room.lid) room.lid.visible = !active;
                for (const object of extras) object.visible = !active;
                for (const source of envelope.sources ?? []) source.hidden = active;
                illuminate(world, room);
            }
            // Retract toward the back cornice, then park the folded shell
            // below the model board. Keep every normal matrix invertible.
            const scale = Math.max(.0001, 1 - p);
            if (p === 1) transform.makeScale(scale, scale, scale).setPosition(0, -14, 0);
            else transform.makeScale(rotate ? scale : 1, scale, rotate ? 1 : scale)
                .setPosition(rotate ? hinge.x * p : 0, hinge.y * p, rotate ? 0 : hinge.z * p);
            // Entries arrive in batch order. Upload a contiguous run once,
            // leaving updates for neighboring buildings in the same batch intact.
            for (let i = 0; i < parts.length;) {
                const { instance, index: first } = parts[i];
                let end = first;
                do {
                    const { original } = parts[i++];
                    instance.setMatrixAt(end++, p === 0 ? original : matrix.multiplyMatrices(transform, original));
                } while (parts[i]?.instance === instance && parts[i].index === end);
                instance.instanceMatrix.addUpdateRange(first * 16, (end - first) * 16);
                instance.instanceMatrix.needsUpdate = true;
            }
        };
    }
    return owners;
}
