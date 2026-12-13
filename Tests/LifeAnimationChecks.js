export async function runLifeAnimationChecks(referenceSource) {
    const THREE = await import('three');
    const { createWorld } = await import('/js/world.js');
    const current = await import('/js/life.js');
    const source = referenceSource
        .replaceAll("'./world.js'", JSON.stringify(new URL('/js/world.js', location.href).href))
        .replaceAll("'./gpu-rain.js'", JSON.stringify(new URL('/js/gpu-rain.js', location.href).href));
    const url = URL.createObjectURL(new Blob([source], { type: 'text/javascript' }));
    const reference = await import(url);
    URL.revokeObjectURL(url);
    const snapshot = structuredClone(maplewood.agents());
    snapshot.neighbors = snapshot.neighbors.slice(0, 30);
    snapshot.cars = snapshot.cars.slice(0, 12);
    const make = implementation => {
        const scene = new THREE.Scene(), world = createWorld(scene, snapshot.layout);
        const life = implementation.createLife(world, structuredClone(snapshot));
        return { scene, world, life };
    };
    const a = make(reference), b = make(current);
    for (const simulation of [a, b]) {
        const first = simulation.world.selectable[0];
        simulation.world.register(new THREE.Group(), { id: first.id });
        if (simulation.world.storiesById.get(first.id) !== first) throw new Error('Duplicate story lookup must retain first registration');
        if (!simulation.world.selectable.every(item => simulation.world.storiesById.get(item.id) ===
            simulation.world.selectable.find(candidate => candidate.id === item.id)))
            throw new Error('Story index differs from ordered lookup');
    }
    let nodesCompared = 0, instanceValuesCompared = 0;
    const compare = (left, right) => {
        const exact = (x, y) => x === y || (Number.isNaN(x) && Number.isNaN(y));
        const vector = (x, y) => x.length === y.length && x.every((v, i) => exact(v, y[i]));
        if (left.type !== right.type || left.visible !== right.visible ||
            !vector(left.position.toArray(), right.position.toArray()) ||
            !vector(left.quaternion.toArray(), right.quaternion.toArray()) ||
            !vector(left.scale.toArray(), right.scale.toArray()) ||
            left.children.length !== right.children.length) throw new Error(`Animation transform mismatch at node ${nodesCompared}`);
        nodesCompared++;
        if (left.isInstancedMesh) {
            if (left.count !== right.count || !vector(left.instanceMatrix.array, right.instanceMatrix.array))
                throw new Error(`Animation instance mismatch at node ${nodesCompared}`);
            instanceValuesCompared += left.instanceMatrix.array.length;
        }
        left.children.forEach((child, i) => compare(child, right.children[i]));
    };
    const states = ['walking', 'talking', 'seated', 'repairing', 'Delivering a letter', 'sweeping', 'watering', 'directing'];
    for (let step = 0; step < 24; step++) {
        const input = structuredClone(snapshot);
        input.elapsed = Math.floor(step / 3) * .17;
        input.neighbors.forEach((person, i) => {
            person.active = true; person.inside = false; person.vehicleId = null;
            person.walking = step % 4 === 0;
            person.state = states[(step + i) % states.length];
            person.phase = Math.floor(step / 3) * .21 + i * .1;
            person.actionProgress = (step % 10) / 10;
        });
        for (const simulation of [a, b]) {
            simulation.life.applySnapshot(structuredClone(input));
            if (step % 2) simulation.life.applyWorkerPoses(input.neighbors.map(person => ({
                id: person.id, phase: person.phase, leg0: .1, leg1: -.1, arm0: -.2, arm1: .2, torsoY: .89, headY: .03, headZ: -.01
            })));
            simulation.life.animate(1 / 120, step / 120, .25);
        }
        compare(a.world.dynamic, b.world.dynamic);
    }
    a.life.dispose(); b.life.dispose();
    return { frames: 24, nodesCompared, instanceValuesCompared, exactTransforms: true };
}
