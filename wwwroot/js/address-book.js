import { dwelling } from './apartment.js';
import { indoorDirectory } from './indoor-life.js';
import * as THREE from 'three';

// A single record per physical pane. Instance indices, apartment numbers and
// resident IDs stay fixed as the population slider moves.
export function bindAddresses(scene, world, snapshot) {
    const address = world.address = { byResident: [], byBuilding: new Map(), panes: new Map(), mark: new THREE.Group() };
    for (const { placeId, unit, residentId } of snapshot.apartments ?? []) {
        const home = world.storiesById.get(placeId);
        const apartment = world.apartments.get(placeId);
        if (!home || !apartment) continue;
        const matrix = new THREE.Matrix4();
        apartment.windows.getMatrixAt(unit, matrix);
        const position = new THREE.Vector3().setFromMatrixPosition(matrix);
        // +Z of each window always faces the street or the courtyard.
        const normal = new THREE.Vector3(0, 0, 1).transformDirection(matrix);
        const bedrooms = home.kind === 'APARTMENTS' ? dwelling(world.seed, home.id, unit).bedrooms : 0;
        const door = { matrix, position, normal, home, residentId, unit, bedrooms };
        address.byResident[residentId] = door;
        if (!address.byBuilding.has(home.id)) {
            address.byBuilding.set(home.id, []);
            address.panes.set(home.id, apartment.windows);
            const door = world.doors.find(d => d.building === home.object);
            if (door) home.entrance = door.position.clone().add(new THREE.Vector3(0, 0, .95).applyQuaternion(door.baseRotation));
        }
        address.byBuilding.get(home.id)[unit] = door;
    }

    for (const [stroke, ink, layer] of [[.098, '#17302b', 12], [.054, '#ffcf65', 13]]) {
        const outline = new THREE.Shape();
        const half = .557 + stroke / 2;
        outline.moveTo(-half, -half);
        outline.lineTo(half, -half);
        outline.lineTo(half, half);
        outline.lineTo(-half, half);
        outline.closePath();
        const inner = new THREE.Path();
        const gap = half - stroke;
        inner.moveTo(-gap, -gap);
        inner.lineTo(-gap, gap);
        inner.lineTo(gap, gap);
        inner.lineTo(gap, -gap);
        inner.closePath();
        outline.holes.push(inner);
        const outlineMesh = new THREE.Mesh(new THREE.ShapeGeometry(outline), new THREE.MeshBasicMaterial({
            color: ink, transparent: true, opacity: .96, depthTest: false, depthWrite: false,
            side: THREE.DoubleSide, toneMapped: false
        }));
        outlineMesh.renderOrder = layer;
        address.mark.add(outlineMesh);
    }
    address.mark.visible = false;
    address.mark.matrixAutoUpdate = false;
    scene.add(address.mark);
}

// First pick the visible building using the ordinary scene raycast. Only at
// close range test its panes, avoiding tiny targets in the town overview.
export function residentAtWindow(state, building) {
    const address = state.world.address;
    const windows = address.panes.get(building);
    if (!windows || state.camera.zoom < 4) return null;
    const hit = state.raycaster.intersectObject(windows, false)[0];
    if (!hit || hit.face.normal.z < .9) return null;
    const door = address.byBuilding.get(building)[hit.instanceId];
    if (!door || door.normal.dot(state.raycaster.ray.direction) > -.18) return null;
    return state.snapshot.neighbors[door.residentId]?.active ? door.residentId : null;
}

export function roomView(state, person) {
    const entry = state.world.address.byResident[person];
    if (!entry) return null;
    const { position, normal } = entry;
    // A low angle keeps the windows underneath the cottage porches visible.
    const elevation = entry.home.kind === 'HOME' && position.y < 5 ? 29 : 45;
    const offset = normal.clone().multiplyScalar(102);
    offset.x += normal.z * 9;
    offset.z -= normal.x * 9;
    offset.y = elevation;
    return { target: position.clone(), offset };
}

