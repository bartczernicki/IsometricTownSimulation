import * as THREE from 'three';
import { box, cylinder, material, rounded, sphere, text } from './world.js';

// Built on the same chassis and footprint as the other cars. The barred
// side doors slide along the body, clear of walkers waiting at the curb.
export function fitPatrolWagon(group, body, chrome, driver, skins) {
    const ivory = '#f1e4bf', navy = '#20394b', brass = '#d9af5f';
    const glass = material('#95c1c2', { transparent: true, opacity: .28, depthWrite: false, roughness: .24 });
    const doors = [], seats = [];
    rounded(group, body, 0, 2.02, -.72, 1.88, .25, 2.62);
    rounded(group, ivory, 0, 1.89, -.72, 1.85, .09, 2.54);
    rounded(group, navy, 0, 1.16, -.72, 1.84, .16, 2.54);
    box(group, glass, 0, 1.55, .48, 1.63, .66, .035).rotation.x = -.12;
    box(group, navy, 0, 1.52, -.54, 1.7, .7, .055);
    for (const side of [-1, 1]) {
        for (const z of [.46, -.55, -1.94]) box(group, body, side * .85, 1.54, z, .1, .76, .095);
        box(group, glass, side * .85, 1.55, -.04, .036, .6, .95);
        rounded(group, ivory, side * .954, 1.01, -.04, .052, .42, .98);
        sphere(group, brass, side * .988, 1.02, -.04, .025, .15, .13);
        sphere(group, navy, side * 1.01, 1.02, -.04, .016, .09, .08);
        const door = new THREE.Group();
        group.add(door);
        door.position.set(side * .94, 0, -1.26);
        doors.push(door);
        rounded(door, body, 0, 1.12, 0, .09, .47, 1.32);
        const sign = text(door, 'POLICE', side * .055, 1.14, 0, 1.2, .29, ivory, navy, { serif: true });
        sign.rotation.y = side * Math.PI / 2;
        for (let j = -3; j <= 3; j++) box(door, chrome, 0, 1.6, j * .18, .035, .56, .035);
        box(door, chrome, 0, 1.35, 0, .045, .04, 1.32);
        box(group, body, .43 * side, 1.22, -1.99, .83, .37, .075);
        for (let j = 0; j < 5; j++) box(group, chrome, (.09 + j * .17) * side, 1.63, -1.99, .035, .54, .03);
        const passenger = new THREE.Group();
        group.add(passenger);
        passenger.position.set(side * .46, 1.46, -1.26);
        passenger.rotation.y = -side * Math.PI / 2;
        const skin = new THREE.MeshStandardMaterial(), coat = new THREE.MeshStandardMaterial();
        rounded(passenger, coat, 0, -.09, 0, .45, .38, .28);
        sphere(passenger, skin, 0, .18, 0, .155, .195, .16);
        sphere(passenger, '#49382b', 0, .285, -.03, .17, .11, .17);
        passenger.visible = false;
        seats.push({ passenger, skin, coat });
    }
    driver[0].material = new THREE.MeshStandardMaterial();
    driver[1].material = driver[2].material = material(navy);
    cylinder(group, chrome, 0, 2.19, -.14, .17, .1);
    const beacon = sphere(group, new THREE.MeshStandardMaterial({ color: '#942e28', emissive: '#ff291b',
        emissiveIntensity: 0 }), 0, 2.31, -.14, .133, .15, .133);
    const uniforms = ['#907452', '#667465', '#7a4b42', '#485875'];
    let lit = false, opening = false, slide = 0;
    return {
        seats, doors, beacon,
        load(pose) {
            const riders = pose.occupants ?? [];
            if (riders.length) driver[0].material.color.set(skins[riders[0] % skins.length]);
            for (let i = 0; i < seats.length; i++) {
                const { passenger, skin, coat } = seats[i], id = riders[i + 1];
                passenger.visible = id != null;
                if (passenger.visible) {
                    skin.color.set(skins[id % skins.length]);
                    coat.color.set(uniforms[id % uniforms.length]);
                }
            }
            lit = pose.responding && pose.driving;
            opening = pose.boarding;
        },
        animate(time, dt, reduced) {
            slide = THREE.MathUtils.clamp(slide + (opening ? 1 : -1) * dt * 1.7, 0, 1);
            for (const door of doors) door.position.z = -1.26 + .97 * slide;
            beacon.material.emissiveIntensity = !lit ? 0 : reduced ? 1.1 : .4 + 2.4 * Math.pow(.5 + .5 * Math.cos(8 * time), 3);
        }
    };
}
