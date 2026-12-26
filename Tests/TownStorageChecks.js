// BrowserChecks provides a fresh origin, separate from the player's saved towns.
import { listTowns, saveMemory, loadMemory, loadPlayback, saveWorker, restoreWorker, deleteTown } from '/js/town-storage.js';

export async function runTownStorageChecks() {
    const check = (value, message) => { if (!value) throw new Error(message); };
    const rejected = async (request, reason) => {
        try { await request; }
        catch (error) { if (error.message.includes(reason)) return; throw error; }
        throw new Error('Expected storage failure: ' + reason);
    };
    const occupied = new Set((await listTowns()).map(town => town.seed));
    let seed = 985021;
    while (seed > 1 && (occupied.has(seed) || occupied.has(seed + 1) || occupied.has(Math.floor(seed / 10)))) seed--;
    check(seed > 1, 'Missing an unused pair of test seeds');
    const slot = 'second';
    const history = hour => `{"version":2,"seed":${seed},"randomState":18446744073709551615,"hour":${hour}}`;
    const options = JSON.stringify({ seed, people: 211, profile: { extraversion: 3 } });
    const controls = { weather: 'rain', speed: 4, eventFrequency: 0, paused: true, dayCycle: false };
    const otherControls = { weather: 'clear', speed: .5, eventFrequency: 2.3, paused: false, dayCycle: true };
    const matches = (actual, expected) => Object.entries(expected).every(([key, value]) => actual?.[key] === value);
    const legacy = 'maplewood-society-v1-' + seed;
    localStorage.setItem(legacy, history(0));
    const old = await listTowns(seed);
    check(old.length === 1 && old[0].hour === 0 && old[0].revision === 0 && old[0].slot === null && old[0].optionsJson === null &&
        localStorage.getItem(legacy) === history(0), 'Browsing migrated or changed legacy midnight');
    check(matches(old[0].playback, { weather: 'windy', speed: 1, eventFrequency: 1, paused: false, dayCycle: true }),
        'Legacy town did not get the original playback defaults');
    await rejected(saveMemory(seed, history(4)), 'Another tab');
    check(await loadMemory(seed, null, old[0].revision) === history(0) && localStorage.getItem(legacy) === null,
        'Failed to migrate the numeric history unchanged');

    // An older IndexedDB installation has a numeric key and no summary.
    const earlier = seed + 1, original = JSON.stringify({ seed: earlier, hour: 17.5, weather: 'cloudy', eventFrequency: 0 });
    const earlierSlot = 'old-copy', earlierKey = 'slot-' + earlier + '-' + earlierSlot;
    await new Promise((resolve, reject) => {
        const open = indexedDB.open('maplewood-society', 1);
        open.onerror = () => reject(open.error);
        open.onsuccess = () => {
            const transaction = open.result.transaction('memories', 'readwrite');
            const store = transaction.objectStore('memories');
            store.add(original, earlier);
            // Later builds kept a summary without playback settings.
            store.add(original, earlierKey);
            store.add({ seed: earlier, slot: earlierSlot, hour: 17.5, savedAt: 1 }, 'summary-' + earlier + '-' + earlierSlot);
            store.add(7, 'revision-' + earlierKey);
            transaction.oncomplete = () => { open.result.close(); resolve(); };
            transaction.onabort = () => reject(transaction.error);
        };
    });
    const earlierTowns = await listTowns(earlier);
    const unversioned = earlierTowns.find(town => town.slot === null);
    const legacyControls = { weather: 'cloudy', eventFrequency: 0, speed: 1, paused: false, dayCycle: true };
    check(unversioned?.hour === 17.5 && unversioned.revision === 0 && matches(unversioned.playback, legacyControls),
        'Missing old numeric record or weather and event settings');
    check(earlierTowns.find(town => town.slot === earlierSlot)?.revision === 7 &&
        matches(await loadPlayback(earlier, earlierSlot, 7), legacyControls), 'Old summary lost the saved weather or disabled incidents');
    await rejected(saveMemory(earlier, original, earlierSlot), 'Another tab');
    await deleteTown(earlier, earlierSlot, 7);
    await rejected(saveMemory(earlier, original), 'Another tab');
    check(await loadMemory(earlier) === original, 'Could not read an unversioned history');

    let restored;
    const owner = { exportMemory: () => history(13.75), importMemory: json => { restored = json; } };
    const workerTime = await saveWorker(owner, seed, slot, options, controls);
    const localTime = await saveMemory(seed, history(9), null, options, otherControls);
    await restoreWorker(owner, seed, slot);
    check(restored === history(13.75) && await loadMemory(seed) === history(9), 'Slots share histories');
    const all = (await listTowns()).filter(town => town.seed === seed);
    check(all.length === 2 && all.some(town => town.slot === slot && town.optionsJson === options &&
        town.hour === 13.75 && town.savedAt > 0), 'Global listing lost a random town or its options');
    check(workerTime > 0 && localTime > 0 && all.every(town => town.savedAt === (town.slot ? workerTime : localTime) &&
        matches(town.playback, town.slot ? controls : otherControls)), 'Worker and local saves lost their timestamp or playback controls');
    check((await listTowns(Math.floor(seed / 10))).length === 0, 'Seed prefix returned a different town');

    // Another module instance acts as a second tab with independent revision tracking.
    const other = await import('/js/town-storage.js?otherTab');
    const changed = 'changed or was deleted';
    const firstRevision = all.find(town => town.slot === slot).revision;
    await rejected(other.saveMemory(seed, history(4)), 'Another tab');
    await other.loadMemory(seed, slot, firstRevision);
    const updatedTime = await saveMemory(seed, history(4), slot, options, controls);
    const current = (await other.listTowns(seed)).find(town => town.slot === slot).revision;
    check(current > firstRevision, 'The menu did not see the new revision');
    await rejected(other.deleteTown(seed, slot, firstRevision), changed);
    await rejected(other.loadMemory(seed, slot, firstRevision), changed);
    await rejected(other.loadPlayback(seed, slot, firstRevision), changed);
    check(matches(await other.loadPlayback(seed, slot, current), controls), 'Playback lookup ignored saved controls');
    await rejected(other.saveMemory(seed, history(2), slot, options), 'Another tab');
    check(await loadMemory(seed, slot) === history(4), 'Previewing saves defeated stale tab protection');

    const put = IDBObjectStore.prototype.put;
    try {
        IDBObjectStore.prototype.put = function (value, key) {
            if (key === 'summary-' + seed + '-' + slot) throw new Error('Simulated quota failure');
            return put.call(this, value, key);
        };
        await rejected(saveMemory(seed, history(7), slot, null, otherControls), 'Simulated quota failure');
    } finally { IDBObjectStore.prototype.put = put; }
    check(await loadMemory(seed, slot) === history(4) &&
        (await listTowns(seed)).some(town => town.slot === slot && town.optionsJson === options && town.hour === 4 &&
            town.savedAt === updatedTime && matches(town.playback, controls)),
        'Failed transaction committed part of the save');

    // Fail the last write after both deletes are queued. Nothing should change.
    const originalRevision = all.find(town => town.slot === null).revision;
    localStorage.setItem(legacy, history(0));
    try {
        IDBObjectStore.prototype.put = function (value, key) {
            if (key === 'revision-' + seed) throw new Error('Simulated delete failure');
            return put.call(this, value, key);
        };
        await rejected(deleteTown(seed, null, originalRevision), 'Simulated delete failure');
    } finally { IDBObjectStore.prototype.put = put; }
    check(localStorage.getItem(legacy) === history(0) &&
        (await listTowns(seed)).some(town => town.slot === null && town.savedAt > 0 && town.revision === originalRevision) &&
        await other.loadMemory(seed, null, originalRevision) === history(9), 'Failed deletion changed the original');

    await other.restoreWorker(owner, seed, slot, current);
    check(restored === history(4), 'Worker restored the wrong revision');
    await Promise.all([
        deleteTown(seed, slot, current),
        rejected(saveMemory(seed, history(3), slot), 'Another tab')
    ]);
    check((await listTowns(seed)).length === 1 && await loadMemory(seed, null, originalRevision) === history(9) &&
        localStorage.getItem(legacy) === history(0), 'Deleting the copy affected the original');
    restored = null;
    await rejected(other.restoreWorker(owner, seed, slot, current), changed);
    check(restored === null, 'Worker imported a deleted town');
    await rejected(other.saveMemory(seed, history(3), slot), 'Another tab');
    await rejected(deleteTown(seed, slot, current), changed);
    await saveMemory(seed, history(5), slot, options);
    await rejected(other.deleteTown(seed, slot, current), changed);
    await rejected(other.saveMemory(seed, history(3), slot), 'Another tab');
    check((await listTowns(seed)).some(town => town.slot === slot && town.revision > current),
        'Recreating the copy reused a revision');

    await deleteTown(seed, null, originalRevision);
    check(localStorage.getItem(legacy) === null && (await listTowns(seed)).length === 1 &&
        await loadMemory(seed, slot) === history(5), 'Deleting the original affected its copy or left a legacy record');
    await rejected(other.loadMemory(seed, null, originalRevision), changed);
    await rejected(other.saveMemory(seed, history(2)), 'Another tab');
    await saveMemory(seed, history(7));
    await rejected(other.saveMemory(seed, history(2)), 'Another tab');
    check(await loadMemory(seed) === history(7), 'A stale write replaced the recreated original');

    await other.deleteTown(earlier, null, unversioned.revision);
    await rejected(saveMemory(earlier, original), 'Another tab');
    check((await listTowns(earlier)).length === 0, 'Unversioned numeric town reappeared');
    const legacySeed = Math.floor(seed / 10), legacyOnly = 'maplewood-society-v1-' + legacySeed;
    const legacyJson = JSON.stringify({ seed: legacySeed, hour: 8 });
    localStorage.setItem(legacyOnly, legacyJson);
    await deleteTown(legacySeed, null, 0);
    check(localStorage.getItem(legacyOnly) === null, 'Legacy-only town was not removed');
    // Simulate a stale localStorage entry surviving the IndexedDB commit.
    localStorage.setItem(legacyOnly, legacyJson);
    check(!(await listTowns()).some(town => town.seed === legacySeed) && await loadMemory(legacySeed) === null,
        'A legacy town reappeared after deletion');
    await rejected(other.loadMemory(legacySeed, null, 0), changed);
    await saveMemory(legacySeed, legacyJson);
    check(await loadMemory(legacySeed) === legacyJson, 'Could not reuse the seed after deletion');
    localStorage.removeItem(legacyOnly);
    return { legacy: true, numeric: true, separateSlots: true, worker: true, conflict: true, atomicSave: true,
        atomicDelete: true, exactResume: true, safeReuse: true, playback: true, savedTime: true };
}
