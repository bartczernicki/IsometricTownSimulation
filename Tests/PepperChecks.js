import * as THREE from 'three';
import { createPepper } from '/js/strays.js';

export function runPepperChecks() {
    const check = (ok, msg) => { if (!ok) throw new Error(msg); };
    const pepper = createPepper({ dynamic: new THREE.Group() });
    const { dog } = pepper;
    const target = animal => animal.group.position.set(0, .43, 0);
    const stationary = () => {};
    const frame = (action, progress, distance = 0) => {
        pepper.apply({ x: 0, z: 0, action, progress, distance }, 0, target);
        pepper.animate(4, 1, stationary);
        dog.group.updateMatrixWorld(true);
    };
    const pawHeights = () => dog.legs.map(l => l.paw.getWorldPosition(new THREE.Vector3()).y);
    frame('walk', 0, .1);
    const step = pawHeights();
    frame('walk', 0, .34);
    check(pawHeights().some((h, i) => Math.abs(h - step[i]) > .025), 'Distance did not move paws');
    const head = dog.head.position.y;
    frame('sniff', .5);
    check(dog.head.position.y < head - .25 && !dog.stream.visible, 'Did not sniff before lifting a leg');
    frame('mark', 0);
    check(!dog.stream.visible, 'Stream appeared before leg rose');
    frame('mark', .5);
    const paws = pawHeights();
    check(dog.stream.visible && paws.filter(h => h > .76).length === 1 &&
        paws.filter(h => Math.abs(h - .485) < .001).length === 3, 'Expected three planted paws and a lifted hind leg');
    frame('mark', 1);
    check(!dog.stream.visible && pawHeights().every(h => Math.abs(h - .485) < .001), 'Leg did not come back down');
    frame('trot', 0, .58);
    check(dog.group.visible && !dog.stream.visible && pawHeights().some(h => h > .52), 'Missing catch-up trot');
    pepper.apply(null, .1, target);
    pepper.animate(5, 1, stationary);
    check(!dog.group.visible, 'Pepper remained visible without an owner');
    return { sniff: true, legLift: true, trot: true };
}
