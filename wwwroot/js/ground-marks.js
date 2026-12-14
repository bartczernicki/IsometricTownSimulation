import * as THREE from 'three';
import { canvasTexture } from './world.js';

// A low, irregular splash with a darker wet edge and scattered droplets.
// The whole pool shares one map and each patch can fade independently.
function splashMap() {
    return canvasTexture(128, 64, ctx => {
        const blobs = [[61,32,32,17], [82,38,17,12], [37,24,14,9], [71,17,14,8], [56,45,13,8],
            [25,40,6,4], [15,31,3,2], [43,9,4,2], [92,14,3,2], [106,22,5,3], [114,39,3,2], [77,55,4,2]];
        const spot = (x, y, w, h) => {
            ctx.beginPath();
            ctx.ellipse(x, y, w, h, .4 * Math.sin(x), 0, Math.PI * 2);
            ctx.fill();
        };
        for (const rim of [2, 0]) {
            ctx.fillStyle = rim ? '#625427c9' : '#b1a75a';
            for (const [x, y, w, h] of blobs) spot(x, y, w + rim, h + rim);
        }
        for (let i = 0; i < 19; i++) {
            ctx.fillStyle = i % 3 ? '#d6c470' : '#8d813c';
            spot(61 + 25 * Math.sin(i * 4), 32 + 11 * Math.cos(i * 7), 1 + i % 3, 1.4);
        }
    });
}

export function createGroundMarks(world) {
    const meshes = [];
    const geometry = new THREE.PlaneGeometry(1.12, .56).rotateX(-Math.PI / 2);
    const map = splashMap();
    function apply(marks) {
        const count = marks?.length ?? 0;
        for (let i = 0; i < count; i++) {
            if (!meshes[i]) {
                const material = new THREE.MeshStandardMaterial({
                    map, emissive: '#342d0d', roughness: .55, transparent: true, depthWrite: false
                });
                const mesh = new THREE.Mesh(geometry, material);
                mesh.raycast = () => {};
                world.dynamic.add(mesh);
                meshes.push(mesh);
            }
            const mesh = meshes[i], mark = marks[i];
            mesh.position.set(mark.x, .438, mark.z);
            mesh.rotation.y = (mark.id % 2) * Math.PI + .08 * Math.sin(mark.id);
            mesh.material.opacity = mark.opacity;
            mesh.visible = true;
        }
        for (let i = count; i < meshes.length; i++) meshes[i].visible = false;
    }
    return { meshes, apply };
}
