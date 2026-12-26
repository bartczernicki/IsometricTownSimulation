// Keep the original numeric key for each seed. Additional histories get independent
// revision counters. A small companion record lets the menu skip resident histories.
let memoryDatabase;
const memoryVersions = new Map();
const memoryKey = (seed, slot) => slot == null ? seed : 'slot-' + seed + '-' + slot;
const summaryKey = (seed, slot) => 'summary-' + seed + '-' + (slot ?? '');
const legacyKey = seed => 'maplewood-society-v1-' + seed;
const townChanged = 'The selected town changed or was deleted. Choose a saved town again.';

function openMemoryDatabase() {
    memoryDatabase ??= new Promise((resolve, reject) => {
        const request = indexedDB.open('maplewood-society', 1);
        request.onupgradeneeded = () => request.result.createObjectStore('memories');
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => { memoryDatabase = null; reject(request.error); };
        request.onblocked = () => { memoryDatabase = null; reject(new Error('Close another Maplewood tab to upgrade local memory storage.')); };
    });
    return memoryDatabase;
}

// Earlier versions stored the weather and event frequency in WorldMemory,
// but the pace, pause state and clock controls were session-only.
function legacyPlayback(header) {
    const weather = /"weather"\s*:\s*"(clear|cloudy|windy|rain)"/i.exec(header)?.[1];
    const frequency = Number(/"eventFrequency"\s*:\s*([\d.eE+-]+)/i.exec(header)?.[1]);
    return {
        weather: weather?.toLowerCase() ?? 'windy',
        eventFrequency: frequency >= 0 && frequency <= 3 ? frequency : 1,
        speed: 1, paused: false, dayCycle: true
    };
}

function summary(seed, slot, json, optionsJson, savedAt, playback = null) {
    // Read only the header, preserving the original JSON and its 64-bit random states.
    const header = json.slice(0, 2048);
    const hour = Number(/"hour"\s*:\s*([\d.eE+-]+)/i.exec(header)?.[1]);
    return { seed, slot, hour: hour >= 0 && hour < 24 ? hour : 6, savedAt, optionsJson,
        playback: playback ?? legacyPlayback(header) };
}

// Read-only discovery. Never migrate a legacy town or adopt another tab's
// latest revision while looking at the menu.
export async function listTowns(seed = null) {
    const database = await openMemoryDatabase();
    const towns = new Map();
    const originalsToCheck = new Set();
    if (seed != null) originalsToCheck.add(seed);
    else {
        for (let i = 0; i < localStorage.length; i++) {
            const match = /^maplewood-society-v1-([1-9]\d{0,6})$/.exec(localStorage.key(i));
            if (match && Number(match[1]) <= 1000000) originalsToCheck.add(Number(match[1]));
        }
    }
    await new Promise((resolve, reject) => {
        const transaction = database.transaction('memories', 'readonly');
        const store = transaction.objectStore('memories');
        const prefix = seed == null ? 'summary-' : 'summary-' + seed + '-';
        const summaries = store.getAll(IDBKeyRange.bound(prefix, prefix + '\uffff'));
        const originals = store.getAllKeys(seed ?? IDBKeyRange.bound(1, 1000000));
        originals.onsuccess = () => {
            // Pair every entry with its revision from this same snapshot.
            for (const entry of summaries.result) {
                const id = memoryKey(entry.seed, entry.slot);
                towns.set(id, entry);
                const version = store.get('revision-' + id);
                version.onsuccess = () => { entry.revision = version.result ?? 0; };
            }
            // Older builds stored raw JSON with no companion record.
            for (const id of originals.result) originalsToCheck.add(id);
            for (const id of originalsToCheck) {
                if (towns.has(id)) continue;
                const version = store.get('revision-' + id), old = store.get(id);
                old.onsuccess = () => {
                    const revision = version.result ?? 0;
                    const json = old.result ?? (revision === 0 ? localStorage.getItem(legacyKey(id)) : null);
                    if (json !== null) towns.set(id, { ...summary(id, null, json, null, 0), revision });
                };
            }
        };
        transaction.oncomplete = () => resolve();
        transaction.onabort = () => reject(transaction.error ?? new Error('Reading town summaries was interrupted.'));
    });
    return [...towns.values()].sort((a, b) => b.savedAt - a.savedAt || a.seed - b.seed ||
        (a.slot ?? '').localeCompare(b.slot ?? ''));
}

