export async function runExpansionChecks() {
    const town = window.__renderState(), { life, world } = town;
    const assert = (ok, text) => { if (!ok) throw new Error(text); };
    const waitFor = async fn => {
        const end = performance.now() + 10000;
        while (!fn()) {
            assert(performance.now() < end, 'Town did not settle');
            await new Promise(resolve => setTimeout(resolve, 40));
        }
    };
    if (!town.snapshot.paused) document.querySelector('.view-dock button').click();
    await waitFor(() => town.snapshot.paused);
    const { updateStreetLife } = await import('/js/street-life.js');
    assert(world.layout.extensions.length === 4 && world.layout.removedCrossings.length === 14, 'Wrong road layout');
    const { roadX, roadZ, extensions, sidewalkEnds, removedCrossings } = world.layout;
    const junctions = roadZ.flatMap(z => roadX.map(x => ({ x, z }))).concat(extensions);
    const stripes = world.statics.children.filter(o => o.position.y === .431 && o.material?.color.getHex() === 0xe6ddba);
    const caps = world.statics.children.filter(o => o.position.y === .24 && (o.scale.x === 7.2 || o.scale.z === 7.2));
    assert(sidewalkEnds.length === 24, 'Missing sidewalk ends');
    for (const [node, { x, z }] of junctions.entries()) {
        for (const [edge, [dx,dz]] of [[0,-1],[1,0],[0,1],[-1,0]].entries()) {
            const matches = arm => arm.node === node && arm.edge === edge;
            const onArm = ({ position: p }) => Math.abs(p.x - x - dx * 4.1) < 3 && Math.abs(p.z - z - dz * 4.1) < 3;
            const sidewalk = sidewalkEnds.some(matches);
            const marked = !sidewalk && !removedCrossings.some(matches);
            if (x < roadX[0] || x > roadX.at(-1)) assert(!marked, 'Unexpected crossing on a tunnel loop');
            assert(stripes.filter(onArm).length === (marked ? 7 : 0), 'Wrong stripes at ' + [node, edge]);
            assert(caps.some(onArm) === sidewalk, 'Wrong pavement at ' + [node, edge]);
        }
    }
    assert(world.signals.length === 4, 'Missing signals');
    const phases = ['east-amber', 'clear', 'east-west', 'north-south'];
    updateStreetLife(world, { ...town.snapshot, signals: phases }, town.night);
    world.signals.forEach((s,i) => s.walk.forEach(([stop, walk], j) => {
        const admitted = phases[i] === (j ? 'east-west' : 'north-south');
        assert((walk.color.r > 1) === admitted && (stop.color.r > 1) !== admitted, 'Pedestrian signal failed');
    }));
    updateStreetLife(world, town.snapshot, town.night);
    const clock = document.querySelector('#time');
    clock.value = '14';
    clock.dispatchEvent(new Event('input', { bubbles: true }));
    await waitFor(() => town.snapshot.time === 14);
    const dancers = town.snapshot.neighbors.filter(n => n.activity === 'studio' && n.interaction?.kind === 'swingdance');
    assert(dancers.length === 6 && dancers.every(n => life.people[n.id].group.visible), 'Studio did not fill');
    const { brigade } = life;
    assert(brigade.crew.length === 4 && brigade.trucks.length === 2, 'Missing firefighters or truck');
    const snapshot = town.snapshot;
    const fire = { site:'home-6', unit: 0, age: 45, balcony: 0, rescue: 8, water: .13,
        engines: [52.6,58.75].map(z => ({ x:21.65, z, yaw:Math.PI, velocity:0, door:1, duty:'On scene' })) };
    town.snapshot = { ...snapshot, fire };
    life.applySnapshot(town.snapshot);
    life.animate(.35, 0, 0);
    town.dynamicModels.update();
    assert(brigade.fx.root.parent === world.dynamic, 'The particle effects were detached during batching');
    assert(brigade.fx.root.visible && brigade.fx.ladder.visible && brigade.fx.ladder.scale.y > 9, 'Missing ladder');
    assert(brigade.fx.root.children.filter(o => o.isInstancedMesh && o.count > 0).length === 3, 'Missing fire, smoke or water');
    town.snapshot = { ...snapshot, fire: { ...fire, balcony: -1, rescue: 0 } };
    life.applySnapshot(town.snapshot);
    life.animate(.35, 0, 0);
    assert(brigade.fx.root.visible && !brigade.fx.ladder.visible, 'Ladder deployed at an empty building');
    town.snapshot = snapshot;
    life.applySnapshot(snapshot);
    life.animate(.35, 0, 0);
    assert(!brigade.fx.root.visible && world.bayDoors.every(d => d.scale.y === 1), 'Fire did not reset');
    document.querySelector('.icon-button').click();
    const canvas = town.renderer.domElement;
    const THREE = await import('three');
    // Both faces of the platform should present the same plaque, reading
    // left to right from outside the town even after static batching.
    const plaques = [1, -1].map(side => {
        const z = world.layout.centerZ + side * (world.layout.depth / 2 + 1);
        const eye = new THREE.Vector3(9 + 5 * side, -2.5, z);
        const ray = new THREE.Raycaster(eye, new THREE.Vector3(0, 0, -side), 0, 2);
        const [hit] = ray.intersectObject(world.staticBatches);
        assert(hit?.uv.x > .5 && hit.object.material.map, 'Missing or reversed platform plaque');
        return hit.object.material.map;
    });
    assert(plaques[0] === plaques[1], 'Mismatched platform plaques');
    const studio = world.interiors.get('studio');
    assert(studio.glass.transparent && studio.glass.opacity <= .05 && !studio.glass.depthWrite, 'Studio glass is not clear');
    studio.model.updateWorldMatrix(true, true);
    for (const [x, z, nx, nz] of [[1.6, 5, 0, -1], [1.6, -5, 0, 1], [-8, 1.2, 1, 0], [8, 1.2, -1, 0]]) {
        const eye = studio.model.localToWorld(new THREE.Vector3(x, 2, z));
        const axis = new THREE.Vector3(nx, 0, nz).transformDirection(studio.model.matrixWorld);
        const hits = new THREE.Raycaster(eye, axis, 0, 2.5).intersectObject(studio.model, true);
        assert(hits.length && hits.every(hit => hit.object.material === studio.glass), 'Blocked studio window at ' + [x,z]);
    }
    for (const id of ['firehouse', 'studio']) {
        const room = world.interiors.get(id);
        maplewood.camera(id);
        await waitFor(() => !town.viewTween);
        const rect = canvas.getBoundingClientRect();
        const pointer = { pointerType:'mouse', isPrimary:true, pointerId:1, buttons:0,
            clientX:rect.left + rect.width * .59, clientY:rect.top + rect.height * .43 };
        assert(document.elementFromPoint(pointer.clientX, pointer.clientY) === canvas, 'Pointer blocked at ' + id);
        canvas.dispatchEvent(new PointerEvent('pointermove', pointer));
        await waitFor(() => room.progress === 1 && !document.querySelector('.building-tip').hidden);
        assert(room.parts.length > 0 && !room.lid.visible && room.pad.visible && room.display.visible, 'No cutaway at ' + id);
        const tip = document.querySelector('.building-tip').textContent;
        if (id === 'firehouse')
            assert(tip.includes('4 firefighters') && world.bayDoors.every(d => !d.visible) &&
                brigade.crew.every(p => p.group.visible) && brigade.trucks.every(t => t.group.visible), 'Fire station crew hidden');
        else assert(tip.includes('6 inside') && dancers.every(n => life.people[n.id].group.visible), 'Missing studio dancers');
        canvas.dispatchEvent(new PointerEvent('pointerleave', pointer));
        await waitFor(() => !room.revealed && room.lid.visible && world.bayDoors.every(d => d.visible));
        const select = document.querySelector('.places-control select');
        select.value = id;
        select.dispatchEvent(new Event('change', {bubbles:true}));
        await waitFor(() => town.visits.pinned === id && !town.viewTween && room.progress === 1);
        if (id === 'firehouse') {
            assert(town.selection.position.z > room.box.max.z, 'Selection marker covers the engine');
            document.querySelector('.town-return').click();
            await waitFor(() => !town.visits.room && !town.viewTween);
        }
    }
    return { signals: world.signals.length, dancers: dancers.length, crew: brigade.crew.length };
}
