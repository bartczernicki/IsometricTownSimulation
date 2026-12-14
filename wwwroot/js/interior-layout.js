// Model-local X/Z, with +Z toward the front door. Floor, seat and bed heights
// are world elevations, as in the park and the platform. Guests precede staff.
const back = Math.PI, right = Math.PI / 2, left = -right;
const sides = [-1, 1];
const chair = 1.08;
const station = (kind, x, z, yaw, path, seat, staff = false) =>
    ({ kind, x, z, yaw, path, seat, staff });
const room = (site, width, depth, stations, height = 4.2, centerZ = 0, floor = .54) =>
    ({ site, width, depth, height, centerZ, floor, stations });

function shop(site, width, xs, kind, staffX) {
    const door = width / 3;
    const z = site === 'barber' ? -.08 : site === 'books' ? .24 : -.23;
    const staffZ = site === 'barber' ? -1.14 : site === 'books' ? -1.78 : -2.39;
    const stations = xs.map(x => station(kind, x, z, back, [[door, 3.55], [door, 1.45], [x, 1.45]],
        kind === 'browse' ? undefined : site === 'barber' ? 1.19 : chair));
    const role = { bakery: 'prepare', barber: 'barber', post: 'pack' }[site] ?? 'serve';
    for (const x of staffX)
        stations.push(station(role, x, staffZ, 0, [[door, 3.55], [door, staffZ]], undefined, true));
    // A reservation can be released while its customer is walking out.
    // Let the next arrival browse the front display until the counter clears.
    for (const x of [-1.8, -.67, .46, 1.59])
        stations.push(station(site === 'books' ? 'browse' : 'waiting', x, 2.24, site === 'books' ? 0 : back,
            [[door, 3.55], [door, 1.45], [x, 1.45]]));
    return room(site, width, 8.5, stations);
}

function cinema() {
    const stations = [];
    for (const z of [-.76, 1.14]) for (const step of [1.9, 3.29, 4.68, 6.07]) for (const side of sides) {
        const x = step * side;
        stations.push(station('watching', x, z, back, [[0, 4.25], [0, z - .94], [x, z - .94]], chair));
    }
    for (const s of sides) stations.push(station('serve', s * 6.78, 2.92, s * left,
        [[0, 4.25], [0, 3.25], [s * 5.85, 3.25]], undefined, true));
    return room('theater', 16, 10, stations, 5.7);
}

function diner() {
    const stations = [];
    for (const x of [-5.67, -3.81, 3.81, 5.67, -1.97, -.65, .65, 1.97]) {
        const booth = Math.abs(x) > 3;
        const yaw = booth ? (Math.abs(x) > 5 ? left : right) * Math.sign(x) : back;
        stations.push(station('eating', x, booth ? 1.1 : .19, yaw, [[6.5, 2.55], [x, 2.55]], booth ? chair : 1.22));
    }
    for (const s of sides) stations.push(station(s < 0 ? 'prepare' : 'serve', s * 2.35, -1.8,
        s < 0 ? back : 0, [[6.5, 2.55], [6.88, 1.52], [6.88, -1.8]], undefined, true));
    return room('diner', 16.5, 6.5, stations, 3.9);
}

function stationHall() {
    const stations = sides.map(s => station('browse', s * 1.25, -1.14, back,
        [[0, 3.54], [0, .35], [s * 1.25, .35]]));
    for (const s of sides) for (const x of [3.14, 4.41, 5.68])
        stations.push(station('sitting', x * s, 1.36, back, [[0, 3.54], [0, .35], [x * s, .35]], chair));
    for (const s of sides) stations.push(station('serve', s * 1.25, -2.97, 0,
        [[0, 3.54], [0, .35], [s * 3.68, .35], [s * 3.68, -2.97]], undefined, true));
    return room('station', 16, 8.5, stations);
}

function policeStation() {
    const stations = [];
    for (const x of [-4.98, -3.69, -2.4, -1.11])
        stations.push({ ...station('sitting', x, -2.72, 0, [[4, 3.53], [-.47, 2.04], [-.47, -1.44], [x, -1.44]], chair),
            cell: true, status: 'In the holding cell' });
    for (const x of [2.12, 3.57]) {
        stations.push({ ...station('pack', x, -1.47, 0, [[4, 3.53], [4.9, 2], [4.9, -1.47]], undefined, true),
            status: 'At the police desk' });
        stations.push({ ...station('waiting', x, .64, back, [[4, 3.53], [x, 1.76]]), status: 'At the front counter' });
    }
    return room('police', 12, 8.5, stations);
}

function classroom() {
    const stations = [];
    for (const z of [-1.13, .23, 1.59, 2.95]) for (const column of [1.42, 3.78, 5]) for (const s of sides) {
        const aisle = column < 2 ? 0 : s * (column > 4 ? 5.88 : 2.6);
        const path = [[0, 4.02]];
        if (aisle) path.push([aisle, 4.02]);
        path.push([aisle, z]);
        stations.push(station('study', column * s, z, back, path, .994));
    }
    for (const s of sides) stations.push(station('teach', s * (s < 0 ? 3.91 : 1.13), -3.1, 0,
        [[0, 4.02], [0, -3.1]], undefined, true));
    return room('school', 13, 9.5, stations);
}

