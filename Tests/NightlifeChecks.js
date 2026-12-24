// Inspect the visible room, its actual residents, the bulletin and the
// clock presets together. Run on both the worker and the local fallback.
export async function runNightlifeChecks() {
    const state = window.__renderState(), { world } = state;
    const ui = selector => document.querySelector(selector);
    const all = selector => [...document.querySelectorAll(selector)];
    const wait = ms => new Promise(done => setTimeout(done, ms));
    const check = (yes, message) => { if (!yes) throw new Error(message); };
    const until = async (test, message) => {
        const end = performance.now() + 15000;
        while (!test()) { check(performance.now() < end, message); await wait(35); }
    };
    const panel = async open => {
        if (!!ui('#time') !== open) ui('.icon-button').click();
        await until(() => !!ui('#time') === open, 'Could not toggle clock panel');
    };
    const preset = async (label, hour) => {
        await panel(true);
        const choice = all('.clock-presets button').find(b => b.textContent.trim() === label);
        check(choice, 'No preset ' + label);
        choice.click();
        await until(() => state.snapshot.time === hour && state.environmentSnapshot === state.snapshot &&
            choice.getAttribute('aria-pressed') === 'true', 'Clock did not change to ' + label);
        await panel(false);
    };
    const scrub = async hour => {
        await panel(true);
        const input = ui('#time');
        input.value = hour;
        input.dispatchEvent(new Event('input', { bubbles: true }));
        await until(() => state.snapshot.time === hour && state.environmentSnapshot === state.snapshot, 'Stale hour ' + hour);
    };
    const place = async (id, card = true) => {
        const dock = ui('.places-control select');
        dock.value = id;
        check(dock.value === id, 'Missing place ' + id);
        dock.dispatchEvent(new Event('change', { bubbles: true }));
        await until(() => dock !== ui('.places-control select') && !state.viewTween &&
            (card ? state.selected === id && ui('.story-card h2') : !state.selected), 'Did not visit ' + id);
        await wait(120);
    };
    const patrons = id => state.snapshot.neighbors.filter(r => r.active && r.activity === id && r.interaction);
    function checkRoom(id, name, count, tasks) {
        const room = world.nightBlock[name];
        const members = patrons(id);
        check(members.length === count && room.open === !!count && !!room.light.intensity === !!count,
            'Room occupied/lit incorrectly ' + name);
        check(room.closed.visible && room.entrance.pivot.visible && !room.revealed,
            'The shift lifted the roof at ' + name);
        const hour = state.snapshot.places.find(p => p.id === id);
        check(hour.open === !!count && hour.visitors === count, 'Wrong visitors at ' + id + ': ' + hour.visitors);
        const poses = new Set();
        for (const person of members) {
            const { group } = state.life.people[person.id];
            const slot = Number(person.interaction.id.split('/')[1]);
            check(!poses.has(slot), 'Occupied chair twice');
            poses.add(slot);
            const target = world.layout[id][slot];
            check(person.appearance.category !== 'child' && person.inside && !state.snapshot.apartments[person.id].lit &&
                person.interaction.kind === target.task && group.visible, 'Incorrect occupant at ' + name);
            check(Math.abs(group.position.x - room.x - target.x) < .08 &&
                Math.abs(group.position.z - room.z + 2.6 - target.z) < (target.task === 'swingdance' ? .22 : .08),
                'Seating drift for ' + person.name + ' ' + target.task + ' ' + group.position.toArray());
            check(!state.life.people[person.id].umbrella.visible, 'Umbrella indoors');
        }
        for (const task of tasks) check(members.some(n => n.interaction.kind === task), 'Missing ' + task);
    }
    const moment = kind => state.snapshot.moments.find(m => m.kind === kind);
    if (!state.snapshot.paused) ui('.view-dock button').click();
    await until(() => state.snapshot.paused, 'Pause failed');
    const held = state.snapshot.elapsed;
    await preset('12 AM', 0);
    checkRoom('tavern', 'club', 12, ['toast', 'piano', 'swingdance', 'supper', 'bartender']);
    checkRoom('press', 'press', 0, []);
    check(moment('nightowl') && moment('strays') && !moment('edition'), 'Missing midnight performance');
    check(state.snapshot.strays.length === 4, 'Wrong late-night population');
    const announcement = moment('nightowl').id;
    ui('.events-button').click();
    await until(() => all('.day-row:enabled').some(row => row.textContent.includes('Ott’s Bar')), 'Midnight in bulletin');
    const owl = all('.day-row:enabled').find(row => row.textContent.includes('Ott’s Bar'));
    check(owl.textContent.includes('9 PM') && owl.textContent.includes('2 AM'), 'Wrong overnight schedule');
    owl.click();
    const club = world.nightBlock.club;
    await until(() => ui('.resume-moment') && !state.viewTween && club.revealed && !club.closed.visible,
        'Bulletin did not reveal the performance');
    await place('wash-yard');
    check(club.closed.visible && !club.revealed && club.open && club.light.intensity, 'Leaving the show changed business hours');
    await place('tavern');
    check(club.revealed && !club.closed.visible, 'No interior on closer look');
    check(ui('.venue-details')?.textContent.includes('12 people'), 'Incorrect Ott’s Bar directory');
    await place('wash-yard');
    check(club.closed.visible && !club.revealed, 'The roof did not return after the inspection');
    await place('home-3');
    check(ui('.directory'), 'Missing Maple Court directory');
    await place('northend', false);
    await preset('12 AM', 0);
    check(moment('nightowl').id === announcement, 'Repeat announcement');
    const bartender = patrons('tavern').find(p => p.interaction.kind === 'bartender').id;
    await scrub(1.8);
    checkRoom('tavern', 'club', 12, ['toast', 'piano', 'swingdance', 'supper', 'bartender']);
    check(patrons('tavern').filter(p => p.interaction.kind === 'toast').length === 4, 'Last call emptied the counter');
    await scrub(2.5);
    const cleaning = patrons('tavern');
    check(cleaning.length === 1 && cleaning[0].id === bartender && cleaning[0].interaction.kind === 'barclean' &&
        !club.open && !moment('nightowl') && club.light.intensity > 0 && state.life.people[bartender].activityProp?.visible,
        'The closed Ott’s Bar should have one owner wiping the counter');
    await scrub(3.5);
    check(!patrons('tavern').length && !club.light.intensity, 'The bar did not close after cleanup');
    await preset('5 AM', 5);
    checkRoom('tavern', 'club', 0, []);
    checkRoom('press', 'press', 5, ['printing', 'typing', 'bundling']);
    for (const [id, kind] of [['market', 'stocking'], ['place-8', 'breakfast']]) {
        const owner = state.snapshot.neighbors.find(n => n.active && n.interaction?.kind === kind);
        const room = world.interiors.get(id);
        check(owner && state.life.people[owner.id].group.visible && world.visits.get(owner.id)?.slot?.station.staff &&
            !world.venues.get(room.site).open && room.lamps.emissiveIntensity > 0, 'Missing private opening shift at ' + id);
    }
    check(world.layout.mailBanks.length === 6 && world.mailboxes.length === 12, 'Missing court mail banks');
    check(!moment('nightowl') && !moment('strays') && moment('edition') && world.nightBlock.press.sheet.visible, 'Edition unavailable');
    await scrub(6.5);
    check(state.snapshot.neighbors.some(n => n.interaction?.kind === 'arranging' &&
        state.life.people[n.id].activityProp?.visible), 'Hardware supplies are missing');
    await scrub(9.5);
    const carrier = state.snapshot.neighbors.find(n => n.interaction?.kind === 'sorting');
    check(carrier?.name === 'Alice Bennett' && carrier.interaction.id === 'room/place-5' &&
        state.life.people[carrier.id].activityProp?.visible, 'The Post has no sorting shift');
    for (const hour of [10.2, 10.7, 11.2, 12.4, 15.7]) {
        await scrub(hour);
        const n = state.snapshot.neighbors[carrier.id];
        const slot = world.mailboxes.find(p => Math.hypot(p.x - n.x - .61 * Math.sin(n.yaw),
            p.z - n.z - .61 * Math.cos(n.yaw)) < .03);
        check(slot && n.state === 'Delivering a letter' && state.life.people[n.id].prop.visible,
            'Carrier is not facing a mailbox at ' + hour);
    }
    await preset('4 PM', 16);
    const setup = patrons('tavern');
    check(setup.length === 1 && setup[0].interaction.kind === 'barsetup' && !club.open &&
        club.light.intensity > 0 && state.life.people[setup[0].id].group.visible,
        'Ott’s Bar should have one owner preparing the closed bar');
    check(state.snapshot.apartments.filter(a => a.occupied).length < 60 && !moment('edition'), 'Stale overnight occupancy');
    check(!world.nightBlock.press.sheet.visible, 'Press still running');
    await preset('8 PM', 20);
    check(moment('balcony'), 'No apartment activity');
    await preset('12 AM', 0);
    check(state.snapshot.elapsed === held && state.snapshot.paused, 'Changing the clock simulated an extra step');
    await place('tavern');
    return { members: patrons('tavern').length, skippedTime: true, worker: state.ownerWorker };
}
