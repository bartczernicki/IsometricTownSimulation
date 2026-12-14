import * as THREE from 'three';

// A single batch of ground decals. The depth buffer masks the ink behind houses,
// moving cars and people. Keep a minimum stroke width as the camera zooms out.
const vertexShader = `
    attribute vec4 ends;
    attribute vec4 style;
    attribute vec4 ink;
    uniform float pixel;
    varying vec4 tint;
    varying vec2 p;
    varying vec2 halfSize;
    varying float shape;
    void main() {
        shape = style.z;
        tint = ink;
        vec2 axis = ends.zw - ends.xy;
        float len = length(axis);
        vec2 along = len > .00001 ? axis / len : vec2(1., 0.);
        halfSize = shape < 3. ? vec2(.5 * len, max(style.x, pixel * style.y))
                             : max(style.xy, vec2(2.5 * pixel));
        p = (uv - .5) * 2. * halfSize;
        vec2 ground = (ends.xy + ends.zw) * .5 + along * p.x + vec2(-along.y,along.x) * p.y;
        gl_Position = projectionMatrix * viewMatrix * vec4(ground.x, style.w, ground.y, 1.);
    }
`;

const fragmentShader = `
    varying vec4 tint;
    varying vec2 p;
    varying vec2 halfSize;
    varying float shape;
    uniform float pixel;
    void main() {
        float alpha = 1.;
        float light = 0.;
        vec2 q = abs(p) / halfSize;
        if (shape < 3.) {
            // 0 path, 1 direction, 2 dashed crossing or last leg to a goal.
            float d = q.y;
            if (shape == 1. && halfSize.x > halfSize.y * 2.) {
                float spacing = 2. * halfSize.x / max(1., floor(halfSize.x / max(3.5, 12. * pixel)));
                float chevron = abs((mod(p.x + spacing * .5, spacing) - spacing * .5) / halfSize.y + d - .35);
                light = 1. - smoothstep(.17,.43,chevron);
            }
            if (shape == 2. && mod(p.x + halfSize.x, max(1.3, pixel * 6.)) < max(.46, pixel * 2.)) discard;
            alpha = max(1. - smoothstep(.55,.9,d),light);
        } else {
            // 3 pinpoint, 4 region, 5 footprint, 6 stop line, 7 bicycle slot.
            float edge = shape < 5. ? halfSize.x - length(p) : min(halfSize.x-abs(p.x), halfSize.y-abs(p.y));
            float width = max(.12, min(halfSize.x * .4, 2.3 * pixel));
            float rim = 1. - smoothstep(width * .44, width, abs(edge - width));
            if (shape == 6.) rim = 1.;
            alpha = max(rim, shape == 4. ? .035 : .16) * smoothstep(0., width * .72, edge);
            if (shape == 3.) light = 1. - smoothstep(.2,.43,length(q));
            if (shape == 7.) {
                vec2 along = halfSize.x > halfSize.y ? abs(p) : abs(p.yx);
                float wheel = abs(length(along - vec2(.71,0.)) - .34);
                light = 1. - smoothstep(.04, max(.09, pixel), wheel);
            }
        }
        float coverage = max(light, alpha);
        if (coverage < .01) discard;
        // Narrow dark keyline keeps the strokes legible over pale stonework.
        vec3 color = mix(vec3(.009,.034,.026),tint.rgb, smoothstep(.42,.78,coverage));
        float opacity = shape < 3. ? smoothstep(.0,.28,coverage) : sqrt(coverage);
        gl_FragColor = vec4(mix(color,vec3(1.),light), tint.a * opacity);
    }
`;

function makeBatch(count) {
    const geometry = new THREE.InstancedBufferGeometry().copy(new THREE.PlaneGeometry());
    for (const name of ['ends', 'style', 'ink'])
        geometry.setAttribute(name, new THREE.InstancedBufferAttribute(new Float32Array(4 * count), 4).setUsage(THREE.DynamicDrawUsage));
    const material = new THREE.ShaderMaterial({
        uniforms: { pixel: { value: .1 } }, transparent: true, depthWrite: false, depthTest: true,
        side: THREE.DoubleSide, vertexShader, fragmentShader
    });
    material.forceSinglePass = true;
    const mesh = new THREE.Mesh(geometry, material);
    mesh.frustumCulled = false;
    mesh.renderOrder = 18;
    mesh.name = 'Developer Lens';
    return mesh;
}