function market() {
    const stations = [];
    for (const x of [-1.82, -.62, .62, 1.82])
        stations.push(station('browse', x, -1.3, back, [[0, 4.19], [0, -.58], [x, -.58]]));
    for (const s of sides) for (const row of [.26, 2.24]) for (const aisle of [1.98, 4.77]) {
        const x = s * aisle;
        stations.push(station('browse', x, row, s * (aisle < 3 ? right : left), [[0, 4.19], [x, 4.19]]));
    }
    for (const s of sides) stations.push(station('serve', 1.34 * s, -3.34, 0,
        [[0, 4.19], [s * 4.78, 4.19], [s * 4.78, -3.34]], undefined, true));
    return room('market', 13, 10, stations);
}

function narrowShop(site) {
    const reading = site === 'library';
    const stations = [];
    for (const z of (reading ? [-.55, 1.43, 2.79] : [-.55, 1.43])) for (const s of sides)
        stations.push(station(reading ? 'reading' : 'browse', s * .89, z, s * right,
            [[0, 3.28], [0, z]], reading ? chair : undefined));
    stations.push(station(reading ? 'serve' : 'pack', .61, -2.75, 0,
        [[0, 3.28], [0, -1.4], [-.97, -1.4], [-.97, -2.75]], undefined, true));
    // The reading room admits twelve customers, the co-op eight. Fill
    // desks first and leave the center of the aisle free for circulation.
    for (const z of (reading ? [.44, -1.34, 3.55] : [2.68, .44])) for (const s of sides)
        stations.push(station(reading ? 'leafing' : 'browse', s * .89, z, s * right, [[0, 3.28], [0, z]]));
    return room(site, 4, 8, stations, 3.55);
}

function cottage(site) {
    const stations = [-3.84, -1.86, 1.86, 3.84].map((x, i) => {
        const lounge = i < 2;
        const z = [1.14, 2.48, .81, 2.65][i];
        const seat = station(lounge ? 'sitting' : 'eating', lounge ? -3.82 : 2.08, z,
            lounge ? right : i === 2 ? 0 : back,
            [[0, 3.52], [0, z], [lounge ? -3.07 : 1.38, z]], 1.69);
        seat.bed = { x, z: -2.29, yaw: 0, top: 1.81, path: [[0, 3.52], [0, -.06], [x < 0 ? -2.85 : 2.85, -.06],
            [x < 0 ? -2.85 : 2.85, -2.29]] };
        return seat;
    });
    return room(site, 9.5, 8, stations, 4.28, 0, 1.16);
}

export const interiorLayout = {
    'place-0': shop('barber', 9, [-1.96, .82], 'haircut', [-1.96, .82]),
    'place-1': shop('pharmacy', 9, [-2.6, -1.29, .02, 1.33], 'sitting', [-2.09, .86]),
    'place-2': shop('bakery', 9, [-2.6, -1.29, .02, 1.33], 'browse', [-2.09, .86]),
    'place-3': shop('hardware', 9.2, [-2.97, -1.84, -.71, .42, 1.55], 'browse', [-2.09, .86]),
    'place-4': shop('books', 9.2, [-2.34, -.69, .96], 'reading', [-.67]),
    'place-5': shop('post', 9.2, [-2.6, -1.29, .02, 1.33], 'browse', [-2.09, .86]),
    'place-6': policeStation(),
    'place-7': cinema(),
    'place-8': diner(),
    // Only the repair crew can enter the bays. Visitors and sales staff
    // share the aisle along the office windows, clear of moving vehicles.
    'place-9': room('gas', 12, 8.2, [
        station('browse', -1.34, .91, left, [[0, 1.26], [-1.34, 1.26]]),
        station('browse', 1.34, .91, right, [[0, 1.26], [1.34, 1.26]]),
        station('browse', -4.39, 1.01, back, [[0, 1.26], [-4.39, 1.26]]),
        station('serve', -2.68, .91, right, [[0, 1.26], [-2.68, 1.26]], undefined, true),
        station('serve', 2.68, .91, left, [[0, 1.26], [2.68, 1.26]], undefined, true)
    ], 4.38, -2.4, .43),
    'place-10': cottage('home-0'),
    'place-11': cottage('home-1'),
    'place-12': cottage('home-2'),
    'place-13': stationHall(),
    // The studio and station keep their own live actors and furnishings.
    studio: room('studio', 14, 8.5, null, 5.7, 0, .43),
    firehouse: room('firehouse', 18, 11, null, 7, 0, .43),
    school: classroom(),
    market: market(),
    library: narrowShop('library'),
    cooperative: narrowShop('cooperative')
};
