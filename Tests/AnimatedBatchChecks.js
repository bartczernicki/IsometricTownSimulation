export async function runAnimatedBatchChecks() {
    const THREE = await import('three');
    const { batchAnimatedModels } = await import('/js/life.js');
    const scene = new THREE.Scene(), roots = [new THREE.Group(), new THREE.Group()];
    const geometry = new THREE.BoxGeometry(), materials = [new THREE.MeshBasicMaterial(), new THREE.MeshBasicMaterial()];
    const joints = [], parts = [];
    for (const root of roots) {
        scene.add(root);
        for (let i = 0; i < 4; i++) {
            const joint = new THREE.Group(); root.add(joint); joints.push(joint);
            for (let j = 0; j < 3; j++) {
                const part = new THREE.Mesh(geometry, materials[j % 2]);
                part.position.set(i, j, .2); joint.add(part); parts.push(part);
            }
        }
    }
    const batches = batchAnimatedModels(scene, roots);
    let assertions = 0;
    const check = condition => { assertions++; if (!condition) throw new Error(`Animated batch parity failed at assertion ${assertions}.`); };
    const compare = () => {
        batches.update();
        roots.forEach(root => root.updateMatrixWorld(true));
        for (const instance of batches.group.children) {
            const expected = batches.sources.filter(object => {
                if (object.material !== instance.material || object.geometry !== instance.geometry) return false;
                for (let current = object; current; current = current.parent) if (!current.visible) return false;
                return true;
            });
            check(instance.count === expected.length);
            check(instance.visible === (expected.length > 0));
            const matrix = new THREE.Matrix4();
            for (let i = 0; i < expected.length; i++) {
                instance.getMatrixAt(i, matrix);
                const oracle = new Float32Array(expected[i].matrixWorld.elements);
                check(matrix.elements.every((value, k) => value === oracle[k]));
            }
        }
    };
    compare();
    for (let step = 0; step < 120; step++) {
        const part = parts[step % parts.length], joint = joints[step % joints.length];
        roots[step % roots.length].position.x = Math.sin(step * .1);
        joint.rotation.z = step * .13; joint.visible = step % 7 !== 0;
        part.scale.y = .5 + step % 4; part.visible = step % 5 !== 0;
        roots[1].visible = step % 9 !== 0;
        compare();
    }
    roots.forEach(root => { root.visible = true; }); joints.forEach(joint => { joint.visible = true; });
    parts.forEach(part => { part.visible = true; });
    compare();
    roots[1].visible = false; compare();
    joints[4].position.x += 3; joints[4].visible = false; parts[12].rotation.y += .5;
    compare();
    roots[1].visible = true; compare();
    joints[4].visible = true; compare();
    parts[0].visible = true; parts[2].visible = false; compare();
    parts[0].visible = false; parts[2].visible = true; compare();
    parts[0].visible = true; parts[2].visible = false; compare();
    parts[0].visible = false; compare();
    joints[0].position.x += 7; batches.update();
    batches.update();
    parts[0].visible = true; compare();
    parts[0].matrixAutoUpdate = false;
    parts[0].matrix.makeTranslation(4, 3, 2);
    compare();
    parts[0].matrix.makeRotationX(.7);
    compare();
    parts[0].matrixAutoUpdate = true;
    compare();
    const versions = batches.group.children.map(instance => instance.instanceMatrix.version);
    batches.update();
    batches.group.children.forEach((instance, i) => check(instance.instanceMatrix.version === versions[i]));
    // Each joint has one mesh using the second material. Simulate a draw
    // consuming its ranges, then move two distinct slots before the next draw.
    const matrices = batches.group.children.find(mesh => mesh.material === materials[1]).instanceMatrix;
    matrices.clearUpdateRanges();
    parts[4].position.x += 2; batches.update();
    check(matrices.updateRanges.length === 1 && matrices.updateRanges[0].start === 16 && matrices.updateRanges[0].count === 16);
    parts[19].position.x += 2; batches.update();
    check(matrices.updateRanges.length === 1 && matrices.updateRanges[0].start === 16 && matrices.updateRanges[0].count === 96);
    matrices.clearUpdateRanges();
    parts[4].visible = false; compare();
    check(matrices.updateRanges.length === 1 && matrices.updateRanges[0].start === 16 && matrices.updateRanges[0].count === 96);
    batches.group.children.forEach(instance => instance.dispose());
    geometry.dispose(); materials.forEach(mat => mat.dispose());
    return { assertions, steps: 120, exactFloat32Matrices: true, unchangedUploadsSkipped: true, ranges: true };
}

