import * as THREE from 'three';
import { contactShade, material, mesh, sphere } from './world.js';

// The town supplies the route, heading and action. Keep the four rigs in the
// animated batches across clock changes, including when they're out of sight.
const characters = [
    ['Marmalade', 'The grocer calls this ginger tabby Marmalade. Count the rings on that upright tail before it slips round the corner.'],
    ['Spats', 'A black coat, a white shirtfront and four white paws. The night watchman named the little cat for those spotless shoes.'],
    ['Biscuit', 'The sandy terrier has one ear up and one ear folded. Both prick up at the sound of a biscuit tin.'],
    ['Banjo', 'The loose ears and white-tipped tail belong to Banjo. The alley cats can cross the block before this hound has finished smelling one doorstep.']
];
const activities = {
    walk: 'Padding along the quiet street', trot: 'Trotting to the next corner',
    sit: 'Listening to the night', sniff: 'Following a scent',
    stretch: 'Taking a long stretch', groom: 'Washing a paw',
    play: 'Pouncing at shadows', nap: 'Taking a little nap',
    drink: 'Lapping water from the tin bowl',
    swat: 'Swatting at the dog', feint: 'Dodging a quick paw',
    flee: 'Dashing for the side gate', chase: 'Chasing the cat around the fence'
};

// A little reflected color keeps the fur legible between pools of lamplight.
const fur = color => material(color, { emissive: color, emissiveIntensity: .18 });
const cream = fur('#ffefc7'), ginger = fur('#f88c30'), ink = fur('#253248');
const chestnut = fur('#a84824'), sand = fur('#e5ac60'), black = fur('#141a24');
const pink = fur('#e88176'), green = fur('#beeb78'), amber = fur('#f7be5a');
const sides = [-1, 1];
const { lerp, smoothstep } = THREE.MathUtils;
const tau = Math.PI * 2;
const stride = .422;

function joint(parent, x = 0, y = 0, z = 0) {
    const group = new THREE.Group();
    group.position.set(x, y, z);
    parent.add(group);
    return group;
}

