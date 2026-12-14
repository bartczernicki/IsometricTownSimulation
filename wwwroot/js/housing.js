import * as THREE from 'three';

// All the homes share a single pane geometry and material. The room index in
// the simulation is also the window's instance index, independent of the floor
// or which way the wall faces.
export function createHousing(world, { box, cylinder, sphere, beam, canvasTexture }) {
    world.balconies = new Map();
    const pane = new THREE.BoxGeometry(1, 1, .075);
    const shade = canvasTexture(96, 144, (ctx, w, h) => {
        const light = ctx.createRadialGradient(w * .52, h * .65, 5, w / 2, h / 2, h * .78);
        light.addColorStop(0, '#fff9ec');
        light.addColorStop(.6, '#f3dabe');
        light.addColorStop(1, '#a66a47');
        ctx.fillStyle = light;
        ctx.fillRect(0, 0, w, h);
        // A short valance and gathered curtains against the light.
        ctx.fillStyle = 'rgba(72,41,25,.3)';
        ctx.fillRect(0, 0, w, h * .12);
        for (const side of [0, w]) {
            ctx.beginPath();
            ctx.moveTo(side, 0);
            ctx.lineTo(side ? w * .72 : w * .28, 0);
            ctx.quadraticCurveTo(side, h * .7, side ? w * .84 : w * .16, h);
            ctx.lineTo(side, h);
            ctx.fill();
        }
    });
    const glass = new THREE.MeshStandardMaterial({
        roughness: .4, emissive: '#fffaea', emissiveIntensity: 1.55, emissiveMap: shade
    });
    // The blue panes reflect the sky. Only occupied, awake rooms emit light.
    glass.onBeforeCompile = shader => {
        shader.fragmentShader = shader.fragmentShader
            .replace('#include <color_fragment>', `#include <color_fragment>
                float lampOn = step(.5, vColor.r);
                diffuseColor.rgb = mix(vec3(.16, .285, .28), diffuseColor.rgb, lampOn);`)
            .replace('#include <emissivemap_fragment>', `#include <emissivemap_fragment>
                totalEmissiveRadiance *= vColor.rgb * lampOn;`);
    };
    glass.customProgramCacheKey = () => 'occupied-home-windows-v4';
    const dark = new THREE.Color('#263f40');
    const dummy = new THREE.Object3D();

    function rooms(building, id, count) {
        const windows = new THREE.InstancedMesh(pane, glass, count);
        world.dynamic.add(windows);
        world.apartments.set(id, { windows, occupied: 0, sleeping: 0, lit: 0 });
        let unit = 0;
        return (x, y, z, width, height, wall = building) => {
            dummy.position.set(x, y, z);
            dummy.scale.set(width, height, 1);
            dummy.updateMatrix();
            windows.setMatrixAt(unit, dummy.matrix.premultiply(wall.matrixWorld));
            windows.setColorAt(unit, dark);
            if (++unit === count) windows.computeBoundingSphere();
        };
    }

    const limestone = '#e4c99e', trim = '#f2dfb9', iron = '#344f4e', copper = '#52766b';
    function balcony(p, id, index, floor) {
        const deck = new THREE.Group();
        deck.position.set(0, floor, 5);
        p.add(deck);
        box(deck, limestone, 0, -.11, .88, 4.4, .22, 1.81);
        box(deck, copper, 0, -.12, 1.8, 4.4, .085, .045);
        for (const x of [-2.06, 2.06]) {
            beam(deck, iron, [x, -.83, .04], [x, -.22, 1.33], .049);
            box(deck, iron, x, .93, .9, .073, .085, 1.68);
            for (let i = 1; i <= 5; i++)
                box(deck, iron, x, .47, i * .34, .046, .94, .046);
            sphere(deck, '#d8ae64', x, 1.01, 1.7, .075);
        }
        for (const y of [.12, .93]) box(deck, iron, 0, y, 1.7, 4.22, .079, .078);
        for (let i = -6; i <= 6; i++) box(deck, iron, i * .295, .48, 1.7, .037, .9, .041);

        // Leave the middle of the gallery free for the resident.
        const edge = index ? -1.34 : 1.34;
        cylinder(deck, iron, edge, .32, .87, .047, .65);
        cylinder(deck, iron, edge, .035, .87, .25, .061);
        cylinder(deck, '#af754f', edge, .66, .87, .41, .07);
        box(deck, '#dfd2aa', edge, .72, .87, .42, .05, .26, .28);
        box(deck, iron, edge, .749, .87, .065, .012, .26, .28);
        cylinder(deck, '#ae6445', -edge, .24, 1.1, .28, .48);
        cylinder(deck, '#cb815c', -edge, .46, 1.1, .315, .1);
        for (const side of [-1, 0, 1]) {
            sphere(deck, '#50744b', -edge + .19 * side, .69, 1.1, .22, .24, .2);
            sphere(deck, index ? '#f1bd65' : '#d66458', -edge + .19 * side,
                .96 - Math.abs(side) * .08, 1.16, .105);
        }
        const point = deck.localToWorld(new THREE.Vector3(0, 0, 1.25));
        world.balconies.set(id + '/' + index, { x: point.x, y: point.y, z: point.z, yaw: p.rotation.y });
    }

    function court(p, id, streetSide, freestanding) {
        const addPane = rooms(p, id, 48);
        // Spread the twelve windows on each floor over the exposed walls.
        // Paired buildings have a blind party wall across their narrow alley.
        const counts = freestanding ? [4, 3, 2, 3] : [4, 4, 4];
        const walls = counts.map((count, index) => {
            const broad = index % 2 === 1;
            const wall = new THREE.Group();
            wall.rotation.y = Math.PI / 2 * streetSide * index;
            p.add(wall);
            wall.updateWorldMatrix(true, false);
            if (broad) {
                for (const y of [3.56, 15.8]) box(wall, limestone, 0, y, 2.81, 10, .22, .22);
                for (const x of [-3.93, 3.93]) box(wall, limestone, x, 1.77, 2.77, .5, 3.41, .17);
                for (const x of [-2.35, 0, 2.35]) {
                    box(wall, limestone, x, 1.63, 2.76, 1.46, .91, .08);
                    box(wall, iron, x, 1.63, 2.808, 1.28, .73, .03);
                    for (const y of [1.42, 1.63, 1.84]) box(wall, copper, x, y, 2.84, 1.23, .08, .04);
                }
            }
            const pitch = broad ? (count === 3 ? 2.87 : 2.21) : (count === 2 ? 2.23 : 1.16);
            return { wall, broad, count, pitch };
        });
        // Interleave sides and floors so a smaller town still has neighbors
        // on every level and the address-to-window mapping remains stable.
        for (let column = 0; column < 4; column++) for (let level = 0; level < 4; level++) {
            const floor = 3.9 + level * 3;
            for (const { wall, broad, count, pitch } of walls) {
                if (column >= count) continue;
                const frenchDoor = wall === walls[0].wall && level % 2 === 0 && (column === 1 || column === 2);
                const x = (column - (count - 1) / 2) * pitch;
                const y = floor + (frenchDoor ? 1.2 : 1.42), z = broad ? 2.81 : 5.1;
                const w = broad || count === 2 ? 1.24 : .84, h = frenchDoor ? 2.28 : 1.72;
                box(wall, trim, x, y, z, w + .17, h + .21, .15);
                addPane(x, y, z + .1, w, h, wall);
                box(wall, trim, x, y + .05, z + .15, w, .055, .05);
                if (broad || frenchDoor) box(wall, trim, x, y, z + .15, .05, h, .05);
                if (!frenchDoor) box(wall, limestone, x, y - h / 2 - .115, z + .082, w + .26, .14, .31);
            }
        }
        balcony(p, id, 0, 3.9);
        balcony(p, id, 1, 9.9);
    }

    return { rooms, court };
}