export function markRoom(state) {
    const { mark, byResident } = state.world.address;
    const n = state.selected.startsWith('person-') ? Number(state.selected.slice(7)) : -1;
    const occupant = state.snapshot.neighbors[n];
    const id = state.windowId ?? (state.snapshot.apartments?.[n]?.occupied &&
        occupant?.interaction?.kind !== 'balcony' ? n : -1);
    const entry = byResident[id];
    mark.visible = !!entry && state.snapshot.neighbors[id].active;
    if (mark.visible && mark.userData.resident !== id) {
        mark.userData.resident = id;
        mark.matrix.copy(entry.matrix);
        mark.matrixWorldNeedsUpdate = true;
    }
    return mark.visible;
}

function atHome(neighbor, room) {
    if (!neighbor.active) return 'Away';
    if (neighbor.interaction?.kind === 'balcony') return 'On the balcony';
    if (room.sleeping) return 'Asleep';
    if (room.lit) return 'Home · Light on';
    if (neighbor.activity === 'evening') return 'Heading home';
    return 'Out';
}

const roles = {
    barsetup: 'Polishing the glassware', barclean: 'Cleaning up after last call',
    bartender: 'Tending bar', piano: 'At the piano', toast: 'At the bar', supper: 'Having supper',
    swingdance: 'Dancing', printing: 'Running the press', typing: 'Typing', bundling: 'Stacking papers'
};

// The registered owner can be elsewhere, and the police wagon changes drivers.
// Use the live boarding records for the buttons, independently of the home link.
function onBoard(car, neighbors) {
    const riders = [];
    if (!car.active) return riders;
    for (const id of car.occupants ?? []) {
        const person = neighbors[id];
        if (!person?.active || person.vehicleId !== car.id) continue;
        const driving = car.kind === 'police' ? person.role === 'officer' : id === car.ownerId;
        if (driving) riders.unshift({ id, name: person.name, status: car.kind === 'bicycle' ? 'Rider' : 'Driver' });
        else riders.push({ id, name: person.name, status: 'Passenger' });
    }
    return riders;
}

// Only send a directory to Blazor for the one story currently being read.
export function directory(state, id) {
    if (!id) return null;
    const { neighbors, apartments, cars } = state.snapshot;
    const { byResident, byBuilding } = state.world.address;
    const car = id.startsWith('car-') ? cars[Number(id.slice(4))] : null;
    const roster = car ? { onBoard: onBoard(car, neighbors) } : null;
    if (car?.kind === 'police') return roster;
    const n = id.startsWith('person-') ? Number(id.slice(7)) : car?.ownerId;
    if (car) roster.ownerName = neighbors[n]?.name;
    if (n != null && byResident[n] && neighbors[n].active) {
        const { home, unit } = byResident[n];
        return { home: home.id, resident: n, bedrooms: byResident[n].bedrooms, name: home.name, room: (home.kind === 'HOME' ? 'Room ' : 'Apt. ') + (unit + 1),
            status: atHome(neighbors[n], apartments[n]), lit: apartments[n].lit, ...roster };
    }
    if (car) return roster;
    const doors = byBuilding.get(id);
    if (doors) {
        const entries = [];
        for (const door of doors) {
            const person = neighbors[door.residentId];
            if (!person.active) continue;
            const room = apartments[person.id];
            entries.push({ id: person.id, name: person.name, bedrooms: door.bedrooms, number: room.unit + 1, status: atHome(person, room), lit: room.lit });
        }
        return { name: 'Residents', entries };
    }
    const room = state.world.interiors?.get(id);
    if (room?.stations && id !== 'tavern' && id !== 'press') return indoorDirectory(room);
    if (id === 'tavern' || id === 'press' || id === 'studio') {
        const entries = neighbors.filter(n => n.active && n.interaction?.id.startsWith(id + '/')).map(n =>
            ({ id: n.id, name: n.name, status: roles[n.interaction.kind] ?? 'Walking inside' }));
        return { name: 'Inside now', entries };
    }
    return null;
}
