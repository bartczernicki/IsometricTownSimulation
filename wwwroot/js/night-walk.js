import * as THREE from 'three';
import { sphere } from './world.js';
import { fall } from './fight.js';

const { smoothstep } = THREE.MathUtils;

// The same two sets of letters follow the guests through a whole night.
// Their faces stay readable during an orbit, even while time is paused.
export function sleepingSigns(world) {
    const letter = new THREE.Shape();
    letter.moveTo(-.11, .14);
    for (const [x,y] of [[.11,.14],[.11,.08],[-.043,-.08],[.11,-.08],[.11,-.14],
        [-.11,-.14],[-.11,-.08],[.043,.08],[-.11,.08]]) letter.lineTo(x,y);
    letter.closePath();
    const shape = new THREE.ExtrudeGeometry(letter, { depth: .025, bevelEnabled: false });
    const ivory = new THREE.MeshBasicMaterial({ color: '#bde6f9' });
    return Array.from({ length: 2 }, () => {
        const sign = new THREE.Group();
        for (let i = 0; i < 3; i++) sign.add(new THREE.Mesh(shape, ivory));
        sign.visible = false;
        world.dynamic.add(sign);
        return sign;
    });
}

function sleeping(person, p, time) {
    const { group, torso, head, interaction: { kind }, activityProp: sign } = person;
    const waking = kind === 'sittingup';
    const amount = kind === 'collapse' ? smoothstep(p, 0, 1) : waking ? 1 - smoothstep(p, .52, .99) : 1;
    fall(person, amount, waking);
    // Push up to a seated pause before transferring the weight to the feet.
    const sit = waking ? smoothstep(p, .03, .41) * (1 - smoothstep(p, .52, .88)) : 0;
    const breath = .019 * Math.sin(time * 1.8) * amount;
    torso.rotation.set(torso.rotation.x + 1.27 * sit + breath, 0, 0);
    head.rotation.x += torso.rotation.x + .19 * sit;
    for (let i = 0; i < 2; i++) {
        person.arms[i].rotation.x += .32 * sit;
        person.legs[i].rotation.x -= .6 * sit;
        person.shins[i].rotation.x += 1.2 * sit;
    }
    if (person.dress) person.dress.scale.z = 1 - .44 * amount;
    if (kind !== 'passedout' || !sign) return;
    sign.visible = true;
    sign.scale.setScalar(group.scale.y * smoothstep(p, 0, .004) * (1 - smoothstep(p, .994, 1)));
    for (let i = 0; i < sign.children.length; i++) {
        const t = (time / 3.5 + i / 3) % 1, z = sign.children[i];
        z.position.set(.15 * Math.sin(t * 5.5), .37 + t * 1.06, .1 * Math.cos(t * 5.5));
        z.spin = .18 * Math.sin(t * 6.28);
        z.scale.setScalar((.68 + .59 * t) * smoothstep(t, 0, .1) * (1 - smoothstep(t, .79, 1)));
    }
}

// The simulation reserves one curb stop at a time. Keep its small burst of
// droplets in the activity pool so changing speed never reallocates meshes.
export function curbDrops(world) {
    const drops = new THREE.Group();
    for (let i = 0; i < 9; i++) {
        const r = .026 + .008 * (i % 3);
        sphere(drops, i % 2 ? '#b1a75a' : '#c6b765', 0, 0, 0, r, r * 1.45, r).castShadow = false;
    }
    drops.visible = false;
    world.dynamic.add(drops);
    return drops;
}

function spray({ activityProp: drops, group, head }, p) {
    if (!drops) return;
    drops.visible = p > .26 && p < .79;
    if (!drops.visible) return;
    drops.quaternion.copy(group.quaternion);
    drops.position.set(0, -.07, .174).applyQuaternion(head.quaternion).add(head.position)
        .multiply(group.scale).applyQuaternion(group.quaternion).add(group.position);
    const height = drops.position.y - group.position.y;
    // Two brief heaves. Each particle falls from the mouth to the pavement
    // on the same simulation timeline as the bend, so a pause holds it still.
    for (let i = 0; i < drops.children.length; i++) {
        const drop = drops.children[i];
        const t = (p - (p < .54 ? .26 : .54) - .015 * i) / .13;
        drop.visible = t >= 0 && t < 1;
        drop.position.set(.12 * Math.sin(i * 5) * t, -height * t * t, (.25 + .061 * (i % 4)) * t);
    }
}

export function animateNightWalk(person, p, time, reach) {
    const { interaction: { kind }, head, neck, torso, legs, shins } = person;
    const sick = kind === 'sick', recovering = kind === 'recover';
    const resting = kind === 'collapse' || kind === 'passedout' || kind === 'sittingup';
    if (resting) {
        sleeping(person, p, time);
    } else if (sick || recovering) {
        const bend = sick ? .23 + (.76 + .055 * Math.sin(p * 23)) * (smoothstep(p, 0, .26) - smoothstep(p, .79, 1))
            : .23 - .13 * smoothstep(p, .15, 1);
        torso.rotation.set(bend, 0, 0);
        torso.position.y -= .095 * bend;
        head.rotation.x = bend + .13;
        const wipe = recovering ? Math.sin(Math.PI * p) : 0;
        reach(person, 0, -.23, .73, .2);
        reach(person, 1, .19 - .26 * wipe, .9 + .53 * wipe, .37);
        for (let i = 0; i < 2; i++) {
            legs[i].rotation.x = -.27 * bend;
            shins[i].rotation.x = .54 * bend;
        }
    } else {
        // Catch a stumble on bent knees, throwing out the opposite arm
        // before straightening. Keep the feet on the simulated path.
        const dip = kind === 'steady' ? Math.sin(Math.PI * p) : 0;
        const step = person.walking ? Math.sin(time * 6.2 + .49 * Math.sin(time * 3.1)) : 0;
        const sway = (.29 * Math.sin(time * 3.3) + .085 * Math.sin(time * 5.1)) * (1 - dip) +
            (person.id % 2 ? .43 : -.43) * dip;
        torso.position.y += Math.abs(step) * .052 - .085 * dip;
        torso.rotation.set(.15 + .08 * step + .31 * dip, 0, sway);
        head.rotation.set(.19 - .1 * step + .24 * dip, .24 * Math.sin(time * 2.4), .61 * sway);
        for (let i = 0; i < 2; i++) {
            const side = i ? 1 : -1;
            legs[i].rotation.x = side * step * (i ? .29 : .49) - .31 * dip;
            shins[i].rotation.x = .32 * Math.max(0, side * step) + .62 * dip;
            const lift = .5 + side * sway * 1.16;
            reach(person, i, side * (.49 + .29 * lift), .94 + .42 * lift + .12 * dip, .18 + side * step * .23 + .26 * dip);
        }
    }
    // The head is a sibling of the torso. Follow its tilted shoulder line
    // without moving the feet or the collision-tested route sideways.
    neck.position.set(0, .54, 0).applyQuaternion(torso.quaternion).add(torso.position);
    neck.quaternion.copy(torso.quaternion);
    head.position.set(0, .13, 0).applyQuaternion(torso.quaternion).add(neck.position);
    if (kind === 'passedout' && person.activityProp)
        person.activityProp.position.copy(head.position).multiply(person.group.scale)
            .applyQuaternion(person.group.quaternion).add(person.group.position);
    if (sick) spray(person, p);
}

export function leaveNightWalk({ neck, head, torso }) {
    neck.position.set(0, 1.42, 0);
    neck.rotation.set(0, 0, 0);
    head.position.set(0, 1.54, 0);
    torso.rotation.z = 0;
}
