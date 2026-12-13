import * as THREE from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';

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
export function material(color, options = {}) {
    const key = color + JSON.stringify(options);
    if (!materials.has(key)) materials.set(key, new THREE.MeshStandardMaterial({ color, roughness: 0.78, ...options }));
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
function canvasTexture(width, height, paint) {
    const canvas = document.createElement('canvas'); canvas.width = width; canvas.height = height;
    paint(canvas.getContext('2d'), width, height); const texture = new THREE.CanvasTexture(canvas); texture.colorSpace = THREE.SRGBColorSpace; return texture;
}
export function text(parent, words, x, y, z, width, height, foreground = '#f9e7bb', background = '#355c51', options = {}) {
    const texture = canvasTexture(512, 128, (ctx, w, h) => {
        ctx.fillStyle = background; ctx.fillRect(0, 0, w, h);
        if (options.border !== false) { ctx.strokeStyle = foreground; ctx.lineWidth = 3; ctx.strokeRect(9, 9, w - 18, h - 18); }
        ctx.fillStyle = foreground; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
        ctx.font = `${options.italic ? 'italic' : 'bold'} ${options.size || 52}px ${options.serif ? 'Georgia' : 'Arial'}`;
        ctx.fillText(words, w / 2, h / 2 + 2, w - 35);
    });
    const mat = new THREE.MeshStandardMaterial({ map: texture, roughness: .75, emissive: options.glow ? foreground : '#000000', emissiveMap: options.glow ? texture : null, emissiveIntensity: options.glow ? .7 : 0 });
    return mesh(parent, 'plane', mat, x, y, z, width, height, 1);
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

export function createWorld(scene, layout) {
    seed = 1946;
    const statics = new THREE.Group(), dynamic = new THREE.Group(); scene.add(statics, dynamic);
    const world = { statics, dynamic, layout, apartments: new Map(), selectable: [], storiesById: new Map(), animated: [], windows: [], lamps: [], smokeSources: [], trees: [], flowers: [], doors: [], water: [], clouds: [], birds: [], buildings: [], mailboxes: [], envelopes: new Map(), pickables: [], roadMaterial: material(palette.asphalt), drawBatches: 0 };
    world.register = (object, info, size = null) => {
        const id = info.id || `place-${world.selectable.length}`;
        const record = { ...info, id, object }; world.selectable.push(record);
        if (!world.storiesById.has(id)) world.storiesById.set(id, record);
        if (size) {
            const proxy = box(dynamic, new THREE.MeshBasicMaterial({ transparent: true, opacity: 0, depthWrite: false, colorWrite: false }), 0, size[1] / 2, 0, ...size);
            object.updateWorldMatrix(true, false); proxy.position.add(object.getWorldPosition(new THREE.Vector3())); proxy.quaternion.copy(object.getWorldQuaternion(new THREE.Quaternion()));
            proxy.userData.storyId = id; world.pickables.push(proxy);
            proxy.layers.set(1); proxy.castShadow = false; proxy.receiveShadow = false;
        } else { object.traverse(child => { if (child.isMesh) { child.userData.storyId = id; world.pickables.push(child); } }); }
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
    // A slim brass model-maker's plaque is part of the miniature, not an overlay.
    const plaque = text(statics, 'MAPLEWOOD • EST. 1872', 9, -2.5, layout.centerZ + layout.depth / 2 + .08, 23, 1.65, '#e6c88d', '#284b40', { serif: true, size: 43 });
    plaque.castShadow = false;

    function road(x, z, w, d) {
        box(statics, world.roadMaterial, x, .22, z, w, .32, d);
        const intervals = (length, junctions) => {
            const segments = []; let start = -length / 2;
            for (const junction of junctions) { if (junction - 3.6 > start) segments.push([start, junction - 3.6]); start = junction + 3.6; }
            if (start < length / 2) segments.push([start, length / 2]);
            return segments;
        };
        if (w > d) {
            for (const side of [-1, 1]) {
                for (const [a, b] of intervals(w, layout.roadX)) {
                    box(statics, palette.walk, x + (a + b) / 2, .24, z + side * (d / 2 + 1.1), b - a, .35, 2.2);
                    box(statics, '#f4dfb8', x + (a + b) / 2, .25, z + side * (d / 2 + .09), b - a, .32, .18);
                    for (let k = a; k < b; k += 2.4) box(statics, '#b9ad91', x + k, .426, z + side * (d / 2 + 1.1), .025, .006, 2.1);
                }
            }
            for (let a = -w / 2 + 1; a < w / 2; a += 4) box(statics, '#dbce9a', x + a, .389, z, 1.7, .012, .12);
        } else {
            for (const side of [-1, 1]) {
                for (const [a, b] of intervals(d, layout.roadZ.map(junction => junction - z))) {
                    box(statics, palette.walk, x + side * (w / 2 + 1.1), .24, z + (a + b) / 2, 2.2, .35, b - a);
                    box(statics, '#f4dfb8', x + side * (w / 2 + .09), .25, z + (a + b) / 2, .18, .32, b - a);
                    for (let k = a; k < b; k += 2.4) box(statics, '#b9ad91', x + side * (w / 2 + 1.1), .426, z + k, 2.1, .006, .025);
                }
            }
            for (let a = -d / 2 + 1; a < d / 2; a += 4) box(statics, '#dbce9a', x, .389, z + a, .12, .012, 1.7);
        }
    }
    for (const z of layout.roadZ) road(0, z, 101, 7);
    for (const x of layout.roadX) road(x, layout.centerZ, 7, layout.roadZ.at(-1) - layout.roadZ[0] + 7);
    for (const x of layout.roadX) for (const z of layout.roadZ) {
        box(statics, world.roadMaterial, x, .405, z, 7.05, .03, 11.5);
        box(statics, world.roadMaterial, x, .405, z, 11.5, .03, 7.05);
        for (const side of [-1, 1]) for (let i = -2.5; i < 3; i += .85) {
            box(statics, '#e6ddba', x + i, .431, z + side * 4.1, .45, .02, 1.4);
            box(statics, '#e6ddba', x + side * 4.1, .431, z + i, 1.4, .02, .45);
        }
    }

    const warmGlass = material('#8cafab', { metalness: .18, roughness: .2, emissive: '#f5b650', emissiveIntensity: .08 });
    world.windows.push(warmGlass);
    const lampGlass = material('#fce5a9', { emissive: '#ffd584', emissiveIntensity: .2, roughness: .25 });
    world.windows.push(lampGlass);
    function window(p, x, y, z, w = 1.45, h = 2, shutters = false) {
        box(p, palette.cream, x, y, z, w + .3, h + .28, .17);
        box(p, warmGlass, x, y, z + .105, w, h, .09);
        box(p, palette.cream, x, y, z + .17, .08, h, .07);
        box(p, palette.cream, x, y, z + .17, w, .07, .07);
        box(p, '#e6d4ad', x, y - h / 2 - .17, z + .12, w + .45, .15, .35);
        if (shutters) for (const s of [-1, 1]) {
            box(p, '#496b5e', x + s * (w / 2 + .38), y, z, .45, h, .13);
            for (let k = -h / 2 + .15; k < h / 2; k += .2) box(p, '#749382', x + s * (w / 2 + .38), y + k, z + .09, .4, .05, .07);
        }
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
    function awning(p, width, z, y, color) {
        const group = new THREE.Group(); group.position.set(0, y, z); p.add(group);
        for (let a = -width / 2; a < width / 2 - .1; a += .65) {
            const mat = Math.round((a + width / 2) / .65) % 2 ? palette.cream : color;
            const panel = box(group, mat, a + .325, -.15, .7, .66, .12, 1.8); panel.rotation.x = .2;
            box(group, mat, a + .325, -.49, 1.58, .66, .46, .09);
            sphere(group, mat, a + .325, -.71, 1.57, .325, .13, .045);
        }
        world.animated.push({ type: 'awning', object: group, phase: between(0, 6) });
        beam(p, '#585848', [-width / 2, y - 1, z + .1], [-width / 2, y - .3, z + 1.5], .035);
        beam(p, '#585848', [width / 2, y - 1, z + .1], [width / 2, y - .3, z + 1.5], .035);
    }
    const doorLeafOffset = .18;
    function door(p, x, z, color = palette.pine) {
        for (const side of [-1, 1]) box(p, '#dbcba7', x + side * .79, 1.6, z, .16, 3.2, .28);
        box(p, '#dbcba7', x, 3.22, z, 1.8, .18, .28);
        box(p, '#d2c09b', x, .04, z + .12, 1.5, .08, .4);
        const envelope = world.envelopes.get(p); if (envelope) envelope.openings.push(x);
        const pivot = new THREE.Group(); pivot.position.set(x - .68, 0, z + doorLeafOffset);
        const worldPos = p.localToWorld(pivot.position.clone());
        const worldQuat = p.getWorldQuaternion(new THREE.Quaternion());
        dynamic.add(pivot); pivot.position.copy(worldPos); pivot.quaternion.copy(worldQuat);
        const leaf = new THREE.Group(); pivot.add(leaf);
        box(leaf, color, .68, 1.45, 0, 1.35, 2.9, .13);
        box(leaf, warmGlass, .68, 1.7, .09, .96, 1.67, .05);
        cylinder(leaf, '#e3c785', 1.18, 1.4, .15, .055, .11, Math.PI / 2);
        world.doors.push({ pivot, leaf, phase: between(0, 20), baseRotation: worldQuat.clone(), position: p.localToWorld(new THREE.Vector3(x, 0, z + doorLeafOffset)) });
    }
    function pitchedRoof(p, width, depth, y, color, slope = .55, centerZ = 0) {
        if (centerZ) { const roofGroup = new THREE.Group(); roofGroup.position.z = centerZ; p.add(roofGroup); p = roofGroup; }
        const rise = width / 2 * slope;
        for (const side of [-1, 1]) {
            const roof = box(p, color, side * width / 4, y + rise / 2, 0, Math.hypot(width / 2, rise) + .6, .22, depth + 1);
            roof.rotation.z = side * -Math.atan(slope);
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
        p.updateWorldMatrix(true, false); world.smokeSources.push({ position: p.localToWorld(new THREE.Vector3(x, y + 1.3, z)), kind: 'chimney' });
    }
    function roofProps(p, w, d, h) {
        box(p, '#67746b', 0, h + .15, 0, w + .4, .32, d + .4);
        for (const z of [-d / 2, d / 2]) box(p, '#d8bf98', 0, h + .65, z, w + .6, .8, .38);
        for (const x of [-w / 2, w / 2]) box(p, '#d8bf98', x, h + .65, 0, .38, .8, d);
        rounded(p, '#7b8780', -w / 4, h + .65, -1, 1.6, 1.1, 1.4);
        cylinder(p, '#adb1a1', w / 4, h + .6, -1.3, .42, .8);
        const fan = new THREE.Group(); p.updateWorldMatrix(true, false); fan.position.copy(p.localToWorld(new THREE.Vector3(w / 4, h + 1.1, -1.3))); dynamic.add(fan);
        for (let a = 0; a < 4; a++) box(fan, '#c2c4ae', 0, 0, 0, .9, .08, .15, a * Math.PI / 2);
        world.animated.push({ type: 'fan', object: fan });
        chimney(p, w / 3, h + 1.3, -d / 3);
        beam(p, '#c6b994', [-w / 2 + .5, h + .2, -d / 2], [-w / 2 + .5, h + 3, -d / 2], .04);
        beam(p, '#c6b994', [-w / 2 - .3, h + 2.6, -d / 2], [-w / 2 + 1.3, h + 2.6, -d / 2], .035);
    }
    function shell(p, mat, w, h, d, bottom = 0, centerZ = 0) {
        const walls = [
            box(p, mat, -w / 2 + .15, bottom + h / 2, centerZ, .3, h, d),
            box(p, mat, w / 2 - .15, bottom + h / 2, centerZ, .3, h, d),
            box(p, mat, 0, bottom + h / 2, centerZ - d / 2 + .15, w, h, .3)
        ];
        box(p, '#c2af8e', 0, bottom + .035, centerZ, w - .3, .07, d - .3);
        box(p, '#a5aa92', 0, bottom + h - .05, centerZ, w - .3, .1, d - .3);
        world.envelopes.set(p, { p, material: mat, w, h, d, bottom, centerZ, openings: [], walls });
    }
    function building(x, z, w, h, d, rotation, color, name, description, kind = 'BUILDING', id = null) {
        const p = new THREE.Group(); p.position.set(x, .45, z); p.rotation.y = rotation; statics.add(p); p.updateWorldMatrix(true, false);
        shell(p, brick(color), w, h, d);
        for (const side of [-1, 1]) box(p, '#d3b995', side * w / 2, .35, 0, .22, .7, d + .2);
        box(p, '#d3b995', 0, .35, -d / 2, w + .25, .7, .22);
        for (const y of [3.5, h - .6]) box(p, palette.cream, 0, y, d / 2 + .13, w + .3, .26, .35);
        for (const side of [-1, 1]) for (let y = .5; y < h; y += .48) box(p, '#c49b7d', side * (w / 2 - .15), y, d / 2 + .06, .45, .27, .22);
        world.register(p, { id, name, description, kind, status: 'Open since 1924 · Main Street', followable: false }, [w, h + 2, d]);
        world.buildings.push({ x, z, w, h, d, object: p, name });
        return p;
    }
    function shop(x, z, name, subtitle, color, awningColor, rotation = 0, width = 9, height = 9) {
        const p = building(x, z, width, height, 8.5, rotation, color, name, subtitle);
        const front = 4.4;
        roofProps(p, width, 8.5, height);
        for (let i = -width / 2 + 1.6; i < width / 2; i += 2.6) {
            window(p, i, 6.3, front, 1.35, 2.3, false); flowerBox(p, i, 4.95, front + .2, 1.6);
        }
        window(p, -width / 4, 1.9, front, width / 3, 2.5);
        door(p, width / 3, front);
        text(p, name.toUpperCase(), 0, 4.1, front + .19, width - .6, .9, palette.cream, awningColor, { serif: true, size: 43 });
        awning(p, width - .35, front + .17, 3.3, awningColor);
        text(p, 'FAMILY OWNED  •  SINCE 1924', -width / 4, 1.5, front + .23, width / 3 - .3, .38, '#f4dfa8', '#66867b', { size: 33, border: false });
        for (let k = 0; k < 3; k++) box(p, choose(['#daae60', '#b5714e', '#f0d6a0']), -width / 4 - .75 + k * .75, .75, front + .23, .55, .65, .4);
        const sign = new THREE.Group(); sign.position.set(-width / 2 + .6, 2.8, front + 1.9); p.add(sign);
        box(sign, '#e2cfaa', 0, -1.65, 0, 1, 1.25, .1); text(sign, 'OPEN', 0, -1.65, .065, .8, .5, '#345d4c', '#e2cfaa', { size: 45, border: false });
        for (const s of [-1, 1]) beam(p, '#635440', [-width / 2 + .6 + s * .52, .05, front + 1.3], [-width / 2 + .6 + s * .52, 1.7, front + 2.2], .04);
        return p;
    }
    const barber = shop(-33.2, -10, 'Frank’s Barber', 'Frank returned from the Pacific last fall. A haircut is 35 cents; the conversation is always free.', '#a95e4c', '#436e71', Math.PI / 2, 9, 8.7);
    shop(-33.2, 0, 'Maplewood Pharmacy', 'A cherry phosphate at the soda counter, a prescription wrapped in brown paper. Dr. Ellis knows everyone by name.', '#ba8058', '#648169', Math.PI / 2, 9, 10.2);
    shop(-33.2, 10, 'Rose’s Bakery', 'Fresh peach pies cool in the window. Rose has been up since five, baking for the Saturday picnic.', '#b5634b', '#b54e46', Math.PI / 2, 9, 8.8);
    shop(-10, -32, 'Harris Hardware', 'Nails by the pound, seed packets, and advice on anything that needs mending. A new shipment arrives on the afternoon train.', '#995d46', '#b48645', 0, 9.2, 8.8);
    shop(0, -32, 'The Book Nook', 'Adventure stories and a quiet corner. The window still carries a handwritten WELCOME HOME for returning servicemen.', '#b98161', '#456f64', 0, 9.2, 10.4);
    shop(10, -32, 'Maplewood Post', 'Letters cross the country for three cents. Saturday’s delivery includes a postcard from a brother in California.', '#ad624c', '#6d8380', 0, 9.2, 8.8);
    shop(9, 32, 'Whitman’s General', 'Coffee, flour, penny candy, and a bulletin board full of town news. Everyone eventually stops at Whitman’s.', '#ad6f54', '#6c8560', 0, 12, 9);

    barber.updateWorldMatrix(true, false);
    const pole = new THREE.Group(); dynamic.add(pole); pole.position.copy(barber.localToWorld(new THREE.Vector3(-3.7, 2.8, 5))); pole.quaternion.copy(barber.getWorldQuaternion(new THREE.Quaternion()));
    const poleTexture = canvasTexture(128, 128, (ctx, w, h) => {
        ctx.fillStyle = '#f2e8ce'; ctx.fillRect(0, 0, w, h);
        for (let k = -3; k < 6; k++) { ctx.fillStyle = k % 2 ? '#bb483b' : '#4b7391'; ctx.beginPath(); ctx.moveTo(k * 45, 0); ctx.lineTo(k * 45 + 16, 0); ctx.lineTo(k * 45 + 144, h); ctx.lineTo(k * 45 + 128, h); ctx.fill(); }
    });
    const barberMat = new THREE.MeshStandardMaterial({ map: poleTexture, roughness: .32, metalness: .2 });
    const striped = cylinder(pole, barberMat, 0, 0, 0, .22, 1.6); world.animated.push({ type: 'pole', object: striped });
    for (const y of [-.87, .87]) sphere(pole, '#d8dbca', 0, y, 0, .29, .17, .29);

    // Bijou's ornate frontage has a curved canopy, bulbs and a period-correct bill.
    const theater = building(-33, 32, 16, 12.8, 10, 0, '#bc8e6b', 'The Bijou Theatre', 'Tonight: the Marx Brothers in A Night in Casablanca, released this very summer. Balcony 35¢. Matinee 20¢.');
    roofProps(theater, 16, 10, 12.8);
    for (const x of [-6.5, 6.5]) {
        box(theater, '#e4c9a0', x, 6.4, 5.25, 1, 12.8, .6);
        for (let y = 2; y < 12; y += 1.7) box(theater, '#cbad7e', x, y, 5.63, 1.3, .25, .3);
    }
    for (const x of [-3.5, 0, 3.5]) door(theater, x, 5.16, '#975240');
    rounded(theater, '#e2c487', 0, 4.6, 6.2, 14.3, 1.3, 3);
    rounded(theater, '#7d4940', 0, 5.37, 6.2, 14.6, .25, 3.3);
    const marquee = text(theater, 'A NIGHT IN CASABLANCA', 0, 4.72, 7.75, 12.5, .6, '#72473b', '#f5dfac', { size: 39 });
    text(theater, 'THE MARX BROTHERS  •  COOL INSIDE', 0, 4.12, 7.76, 12.5, .4, '#72473b', '#f5dfac', { size: 32, border: false });
    const neon = text(theater, 'B I J O U', 0, 10.4, 5.65, 9.5, 2.15, '#f7be79', '#9b5145', { glow: true, serif: true, size: 72 });
    world.animated.push({ type: 'neon', object: neon, material: neon.material });
    for (let x = -6.5; x <= 6.5; x += .55) sphere(theater, lampGlass, x, 5.18, 7.8, .085);
    for (const x of [-6.5, 6.5]) text(theater, 'BIJOU', x, 2.25, 5.45, 1.1, 2.1, '#f2d695', '#9b5346', { size: 56, serif: true });
    for (let x = -5.5; x < 6; x += 1.6) box(theater, '#b37852', x, 7.6, 5.35, .35, 2.3, .3);

    const diner = building(-7, 32, 16.5, 4.8, 9, 0, '#c7b998', 'Zofia’s Diner', 'A nickel jukebox plays softly while Zofia pours another coffee. The blue-plate special is meatloaf, potatoes, and peach cobbler.');
    const dinerMetal = material('#c3ccc1', { metalness: .65, roughness: .3 }), dinerShell = world.envelopes.get(diner);
    dinerShell.material = dinerMetal; dinerShell.walls.forEach(wall => { wall.material = dinerMetal; });
    for (const y of [.7, 1.05, 1.4, 4.1]) {
        if (y < 3.2) { box(diner, '#5e8b88', -1.45, y, 4.72, 14.15, .13, .14); box(diner, '#5e8b88', 7.95, y, 4.72, 1.15, .13, .14); }
        else box(diner, '#5e8b88', 0, y, 4.72, 17.05, .13, .14);
    }
    for (let x = -6.5; x < 7; x += 2.35) if (Math.abs(x - 6.5) > 2) window(diner, x, 2.75, 4.75, 1.85, 1.7);
    door(diner, 6.5, 4.8, '#467773');
    rounded(diner, '#4f7972', 0, 5, 0, 17.8, .55, 10);
    const dinerSign = text(diner, 'ZOFIA’S DINER', -1, 6.2, 3.7, 11.5, 1.5, '#ffe2a6', '#c55545', { glow: true, italic: true, serif: true, size: 63 });
    world.animated.push({ type: 'neon', object: dinerSign, material: dinerSign.material });
    for (const x of [-5, 5]) cylinder(diner, '#d4c59e', x, 5.7, 3.5, .05, 1.9);
    for (let x = -5; x < 4; x += 3) { cylinder(statics, '#b7a07a', x - 7, .8, 39, .07, 1); cylinder(statics, palette.cream, x - 7, 1.35, 39, .8, .12); for (const z of [38.1, 39.9]) bench(statics, x - 7, z, z < 39 ? 0 : Math.PI, 1.4); }

    const gas = new THREE.Group(); gas.position.set(33, .45, 31); statics.add(gas); gas.updateWorldMatrix(true, false);
    shell(gas, material('#e8d8b4'), 14, 4.2, 8, 0, -2.5);
    pitchedRoof(gas, 14.6, 8.3, 4.2, '#a95e48', .27, -2.5);
    window(gas, -4.3, 2, 1.6, 2.6, 2.2); door(gas, 0, 1.7, '#ae5341');
    box(gas, '#687970', 4, 1.8, 1.55, 4, 3.4, .16);
    for (let y = .4; y < 3.6; y += .35) box(gas, '#a7b4a3', 4, y, 1.68, 4, .055, .05);
    text(gas, 'MILLER’S SERVICE', 0, 3.7, 1.78, 12, .7, '#e8ddae', '#ae5341', { size: 46, serif: true });
    box(statics, '#c4bf9f', 33, .17, 36, 18, .18, 11);
    for (const x of [-3.2, 3.2]) fuelPump(gas, x, 5);
    cylinder(gas, '#b9b8a0', -7, 4.5, 4, .09, 8.5);
    const gasSign = cylinder(gas, '#c65b43', -7, 8.8, 4, 1.65, .2, Math.PI / 2); gasSign.rotation.x = Math.PI / 2; gasSign.rotation.z = 0;
    text(gas, 'GAS', -7, 8.85, 4.15, 2.7, 1.15, '#f4d9a0', '#b95541', { border: false, size: 67 });
    text(gas, '18¢', -7, 7.1, 4.1, 1.9, .8, '#3c604e', '#e9d6a5', { size: 63 });
    for (let k = 0; k < 3; k++) { const tire = mesh(gas, 'torus', '#343d37', 6.6, .35 + k * .3, 3, .45, .45, .45); tire.rotation.x = Math.PI / 2; }
    world.register(gas, { name: 'Miller’s Service Station', kind: 'BUILDING', description: 'Eighteen cents a gallon, a clean windshield, and a patient mechanic. Ed Miller keeps Maplewood moving.', status: 'Full service · Gasoline 18¢', followable: false }, [16, 9, 14]);

    function fuelPump(p, x, z) {
        cylinder(p, '#ad5a43', x, .6, z, .5, .4); rounded(p, '#b65442', x, 1.4, z, .85, 1.5, .8);
        rounded(p, '#eee0b9', x, 2.55, z, 1.1, 1.25, .95);
        text(p, 'GALLONS', x, 2.75, z + .5, .8, .28, '#324f44', '#eee1bc', { size: 34, border: false });
        text(p, '00.00', x, 2.34, z + .51, .76, .32, '#eee1bc', '#364d43', { size: 48, border: false });
        sphere(p, lampGlass, x, 3.5, z, .42); text(p, 'GAS', x, 3.5, z + .42, .52, .24, '#a95540', '#f0e0b9', { size: 41, border: false });
        const hose = new THREE.CatmullRomCurve3([new THREE.Vector3(x + .55, 2.65, z), new THREE.Vector3(x + 1, 1.5, z), new THREE.Vector3(x + .95, .45, z), new THREE.Vector3(x + .5, .9, z)]);
        const tube = new THREE.Mesh(new THREE.TubeGeometry(hose, 12, .05, 5, false), material('#303b32')); p.add(tube);
    }

    function house(x, z, color, rotation, family) {
        const p = new THREE.Group(); p.position.set(x, .45, z); p.rotation.y = rotation; statics.add(p); p.updateWorldMatrix(true, false);
        box(p, '#b9aa8b', 0, .35, 0, 10.5, .7, 8.8);
        shell(p, material(color), 9.5, 5.6, 8, .35);
        for (let y = .7; y < 6; y += .28) {
            if (y < 3.15) for (const side of [-1, 1]) box(p, '#ded9b7', side * 2.8, y, 4.04, 3.8, .03, .04);
            else box(p, '#ded9b7', 0, y, 4.04, 9.4, .03, .04);
        }
        pitchedRoof(p, 10.2, 8.7, 6, '#567567', .63);
        for (const wx of [-2.7, 2.7]) { window(p, wx, 3.5, 4.1, 1.3, 1.7, true); flowerBox(p, wx, 2.4, 4.3, 1.8); }
        window(p, 0, 7.1, 4.05, 1.1, 1.4);
        door(p, 0, 4.13, '#6b7160');
        box(p, '#d6c9a5', 0, .66, 5.5, 10.4, .4, 3.4);
        for (let y = .2, k = 0; k < 3; k++, y += .18) box(p, '#dfd4b1', 0, y, 7.7 - k * .35, 2.5, .2, 1 - k * .2);
        for (const px of [-4.5, -2, 2, 4.5]) {
            cylinder(p, '#f4e4bd', px, 2.35, 6.5, .1, 3.1);
            box(p, '#e5d9b5', px, .95, 6.5, .26, .35, .26);
        }
        const porchRoof = box(p, '#688074', 0, 4.13, 5.65, 10.8, .25, 3.7); porchRoof.rotation.x = .09;
        for (const px of [-3.3, 3.3]) {
            box(p, '#e9dcbb', px, 1.65, 6.65, 2.5, .13, .15);
            for (let a = -1; a <= 1; a += .25) box(p, '#eee2bd', px + a, 1.27, 6.65, .055, .73, .06);
        }
        chimney(p, 2.5, 8.3, -2);
        // Garden borders, vegetable rows and a white picket gate.
        for (const side of [-1, 1]) fence(p, side * 6.4, 1, 12, Math.PI / 2);
        for (const px of [-4.25, 4.25]) fence(p, px, 10, 6, 0);
        box(p, '#ccbda0', 0, .09, 9, 2, .08, 4.8);
        for (const sx of [-1, 1]) { flowerBed(p, sx * 4, 8.6, 4.5, 1.5); tree(p, sx * 6, -4, between(3, 4.5)); }
        for (let row = 0; row < 3; row++) { box(p, '#7b6441', -3 + row, .17, -7, .7, .12, 3); for (let k = -1; k <= 1; k += .55) sphere(p, '#4b7144', -3 + row, .35, -7 + k, .27, .22, .3); }
        cylinder(p, '#c5a078', 4, 2.7, -7, .055, 5); cylinder(p, '#c5a078', -2, 2.7, -7, .055, 5);
        beam(p, '#a4a388', [-2, 4.5, -7], [4, 4.5, -7], .022);
        for (let k = 0; k < 5; k++) {
            const cloth = new THREE.Group(); p.updateWorldMatrix(true, false); cloth.position.copy(p.localToWorld(new THREE.Vector3(-1.5 + k, 4.4, -7))); cloth.quaternion.copy(p.getWorldQuaternion(new THREE.Quaternion())); dynamic.add(cloth);
            box(cloth, choose(['#efe6ca', '#d3b4a0', '#91a6a2']), 0, -.62, 0, .72, 1.25, .025);
            world.animated.push({ type: 'laundry', object: cloth, phase: k * .6 });
        }
        world.register(p, { name: `The ${family} home`, kind: 'HOME', description: `A porch for long conversations, tomatoes in the back garden, and clean laundry catching the afternoon breeze. The ${family} family has called Maplewood home for three generations.`, status: 'Porch light on at dusk', followable: false }, [12, 9, 13]);
    }
    house(33, -10, '#ddd1a8', -Math.PI / 2, 'Anderson');
    house(33, 10, '#aabfa4', -Math.PI / 2, 'Bennett');
    house(33, -33, '#d7b094', 0, 'Wilson');

    const station = building(-33, -33, 16, 5.4, 8.5, 0, '#ae7355', 'Maplewood Station', 'The 3:15 from Chicago brings mail, market crates, and someone coming home. Listen for the whistle at the crossing.', 'RAILWAY');
    pitchedRoof(station, 17.5, 9.5, 5.4, '#55766b', .32);
    for (const x of [-5, 5]) window(station, x, 2.8, 4.35, 2.5, 2.3);
    door(station, 0, 4.35);
    text(station, 'M A P L E W O O D', 0, 4.7, 4.56, 13, .8, '#eee0b5', '#436557', { serif: true, size: 46 });
    box(station, '#cbb997', 0, .2, -14.5, 22, .4, 2.2);
    for (const x of [-9, 9]) cylinder(station, '#7b8d77', x, 2.7, -14.1, .1, 5);
    box(station, '#526e61', 0, 5.3, -14.5, 23, .25, 2.9);
    for (const x of [-6, 6]) { bench(station, x, -14.1, 0, 3); crate(station, x, .4, -14.8); crate(station, x + 1, .4, -14.8); }
    for (let x = -10.5; x < 11; x += .65) box(station, '#eddbb6', x, .43, -15.55, .4, .035, .13);
    box(statics, '#8d937b', 0, .17, -50, 110, .17, 4.3);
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
    rounded(statics, '#d5c4a2', 0, .2, 0, 30, .35, 30);
    for (let x = -14; x < 15; x += .8) for (let z = -14; z < 15; z += .8) {
        if (Math.abs(x) < 2.3 || Math.abs(z) < 2.3 || Math.abs(x) > 12 || Math.abs(z) > 12) box(statics, choose(['#d9caa8', '#c6b695', '#e4d4b3']), x, .392, z, .73, .07, .73);
    }
    for (const x of [-7.3, 7.3]) for (const z of [-7.3, 7.3]) rounded(statics, turf, x, .39, z, 9.8, .15, 9.8);
    const fountain = new THREE.Group(); fountain.position.set(2, .45, 1.5); statics.add(fountain);
    cylinder(fountain, '#c2bda2', 0, .24, 0, 3.5, .4);
    cylinder(fountain, '#e6d3ab', 0, .53, 0, 3.2, .45);
    const waterMat = material('#67b4b1', { metalness: .45, roughness: .18, transparent: true, opacity: .85 });
    cylinder(fountain, waterMat, 0, .77, 0, 2.95, .06);
    cylinder(fountain, '#d1c29e', 0, 1.15, 0, .4, 1.3);
    cylinder(fountain, '#e5d3ae', 0, 1.8, 0, 1.55, .22); cylinder(fountain, waterMat, 0, 1.95, 0, 1.4, .04);
    cylinder(fountain, '#d1c29e', 0, 2.2, 0, .2, .6); cylinder(fountain, '#e6d4ae', 0, 2.58, 0, .7, .2);
    sphere(fountain, '#e4d1a5', 0, 2.9, 0, .27);
    for (let a = 0; a < Math.PI * 2; a += Math.PI / 8) {
        const curve = new THREE.QuadraticBezierCurve3(new THREE.Vector3(Math.cos(a) * .3, 2.6, Math.sin(a) * .3), new THREE.Vector3(Math.cos(a) * 2, 3.7, Math.sin(a) * 2), new THREE.Vector3(Math.cos(a) * 2.6, .8, Math.sin(a) * 2.6));
        const jet = new THREE.Mesh(new THREE.TubeGeometry(curve, 16, .025, 4, false), material('#d5eee0', { transparent: true, opacity: .52, roughness: .1 })); fountain.add(jet);
        world.water.push({ curve, phase: random() });
    }
    for (const r of [.8, 1.5, 2.2]) { const ring = mesh(fountain, 'torus', material('#c8e6d8', { transparent: true, opacity: .4 }), 0, .815, 0, r, r, .14); ring.rotation.x = Math.PI / 2; world.animated.push({ type: 'ripple', object: ring, phase: r }); }
    world.register(fountain, { name: 'The Founders’ Fountain', kind: 'TOWN SQUARE', description: 'Built in 1906 by public subscription. Wishes, pennies, and the occasional paper boat collect here. Saturday’s band concert starts at four.', status: 'Water flowing · Wishes welcome', followable: false }, [7, 4, 7]);
    const clock = new THREE.Group(); clock.position.set(-7, .45, -6); statics.add(clock);
    rounded(clock, '#c6b28b', 0, .3, 0, 4.8, .6, 4.8);
    box(clock, brick('#b37c59'), 0, 5.1, 0, 3.6, 9.8, 3.6);
    for (const y of [1, 6.3, 9.9, 12.5]) box(clock, '#e8d4aa', 0, y, 0, 4.2, .28, 4.2);
    box(clock, '#e8d1a2', 0, 11.3, 0, 4, 2.5, 4);
    for (let side = 0; side < 4; side++) {
        const face = new THREE.Group(); face.rotation.y = side * Math.PI / 2; clock.add(face);
        const faceTexture = canvasTexture(256, 256, (ctx, w, h) => {
            ctx.fillStyle = '#ead9aa'; ctx.fillRect(0, 0, w, h); ctx.strokeStyle = '#465c4b'; ctx.lineWidth = 8; ctx.beginPath(); ctx.arc(128, 128, 112, 0, Math.PI * 2); ctx.stroke();
            ctx.fillStyle = '#435648'; ctx.font = 'bold 25px Georgia'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
            for (let k = 1; k <= 12; k++) { const a = k * Math.PI / 6; ctx.fillText(k.toString(), 128 + Math.sin(a) * 84, 128 - Math.cos(a) * 84); }
        });
        mesh(face, 'plane', new THREE.MeshStandardMaterial({ map: faceTexture, roughness: .7, emissive: '#d6ac64', emissiveIntensity: .05 }), 0, 11.3, 2.02, 2.55, 2.55, 1);
        const pivot = new THREE.Group(); pivot.position.set(0, 11.3, 2.05); face.add(pivot); box(pivot, '#3e5145', 0, .4, 0, .065, .85, .04);
        const hour = new THREE.Group(); hour.position.set(0, 11.3, 2.07); face.add(hour); box(hour, '#3e5145', 0, .24, 0, .09, .5, .04);
        face.updateWorldMatrix(true, false);
        for (const [hand, type] of [[pivot, 'minute'], [hour, 'hour']]) { const pos = hand.getWorldPosition(new THREE.Vector3()), quat = face.getWorldQuaternion(new THREE.Quaternion()); hand.removeFromParent(); dynamic.add(hand); hand.position.copy(pos); hand.quaternion.copy(quat); world.animated.push({ type, object: hand, base: quat }); }
    }
    mesh(clock, 'cone', '#58735f', 0, 14.2, 0, 3.2, 3, 3.2, Math.PI / 4);
    cylinder(clock, '#c7b279', 0, 16, 0, .075, 1.2);
    world.register(clock, { name: 'Maplewood Clock Tower', kind: 'LANDMARK', description: 'The brass bell marks the hours. After the war, the town planted four young maples here in memory of those who did not return.', status: 'Keeping town time since 1872', followable: false }, [5, 17, 5]);
    for (const [x, z, ry] of [[-6, 5, 0], [7, 6, 0], [7, -6, Math.PI], [-8, 10, 0], [10, 2, Math.PI / 2], [-10, 2, -Math.PI / 2]]) bench(statics, x, z, ry, 3);
    for (const [x, z] of [[-10, -11], [11, 10], [-10, 10], [11, -11], [4, 10], [-5, 10]]) flowerBed(statics, x, z, 3.3, 1.6);
    tree(statics, -10.5, 6.5, 5.1); tree(statics, 10.5, -6, 5.3); tree(statics, -11, -11, 4.5); tree(statics, 11.5, 11, 4.6);
    const gazebo = new THREE.Group(); gazebo.position.set(7.5, .45, -9); statics.add(gazebo);
    cylinder(gazebo, '#d6c9a4', 0, .2, 0, 2.6, .4);
    for (let a = 0; a < Math.PI * 2; a += Math.PI / 3) { const x = Math.cos(a) * 2.25, z = Math.sin(a) * 2.25; cylinder(gazebo, '#f0e2ba', x, 2.1, z, .075, 3.5); }
    mesh(gazebo, 'cone', '#698c79', 0, 4.6, 0, 3.15, 2, 3.15);
    sphere(gazebo, '#d2b87e', 0, 5.7, 0, .16);
    world.register(gazebo, { name: 'The Saturday Bandstand', kind: 'TOWN SQUARE', description: 'The Maplewood Municipal Band rehearses here. Today’s program: Sousa marches, a waltz, and one request from the front row.', status: 'Saturday concert · 4 PM', followable: false }, [6, 6, 6]);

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
    function tree(p, x, z, height = 5) {
        cylinder(p, '#7b6a47', x, height * .33, z, height * .064, height * .66);
        for (let i = 0; i < 3; i++) beam(p, '#7b6a47', [x, height * .48, z], [x + (i - 1) * .7, height * .77, z + .4 * (i % 2)], .09);
        p.updateWorldMatrix(true, false);
        const crown = new THREE.Group(); crown.position.copy(p.localToWorld(new THREE.Vector3(x, height * .65, z))); dynamic.add(crown);
        for (let i = 0; i < 5; i++) {
            const a = i * 2.4, s = height * between(.22, .32);
            sphere(crown, choose(['#5e895c', '#74985f', '#8ea969', '#4e7e5a']), Math.sin(a) * height * .17, i * height * .025, Math.cos(a) * height * .15, s, s * 1.15, s);
        }
        world.trees.push({ object: crown, phase: between(0, 6) });
        cylinder(p, '#9aaf7b', x, .35, z, .9, .15);
    }
    function crate(p, x, y, z) {
        box(p, '#b9935e', x, y + .4, z, .9, .8, .8);
        for (const side of [-1, 1]) for (const yy of [-.2, .2]) box(p, '#d1ad75', x, y + .4 + yy, z + side * .42, 1, .11, .08);
        for (const xx of [-.35, .35]) box(p, '#8e6e49', x + xx, y + .4, z + .43, .1, .8, .07);
    }
    function lamp(x, z) {
        cylinder(statics, '#486554', x, .54, z, .27, .23);
        cylinder(statics, '#496555', x, 2.7, z, .085, 4.8);
        cylinder(statics, '#637761', x, 5.14, z, .28, .2);
        sphere(statics, lampGlass, x, 5.55, z, .4, .53, .4);
        mesh(statics, 'cone', '#486554', x, 6.15, z, .52, .5, .52);
        for (const a of [0, Math.PI / 2, Math.PI, Math.PI * 1.5]) beam(statics, '#486554', [x + Math.cos(a) * .28, 5.15, z + Math.sin(a) * .28], [x + Math.cos(a) * .28, 5.94, z + Math.sin(a) * .28], .025);
        world.lamps.push({ x, z });
    }
    for (const x of [-25.4, -14.6, 14.6, 25.4]) for (const z of [-35, -10, 8, 33]) lamp(x, z);
    for (const z of [-25.4, 25.4]) for (const x of [-37, -6, 7, 37]) lamp(x, z);
    for (const x of [-42, -26, 26, 42]) for (const z of [-37, 37]) if (random() > .2) tree(statics, x, z, between(4, 7));
    for (const x of [-52, 52]) for (const z of [-40, -27, -8, 12, 32, 47]) tree(statics, x, z, between(4, 6));
    for (const z of [-53, 52]) for (const x of [-40, -27, -6, 12, 32, 46]) tree(statics, x, z, between(3.7, 5.5));
    for (const x of [-25, 25]) for (const z of [-26, 26]) {
        cylinder(statics, palette.red, x, .87, z, .2, .8); sphere(statics, palette.red, x, 1.35, z, .25, .17, .25);
        cylinder(statics, '#bd6550', x, 1, z, .14, .65, Math.PI / 2); box(statics, '#cdb290', x, 1.5, z, .12, .13, .12);
        const stop = new THREE.Group(); stop.position.set(x - 1, .43, z + 1); statics.add(stop);
        cylinder(stop, '#a5ad9c', 0, 1.4, 0, .04, 2.8);
        const geo = new THREE.CircleGeometry(.5, 8); const sign = new THREE.Mesh(geo, material('#e5bd54')); sign.position.set(0, 2.7, .03); sign.rotation.z = Math.PI / 8; stop.add(sign);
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

    const newsstand = new THREE.Group(); newsstand.position.set(-12, .45, 25.4); statics.add(newsstand);
    rounded(newsstand, '#5e7b64', 0, 1.2, 0, 3.5, 2.4, 1.8);
    box(newsstand, '#416856', 0, 2.65, 0, 4.3, .25, 2.5);
    text(newsstand, 'DAILY NEWS', 0, 2.2, .94, 3.2, .58, '#eddbad', '#466957', { size: 48 });
    for (let i = 0; i < 5; i++) text(newsstand, i % 2 ? 'LIFE' : 'POST', -1.2 + i * .6, 1.05, .97, .45, .65, i % 2 ? '#ac5145' : '#4a5b4b', '#e9dbb7', { serif: true, size: 53, border: false });
    world.register(newsstand, { name: 'The Corner Newsstand', kind: 'BUILDING', description: 'EXTRA! The town’s youngest entrepreneur sells the Daily News, LIFE magazine, and a few highly embellished stories.', status: 'Daily News · 5¢', followable: false }, [4.3, 3, 2.5]);
    for (const [x, z] of [[25.7, -8], [25.7, 12], [25.7, -31], [-12, -27.1], [12, 37.8], [-25.5, 12]]) {
        const mailbox = new THREE.Group(); mailbox.position.set(x, .43, z); statics.add(mailbox);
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
        const x = 25.4 + (k % 3 === 0 ? .4 : 0), z = 2 + k * .65;
        for (const dx of [-.27, .27]) box(statics, '#ede1bc', x + dx, .429, z, .025, .01, .58);
        for (const dz of [-.29, .29]) box(statics, '#ede1bc', x, .43, z + dz, .55, .01, .025);
        const chalk = text(statics, `${k + 1}`, x, .441, z, .33, .33, '#f1e6c8', '#d9c8a5', { size: 75, border: false }); chalk.rotation.x = -Math.PI / 2;
    }

    for (let i = 0; i < 9; i++) {
        const cloud = new THREE.Group(); cloud.position.set(between(-90, 90), between(28, 43), between(-90, 25)); dynamic.add(cloud);
        const cloudMat = material('#f9f2da', { transparent: true, opacity: .48, depthWrite: false, roughness: 1 });
        for (let k = 0; k < 5; k++) { const m = sphere(cloud, cloudMat, (k - 2) * 2.5, random(), random() * 2, between(2, 4), 1.1, 2.5); m.castShadow = false; m.receiveShadow = false; }
        world.clouds.push({ object: cloud, speed: between(.12, .35) });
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
        const school = frontage('school', 4.92, 13, 8.4, 9.5, '#a35f4d', 'Kamila Elementary School',
            'Summer reading beneath the bell tower. Children bring their schoolbooks; the playground awaits after lessons.', 'SCHOOL');
        pitchedRoof(school, 13, 10.5, 8.4, '#526c62', .22);
        for (const x of [-5, -3.5, 3.5, 5]) for (const y of [2.4, 6.1]) window(school, x, y, 4.85, 1.1, 2);
        door(school, 0, 4.92, '#526b5d');
        for (const x of [-1.7, 1.7]) {
            cylinder(school, '#e5d7b7', x, 2.5, 5.3, .19, 4.8);
            box(school, '#e5d7b7', x, 4.8, 5.3, .6, .25, .6);
        }
        box(school, '#e5d7b7', 0, 4.9, 5.3, 4.5, .35, 1.4);
        for (const x of [-4, 4]) beam(school, '#d7c6a4', [x, 8.3, 5.2], [x, 10.65, 5.2], .06);
        text(school, 'KAMILA ELEMENTARY SCHOOL', 0, 10.3, 5.3, 10, 1.15, '#f2dfb5', '#825244', { serif: true });
        rounded(school, '#eadcbb', 0, 12, 0, 2.6, 2.4, 2.6);
        for (const x of [-.75, .75]) window(school, x, 12, 1.36, .65, 1.3);
        pitchedRoof(school, 3.3, 3.3, 13.3, '#536b5e', .62);
        cylinder(school, '#d8be82', 0, 15.6, 0, .035, 1.2);
        sphere(school, '#d8be82', 0, 16.2, 0, .1);
        chimney(school, 5, 10, -2);
        recordBounds('school', school);

        const market = frontage('market', 5.18, 13, 7.6, 10, '#b57754', 'Parker’s Fresh Market',
            'Peaches, cold lemonade and paper-wrapped lunches. Hungry neighbors who see the open store can interrupt an errand, come inside and eat.', 'MARKET');
        roofProps(market, 13, 10, 7.6);
        door(market, 0, 5.18, '#6b8065');
        for (const x of [-5.5, -2.8, 2.8, 5.5]) window(market, x, 2.1, 5.13, 2, 2.5);
        for (const x of [-5, 0, 5]) window(market, x, 5.8, 5.13, 1.5, 1.65);
        awning(market, 13.2, 5.22, 3.7, '#597e65');
        text(market, 'PARKER’S FRESH MARKET', 0, 4.7, 5.26, 12.5, .9, '#f4dfb4', '#446954', { serif: true });
        for (const x of [-5.8, 5.8]) {
            crate(market, x, .1, 6.4);
            for (let k = 0; k < 8; k++) sphere(market, k % 2 ? '#de9e56' : '#a86148', x + (k % 4 - 1.5) * .18, 1, 6.4 + Math.floor(k / 4) * .2, .13);
        }
        recordBounds('market', market);
        for (const [id, name, label, color, kind, description] of [
            ['library', 'Carnegie Reading Room', 'LIBRARY', '#cbad80', 'LIBRARY', 'The librarian keeps a shelf of stories for the summer school.'],
            ['cooperative', 'Sunrise Farmers’ Cooperative', 'SUNRISE CO-OP', '#ba7652', 'MARKET', 'Local growers bring apples, bread and lunch baskets before sunrise.']
        ]) {
            const p = frontage(id, 4.18, 4, 7.4, 8, color, name, description, kind);
            pitchedRoof(p, 4.2, 8.5, 7.4, '#5e7463', .28); door(p, 0, 4.18);
            for (const x of [-1.2, 1.2]) window(p, x, 5.6, 4.13, .85, 1.6);
            text(p, label, 0, 3.65, 4.26, 3.7, .58, '#f1ddb0', '#58735c', { serif: true });
        }

        // The preserved hall stand is on the sidewalk; all play equipment sits behind it.
        const playgroundSite = sites.get('hall');
        const playground = new THREE.Group();
        playground.position.set(playgroundSite.x, .43, playgroundSite.z + 4.25); statics.add(playground);
        rounded(playground, '#b7bd8c', 0, .03, 0, 3.9, .06, 7.4);
        for (const x of [-1.7, 1.7]) {
            beam(playground, '#4d756a', [x, .1, -3.2], [x, 3.2, -3.2], .045);
        }
        const playgroundSign = text(playground, 'IZA’S PLAYGROUND', 0, 2.8, -3.24, 3.7, .78, '#f7e7c2', '#4d756a', { serif: true, size: 44 });
        playgroundSign.rotation.y = Math.PI;
        text(playground, 'IZA’S PLAYGROUND', 0, 2.8, -3.16, 3.7, .78, '#f7e7c2', '#4d756a', { serif: true, size: 44 });

        const swingX = -.95, swingZ = -.7;
        for (const x of [swingX - .65, swingX + .65]) {
            for (const z of [swingZ - .55, swingZ + .55])
                beam(playground, '#6d8171', [x, .1, z], [x, 2.45, swingZ], .055);
        }
        beam(playground, '#b86b51', [swingX - .74, 2.45, swingZ], [swingX + .74, 2.45, swingZ], .07);
        for (const x of [swingX - .34, swingX + .34])
            beam(playground, '#c6b796', [x, 2.42, swingZ], [x, .82, swingZ], .018);
        rounded(playground, '#8e6849', swingX, .78, swingZ, .83, .11, .33);

        const slideX = 1.05, slideZ = -.6;
        for (const x of [slideX - .35, slideX + .35]) {
            beam(playground, '#a7634e', [x, .12, slideZ - .9], [x, 1.9, slideZ + .2], .045);
            beam(playground, '#a7634e', [x, .12, slideZ + 1.05], [x, 1.9, slideZ + .2], .045);
        }
        for (let step = 1; step <= 4; step++)
            beam(playground, '#d7bc84', [slideX - .35, step * .36, slideZ - .9 + step * .21],
                [slideX + .35, step * .36, slideZ - .9 + step * .21], .025);
        const chute = box(playground, '#dbb764', slideX, 1.03, slideZ + .71, .72, .09, 2.05);
        chute.rotation.x = .72;
        for (const x of [slideX - .4, slideX + .4])
            beam(playground, '#d6a957', [x, 1.72, slideZ + .05], [x, .34, slideZ + 1.55], .045);
        rounded(playground, '#d3b58a', 0, .14, 2.65, 3.35, .28, 1.5);
        rounded(playground, '#eed6a4', 0, .3, 2.65, 3.05, .06, 1.2);
        world.register(playground, { id: 'hall', name: 'Iza’s Playground', kind: 'PLAYGROUND',
            description: 'A little neighborhood playground for children, with a swing, slide and sandbox. Families meet here after school.',
            status: 'Open air · All neighbors welcome', followable: false }, [3.9, 3, 7.4]);
        recordBounds('playground', playground);

        const apartmentGlass = material('#ffffff', { emissive: '#ffffff', emissiveIntensity: .65, roughness: .25, metalness: .15 });
        apartmentGlass.onBeforeCompile = shader => {
            shader.fragmentShader = shader.fragmentShader.replace('#include <emissivemap_fragment>',
                '#include <emissivemap_fragment>\n#ifdef USE_COLOR\n totalEmissiveRadiance *= vColor;\n#endif');
        };
        apartmentGlass.customProgramCacheKey = () => 'occupied-apartment-windows-v2';
        const dummy = new THREE.Object3D();
        const narrowWindowGeometry = new THREE.BoxGeometry(.58, 1.7, .08);
        for (let row = 0; row < 3; row++) for (let side = 0; side < 2; side++) {
            const id = `home-${3 + row * 2 + side}`, width = 5.5, facadeScale = .61;
            const p = frontage(id, 5.15, width, 11.6, 10,
                ['#af6d53', '#bd8a67', '#985f4e'][row], `${side ? 'Elm' : 'Maple'} Court · ${row + 1}`,
                'Thirty-six modest walk-up apartments. Every window belongs to a resident: a warm light means somebody is home and awake; sleepers leave their room dark.',
                'APARTMENTS');
            roofProps(p, width, 10, 11.6); door(p, 0, 5.15, '#536e60');
            text(p, `${side ? 'ELM' : 'MAPLE'} COURT`, 0, 3.2, 5.25, width - .8, .45, '#efd9ae', '#637a66', { serif: true });
            const windows = new THREE.InstancedMesh(narrowWindowGeometry, apartmentGlass, 36); dynamic.add(windows);
            p.updateWorldMatrix(true, false);
            for (let unit = 0; unit < 36; unit++) {
                const rear = unit >= 18, floor = Math.floor(unit % 18 / 6), wx = (-3.65 + unit % 6 * 1.46) * facadeScale, wy = 4.3 + floor * 2.75, wz = rear ? -5.16 : 5.16;
                box(p, '#e1cba8', wx, wy, wz, 1.15 * facadeScale, 1.92, .12);
                dummy.position.copy(p.localToWorld(new THREE.Vector3(wx, wy, wz + (rear ? -.09 : .09))));
                dummy.quaternion.copy(p.getWorldQuaternion(new THREE.Quaternion())); dummy.updateMatrix();
                windows.setMatrixAt(unit, dummy.matrix); windows.setColorAt(unit, new THREE.Color('#263f40'));
                for (const yy of [-.35, .35]) box(p, '#d6bd97', wx, wy + yy, wz + (rear ? -.16 : .16), 1.04 * facadeScale, .035, .04);
            }
            windows.computeBoundingSphere(); world.apartments.set(id, { windows, occupied: 0, sleeping: 0, lit: 0 });
            if (row !== 0) continue;
            for (const wx of [-2.8, 2.8]) flowerBox(p, wx, .5, 5.4, 1.8);
            fence(p, 0, -6.3, 5.6, 0);
            beam(p, '#a59a7f', [-4, 4, -6], [4, 4, -6], .02);
            for (let k = 0; k < 4; k++) {
                const cloth = new THREE.Group(); p.updateWorldMatrix(true, false);
                cloth.position.copy(p.localToWorld(new THREE.Vector3(-1.8 + k * 1.2, 4, -6)));
                cloth.quaternion.copy(p.getWorldQuaternion(new THREE.Quaternion())); dynamic.add(cloth);
                box(cloth, ['#eee1bd', '#b2c2b0', '#caa69a'][k % 3], 0, -.5, 0, .8, 1, .025);
                world.animated.push({ type: 'laundry', object: cloth, phase: k });
            }
        }
        const memorial = sites.get('memorial'), edgeZ = layout.roadZ.at(-1);
        const garden = new THREE.Group(); garden.position.set(memorial.x, .43, memorial.z); statics.add(garden);
        rounded(garden, '#d8cba9', 0, .06, 0, 7, .13, 1.7);
        for (const x of [-2.4, 2.4]) flowerBed(garden, x, 0, 1.5, 1.35);
        rounded(garden, '#c8b28b', 0, .7, 0, 1.6, 1.4, .65);
        const plaque = text(garden, '1941 – 1945', 0, .85, -.34, 1.4, .52, '#6f6853', '#d4c29c', { serif: true });
        plaque.rotation.y = Math.PI;
        world.register(garden, { id: 'memorial', name: 'Victory Rose Garden', kind: 'GARDEN', description: 'A pocket garden by the school honors neighbors who did not return.', status: 'A place for reflection' }, [7, 1.6, 1.7]);
        for (const x of [-52, 52]) for (let z = 60; z < edgeZ + 8; z += 13) tree(statics, x, z, between(4, 6));
        for (const z of [54, edgeZ + 6]) for (const x of [-25.4, -14.6, 14.6, 25.4]) lamp(x, z);
        for (const x of [-41, 41]) {
            const z = 60;
            cylinder(statics, '#91714d', x, 4.6, z, .14, 8.4); box(statics, '#b4976c', x, 8.7, z, 2.4, .17, .2);
            cylinder(statics, '#c7cdb3', x, 8.95, z, .09, .35);
            const curve = new THREE.QuadraticBezierCurve3(new THREE.Vector3(x, 9, z), new THREE.Vector3(x, 7, z + 6), new THREE.Vector3(x, 9, z + 12));
            statics.add(new THREE.Mesh(new THREE.TubeGeometry(curve, 16, .017, 3, false), material('#414f43')));
        }
        for (const x of [-35, -12, 12, 35]) tree(statics, x, edgeZ + 7, between(4, 5.5));
    }
    world.finishStatics = () => {
        for (const envelope of world.envelopes.values()) {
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
        for (const animation of world.animated) {
            if (animation.type === 'neon') continue;
            let parent = animation.object.parent;
            while (parent && parent !== statics) parent = parent.parent;
            if (parent === statics) dynamic.attach(animation.object);
        }
        statics.updateMatrixWorld(true);
        const batches = new Map();
        statics.traverse(object => {
            if (!object.isMesh || Array.isArray(object.material)) return;
            const key = object.geometry.uuid + ':' + object.material.uuid;
            if (!batches.has(key)) batches.set(key, { geometry: object.geometry, material: object.material, matrices: [], shadow: object.castShadow });
            batches.get(key).matrices.push(object.matrixWorld.clone());
        });
        const merged = new THREE.Group();
        for (const batch of batches.values()) {
            const instance = new THREE.InstancedMesh(batch.geometry, batch.material, batch.matrices.length);
            batch.matrices.forEach((matrix, i) => instance.setMatrixAt(i, matrix));
            instance.castShadow = batch.shadow; instance.receiveShadow = true; instance.computeBoundingSphere(); merged.add(instance);
        }
        scene.remove(statics); scene.add(merged); world.staticBatches = merged; world.drawBatches = batches.size;
    };
    world.helpers = { window, bench, crate, tree, flowerBed };
    return world;
}