function makeAnimal(world, id, shade) {
    const cat = id < 2, terrier = id === 2, hound = id === 3, pepper = id === 4;
    const coat = pepper ? fur('#98714a') : [ginger, ink, cream, chestnut][id];
    const group = joint(world.dynamic), rig = joint(group);
    group.visible = false;
    rig.scale.setScalar(pepper ? 1 : [.94, .9, 1.02, 1.17][id]);
    const shadow = mesh(rig, 'plane', shade, 0, .009, 0, .87, 1.7);
    shadow.rotation.x = -Math.PI / 2;
    shadow.raycast = () => {};
    const body = joint(rig), head = joint(rig), ears = [], eyes = [];
    sphere(body, coat, 0, 0, 0, .177, .187, .426);
    sphere(body, coat, 0, 0, -.24, .182, .197, .199);
    sphere(body, cream, 0, -.025, .225, .164, .194, .21);
    const neck = sphere(rig, cream, 0, 0, 0, .15, .2, .147);
    if (hound || terrier)
        sphere(body, hound ? ink : sand, 0, .065, -.056, .182, .155, hound ? .32 : .19);
    if (id === 0) for (const z of [-.23, -.09, .05])
        sphere(body, chestnut, 0, .102, z, .169, .11, .043);
    sphere(head, terrier ? cream : coat, 0, 0, 0, .225, .2, .203);
    if (!cat) sphere(head, cream, 0, .05, .105, .062, .15, .104);
    const nose = cat ? .228 : .322;
    for (const side of sides) {
        const ear = joint(head, side * .151, .132, -.026);
        ears.push(ear);
        if (cat || terrier && side === -1) {
            const color = terrier ? sand : coat;
            mesh(ear, 'cone', color, 0, .068, 0, .113, .227, .085);
            mesh(ear, 'cone', pink, 0, .067, .043, .066, .143, .053);
        } else {
            sphere(ear, hound ? chestnut : sand, side * .066, -.1, -.02, .084, hound ? .23 : .138, .111);
        }
        if (terrier && side === -1 || hound)
            sphere(head, terrier ? sand : coat, side * .111, .052, .08, .115, .135, .111);
        const eye = joint(head, side * .095, .042, .176);
        eye.rotation.y = side * .41;
        eyes.push(eye);
        sphere(eye, cat ? green : amber, 0, 0, 0, .049, .052, .022);
        sphere(eye, black, 0, 0, .012, cat ? .024 : .041, .048, .024);
        sphere(eye, cream, -.01, .018, .034, .011);
        sphere(head, cream, side * .052, -.045, cat ? .169 : .209, .089, .078, cat ? .071 : .123);
        if (cat) for (const tilt of [-1, 1]) {
            const whisker = sphere(head, cream, side * .184, -.046 + tilt * .022, .207, .117, .007, .007);
            whisker.rotation.z = side * tilt * .18;
        }
    }
    sphere(head, cat ? pink : black, 0, -.021, nose, cat ? .042 : .081, cat ? .03 : .052, .044);
    const tongue = sphere(head, pink, 0, -.113, nose - .029, .044, .065, .024);
    const legs = [];
    for (const fore of [true, false]) for (const side of sides) {
        const hip = pepper && !fore && side > 0 ? joint(rig) : null;
        const top = sphere(hip ?? rig, coat, 0, 0, 0, fore ? .073 : .097, 1, fore ? .078 : .12);
        const shin = sphere(hip ?? rig, hound || terrier ? cream : coat, 0, 0, 0, .052, 1, .054);
        const paw = sphere(hip ?? rig, cream, 0, 0, 0, .068, .055, .093);
        legs.push({ top, shin, paw, fore, side, hip });
    }
    let parent = rig;
    const tail = [];
    for (let i = 0; i < (cat ? 6 : 4); i++) {
        const segment = joint(parent, 0, i ? .127 : 0, 0);
        const color = i === (cat ? 5 : 3) ? cream : id === 0 && i % 2 ? chestnut : coat;
        const radius = .063 - .004 * i;
        sphere(segment, color, 0, .063, 0, radius, .099, radius);
        tail.push(segment);
        parent = segment;
    }
    const animal = { id, cat, group, body, head, ears, eyes, tongue, neck, legs, tail, stride: stride * rig.scale.z };
    if (pepper) {
        sphere(body, '#a8382c', 0, .057, .292, .177, .18, .062);
        sphere(body, '#f4c05a', 0, -.094, .369, .042, .054, .016);
        const arc = new THREE.QuadraticBezierCurve3(new THREE.Vector3(.1, .34, -.18),
            new THREE.Vector3(.49, .36, -.13), new THREE.Vector3(.73, .024, -.04));
        animal.stream = new THREE.Mesh(new THREE.TubeGeometry(arc, 8, .016, 5, false),
            material('#eac875', { transparent: true, opacity: .6, depthWrite: false }));
        animal.stream.visible = false;
        rig.add(animal.stream);
        return animal;
    }
    const [name, description] = characters[id];
    animal.story = world.register(group, {
        id: 'stray-' + id, name, kind: cat ? 'STRAY CAT' : 'STRAY DOG',
        description, status: 'Out of sight', followable: true
    });
    animal.story.pickRadius = 2;
    return animal;
}

// Each leg is a two-link chain in the animal's sagittal plane. The foreleg
// elbow goes back and the hind knee goes forward as the foot bears weight.
function link(part, x, y, z, endY, endZ) {
    part.position.set(x, (y + endY) / 2, (z + endZ) / 2);
    part.scale.y = Math.hypot(y - endY, z - endZ) / 2 + .039;
    part.rotation.x = Math.atan2(z - endZ, y - endY);
}

function placeLeg(leg, y, z, footY, footZ) {
    const x = leg.side * .119;
    const dy = footY - y, dz = footZ - z;
    const reach = Math.max(.01, Math.hypot(dy, dz));
    const bend = Math.sqrt(Math.max(0, .213 ** 2 - .25 * reach ** 2)) * (leg.fore ? 1 : -1) / reach;
    const jointY = Math.max(.088, y + dy / 2 - dz * bend), jointZ = z + dz / 2 + dy * bend;
    link(leg.top, x, y, z, jointY, jointZ);
    link(leg.shin, x, jointY, jointZ, footY, footZ);
    leg.paw.position.set(x, footY, footZ + .036);
}

