import * as THREE from 'three';

const { smoothstep, lerp } = THREE.MathUtils;
const pulse = (t, a, b, c, d) => smoothstep(t, a, b) * (1 - smoothstep(t, c, d));

// Allocate a third set for a crosswalk accident alongside both fight scenes before batching. The wagon can have one call in
// progress and one queued, each with a resident on the ground.
export function knockoutProps(world) {
    const star = new THREE.Shape();
    for (let i = 0; i < 10; i++) {
        const a = i * Math.PI / 5, r = i % 2 ? .065 : .14;
        const x = Math.sin(a) * r, y = Math.cos(a) * r;
        if (i === 0) star.moveTo(x, y);
        else star.lineTo(x, y);
    }
    star.closePath();
    const shape = new THREE.ExtrudeGeometry(star, { depth: .04, bevelThickness: .012, bevelSize: .009, bevelSegments: 1 });
    const gold = new THREE.MeshStandardMaterial({ color: '#ffdf65', emissive: '#ffc22b', emissiveIntensity: .72 });
    return Array.from({ length: 3 }, () => {
        const orbit = new THREE.Group();
        for (let i = 0; i < 3; i++) orbit.add(new THREE.Mesh(shape, gold));
        orbit.visible = false;
        world.dynamic.add(orbit);
        return orbit;
    });
}

function dazed(person, p) {
    const { group, head, activityProp: orbit } = person;
    if (!orbit) return;
    orbit.visible = true;
    // Remain upright over the actual head as the body tips onto its back.
    orbit.position.copy(head.position).multiply(group.scale).applyQuaternion(group.quaternion).add(group.position);
    orbit.position.y += .56 * group.scale.y;
    orbit.scale.setScalar(smoothstep(p, 0, .014) * (1 - smoothstep(p, .985, 1)));
    for (let i = 0; i < orbit.children.length; i++) {
        const a = (p * 13 + i / 3) * 2 * Math.PI;
        const star = orbit.children[i];
        star.position.set(.38 * Math.cos(a), .065 * Math.sin(a * 2), .38 * Math.sin(a));
        star.spin = .52 * Math.sin(a);
    }
}

export function fall(person, amount, rising) {
    const { group, head, torso, arms, elbows, legs, shins } = person;
    const bend = Math.sin(amount * Math.PI);
    // The knees buckle, then the heels slide forwards as the shoulders
    // settle on the pavement. Reverse that motion with an extra push up.
    group.translateZ(.69 * group.scale.y * amount);
    group.position.y += (.212 * amount - .15 * bend) * group.scale.y;
    group.rotateX(-Math.PI * .5 * amount);
    torso.rotation.x = bend * (rising ? .62 : .2);
    head.rotation.set(.04 + .36 * bend, -.19 * amount, 0);
    for (let i = 0; i < 2; i++) {
        const s = i ? 1 : -1;
        legs[i].rotation.x = -.7 * bend - (i ? .22 : .08) * amount;
        shins[i].rotation.x = 1.17 * bend + (i ? .32 : .12) * amount;
        arms[i].rotation.set(lerp(-.6, -.045, amount) - .34 * bend, 0, s * (.37 * amount + .67 * bend));
        elbows[i].rotation.set(lerp(-1.45, -.16, amount), 0, 0);
    }
}

export function fightPose(person, p, time, reach) {
    const { group, interaction: { id, kind }, torso, head } = person;
    if (kind === 'impact') {
        fall(person, smoothstep(p, 0, 1), false);
        group.position.y += 2.05 * p * (1 - p);
        return;
    }
    if (kind === 'knockout' || kind === 'recovering') {
        fall(person, kind === 'knockout' ? 1 : 1 - smoothstep(p, 0, 1), true);
        if (kind === 'knockout') dazed(person, p);
        return;
    }
    if (kind === 'standingback') {
        const breath = Math.sin(time * 3.9);
        group.translateZ(-.23 * pulse(p, 0, .03, .91, 1));
        head.rotation.set(.37, .13 * Math.sin(time * 1.3), 0);
        torso.rotation.x = .1 + .04 * breath;
        reach(person, 0, -.35, .91 + .025 * breath, .22);
        reach(person, 1, .35, .91 + .025 * breath, .22);
        return;
    }
    if (kind === 'spectator') {
        const gasp = .5 + .5 * Math.sin(time * 2.86), tense = smoothstep(p, .95, 1);
        head.rotation.set(.06 + tense * .24, .23 * Math.sin(time * 2.4), -.07 * gasp);
        torso.rotation.x = .075 + .1 * gasp;
        reach(person, 0, -.17, 1.04 + .2 * gasp, .33);
        reach(person, 1, .12, 1.06 + .35 * Math.max(gasp, tense), .28);
        return;
    }

    // Both residents use the same clock. Vary the rhythm, lead hand and
    // defense across exchanges. Role 1 takes the last hit on beat 23.
    const loser = id.endsWith('/1'), tick = p * 24;
    const beat = Math.min(23, Math.floor(tick)), u = tick - beat;
    const last = beat === 23;
    if (last && loser && u >= .45) {
        fall(person, smoothstep(u, .45, 1), false);
        return;
    }
    const attacking = (beat % 2 === 0) === loser;
    const right = Math.floor(beat / 2) % 2, side = right ? 1 : -1;
    const feint = beat % 6 === 2, duck = beat % 5 === 1;
    const anticipation = pulse(u, .02, .17, .19, .34);
    const strike = pulse(u, .19, .4, .46, .68) * (feint ? .36 : 1);
    const recoil = pulse(u, .37, .52, .59, .85) * (feint ? .3 : 1);
    const step = attacking ? .19 * strike - .06 * anticipation : -.09 * recoil;
    const shift = attacking ? -.045 * side * anticipation : .17 * side * recoil;
    const crouch = .05 + .04 * Math.sin(2 * Math.PI * u) + (duck && !attacking ? .16 * strike : 0);
    group.translateZ(step);
    group.translateX(shift);
    group.position.y -= crouch;
    group.rotateY(side * (attacking ? .29 * anticipation - .34 * strike : -.19 * recoil));
    torso.rotation.x = .13 + (attacking ? .31 * strike : (duck ? .36 : -.28) * recoil);
    head.rotation.set(.08 + (attacking ? -.09 * strike : -.31 * recoil), side * .25 * recoil, .15 * side * recoil);
    for (let i = 0; i < 2; i++) {
        const s = i ? 1 : -1, throwing = attacking && i === right;
        const guard = attacking ? 0 : pulse(u, .12, .27, .54, .76);
        const extension = throwing ? strike : 0;
        reach(person, i, s * (.2 - .12 * extension - .045 * guard),
            1.31 + .14 * guard + .09 * extension, .32 + .53 * extension + .04 * guard);
        person.legs[i].rotation.x = -.28 - crouch - s * side * (.31 - .15 * strike);
        person.shins[i].rotation.x = .38 + 2.8 * crouch;
    }
}
