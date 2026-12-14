// Retest old worker choices because helpers now handle only crowd counts.
// The separate preference that disables automatic tuning still takes priority.
const cacheKey = 'maplewood-workers-v2';
const candidates = [1, 2, 4];
const wait = ms => new Promise(resolve => setTimeout(resolve, ms));

function cachedCount() {
    try {
        if (localStorage.getItem('maplewood-worker-tuning') === 'off') return 1;
        const saved = JSON.parse(localStorage.getItem(cacheKey));
        if (saved?.cores === navigator.hardwareConcurrency && candidates.includes(saved.count) &&
            Date.now() >= saved.timestamp && Date.now() - saved.timestamp < 7 * 86400000) return saved.count;
    } catch { /* Storage is optional in private browsing. */ }
    return null;
}

// Read only real advances. No synthetic ticks, focus changes or changes to the town's pace.
// A window can contain several snapshots, so normalize the total work by simulated time.
async function sample(owner, count, workload, isCancelled) {
    await wait(550); // discard the first snapshots after worker startup
    if (isCancelled() || document.hidden) return null;
    let before = await owner.metrics();
    const comparable = metrics => !metrics.paused && metrics.activeWorkers === count &&
        metrics.workloadRevision === workload.workloadRevision && metrics.speed === workload.speed;
    if (!comparable(before)) return null;
    const scores = [];
    for (let i = 0; i < 3; i++) {
        await wait(500);
        if (isCancelled() || document.hidden) return null;
        const after = await owner.metrics();
        if (!comparable(after)) return null;
        const seconds = after.elapsed - before.elapsed;
        if (seconds > 0 && after.advanceCalls > before.advanceCalls) {
            const cost = (after.advanceMilliseconds - before.advanceMilliseconds) +
                (after.serializationMilliseconds - before.serializationMilliseconds) +
                (after.decodeMilliseconds - before.decodeMilliseconds);
            scores.push(cost / seconds);
        }
        before = after;
    }
    return scores.length === 3 ? scores.sort((a, b) => a - b)[1] : null;
}

// The owner starts alone. The caller owns the pool and cancels this task on manual changes,
// seed replacement or disposal. Never let a cancelled trial reconfigure a replacement pool.
export async function tuneWorkers(owner, configureLifeWorkers, isCancelled) {
    if (isCancelled()) return null;
    const cached = cachedCount();
    if (cached !== null) {
        if (cached !== 1) await configureLifeWorkers(cached, isCancelled);
        return isCancelled() ? null : cached;
    }
    const workload = await owner.metrics();
    if (isCancelled()) return null;
    if (workload.paused || document.hidden) return 1;
    let best = 1, bestScore = Infinity, current = 1;
    try {
        for (const count of candidates) {
            if (isCancelled()) return null;
            if (current !== count) await configureLifeWorkers(count, isCancelled);
            if (isCancelled()) return null;
            current = count;
            const score = await sample(owner, count, workload, isCancelled);
            if (isCancelled()) return null;
            if (score === null) {
                if (current !== 1) await configureLifeWorkers(1, isCancelled);
                return isCancelled() ? null : 1;
            }
            // Small gains rarely justify retaining another complete .NET runtime.
            if (score < bestScore * .88) { bestScore = score; best = count; }
        }
        if (current !== best) await configureLifeWorkers(best, isCancelled);
    } catch (error) {
        if (isCancelled()) return null;
        if (current !== 1) await configureLifeWorkers(1, isCancelled);
        throw error;
    }
    if (isCancelled()) return null;
    try {
        localStorage.setItem(cacheKey, JSON.stringify({ count: best, cores: navigator.hardwareConcurrency, timestamp: Date.now() }));
    } catch { /* Keep the measured choice in memory if storage is unavailable. */ }
    return best;
}
