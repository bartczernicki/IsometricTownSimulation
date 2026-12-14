import * as THREE from 'three';
import { box, canvasTexture, cylinder, mesh, sphere, text } from './world.js';

const { lerp, smoothstep } = THREE.MathUtils;
const brass = '#efbc55', velvet = '#ab372f', navy = '#30384a';
const seam = .461, lift = 1.197, lateralOffset = .235;

function joint(parent) {
    const group = new THREE.Group();
    parent.add(group);
    return group;
}

export function buildMarquee(theater, title, bill) {
    // The price is painted between two door frames, clear of both leaf arcs.
    box(theater, brass, -1.75, 1.79, 5.055, 1.52, 1.42, .096);
    const price = text(theater, 'BALCONY\n35¢', -1.75, 1.79, 5.11, 1.41, 1.31,
        '#ffdfa0', '#7e2e2b', { serif: true });
    const panels = [title.material, bill.material, price.material];
    for (const panel of panels) {
        panel.emissive.set('#ffe3ac');
        panel.emissiveMap = panel.map;
    }
    const bulbs = new THREE.MeshStandardMaterial({
        color: '#e4c591', roughness: .29, emissive: '#ffd078', emissiveIntensity: 0
    });
    box(theater, '#963f34', 0, 3.81, 7.64, 13.64, .22, .28);
    for (let i = -12; i <= 12; i++) {
        for (const y of [5.18, 3.81]) sphere(theater, bulbs, i * .55, y, 7.81, .092);
    }
    for (const x of [-6.6, 6.6]) {
        box(theater, '#963f34', x, 4.53, 7.64, .45, 1.4, .28);
        for (const y of [4.26, 4.72]) sphere(theater, bulbs, x, y, 7.81, .092);
    }

    const map = canvasTexture(64, 64, ctx => {
        const glow = ctx.createRadialGradient(32, 32, 2, 32, 32, 32);
        glow.addColorStop(0, '#ffb854');
        glow.addColorStop(.56, '#fca6458f');
        glow.addColorStop(1, '#fca64500');
        ctx.fillStyle = glow;
        ctx.fillRect(0, 0, 64, 64);
    });
    const pool = new THREE.MeshBasicMaterial({ map, transparent: true, depthWrite: false,
        blending: THREE.AdditiveBlending, opacity: 0 });
    mesh(theater, 'plane', pool, 0, -.016, 6.45, 14, 3.72).rotation.x = -Math.PI / 2;
    return {
        bulbs, panels, pool,
        update(open, night) {
            bulbs.emissiveIntensity = open ? 1.95 + 1.35 * night : 0;
            for (const panel of panels) panel.emissiveIntensity = open ? .31 + .59 * night : 0;
            pool.opacity = open ? .21 * smoothstep(night, 0, .45) : 0;
            pool.visible = pool.opacity > 0;
            // Reuse the existing lamp over the entrance. The street remains
            // lit after closing and no daytime light needs a new shader.
            if (this.light) this.light.intensity = night * 16 + (open ? 9 * smoothstep(night, 0, .19) : 0);
        }
    };
}

function ticketHalf(words, width, paper, ink) {
    const part = new THREE.Group();
    const face = text(part, words, width / 2, 0, 0, Math.abs(width), .159, ink, paper, { serif: true });
    face.material.side = THREE.DoubleSide;
    face.material.emissive.set('#ffe7b9');
    face.material.emissiveMap = face.material.map;
    face.material.emissiveIntensity = .56;
    return part;
}

export function createAdmissionProps(world) {
    // Pool both halves, including their printed faces. Each pivot lies along
    // the perforation so the pieces agree before and throughout the handoff.
    const stub = ticketHalf('35¢', -.145, '#ae342a', '#fff5c4');
    const slip = ticketHalf('BIJOU', .252, '#ffc552', '#7f2020');
    const stand = new THREE.Vector3();
    const ticket = Array.from({ length: 6 }, () => {
        const item = joint(world.dynamic);
        item.stand = stand;
        item.add(item.stub = stub.clone(), item.slip = slip.clone());
        item.visible = false;
        return item;
    });
    const staff = joint(world.dynamic);
    staff.stand = stand;
    staff.visible = false;
    staff.add(staff.stub = stub);
    const uniform = staff.uniform = joint(staff);
    const cap = staff.cap = joint(uniform);
    cylinder(cap, velvet, 0, .271, -.012, .235, .178);
    cylinder(cap, navy, 0, .205, -.012, .239, .06);
    for (const y of [.18, .238, .343]) cylinder(cap, brass, 0, y, -.012, .241, .014);
    sphere(cap, navy, 0, .193, .198, .213, .022, .128);
    sphere(cap, brass, 0, .285, .221, .05, .038, .019);
    const tunic = staff.tunic = joint(uniform);
    for (const side of [-1, 1]) {
        sphere(tunic, velvet, side * .243, .458, 0, .084, .08, .092);
        box(tunic, velvet, side * .197, .531, 0, .213, .042, .202);
        box(tunic, brass, side * .245, .55, 0, .026, .014, .21);
        sphere(tunic, velvet, side * .063, .467, .193, .071, .045, .039);
    }
    sphere(tunic, brass, 0, .467, .203, .028);
    return { ticket, usher: [staff] };
}