function removeBatch(state) {
    const mesh = state.debugGroup;
    if (!mesh) return;
    mesh.removeFromParent();
    mesh.geometry.dispose();
    mesh.material.dispose();
    state.debugGroup = null;
}

export function updateDebug(state, view) {
    if (state.debugView === view) return;
    if (!state.ownerWorker && !state.forceStats && view && view.mode === state.debugView?.mode &&
        state.snapshot.elapsed - state.lensAt < .5 && view.mode !== 'traffic') return;
    state.lensAt = state.snapshot.elapsed;
    if (!view) {
        removeBatch(state);
        state.lensTip?.remove();
        state.lensTip = state.debugView = state.lensLabels = null;
        return;
    }
    if (state.debugView?.mode !== view.mode) hideLensTip(state);
    state.debugView = view;
    state.lensFocus = null;
}

function distance(x, z, ax, az, bx, bz) {
    const dx = bx - ax, dz = bz - az;
    const t = Math.min(1, Math.max(0, ((x - ax)*dx + (z - az)*dz) / (dx*dx + dz*dz || 1)));
    return Math.hypot(x - ax - dx*t, z - az - dz*t);
}

function populate(state, focus, pos) {
    const { lines, markers, mode } = state.debugView;
    let count = markers.length + 1;
    for (const line of lines) count += 2 + (line.path?.length ?? 0) / 2;
    if (!state.debugGroup || state.debugGroup.geometry.attributes.ink.count < count) {
        removeBatch(state);
        state.debugGroup = makeBatch(Math.max(64, count * 2));
        state.scene.add(state.debugGroup);
    }
    const geometry = state.debugGroup.geometry;
    const { ends, style, ink } = geometry.attributes;
    const color = new THREE.Color();
    const labels = state.lensLabels = [];
    state.trackedRange = -1;
    let index = 0;
    // The raised station platform and playground sit above the sidewalk.
    function add(x, z, bx, bz, w, h, shape, tint, opacity, label) {
        const y = z < -45 && z > -50 && x > -44 && x < -22 ? .89 :
            z > 71 && z < 80 && x > 2 && x < 7 ? (z > 77 ? .78 : .51) : .46;
        ends.setXYZW(index, x,z,bx,bz);
        style.setXYZW(index, w,h,shape,y);
        color.set(tint);
        ink.setXYZW(index, color.r,color.g,color.b,opacity);
        if (label) labels.push({ x,z,bx,bz,w,h,shape,label });
        index++;
    }
    const matches = id => id && focus.has(id);
    const related = item => matches(item.subject) || matches(item.related);
    const nearby = line => mode === 'navigation' && pos &&
        distance(pos.x, pos.z, line.x1, line.z1, line.x2, line.z2) < 3;
    const isolate = mode === 'navigation' ? !!pos : lines.some(related) || markers.some(related);
    for (const line of lines) {
        const bright = related(line) || nearby(line);
        const width = bright ? .49 : line.kind === 'lane' ? .41 : .22;
        const alpha = bright ? 1 : isolate ? .16 : mode === 'social' || mode === 'intentions' ? .46 : .89;
        let x = line.x1, z = line.z1;
        function step(bx, bz, dashed) {
            if (Math.abs(x-bx) + Math.abs(z-bz) > .01)
                add(x,z,bx,bz,width,bright ? 4 : 2.45, dashed ? 2 : line.kind === 'walk' ? 0 : 1, line.color,alpha,line.label);
            x = bx; z = bz;
        }
        for (let i = 0; i < (line.path?.length ?? 0); i += 2)
            step(line.path[i], line.path[i+1], false);
        step(line.x2, line.z2, line.kind === 'crossing' || line.kind === 'intent');
        if (line.kind === 'intent') add(x,z,x,z,bright ? 1.22 : .64,.64,3,'#fff3c9',alpha,line.label);
    }
    for (const marker of markers) {
        const { x, z, width, depth, radius, kind } = marker;
        const bright = related(marker);
        const range = kind === 'range';
        if (bright && range && marker.subject === state.selected) state.trackedRange = index;
        const shape = kind === 'bike-space' ? 7 : kind === 'stop' ? 6 : width ? 5 : range || kind === 'event' ? 4 : 3;
        const alpha = bright ? 1 : isolate ? (range ? .035 : .32) : range ? .23 : .92;
        add(x,z,x,z,width / 2 || radius, depth / 2 || radius,shape,marker.color,alpha,marker.label);
    }
    state.focusIndex = pos ? index : -1;
    if (pos) {
        const radius = [...focus].some(id => id.startsWith('car-')) ? 3.1 : 1.35;
        add(pos.x,pos.z,pos.x,pos.z,radius,radius,3,'#fff0a4',1,'');
    }
    geometry.instanceCount = index;
    for (const attr of [ends,style,ink]) {
        attr.clearUpdateRanges();
        attr.addUpdateRange(0, index * 4);
        attr.needsUpdate = true;
    }
}

