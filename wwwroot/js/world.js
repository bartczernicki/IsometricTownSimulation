import { buildOutskirts } from './outskirts.js';
import * as THREE from 'three';
import { filterLettering, letteringTexture } from './lettering.js';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { buildNightBlock } from './night-block.js';
import { createHousing } from './housing.js';
import { buildMarquee } from './bijou.js';
import { addInteriorPick, prepareInteriors } from './interiors.js';
import { classroomWindows, cottageWindows, glazedWall, marketWindows, shopWindows, streetWindows, windowGlass } from './shopfront.js';
import { buildGarage } from './garage.js';
import { createFountainDisplay } from './fountain.js';

export const palette = {
    cream: '#f3dfb1', brick: '#af654e', darkBrick: '#804938', sage: '#8eaa84',
    grass: '#91ad79', pine: '#386552', asphalt: '#677774', walk: '#d9c8a5',
    red: '#ba493c', teal: '#487d7c', gold: '#d7ae5a', roof: '#536764', navy: '#304e61'
};
let seed = 1946;
export function random() { seed = (seed * 1664525 + 1013904223) >>> 0; return seed / 4294967296; }
export const between = (a, b) => a + random() * (b - a);
export const choose = values => values[Math.floor(random() * values.length)];

// Preserve each corner's exact normal and UV seam while sharing bit-identical vertices.
export function indexExactVertices(geometry) {
    if (geometry.index) throw new Error('Expected non-indexed geometry.');
    const attributes = Object.entries(geometry.attributes);
    if (attributes.some(([, a]) => !(a.array instanceof Float32Array) || a.isInterleavedBufferAttribute))
        throw new Error('Expected non-interleaved Float32 geometry attributes.');
    const count = attributes[0][1].count;
    if (attributes.some(([, a]) => a.count !== count)) throw new Error('Geometry attribute counts differ.');
    const bits = attributes.map(([, a]) => new Uint32Array(a.array.buffer, a.array.byteOffset, a.array.length));
    const unique = new Map(), values = attributes.map(() => []), indices = [];
    for (let i = 0; i < count; i++) {
        const key = attributes.map(([, a], k) => {
            const start = i * a.itemSize;
            return Array.from(bits[k].subarray(start, start + a.itemSize)).join(',');
        }).join('/');
        let index = unique.get(key);
        if (index === undefined) {
            index = unique.size; unique.set(key, index);
            attributes.forEach(([, a], k) => {
                for (let j = 0; j < a.itemSize; j++) values[k].push(a.array[i * a.itemSize + j]);
            });
        }
        indices.push(index);
    }
    attributes.forEach(([name, a], k) => geometry.setAttribute(name, new THREE.Float32BufferAttribute(values[k], a.itemSize, a.normalized)));
    geometry.setIndex(indices);
    return geometry;
}

const geometries = {
    box: new THREE.BoxGeometry(1, 1, 1),
    round: indexExactVertices(new RoundedBoxGeometry(1, 1, 1, 2, 0.08)),
    sphere: new THREE.SphereGeometry(1, 16, 12),
    cylinder: new THREE.CylinderGeometry(1, 1, 1, 16),
    cone: new THREE.ConeGeometry(1, 1, 12),
    plane: new THREE.PlaneGeometry(1, 1),
    torus: new THREE.TorusGeometry(1, 0.13, 6, 24)
};
const materials = new Map();
const plainPaint = new WeakSet();
export function material(color, options = {}) {
    const style = JSON.stringify(options);
    const key = color + style;
    if (!materials.has(key)) {
        const mat = new THREE.MeshStandardMaterial({ color, roughness: .78, ...options });
        if (style === '{}') plainPaint.add(mat);
        materials.set(key, mat);
    }
    return materials.get(key);
}
export function mesh(parent, type, mat, x, y, z, sx = 1, sy = 1, sz = 1, ry = 0) {
    const object = new THREE.Mesh(geometries[type], typeof mat === 'string' ? material(mat) : mat);
    object.position.set(x, y, z); object.scale.set(sx, sy, sz); object.rotation.y = ry;
    object.castShadow = type !== 'plane'; object.receiveShadow = true; parent.add(object); return object;
}
export const box = (p, c, x, y, z, w, h, d, ry = 0) => mesh(p, 'box', c, x, y, z, w, h, d, ry);
export const rounded = (p, c, x, y, z, w, h, d, ry = 0) => mesh(p, 'round', c, x, y, z, w, h, d, ry);
export function cylinder(p, c, x, y, z, r, h, rz = 0) { const m = mesh(p, 'cylinder', c, x, y, z, r, h, r); m.rotation.z = rz; return m; }
export function sphere(p, c, x, y, z, sx, sy = sx, sz = sx) { return mesh(p, 'sphere', c, x, y, z, sx, sy, sz); }
export function beam(parent, color, a, b, radius = .05) {
    const av = new THREE.Vector3(...a), bv = new THREE.Vector3(...b), d = bv.clone().sub(av);
    const m = cylinder(parent, color, ...av.clone().add(bv).multiplyScalar(.5).toArray(), radius, d.length());
    m.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), d.normalize()); return m;
}
export function contactShade(opacity) {
    return new THREE.MeshBasicMaterial({
        transparent: true, depthWrite: false, opacity,
        map: canvasTexture(64, 64, ctx => {
            const gradient = ctx.createRadialGradient(32, 32, 0, 32, 32, 32);
            gradient.addColorStop(0, '#122623');
            gradient.addColorStop(.5, '#122623c4');
            gradient.addColorStop(1, '#12262300');
            ctx.fillStyle = gradient;
            ctx.fillRect(0, 0, 64, 64);
        })
    });
}

export function canvasTexture(width, height, paint) {
    const canvas = document.createElement('canvas'); canvas.width = width; canvas.height = height;
    paint(canvas.getContext('2d'), width, height); const texture = new THREE.CanvasTexture(canvas); texture.colorSpace = THREE.SRGBColorSpace; return texture;
}
export function text(parent, words, x, y, z, width, height, foreground = '#f9e7bb', background = '#355c51', options = {}) {
    const texture = letteringTexture(words, width, height, foreground, background, options);
    const mat = new THREE.MeshStandardMaterial({ map: texture, roughness: .75, emissive: options.glow ? foreground : '#000000', emissiveMap: options.glow ? texture : null, emissiveIntensity: options.glow ? .7 : 0 });
    mat.onBeforeCompile = filterLettering;
    return mesh(parent, 'plane', mat, x, y, z, width, height, 1);
}
// The reverse reads left to right and shares the same paint, including updates.
export function backOfSign(panel, z) {
    const back = panel.clone();
    back.position.z = z;
    back.rotation.y = Math.PI;
    panel.parent.add(back);
}
const brickMaterials = new Map();
function brick(color) {
    if (brickMaterials.has(color)) return brickMaterials.get(color);
    const tex = canvasTexture(256, 256, (ctx, w, h) => {
        ctx.fillStyle = '#c0a38b'; ctx.fillRect(0, 0, w, h);
        for (let row = 0; row < 16; row++) for (let col = -1; col < 5; col++) {
            ctx.fillStyle = new THREE.Color(color).multiplyScalar(between(.8, 1.12)).getStyle();
            ctx.fillRect(col * 64 + (row % 2) * 32 + 1, row * 16 + 1, 61, 13);
        }
    });
    tex.wrapS = tex.wrapT = THREE.RepeatWrapping; tex.repeat.set(2.5, 1.8);
    const mat = new THREE.MeshStandardMaterial({ map: tex, roughness: .94 }); brickMaterials.set(color, mat); return mat;
}

// These materials belong to one town. Keeping them out of plainPaint also
// lets the static batches retain their changing emissive intensity.
function litPaint(color, emissive, options = {}) {
    return new THREE.MeshStandardMaterial({ color, roughness: .78, emissive, emissiveIntensity: 0, ...options });
}

function towerBrick() {
    const wall = brick('#b37c59').clone();
    const { image, repeat } = wall.map;
    // Repeat the masonry from the bottom edge just as the wall UVs do.
    // Baking the uplight into a second map keeps the mortar visible at night.
    wall.emissiveMap = canvasTexture(Math.round(image.width * repeat.x), Math.round(image.height * repeat.y), (ctx, w, h) => {
        ctx.translate(0, h);
        ctx.fillStyle = ctx.createPattern(image, 'repeat');
        ctx.fillRect(0, -h, w, h);
        ctx.globalCompositeOperation = 'multiply';
        ctx.scale(w, h);
        const wash = ctx.createRadialGradient(.5, -.1, 0, .5, -.1, 1);
        wash.addColorStop(0, '#ffffff');
        wash.addColorStop(.55, '#bcbcbc');
        wash.addColorStop(1, '#444444');
        ctx.fillStyle = wash;
        ctx.fillRect(0, -1, 1, 1);
    });
    wall.emissive.set('#ffcf91');
    wall.emissiveIntensity = 0;
    return wall;
}

// Street lamps and station pendants share a soft pool of light.
function lampPool() {
    const map = canvasTexture(64, 64, ctx => {
        const gradient = ctx.createRadialGradient(32, 32, 1, 32, 32, 31);
        gradient.addColorStop(0, '#ffca7a90');
        gradient.addColorStop(.4, '#ffca7a35');
        gradient.addColorStop(1, '#ffca7a00');
        ctx.fillStyle = gradient;
        ctx.fillRect(0, 0, 64, 64);
    });
    return new THREE.MeshBasicMaterial({ map, transparent: true, opacity: 0, depthWrite: false });
}

// Use the original mesh intersections for the final result. Most articulated
// models can be rejected as a whole before raycasting every button and spoke.
export function pickStory(world, raycaster) {
    const candidates = [], bounds = new THREE.Sphere();
    for (const record of world.selectable) {
        if (!record.object.visible) continue;
        if (record.pickRadius) {
            bounds.center.setFromMatrixPosition(record.object.matrixWorld);
            bounds.radius = record.pickRadius;
            if (!raycaster.ray.intersectsSphere(bounds)) continue;
        }
        for (let i = record.pickStart; i < record.pickEnd; i++) {
            const part = world.pickables[i];
            let parent = part;
            while (parent && parent !== record.object && parent.visible) parent = parent.parent;
            if (!parent || parent === record.object) candidates.push(part);
        }
    }
    return raycaster.intersectObjects(candidates, false)[0]?.object.userData.storyId ?? null;
}

