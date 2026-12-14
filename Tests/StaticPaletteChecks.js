import * as THREE from 'three';

export async function runStaticPaletteChecks() {
    const { world } = window.__renderState();
    const sources = new Map();
    const previous = new Set();
    const matrix = new THREE.Matrix4(), color = new THREE.Color();
    const key = (mesh, transform) => [mesh.geometry.id, mesh.castShadow, ...transform.elements.map(Math.fround)].join('/');
    let count = 0, painted = 0;
    world.statics.traverse(mesh => {
        if (!mesh.isMesh || Array.isArray(mesh.material)) return;
        const id = key(mesh, mesh.matrixWorld);
        if (!sources.has(id)) sources.set(id, []);
        sources.get(id).push(mesh.material);
        previous.add(mesh.geometry.id + '/' + mesh.material.id);
        count++;
    });
    for (const batch of world.staticBatches.children) {
        for (let i = 0; i < batch.count; i++) {
            batch.getMatrixAt(i, matrix);
            const id = key(batch, matrix);
            const list = sources.get(id);
            if (!list) throw new Error('Changed geometry or shadow flags');
            if (batch.instanceColor) batch.getColorAt(i, color);
            const index = list.findIndex(mat => {
                if (!batch.instanceColor) return mat === batch.material;
                if (mat === world.roadMaterial || mat.map || mat.emissive.getHex() || mat.transparent ||
                    mat.roughness !== batch.material.roughness || mat.metalness !== batch.material.metalness) return false;
                return ['r','g','b'].every(c => Math.abs(mat.color[c] - color[c] * batch.material.color[c]) < 1e-6);
            });
            if (index < 0) throw new Error('Lost color or mutable material at ' + id);
            list.splice(index, 1);
            if (batch.instanceColor) painted++;
        }
    }
    if ([...sources.values()].some(group => group.length) || !painted || world.drawBatches >= previous.size)
        throw new Error('Missing mesh or no reduction in static draws');
    return { count, painted, previous:previous.size, batches:world.drawBatches };
}
