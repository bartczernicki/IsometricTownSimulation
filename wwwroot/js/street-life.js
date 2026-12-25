import * as THREE from 'three';
import { paintLettering } from './lettering.js';
import { updateGarage } from './garage.js';
import { canvasTexture, mesh, backOfSign, beam, box, cylinder, rounded, sphere, text } from './world.js';

const brass = '#c4a76a', enamel = '#29463e';
const up = new THREE.Vector3(0, 1, 0);
// Public buildings keep their names and hours. Only stores hang reversible
// OPEN/CLOSED boards and the little chains supporting them on the door.
const noShopBoard = new Set(['school', 'hall', 'library', 'post', 'station', 'police']);

// Build static hardware before batching. Only the lamp materials, sign lettering,
// meter textures and articulated hose sections change during the day.
export function buildStreetLife(world, snapshot) {
    const { statics, layout } = world;
    const visor = new THREE.CylinderGeometry(.374, .374, .22, 12, 1, true, -Math.PI / 2, Math.PI);
    const paint = new THREE.MeshStandardMaterial({ color: enamel, side: THREE.DoubleSide });
    world.signals = (layout.signalSites ?? []).map(site => buildSignal(statics, site, visor, paint));
    for (const bay of layout.parkingBays ?? []) {
        if (bay.isService) continue;
        const apron = new THREE.Group();
        apron.position.set(bay.x, 0, bay.z);
        apron.rotation.y = bay.yaw;
        statics.add(apron);
        // Recesses have a paved base. Keep the through sidewalk visible across the driveway.
        const shallow = Math.min(...layout.roadX.map(x => Math.abs(bay.x - x)),
            ...layout.roadZ.map(z => Math.abs(bay.z - z))) < 5.6;
        const y = shallow ? .432 : .385;
        box(apron, '#929687', 0, y - .075, 0, 2.72, .15, 5.55);
        for (const end of [-1, 1])
            box(apron, '#e7debd', 0, y + .007, end * 2.7, 2.66, .012, .064);
    }
    world.venues = new Map();
    for (const place of snapshot.places ?? []) {
        if (place.id === 'cafe' || place.id === 'platform') continue;
        const story = world.storiesById.get(place.placeId);
        if (!story) continue;
        const building = story.object, doors = world.doors.filter(d => d.building === building);
        const signs = [], boards = [];
        if (doors.length) {
            const door = doors[Math.floor(doors.length / 2)];
            const step = place.id === 'gas' || place.id === 'police' ? .52 : .94;
            story.entrance = door.position.clone().add(new THREE.Vector3(0, 0, step).applyQuaternion(door.baseRotation));
        }
        for (const door of doors) {
            if (noShopBoard.has(place.id)) continue;
            const board = new THREE.Group();
            board.position.set(.68, 1.88, .21);
            door.leaf.add(board);
            for (const side of [-1, 1]) beam(door.leaf, brass, [.68, 2.37, .18], [.68 + side * .45, 1.88, .21], .013);
            box(board, '#754b30', 0, 0, 0, 1.27, .59, .056);
            boards.push(board);
            const reverse = text(board, '', 0, 0, -.035, 1.22, .54);
            reverse.rotation.x = Math.PI;
            board.reverse = reverse.material.map;
            const panel = text(board, '', 0, 0, .035, 1.22, .54);
            panel.material.emissiveMap = panel.material.map;
            panel.material.emissive.set('#fff6db');
            panel.material.emissiveIntensity = .24;
            signs.push(panel.material.map);
        }
        if (world.nightBlock && (place.id === 'tavern' || place.id === 'press')) {
            const room = place.id === 'tavern' ? world.nightBlock.club : world.nightBlock.press;
            signs.push(room.easel.material.map);
        }
        if (place.id === 'newsstand') {
            story.entrance = new THREE.Vector3(building.position.x, .5, building.position.z + 1.5);
            const panel = text(building, '', 0, 1.7, .965, 1.6, .45);
            backOfSign(panel, -.965);
            signs.push(panel.material.map);
        }
        if (place.id === 'hall') {
            story.entrance = new THREE.Vector3(building.position.x, .5, building.position.z - 4);
        }
        world.venues.set(place.id, { story, doors, signs, boards, building, glass: world.facades.get(building) });
    }
    for (const pump of world.pumps) makeHose(world, pump);
    updateStreetLife(world, snapshot, 0);
}