// Keep advancing the revision even when deleting. A missing record with a
// positive revision is a tombstone, so old tabs and legacy data cannot revive it.
async function changeHistory(seed, slot, change) {
    const database = await openMemoryDatabase();
    const id = memoryKey(seed, slot);
    return new Promise((resolve, reject) => {
        const transaction = database.transaction('memories', 'readwrite');
        const store = transaction.objectStore('memories');
        const key = 'revision-' + id;
        const prior = store.getKey(id), version = store.get(key);
        let next;
        version.onsuccess = () => {
            try {
                const revision = version.result ?? 0;
                if (!Number.isSafeInteger(revision + 1) || revision < 0) throw new Error(townChanged);
                const exists = prior.result !== undefined ||
                    (revision === 0 && slot == null && localStorage.getItem(legacyKey(seed)) !== null);
                change(store, id, revision, exists);
                next = revision + 1;
                store.put(next, key);
            } catch (error) {
                reject(error);
                transaction.abort();
            }
        };
        transaction.oncomplete = () => resolve(next);
        transaction.onabort = () => reject(transaction.error ?? new Error('Memory storage was interrupted.'));
    });
}

export async function saveMemory(seed, json, slot = null, optionsJson = null, playback = null) {
    const expected = memoryVersions.get(memoryKey(seed, slot));
    let savedAt;
    const next = await changeHistory(seed, slot, (store, id, revision, exists) => {
        // A fresh launch skips loadMemory. It may claim only a vacant key.
        if (expected === undefined ? exists : expected !== revision) {
            throw new Error('Another tab saved this town. Reload to use the newer history.');
        }
        savedAt = Date.now();
        store.put(json, id);
        store.put(summary(seed, slot, json, optionsJson, savedAt, playback), summaryKey(seed, slot));
    });
    memoryVersions.set(memoryKey(seed, slot), next);
    return savedAt;
}

function removeLegacy(seed) {
    // IndexedDB has already committed. A nonzero revision also suppresses the
    // legacy fallback if clearing localStorage fails or the tab closes here.
    try { localStorage.removeItem(legacyKey(seed)); } catch { }
}

export async function deleteTown(seed, slot, expectedRevision) {
    if (!Number.isSafeInteger(seed) || seed < 1 || seed > 1000000 ||
        (slot !== null && (typeof slot !== 'string' || !slot)) ||
        !Number.isSafeInteger(expectedRevision) || expectedRevision < 0) throw new Error(townChanged);
    await changeHistory(seed, slot, (store, id, revision, exists) => {
        if (!exists || revision !== expectedRevision) throw new Error(townChanged);
        store.delete(id);
        store.delete(summaryKey(seed, slot));
    });
    memoryVersions.delete(memoryKey(seed, slot));
    if (slot === null) removeLegacy(seed);
}

async function readHistory(seed, slot, expectedRevision, includePlayback = false) {
    const database = await openMemoryDatabase();
    const id = memoryKey(seed, slot);
    const { saved, revision, playback } = await new Promise((resolve, reject) => {
        const transaction = database.transaction('memories', 'readonly');
        const store = transaction.objectStore('memories');
        const request = store.get(id), version = store.get('revision-' + id);
        const info = includePlayback ? store.get(summaryKey(seed, slot)) : null;
        transaction.oncomplete = () => resolve({ saved: request.result, revision: version.result ?? 0,
            playback: info?.result?.playback });
        transaction.onabort = () => reject(transaction.error ?? new Error('Reading memories was interrupted.'));
    });
    const json = saved ?? (slot == null && revision === 0 ? localStorage.getItem(legacyKey(seed)) : null);
    if (expectedRevision != null && (revision !== expectedRevision || !json)) throw new Error(townChanged);
    if (json === null && slot != null) throw new Error('The selected town is no longer in browser storage.');
    return { id, json, saved, revision, playback };
}

// Read old headers on explicit resume only. Do not migrate or adopt the
// revision until loadMemory actually opens this history.
export async function loadPlayback(seed, slot = null, expectedRevision = null) {
    const { json, playback } = await readHistory(seed, slot, expectedRevision, true);
    if (!json) throw new Error(townChanged);
    return playback ?? legacyPlayback(json.slice(0, 2048));
}

export async function loadMemory(seed, slot = null, expectedRevision = null) {
    const { id, json, saved, revision } = await readHistory(seed, slot, expectedRevision);
    memoryVersions.set(id, revision);
    if (saved == null && json !== null) {
        await saveMemory(seed, json);
        removeLegacy(seed);
    }
    return json;
}

export async function restoreWorker(owner, seed, slot = null, expectedRevision = null) {
    const json = await loadMemory(seed, slot, expectedRevision);
    if (json) await owner.importMemory(json);
}

export async function saveWorker(owner, seed, slot = null, optionsJson = null, playback = null) {
    return saveMemory(seed, await owner.exportMemory(), slot, optionsJson, playback);
}
