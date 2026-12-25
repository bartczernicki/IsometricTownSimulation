import * as THREE from 'three';

// One flat, soft-edged pool per lamp, all in a single draw. The road rectangles
// come from the asphalt meshes, so beams can turn through junctions but stop
// at the curb, even where a street ends or the town has grown.
function reflectionMaterial(world) {
    return new THREE.ShaderMaterial({
        transparent: true, depthWrite: false, blending: THREE.AdditiveBlending,
        defines: { ROAD_COUNT: world.roadBounds.length },
        uniforms: {
            roads: { value: world.roadBounds },
            track: { value: world.trackBounds }
        },
        vertexShader: `
            varying vec3 ground, lightColor;
            varying vec2 beam;
            void main() {
                vec4 point = modelMatrix * instanceMatrix * vec4(position, 1.);
                ground = point.xyz;
                beam = position.xz;
                lightColor = instanceColor;
                gl_Position = projectionMatrix * viewMatrix * point;
            }`,
        fragmentShader: `
            uniform vec4 roads[ROAD_COUNT], track;
            varying vec3 ground, lightColor;
            varying vec2 beam;
            bool inside(vec4 bounds) {
                return all(lessThanEqual(abs(ground.xz - bounds.xy), bounds.zw));
            }
            bool onSurface() {
                // The rail bed sits higher than the street and has its own ends.
                if (ground.y > .5) return inside(track);
                for (int i = 0; i < ROAD_COUNT; i++)
                    if (inside(roads[i])) return true;
                return false;
            }
            void main() {
                if (!onSurface()) discard;
                float along = beam.y;
                float width = .145 + .355 * along;
                float edge = 1. - smoothstep(0., width, abs(beam.x));
                float fade = smoothstep(0., .11, along) * (1. - smoothstep(0., 1., along)) * (1. - .6 * along);
                gl_FragColor = vec4(lightColor, edge * fade);
            }`
    });
}

export function createVehicleReflections(world, vehicles, train) {
    // Local +Z points forward. Start the plane at the lens, not the axle.
    const plane = new THREE.PlaneGeometry(1, 1).rotateX(-Math.PI / 2).translate(0, 0, .5);
    // Allow for two headlights, two taillights and two beacon reflections
    // per vehicle, plus the locomotive's single forward beam.
    const mesh = new THREE.InstancedMesh(plane, reflectionMaterial(world), vehicles.length * 6 + 1);
    mesh.count = 0;
    mesh.visible = false;
    mesh.frustumCulled = false;
    mesh.renderOrder = 2; // Above the puddles, below selection rings.
    mesh.raycast = () => {};
    world.dynamic.add(mesh);

    const pose = new THREE.Object3D(), tint = new THREE.Color();
    const warm = new THREE.Color('#ffdc95'), red = new THREE.Color('#ff3721');
    mesh.setColorAt(0, warm);
    mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    mesh.instanceColor.setUsage(THREE.DynamicDrawUsage);

    function project(group, offset, angle, width, length, color, brightness, height = .446) {
        pose.position.copy(offset).applyQuaternion(group.quaternion).add(group.position);
        pose.position.y = height;
        pose.rotation.y = group.rotation.y + angle;
        pose.scale.set(width, 1, length);
        pose.updateMatrix();
        mesh.setMatrixAt(mesh.count, pose.matrix);
        mesh.setColorAt(mesh.count, tint.copy(color).multiplyScalar(brightness));
        mesh.count++;
    }

    const buffers = [mesh.instanceMatrix, mesh.instanceColor];
    const left = new THREE.Vector3(-.8, 0, 0), right = new THREE.Vector3(.8, 0, 0);
    function update(night, rain) {
        mesh.count = 0;
        mesh.visible = false;
        if (night <= .1) return;

        // Sample the visible lenses after interpolation, including cars waiting
        // at a light. A parked or broken car has its dark lenses showing.
        const strength = night * (rain ? .55 : .34);
        for (const car of vehicles) {
            if (!car.group.visible || !car.bulbs?.visible) continue;
            for (const lamp of car.bulbs.children) {
                if (lamp.position.z > 0)
                    project(car.group, lamp.position, 0, 3.6, rain ? 7 : 5, warm, strength);
                else if (rain)
                    project(car.group, lamp.position, Math.PI, 1.9, 2.6, red, night * .18);
            }

            // Read the actual beacon so stopped engines and reduced motion
            // keep the same steady or pulsing light as the vehicle.
            const beacon = car.wagon?.beacon.material.emissiveIntensity ?? car.lamp?.color.r;
            if (beacon) {
                const spill = night * beacon * (rain ? .12 : .085);
                project(car.group, left, -Math.PI / 2, 6, 2, red, spill);
                project(car.group, right, Math.PI / 2, 6, 2, red, spill);
            }
        }
        if (train.group.visible)
            project(train.group, train.lamp.position, Math.PI / 2, 4.3, rain ? 12 : 9, warm, strength, .65);

        mesh.visible = mesh.count > 0;
        if (!mesh.visible) return;
        for (const attribute of buffers) {
            attribute.clearUpdateRanges();
            attribute.addUpdateRange(0, mesh.count * attribute.itemSize);
            attribute.needsUpdate = true;
        }
    }
    return { mesh, update };
}
