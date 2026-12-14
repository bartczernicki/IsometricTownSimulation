// Real daytime visitors on an ordinary held afternoon. No scripted poses.
export async function runRoomLifeChecks() {
    const state = window.__renderState();
    const { world, life } = state;
    const wait = ms => new Promise(resolve => setTimeout(resolve,ms));
    document.querySelector('.cycle-button[aria-pressed="true"]')?.click();
    const clock = document.querySelector('#time');
    clock.value = '15.5';
    clock.dispatchEvent(new Event('input', { bubbles: true }));
    const slider = document.querySelector('#people');
    slider.value = 300;
    slider.dispatchEvent(new Event('input',{bubbles:true}));
    const ready = () => state.snapshot.time === 15.5 && state.snapshot.neighbors[299].active;
    for (let i = 0; i < 160 && !ready(); i++) await wait(30);
    if (!ready()) throw new Error('Afternoon population did not settle');
    document.querySelector('.icon-button').click();
    const api = await import('/js/town.js');
    const activities = new Set(), buildings = new Set(), overflow = new Set();
    let seen = 0;
    for (const id of ['school','place-7','place-8','market']) {
        api.configure('story', id);
        for (let frame = 0; frame < 72; frame++) {
            await maplewood.advanceForInspection(.35);
            for (const [resident,visit] of world.visits) {
                const n = state.snapshot.neighbors[resident], actor = life.people[resident];
                if (!n.active || !n.inside || n.vehicleId != null) throw new Error('Stale admission');
                if (!visit.slot) { overflow.add(visit.id); continue; }
                const visible = visit.id === id || visit.room.windowed;
                if (visit.slot.actor !== resident || actor.group.visible !== visible || visible && actor.indoor !== visit.room)
                    throw new Error('Wrong guest visible while inspecting ' + id);
                if (visit.id !== id) continue;
                if (!Number.isFinite(actor.group.position.length())) throw new Error('Invalid indoor position');
                buildings.add(id);
                activities.add(visit.kind);
                seen++;
            }
        }
    }
    if (overflow.size) throw new Error('No available positions in ' + [...overflow]);
    if (!activities.has('study') || !activities.has('aisle') || buildings.size < 2) throw new Error('No active classroom or arriving visitors');
    return { buildings:[...buildings], activities:[...activities], seen };
}
