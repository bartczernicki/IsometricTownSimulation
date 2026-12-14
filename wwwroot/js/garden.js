import * as THREE from 'three';
import { beam, box, cylinder, material, mesh, sphere } from './world.js';

const { lerp, smoothstep } = THREE.MathUtils;
const tau = 2 * Math.PI;
const green = '#55776c', metal = '#aec3b7', brass = '#deae62';
const willow = '#d49d58', wicker = '#945e35';
const colors = ['#bd5039', '#e8a13c'];
const point = new THREE.Vector3();

function joint(parent) {
    const node = new THREE.Group();
    parent.add(node);
    return node;
}

// Garden props have fixed world dimensions. Convert their grip positions
// back into each resident's model space for the existing two-link arms.
function touch(person, reach, side, x, y, z) {
    const scale = person.group.scale;
    reach(person, side, x / scale.x, y / scale.y, z / scale.z);
}

function wateringCan(item) {
    const can = item.can = joint(item);
    cylinder(can, green, 0, 0, 0, .216, .404);
    for (const y of [-.188, .17]) cylinder(can, metal, 0, y, 0, .223, .029);
    cylinder(can, '#244d49', 0, .206, 0, .163, .014);
    for (const side of [-1, 1]) {
        const x = side * .192;
        beam(can, metal, [x, .122, .062], [x, .362, .016], .022);
        sphere(can, brass, x, .131, .086, .033);
    }
    beam(can, brass, [-.202, .362, .016], [.202, .362, .016], .032);
    mesh(can, 'torus', metal, .095, .014, -.177, .161, .154, .164).rotation.y = Math.PI / 2;
    beam(can, green, [0, -.098, .135], [0, .371, .646], .052);
    cylinder(can, brass, 0, .37, .646, .111, .087).rotation.x = .826;
    cylinder(can, metal, 0, .405, .684, .115, .019).rotation.x = .826;

    const water = material('#a4e1ee', { emissive: '#87def5', emissiveIntensity: .55 });
    item.spray = joint(item);
    item.drops = Array.from({ length: 18 }, () => sphere(item.spray, water, 0, 0, 0, .022, .044, .022));
}

function water(person, item, p, reach) {
    const pour = smoothstep(p, .045, .22) * (1 - smoothstep(p, .78, .95));
    const sweep = Math.sin((p - .21) * tau * 1.6) * pour;
    const { can, spray, drops } = item;
    const scale = person.group.scale;
    person.torso.rotation.x = .18 + .24 * pour;
    person.head.rotation.set(.23, sweep * .27, .034 * sweep);
    can.position.set(.05 * sweep, .935 * scale.y + .091 * pour, .519 * scale.z);
    can.rotation.set(.061 + pour * (.54 + .075 * Math.sin(p * tau * 2)), sweep * .29, 0, 'YXZ');
    point.set(-.145, .362, .016).applyQuaternion(can.quaternion).add(can.position);
    touch(person, reach, 0, point.x, point.y, point.z);
    point.set(.095, .014, -.338).applyQuaternion(can.quaternion).add(can.position);
    touch(person, reach, 1, point.x, point.y, point.z);
    spray.visible = pour > .5;
    if (!spray.visible) return;
    // Follow the brass rose as it sweeps over the cabbage leaves. Beads
    // accelerate downwards and split into three short fans at the surface.
    point.set(0, .405, .694).applyQuaternion(can.quaternion).add(can.position);
    const fall = Math.max(.09, point.y - .589);
    for (let i = 0; i < drops.length; i++) {
        const age = (p * 25 + i / drops.length) % 1;
        const fan = i % 3 - 1, distance = (.205 + fan * .073) * age;
        const drop = drops[i];
        drop.position.set(point.x + distance * sweep * .47 + fan * (.053 + .085 * age),
            point.y - fall * age * age + .024 * Math.sin(Math.PI * age), point.z + distance);
        drop.rotation.x = -1.28 * (1 - age);
        drop.scale.y = .026 + .032 * age;
    }
}

function tomato(parent, color) {
    const fruit = joint(parent);
    sphere(fruit, color, 0, 0, 0, .117, .109, .117);
    sphere(fruit, '#466a3e', 0, .108, 0, .058, .018, .067);
    return fruit;
}

