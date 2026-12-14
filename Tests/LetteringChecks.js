import * as THREE from 'three';
import { text, backOfSign } from '/js/world.js';
import { paintLettering } from '/js/lettering.js';

function check(condition, message) {
    if (!condition) throw new Error(message);
}

// Ignore the painted frame and measure the actual ink, including italic overhangs.
function measure(texture, border = true) {
    const { width, height } = texture.image;
    const pixels = texture.image.getContext('2d').getImageData(0, 0, width, height).data;
    const inset = border ? Math.ceil(Math.min(width, height) * .087) : 0;
    let left = width, right = 0, top = height, bottom = 0, count = 0;
    for (let y = inset; y < height - inset; y++) for (let x = inset; x < width - inset; x++) {
        const i = (y * width + x) * 4;
        if (Math.abs(pixels[i + 1] - pixels[1]) < 90) continue;
        left = Math.min(left, x); right = Math.max(right, x);
        top = Math.min(top, y); bottom = Math.max(bottom, y);
        count++;
    }
    check(count > .04 * width * height, 'Missing or low contrast lettering');
    check(left > inset && right < width - inset - 1 && top >= inset && bottom < height - inset,
        'Lettering clipped by frame or edge');
    return { width: (right - left + 1) / width, height: (bottom - top + 1) / height, count };
}

// Count distinct light strokes through the center of a real WebGL sign. Sample
// along the projected baseline, so the same check works at a steep street angle.
function renderedStrokes(renderer, scene, camera, angle, scale) {
    const width = 480 * scale, height = 192 * scale;
    renderer.setSize(width, height);
    camera.position.set(10 * Math.sin(angle), 6, 10 * Math.cos(angle));
    camera.lookAt(0, 0, 0);
    renderer.render(scene, camera);
    const gl = renderer.getContext(), pixels = new Uint8Array(width * height * 4);
    gl.readPixels(0, 0, width, height, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
    const point = new THREE.Vector3();
    let count = 0, dark = true;
    for (let i = -240; i <= 240; i++) {
        point.set(i / 60, 0, 0).project(camera);
        const x = Math.floor((1 + point.x) * width / 2), y = Math.floor((1 + point.y) * height / 2);
        const green = pixels[(y * width + x) * 4 + 1];
        if (green < 125) dark = true;
        if (dark && green > 170) { count++; dark = false; }
    }
    return count;
}

// Compare only the ink inside the board, independent of geometry MSAA. A
// linear target lets us average four real high-resolution samples per pixel.
function inkError(renderer, scene, camera, sign) {
    const target = new THREE.WebGLRenderTarget(480, 192);
    const original = sign.material;
    const single = original.clone();
    single.onBeforeCompile = () => {};
    const draw = (material, width, height) => {
        sign.material = material;
        target.setSize(width, height);
        renderer.setRenderTarget(target);
        renderer.render(scene, camera);
        const pixels = new Uint8Array(width * height * 4);
        renderer.readRenderTargetPixels(target, 0, 0, width, height, pixels);
        return pixels;
    };
    try {
        camera.position.set(0, 0, 10);
        camera.lookAt(0, 0, 0);
        sign.rotation.z = -.045;
        const filtered = draw(original, 480, 192), plain = draw(single, 480, 192);
        const reference = draw(single, 960, 384);
        let before = 0, after = 0;
        for (let y = 87; y < 105; y++) for (let x = 70; x < 410; x++) {
            const i = 4 * (y * 480 + x) + 1, j = 8 * (y * 960 + x) + 1;
            const expected = (reference[j] + reference[j + 4] + reference[j + 3840] + reference[j + 3844]) / 4;
            before += Math.abs(plain[i] - expected);
            after += Math.abs(filtered[i] - expected);
        }
        check(after < before * .75, 'Sign ink diverged from the supersampled reference');
        return +(after / before).toFixed(3);
    } finally {
        renderer.setRenderTarget(null);
        sign.material = original;
        sign.rotation.z = 0;
        single.dispose();
        target.dispose();
    }
}

export function runLetteringChecks() {
    const scene = new THREE.Scene(), camera = new THREE.OrthographicCamera(-5, 5, 2, -2, .1, 50);
    const renderer = new THREE.WebGLRenderer();
    scene.add(new THREE.AmbientLight('#ffffff', Math.PI));
    function panel(words, width, height, style = { serif: true }) {
        const mesh = text(scene, words, 0, 0, 0, width, height, '#f7e7c2', '#648169', style);
        const texture = mesh.material.map;
        const { width: w, height: h } = texture.image;
        check(Math.abs(w * height / (h * width) - 1) < .015, 'Distorted aspect for ' + words);
        check(w <= 2048 && h <= 320 && texture.colorSpace === THREE.SRGBColorSpace &&
            texture.generateMipmaps && texture.anisotropy >= 4, 'Texture sampling for ' + words);
        return mesh;
    }
    try {
        const signboard = panel('THE BOOK NOOK', 8.6, .9), fascia = signboard.material.map;
        check(fascia.image.width >= 1024 && measure(fascia).height > .52, 'Undersampled fascia');
        const front = renderedStrokes(renderer, scene, camera, 0, 1);
        const angled = renderedStrokes(renderer, scene, camera, .9, .75);
        check(front >= 10 && angled >= 8, 'Lost letter detail: ' + [front, angled]);
        const errorRatio = inkError(renderer, scene, camera, signboard);
        const diner = panel('ZOFIA’S DINER', 11.5, 1.5, { serif: true, italic: true });
        check(measure(diner.material.map).height > .5, 'Undersized italic lettering');
        const yard = panel('IZA’S\nPLAYGROUND', 3.7, .92);
        check(measure(yard.material.map).height > .7, 'Missing second line');
        const door = panel('OPEN', 1.22, .54, {}), sign = door.material.map;
        backOfSign(door, -.1);
        const back = scene.children.at(-1);
        const open = measure(sign), version = sign.version;
        paintLettering(sign, 'CLOSED', '#ffebbf', '#94392c');
        check(sign.version > version && back.material.map === sign && back.rotation.y === Math.PI &&
            measure(sign).count !== open.count, 'Missing or stale reverse sign');
        const meter = panel('00.00', .9, .36, { meter: true, border: false }).material.map;
        const empty = measure(meter, false);
        paintLettering(meter, '06.00', '#ffebbf', '#243a32', { meter: true, border: false });
        check(meter.image.width <= 256 && measure(meter, false).count !== empty.count, 'Stale pump dial');
        const dock = document.querySelector('.view-dock').getBoundingClientRect();
        for (const selector of ['.scene-meta', '.interaction-hint']) {
            const element = document.querySelector(selector), rect = element.getBoundingClientRect();
            if (!rect.width) continue;
            check(parseFloat(getComputedStyle(element).fontSize) >= 11 &&
                (rect.right <= dock.left || rect.left >= dock.right), 'Illegible or overlapping ' + selector);
        }
        return { front, angled, errorRatio, meterPixels: meter.image.width * meter.image.height };
    } finally {
        for (const child of scene.children) if (child.isMesh) {
            child.material.map.dispose();
            child.material.dispose();
        }
        renderer.dispose();
    }
}
