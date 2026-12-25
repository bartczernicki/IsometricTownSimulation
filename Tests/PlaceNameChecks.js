export async function runPlaceNameChecks() {
    const state = window.__renderState();
    const ui = s => document.querySelector(s);
    const all = s => [...document.querySelectorAll(s)];
    const wait = ms => new Promise(done => setTimeout(done, ms));
    const until = async (test, message) => {
        const end = performance.now() + 15000;
        while (!test()) { if (performance.now() >= end) throw new Error(message); await wait(30); }
    };
    const names = () => all('.map-name:not([hidden])');
    const overlap = (a,b) => a.left < b.right && a.right > b.left && a.top < b.bottom && a.bottom > b.top;
    function verify(tag) {
        const blocks = all('.moment-bubble:not([hidden]), .masthead, .view-dock, .story-card, .control-panel').map(b => b.getBoundingClientRect());
        for (const el of names()) {
            const bounds = el.getBoundingClientRect();
            if (bounds.left < 1 || bounds.right > innerWidth || bounds.top < 1 || bounds.bottom > innerHeight ||
                parseFloat(getComputedStyle(el).fontSize) < 12 || blocks.some(b => overlap(bounds,b)))
                throw new Error(tag + ' placement of ' + el.textContent);
            if (document.elementFromPoint(bounds.x + bounds.width / 2, bounds.y + bounds.height / 2) !== el)
                throw new Error(tag + ' tap blocked on ' + el.textContent);
            blocks.push(bounds);
        }
        return names().length;
    }
    const visit = async value => {
        const select = ui('.places-control select');
        if (select.value !== '') throw new Error('More Places did not reset to its placeholder');
        select.value = value;
        select.dispatchEvent(new Event('change', {bubbles:true}));
        await until(() => select !== ui('.places-control select') && !state.viewTween, 'Place selection');
        await wait(120);
    };
    if (!state.snapshot.paused) ui('.view-dock button').click();
    await until(() => state.snapshot.paused, 'Pause');
    if (!ui('#time')) ui('.icon-button').click();
    await until(() => ui('.clock-presets button'), 'No clock presets');
    ui('.clock-presets button').click();
    await until(() => state.snapshot.time === 0, 'Midnight');
    ui('.icon-button').click();
    ui('.names-button').click();
    await until(() => names().length > 0, 'No place names');
    await wait(260);
    const overview = verify('overview');
    await visit('northend');
    const north = verify('North End');
    // Repeating the same destination should restore its camera view after a manual zoom.
    const northZoom = state.camera.zoom;
    ui('.view-dock [aria-label="Zoom in"]').click();
    await until(() => state.camera.zoom > northZoom, 'Unable to zoom in on the North End');
    await visit('northend');
    await until(() => Math.abs(state.camera.zoom - northZoom) < .001, 'Repeated place selection did not restore the view');
    await visit('tavern');
    const owl = ui('.moment-bubble[data-kind=nightowl]:not([hidden])');
    if (!owl || owl.items.length !== 1 || owl.classList.contains('edge'))
        throw new Error('The selected club performance needs its own button');
    const button = owl.getBoundingClientRect();
    const room = state.world.storiesById.get('tavern').momentArea.box.clone()
        .applyMatrix4(state.camera.matrixWorldInverse).applyMatrix4(state.camera.projectionMatrix);
    const signTop = (1 - room.max.y) * innerHeight / 2;
    const corners = { left: (1 + room.min.x) * innerWidth / 2, right: (1 + room.max.x) * innerWidth / 2,
        top: signTop, bottom: (1 - room.min.y) * innerHeight / 2 };
    for (const e of all('.story-card, .control-panel, .view-dock, .masthead')) {
        if (overlap(corners, e.getBoundingClientRect()))
            throw new Error('An open panel covers the club: ' + e.className + ' ' + JSON.stringify(corners));
    }
    if (signTop - ui('.masthead').getBoundingClientRect().bottom >= 64 && button.bottom + 6 > signTop)
        throw new Error('Performance button covers Ott’s Bar sign');
    if (document.elementFromPoint(button.left + button.width / 2, button.top + button.height / 2)?.closest('.moment-bubble') !== owl)
        throw new Error('The performance cannot be tapped');
    verify('club');
    await visit('mainstreet');
    await until(() => names().length, 'No names on Main Street');
    const main = verify('Main Street');
    const venue = [...state.world.venues.values()].find(v => names().some(n => n.dataset.id === v.story.id));
    if (!venue) throw new Error('No venue label to check');
    const label = names().find(n => n.dataset.id === venue.story.id), original = venue.story.status;
    try {
        // A rain closure can become an after-hours closure without reopening.
        venue.story.status = 'Closed for rain';
        state.bubbles.draw();
        if (label.title !== venue.story.status || !label.getAttribute('aria-label')?.includes(venue.story.status))
            throw new Error('Stale venue label after a change of status');
    } finally {
        venue.story.status = original;
        state.bubbles.draw();
    }
    const target = names()[0];
    target.click();
    await until(() => state.selected === target.dataset.id && ui('.story-card h2')?.textContent === target.textContent &&
        !state.viewTween, 'Place name selection');
    verify('story');
    ui('.names-button').click();
    await until(() => ui('.place-names').hidden, 'Unable to hide names');
    ui('.story-close').click();
    await visit('northend');
    ui('.names-button').click();
    await until(() => !ui('.place-names').hidden, 'Unable to restore names');
    return { overview, north, main, selected: target.textContent };
}