function poseAnimal(animal, time, blend) {
    const { action, id, cat, body, head, neck, eyes, ears, legs, tongue, tail } = animal;
    const progress = animal.progress = lerp(animal.fromProgress, animal.goalProgress, blend);
    const phase = tau * progress;
    const weight = smoothstep(progress, 0, .14) * (1 - smoothstep(progress, .85, 1));
    const groom = action === 'groom' ? weight : 0, nap = action === 'nap' ? weight : 0;
    const sit = action === 'sit' ? weight : groom;
    const sniff = action === 'sniff' ? weight : 0;
    // The route holds the incoming heading until 72% of the stop. Lift the
    // muzzle clear of the tin rim before the turn toward the next corner.
    const drink = action === 'drink' ? weight * (1 - smoothstep(progress, .6, .72)) : 0;
    const lap = .5 - .5 * Math.cos(phase * 12);
    const play = action === 'play' ? weight : 0;
    // The dog ducks on each swat and leans back into the gap between them.
    const beat = .5 - .5 * Math.cos(phase * 3);
    const swat = action === 'swat' ? weight * beat : 0;
    const feint = action === 'feint' ? weight : 0;
    const flinch = feint * beat;
    const bow = action === 'stretch' ? weight : play * (.5 + .5 * Math.sin(phase * 2)) + .64 * flinch;
    const running = action === 'chase' || action === 'flee';
    const trot = running || action === 'trot', moving = trot || action === 'walk';
    // Match paw travel to the route speed even on the longer-legged hound.
    const stance = animal.stream ? .52 : trot ? .45 : .58;
    const step = (animal.distance ?? time * (running ? 2.75 : trot ? 2.25 : 1.15)) * stance / animal.stride + id * .217;
    const bounce = moving ? (running ? .043 : .018) * Math.sin(tau * 2 * step) : .008 * Math.sin(phase * 3);
    const rear = .466 + bounce - sit * .242 + bow * .11 - nap * .252;
    const front = .466 + bounce + sit * .105 - bow * .246 - nap * .238 - sniff * .14 - drink * .108 + swat * .11;
    const half = .249 - sit * .063;
    body.position.set(0, (rear + front) / 2, -.06 * sit + .12 * swat + feint * .08 - .22 * flinch);
    body.rotation.x = Math.atan2(rear - front, 2 * half);
    const shoulderZ = body.position.z + half;
    const nod = Math.sin(phase * 5);
    head.position.set(0, front + .18 - sniff * (.271 + .015 * nod) - bow * .117 -
        groom * (.114 + .039 * nod) - nap * .175 - drink * (.094 + .02 * lap),
        shoulderZ + .158 + .106 * (sniff + bow + drink));
    head.rotation.set(.035 + .44 * sniff + .13 * bow + groom * (.44 + .13 * nod) - .17 * sit + drink * (.285 + .015 * lap),
        (moving ? .08 * Math.sin(time * 1.82) : .3 * Math.sin(phase * 2) * (1 - drink)) + groom * .38 - nap * .52,
        -.24 * play * Math.sin(phase * 3) + .14 * sit * Math.sin(phase) + .19 * nap + .35 * flinch - .16 * swat);
    link(neck, 0, front - .018, shoulderZ, head.position.y, head.position.z);
    const blink = smoothstep(Math.cos(time * 2.15 + id), .983, .999);
    for (let i = 0; i < 2; i++) {
        eyes[i].scale.y = 1 - .94 * Math.max(blink, nap, groom * .6);
        ears[i].rotation.z = sides[i] * (.26 + .11 * Math.sin(time * 3 + i) + nap * .48 + .5 * (swat + flinch));
        ears[i].rotation.x = moving ? (cat ? .06 : .35) * Math.sin(step * tau + i) : .1 * nod;
    }
    tongue.visible = drink > .8 || groom > .2 || !cat && (play > .2 || trot);
    tongue.position.y = drink ? -.064 - .033 * lap : -.113 - .027 * (groom ? nod : Math.sin(time * 8));
    tongue.scale.y = drink ? .036 + .025 * lap : .065;

    for (const leg of legs) {
        const { fore, side } = leg;
        const baseZ = body.position.z + (fore ? half : -half);
        let footY = .055, footZ = baseZ;
        if (moving) {
            // Keep diagonal pairs together at a trot. For a walk the rear
            // foot leaves a little before the front foot on the same side.
            const cycle = (step + (side > 0 ? .5 : 0) + (fore ? 0 : trot ? .5 : .73)) % 1;
            const swing = Math.max(0, (cycle - stance) / (1 - stance));
            footZ += stride / 2 * (cycle < stance ? 1 - 2 * cycle / stance : -Math.cos(swing * Math.PI));
            footY += (trot ? .144 : .087) * Math.sin(swing * Math.PI);
        } else if (fore) {
            const lift = side > 0 ? groom * (.91 + .08 * nod) : play * (.5 + .5 * Math.sin(phase * 3));
            footZ += .355 * bow + .256 * nap + .09 * sit + .059 * (sniff + drink) + .107 * lift;
            footY += lift * (groom ? .46 : .14);
            if (side === (Math.floor(progress * 3) % 2 ? 1 : -1)) {
                footZ += swat * .44;
                footY += swat * .48;
            }
        } else footZ += .151 * sit + .141 * nap - .075 * bow;
        placeLeg(leg, fore ? front : rear, baseZ, footY, footZ);
        if (leg.hip) {
            // Rotate the bent hind leg about the hip without lifting the other paws.
            const lift = action === 'mark' ? weight : 0;
            leg.hip.position.set(.119, rear, baseZ);
            for (const part of [leg.top, leg.shin, leg.paw]) part.position.sub(leg.hip.position);
            leg.hip.rotation.z = lift * 1.41;
            animal.stream.visible = lift > .97;
            animal.stream.rotation.z = .024 * Math.sin(phase * 4);
        }
    }

    const low = Math.max(nap, sit);
    tail[0].position.set(0, rear + .045, body.position.z - half - .123);
    tail[0].rotation.set(lerp(cat ? -.89 : -1.19, -1.71, low),
        .72 * low + (cat ? .26 : .61) * (1 - nap) * Math.sin(time * (cat ? 2.2 : 8)), 0, 'YXZ');
    for (let i = 1; i < tail.length; i++) {
        const lift = cat ? (i < 3 ? .466 : i === 5 ? -.67 : .1) : .18;
        tail[i].rotation.x = lift * (1 - low);
        tail[i].rotation.z = .1 * Math.sin(time * 3.2 + i * .68) * (1 - nap) + low * .34;
    }
}