// Keep the two pieces perpendicular to the pavement with a slight tip
// toward the viewer. Hands track their outer corners at any resident scale.
function hold(person, piece, reach, x, y, z, tilt, turn) {
    const left = !!person.activityProp.cap;
    const grip = left ? -.16 : .266;
    const scale = person.group.scale;
    piece.position.set(x, y, z);
    piece.rotation.set(-.25, turn, tilt, 'YZX');
    const along = Math.cos(tilt) * grip;
    const lateral = z - Math.sin(turn) * along;
    const forward = x + Math.cos(turn) * along;
    const sign = left ? -1 : 1;
    reach(person, left ? 0 : 1, sign * lateral / scale.x,
        (y + Math.sin(tilt) * grip) / scale.y, -sign * forward / scale.z);
}

function patron(person, p, waiting, reach) {
    const { activityProp: item, group: { scale }, head, torso } = person;
    const { slip, stub } = item;
    const glance = waiting ? .5 - .5 * Math.cos(p * Math.PI * 2) : 0;
    const present = waiting ? 0 : smoothstep(p, 0, .24);
    const take = waiting ? 0 : smoothstep(p, .45, .56);
    const back = waiting ? 0 : smoothstep(p, .56, .82);
    const nod = Math.sin(back * Math.PI);
    const extend = present - back;
    torso.rotation.x = .05 + .114 * extend;
    head.rotation.set(.13 + .28 * glance + .18 * extend + .22 * nod, -.64 * back, -.045 * glance);
    reach(person, 0, -.31, .78 + .11 * extend, .16);
    // A walker can stop a few centimeters short of their mark. Meet at
    // the usher's actual position so there is no gap between ticket halves.
    hold(person, slip, reach,
        lerp(-.472 - Math.max(0, scale.z - 1) * .18, item.stand.x + seam - item.position.x, extend) + .037 * take,
        lerp((1 + .21 * glance + .136 * back) * scale.y, lift, extend) - .056 * (take - back),
        lerp(.305 * scale.x, item.stand.z + lateralOffset - item.position.z, extend),
        .13 * (1 - present) - .24 * (take - back) - .32 * back,
        .56 * (1 - extend));
    stub.visible = waiting || p < .33;
    if (stub.visible) {
        stub.position.copy(slip.position);
        stub.quaternion.copy(slip.quaternion);
    }
}

function fit(part, joint) {
    part.position.copy(joint.position);
    part.quaternion.copy(joint.quaternion);
    part.scale.copy(joint.scale);
}

function usher(person, p, waiting, reach) {
    const { activityProp: item, group, head, torso } = person;
    const { uniform, tunic, cap, stub } = item;
    const take = waiting ? 0 : smoothstep(p, .45, .56);
    const pocket = waiting ? 0 : smoothstep(p, .56, .765);
    const admit = waiting ? 0 : smoothstep(p, .58, .78) - smoothstep(p, .83, 1);
    const flourish = waiting ? 0 : smoothstep(p, .605, .724) - smoothstep(p, .724, .807);
    const look = waiting ? Math.sin(p * 2 * Math.PI) : 0;
    const greet = waiting ? smoothstep(p, .14, .31) - smoothstep(p, .5, .76) : 0;
    const extend = waiting ? 0 : smoothstep(p, .075, .265);
    const lean = extend - pocket;
    torso.rotation.x = .038 + .121 * lean;
    head.rotation.set(.08 + .105 * lean - .13 * admit, .56 * admit + .33 * look, .105 * admit);
    // As the stub disappears into a pocket, the free arm sweeps toward
    // the center door. Between customers the usher tips the cap.
    reach(person, 1, .34 + .42 * admit - .18 * flourish - .126 * greet,
        .854 + .67 * admit + .29 * flourish + .8 * greet, .162 - .115 * admit + .123 * greet);
    stub.visible = !waiting && p >= .33 && p < .77;
    const rest = waiting || p >= .77;
    if (rest) {
        const lower = waiting ? 0 : 1 - smoothstep(p, .77, .98);
        reach(person, 0, -.32 + .127 * lower, .831 + .168 * lower, .15 + .032 * lower);
    } else {
        hold(person, stub, reach,
            lerp(lerp(.31, seam, extend) - .114 * take, .143 + .182 * group.scale.z, pocket),
            lerp(lerp(.88 * group.scale.y, lift, extend) + .141 * take, .96 * group.scale.y, pocket),
            lerp((.33 - .077 * pocket) * group.scale.x, lateralOffset, lean), .31 * take - .59 * pocket, -.4 * pocket);
    }
    uniform.quaternion.copy(group.quaternion);
    uniform.scale.copy(group.scale);
    fit(cap, head);
    cap.rotateX(-.13 * greet);
    fit(tunic, torso);
}

export function animateBijou(person, p, reach) {
    const { interaction, group, activityProp: item } = person;
    if (!item) return true;
    group.position.set(interaction.x, .43, interaction.z);
    group.rotation.y = interaction.yaw;
    item.position.copy(group.position);
    item.visible = true;
    if (item.cap) usher(person, p, interaction.kind === 'doorman', reach);
    else patron(person, p, interaction.kind === 'queue', reach);
    return true;
}
