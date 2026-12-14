import * as THREE from 'three';

// Each type of home shares a single pane geometry and material. The room index in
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
    // Cottages have furnished rooms behind their panes. Use the same
    // per-address lamp colors without obscuring the people behind the sash.
    const cottagePane = new THREE.PlaneGeometry();
    const cottageGlass = glass.clone();
    Object.assign(cottageGlass, { transparent: true, opacity: .21, depthWrite: false,
        emissiveIntensity: .85, onBeforeCompile: glass.onBeforeCompile, customProgramCacheKey: glass.customProgramCacheKey });
    const dark = new THREE.Color('#263f40');
    const dummy = new THREE.Object3D();

    function rooms(building, id, count) {
        const cottage = count === 4;
        const windows = new THREE.InstancedMesh(cottage ? cottagePane : pane, cottage ? cottageGlass : glass, count);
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
    function balcony(p, id, index, floor, front) {
        const deck = new THREE.Group();
        deck.position.set(0, floor, front);
        p.add(deck);
        box(deck, limestone, 0, -.11, .88, 4.4, .22, 1.81);
        box(deck, copper, 0, -.12, 1.8, 4.4, .085, .045);
        for (const x of [-2.06, 2.06]) {
            // Keep even the lowest bracket above a delivery lorry's load.
            beam(deck, iron, [x, -.55, .04], [x, -.22, 1.33], .049);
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

    // The wider courts now have an exposed fourth wall. The shared service
    // stairs give that wall a purpose without inventing extra apartment panes.
    function stairWall(p, side, width, depth) {
        const wall = new THREE.Group();
        wall.rotation.y = -side * Math.PI / 2;
        p.add(wall);
        const z = width / 2;
        // Ground flight beneath the lowest landing.
        for (const offset of [.22, 1.07])
            beam(wall, iron, [1.1, .43, z + offset], [-1.1, 3.9, z + offset], .055);
        beam(wall, iron, [1.1, 1.33, z + 1.07], [-1.1, 4.8, z + 1.07], .05);
        for (let i = 0; i < 14; i++) {
            const x = 1.1 - i * 2.2 / 14, y = .43 + i * 3.47 / 14;
            box(wall, iron, x, y, z + .65, .19, .06, .9);
            if (i % 3 === 0) box(wall, iron, x, y + .45, z + 1.07, .05, .9, .05);
        }
        for (const x of [-depth * .36, depth * .36])
            box(wall, limestone, x, 8, z + .04, .28, 15.8, .08);
        for (let level = 0; level < 4; level++) {
            const floor = 3.9 + level * 3;
            const direction = level % 2 ? 1 : -1;
            const gate = direction * 2;
            box(wall, trim, gate, floor + 1.16, z + .05, 1.3, 2.32, .12);
            box(wall, copper, gate, floor + 1.1, z + .13, 1.12, 2.2, .07);
            for (const y of [1.45, 1.62, 1.79])
                box(wall, iron, gate, floor + y, z + .17, .72, .065, .055);
            box(wall, iron, gate, floor - .07, z + .61, 1.8, .14, 1.23);
            for (const y of [.42, .9]) box(wall, iron, gate, floor + y, z + 1.18, 1.8, .055, .055);
            for (const dx of [-.86, 0, .86]) box(wall, iron, gate + dx, floor + .45, z + 1.18, .052, .92, .052);
            if (level === 3) continue;
            for (const [distance, height] of [[.22, 0], [1.07, 0], [1.07, .9]]) {
                beam(wall, iron, [direction * 1.1, floor + height, z + distance],
                    [-direction * 1.1, floor + 3 + height, z + distance], .048);
            }
            for (let i = 1; i < 12; i++) {
                const x = direction * 1.1 * (1 - i / 6);
                box(wall, iron, x, floor + i * .25, z + .65, .22, .055, .9);
                if (i % 3 === 0) box(wall, iron, x, floor + i * .25 + .45, z + 1.07, .052, .9, .052);
            }
        }
    }

    function court(p, site, streetSide, freestanding) {
        const { id, width, depth } = site;
        const front = depth / 2;
        const addPane = rooms(p, id, 48);
        // Retain the original unit, wall and floor order when spacing out the
        // twelve windows per storey across each building's new dimensions.
        const counts = freestanding ? [4, 3, 2, 3] : [4, 4, 4];
        const walls = counts.map((count, index) => {
            const broad = index % 2 === 1;
            const surface = broad ? width / 2 : front;
            const wall = new THREE.Group();
            wall.rotation.y = Math.PI / 2 * streetSide * index;
            p.add(wall);
            wall.updateWorldMatrix(true, false);
            if (broad) {
                for (const y of [3.56, 15.8]) box(wall, limestone, 0, y, surface + .06, depth, .22, .22);
                for (const x of [-depth * .39, depth * .39]) box(wall, limestone, x, 1.77, surface + .02, .5, 3.41, .17);
                for (const x of [-2.35, 0, 2.35]) {
                    box(wall, limestone, x, 1.63, surface + .01, 1.46, .91, .08);
                    box(wall, iron, x, 1.63, surface + .058, 1.28, .73, .03);
                    for (const y of [1.42, 1.63, 1.84]) box(wall, copper, x, y, surface + .09, 1.23, .08, .04);
                }
            }
            const pitch = ((broad ? depth : width) - 1) / count;
            return { wall, broad, count, pitch, surface };
        });
        // Interleave sides and floors so a smaller town still has neighbors
        // on every level and the address-to-window mapping remains stable.
        for (let column = 0; column < 4; column++) for (let level = 0; level < 4; level++) {
            const floor = 3.9 + level * 3;
            for (const { wall, broad, count, pitch, surface } of walls) {
                if (column >= count) continue;
                const frenchDoor = wall === walls[0].wall && level % 2 === 0 && (column === 1 || column === 2);
                const x = (column - (count - 1) / 2) * pitch;
                const y = floor + (frenchDoor ? 1.2 : 1.42), z = surface + (broad ? .06 : .1);
                const w = Math.min(pitch - .34, 1.36), h = frenchDoor ? 2.28 : 1.72;
                box(wall, trim, x, y, z, w + .17, h + .21, .15);
                addPane(x, y, z + .1, w, h, wall);
                box(wall, trim, x, y + .05, z + .15, w, .055, .05);
                if (broad || frenchDoor) box(wall, trim, x, y, z + .15, .05, h, .05);
                if (!frenchDoor) box(wall, limestone, x, y - h / 2 - .115, z + .082, w + .26, .14, .31);
            }
        }
        if (!freestanding) stairWall(p, streetSide, width, depth);
        balcony(p, id, 0, 3.9, front);
        balcony(p, id, 1, 9.9, front);

        // Mount the brass boxes at the physical delivery stop. The bottom
        // letter slot has the same reach and height as each cottage mailbox.
        const bank = world.layout.mailBanks.find(b => b.home === id);
        const slot = new THREE.Vector3(bank.x, 1.68, bank.z);
        world.mailboxes.push(slot);
        const local = p.worldToLocal(slot.clone());
        for (const side of [-1, 1]) {
            const x = side * Math.abs(local.x);
            box(p, copper, x, local.y + .5, local.z - .23, 1.12, 1.35, .34);
            for (let i = 0; i < 6; i++) {
                box(p, '#c19d65', x, local.y - .03 + .21 * i, local.z - .04, .99, .18, .055);
                box(p, iron, x, local.y + .21 * i, local.z, .73, .032, .025);
            }
        }
    }

    function dryingGreen(p, width, depth, fence) {
        const ground = new THREE.Group();
        ground.position.y = -.45;
        p.add(ground);
        const rear = -depth / 2;
        box(ground, '#80985e', 0, .26, rear - .72, width - .12, .25, 1.27);
        fence(ground, 0, rear - 1.29, width - .15, 0);
        const end = width / 2 - .68;
        const line = rear - .81;
        for (const side of [-1, 1]) {
            cylinder(ground, copper, side * end, 1.89, line, .063, 3.1);
            sphere(ground, limestone, side * end, 3.5, line, .1);
        }
        beam(ground, '#a59a7f', [-end, 3.35, line], [end, 3.35, line], .02);
        const laundry = ['#eee1bd', '#b2c2b0', '#caa69a', '#c1d8dd'];
        for (let k = 0; k < laundry.length; k++) {
            const cloth = new THREE.Group();
            cloth.position.copy(ground.localToWorld(new THREE.Vector3((k - 1.5) * end * .49, 3.35, line)));
            ground.getWorldQuaternion(cloth.quaternion);
            world.dynamic.add(cloth);
            const length = k % 2 ? 1 : 1.26;
            box(cloth, laundry[k], 0, -length / 2, 0, .83, length, .025);
            for (const x of [-.32, .32]) box(cloth, '#c49461', x, 0, 0, .04, .14, .06);
            world.animated.push({ type: 'laundry', object: cloth, phase: k });
        }
    }

    function garden(plan, { tree, flowerBed, lamp, bench, rounded }) {
        const green = new THREE.Group();
        const middle = plan.path[Math.floor(plan.path.length / 2)];
        green.position.z = middle.z;
        world.statics.add(green);
        rounded(green, '#829e64', 0, .24, 0, 28.8, .31, 8.85);

        // Ease the gravel edges through the bends that residents walk. The
        // stone edging and its inner path are two static, continuous strips.
        const route = new THREE.CatmullRomCurve3(plan.path.map(p => new THREE.Vector3(p.x, 0, p.z - middle.z)));
        function gravel(radius, y, color) {
            const left = [], right = [];
            for (let i = 0; i <= 48; i++) {
                const point = route.getPoint(i / 48);
                const dir = route.getTangent(i / 48);
                left.push(new THREE.Vector2(point.x + dir.z * radius, -point.z + dir.x * radius));
                right.push(new THREE.Vector2(point.x - dir.z * radius, -point.z - dir.x * radius));
            }
            const shape = new THREE.Shape([...left, ...right.reverse()]);
            const mesh = new THREE.Mesh(new THREE.ShapeGeometry(shape), new THREE.MeshStandardMaterial({ color }));
            mesh.rotation.x = -Math.PI / 2;
            mesh.position.y = y;
            mesh.receiveShadow = true;
            green.add(mesh);
        }
        gravel(.86, .409, '#ad926e');
        gravel(.74, .418, '#ddcba3');
        for (const side of [-1, 1]) {
            for (let i = 0; i < 5; i++)
                box(green, '#e7d7b7', 0, .402, side * (1 + i * .8), 1.41, .056, .76);
            for (const x of [3.35, 9.45]) flowerBed(green, side * x, side * 2.94, 1.72, .82);
            flowerBed(green, side * 6.35, -side * 1.78, 2.7, 1.15);
            tree(green, side * 11.8, side * 2.67, 4.8);
            tree(green, side * 3.38, -side * 2.42, 4.18);
            lamp(side * 12.18, middle.z - side * 1.45);
            lamp(side * 1.66, middle.z + side * 2.57);

            // Short hedges shelter the benches while leaving both entrances
            // and the cross-town sidewalk unobstructed.
            for (let i = 0; i < 7; i++)
                rounded(green, i % 2 ? '#5a8956' : '#547e51', side * (4.4 + .7 * i), .75, side * 3.51, .78, .74, .65);
        }
        for (const seat of plan.benches) {
            const z = seat.z - middle.z;
            box(green, '#b9aa8d', seat.x, .4, z, 3.35, .065, 1.2);
            bench(green, seat.x, z, seat.yaw);
        }
        world.register(green, {
            id: 'court-garden', name: 'Court Gardens', kind: 'GARDEN', followable: false,
            description: 'A gravel walk winds between Maple and Elm Courts. Neighbors rest here with the Daily News while the wash dries on the lines.',
            status: 'Four seats under the trees'
        }, [27.6, .43, 8]);
    }

    return { rooms, court, dryingGreen, garden };
}