function targetAnimal(animal, pose, duration, movementTarget) {
    if (!pose) {
        animal.nextAction = null;
        animal.group.visible = false;
        if (animal.story) animal.story.status = 'Out of sight';
        return;
    }
    const pos = animal.group.position;
    const reset = !duration || !animal.group.visible ||
        Math.hypot(pose.x - pos.x, pose.z - pos.z) > Math.max(2, 11 * duration + .1);
    movementTarget(animal, pose, reset);
    const starting = animal.action !== pose.action || animal.progress > pose.progress;
    animal.fromProgress = reset ? pose.progress : starting ? 0 : animal.progress;
    animal.goalProgress = pose.progress;
    animal.nextAction = pose.action;
    if (pose.distance != null) {
        animal.fromDistance = reset ? pose.distance : animal.distance;
        animal.goalDistance = pose.distance;
    }
}

function animateAnimal(animal, time, blend, interpolateMovement) {
    if (!animal.nextAction) return;
    // Publish only after all four paws are posed, even on the first frame.
    interpolateMovement(animal, blend);
    animal.action = animal.nextAction;
    if (animal.goalDistance != null) animal.distance = lerp(animal.fromDistance, animal.goalDistance, blend);
    poseAnimal(animal, time, blend);
    if (animal.story) animal.story.status = activities[animal.action];
    animal.group.visible = true;
}

export function createPepper(world) {
    const dog = makeAnimal(world, 4, contactShade(.47));
    return {
        dog,
        apply: (pose, duration, target) => targetAnimal(dog, pose, duration, target),
        animate: (time, blend, interpolate) => animateAnimal(dog, time, blend, interpolate)
    };
}

export function createStrays(world) {
    const animals = world.strays = new Map();
    const shade = contactShade(.47);
    for (let id = 0; id < characters.length; id++) animals.set(id, makeAnimal(world, id, shade));
    return {
        apply(poses, duration, movementTarget) {
            for (const animal of animals.values())
                targetAnimal(animal, poses?.find(item => item.id === animal.id), duration, movementTarget);
        },
        animate(time, blend, interpolateMovement) {
            for (const animal of animals.values()) animateAnimal(animal, time, blend, interpolateMovement);
        }
    };
}