// A pair of separate enamel light boxes, readable from the opposite curb.
function walkLamps(base, site) {
    const lenses = [false, true].map(() => [false, true].map(walk => {
        const map = canvasTexture(160, 160, ctx => {
            ctx.fillStyle = '#090807';
            ctx.fillRect(0, 0, 160, 160);
            ctx.textAlign = 'center';
            ctx.fillStyle = walk ? '#fffaf3' : '#ff7325';
            ctx.font = 'bold 76px sans-serif';
            if (!walk) ctx.fillText('DONT', 80, 70, 143);
            ctx.fillText('WALK', 80, walk ? 108 : 146, 143);
        });
        return new THREE.MeshBasicMaterial({ map, toneMapped: false });
    }));
    for (const sx of [-1, 1]) for (const sz of [-1, 1]) {
        const pole = new THREE.Group();
        base.add(pole);
        const offset = sx === sz ? site.walkPostOffset : site.signalPostOffset;
        pole.position.set(sx * offset, 0, sz * offset);
        if (sx === sz) {
            cylinder(pole, enamel, 0, 3.15, 0, .1, 5.55);
            cylinder(pole, enamel, 0, .85, 0, .18, .9);
            sphere(pole, brass, 0, 5.94, 0, .15);
        }
        for (let axis = 0; axis < 2; axis++) {
            const face = new THREE.Group();
            pole.add(face);
            face.rotation.y = axis ? -sx * Math.PI / 2 : sz > 0 ? Math.PI : 0;
            for (let i = 0; i < 2; i++) {
                // Keep the lower signal above both pedestrians and turning delivery trucks.
                const y = 5.26 - i * .97;
                rounded(face, '#d69721', 0, y, .33, .94, .96, .39);
                rounded(face, '#221d15', 0, y, .535, .83, .86, .052);
                mesh(face, 'plane', lenses[axis][i], 0, y, .565, .765, .8);
                for (const s of [-1, 1]) box(face, '#946123', s * .478, y, .36, .055, .14, .23);
            }
        }
    }
    return lenses;
}

function buildSignal(statics, site, visor, paint) {
    const base = new THREE.Group();
    statics.add(base);
    base.position.set(site.x, 0, site.z);
    for (const s of [-1, 1]) {
        // Inside the sidewalk corner, between the turning lane and the crosswalk.
        // Farther out, a delivery truck's tail swings across the post on departure.
        const x = s * site.signalPostOffset, z = -s * site.signalPostOffset;
        cylinder(base, enamel, x, 5.25, z, .105, 9.8);
        cylinder(base, enamel, x, 1.08, z, .25, 1.34);
        cylinder(base, brass, x, 1.78, z, .18, .14);
        sphere(base, brass, x, 10.13, z, .17);
        beam(base, '#393f36', [x, 9.92, z], [0, 9.47, 0], .037);
        for (const turn of [0, Math.PI / 2]) {
            const arm = new THREE.Group();
            arm.rotation.y = turn;
            base.add(arm);
            box(arm, '#eee1bd', s * 1.68, .438, s * 5.26, 3.24, .018, .22);
        }
    }
    cylinder(base, enamel, 0, 9.18, 0, .1, .64);
    rounded(base, enamel, 0, 7.56, 0, 1.13, 2.66, 1.13);
    for (const y of [6.2, 8.92]) {
        rounded(base, enamel, 0, y, 0, 1.35, .16, 1.35);
        rounded(base, brass, 0, y + .07, 0, 1.29, .045, 1.29);
    }
    // Keep the stop lens a saturated ruby. The green channel in the old
    // warm red clipped towards amber under bright sunlight and bloom.
    const axes = [false, true].map(() => ['#ff0010','#ffc043','#5df5a6'].map((color, i) =>
        new THREE.MeshStandardMaterial({ color: i ? '#272d26' : '#240002', emissive: color,
            emissiveIntensity: 0, roughness: i ? .28 : .61, toneMapped: i !== 0 })));
    for (let face = 0; face < 4; face++) {
        const panel = new THREE.Group();
        panel.rotation.y = face * Math.PI / 2;
        base.add(panel);
        axes[face % 2].forEach((light, i) => {
            const y = 8.37 - i * .81;
            sphere(panel, '#182e27', 0, y, .565, .39, .39, .09);
            sphere(panel, light, 0, y, .665, .323, .323, .153);
            // Rolled metal visor over each individual glass lens.
            const hood = new THREE.Mesh(visor, paint);
            hood.rotation.x = -Math.PI / 2;
            hood.position.set(0, y, .682);
            panel.add(hood);
        });
    }
    return { site, axes, walk: walkLamps(base, site) };
}

function drawSign(texture, open) {
    paintLettering(texture, open ? 'OPEN' : 'CLOSED', '#ffedc5', open ? '#255345' : '#833e32');
}

