// Keep the original numeric key for each seed. Additional histories get independent
// revision counters. A small companion record lets the menu skip resident histories.
let memoryDatabase;
const memoryVersions = new Map();
const memoryKey = (seed, slot) => slot == null ? seed : 'slot-' + seed + '-' + slot;
const legacyKey = seed => 'maplewood-society-v1-' + seed;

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

function summary(seed, slot, json, optionsJson, savedAt) {
    // The WorldMemory header precedes its large resident array. Read only the
    // clock here, preserving the original JSON and its 64-bit random states.
    const hour = Number(/"hour"\s*:\s*([\d.eE+-]+)/i.exec(json.slice(0, 2048))?.[1]);
    return { seed, slot, hour: hour >= 0 && hour < 24 ? hour : 6, savedAt, optionsJson };
}

// Read-only discovery. Never migrate a legacy town or adopt another tab's
// latest revision while looking at the menu.
export async function listTowns(seed = null) {
    const database = await openMemoryDatabase();
    const towns = new Map();
    await new Promise((resolve, reject) => {
        const transaction = database.transaction('memories', 'readonly');
        const store = transaction.objectStore('memories');
        const prefix = seed == null ? 'summary-' : 'summary-' + seed + '-';
        const summaries = store.getAll(IDBKeyRange.bound(prefix, prefix + '\uffff'));
        const originals = store.getAllKeys(seed ?? IDBKeyRange.bound(1, 1000000));
        originals.onsuccess = () => {
            for (const entry of summaries.result) towns.set(memoryKey(entry.seed, entry.slot), entry);
            // Older builds stored raw JSON with no companion record.
            for (const id of originals.result) {
                if (towns.has(id)) continue;
                const old = store.get(id);
                old.onsuccess = () => towns.set(id, summary(id, null, old.result, null, 0));
            }
        };
        transaction.oncomplete = () => resolve();
        transaction.onabort = () => reject(transaction.error ?? new Error('Reading town summaries was interrupted.'));
    });
    const checkLegacy = id => {
        if (towns.has(id)) return;
        const old = localStorage.getItem(legacyKey(id));
        if (old !== null) towns.set(id, summary(id, null, old, null, 0));
    };
    if (seed != null) checkLegacy(seed);
    else {
        for (let i = 0; i < localStorage.length; i++) {
            const match = /^maplewood-society-v1-([1-9]\d{0,6})$/.exec(localStorage.key(i));
            if (match && Number(match[1]) <= 1000000) checkLegacy(Number(match[1]));
        }
    }
    return [...towns.values()].sort((a, b) => b.savedAt - a.savedAt || a.seed - b.seed ||
        (a.slot ?? '').localeCompare(b.slot ?? ''));
}

export async function saveMemory(seed, json, slot = null, optionsJson = null) {
    const database = await openMemoryDatabase();
    const id = memoryKey(seed, slot);
    const info = summary(seed, slot, json, optionsJson, Date.now());
    await new Promise((resolve, reject) => {
        const transaction = database.transaction('memories', 'readwrite');
        const store = transaction.objectStore('memories');
        const key = 'revision-' + id, expected = memoryVersions.get(id) ?? 0;
        // A fresh launch skips loadMemory. Protect unversioned histories too.
        const prior = memoryVersions.has(id) ? null : store.getKey(id);
        const version = store.get(key);
        version.onsuccess = () => {
            try {
                if ((version.result ?? 0) !== expected ||
                    (prior && (prior.result !== undefined || (slot == null && localStorage.getItem(legacyKey(seed)) !== null)))) {
                    throw new Error('Another tab saved this town. Reload to use the newer history.');
                }
                store.put(json, id);
                store.put(info, 'summary-' + seed + '-' + (slot ?? ''));
                store.put(expected + 1, key);
            } catch (error) {
                reject(error);
                transaction.abort();
            }
        };
        transaction.oncomplete = () => { memoryVersions.set(id, expected + 1); resolve(); };
        transaction.onerror = () => reject(transaction.error);
        transaction.onabort = () => reject(transaction.error ?? new Error('Memory storage was interrupted.'));
    });
}

export async function loadMemory(seed, slot = null) {
    const database = await openMemoryDatabase();
    const id = memoryKey(seed, slot);
    const saved = await new Promise((resolve, reject) => {
        const transaction = database.transaction('memories', 'readonly');
        const store = transaction.objectStore('memories');
        const request = store.get(id), version = store.get('revision-' + id);
        transaction.oncomplete = () => {
            memoryVersions.set(id, version.result ?? 0);
            resolve(request.result ?? null);
        };
        transaction.onabort = () => reject(transaction.error ?? new Error('Reading memories was interrupted.'));
    });
    if (saved !== null) return saved;
    if (slot != null) throw new Error('The selected town is no longer in browser storage.');
    const key = legacyKey(seed), legacy = localStorage.getItem(key);
    if (legacy !== null) { await saveMemory(seed, legacy); localStorage.removeItem(key); }
    return legacy;
}

export async function restoreWorker(owner, seed, slot = null) {
    const json = await loadMemory(seed, slot);
    if (json) await owner.importMemory(json);
}

export async function saveWorker(owner, seed, slot = null, optionsJson = null) {
    await saveMemory(seed, await owner.exportMemory(), slot, optionsJson);
}
