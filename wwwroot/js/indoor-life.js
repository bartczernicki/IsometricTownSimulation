import * as THREE from 'three';

const descriptions = {
    sitting: 'Taking a seat', eating: 'Having a meal', reading: 'Reading a book', watching: 'Watching the feature',
    study: 'Working on a lesson', haircut: 'Getting a haircut', browse: 'Browsing the shelves',
    serve: 'Serving customers', prepare: 'Preparing food', teach: 'Teaching the summer class',
    barber: 'Giving a trim', repair: 'At the workbench', pack: 'Packing orders', asleep: 'Asleep',
    aisle: 'Walking inside', leafing: 'Leafing through a book', waiting: 'Waiting to be served',
    stocking: 'Setting out fresh produce', arranging: 'Unpacking supplies', breakfast: 'Preparing breakfast',
    sorting: 'Sorting the morning mail'
};

// The simulation owns admissions, completed visits and the direction of travel.
// Slots remain reserved when a different building is in view. A window
// and a lifted facade show the same guest following the same indoor route.
function destination(snapshot, n) {
    if (!n.active || !n.inside || n.vehicleId != null) return;
    if (n.interaction?.id.startsWith('room/')) return n.interaction.id.slice(5);
    const apartment = snapshot.apartments?.[n.id];
    if (apartment?.occupied && /^home-[012]$/.test(apartment.placeId))
        return 'place-' + (10 + Number(apartment.placeId[5]));
}

export function updateRoster(world, snapshot) {
    if (!world.interiors) return;
    const visits = world.visits ??= new Map();
    for (const [id, visit] of visits) {
        if (destination(snapshot, snapshot.neighbors[id]) === visit.id) continue;
        visit.room.occupants.delete(id);
        if (visit.slot) visit.slot.actor = null;
        visits.delete(id);
        // A physical arrival or departure can happen between changes to the
        // venue's reservations. Invalidate the cached count on either edge.
        world.placeState = null;
    }
    for (const n of snapshot.neighbors) {
        const id = destination(snapshot, n);
        if (!id) continue;
        const room = world.interiors.get(id);
        if (!room?.stations) continue;
        room.occupants ??= new Map();
        let visit = visits.get(n.id);
        if (!visit) {
            visit = { id, room, name: n.name, slot: null };
            visits.set(n.id, visit);
            room.occupants.set(n.id, visit);
            world.placeState = null;
        }
        const home = snapshot.apartments[n.id];
        const job = n.interaction?.kind;
        visit.preparing = job === 'stocking' || job === 'arranging' || job === 'breakfast' || job === 'sorting';
        const staff = job === 'worker' || visit.preparing;
        const prisoner = n.interaction?.kind === 'prisoner';
        if (visit.slot && !!visit.slot.station.cell !== prisoner) {
            visit.slot.actor = null;
            visit.slot = null;
        }
        if (!visit.slot) {
            const seats = room.seats ??= room.stations.map(station => ({ station, actor: null }));
            visit.slot = home.occupied ? seats[home.unit] :
                seats.find(s => s.actor == null && !!s.station.cell === prisoner && !!s.station.staff === staff) ??
                (staff && seats.find(s => s.actor == null && !s.station.staff && !s.station.cell));
            if (visit.slot) visit.slot.actor = n.id;
        }
        const station = visit.slot?.station;
        visit.progress = home.occupied ? 1 : n.interaction.progress;
        visit.kind = home.sleeping && station?.bed ? 'asleep' : visit.progress < 1 ? 'aisle' :
            visit.preparing ? job : station?.kind;
        visit.status = visit.kind === 'aisle' ? descriptions.aisle :
            station?.status || descriptions[visit.kind] || (staff ? 'Working inside' : 'Inside');
    }
    const station = world.interiors.get('place-6');
    if (station?.gate)
        station.gate.position.x = station.seats?.some(s => s.station.cell && s.actor != null &&
            visits.get(s.actor)?.kind === 'aisle') ? -1.62 : 0;
}

export function indoorDirectory(room) {
    return { name: 'Inside now', entries: Array.from(room.occupants ?? [], ([id, guest]) =>
        ({ id, name: guest.name, status: guest.status })) };
}

const point = new THREE.Vector3();
function route(visit, pose) {
    // A route starts just inside the real door. Its arc length, rather than
    // the number of corners, determines the walking speed along each leg.
    const { room, slot } = visit;
    const model = room.model;
    model.updateWorldMatrix(true, false);
    const start = model.worldToLocal(point.set(pose.x, room.floor, pose.z));
    const { station } = slot;
    const steps = [[start.x, start.z], ...(station.path ?? []), [station.x, station.z]];
    const segments = [];
    let total = 0;
    for (let i = 1; i < steps.length; i++) {
        const [x, z] = steps[i-1], dx = steps[i][0]-x, dz = steps[i][1]-z;
        const length = Math.hypot(dx, dz);
        if (length < .001) continue;
        segments.push({ x, z, dx, dz, length, offset: total, yaw: Math.atan2(dx, dz) });
        total += length;
    }
    return { total, segments };
}

export function interiorPose(visit, pose) {
    const { room, progress, kind, slot } = visit;
    const station = slot.station;
    const sleeping = kind === 'asleep';
    let { x, z, yaw } = sleeping ? station.bed : station;
    if (progress < 1) {
        const path = slot.route ??= route(visit, pose);
        const d = path.total * progress;
        const step = path.segments.find(s => d <= s.offset + s.length);
        if (step) {
            const t = (d - step.offset) / step.length;
            x = step.x + t * step.dx;
            z = step.z + t * step.dz;
            yaw = step.yaw + (pose.state === 'Returning to the door' ? Math.PI : 0);
        }
    }
    point.set(x, 0, z).applyMatrix4(room.model.matrixWorld);
    yaw += room.model.rotation.y;
    const interaction = { id: 'room/' + visit.id, kind: kind === 'leafing' ? 'reading' : kind, x: point.x, z: point.z, yaw,
        progress: (pose.phase % 9) / 9, seat: station.seat, bed: station.bed };
    return { ...pose, x: point.x, z: point.z, yaw, walking: kind === 'aisle', state: visit.status, interaction };
}