const clock = hour => ((hour % 12) || 12) + (hour % 24 < 12 ? ' AM' : ' PM');
export function updateStreetLife(world, snapshot, night) {
    updateGarage(world, snapshot.repairs);
    if (!world.venues) return;
    world.signals.forEach((signal, i) => {
        const phase = snapshot.signals[i];
        if (phase === signal.phase) return;
        signal.phase = phase;
        signal.axes.forEach((axis, j) => {
            const lit = phase === (j ? 'east-west' : 'north-south') ? 2 :
                phase === (j ? 'east-amber' : 'north-amber') ? 1 : 0;
            signal.walk[j].forEach((light, i) => light.color.setScalar((i === 1) === (lit === 2) ? 1.35 : .028));
            axis.forEach((light, index) => { light.emissiveIntensity = index === lit ? 2.95 : .027; });
        });
    });
    if (world.placeState !== snapshot.places || world.lightLevel !== night || world.servicePhase !== snapshot.service?.phase) {
        world.placeState = snapshot.places;
        world.lightLevel = night;
        world.servicePhase = snapshot.service?.phase;
        for (const mat of world.facades.values()) mat.emissiveIntensity = .04 + night * 1.65;
        for (const place of snapshot.places ?? []) {
            const site = world.venues.get(place.id);
            if (!site) continue;
            const { open, opens, closes, visitors } = place;
            if (site.open !== open) {
                site.signs.forEach(map => drawSign(map, open));
                site.boards.forEach(board => drawSign(board.reverse, !open));
                for (const door of site.doors) door.closed = !open;
                site.building.userData.closed = !open;
                site.open = open;
            }
            if (site.glass) site.glass.emissiveIntensity = open ? .08 + night * (visitors ? 1.88 : 1.15) : .01 + night * .03;
            if (place.id === 'theater') world.marquee?.update(open, night);
            const story = site.story;
            const allDay = opens === 0 && closes === 24;
            const wet = place.id === 'hall' && snapshot.weather === 'rain' && snapshot.time >= opens && snapshot.time < closes;
            story.status = allDay ? 'Open around the clock' : wet ? 'Closed for rain' :
                open ? 'Open · Closes at ' + clock(closes) : 'Closed · Opens at ' + clock(opens);
            story.hours = allDay ? '24 hours' : clock(opens) + ' – ' + clock(closes);
            const room = world.interiors?.get(story.id);
            const bodies = room?.stations ? room.occupants?.size ?? 0 : visitors;
            story.visitors = bodies === 1 ? '1 person here' : bodies + ' people here';
            if (place.id === 'police') {
                const held = room?.seats?.filter(s => s.station.cell && s.actor != null).length ?? 0;
                story.visitors += ' · Holding cell ' + held + '/4';
            }
            if (place.id === 'diner') {
                const patio = snapshot.places.find(p => p.id === 'cafe');
                if (patio) story.visitors += patio.open ? ' · Patio ' + patio.visitors + '/6' :
                    snapshot.weather === 'rain' ? ' · Patio closed for rain' : ' · Patio closed';
            }
            if (place.id === 'gas' && snapshot.service && open) story.visitors +=
                snapshot.service.phase === 'filling' ? ' · Pump in use' : ' · Motorist expected';
        }
    }
    for (const pump of world.pumps) updateHose(pump, snapshot.service);
}

function makeHose(world, pump) {
    const rig = new THREE.Group();
    rig.position.set(pump.x, .45, pump.z);
    world.dynamic.add(rig);
    pump.nozzle = new THREE.Group();
    rig.add(pump.nozzle);
    rounded(pump.nozzle, enamel, 0, 0, 0, .12, .23, .26);
    beam(pump.nozzle, '#bfb399', [0,.035,.1],[0,.02,.41],.046);
    pump.segments = Array.from({ length: 14 }, () => cylinder(rig, '#303b32', 0,0,0,.048,1));
    pump.arc = new THREE.CatmullRomCurve3([
        new THREE.Vector3(.55,2.65,0), new THREE.Vector3(1.19,1.5,0),
        new THREE.Vector3(1,.34,0), new THREE.Vector3(.55,.9,0)]);
    pump.last = new THREE.Vector3();
    pump.point = new THREE.Vector3();
    pump.direction = new THREE.Vector3();
}

function updateHose(pump, service) {
    const t = service?.phase === 'filling' && Math.abs(service.pumpX - pump.x) < .2 ? service.progress : -1;
    if (t === pump.time) return;
    pump.time = t;
    const reach = THREE.MathUtils.smoothstep(Math.min(t,1 - t),0,.13);
    const { arc, point, last, direction, segments } = pump;
    arc.points[1].z = reach * .26;
    arc.points[2].set(1 + reach * .5, .34 + reach * .19, reach * .76);
    arc.points[3].set(.56 + reach * .83, .9 + .37 * reach, .12 + 2.06 * reach);
    pump.nozzle.position.copy(arc.points[3]);
    pump.nozzle.rotation.x = .1 + (1 - reach) * -1.62;
    last.copy(arc.points[0]);
    for (let i = 0; i < segments.length; i++) {
        const part = segments[i];
        arc.getPoint((i + 1) / segments.length, point);
        direction.subVectors(point, last);
        part.scale.y = direction.length() + .025;
        part.quaternion.setFromUnitVectors(up, direction.normalize());
        part.position.lerpVectors(last,point,.5);
        last.copy(point);
    }
    const amount = (12 * THREE.MathUtils.clamp((t - .13)/.74, 0, 1)).toFixed(2).padStart(5,'0');
    if (amount === pump.amount) return;
    pump.amount = amount;
    paintLettering(pump.meter, amount, '#ffebbf', '#243a32', { meter: true, border: false });
}
