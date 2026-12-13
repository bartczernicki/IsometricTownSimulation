export async function runExactGeometryChecks() {
    const THREE = await import('three');
    const { RoundedBoxGeometry } = await import('three/addons/geometries/RoundedBoxGeometry.js');
    const { indexExactVertices } = await import('/js/world.js');
    const original = new RoundedBoxGeometry(1, 1, 1, 2, .08);
    const indexed = indexExactVertices(new RoundedBoxGeometry(1, 1, 1, 2, .08));
    const attributes = Object.keys(original.attributes);
    for (const name of attributes) {
        const source = original.attributes[name], target = indexed.attributes[name];
        const a = new Uint32Array(source.array.buffer, source.array.byteOffset, source.array.length);
        const b = new Uint32Array(target.array.buffer, target.array.byteOffset, target.array.length);
        for (let i = 0; i < source.count; i++) for (let c = 0; c < source.itemSize; c++)
            if (a[i * source.itemSize + c] !== b[indexed.index.getX(i) * target.itemSize + c])
                throw new Error(`Expanded ${name} differs at ${i}:${c}`);
    }
    if (indexed.index.count !== original.attributes.position.count ||
        indexed.attributes.position.count >= original.attributes.position.count ||
        JSON.stringify(indexed.groups) !== JSON.stringify(original.groups)) throw new Error('Index, groups or reduction incorrect');
    const renderer = new THREE.WebGLRenderer({ preserveDrawingBuffer: true });
    renderer.setSize(96, 96);
    const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(45, 1, .1, 100);
    camera.position.set(3, 3, 5); camera.lookAt(0, 0, 0);
    scene.add(new THREE.HemisphereLight('#d9e9dc', '#98866c', 2));
    const sun = new THREE.DirectionalLight('#fff0cb', 3); sun.position.set(-5, 9, 5); scene.add(sun);
    const material = new THREE.MeshStandardMaterial({ color: '#b17454', roughness: .8 });
    const mesh = new THREE.Mesh(original, material); scene.add(mesh);
    const pixels = () => {
        renderer.render(scene, camera);
        const data = new Uint8Array(96 * 96 * 4);
        renderer.getContext().readPixels(0, 0, 96, 96, renderer.getContext().RGBA, renderer.getContext().UNSIGNED_BYTE, data);
        return data;
    };
    const baseline = pixels(); mesh.geometry = indexed; const after = pixels();
    if (!baseline.every((value, i) => value === after[i])) throw new Error('Indexing changed rendered pixels.');
    const result = { verticesBefore: original.attributes.position.count, verticesAfter: indexed.attributes.position.count,
        triangles: indexed.index.count / 3, expandedAttributesBitExact: true, pixelsExact: true };
    renderer.dispose(); original.dispose(); indexed.dispose(); material.dispose();
    return result;
}