export async function runAnimatedPaletteChecks() {
    const THREE = await import('three');
    const { batchAnimatedModels } = await import('/js/life.js');
    const { life } = window.__renderState();
    // Use the real paint and clothing materials on identical geometry. A
    // clipped copy must keep its own draw even if the color is identical.
    const cars = new Set(), clothes = new Set();
    for (const car of life.cars) car.group.traverse(mesh => {
        if (mesh.material?.roughness === .38 && mesh.material.metalness === .18) cars.add(mesh.material);
    });
    for (const person of life.people) clothes.add(person.torso.children[0].material);
    const paint = [...cars].slice(0, 3), cloth = [...clothes].slice(0, 3);
    const clipped = paint[0].clone();
    clipped.clippingPlanes = [new THREE.Plane(new THREE.Vector3(1, 0, 0), 0)];
    const geometry = new THREE.BoxGeometry();
    const roots = [...paint, ...cloth, clipped].map((material, i) => {
        const mesh = new THREE.Mesh(geometry, material); mesh.position.x = i;
        return mesh;
    });
    const batch = batchAnimatedModels(new THREE.Scene(), roots);
    const painted = batch.group.children.filter(mesh => mesh.instanceColor);
    if (paint.length !== 3 || cloth.length !== 3 || batch.count !== 3 || painted.length !== 2 ||
        !batch.group.children.some(mesh => mesh.material === clipped)) throw new Error('Incorrect paint or clipping groups');
    const color = new THREE.Color(), matrix = new THREE.Matrix4();
    const compare = () => {
        batch.update();
        for (const mesh of painted) {
            const expected = roots.filter(part => part.visible && part.material !== clipped &&
                part.material.roughness === mesh.material.roughness && part.material.metalness === mesh.material.metalness);
            if (expected.length !== mesh.count) throw new Error('Wrong paint count');
            expected.forEach((part, i) => {
                mesh.getMatrixAt(i, matrix);
                mesh.getColorAt(i, color);
                if (matrix.elements[12] !== part.position.x ||
                    !['r','g','b'].every(c => Math.abs(part.material.color[c] - color[c] * mesh.material.color[c]) < 1e-6))
                    throw new Error('Paint or transform changed during visibility compaction');
            });
        }
    };
    compare();
    const enamel = painted.find(mesh => mesh.material.metalness === .18);
    enamel.instanceColor.clearUpdateRanges();
    const version = enamel.instanceColor.version;
    roots[1].position.x += 9; compare();
    if (enamel.instanceColor.version !== version) throw new Error('Motion alone uploaded paint');
    roots[1].visible = roots[3].visible = false; compare();
    const range = enamel.instanceColor.updateRanges[0];
    if (range?.start !== 3 || range.count !== 3) throw new Error('Expected exactly one reassigned RGB slot');
    roots[1].visible = roots[3].visible = true; compare();
    batch.group.children.forEach(instance => { instance.dispose(); if (instance.instanceColor) instance.material.dispose(); });
    clipped.dispose(); geometry.dispose();
    return { mixedBatches: painted.length, compactedColors: true };
}

export async function runShadowPassChecks() {
    const THREE = await import('three');
    const { EffectComposer } = await import('three/addons/postprocessing/EffectComposer.js');
    const { RenderPass } = await import('three/addons/postprocessing/RenderPass.js');
    const { SSAOPass } = await import('three/addons/postprocessing/SSAOPass.js');
    const renderer = new THREE.WebGLRenderer({ preserveDrawingBuffer: true });
    renderer.setSize(96, 96); renderer.info.autoReset = false;
    renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    const scene = new THREE.Scene(), camera = new THREE.OrthographicCamera(-3, 3, 3, -3, .1, 20);
    camera.position.set(5, 6, 5); camera.lookAt(0, 0, 0);
    const geometry = new THREE.BoxGeometry(), material = new THREE.MeshStandardMaterial();
    const box = new THREE.Mesh(geometry, material); box.position.y = .5; box.castShadow = true; scene.add(box);
    const floorGeometry = new THREE.PlaneGeometry(8, 8), floor = new THREE.Mesh(floorGeometry, material);
    floor.rotation.x = -Math.PI / 2; floor.receiveShadow = true; scene.add(floor);
    const sun = new THREE.DirectionalLight(0xffffff, 3); sun.position.set(2, 5, 3);
    sun.castShadow = true; sun.shadow.mapSize.set(128, 128); scene.add(sun, new THREE.AmbientLight(0xffffff, .5));
    const composer = new EffectComposer(renderer); composer.addPass(new RenderPass(scene, camera));
    const ao = new SSAOPass(scene, camera, 96, 96); composer.addPass(ao);
    const read = () => {
        const bytes = new Uint8Array(96 * 96 * 4);
        renderer.getContext().readPixels(0, 0, 96, 96, renderer.getContext().RGBA, renderer.getContext().UNSIGNED_BYTE, bytes);
        return bytes;
    };
    const counts = [];
    for (const x of [0, .65]) {
        box.position.x = x;
        renderer.shadowMap.autoUpdate = true; renderer.info.reset(); composer.render();
        const expected = read(), originalCalls = renderer.info.render.calls;
        renderer.shadowMap.autoUpdate = false; renderer.shadowMap.needsUpdate = true;
        renderer.info.reset(); composer.render();
        const actual = read(), optimizedCalls = renderer.info.render.calls;
        if (!actual.every((value, i) => value === expected[i])) throw new Error('Shadow reuse changed framebuffer pixels.');
        if (optimizedCalls >= originalCalls) throw new Error('The duplicate shadow pass was not eliminated.');
        counts.push({ originalCalls, optimizedCalls, exactFramebufferPixels: true });
    }
    composer.dispose(); ao.dispose(); renderer.dispose(); sun.shadow.dispose(); geometry.dispose(); floorGeometry.dispose(); material.dispose();
    return counts;
}

