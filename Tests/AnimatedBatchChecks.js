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
    batches.group.children.forEach(instance => instance.dispose());
    geometry.dispose(); materials.forEach(mat => mat.dispose());
    return { assertions, steps: 120, exactFloat32Matrices: true, unchangedUploadsSkipped: true };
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
