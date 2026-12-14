import * as THREE from 'three';
import { beam, box, cylinder, material, rounded, sphere, text } from './world.js';

const { lerp, smoothstep } = THREE.MathUtils;
const dark = '#34453d', brass = '#cd9a54', leather = '#754b31', canvas = '#d8bc89';
const linen = material('#ffedbf', { emissive: '#efc78e', emissiveIntensity: .37 });

// A low wheeled platform cart, canvas pouches and string-tied bundles. The
// cart stays on the platform while its attendant waits for the next coach.
export function mailCart(world) {
    const cart = new THREE.Group();
    world.dynamic.add(cart);
    cart.visible = false;
    for (const x of [-.62, .62]) {
        for (const z of [.59, 1.06]) {
            cylinder(cart, dark, x, .186, z, .178, .096).rotation.x = Math.PI / 2;
            cylinder(cart, brass, x, .186, z, .067, .11).rotation.x = Math.PI / 2;
        }
    }
    rounded(cart, leather, 0, .42, .826, 1.64, .147, .673);
    for (const z of [.549, 1.1]) beam(cart, dark, [.77, .38, z], [1.096, 1.01, z], .036);
    beam(cart, leather, [1.09, 1, .549], [1.09, 1, 1.11], .052);
    const board = text(cart, 'U.S. MAIL', 0, .44, 1.168, 1.21, .278, '#fff2ca', '#80392b', { serif: true, glow: true });
    board.material.emissiveIntensity = .36;
    for (const x of [-.584, .585]) {
        sphere(cart, canvas, x, .721, .85, .183, .268, .265);
        cylinder(cart, canvas, x, .985, .85, .102, .136);
        cylinder(cart, leather, x, .947, .85, .084, .045);
        box(cart, dark, x, .755, 1.107, .115, .066, .019);
    }
    function bundle() {
        const packet = new THREE.Group();
        cart.add(packet);
        for (let j = 0; j < 4; j++)
            box(packet, j % 2 === 0 ? '#d5b67e' : linen, 0, j * .024, 0, .322, .025, .232).rotation.y = j % 2 * .055;
        box(packet, leather, 0, .04, 0, .024, .104, .244);
        box(packet, '#be5644', .102, .091, -.056, .06, .007, .047);
        return packet;
    }
    cart.outgoing = [];
    cart.incoming = [];
    for (let i = 0; i < 4; i++) {
        const outgoing = bundle(), incoming = bundle();
        outgoing.position.set(-.193, .513 + .1 * i, .64);
        incoming.position.set(.193, .513 + .1 * i, .64);
        cart.outgoing.push(outgoing);
        cart.incoming.push(incoming);
    }
    cart.packet = bundle();
    cart.watch = new THREE.Group();
    cart.add(cart.watch);
    cylinder(cart.watch, brass, 0, 0, 0, .082, .043);
    cylinder(cart.watch, linen, 0, .025, 0, .067, .009);
    box(cart.watch, leather, .012, .032, 0, .043, .004, .009);
    box(cart.watch, leather, 0, .032, -.02, .007, .004, .041);
    return cart;
}

export function sortMail(person, progress, reach) {
    const { group, torso, head, activityProp: cart, interaction } = person;
    group.position.y = .85;
    if (!cart) return;
    cart.position.copy(group.position);
    cart.visible = true;
    const { scale } = group;
    const touch = (side, x, y, z) => reach(person, side, x / scale.x, y / scale.y, z / scale.z);
    const sorting = interaction.kind === 'nightmail';
    const t = sorting ? Math.min(3.9999, progress * 4) : 0;
    const index = Math.floor(t), p = t % 1;
    cart.packet.visible = sorting;
    cart.watch.visible = !sorting;
    for (let i = 0; i < 4; i++) {
        cart.outgoing[i].visible = i < 3 - index;
        cart.incoming[i].visible = i < index;
    }
    if (!sorting) {
        // Check a pocket watch, then look down the platform.
        const check = smoothstep(progress, .34, .44) * (1 - smoothstep(progress, .6, .71));
        const turn = Math.sin(progress * Math.PI * 2);
        head.rotation.set(.033 + check * .545, turn * .62 * (1 - check), 0);
        const x = .31 - .18 * check, y = .842 + .427 * check, z = .234 + .22 * check;
        touch(0, -.306, .951, .207);
        touch(1, x, y, z);
        cart.watch.position.set(x, y + .04, z);
        cart.watch.rotation.x = -.18 - check * .46;
        return;
    }

    // Each packet leaves one stack, pauses at eye level, then lands on
    // the other stack. Empty hands return to start the next cycle.
    const lift = smoothstep(p, .09, .29), drop = smoothstep(p, .55, .75);
    const carry = lift - drop, right = smoothstep(p, .23, .68);
    const release = smoothstep(p, .76, .87) * (1 - smoothstep(p, .91, 1));
    const x = lerp(-.193, .193, right);
    const y = lerp(.513 + .1 * (3 - index), .513 + .1 * index, right) * (1 - carry) + 1.28 * carry;
    const z = .64 - .227 * carry;
    const bend = 1 - carry;
    cart.packet.position.set(x, y, z);
    cart.packet.rotation.x = -.39 * carry;
    const handX = x - .386 * smoothstep(p, .8, .98);
    const handY = y + .04 + .33 * release;
    torso.rotation.x = .13 + .46 * bend;
    head.rotation.set(.38 + .04 * bend, 1.1 * handX, 0);
    for (const i of [0, 1]) touch(i, handX + (i ? 1 : -1) * (.153 + .037 * release), handY, z - .025);
}
