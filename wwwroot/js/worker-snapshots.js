// One decoder per simulation owner, paired with IsometricTownSimulation/WorkerSnapshots.cs.
// Object property order is the same as a full snapshot, including explicit nulls.
export class WorkerSnapshots {
    sequence = 0;
    decodeMilliseconds = 0;

    decode(json) {
        const start = performance.now();
        const packet = JSON.parse(json);
        if (!this.sequence) {
            if (!packet.layout || packet.sequence !== undefined) throw new Error('Missing initial life snapshot.');
            this.initial = packet;
            this.apartments = packet.apartments;
            this.places = packet.places;
            this.moments = packet.moments;
            this.debug = packet.debug;
            this.sequence++;
            this.decodeMilliseconds += performance.now() - start;
            return packet;
        }
        const initial = this.initial;
        if (packet.sequence !== this.sequence || packet.neighbors.length !== initial.neighbors.length ||
            packet.cars.length !== initial.cars.length || (packet.apartments && packet.apartments.length !== initial.apartments.length))
            throw new Error('Life snapshot does not match the current worker stream.');
        const cars = packet.cars.map((row, i) => {
            const { id, kind, ownerId } = initial.cars[i];
            const [x, z, yaw, velocity, status, active, turn, occupants, broken, revision, lights, hood = 0] = row;
            return { id, kind, x, z, yaw, velocity, status, active, turn, ownerId, occupants, broken, revision, hood,
                driving: !!(lights & 1), responding: !!(lights & 2), boarding: !!(lights & 4), frustrated: !!(lights & 8) };
        });
        const neighbors = packet.neighbors.map((row, i) => {
            const { id, name, role, female, appearance } = initial.neighbors[i];
            const [x, z, yaw, state, phase, flags, actionProgress, vehicleId, activity, emotion, revision, carriedItem, interaction = null] = row;
            return { id, name, role, female, x, z, yaw, state, phase, active: !!(flags & 1),
                walking: !!(flags & 2), inside: !!(flags & 4), actionProgress, vehicleId, activity, emotion,
                revision, appearance, carriedItem, interaction };
        });
        if (packet.apartments) this.apartments = packet.apartments.map((flags, i) => {
            const { placeId, unit, residentId } = initial.apartments[i];
            return { placeId, unit, occupied: !!(flags & 1), sleeping: !!(flags & 2), lit: !!(flags & 4), residentId };
        });
        if (packet.places) {
            if (packet.places.length !== initial.places.length) throw new Error('The shop roster changed during an update.');
            this.places = packet.places.map((flags, i) => ({ ...initial.places[i], open: !!(flags & 1), visitors: flags >> 1 }));
        }
        // Omitted means the current overlay is still valid. Explicit null turns it off.
        if ('debug' in packet) this.debug = packet.debug;
        if ('moments' in packet) this.moments = packet.moments;
        this.sequence++;
        this.decodeMilliseconds += performance.now() - start;
        const { time, elapsed, weather, paused, speed, train } = packet;
        return { time, elapsed, weather, paused, speed, cars, neighbors, debug: this.debug, train, layout: initial.layout,
            apartments: this.apartments, places: this.places, signals: packet.signals, service: packet.service ?? null,
            moments: this.moments, strays: packet.strays ?? [], repairs: packet.repairs ?? [],
            groundMarks: packet.groundMarks ?? [], pepper: packet.pepper ?? null, visitors: packet.visitors ?? [], fire: packet.fire ?? null };
    }
}
