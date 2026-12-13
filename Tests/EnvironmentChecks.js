export async function runEnvironmentChecks() {
    const THREE = await import('three');
    const { updateSnapshotEnvironment } = await import('/js/town.js');
    const windows = new THREE.InstancedMesh(new THREE.BoxGeometry(), new THREE.MeshBasicMaterial(), 36);
    const story = { id: 'home-3' }, door = { position: { x: 2, z: 3 } };
    const apartment = { windows };
    const world = { apartments: new Map([['home-3', apartment]]), storiesById: new Map([['home-3', story]]), doors: [door] };
    const room = (unit, occupied, sleeping, lit) => ({ placeId: 'home-3', unit, occupied, sleeping, lit });
    const snapshot = { apartments: [room(3, true, false, true), room(4, true, true, false)],
        neighbors: [{ active: true, x: 2, z: 3, state: 'Entering the shop' }] };
    const check = (v, message) => { if (!v) throw new Error(message); };
    const read = unit => { const color = new THREE.Color(); windows.getColorAt(unit, color); return color; };
    const same = (actual, hex) => {
        const expected = new THREE.Color(hex);
        return actual.r === Math.fround(expected.r) && actual.g === Math.fround(expected.g) && actual.b === Math.fround(expected.b);
    };
    updateSnapshotEnvironment(world, snapshot);
    check(same(read(3), '#efbb65') && same(read(4), '#263f40'), 'Lit and sleeping colors');
    check(story.status === '2 home · 1 asleep · 1 lit windows' && door.customer, 'Occupancy and door state');
    const version = windows.instanceColor.version;
    updateSnapshotEnvironment(world, snapshot);
    check(windows.instanceColor.version === version, 'Unchanged snapshot colors uploaded again');
    updateSnapshotEnvironment(world, { apartments: [room(3, true, true, false)], neighbors: [] });
    check(same(read(3), '#263f40') && !door.customer, 'Sleep/door state transitions');
    check(windows.instanceColor.version === version + 1, 'Changed color not uploaded');

    const renderer = new THREE.WebGLRenderer({ preserveDrawingBuffer: true });
    renderer.setSize(96, 96);
    const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(45, 1, .1, 100);
    camera.position.set(3, 3, 5); camera.lookAt(0, 0, 0);
    const material = new THREE.MeshStandardMaterial({ color: '#b17454', roughness: .8 });
    const geometry = new THREE.BoxGeometry(2, 2, 2), mesh = new THREE.Mesh(geometry, material);
    scene.add(mesh, new THREE.HemisphereLight('#d9e9dc', '#98866c', 2.25));
    const sun = new THREE.DirectionalLight('#fff0cb', 3.5); sun.position.set(-5, 9, 5); scene.add(sun);
    const lamps = Array.from({ length: 20 }, (_, i) => {
        const light = new THREE.PointLight('#ffcb74', 0, 13, 2);
        light.position.set(i % 5 - 2, 3, Math.floor(i / 5) - 2); scene.add(light); return light;
    });
    const pixels = () => {
        renderer.render(scene, camera);
        const data = new Uint8Array(96 * 96 * 4);
        renderer.getContext().readPixels(0, 0, 96, 96, renderer.getContext().RGBA, renderer.getContext().UNSIGNED_BYTE, data);
        return data;
    };
    const daylight = pixels(); lamps.forEach(l => { l.visible = false; });
    const culledDaylight = pixels();
    check(daylight.every((value, i) => value === culledDaylight[i]), 'Zero-light culling changed daylight pixels');
    lamps.forEach(l => { l.intensity = 4; l.visible = true; });
    const evening = pixels(); lamps.forEach(l => { l.visible = false; }); pixels();
    lamps.forEach(l => { l.visible = true; }); const restored = pixels();
    check(evening.every((value, i) => value === restored[i]), 'Restored night lighting changed pixels');
    check(evening.some((value, i) => value !== daylight[i]), 'Night-light fixture is ineffective');
    renderer.dispose(); geometry.dispose(); material.dispose(); windows.geometry.dispose(); windows.material.dispose();
    return { apartmentTransitions: true, unchangedUploadsSkipped: true, doorTransitions: true,
        daylightPixelsExact: true, restoredNightPixelsExact: true };
}