// Rebuild the original parts independently. The shared template must retain
// every position, normal, UV and triangle under the resident's moving head.
export async function runFaceTemplateChecks() {
    const THREE = await import('three');
    const { life } = window.__renderState();
    const shapes = life.people[0].head.children.slice(0, 2).map(m => m.geometry);
    for (const person of life.people)
        if (person.head.children[0].geometry !== shapes[0] || person.head.children[1].geometry !== shapes[1])
            throw new Error('Face geometry must be shared across residents');
    const parts = [
        [[0, 0, 0, .19, .235, .175], [0, -.025, .18, .047, .044, .063],
         [-.18, -.015, 0, .038, .065, .045], [.18, -.015, 0, .038, .065, .045]],
        [[-.067, .026, .158, .018], [.067, .026, .158, .018]]
    ];
    for (const [group, geometry] of shapes.entries()) {
        for (const [part, [x, y, z, sx, sy = sx, sz = sx]] of parts[group].entries()) {
            const original = new THREE.SphereGeometry(1, 16, 12);
            original.scale(sx, sy, sz).translate(x, y, z);
            for (const name of ['position', 'normal', 'uv']) {
                const attribute = original.attributes[name].array;
                if (!attribute.every((v, i) => Math.abs(v - geometry.attributes[name].array[part * attribute.length + i]) < 1e-6))
                    throw new Error('Face shape changed ' + name);
            }
            const offset = original.attributes.position.count * part;
            if (!original.index.array.every((v, i) => geometry.index.array[part * original.index.count + i] === v + offset))
                throw new Error('Face triangles changed');
            original.dispose();
        }
    }
    return { shared: life.people.length, shapeParity: true };
}

// Exercise real rigid parts as their parents bend, rotate, disappear and
// re-enter the compacted batch. Compare against Three's ordinary hierarchy.
export async function runJointChecks() {
    const THREE = await import('three');
    const { batchAnimatedModels, createCharacter, createVehicle } = await import('/js/life.js');
    const world = { dynamic: new THREE.Group(), register() {} };
    const actor = createCharacter(world, { id: 31, role: 'walker' }, false);
    const car = createVehicle(world, 'sedan', 3, true);
    const roots = [actor.group, car.group];
    const batch = batchAnimatedModels(new THREE.Scene(), roots);
    let comparisons = 0;
    for (let i = 0; i < 32; i++) {
        actor.group.position.x = i / 5;
        actor.head.rotation.y = Math.sin(i);
        actor.shins[0].rotation.x = i * .08;
        actor.torso.rotation.z = Math.sin(i / 3);
        actor.elbows[1].rotation.x = Math.cos(i);
        actor.group.visible = i % 5 !== 2;
        for (const part of actor.hat) part.visible = i % 3 !== 0;
        car.group.rotation.y = i / 13;
        for (const wheel of car.wheels) wheel.rotation.x = i * .51;
        batch.update();
        const before = new Map();
        for (const root of roots) root.traverseVisible(o => {
            if (o.isMesh) before.set(o, o.matrixWorld.clone());
        });
        for (const root of roots) root.updateMatrixWorld(true);
        for (const [part,matrix] of before) {
            if (!matrix.equals(part.matrixWorld)) throw new Error('Fixed part drifted from its joint');
            comparisons++;
        }
    }
    return { comparisons };
}