// Selection can change while the simulation is paused. Keep its halo anchored
// to the interpolated pose between worker samples.
export function refreshLens(state) {
    if (!state.debugView) return;
    const selected = state.selected;
    const person = selected.startsWith('person-') ? state.snapshot.neighbors[+selected.slice(7)] : null;
    const vehicle = person?.vehicleId != null ? 'car-' + person.vehicleId : selected;
    const target = state.world.storiesById.get(vehicle)?.object;
    const pos = target?.visible && (person || vehicle.startsWith('car-')) ? target.position : null;
    // Only the roads nearest a selected actor need new ink on a static graph.
    const cell = pos && state.debugView.mode === 'navigation' ? Math.round(pos.x) + ',' + Math.round(pos.z) : '';
    const key = selected + '/' + vehicle + '/' + !!pos + cell;
    if (state.lensFocus !== key) {
        state.lensFocus = key;
        const focus = new Set([selected, vehicle]);
        if (vehicle.startsWith('car-'))
            for (const id of state.snapshot.cars[+vehicle.slice(4)]?.occupants ?? []) focus.add('person-' + id);
        populate(state, focus, pos);
    }
    if (pos && state.focusIndex >= 0) {
        const attr = state.debugGroup.geometry.attributes.ends;
        attr.setXYZW(state.focusIndex, pos.x,pos.z,pos.x,pos.z);
        attr.addUpdateRange(state.focusIndex * 4, 4);
        if (state.trackedRange >= 0) {
            attr.setXYZW(state.trackedRange, pos.x,pos.z,pos.x,pos.z);
            attr.addUpdateRange(state.trackedRange * 4, 4);
        }
        attr.needsUpdate = true;
    }
    state.debugGroup.material.uniforms.pixel.value =
        (state.camera.top - state.camera.bottom) / (state.renderHeight * state.camera.zoom);
}

const plane = new THREE.Plane(new THREE.Vector3(0,1,0), -.46);
const point = new THREE.Vector3();
export function hideLensTip(state) {
    clearTimeout(state.lensTimer);
    if (state.lensTip) state.lensTip.hidden = true;
}

export function inspectLens(state, event) {
    if (!state.debugGroup) return;
    const rect = state.renderer.domElement.getBoundingClientRect();
    state.pointer.set(2*(event.clientX-rect.left)/rect.width - 1, 1 - 2*(event.clientY-rect.top)/rect.height);
    state.raycaster.setFromCamera(state.pointer, state.camera);
    if (!state.raycaster.ray.intersectPlane(plane, point)) return hideLensTip(state);
    let nearest = Math.max(.6, state.debugGroup.material.uniforms.pixel.value * 6), label;
    for (const item of state.lensLabels) {
        const { x,z,bx,bz,w,h,shape } = item;
        const d = shape < 3 ? distance(point.x,point.z,x,z,bx,bz) :
            shape >= 5 ? Math.hypot(Math.max(0,Math.abs(x-point.x)-w),Math.max(0,Math.abs(z-point.z)-h)) :
            Math.min(Math.abs(Math.hypot(x-point.x,z-point.z)-w),Math.hypot(x-point.x,z-point.z));
        if (d <= nearest) { nearest = d; label = item.label; }
    }
    if (!label) return hideLensTip(state);
    const tip = state.lensTip ??= state.container.appendChild(document.createElement('div'));
    tip.className = 'lens-tip';
    tip.hidden = false;
    tip.textContent = label;
    tip.style.left = Math.max(6, Math.min(innerWidth-tip.offsetWidth-6, event.clientX+12)) + 'px';
    tip.style.top = Math.max(6, event.clientY-tip.offsetHeight-12) + 'px';
    if (event.pointerType !== 'mouse') {
        clearTimeout(state.lensTimer);
        state.lensTimer = setTimeout(() => hideLensTip(state), 3200);
    }
}
