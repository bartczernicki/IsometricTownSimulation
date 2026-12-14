import * as THREE from 'three';

// Multisampling covers the edges of a board, but letters are inside its
// texture. Sample the ink once in each quarter of the pixel, using the finer
// mip appropriate to that footprint. Emissive signs use the same paint.
export function filterLettering(shader) {
    const map = '#include <map_fragment>', glow = '#include <emissivemap_fragment>';
    if (!shader.fragmentShader.includes(map) || !shader.fragmentShader.includes(glow)) return;
    shader.fragmentShader = shader.fragmentShader.replace(map, `
        vec2 dx = dFdx(vMapUv) * .25, dy = dFdy(vMapUv) * .25;
        vec4 ink = .25 * (
            texture2D(map, vMapUv + dx + dy, -1.) + texture2D(map, vMapUv + dx - dy, -1.) +
            texture2D(map, vMapUv - dx + dy, -1.) + texture2D(map, vMapUv - dx - dy, -1.)
        );
        diffuseColor *= ink;
    `).replace(glow, `
        #ifdef USE_EMISSIVEMAP
            totalEmissiveRadiance *= ink.rgb;
        #endif
    `);
}

// Paint in the sign's physical aspect ratio. A wide shop fascia needs more
// horizontal samples than a door placard or pump gauge. Bound both the largest
// upload and the minimum resolution for inexpensive, frequently repainted dials.
export function letteringTexture(words, width, height, foreground, background, options) {
    const density = Math.min(2048 / width, 320 / height, Math.max(128, 88 / height, 128 / width));
    const canvas = document.createElement('canvas');
    canvas.width = Math.round(width * density);
    canvas.height = Math.round(height * density);
    const texture = new THREE.CanvasTexture(canvas);
    texture.colorSpace = THREE.SRGBColorSpace;
    // Preserve the narrow strokes on oblique facades. The renderer clamps this
    // to the GPU's supported level, with ordinary mipmaps on other devices.
    texture.anisotropy = 8;
    paintLettering(texture, words, foreground, background, options);
    return texture;
}

function contrast(ink, board) {
    // Leave room for the sun, atmosphere and filmic tone mapping to lift the
    // darker paint. Preserve the hue of the awning or the printed lettering.
    const luminance = c => .2126 * c.r + .7152 * c.g + .0722 * c.b;
    const a = luminance(ink), b = luminance(board);
    const darkest = a < b ? ink : board;
    const target = Math.max(.012, (Math.max(a, b) + .05) / 6.5 - .05);
    if (Math.min(a, b) > target) darkest.multiplyScalar(target / Math.min(a, b));
}

export function paintLettering(texture, words, foreground, background, options = {}) {
    const { width: w, height: h } = texture.image;
    const ctx = texture.image.getContext('2d', { alpha: false });
    const ink = new THREE.Color(foreground), board = new THREE.Color(background);
    contrast(ink, board);
    ctx.fillStyle = board.getStyle();
    ctx.fillRect(0, 0, w, h);
    ctx.fillStyle = ctx.strokeStyle = ink.getStyle();
    const border = options.border !== false;
    const inset = Math.min(w, h) * .064;
    if (border) {
        ctx.lineWidth = inset * .42;
        ctx.strokeRect(inset, inset, w - 2 * inset, h - 2 * inset);
    }
    if (words.trim()) {
        const family = options.meter ? 'monospace' : options.serif ? 'Georgia, serif' : 'Arial, sans-serif';
        ctx.font = `${options.italic ? 'italic ' : ''}bold 128px ${family}`;
        ctx.textBaseline = 'alphabetic';
        ctx.textAlign = 'left';
        const lines = words.split('\n');
        const bounds = lines.map(line => ctx.measureText(line));
        const ascent = Math.max(...bounds.map(b => b.actualBoundingBoxAscent));
        const descent = Math.max(...bounds.map(b => b.actualBoundingBoxDescent));
        const lineHeight = ascent + descent;
        const widest = Math.max(...bounds.map(b => b.actualBoundingBoxLeft + b.actualBoundingBoxRight));
        const letteringWidth = w - inset * (border ? 5 : 2);
        const fill = border ? .60 : .77;
        const letteringHeight = h * (lines.length > 1 ? .81 :
            fill + THREE.MathUtils.clamp(((options.size ?? 52) - 52) * .002, -.045, .045));
        // Scale the actual ink bounds, including accents and italic overhangs.
        // Keep the shapes of the letters close to their original proportions.
        const sy = Math.min(letteringHeight / (lineHeight * (1 + (lines.length - 1) * 1.22)),
            letteringWidth / widest / .74);
        const sx = Math.min(letteringWidth / widest, sy * 1.08);
        // A pair of painted rules fills long fascia boards without stretching type.
        const gap = (w - widest * sx) / 2;
        if (border && lines.length === 1 && gap > h) {
            for (const x of [.34 * h, w - gap + .34 * h])
                ctx.fillRect(x, h * .48, gap - .68 * h, h * .04);
        }
        for (let i = 0; i < lines.length; i++) {
            const b = bounds[i];
            const x = w / 2 + (b.actualBoundingBoxLeft - b.actualBoundingBoxRight) * sx / 2;
            const y = h / 2 + ((ascent - descent) / 2 + (i - (lines.length - 1) / 2) * lineHeight * 1.22) * sy;
            ctx.save();
            ctx.translate(x, y);
            ctx.scale(sx, sy);
            ctx.fillText(lines[i], 0, 0);
            ctx.restore();
        }
    }
    texture.needsUpdate = true;
}