export function createWorld(scene, layout) {
    seed = 1946;
    // Brick painting consumes the same seeded stream as the town's scenery.
    // A new seed session must build its textures in the same order as a reload.
    brickMaterials.clear();
    const statics = new THREE.Group(), dynamic = new THREE.Group(); scene.add(statics, dynamic);
    const world = { statics, dynamic, layout, apartments: new Map(), selectable: [], storiesById: new Map(), animated: [], windows: [], lamps: [], smokeSources: [], rainOutlets: [], trees: [], flowers: [], doors: [], water: [], clouds: [], birds: [], buildings: [], mailboxes: [], envelopes: new Map(), pickables: [], roadMaterial: material(palette.asphalt), drawBatches: 0 };
    world.interiors = new Map();
    world.register = (object, info, size = null) => {
        const id = info.id || `place-${world.selectable.length}`;
        object.userData.placeId = id;
        const record = { ...info, id, object, pickStart: world.pickables.length }; world.selectable.push(record);
        if (!world.storiesById.has(id)) world.storiesById.set(id, record);
        if (size) {
            const proxy = box(dynamic, new THREE.MeshBasicMaterial({ transparent: true, opacity: 0, depthWrite: false, colorWrite: false }), 0, size[1] / 2, 0, ...size);
            object.updateWorldMatrix(true, false); proxy.position.add(object.getWorldPosition(new THREE.Vector3())); proxy.quaternion.copy(object.getWorldQuaternion(new THREE.Quaternion()));
            proxy.userData.storyId = id; world.pickables.push(proxy);
            proxy.layers.set(1); proxy.castShadow = false; proxy.receiveShadow = false;
        } else {
            // World-space envelopes include raised umbrellas, bicycle riders,
            // open hoods and the train's last carriage. Proxies stay exact.
            if (info.kind === 'NEIGHBOR') record.pickRadius = 4;
            if (info.kind === 'VEHICLE' || info.kind === 'PARKED SCENERY') record.pickRadius = 5;
            if (info.kind === 'RAILWAY') record.pickRadius = 33;
            object.traverse(child => { if (child.isMesh) { child.userData.storyId = id; world.pickables.push(child); } });
        }
        addInteriorPick(world, record, size);
        record.pickEnd = world.pickables.length;
        return record;
    };
    const turfTex = canvasTexture(128, 128, (ctx, w, h) => {
        ctx.fillStyle = palette.grass; ctx.fillRect(0, 0, w, h);
        for (let i = 0; i < 4500; i++) { ctx.fillStyle = random() > .5 ? '#afbb8719' : '#466e4c15'; ctx.fillRect(random() * w, random() * h, 1, 2); }
    });
    turfTex.wrapS = turfTex.wrapT = THREE.RepeatWrapping; turfTex.repeat.set(18, 18);
    const turf = new THREE.MeshStandardMaterial({ map: turfTex, roughness: 1 });
    rounded(statics, '#284e44', 0, -3.1, layout.centerZ, 114, 5.8, layout.depth);
    rounded(statics, '#af9c74', 0, -.55, layout.centerZ, 114.1, .5, layout.depth + .1);
    rounded(statics, '#e1ceb1', 0, -.24, layout.centerZ, 113.5, .35, layout.depth - .5);
    box(statics, turf, 0, .01, layout.centerZ, 112.5, .14, layout.depth - 1.5);
    // Mount matching brass plaques just clear of both faces of the base.
    const plaqueOffset = layout.depth / 2 + .08;
    const plaque = text(statics, 'MAPLEWOOD • EST. 1872', 9, -2.5, layout.centerZ + plaqueOffset, 23, 1.65, '#e6c88d', '#284b40', { serif: true, size: 43 });
    plaque.castShadow = false;
    backOfSign(plaque, layout.centerZ - plaqueOffset);

    const extensions = layout.extensions ?? [];
    const outerX = extensions.at(-1)?.x;
    // Keep the actual paved rectangles for clipping light reflected by the road.
    world.roadBounds = [];
    function road(x, z, w, d) {
        world.roadBounds.push(new THREE.Vector4(x, z, w / 2, d / 2));
        box(statics, world.roadMaterial, x, .22, z, w, .32, d);
        const intervals = (length, junctions) => {
            const segments = []; let start = -length / 2;
            for (const junction of junctions) { if (junction - 3.6 > start) segments.push([start, junction - 3.6]); start = junction + 3.6; }
            if (start < length / 2) segments.push([start, length / 2]);
            return segments;
        };
        if (w > d) {
            for (const side of [-1, 1]) {
                for (const [a, b] of intervals(w, extensions.length && (z === 43 || z === 66) ? [-outerX, ...layout.roadX, outerX] : layout.roadX)) {
                    box(statics, palette.walk, x + (a + b) / 2, .24, z + side * (d / 2 + 1.1), b - a, .35, 2.2);
                    box(statics, '#f4dfb8', x + (a + b) / 2, .25, z + side * (d / 2 + .09), b - a, .32, .18);
                    for (let k = a; k < b; k += 2.4) box(statics, '#b9ad91', x + k, .426, z + side * (d / 2 + 1.1), .025, .006, 2.1);
                }
            }
            for (let a = -w / 2 + 1; a < w / 2; a += 4) box(statics, '#dbce9a', x + a, .389, z, 1.7, .012, .12);
        } else {
            for (const side of [-1, 1]) {
                for (const [a, b] of intervals(d, (Math.abs(x) === outerX ? [43, 66] : layout.roadZ).map(junction => junction - z))) {
                    box(statics, palette.walk, x + side * (w / 2 + 1.1), .24, z + (a + b) / 2, 2.2, .35, b - a);
                    box(statics, '#f4dfb8', x + side * (w / 2 + .09), .25, z + (a + b) / 2, .18, .32, b - a);
                    for (let k = a; k < b; k += 2.4) box(statics, '#b9ad91', x + side * (w / 2 + 1.1), .426, z + k, 2.1, .006, .025);
                }
            }
            for (let a = -d / 2 + 1; a < d / 2; a += 4) box(statics, '#dbce9a', x, .389, z + a, .12, .012, 1.7);
        }
    }
    const gateway = layout.visitorGates?.[0];
    for (const z of layout.roadZ) road(0, z, z === gateway?.z ? 2 * Math.abs(gateway.x) + 6 : z === 43 && outerX ? outerX * 2 + 7 : 101, 7);
    for (const x of layout.roadX) road(x, layout.centerZ, 7, layout.roadZ.at(-1) - layout.roadZ[0] + 7);
    if (outerX) for (const side of [-1, 1]) road(outerX * side, 54.5, 7, 30);
    const junctions = layout.roadZ.flatMap(z => layout.roadX.map(x => ({ x, z }))).concat(extensions);
    for (const [node, { x, z }] of junctions.entries()) {
        box(statics, world.roadMaterial, x, .405, z, 7, .03, 7);
        const sidewalk = edge => layout.sidewalkEnds?.some(a => a.node === node && a.edge === edge);
        for (let edge = 0; edge < 4; edge++) {
            const horizontal = edge % 2 === 0;
            const side = edge === 0 || edge === 3 ? -1 : 1;
            function strip(color, along, y, offset, width, height, depth) {
                box(statics, color, x + (horizontal ? along : side * offset), y, z + (horizontal ? side * offset : along),
                    horizontal ? width : depth, height, horizontal ? depth : width);
            }
            if (sidewalk(edge)) {
                // Carry the paving across a road end. At an outside corner
                // there is no adjoining street to supply the corner tile.
                strip(palette.walk, 0, .24, 4.6, 7.2, .35, 2.2);
                strip('#f4dfb8', 0, .255, 3.59, 7.2, .33, .18);
                for (const seam of [-1.2, 1.2]) strip('#b9ad91', seam, .426, 4.6, .025, .006, 2.1);
                if (horizontal) for (const end of [-1, 1])
                    if (sidewalk(end < 0 ? 3 : 1)) strip(palette.walk, end * 4.65, .24, 4.65, 2.1, .35, 2.1);
                continue;
            }
            strip(world.roadMaterial, 0, .405, 4.625, 7, .03, 2.25);
            if (layout.removedCrossings?.some(a => a.node === node && a.edge === edge)) continue;
            for (let i = -2.5; i < 3; i += .85) strip('#e6ddba', i, .431, 4.1, .45, .02, 1.4);
        }
    }

    // Both bicycles roll alongside one steel rail. The posts stay on the
    // building side, clear of the sidewalk and the riders' turning arcs.
    for (const rack of layout.bikeRacks ?? []) {
        const frame = new THREE.Group();
        frame.position.set(rack.x, 0, rack.z);
        frame.rotation.y = rack.yaw;
        statics.add(frame);
        const iron = material('#465953', { metalness: .55, roughness: .46 });
        box(frame, '#baa688', -.37, .25, 0, 1.88, .34, 6.8);
        const railX = -rack.railOffset, end = rack.railHalfLength;
        for (const z of [-end, 0, end]) {
            cylinder(frame, iron, railX, .83, z, .056, .88);
            cylinder(frame, '#766755', railX, .46, z, rack.postRadius, .08);
            sphere(frame, '#b69b69', railX, 1.29, z, .076);
        }
        for (const y of [.71, 1.19])
            beam(frame, iron, [railX, y, -end], [railX, y, end], .045);
        for (const space of rack.spaces) {
            const z = (space.x - rack.x) * Math.sin(rack.yaw) + (space.z - rack.z) * Math.cos(rack.yaw);
            // Enamel wheel emblems distinguish an empty rack from a fence.
            rounded(frame, '#345750', railX + .01, .95, z, .06, .5, 1.22);
            for (const wheel of [-.29, .29])
                mesh(frame, 'torus', '#f0dba9', railX + .055, .93, z + wheel, .15, .15, .15, Math.PI / 2);
            for (const [a,b] of [[[-.29,.93],[-.12,1.09]], [[-.12,1.09],[0,.93]], [[0,.93],[-.29,.93]],
                [[-.12,1.09],[.21,1.09]], [[.21,1.09],[0,.93]], [[.29,.93],[.17,1.15]]])
                beam(frame, '#f0dba9', [railX + .055,a[1],z+a[0]], [railX + .055,b[1],z+b[0]], .016);
        }
    }

    const warmGlass = material('#8cafab', { metalness: .18, roughness: .2, emissive: '#f5b650', emissiveIntensity: .08 });
    world.facades = new Map();
    world.pumps = [];
    function glassFor(p) {
        // Share one material across the windows and door of each establishment.
        if (!world.facades.has(p)) world.facades.set(p, warmGlass.clone());
        return world.facades.get(p);
    }
    world.windows.push(warmGlass);
    const lampGlass = material('#fce5a9', { emissive: '#ffd584', emissiveIntensity: .2, roughness: .25 });
    world.windows.push(lampGlass);
    function window(p, x, y, z, w = 1.45, h = 2) {
        box(p, palette.cream, x, y, z, w + .3, h + .28, .17);
        box(p, glassFor(p), x, y, z + .105, w, h, .09);
        box(p, palette.cream, x, y, z + .17, .08, h, .07);
        box(p, palette.cream, x, y, z + .17, w, .07, .07);
        box(p, '#e6d4ad', x, y - h / 2 - .17, z + .12, w + .45, .15, .35);
    }
    function flowerBox(p, x, y, z, w) {
        box(p, '#a78360', x, y, z, w, .38, .5);
        box(p, '#574c35', x, y + .2, z, w - .1, .08, .4);
        for (let k = -w / 2 + .15; k < w / 2; k += .28) {
            const flower = new THREE.Group(); flower.position.set(x + k, y + .22, z); p.add(flower);
            sphere(flower, '#496e46', 0, .16, 0, .19, .2, .19);
            sphere(flower, choose(['#db7758', '#f1ca65', '#e8a1a4']), 0, .3, .04, .12);
            world.animated.push({ type: 'flower', object: flower, phase: between(0, 6) });
        }
    }
    function awning(p, width, z, y, color, drop = 1) {
        const group = new THREE.Group(); group.position.set(0, y, z); p.add(group);
        group.scale.y = drop;
        for (let a = -width / 2; a < width / 2 - .1; a += .65) {
            const mat = Math.round((a + width / 2) / .65) % 2 ? palette.cream : color;
            const panel = box(group, mat, a + .325, -.15, .7, .66, .12, 1.8); panel.rotation.x = .2;
            box(group, mat, a + .325, -.49, 1.58, .66, .46, .09);
            sphere(group, mat, a + .325, -.71, 1.57, .325, .13, .045);
        }
        world.animated.push({ type: 'awning', object: group, phase: between(0, 6) });
        for (const side of [-width / 2, width / 2])
            beam(p, '#585848', [side, y - drop, z + .1], [side, y - .3 * drop, z + 1.5], .035);
    }
    const doorLeafOffset = .18;
    function door(p, x, z, color = palette.pine, glass = glassFor(p), frame = p) {
        for (const side of [-1, 1]) box(frame, '#dbcba7', x + side * .79, 1.6, z, .16, 3.2, .28);
        box(frame, '#dbcba7', x, 3.22, z, 1.8, .18, .28);
        box(p, '#d2c09b', x, .04, z + .12, 1.5, .08, .4);
        const envelope = world.envelopes.get(p); if (envelope) envelope.openings.push(x);
        const pivot = new THREE.Group(); pivot.position.set(x - .68, 0, z + doorLeafOffset);
        const worldPos = p.localToWorld(pivot.position.clone());
        const worldQuat = p.getWorldQuaternion(new THREE.Quaternion());
        dynamic.add(pivot); pivot.position.copy(worldPos); pivot.quaternion.copy(worldQuat);
        const leaf = new THREE.Group(); pivot.add(leaf);
        box(leaf, color, .68, 1.45, 0, 1.35, 2.9, .13);
        box(leaf, glass, .68, 1.7, .09, .96, 1.67, .05);
        cylinder(leaf, '#e3c785', 1.18, 1.4, .15, .055, .11, Math.PI / 2);
        world.doors.push({ building: p, pivot, leaf, phase: between(0, 20), baseRotation: worldQuat.clone(), position: p.localToWorld(new THREE.Vector3(x, 0, z + doorLeafOffset)) });
    }
    function roofOutlet(p, point) {
        world.rainOutlets.push(point);
        const envelope = world.envelopes.get(p) ?? world.envelopes.get(p.parent);
        if (envelope) (envelope.sources ??= []).push(point);
    }
    function pitchedRoof(p, width, depth, y, color, slope = .55, centerZ = 0) {
        if (centerZ) { const roofGroup = new THREE.Group(); roofGroup.position.z = centerZ; p.add(roofGroup); p = roofGroup; }
        const rise = width / 2 * slope;
        for (const side of [-1, 1]) {
            const roof = box(p, color, side * width / 4, y + rise / 2, 0, Math.hypot(width / 2, rise) + .6, .22, depth + 1);
            roof.rotation.z = side * -Math.atan(slope);
            // The narrow bell tower drains onto the school roof below.
            if (width >= 4) {
                const eave = side * (width / 2 + .27);
                for (const end of [-1, 1])
                    roofOutlet(p, p.localToWorld(new THREE.Vector3(eave, y - .1, end * (depth / 2 + .36))));
            }
            for (let a = -depth / 2; a < depth / 2; a += .7) {
                const seam = box(p, '#263f3930'.slice(0, 7), side * width / 4, y + rise / 2 + .14, a, Math.hypot(width / 2, rise) + .5, .045, .035);
                seam.rotation.z = side * -Math.atan(slope);
                seam.castShadow = false;
            }
        }
        const triangle = new THREE.Shape(); triangle.moveTo(-width / 2, 0); triangle.lineTo(width / 2, 0); triangle.lineTo(0, rise); triangle.closePath();
        const geo = new THREE.ExtrudeGeometry(triangle, { depth, bevelEnabled: false });
        const gable = new THREE.Mesh(geo, material(palette.cream)); gable.position.set(0, y, -depth / 2); gable.castShadow = true; p.add(gable);
        box(p, color, 0, y + rise + .05, 0, .2, .2, depth + 1);
    }
    function chimney(p, x, y, z) {
        box(p, brick(palette.darkBrick), x, y, z, .9, 2, 1);
        box(p, '#ccb99b', x, y + 1.03, z, 1.1, .2, 1.2);
        const position = p.localToWorld(new THREE.Vector3(x, y + 1.3, z));
        world.smokeSources.push({ position, kind: 'chimney' });
        const envelope = world.envelopes.get(p);
        if (envelope) (envelope.sources ??= []).push(position);
    }
    function roofProps(p, w, d, h) {
        box(p, '#67746b', 0, h + .15, 0, w + .4, .32, d + .4);
        // Scuppers project past the cornice at the two front corners.
        for (const side of [-1, 1]) {
            const x = side * (w / 2 - .25);
            box(p, '#4a625c', x, h + .39, d / 2 + .4, .2, .16, .74);
            roofOutlet(p, p.localToWorld(new THREE.Vector3(x, h + .35, d / 2 + .77)));
        }
        for (const z of [-d / 2, d / 2]) box(p, '#d8bf98', 0, h + .65, z, w + .6, .8, .38);
        for (const x of [-w / 2, w / 2]) box(p, '#d8bf98', x, h + .65, 0, .38, .8, d);
        rounded(p, '#7b8780', -w / 4, h + .65, -1, 1.6, 1.1, 1.4);
        cylinder(p, '#adb1a1', w / 4, h + .6, -1.3, .42, .8);
        const fan = new THREE.Group(); p.updateWorldMatrix(true, false); fan.position.copy(p.localToWorld(new THREE.Vector3(w / 4, h + 1.1, -1.3))); dynamic.add(fan);
        for (let a = 0; a < 4; a++) box(fan, '#c2c4ae', 0, 0, 0, .9, .08, .15, a * Math.PI / 2);
        world.animated.push({ type: 'fan', object: fan, building: p });
        chimney(p, w / 3, h + 1.3, -d / 3);
        beam(p, '#c6b994', [-w / 2 + .5, h + .2, -d / 2], [-w / 2 + .5, h + 3, -d / 2], .04);
        beam(p, '#c6b994', [-w / 2 - .3, h + 2.6, -d / 2], [-w / 2 + 1.3, h + 2.6, -d / 2], .035);
    }
    function shell(p, mat, w, h, d, bottom = 0, centerZ = 0) {
        // The rear slab spans the full width. Butt the sides against its
        // inside edge so their end faces never share its outside plane.
        const walls = [
            box(p, mat, -w / 2 + .15, bottom + h / 2, centerZ + .15, .3, h, d - .3),
            box(p, mat, w / 2 - .15, bottom + h / 2, centerZ + .15, .3, h, d - .3),
            box(p, mat, 0, bottom + h / 2, centerZ - d / 2 + .15, w, h, .3)
        ];
        box(p, '#c2af8e', 0, bottom + .035, centerZ, w - .3, .07, d - .3);
        box(p, '#a5aa92', 0, bottom + h - .05, centerZ, w - .3, .1, d - .3);
        world.envelopes.set(p, { p, material: mat, w, h, d, bottom, centerZ, openings: [], walls });
    }
    function building(x, z, w, h, d, rotation, color, name, description, kind = 'BUILDING', id = null) {
        const p = new THREE.Group(); p.position.set(x, .45, z); p.rotation.y = rotation; statics.add(p); p.updateWorldMatrix(true, false);
        shell(p, brick(color), w, h, d);
        // Keep the rear trim flush on the west block beside the deep pullouts.
        const inset = x === -33.2 ? .1 : 0;
        for (const side of [-1, 1]) box(p, '#d3b995', side * w / 2, .35, inset, .22, .7, d + .2 - 2 * inset);
        box(p, '#d3b995', 0, .35, -d / 2 + inset, w + .25, .7, .22);
        for (const y of [3.5, h - .6]) box(p, palette.cream, 0, y, d / 2 + .13, w + .3, .26, .35);
        for (const side of [-1, 1]) for (let y = .5; y < h; y += .48) box(p, '#c49b7d', side * (w / 2 - .15), y, d / 2 + .06, .45, .27, .22);
        world.register(p, { id, name, description, kind, status: 'Maplewood landmark', followable: false }, [w, h + 2, d]);
        world.buildings.push({ x, z, w, h, d, object: p, name });
        return p;
    }
    function shop(x, z, name, subtitle, color, awningColor, rotation = 0, width = 9, height = 9, notice = 'FAMILY OWNED\nSINCE 1924') {
        const p = building(x, z, width, height, 8.5, rotation, color, name, subtitle);
        const front = 4.4;
        roofProps(p, width, 8.5, height);
        door(p, height < 6 ? 3.067 : width / 3, front);
        const singleStory = height < 6;
        if (singleStory) {
            streetWindows(world.envelopes.get(p), awningColor, [[-2.56, 2.79], [.58, 2.79]]);
            // Recessed wood panels and a small corner placard leave the view
            // to the counter and the reading table open from the sidewalk.
            for (const x of [-2.56, .58]) {
                box(p, awningColor, x, .41, 4.285, 2.91, .77, .103);
                for (const dx of [-.69, .69])
                    box(p, palette.cream, x + dx, .41, 4.345, 1.19, .49, .051);
            }
            text(p, notice, -3.27, 2.35, 4.42, 1.06, .59, '#f4dfa8', awningColor, { border: false });
        } else {
            for (let i = -width / 2 + 1.6; i < width / 2; i += 2.6) {
                window(p, i, 6.3, front, 1.35, 2.3); flowerBox(p, i, 4.95, front + .2, 1.6);
            }
            window(p, -width / 4, 1.9, front, width / 3, 2.5);
            text(p, notice, -width / 4, 1.78, front + .24, width / 3 - .45, .78, '#f4dfa8', awningColor, { border: false });
            for (let k = 0; k < 3; k++) box(p, choose(['#daae60', '#b5714e', '#f0d6a0']), -width / 4 - .75 + k * .75, .75, front + .18, .55, .65, .3);
        }
        text(p, name.toUpperCase(), 0, 4.1, front + .19, width - .6, .9, palette.cream, awningColor, { serif: true, size: 43 });
        // The top crate on a delivery truck reaches y=3.63 as it turns out.
        awning(p, width - .35, front + .17, 3.6, awningColor, .35);
        return p;
    }
    const barber = shop(-33.2, -10, 'Frank’s Barber', 'Frank returned from the Pacific last fall. A haircut is 35 cents; the conversation is always free.', '#a95e4c', '#436e71', Math.PI / 2, 9, 8.7, 'HAIRCUTS\n35¢');
    shop(-33.2, 0, 'Maplewood Pharmacy', 'A cherry phosphate at the soda counter, a prescription wrapped in brown paper. Dr. Ellis knows everyone by name.', '#ba8058', '#648169', Math.PI / 2, 9, 10.2, 'SODA\nFOUNTAIN');
    shop(-33.2, 10, 'Rose’s Bakery', 'Fresh peach pies cool in the window. Rose has been up since five, baking for the Saturday picnic.', '#b5634b', '#b54e46', Math.PI / 2, 9, 8.8, 'FRESH\nPEACH PIES');
    shop(-10, -32, 'Harris Hardware', 'Nails by the pound, seed packets, and advice on anything that needs mending. A new shipment arrives on the afternoon train.', '#995d46', '#b48645', 0, 8.8, 5.36, 'GARDEN\nSEEDS');
    shop(0, -32, 'The Book Nook', 'Adventure stories and a quiet corner. The window still carries a handwritten WELCOME HOME for returning servicemen.', '#b98161', '#456f64', 0, 9.2, 5.58, 'WELCOME\nHOME');
    shop(10, -32, 'Maplewood Post', 'Letters cross the country for three cents. Saturday’s delivery includes a postcard from a brother in California.', '#ad624c', '#6d8380', 0, 8.8, 5.36, 'LETTERS\n3¢');
    // The same footprint sets the facade width and the walking clearance on each corner.
    function cornerBuilding(id, height, ...details) {
        const { x, z, halfWidth, halfDepth } = layout.cornerBuildings.find(wall => wall.id === id);
        return building(x, z, halfWidth * 2, height, halfDepth * 2, 0, ...details);
    }
    // Preserve place-6, the original lot and the sidewalk approach at (13, 37.1).
    const police = cornerBuilding('police', 5.5, '#ad6f54', 'Maplewood Police Station',
        'The desk faces Main Street. Behind the brass rail, the duty officer keeps the station log and looks after the four places in the holding cell.', 'POLICE STATION');
    const precinct = world.envelopes.get(police);
    door(police, 4, 4.4, palette.navy);
    precinct.glass = windowGlass();
    glazedWall(police, 0, 4.25, 0, precinct.w, 5.5, {
        paint: precinct.material, frame: '#ead8ae', rail: palette.navy, glass: precinct.glass, sill: .94, head: 3.12
    }, [[-3.97, 1.8], [-1.41, 2.16], [1.38, 2.16]], precinct.openings);
    roofProps(police, precinct.w, 8.5, 5.5);
    for (const x of [-5.1, 2.92, 5.11]) {
        box(police, '#d0b897', x, 1.73, 4.36, .38, 3.46, .3);
        for (const y of [.28, 3.24]) box(police, '#edd6aa', x, y, 4.385, .56, .38, .39);
    }
    box(police, palette.navy, 0, 4.22, 4.44, 11.44, 1.26, .19);
    text(police, 'MAPLEWOOD POLICE', -1.17, 4.22, 4.55, 8.46, 1.09, '#ffe3a1', palette.navy, { serif: true });
    cylinder(police, '#d4a657', 4, 4.22, 4.57, .517, .108).rotation.x = Math.PI / 2;
    cylinder(police, palette.navy, 4, 4.22, 4.64, .427, .052).rotation.x = Math.PI / 2;
    for (let i = 0; i < 6; i++) {
        const a = i * Math.PI / 3;
        const point = mesh(police, 'cone', '#f1cb76', 4 + Math.sin(a) * .19, 4.22 + Math.cos(a) * .19, 4.686, .138, .367, .042);
        point.rotation.z = -a;
    }
    sphere(police, '#ffdb82', 4, 4.22, 4.694, .14, .14, .053);
    for (const x of [2.92, 5.11]) {
        box(police, '#354449', x, 2.28, 4.74, .11, .11, .56);
        cylinder(police, '#354449', x, 2.39, 4.96, .142, .165);
        sphere(police, lampGlass, x, 2.62, 4.96, .194, .235, .194);
    }

    barber.updateWorldMatrix(true, false);
    const pole = new THREE.Group(); dynamic.add(pole); pole.position.copy(barber.localToWorld(new THREE.Vector3(-3.7, 2.8, 5))); pole.quaternion.copy(barber.getWorldQuaternion(new THREE.Quaternion()));
    const poleTexture = canvasTexture(128, 128, (ctx, w, h) => {
        ctx.fillStyle = '#f2e8ce'; ctx.fillRect(0, 0, w, h);
        for (let k = -3; k < 6; k++) { ctx.fillStyle = k % 2 ? '#bb483b' : '#4b7391'; ctx.beginPath(); ctx.moveTo(k * 45, 0); ctx.lineTo(k * 45 + 16, 0); ctx.lineTo(k * 45 + 144, h); ctx.lineTo(k * 45 + 128, h); ctx.fill(); }
    });
    world.envelopes.get(barber).pole = pole;
    const barberMat = new THREE.MeshStandardMaterial({ map: poleTexture, roughness: .32, metalness: .2 });
    const striped = cylinder(pole, barberMat, 0, 0, 0, .22, 1.6); world.animated.push({ type: 'pole', object: striped });
    for (const y of [-.87, .87]) sphere(pole, '#d8dbca', 0, y, 0, .29, .17, .29);

    // Bijou's ornate frontage has a curved canopy, bulbs and a period-correct bill.
    const theater = cornerBuilding('theatre', 12.8, '#bc8e6b', 'The Bijou Theatre', 'Tonight: the Marx Brothers in A Night in Casablanca, released this very summer. Balcony 35¢. Matinee 20¢.');
    roofProps(theater, world.envelopes.get(theater).w, 10, 12.8);
    for (const x of [-6.5, 6.5]) {
        box(theater, '#e4c9a0', x, 6.4, 5.2, 1, 12.8, .54);
        for (let y = 2; y < 12; y += 1.7) box(theater, '#cbad7e', x, y, 5.36, 1.3, .25, .3);
    }
    for (const x of [-3.5, 0, 3.5]) door(theater, x, 5.16, '#975240');
    shopWindows(world.envelopes.get(theater), false);
    rounded(theater, '#e2c487', 0, 4.6, 6.2, 14.3, 1.3, 3);
    rounded(theater, '#7d4940', 0, 5.37, 6.2, 14.6, .25, 3.3);
    const marquee = text(theater, 'A NIGHT IN CASABLANCA', 0, 4.72, 7.75, 12.5, .6, '#72473b', '#f5dfac', { size: 39 });
    const bill = text(theater, 'THE MARX BROTHERS  •  COOL INSIDE', 0, 4.12, 7.76, 12.5, .4, '#72473b', '#f5dfac', { size: 32, border: false });
    const neon = text(theater, 'B I J O U', 0, 10.4, 5.65, 9.5, 2.15, '#f7be79', '#9b5145', { glow: true, serif: true, size: 72 });
    world.animated.push({ type: 'neon', object: neon, material: neon.material });
    world.marquee = buildMarquee(theater, marquee, bill);
    for (const x of [-6.5, 6.5]) text(theater, 'B\nI\nJ\nO\nU', x, 2.1, 5.48, 1.1, 2.9, '#f2d695', '#9b5346', { serif: true });
    for (let x = -5.5; x < 6; x += 1.6) box(theater, '#b37852', x, 7.6, 5.35, .35, 2.3, .3);

    const diner = cornerBuilding('diner', 4.8, '#c7b998', 'Zofia’s Diner', 'A nickel jukebox plays softly while Zofia pours another coffee. The blue-plate special is meatloaf, potatoes, and peach cobbler.');
    const dinerMetal = material('#c3ccc1', { metalness: .65, roughness: .3 }), dinerShell = world.envelopes.get(diner);
    dinerShell.material = dinerMetal;
    for (const y of [.48, .7, 3.37, 4.1]) {
        if (y < 3.2) { box(diner, '#5e8b88', -.9, y, 3.36, 13, .115, .14); box(diner, '#5e8b88', 7.32, y, 3.36, .16, .115, .14); }
        else box(diner, '#5e8b88', 0, y, 3.5, 17.05, .11, .14);
    }
    door(diner, 6.5, 3.55, '#467773');
    shopWindows(dinerShell, true);
    rounded(diner, '#4f7972', 0, 5, 0, 17.8, .55, 7.1);
    box(diner, '#a54a3c', -1, 6.2, 2.83, 11.5, 1.5, .22);
    const dinerSign = text(diner, 'ZOFIA’S DINER', -1, 6.2, 2.95, 11.5, 1.5, '#ffe2a6', '#c55545', { glow: true, italic: true, serif: true, size: 63 });
    backOfSign(dinerSign, 2.69);
    world.animated.push({ type: 'neon', object: dinerSign, material: dinerSign.material });
    for (const x of [-5, 3]) cylinder(diner, '#d4c59e', x, 5.7, 2.75, .05, 1.9);
    // Seats face across each table. Keep the through sidewalk at z=37.9 clear.
    rounded(statics, '#cab897', -9, .25, 35.65, 9.35, .34, 2.6);
    for (const { x, z, halfWidth: radius } of layout.cafeTables) {
        cylinder(statics, '#55716a', x, .46, z, .29, .07);
        cylinder(statics, '#55716a', x, .88, z, .065, .82);
        cylinder(statics, '#b35343', x, 1.26, z, radius, .09);
        cylinder(statics, palette.cream, x, 1.31, z, radius - .015, .04);
        box(statics, '#b35343', x, 1.41, z - .25, .15, .16, .095);
        box(statics, '#fffae9', x, 1.51, z - .25, .12, .055, .022);
        for (const side of [-1, 1]) bench(statics, x + side * .92, z, -side * Math.PI / 2, .84);
    }

    const gas = new THREE.Group(); gas.position.set(33, .45, 31); statics.add(gas); gas.updateWorldMatrix(true, false);
    const garage = buildGarage(world, gas, door, roofOutlet);
    const apronStart = gas.children.length;
    for (const pump of layout.fuelPumps) fuelPump(gas, pump.x - gas.position.x, pump.z - gas.position.z, pump.halfWidth);
    // A single box around the shop and pumps would also cover the attendant
    // and the vehicle. Test their actual silhouettes inside the forecourt.
    const garageStory = world.register(gas, { name: 'Miller’s Service Station', kind: 'BUILDING', description: 'Eighteen cents a gallon, a clean windshield, and a patient mechanic. The bell over the driveway rings each time a motorist pulls in.', status: 'Full service · Gasoline 18¢', followable: false });
    garageStory.pickRadius = 15;
    garage.fixed = new Set(gas.children.slice(apronStart));

    function fuelPump(p, x, z, radius) {
        cylinder(p, '#ad5a43', x, .6, z, radius, .4); rounded(p, '#b65442', x, 1.4, z, .85, 1.5, .8);
        rounded(p, '#eee0b9', x, 2.55, z, 1.1, 1.25, .95);
        text(p, 'GALLONS', x, 2.75, z + .5, .95, .28, '#324f44', '#eee1bc', { border: false });
        const meter = text(p, '00.00', x, 2.34, z + .51, .9, .36, '#eee1bc', '#364d43', { meter: true, border: false });
        sphere(p, glassFor(p), x, 3.5, z, .42); text(p, 'GAS', x, 3.5, z + .435, .62, .29, '#a95540', '#f0e0b9', { size: 41, border: false });
        world.pumps.push({ x: p.position.x + x, z: p.position.z + z, meter: meter.material.map });
    }

    const housing = createHousing(world, { box, cylinder, sphere, beam, canvasTexture });
    const entryGlass = material('#365352', { roughness: .32, metalness: .08 });
    function house({ x, z, facingX, facingZ, family, id, fenceHalfWidth, fenceDepth, sidewalk, yardOffset, yardHalfWidth }, color) {
        const rotation = Math.atan2(facingX, facingZ);
        const p = new THREE.Group(); p.position.set(x, .45, z); p.rotation.y = rotation; statics.add(p); p.updateWorldMatrix(true, false);
        box(p, '#b9aa8b', 0, .35, 0, 10.5, .7, 8.8);
        shell(p, material(color), 9.5, 5.6, 8, .35);
        pitchedRoof(p, 10.2, 8.7, 6, '#567567', .63);
        door(p, 0, 4.13, '#6b7160', entryGlass);
        const rear = cottageWindows(world.envelopes.get(p), housing.rooms(p, id, 4));
        for (const wx of [-2.73, 2.73]) flowerBox(p, wx, 1.55, 4.29, 2.03);
        // A louvered attic vent above the four occupied ground-floor rooms.
        cylinder(p, '#577068', 0, 7.12, 4.42, .69, .12).rotation.x = Math.PI / 2;
        for (let i = -2; i <= 2; i++) box(p, '#9eaf94', 0, 7.12 + i * .198, 4.506, 1.03 - i * i * .086, .085, .078);
        const porch = [box(p, '#d6c9a5', 0, .66, 4.8, 10.4, .4, 2)];
        for (let y = .2, k = 0; k < 3; k++, y += .18) porch.push(box(p, '#dfd4b1', 0, y, 6.5 - k * .35, 2.5, .2, .8 - k * .15));
        for (const px of [-4.5, -2, 2, 4.5]) {
            cylinder(p, '#f4e4bd', px, 2.7, 5.45, .1, 3.8);
            box(p, '#e5d9b5', px, .95, 5.45, .26, .35, .26);
        }
        const porchRoof = box(p, '#688074', 0, 4.8, 4.93, 10.8, .25, 2.16); porchRoof.rotation.x = .09;
        for (const px of [-3.3, 3.3]) {
            box(p, '#e9dcbb', px, 1.65, 5.6, 2.5, .13, .15);
            for (let a = -1; a <= 1; a += .25) box(p, '#eee2bd', px + a, 1.27, 5.6, .055, .73, .06);
        }
        chimney(p, 2.5, 8.3, -2);
        const yardStart = p.children.length;
        // The through sidewalk stays beyond the pickets. Only the central
        // path through the gate connects the sidewalk to the porch steps.
        for (const side of [-1, 1]) {
            fence(p, side * fenceHalfWidth, (fenceDepth - 2.4) / 2, fenceDepth + 2.4, Math.PI / 2);
            fence(p, side * (fenceHalfWidth + 2.1) / 2, fenceDepth, fenceHalfWidth - 2.1, 0);
        }
        box(p, '#ccbda0', 0, .09, (6.5 + sidewalk) / 2, 2, .08, sidewalk - 6.5);
        for (const sx of [-1, 1]) {
            const bed = new THREE.Group(); bed.position.set(sx * 3.58, -.28, fenceDepth - .68);
            bed.scale.set(.6, 1, .55); p.add(bed);
            flowerBed(bed, 0, 0, 4.5, 1.5);
            tree(p, sx * fenceHalfWidth, -3.1, between(3, 4.5), .34);
        }
        // Wilson's rear fence used to share the cross street's sidewalk.
        // All three vegetable patches and laundry lines fit beside the homes.
        const yard = new THREE.Group(); p.add(yard);
        yard.rotation.y = -Math.PI / 2;
        yard.position.set(yardOffset, 0, 1);
        yard.scale.z = yardHalfWidth;
        for (let row = 0; row < 3; row++) {
            box(yard, '#7b6441', -3 + row, .17, 0, .7, .12, 2);
            for (let k = -1; k <= 1; k += .55) sphere(yard, '#4b7144', -3 + row, .35, k * .65, .27, .22, .3);
        }
        cylinder(yard, '#c5a078', 4, 2.7, 0, .055, 5); cylinder(yard, '#c5a078', -2, 2.7, 0, .055, 5);
        beam(yard, '#a4a388', [-2, 4.5, 0], [4, 4.5, 0], .022);
        for (let k = 0; k < 5; k++) {
            const cloth = new THREE.Group(); cloth.position.copy(yard.localToWorld(new THREE.Vector3(-1.5 + k, 4.4, 0))); cloth.quaternion.copy(yard.getWorldQuaternion(new THREE.Quaternion())); dynamic.add(cloth);
            box(cloth, choose(['#efe6ca', '#d3b4a0', '#91a6a2']), 0, -.62, 0, .72, 1.25, .025);
            world.animated.push({ type: 'laundry', object: cloth, phase: k * .6 });
        }
        // Keep the original place ID for navigation and accept the resident's
        // home ID when applying the nightly occupancy report.
        const story = world.register(p, { name: `The ${family} home`, kind: 'HOME', description: `Four rooms under one roof. The two upstairs windows look out over a front porch, tomatoes in the back garden and laundry catching the afternoon breeze.`, status: 'Four rooms', followable: false }, [12, 9, 13]);
        world.storiesById.set(id, story);
        world.envelopes.get(p).fixed = new Set([rear, ...porch, ...p.children.slice(yardStart)]);
    }
    const cottageColors = ['#ddd1a8', '#aabfa4', '#d7b094'];
    layout.cottages.forEach((site, i) => house(site, cottageColors[i]));

    const station = cornerBuilding('station', 5.4, '#ae7355', 'Maplewood Station', 'The 3:15 from Chicago brings mail, market crates, and someone coming home. Listen for the whistle at the crossing.', 'RAILWAY');
    pitchedRoof(station, 17.5, 9.5, 5.4, '#55766b', .32);
    door(station, 0, 4.35);
    streetWindows(world.envelopes.get(station), '#436557',
        [[-5.64, 2.95], [-2.44, 2.61], [2.44, 2.61], [5.64, 2.95]]);
    text(station, 'M A P L E W O O D', 0, 4.7, 4.56, 13, .8, '#eee0b5', '#436557', { serif: true, size: 46 });
    const platformStart = station.children.length;
    const lights = world.landmarkLights = {};
    lights.platform = lampPool();
    box(station, '#cbb997', 0, .2, -14.5, 22, .4, 2.2);
    for (const { x, z } of layout.platformPosts)
        cylinder(station, '#7b8d77', x - station.position.x, 2.7, z - station.position.z, .1, 5);
    box(station, '#526e61', 0, 5.3, -14.5, 23, .25, 2.9);
    for (const { x, z, yaw } of layout.platformBenches)
        bench(station, x - station.position.x, z - station.position.z, yaw);
    for (const { x, z } of layout.platformCrates) {
        crate(station, x - station.position.x, .4, z - station.position.z);
        crate(station, x - station.position.x, 1.2, z - station.position.z);
    }
    for (const x of [-7.8, -2.6, 2.6, 7.8]) {
        cylinder(station, '#2f443e', x, 4.925, -13.81, .032, .6);
        cylinder(station, '#244135', x, 4.64, -13.81, .294, .091);
        // Platform lamps stay on after closing. Confine their light to the deck.
        sphere(station, lampGlass, x, 4.51, -13.81, .181, .17, .181);
        mesh(station, 'plane', lights.platform, x, .414, -14.5, 5.2, 2.2).rotation.x = -Math.PI / 2;
    }
    for (let x = -10.5; x < 11; x += .65) box(station, '#eddbb6', x, .43, -15.55, .4, .035, .13);
    world.envelopes.get(station).fixed = new Set(station.children.slice(platformStart));
    const track = box(statics, '#8d937b', 0, .17, -50, 110, .17, 4.3);
    world.trackBounds = new THREE.Vector4(track.position.x, track.position.z, track.scale.x / 2, track.scale.z / 2);
    for (let x = -54; x <= 54; x += 1.05) box(statics, '#6b6651', x, .32, -50, .34, .23, 3.7);
    for (const z of [-51.25, -48.75]) box(statics, material('#a6ada3', { metalness: .8, roughness: .28 }), 0, .56, z, 110, .17, .14);
    for (const x of [-20, 20, 47]) {
        box(statics, '#b9a98a', x, .4, -50, 7, .35, 4.2);
        const crossing = new THREE.Group(); crossing.position.set(x - 4.4, .3, -46.7); statics.add(crossing);
        cylinder(crossing, '#e3d5b6', 0, 2.1, 0, .09, 4.2);
        for (const a of [-Math.PI / 4, Math.PI / 4]) { const cross = box(crossing, '#efddb4', 0, 3.5, 0, 2, .27, .14); cross.rotation.z = a; }
        text(crossing, 'RAILROAD', 0, 3.5, .12, 1.7, .25, '#4d5a49', '#ebdcb4', { size: 27, border: false });
    }

    // Central square: cobblestone promenades around the fountain and civic clock.
    const square = Object.fromEntries(layout.squareFixtures.map(item => [item.id, item]));
    const basin = square.fountain, tower = square.clock;
    rounded(statics, '#d5c4a2', 0, .2, 0, 30, .35, 30);
    for (let x = -14; x < 15; x += .8) for (let z = -14; z < 15; z += .8) {
        if (x > -3 && x < 2.3 || z > -3.6 && z < 2.3 || Math.abs(x) > 11.6 || Math.abs(z) > 11.6)
            box(statics, choose(['#d9caa8', '#c6b695', '#e4d4b3']), x, .392, z, .73, .07, .73);
    }
    for (const [x, width] of [[-7.3, 8.6], [7, 9.2]]) for (const [z, depth] of [[-7.6, 8], [7, 9.2]])
        rounded(statics, turf, x, .39, z, width, .15, depth);
    const fountain = new THREE.Group(); fountain.position.set(basin.x, .45, basin.z); statics.add(fountain);
    cylinder(fountain, '#c2bda2', 0, .24, 0, basin.halfWidth, .4);
    cylinder(fountain, '#e6d3ab', 0, .53, 0, 3.2, .45);
    lights.water = litPaint('#67b4b1', '#57cbd0', { metalness: .45, roughness: .18, transparent: true, opacity: .85 });
    lights.jets = litPaint('#d5eee0', '#bdeeea', { transparent: true, opacity: .52, roughness: .1 });
    cylinder(fountain, lights.water, 0, .77, 0, 2.95, .06);
    cylinder(fountain, '#d1c29e', 0, 1.15, 0, .4, 1.3);
    cylinder(fountain, '#e5d3ae', 0, 1.8, 0, 1.55, .22); cylinder(fountain, lights.water, 0, 1.95, 0, 1.4, .04);
    cylinder(fountain, '#d1c29e', 0, 2.2, 0, .2, .6); cylinder(fountain, '#e6d4ae', 0, 2.58, 0, .7, .2);
    sphere(fountain, '#e4d1a5', 0, 2.9, 0, .27);
    // Batch all sixteen jets as rotated copies of one tube. Each glint
    // still follows its own path in the fountain's coordinates.
    function jetPath(angle) {
        const x = Math.cos(angle), z = Math.sin(angle);
        return new THREE.QuadraticBezierCurve3(
            new THREE.Vector3(x * .3, 2.6, z * .3),
            new THREE.Vector3(x * 2, 3.7, z * 2),
            new THREE.Vector3(x * 2.6, .8, z * 2.6));
    }
    const jetGeometry = new THREE.TubeGeometry(jetPath(0), 16, .025, 4, false);
    for (let a = 0; a < Math.PI * 2; a += Math.PI / 8) {
        const jet = new THREE.Mesh(jetGeometry, lights.jets);
        jet.rotation.y = -a;
        fountain.add(jet);
        world.water.push({ curve: jetPath(a), phase: random() });
    }
    for (const r of [.8, 1.5, 2.2]) { const ring = mesh(fountain, 'torus', material('#c8e6d8', { transparent: true, opacity: .4 }), 0, .815, 0, r, r, .14); ring.rotation.x = Math.PI / 2; world.animated.push({ type: 'ripple', object: ring, phase: r }); }
    const fountainStory = world.register(fountain, { name: 'The Founders’ Fountain', kind: 'TOWN SQUARE', description: 'Built in 1906 by public subscription. On the hour a ring of jets rises around the bowl and a crown of water dances above the square.', status: 'Water flowing · Wishes welcome', followable: false }, [7, 4, 7]);
    world.fountain = createFountainDisplay(dynamic, fountain.position, fountainStory);
    const clock = new THREE.Group(); clock.position.set(tower.x, .45, tower.z); statics.add(clock);
    lights.brick = towerBrick();
    lights.cornice = litPaint('#e8d4aa', '#ffcf8c');
    lights.roof = litPaint('#58735f', '#a3c9a8');
    lights.finial = litPaint('#c7b279', '#ffcf79');
    rounded(clock, '#c6b28b', 0, .3, 0, tower.halfWidth * 2, .6, tower.halfDepth * 2);
    box(clock, lights.brick, 0, 5.1, 0, 3.6, 9.8, 3.6);
    for (const y of [1, 6.3, 9.9, 12.5]) box(clock, lights.cornice, 0, y, 0, 4.2, .28, 4.2);
    box(clock, '#e8d1a2', 0, 11.3, 0, 4, 2.5, 4);
    const faceTexture = canvasTexture(384, 384, ctx => {
        ctx.scale(1.5, 1.5);
        ctx.fillStyle = '#f8e5ba'; ctx.fillRect(0, 0, 256, 256);
        ctx.fillStyle = ctx.strokeStyle = '#254437';
        ctx.lineWidth = 7; ctx.beginPath(); ctx.arc(128, 128, 112, 0, Math.PI * 2); ctx.stroke();
        ctx.font = 'bold 27px Georgia, serif'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
        for (let k = 1; k <= 12; k++) {
            const a = k * Math.PI / 6;
            ctx.fillText(String(k), 128 + Math.sin(a) * 84, 128 - Math.cos(a) * 84);
        }
    });
    faceTexture.anisotropy = 8;
    // Backlight the painted faces through the ink. The moving hands stay dark.
    const dial = lights.dial = litPaint('#ffffff', '#fff1d2', { map: faceTexture, emissiveMap: faceTexture, roughness: .7 });
    dial.onBeforeCompile = filterLettering;
    for (let side = 0; side < 4; side++) {
        const face = new THREE.Group(); face.rotation.y = side * Math.PI / 2; clock.add(face);
        mesh(face, 'plane', dial, 0, 11.3, 2.02, 2.55, 2.55, 1);
        const pivot = new THREE.Group(); pivot.position.set(0, 11.3, 2.05); face.add(pivot); box(pivot, '#3e5145', 0, .34, 0, .065, .73, .04);
        const hour = new THREE.Group(); hour.position.set(0, 11.3, 2.07); face.add(hour); box(hour, '#3e5145', 0, .24, 0, .09, .5, .04);
        face.updateWorldMatrix(true, false);
        for (const [hand, type] of [[pivot, 'minute'], [hour, 'hour']]) { const pos = hand.getWorldPosition(new THREE.Vector3()), quat = face.getWorldQuaternion(new THREE.Quaternion()); hand.removeFromParent(); dynamic.add(hand); hand.position.copy(pos); hand.quaternion.copy(quat); world.animated.push({ type, object: hand, base: quat }); }
    }
    // A short cornice lifts the overhang clear of the top of each dial.
    box(clock, '#916a4c', 0, 12.83, 0, 3.85, .42, 3.85);
    box(clock, lights.cornice, 0, 13.09, 0, 4.2, .18, 4.2);
    mesh(clock, 'cone', lights.roof, 0, 14.65, 0, 3.04, 3, 3.04, Math.PI / 4);
    cylinder(clock, lights.finial, 0, 16.45, 0, .075, 1.2);
    world.register(clock, { name: 'Maplewood Clock Tower', kind: 'LANDMARK', description: 'The brass bell marks the hours. After the war, the town planted four young maples here in memory of those who did not return.', status: 'Keeping town time since 1872', followable: false }, [5, 17, 5]);
    for (const { id, x, z, yaw } of layout.squareBenches)
        bench(statics, x, z, yaw, 2 * Math.max(square[id].halfWidth, square[id].halfDepth));
    // The walking footprint includes the raised border added by flowerBed.
    for (const bed of layout.squareFixtures.filter(item => item.id.startsWith('square-bed-')))
        flowerBed(statics, bed.x, bed.z, bed.halfWidth * 2 - .25, bed.halfDepth * 2 - .25);
    for (const site of layout.squareTrees) streetTree(site);
    const gazebo = new THREE.Group(); gazebo.position.set(layout.bandstand.x, .45, layout.bandstand.z); statics.add(gazebo);
    lights.stage = litPaint('#d6c9a4', '#ffce80');
    cylinder(gazebo, lights.stage, 0, .2, 0, layout.bandstandRadius, .4);
    for (const post of layout.squareFixtures.filter(item => item.id.startsWith('gazebo-post-')))
        cylinder(gazebo, '#f0e2ba', post.x - gazebo.position.x, 2.1, post.z - gazebo.position.z, post.halfWidth, 3.5);
    // Summer concert bunting along the six faces of the bandstand.
    const swags = ['#ae4d41', '#ffedce', '#38506b'];
    lights.bulbs = litPaint('#dfbf78', '#ffc660');
    for (let face = 0; face < 6; face++) {
        const a = face * Math.PI / 3, b = a + Math.PI / 3;
        const edge = (u, stripe) => [
            1.93 * ((1 - u) * Math.cos(a) + u * Math.cos(b)),
            3.77 - .066 * stripe - .23 * Math.sin(u * Math.PI),
            1.93 * ((1 - u) * Math.sin(a) + u * Math.sin(b))
        ];
        for (let stripe = 0; stripe < swags.length; stripe++)
            for (let i = 0; i < 8; i++) beam(gazebo, swags[stripe], edge(i / 8, stripe), edge((i + 1) / 8, stripe), .044);
        // Hang each bulb just under the eave, clear of the solid roof.
        const x = 2.56 * Math.cos(a), z = 2.56 * Math.sin(a);
        cylinder(gazebo, '#8a723d', x, 3.52, z, .055, .2);
        sphere(gazebo, lights.bulbs, x, 3.35, z, .135);
    }
    mesh(gazebo, 'cone', '#698c79', 0, 4.6, 0, 2.7, 2, 2.7);
    sphere(gazebo, '#d2b87e', 0, 5.7, 0, .16);
    world.register(gazebo, { name: 'The Saturday Bandstand', kind: 'TOWN SQUARE', description: 'The Maplewood Municipal Band rehearses here. Today’s program includes Sousa marches, a waltz, and one request from the front row.', status: 'Saturday concert · 4 PM', followable: false }, [4.5, 6, 4.5]);

    function bench(p, x, z, ry, width = 3) {
        const b = new THREE.Group(); b.position.set(x, .45, z); b.rotation.y = ry; p.add(b);
        for (const y of [.5, .72, .94]) box(b, '#b08b57', 0, y, -.32, width, .16, .12);
        for (const z of [-.3, -.05, .2]) box(b, '#b99560', 0, .45, z, width, .13, .2);
        for (const x of [-width / 2 + .2, width / 2 - .2]) { box(b, '#425f4e', x, .2, 0, .1, .5, .55); box(b, '#425f4e', x, .6, -.32, .1, .75, .12); }
    }
    function flowerBed(p, x, z, w, d) {
        rounded(p, '#c9b390', x, .45, z, w + .25, .3, d + .25);
        rounded(p, '#635f3d', x, .62, z, w, .08, d);
        for (let a = -.5 * w + .25; a < .5 * w; a += .38) for (let b = -.5 * d + .2; b < .5 * d; b += .4) {
            const flower = new THREE.Group(); flower.position.set(x + a, .65, z + b); p.add(flower);
            cylinder(flower, '#67874c', 0, .15, 0, .014, .3);
            sphere(flower, '#547746', 0, .17, 0, .25, .22, .24);
            sphere(flower, choose(['#e8c657', '#dc8160', '#e9a2a4', '#f2dfaa']), .06, .34 + random() * .1, 0, .14, .1, .14);
            world.animated.push({ type: 'flower', object: flower, phase: between(0, 6) });
        }
    }
    function fence(p, x, z, length, ry) {
        const g = new THREE.Group(); g.position.set(x, 0, z); g.rotation.y = ry; p.add(g);
        for (const y of [.75, 1.25]) box(g, '#efe4c4', 0, y, 0, length, .12, .08);
        for (let a = -length / 2; a <= length / 2; a += .45) { box(g, '#f3e8ca', a, .95, 0, .18, 1.3, .13); mesh(g, 'cone', '#f3e8ca', a, 1.64, 0, .13, .24, .13, Math.PI / 4); }
    }
    function streetTree({ x, z, height, trunkRadius }) {
        tree(statics, x, z, height, .9, trunkRadius);
    }
    function tree(p, x, z, height = 5, baseRadius = .9, trunkRadius = height * .064) {
        cylinder(p, '#7b6a47', x, height * .33, z, trunkRadius, height * .66);
        const spread = Math.min(.7, baseRadius - .09);
        for (let i = 0; i < 3; i++) beam(p, '#7b6a47', [x, height * .48, z], [x + (i - 1) * spread, height * .77, z + .4 * (i % 2)], .09);
        p.updateWorldMatrix(true, false);
        const crown = new THREE.Group(); crown.position.copy(p.localToWorld(new THREE.Vector3(x, height * .65, z))); dynamic.add(crown);
        for (let i = 0; i < 5; i++) {
            const a = i * 2.4, s = height * between(.22, .32);
            sphere(crown, choose(['#5e895c', '#74985f', '#8ea969', '#4e7e5a']), Math.sin(a) * height * .17, i * height * .025, Math.cos(a) * height * .15, s, s * 1.15, s);
        }
        world.trees.push({ object: crown, phase: between(0, 6) });
        cylinder(p, '#9aaf7b', x, .35, z, baseRadius, .15);
    }
    function crate(p, x, y, z) {
        box(p, '#b9935e', x, y + .4, z, .9, .8, .8);
        for (const side of [-1, 1]) for (const yy of [-.2, .2]) box(p, '#d1ad75', x, y + .4 + yy, z + side * .42, 1, .11, .08);
        for (const xx of [-.35, .35]) box(p, '#8e6e49', x + xx, y + .4, z + .43, .1, .8, .07);
    }
    function lamp(x, z) {
        cylinder(statics, '#486554', x, .54, z, layout.lampRadius, .23);
        cylinder(statics, '#496555', x, 2.7, z, .085, 4.8);
        cylinder(statics, '#637761', x, 5.14, z, .28, .2);
        sphere(statics, lampGlass, x, 5.55, z, .4, .53, .4);
        mesh(statics, 'cone', '#486554', x, 6.15, z, .52, .5, .52);
        for (const a of [0, Math.PI / 2, Math.PI, Math.PI * 1.5]) beam(statics, '#486554', [x + Math.cos(a) * .28, 5.15, z + Math.sin(a) * .28], [x + Math.cos(a) * .28, 5.94, z + Math.sin(a) * .28], .025);
        world.lamps.push({ x, z });
    }
    for (const { x, z } of layout.streetLamps) lamp(x, z);
    for (const site of layout.vergeTrees) streetTree(site);
    for (const x of [-40, -27, -6, 12, 32, 46]) tree(statics, x, -53, between(3.7, 5.5));
    for (const site of layout.districtTrees) streetTree(site);
    for (const { x: hydrantX, z } of layout.hydrants) {
        cylinder(statics, palette.red, hydrantX, .87, z, .2, .8); sphere(statics, palette.red, hydrantX, 1.35, z, .25, .17, .25);
        cylinder(statics, '#bd6550', hydrantX, 1, z, .14, .65, Math.PI / 2); box(statics, '#cdb290', hydrantX, 1.5, z, .12, .13, .12);
    }
    for (const site of layout.stopSigns ?? []) {
        const stop = new THREE.Group();
        stop.position.set(site.x, .43, site.z);
        stop.rotation.y = -site.directionX * Math.PI / 2;
        statics.add(stop);
        cylinder(stop, '#a5ad9c', 0, 1.4, 0, .04, 2.8);
        const sign = new THREE.Mesh(new THREE.CircleGeometry(.5, 8), material('#e5bd54', { side: THREE.DoubleSide }));
        sign.position.set(0, 2.7, .03); sign.rotation.z = Math.PI / 8; stop.add(sign);
        text(stop, 'STOP', 0, 2.7, .05, .85, .45, '#3e493c', '#e5bd54', { size: 56, border: false });
    }
    for (const x of [-41, -15, 15, 41]) {
        cylinder(statics, '#90714e', x, 4.6, -25.8, .15, 8.4);
        box(statics, '#b19167', x, 8.7, -25.8, 2.7, .17, .2);
        for (const a of [-1, 0, 1]) cylinder(statics, '#c2cec0', x + a, 9, -25.8, .08, .35);
    }
    for (const [a, b] of [[-41, -15], [-15, 15], [15, 41]]) for (const offset of [-1, 0, 1]) {
        const curve = new THREE.QuadraticBezierCurve3(new THREE.Vector3(a + offset, 9.1, -25.8), new THREE.Vector3((a + b) / 2, 6.9, -25.8), new THREE.Vector3(b + offset, 9.1, -25.8));
        const wire = new THREE.Mesh(new THREE.TubeGeometry(curve, 16, .017, 3, false), material('#414f43')); statics.add(wire);
    }
    const flag = new THREE.Group(); flag.position.set(-12, 7.2, -1); dynamic.add(flag);
    cylinder(statics, '#d6cba9', -12, 3.8, -1, .045, 7.5);
    const flagTex = canvasTexture(256, 128, (ctx, w, h) => {
        ctx.fillStyle = '#f0e2bb'; ctx.fillRect(0, 0, w, h); ctx.fillStyle = '#b65543';
        for (let i = 0; i < 13; i += 2) ctx.fillRect(0, i * h / 13, w, h / 13);
        ctx.fillStyle = '#3b5871'; ctx.fillRect(0, 0, w * .43, h * 7 / 13);
        ctx.fillStyle = '#eee3bd';
        for (let y = 0; y < 6; y++) for (let x = 0; x < 8; x++) { ctx.beginPath(); ctx.arc(7 + x * 13, 6 + y * 10, 2, 0, Math.PI * 2); ctx.fill(); }
    });
    const flagGeo = new THREE.PlaneGeometry(2.6, 1.35, 12, 4); const flagMesh = new THREE.Mesh(flagGeo, new THREE.MeshStandardMaterial({ map: flagTex, side: THREE.DoubleSide, roughness: .8 })); flagMesh.position.set(1.3, -.6, 0); flag.add(flagMesh); world.animated.push({ type: 'flag', object: flagMesh, phase: 0, base: flagGeo.attributes.position.array.slice() });

    const kiosk = square.newsstand;
    const newsstand = new THREE.Group(); newsstand.position.set(kiosk.x, .45, kiosk.z); statics.add(newsstand);
    rounded(newsstand, '#5e7b64', 0, 1.2, 0, kiosk.halfWidth * 2, 2.4, (kiosk.halfDepth - .08) * 2);
    box(newsstand, '#416856', 0, 2.65, 0, 4.3, .25, 2.5);
    // Newspapers face the street as well as the narrow walk next to the diner.
    backOfSign(text(newsstand, 'DAILY NEWS', 0, 2.2, .94, 3.2, .58, '#eddbad', '#466957', { size: 48 }), -.94);
    for (let i = 0; i < 5; i++) {
        const cover = text(newsstand, i % 2 ? 'LIFE' : 'POST', -1.2 + i * .6, 1.05, .97, .45, .65,
            i % 2 ? '#ac5145' : '#4a5b4b', '#e9dbb7', { serif: true, border: false });
        backOfSign(cover, -.97);
    }
    world.register(newsstand, { name: 'The Corner Newsstand', kind: 'BUILDING', description: 'EXTRA! The town’s youngest entrepreneur sells the Daily News, LIFE magazine, and a few highly embellished stories.', status: 'Daily News · 5¢', followable: false }, [4.3, 3, 2.5]);
    for (const { boxX, boxZ, facingX, facingZ } of layout.mailStops) {
        const mailbox = new THREE.Group();
        mailbox.position.set(boxX, .43, boxZ);
        mailbox.rotation.y = Math.atan2(facingX, facingZ);
        statics.add(mailbox);
        cylinder(mailbox, '#9a835d', 0, .55, 0, .055, 1.1);
        rounded(mailbox, '#526d58', 0, 1.15, 0, .63, .35, .65);
        const dome = cylinder(mailbox, '#6b8070', 0, 1.31, 0, .31, .65); dome.rotation.x = Math.PI / 2;
        box(mailbox, '#374d3f', 0, 1.25, .34, .4, .035, .025);
        box(mailbox, '#dac79c', 0, 1.08, .35, .16, .045, .045);
        beam(mailbox, '#ad5240', [.35, 1.18, -.12], [.35, 1.58, -.12], .018);
        box(mailbox, '#c65942', .36, 1.52, -.04, .025, .13, .21);
        mailbox.updateWorldMatrix(true, false); world.mailboxes.push(mailbox.localToWorld(new THREE.Vector3(0, 1.25, .34)));
        world.register(mailbox, { name: 'A three-cent letter', kind: 'MAILBOX', description: 'A curved steel mailbox on a wooden post, a small red flag, and a letter from far away. The afternoon carrier will be along shortly.', status: 'Afternoon delivery route', followable: false }, [.9, 1.9, 1.3]);
    }
    for (const [x, z] of [[-20, 8], [20, -8]]) {
        box(statics, '#40534b', x, .198, z, 1.5, .012, .9);
        for (let a = -.6; a <= .6; a += .18) box(statics, '#9a9b85', x + a, .21, z, .055, .02, .85);
        world.smokeSources.push({ position: new THREE.Vector3(x, .4, z), kind: 'grate' });
    }
    // Hopscotch chalk marks beside the residential pavement.
    for (let k = 0; k < 7; k++) {
        const x = 25.1 - (k % 3 === 0 ? .28 : 0), z = 2 + k * .65;
        for (const dx of [-.27, .27]) box(statics, '#ede1bc', x + dx, .429, z, .025, .01, .58);
        for (const dz of [-.29, .29]) box(statics, '#ede1bc', x, .43, z + dz, .55, .01, .025);
        const chalk = text(statics, `${k + 1}`, x, .441, z, .33, .33, '#486146', '#d9c8a5', { size: 75, border: false }); chalk.rotation.x = -Math.PI / 2;
    }

    const cloudMat = new THREE.MeshStandardMaterial({ color: '#f9f2da', transparent: true, opacity: .48, depthWrite: false, roughness: 1 });
    for (let i = 0; i < 9; i++) {
        const cloud = new THREE.Group(); cloud.position.set(between(-90, 90), between(28, 43), layout.centerZ + between(-layout.depth * .6, layout.depth * .6)); dynamic.add(cloud);
        for (let k = 0; k < 5; k++) { const m = sphere(cloud, cloudMat, (k - 2) * 2.5, random(), random() * 2, between(2, 4), 1.1, 2.5); m.castShadow = false; m.receiveShadow = false; }
        world.clouds.push({ object: cloud, material: cloudMat, speed: between(.12, .35) });
    }
    if (layout.sites.length) {
        world.districtBounds = [];
        const recordBounds = (id, object) => {
            object.updateWorldMatrix(true, true);
            const bounds = new THREE.Box3().setFromObject(object);
            world.districtBounds.push({ id, minX: bounds.min.x, maxX: bounds.max.x, minZ: bounds.min.z, maxZ: bounds.max.z });
        };
        const sites = new Map(layout.sites.map(site => [site.id, site]));
        const frontage = (id, doorOffset, w, h, d, color, name, description, kind) => {
            const { x, z, facingX, facingZ } = sites.get(id);
            const leaf = doorOffset + doorLeafOffset;
            return building(x - facingX * leaf, z - (facingX ? 0 : facingZ * leaf), w, h, d,
                facingX ? facingX * Math.PI / 2 : facingZ < 0 ? Math.PI : 0, color, name, description, kind, id);
        };
        const playLayout = layout.playground;
        const school = frontage('school', 4.92, 13, 5.1, 9.5, '#a35f4d', 'Kamila Elementary School',
            'Sunlight falls across the desks of the summer class. At ten the children head to Iza’s Playground for recess.', 'SCHOOL');
        pitchedRoof(school, 13, 10.5, 5.1, '#526c62', .22);
        door(school, 0, 4.92, '#526b5d');
        classroomWindows(world.envelopes.get(school));
        // Wall brackets support the canopy above both files of pupils.
        for (const x of [-1.08, 1.08])
            beam(school, '#e5d7b7', [x, 2.54, 4.73], [x, 3.44, 5.8], .1);
        box(school, '#e5d7b7', 0, 3.55, 5.3, 3.12, .25, 1.4);
        box(school, '#825244', 0, 4.25, 5.22, 10.5, 1.11, .14);
        text(school, 'KAMILA ELEMENTARY SCHOOL', 0, 4.25, 5.3, 10.5, 1.11, '#f2dfb5', '#825244', { serif: true });
        box(school, '#eadcbb', 0, 6.43, 0, 2.46, .47, 2.46);
        for (const x of [-.94, .94]) for (const z of [-.94, .94])
            box(school, '#eadcbb', x, 7.47, z, .208, 1.7, .208);
        beam(school, '#644335', [-1, 8.04, 0], [1, 8.04, 0], .09);
        cylinder(school, '#9c743d', 0, 7.83, 0, .071, .38);
        sphere(school, '#d7a754', 0, 7.43, 0, .418, .441, .418);
        cylinder(school, '#e4b76b', 0, 7.14, 0, .51, .14);
        sphere(school, '#9c743d', 0, 6.99, 0, .121);
        pitchedRoof(school, 2.53, 2.01, 8.3, '#536b5e', .59);
        cylinder(school, '#d8be82', 0, 9.47, 0, .035, .85);
        sphere(school, '#d8be82', 0, 9.9, 0, .1);
        chimney(school, 5, 6.58, -2);
        recordBounds('school', school);

        const market = frontage('market', 5.18, 13, 7.6, 10, '#b57754', 'Parker’s Fresh Market',
            'Peaches, cold lemonade and paper-wrapped lunches. Hungry neighbors who see the open store can interrupt an errand, come inside and eat.', 'MARKET');
        roofProps(market, 13, 10, 7.6);
        door(market, 0, 5.18, '#6b8065');
        marketWindows(world.envelopes.get(market));
        awning(market, 13.2, 5.22, 3.7, '#597e65', .5);
        text(market, 'PARKER’S FRESH MARKET', 0, 4.33, 5.46, 12.5, .82, '#f4dfb4', '#446954', { serif: true });
        for (const stall of playLayout.marketCrates) {
            const x = stall.x - market.position.x, z = stall.z - market.position.z;
            crate(market, x, .1, z);
            for (let k = 0; k < 8; k++) sphere(market, k % 2 ? '#de9e56' : '#a86148', x + (k % 4 - 1.5) * .18, 1, z + Math.floor(k / 4) * .2, .13);
        }
        recordBounds('market', market);
        for (const [id, name, label, color, kind, description] of [
            ['library', 'Carnegie Reading Room', 'LIBRARY', '#cbad80', 'LIBRARY', 'The librarian keeps a shelf of stories for the summer school.'],
            ['cooperative', 'Sunrise Farmers’ Cooperative', 'SUNRISE CO-OP', '#ba7652', 'MARKET', 'Local growers bring apples, bread and lunch baskets before sunrise.']
        ]) {
            const p = frontage(id, 4.18, 4, 7.4, 8, color, name, description, kind);
            pitchedRoof(p, 4.2, 8.5, 7.4, '#5e7463', .28); door(p, 0, 4.18);
            for (const x of [-1.2, 1.2]) window(p, x, 5.6, 4.13, .85, 1.6);
            text(p, label, 0, 4.04, 4.31, 3.7, .68, '#f1ddb0', '#58735c', { serif: true });
        }

        // The preserved hall stand is on the sidewalk; all play equipment sits behind it.
        const playgroundSite = sites.get('hall');
        const playground = new THREE.Group();
        playground.position.set(playgroundSite.x, .43, playgroundSite.z + 4.25); statics.add(playground);
        rounded(playground, '#b7bd8c', 0, .03, .1, 3.9, .06, 7.2);
        const signZ = playLayout.gatePosts[0].z - playground.position.z;
        for (const post of playLayout.gatePosts) {
            const x = post.x - playground.position.x;
            beam(playground, '#4d756a', [x, .1, signZ], [x, 3.76, signZ], post.halfWidth);
        }
        box(playground, '#4d756a', 0, 3.31, signZ, 3.7, .92, .13);
        const playgroundSign = text(playground, 'IZA’S\nPLAYGROUND', 0, 3.31, signZ + .07, 3.7, .92, '#f7e7c2', '#4d756a', { serif: true });
        backOfSign(playgroundSign, signZ - .07);

        const swingX = -.95, swingZ = -.7;
        for (const support of playLayout.swingSupports) {
            const x = support.x - playground.position.x, spread = support.halfDepth - support.halfWidth;
            for (const z of [swingZ - spread, swingZ + spread])
                beam(playground, '#6d8171', [x, .1, z], [x, 2.45, swingZ], support.halfWidth);
        }
        beam(playground, '#b86b51', [swingX - .74, 2.45, swingZ], [swingX + .74, 2.45, swingZ], .07);
        // Move both ropes and the plank about the same bearing as the rider.
        const swing = new THREE.Group();
        swing.position.set(swingX, 2.45, swingZ); playground.add(swing);
        for (const x of [-.34, .34]) {
            beam(swing, '#c6b796', [x, 0, 0], [x, -1.67, 0], .019);
            cylinder(swing, '#475f54', x, -.04, 0, .056, .1, Math.PI / 2);
        }
        rounded(swing, '#8e6849', 0, -1.67, 0, .83, .11, .33);
        world.swing = swing;
        world.playground = {
            bearing: playground.position.clone().add(swing.position),
            drop: 1.67 - .11 / 2,
            ground: playground.position.y + .06,
            sand: playground.position.y + .33
        };
        world.animated.push({ type: 'swing', object: swing });

        const slideX = 1.05, bottom = -1.6, top = -.4, exit = .95;
        for (const rail of playLayout.slideRails) {
            const x = rail.x - playground.position.x;
            beam(playground, '#a7634e', [x, .1, bottom], [x, 1.9, top], .045);
            beam(playground, '#a7634e', [x, .1, .35], [x, 1.9, top], .045);
            beam(playground, '#d6a957', [x, 2, top], [x, .38, exit], rail.halfWidth);
            beam(playground, '#d6a957', [x, 1.9, top], [x, 2.25, top], .04);
            sphere(playground, '#a7634e', x, 2.25, top, .055);
        }
        for (let step = 1; step <= 5; step++) {
            const z = THREE.MathUtils.lerp(bottom, top, step / 5);
            box(playground, '#d7bc84', slideX, .1 + step * .36, z, .86, .06, .16);
        }
        const chute = box(playground, '#dbb764', slideX, 1.09, (top + exit) / 2, .84, .09, Math.hypot(1.62, exit - top));
        chute.rotation.x = Math.atan2(1.62, exit - top);
        world.playground.chute = {
            top: playground.position.y + 1.9, bottom: playground.position.y + .28,
            slope: chute.rotation.x
        };
        // A low step along the open front leads to both digging places.
        rounded(playground, '#d3b58a', 0, .07, 2.65, 3.35, .14, 1.5);
        for (const x of [-1.6, 1.6]) box(playground, '#d3b58a', x, .21, 2.65, .15, .3, 1.5);
        box(playground, '#d3b58a', 0, .21, 3.325, 3.05, .3, .15);
        rounded(playground, '#eed6a4', 0, .23, 2.65, 3.05, .2, 1.2);
        cylinder(playground, '#b3563e', -1.26, .47, 2.76, .14, .27);
        cylinder(playground, '#ecc681', -1.26, .6, 2.76, .122, .02);
        for (const x of [-.2, .2]) cylinder(playground, '#dfba80', x, .43, 3, .14, .22);
        world.playground.piles = [-.7, .7].map(x => {
            const mound = new THREE.Group();
            mound.position.copy(playground.position).add(new THREE.Vector3(x + .15, .33, 2.84));
            sphere(mound, '#d5a963', 0, 0, 0, .28, .15, .26);
            cylinder(mound, '#e0ba75', 0, .15, 0, .17, .24);
            for (const dx of [-.09, .09]) box(mound, '#e0ba75', dx, .3, 0, .075, .07, .09);
            mound.visible = false;
            world.dynamic.add(mound);
            return mound;
        });
        recordBounds('playground', playground);
        // A separate patch east of the equipment keeps the gate and memorial walk clear.
        const yard = new THREE.Group();
        const yardX = 7.65, yardZ = 73.85;
        yard.position.set(yardX - playground.position.x, 0, yardZ - playground.position.z);
        playground.add(yard);
        const lawn = playLayout.lawn;
        rounded(yard, '#93ab69', (lawn.minX + lawn.maxX) / 2 - yardX, .01, (lawn.minZ + lawn.maxZ) / 2 - yardZ,
            lawn.maxX - lawn.minX, .02, lawn.maxZ - lawn.minZ);
        const slate = '#7d8176';
        rounded(yard, slate, 0, .026, 2.43, 1.55, .025, 4.65);
        const chalk = canvasTexture(320, 960, ctx => {
            ctx.fillStyle = slate;
            ctx.fillRect(0, 0, 320, 960);
            ctx.translate(160, 480);
            ctx.rotate(Math.PI);
            ctx.font = 'bold 76px Georgia';
            ctx.textBaseline = 'middle';
            ctx.textAlign = 'center';
            ctx.lineWidth = 6;
            ctx.strokeStyle = '#fff2ce';
            for (let row = 1, number = 1; row <= 8; row++) {
                const split = row === 3 || row === 6;
                const y = (4.5 - row) * .54 * 960 / 4.65;
                ctx.fillStyle = split ? '#ffe199' : '#fff5dc';
                for (const x of split ? [-64, 64] : [0]) {
                    ctx.strokeRect(x - 64, y - 56, 128, 112);
                    ctx.fillText(String(number++), x, y + 4);
                }
            }
        });
        chalk.anisotropy = 8;
        mesh(yard, 'plane', new THREE.MeshStandardMaterial({ map: chalk }), 0, .045, 2.43, 1.55, 4.65).rotation.x = -Math.PI / 2;
        for (const mark of playLayout.catchX) {
            const x = mark - yardX, z = playLayout.catchZ - yardZ;
            cylinder(yard, '#b9b377', x, .024, z, .61, .014);
            box(yard, '#ecd9b2', x, .035, z, .16, .012, .52);
        }
        const rail = playLayout.fence, railX = rail.x - yardX, railZ = rail.z - yardZ;
        for (const fraction of [-1, -1 / 3, 1 / 3, 1]) {
            const x = railX + fraction * (rail.halfWidth - rail.halfDepth);
            box(yard, '#dbbd90', x, .41, railZ, 2 * rail.halfDepth, .8, 2 * rail.halfDepth);
        }
        for (const height of [.27, .65]) box(yard, '#ebcea0', railX, height, railZ, 2 * rail.halfWidth, .09, .06);
        recordBounds('play-yard', yard);
        world.register(playground, { id: 'hall', name: 'Iza’s Playground', kind: 'PLAYGROUND',
            description: 'After school, children take turns on the swing and slide, dig in the sandbox and meet on the grass for catch and hopscotch.',
            status: 'Open air · All neighbors welcome', followable: false });

        for (let row = 0; row < 3; row++) for (let side = 0; side < 2; side++) {
            const site = sites.get(`home-${3 + row * 2 + side}`);
            const { id, width, depth } = site, height = 16.4, front = depth / 2;
            const p = frontage(id, front + .15, width, height, depth,
                ['#af6d53', '#bd8a67', '#985f4e'][row], `${side ? 'Elm' : 'Maple'} Court · ${row + 1}`,
                'Forty-eight apartments share two balconies overlooking the street. Each window belongs to a neighbor. A warm light means someone is home and awake.',
                'APARTMENTS');
            roofProps(p, width, depth, height); door(p, 0, front + .15, '#536e60', entryGlass);
            // Mount the name on the rail where it stays visible from above.
            box(p, '#ac8152', 0, 4.34, front + 1.76, 3.83, .69, .09);
            const name = text(p, `${side ? 'ELM' : 'MAPLE'} COURT · ${row + 1}`, 0, 4.34, front + 1.82, 3.73, .59,
                '#ffedc5', '#355c51', { serif: true, glow: true });
            name.material.emissiveIntensity = .25;
            for (let i = 0; i < 4; i++)
                box(p, '#c7b795', 0, -.205, front + .7 + i * .565, 1.88, .36, .54);
            housing.court(p, site, (row === 2 ? -1 : 1) * site.facingX, row === 0);
            // Recess the boxes so a walker stepping aside for a car stays clear.
            for (const s of [-1, 1]) flowerBox(p, s * (width / 2 - .94), .5, front + .14, 1.45);
            housing.dryingGreen(p, width, depth, fence);
        }
        // The visit point stays on the pavement, facing the memorial across the grass.
        const memorial = playLayout.memorial, edgeZ = layout.roadZ.at(-1);
        const garden = new THREE.Group(); garden.position.set(memorial.x, .43, memorial.z); statics.add(garden);
        const width = 2 * memorial.halfWidth, depth = 2 * memorial.halfDepth;
        rounded(garden, '#d8cba9', 0, .06, 0, width, .13, depth);
        // Keep the roses on the plinth, clear of both sidewalks.
        for (const side of [-1, 1]) for (let i = 0; i < 4; i++) for (const z of [-.18, 0, .18]) {
            const x = side * (.93 + i * .2);
            sphere(garden, '#547746', x, .26, z, .135, .17, .135);
            sphere(garden, choose(['#b65252', '#cd675e', '#e9a2a4']), x, between(.38, .46), z, between(.07, .1));
        }
        lights.stone = litPaint('#c8b28b', '#ffcd8c');
        rounded(garden, lights.stone, 0, .7, 0, 1.6, 1.4, .56);
        const plaque = text(garden, '1941 – 1945', 0, .85, -.29, 1.4, .52, '#6f6853', '#d4c29c', { serif: true });
        plaque.rotation.y = Math.PI;
        // Recess the uplights in the base so the path stays clear.
        lights.plaque = plaque.material;
        lights.plaque.emissive.set('#ffdc99');
        lights.plaque.emissiveMap = lights.plaque.map;
        lights.uplights = litPaint('#f2d899', '#ffd080');
        for (const x of [-.39, .39]) {
            box(garden, '#4e604f', x, .15, -.305, .26, .06, .07);
            box(garden, lights.uplights, x, .19, -.305, .18, .035, .06);
        }
        recordBounds('memorial', garden);
        world.register(garden, { id: 'memorial', name: 'Victory Rose Garden', kind: 'GARDEN', description: 'A pocket garden by the school honors neighbors who did not return.', status: 'A place for reflection' }, [width, 1.4, depth]);
        for (const side of [-1, 1]) {
            tree(statics, side * 52, edgeZ + 7, between(4, 6));
        }
        for (const x of [-41.15, 41.15]) {
            const z = 59.4;
            cylinder(statics, '#91714d', x, 4.6, z, .14, 8.4); box(statics, '#b4976c', x, 8.7, z, 2.4, .17, .2);
            cylinder(statics, '#c7cdb3', x, 8.95, z, .09, .35);
            const curve = new THREE.QuadraticBezierCurve3(new THREE.Vector3(x, 9, z), new THREE.Vector3(x, 7, z + 6), new THREE.Vector3(x, 9, z + 12));
            statics.add(new THREE.Mesh(new THREE.TubeGeometry(curve, 16, .017, 3, false), material('#414f43')));
        }
        for (const x of [-40.7, -12, 12, 40.7])
            tree(statics, x, edgeZ + (Math.abs(x) === 12 ? 11.1 : 7), between(4, 5.5));
        buildNightBlock(world, sites, { fence, flowerBed, crate, door, brick, glassFor, doorLeafOffset });
        if (outerX) buildOutskirts(world, { turf, brick, bench, flowerBed, door });
        // Continue the brass-edged base through the hills. Each tunnel is
        // deeper than a truck so a complete vehicle can enter out of sight.
        for (const { x, z } of layout.visitorGates ?? []) {
            const gate = new THREE.Group();
            gate.position.set(x, 0, z);
            gate.rotation.y = x > 0 ? -Math.PI / 2 : Math.PI / 2;
            statics.add(gate);
            rounded(gate, '#284e44', 0, -3.1, 4.7, 17.1, 5.8, 19);
            rounded(gate, '#af9c74', 0, -.55, 4.7, 17.15, .5, 19);
            box(gate, turf, 0, .001, 4.45, 16.65, .14, 18.6);
            box(gate, '#263735', 0, 2.5, -3.63, 8.5, 5.1, .46);
            box(gate, '#535e54', 0, 4.66, 2, 10.7, 1.18, 12);
            for (const s of [-1, 1]) {
                box(gate, '#606e62', s * 4.68, 2.11, 2, 1.89, 4.14, 12);
                sphere(gate, '#78975e', s * 5.65, .1, 2, 2.57, 5.6, 6.62);
                for (let k = 0; k < 6; k++)
                    box(gate, k % 2 ? '#a2967e' : '#b0a287', s * 4.41, .52 + k * .65, 8.12, 1.51, .605, .49);
                sphere(gate, '#799864', s * 4, 4.85, -.7, 3.36, 1.48, 3.48);
                sphere(gate, '#618456', s * 4.75, 4.95, 5.67, 1.55, 1.03, 1.68);
                lamp(x - Math.sign(x) * 11.5, z + s * 5.3);
            }
            sphere(gate, '#83a068', 0, 4.93, 1.83, 7.42, 1.5, 5.87);
            box(gate, '#c2b596', 0, 4.25, 8.12, 10.7, .55, .54);
            text(gate, 'MAPLEWOOD', 0, 4.94, 8.22, 6.35, 1.12, '#f4e6b9', '#305548', { serif: true });
            const sign = new THREE.Group();
            sign.position.set(5.88, 2.32, 10.66);
            sign.rotation.y = -.23;
            gate.add(sign);
            box(sign, '#786144', 0, -1.4, 0, .14, 1.78, .15);
            box(sign, '#79624c', 0, 0, 0, 3.41, 1.42, .09);
            text(sign, 'WELCOME TO\nMAPLEWOOD', 0, 0, -.055, 3.38, 1.39, '#f6eac6', '#3a634c', { serif: true }).rotation.y = Math.PI;
            text(sign, 'COME AGAIN', 0, 0, .055, 3.38, 1.39, '#f6eac6', '#3a634c', { serif: true });
            tree(statics, x, z - 5.7, 8.37);
            tree(statics, x - Math.sign(x) * 3.7, z + 6.2, 7.8);
        }
        housing.garden(layout.garden, { tree, flowerBed, bench, rounded });
    }
    // Fade with the same daylight curve as the street lamps. Only material
    // values change, so moving the clock never rebuilds a mesh or light.
    world.updateLandmarkLighting = night => {
        lights.platform.opacity = .7 * night;
        lights.platform.visible = night > 0;
        lights.water.emissiveIntensity = .42 * night;
        lights.jets.emissiveIntensity = .56 * night;
        lights.dial.emissiveIntensity = 1.3 * night;
        lights.brick.emissiveIntensity = .95 * night;
        lights.cornice.emissiveIntensity = .34 * night;
        lights.roof.emissiveIntensity = .12 * night;
        lights.finial.emissiveIntensity = .66 * night;
        lights.stage.emissiveIntensity = .17 * night;
        lights.bulbs.emissiveIntensity = 2.2 * night;
        if (lights.plaque) {
            lights.stone.emissiveIntensity = .17 * night;
            lights.plaque.emissiveIntensity = .73 * night;
            lights.uplights.emissiveIntensity = 1.45 * night;
        }
    };
    world.finishStatics = () => {
        for (const envelope of world.envelopes.values()) {
            if (envelope.cutaway || envelope.glass) continue;
            const { p, w, h, d, bottom, centerZ, openings } = envelope;
            const top = bottom + h, openingTop = 3.15;
            const sorted = openings.slice().sort((a, b) => a - b);
            if (!sorted.length) box(p, envelope.material, 0, bottom + h / 2, centerZ + d / 2 - .15, w, h, .3);
            else {
                box(p, envelope.material, 0, (openingTop + top) / 2, centerZ + d / 2 - .15, w, top - openingTop, .3);
                let cursor = -w / 2;
                for (const x of [...sorted, w / 2 + .76]) {
                    const end = Math.min(w / 2, x - .76);
                    if (end > cursor) {
                        box(p, envelope.material, (cursor + end) / 2, (bottom + openingTop) / 2, centerZ + d / 2 - .15, end - cursor, openingTop - bottom, .3);
                        box(p, '#d3b995', (cursor + end) / 2, .35, centerZ + d / 2 + .02, end - cursor, .7, .16);
                    }
                    cursor = x + .76;
                }
                for (const x of sorted) {
                    rounded(p, '#786349', x, .7, centerZ - d / 2 + 1.2, 1.1, 1.1, .6);
                    box(p, '#b9a37a', x, 1.28, centerZ - d / 2 + 1.2, 1.3, .13, .75);
                }
            }
        }
        const interiorOwners = prepareInteriors(world, scene);
        for (const animation of world.animated) {
            if (animation.type === 'neon') continue;
            let parent = animation.object.parent;
            while (parent && parent !== statics) parent = parent.parent;
            if (parent === statics) dynamic.attach(animation.object);
        }
        statics.updateMatrixWorld(true);
        // Pigment is an instance attribute. Keep the shared batches local so a
        // close-up can discard buildings outside the camera. Signs, lit glass
        // and weather-sensitive pavement still use their original materials.
        const paint = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: .78 });
        const batches = new Map();
        statics.traverse(object => {
            if (!object.isMesh || Array.isArray(object.material)) return;
            const { geometry, material, castShadow } = object;
            const colored = plainPaint.has(material) && material !== world.roadMaterial;
            const pos = object.matrixWorld.elements;
            const group = colored ? Math.floor((pos[12] + 54) / 36) + '/' + Math.floor((pos[14] + 60) / 40) : material.id;
            const key = geometry.id + ':' + group + ':' + castShadow;
            if (!batches.has(key)) batches.set(key, []);
            batches.get(key).push(object);
        });
        const merged = new THREE.Group();
        for (const objects of batches.values()) {
            const first = objects[0];
            const colored = objects.some(o => o.material !== first.material);
            const instance = new THREE.InstancedMesh(first.geometry, colored ? paint : first.material, objects.length);
            objects.forEach((object, i) => {
                instance.setMatrixAt(i, object.matrixWorld);
                interiorOwners.get(object)?.parts.push({ instance, index: i, original: object.matrixWorld });
                if (colored) instance.setColorAt(i, object.material.color);
            });
            instance.castShadow = first.castShadow;
            instance.receiveShadow = true;
            instance.computeBoundingSphere();
            merged.add(instance);
        }
        scene.remove(statics); scene.add(merged); world.staticBatches = merged; world.drawBatches = batches.size;
        world.landmarkOverlays = merged.children.filter(batch => batch.material === lights.platform);
    };
    world.helpers = { window, bench, crate, tree, flowerBed };
    return world;
}
