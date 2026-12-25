// BrowserChecks provides a fresh origin, separate from the player's saved towns.
import { listTowns, saveMemory, loadMemory, saveWorker, restoreWorker } from '/js/town-storage.js';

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
    const legacy = 'maplewood-society-v1-' + seed;
    localStorage.setItem(legacy, history(0));
    const old = await listTowns(seed);
    check(old.length === 1 && old[0].hour === 0 && old[0].slot === null && old[0].optionsJson === null &&
        localStorage.getItem(legacy) === history(0), 'Browsing migrated or changed legacy midnight');
    await rejected(saveMemory(seed, history(4)), 'Another tab');
    check(await loadMemory(seed) === history(0) && localStorage.getItem(legacy) === null,
        'Failed to migrate the numeric history unchanged');

    // An older IndexedDB installation has a numeric key and no summary.
    const earlier = seed + 1, original = JSON.stringify({ seed: earlier, hour: 17.5 });
    await new Promise((resolve, reject) => {
        const open = indexedDB.open('maplewood-society', 1);
        open.onerror = () => reject(open.error);
        open.onsuccess = () => {
            const transaction = open.result.transaction('memories', 'readwrite');
            transaction.objectStore('memories').add(original, earlier);
            transaction.oncomplete = () => { open.result.close(); resolve(); };
            transaction.onabort = () => reject(transaction.error);
        };
    });
    check((await listTowns(earlier))[0]?.hour === 17.5, 'Missing old numeric record');
    await rejected(saveMemory(earlier, original), 'Another tab');
    check(await loadMemory(earlier) === original, 'Could not read an unversioned history');

    let restored;
    const owner = { exportMemory: () => history(13.75), importMemory: json => { restored = json; } };
    await saveWorker(owner, seed, slot, options);
    await saveMemory(seed, history(9));
    await restoreWorker(owner, seed, slot);
    check(restored === history(13.75) && await loadMemory(seed) === history(9), 'Slots share histories');
    const all = (await listTowns()).filter(town => town.seed === seed);
    check(all.length === 2 && all.some(town => town.slot === slot && town.optionsJson === options &&
        town.hour === 13.75 && town.savedAt > 0), 'Global listing lost a random town or its options');
    check((await listTowns(Math.floor(seed / 10))).length === 0, 'Seed prefix returned a different town');

    // Another module instance acts as a second tab with independent revision tracking.
    const other = await import('/js/town-storage.js?otherTab');
    await rejected(other.saveMemory(seed, history(4)), 'Another tab');
    await other.loadMemory(seed, slot);
    await saveMemory(seed, history(4), slot, options);
    await other.listTowns(seed);
    await rejected(other.saveMemory(seed, history(2), slot, options), 'Another tab');
    check(await loadMemory(seed, slot) === history(4), 'Previewing saves defeated stale tab protection');

    const put = IDBObjectStore.prototype.put;
    try {
        IDBObjectStore.prototype.put = function (value, key) {
            if (key === 'summary-' + seed + '-' + slot) throw new Error('Simulated quota failure');
            return put.call(this, value, key);
        };
        await rejected(saveMemory(seed, history(7), slot, null), 'Simulated quota failure');
    } finally { IDBObjectStore.prototype.put = put; }
    check(await loadMemory(seed, slot) === history(4) &&
        (await listTowns(seed)).some(town => town.slot === slot && town.optionsJson === options && town.hour === 4),
        'Failed transaction committed part of the save');
    return { legacy: true, numeric: true, separateSlots: true, worker: true, conflict: true, atomicSave: true };
}