function pickingBasket(item) {
    const basket = item.basket = joint(item);
    cylinder(basket, wicker, 0, 0, 0, .277, .224);
    for (const y of [-.103, -.039, .033, .105]) cylinder(basket, willow, 0, y, 0, .285, .033);
    for (let i = 0; i < 12; i++) {
        const angle = tau * i / 12;
        box(basket, willow, .276 * Math.sin(angle), 0, .276 * Math.cos(angle), .034, .222, .019, angle);
    }
    mesh(basket, 'torus', wicker, -.104, .13, 0, .249, .235, .175).rotation.y = Math.PI / 2;
    for (let i = 0; i < 3; i++) {
        const angle = i * 1.55 + 1.57;
        tomato(basket, colors[i % 2]).position.set(.15 * Math.cos(angle), .113, .15 * Math.sin(angle));
    }
    // Two trusses trained toward the path let the picker reach from the
    // paving stones. The same fruit leaves its stem and lands in the basket.
    item.fruit = colors.map((color, i) => {
        const x = i ? .078 : .328, y = i ? 1.15 : 1.03;
        beam(item, '#537349', [0, 1.298, 1.44], [x, y + .111, .824], .024);
        sphere(item, '#64844b', x, y + .147, .954, .089, .059, .203).rotation.y = i ? -.65 : .65;
        const fruit = tomato(item, color);
        fruit.source = new THREE.Vector3(x, y, .824);
        return fruit;
    });
}

function harvest(person, item, progress, reach) {
    const { basket, fruit } = item;
    const cycle = progress * 2, p = cycle % 1, index = Math.floor(cycle) % 2;
    const pick = smoothstep(p, .025, .29);
    const carry = smoothstep(p, .31, .62);
    const release = smoothstep(p, .625, .765);
    const back = smoothstep(p, .7, .95);
    const stretch = pick * (1 - carry);
    person.torso.rotation.x = .23 + .51 * stretch + .14 * (carry - back);
    person.head.rotation.set(.49 - .17 * stretch, .33 * stretch - .32 * (carry - back), -.08 * stretch);
    basket.position.set(-.306 + .103 * (carry - back), .719 + .109 * (carry - back), .518);
    touch(person, reach, 0, basket.position.x - .104, basket.position.y + .365, basket.position.z);

    const moving = fruit[index], other = fruit[1 - index];
    const regrowth = smoothstep(p, .29, .6);
    other.position.copy(other.source);
    other.visible = regrowth > .01;
    if (other.visible) other.scale.setScalar(regrowth);
    const arc = Math.sin(Math.PI * carry);
    const x = lerp(moving.source.x, basket.position.x + .121, carry);
    const y = lerp(moving.source.y, basket.position.y + .322, carry) + .165 * arc;
    const z = lerp(moving.source.z, basket.position.z, carry) - .058 * arc;
    moving.position.set(x, y - .203 * release - .117 * smoothstep(p, .85, .99), z);
    moving.visible = true;
    moving.scale.setScalar(1);
    const grip = pick - back;
    touch(person, reach, 1, lerp(.349, x + .043, grip), lerp(.953, y, grip), lerp(.294, z - .091, grip));
}

export function gardenProp(item, kind) {
    if (kind === 'watering') wateringCan(item);
    else pickingBasket(item);
}

export function animateGarden(person, progress, reach) {
    const { group, torso, neck, head, activityProp: item, interaction } = person;
    if (!item) return true;
    // Anchor to the raised paving and bed even on the last walking frame.
    group.position.set(interaction.x, .48, interaction.z);
    group.rotation.y = interaction.yaw;
    item.position.copy(group.position);
    item.rotation.y = group.rotation.y;
    item.visible = true;
    torso.position.y = .787;
    if (interaction.kind === 'watering') water(person, item, progress, reach);
    else harvest(person, item, progress, reach);
    // Heads normally turn independently of walking torsos. Here the bend
    // begins at the waist, so the neck follows the shoulders through it.
    const bend = torso.rotation.x;
    neck.position.set(0, torso.position.y + .54 * Math.cos(bend), .54 * Math.sin(bend));
    neck.rotation.x = bend / 2;
    head.position.set(0, neck.position.y + .128, neck.position.z + .025);
    return true;
}

export function leaveGarden({ neck, head, torso }) {
    neck.position.set(0, 1.42, 0);
    neck.rotation.x = 0;
    head.position.set(0, 1.54, 0);
    torso.position.y = .88;
}
