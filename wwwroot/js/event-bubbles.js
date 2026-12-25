import { Box3, Vector3, MathUtils } from 'three';
import { createPlaceNames } from './place-names.js';

const key = 'maplewood.liveBubbles';
export function loadBubbles() {
    try {
        const value = localStorage.getItem(key);
        if (value === 'all' || value === 'off') return value;
    } catch { /* Private tabs can still change the setting. */ }
    return 'events';
}

const defaultBubble = { label: 'Event', symbol: '✦' };
const bubbles = {
    produce: { label: 'Produce', symbol: '▤' },
    provisions: { label: 'Supplies', symbol: '▤' },
    liquor: { label: 'Delivery', symbol: '▤' },
    rain: { label: 'Rain', symbol: '☂' },
    breakdown: { label: 'Breakdown', symbol: '⚙' },
    congestion: { label: 'Traffic', symbol: '≡' },
    emergency: { label: 'Help', symbol: '!' },
    gathering: { label: 'Gathering', symbol: '✦' },
    train: { label: 'Train', symbol: '◷' },
    chat: { label: 'Chat', symbol: '“' },
    reading: { label: 'Reading', symbol: '▤' },
    talking: { label: 'Chat', symbol: '“' },
    eating: { label: 'Meal', symbol: '♨' },
    drinking: { label: 'Coffee', symbol: '☕' },
    slide: { label: 'Slide', symbol: '↘' },
    sandbox: { label: 'Sand', symbol: '⚑' },
    swing: { label: 'Swing', symbol: '♢' },
    dinner: { label: 'Dinner', symbol: '♨' },
    recess: { label: 'Recess', symbol: '☀' },
    fight: { label: 'Fight', symbol: '!' },
    arrest: { label: 'Patrol', symbol: '★' },
    schoolrun: { label: 'School', symbol: '▤' },
    lunch: { label: 'Lunch', symbol: '♨' },
    concert: { label: 'Band', symbol: '♫' },
    dismissal: { label: 'Dismissal', symbol: '⚑' },
    fire: { label: 'Fire', symbol: '♨' },
    accident: { label: 'Accident', symbol: '!' },
    studio: { label: 'Dance class', symbol: '♫' },
    garden: { label: 'Garden', symbol: '❧' },
    balcony: { label: 'Balcony', symbol: '☕' },
    nightowl: { label: 'Ott’s Bar', symbol: '♫' },
    edition: { label: 'Press', symbol: '▤' },
    strays: { label: 'Strays', symbol: '☾' },
    bijou: { label: 'Bijou', symbol: '★' },
    opening: { label: 'Opening', symbol: '☀' },
    closing: { label: 'Closing', symbol: '☾' },
    barclose: { label: 'Last call', symbol: '☾' },
    escort: { label: 'Walk', symbol: '⚑' },
    serving: { label: 'Service', symbol: '♨' },
    catch: { label: 'Catch', symbol: '●' },
    hopscotch: { label: 'Hopscotch', symbol: '⚄' },
    fuel: { label: 'Fuel', symbol: '◆' },
    stagger: { label: 'Unsteady', symbol: '∿' }
};
const { clamp } = MathUtils;
const incident = m => m.id.startsWith('event-');

// Count only time actually drawn, independently for every member of a cluster.
// Retain spent IDs until the simulation retires that occurrence.
export class BubbleClock {
    used = new Map();
    shown = new Set();
    previous = null;

    tick(now, running) {
        if (this.previous != null && running) {
            const dt = Math.max(0, now - this.previous);
            for (const id of this.shown) this.used.set(id, (this.used.get(id) || 0) + dt);
        }
        this.previous = running ? now : null;
        this.shown.clear();
    }
    retain(items) {
        const active = new Set(items.map(m => m.id));
        for (const id of this.used.keys()) if (!active.has(id)) this.used.delete(id);
    }
    remaining(id) { return 15000 - (this.used.get(id) || 0); }
}

export function createBubbles(state, reportError, visitPlace) {
    let names;
    const root = document.createElement('div');
    root.className = 'moment-layer';
    state.container.append(root);
    let mode = loadBubbles(), menu, bounds, dirty = true, current, ordered;
    const priority = m => incident(m) ? 0 : m.kind === 'chat' ? 2 : 1;
    const pos = new Vector3(), projectedArea = new Box3();
    const focus = {}, focusButton = {}, offscreen = [];
    const controller = new AbortController();
    const { signal } = controller;
    const clock = new BubbleClock();
    document.addEventListener('visibilitychange', () => { clock.previous = null; }, { signal });
    const buttons = Array.from({ length: 6 }, () => {
        const el = document.createElement('button');
        el.className = 'moment-bubble';
        el.innerHTML = '<i></i><span></span><b></b><em>➤</em>';
        el.hidden = true;
        root.append(el);
        // A moving cluster can change between pointer down and click.
        el.onpointerdown = () => { el.pressed = el.items; };
        el.onclick = e => {
            const items = e.detail && el.pressed || el.items;
            el.pressed = null;
            if (items.length === 1) visit(items[0].id);
            else choose(el, items);
        };
        return el;
    });

    function close() { menu?.remove(); menu = null; }
    function visit(id) {
        close();
        if (!state.disposed) state.dotnet.invokeMethodAsync('VisitMoment', id, state.generation).catch(reportError);
    }
    function choose(button, items) {
        close();
        menu = document.createElement('div');
        menu.className = 'moment-choices';
        menu.setAttribute('role', 'group');
        menu.setAttribute('aria-label', 'Choose a live moment');
        for (const item of items) {
            const option = document.createElement('button');
            option.textContent = item.title;
            option.dataset.id = item.id;
            option.onclick = () => visit(item.id);
            menu.append(option);
        }
        root.append(menu);
        menu.style.maxHeight = Math.max(80, bounds.bottom - bounds.top) + 'px';
        menu.style.left = clamp(button.x - menu.offsetWidth / 2, 6, bounds.width - menu.offsetWidth - 6) + 'px';
        menu.style.top = clamp(button.y + 24, bounds.top, bounds.bottom - menu.offsetHeight) + 'px';
        menu.firstChild.focus({ preventScroll: true });
    }
    document.addEventListener('pointerdown', e => { if (!menu?.contains(e.target)) close(); }, { signal });
    document.addEventListener('keydown', e => {
        if (e.key === 'Escape' && menu) { close(); e.preventDefault(); }
    }, { signal, capture: true });

    // Keep layout reads out of the normal projection loop.
    const resize = new ResizeObserver(() => { dirty = true; state.wakeBubbles(); });
    const watch = () => {
        resize.disconnect();
        for (const el of document.querySelectorAll('#town-canvas,.masthead,.view-dock,.control-panel,.story-card,.lens-legend,.intro,.memory-notice,.town-return'))
            resize.observe(el);
        dirty = true;
    };
    const observer = new MutationObserver(watch);
    observer.observe(state.container.parentElement, { childList: true, attributes: true, attributeFilter: ['class'] });
    watch();
    function measure() {
        const rect = sel => document.querySelector(sel)?.getBoundingClientRect();
        const width = root.clientWidth, height = root.clientHeight;
        const top = Math.max(8, rect('.masthead')?.bottom ?? 0) + 6;
        let bottom = (rect('.view-dock')?.top ?? height) - 8;
        let left = 8, right = width - 8;
        const blocked = [];
        for (const sel of ['.control-panel', '.story-card', '.lens-legend', '.town-return', '.memory-notice', '.museum:not(.exploring) .intro']) {
            const box = rect(sel);
            if (!box?.width || !box.height) continue;
            if (box.width > width * .7 && box.bottom > height * .65 && sel === '.story-card') bottom = Math.min(bottom, box.top - 4);
            else if (box.height > height * .43 && box.width < width * .52) {
                if (box.left > width / 2) right = Math.min(right, box.left - 4);
                else left = Math.max(left, box.right + 4);
            } else blocked.push(box);
        }
        bounds = { left, right, top, bottom, width, height, blocked };
        dirty = false;
    }

    // The orthographic camera may be offset by a story sheet. Project the
    // actual selected stage, including the high sign and back corners.
    function reserveStage() {
        const area = state.world.storiesById.get(state.world.revealed)?.momentArea ??
            state.world.storiesById.get(state.selected)?.momentArea;
        if (!area) return null;
        const { left, right, top, bottom, width, height } = bounds;
        const { min, max } = projectedArea.copy(area.box)
            .applyMatrix4(state.camera.matrixWorldInverse).applyMatrix4(state.camera.projectionMatrix);
        focus.left = (1 + min.x) * width / 2;
        focus.right = (1 + max.x) * width / 2;
        focus.top = (1 - max.y) * height / 2;
        focus.bottom = (1 - min.y) * height / 2;
        focus.x = (focus.left + focus.right) / 2;
        focus.y = (focus.top + focus.bottom) / 2;
        if (focus.x < left || focus.x > right || focus.y < top || focus.y > bottom) return null;
        bounds.blocked.push(focus);
        return area.kind;
    }

    function project(item, groups, limit, focused = false, deferEdge = false) {
        const { left, right, top, bottom, width, height, blocked } = bounds;
        const isEvent = incident(item);
        if (!isEvent && mode !== 'all') return;
        const { people, cars } = state.life;
        const anchor = item.car != null ? cars[item.car] : item.person != null ? people[item.person] : null;
        if (anchor?.group.visible) {
            pos.copy(anchor.group.position);
            if (item.partner != null) pos.lerp(people[item.partner].group.position, .5);
            pos.y += item.car != null ? 2.3 : 1.95;
        } else {
            const rooftop = item.kind === 'studio' || item.kind === 'nightowl' || item.kind === 'edition' || item.kind === 'bijou';
            pos.set(item.x, rooftop ? 5.85 : 2.5, item.z);
        }
        pos.project(state.camera);
        const centerX = (left + right) / 2, centerY = (top + bottom) / 2;
        let x = (pos.x + 1) * width / 2, y = (1 - pos.y) * height / 2 - 29;
        const half = state.narrow ? 25 : 58;
        if (item.kind === 'rain') { x = centerX; y = top + 26; }
        const dx = x - centerX, dy = y - centerY;
        const scale = Math.min(1, (right - left - 2 * half) / (2 * Math.abs(dx) || 1),
            (bottom - top - 50) / (2 * Math.abs(dy) || 1));
        const edge = !focused && scale < 1;
        if (edge && !isEvent) return;
        if (edge && deferEdge) { offscreen.push(item); return; }
        x = centerX + scale * dx;
        y = centerY + scale * dy;
        const margin = edge ? 24 : 31; // Include the downward-pointing tail.
        // A departing guest is on the sidewalk, but the label above their
        // head projects over the open front of the club. Allow that overlap
        // while still respecting the story sheet, controls and concert button.
        const atDoor = item.kind === 'stagger' && state.selected === 'tavern';
        const hits = (y, allowFloor = atDoor) => blocked.some(b => !(allowFloor && b === focus) &&
            x + half > b.left && x - half < b.right && y + margin > b.top && y - 24 < b.bottom);
        if (focused) {
            x = clamp(focus.x, left + half, right - half);
            y = clamp(focus.top - 33, top + 25, bottom - margin);
            // On short screens the masthead can leave too little room above
            // the sign. Try its upper corners before looking below the room.
            if (hits(y)) {
                const center = x;
                if (focus.left - 2 * half - 5 >= left) x = focus.left - half - 5;
                if (hits(y) && focus.right + 2 * half + 5 <= right) x = focus.right + half + 5;
                if (hits(y)) x = center;
            }
        }
        if (hits(y)) {
            if (!isEvent) return;
            // Test the exact available edges too. A portrait phone may have
            // just one row between the sign and the clock.
            if (blocked.includes(focus) && !hits(top + 25)) y = top + 25;
            else if (blocked.includes(focus) && !hits(bottom - margin)) y = bottom - margin;
            else for (let d = 28; d < bottom - top; d += 28) {
                if (y - d >= top + 25 && !hits(y - d)) { y -= d; break; }
                if (y + d <= bottom - margin && !hits(y + d)) { y += d; break; }
            }
            if (hits(y)) {
                if (!focused) return;
                // If a zoomed-in room fills the viewport, use the far corner
                // by the floor. Never overlap a sheet or another control.
                y = bottom - margin;
                x = focus.x < centerX ? right - half : left + half;
                if (hits(y, true)) x = focus.x < centerX ? left + half : right - half;
                if (hits(y, true)) return;
            }
        }
        if (focused) {
            // Leave the current performance as a single-tap button, even
            // when another event points at the same part of the screen.
            focusButton.left = x - half - 4; focusButton.right = x + half + 4;
            focusButton.top = y - 26; focusButton.bottom = y + 32;
            blocked.push(focusButton);
        }
        const match = groups.find(g => Math.abs(g.x - x) < half * 2 && Math.abs(g.y - y) < 48);
        if (edge && match && !match.edge) return;
        if (match) match.items.push(item);
        else if (groups.length < limit) groups.push({ x, y, edge, angle: Math.atan2(dy, dx), items: [item] });
        else if (isEvent && (!edge || groups[limit - 1].edge)) groups[limit - 1].items.push(item);
    }

    function draw(now = performance.now()) {
        clock.tick(now, !document.hidden && !state.snapshot.paused && !state.visitingMoment && mode !== 'off');
        if (dirty) measure();
        const moments = state.snapshot.moments || [];
        if (menu) {
            for (const el of [...menu.children])
                if (clock.remaining(el.dataset.id) <= 0 || !moments.some(m => m.id === el.dataset.id)) el.remove();
            if (!menu.childElementCount) close();
        }
        if (current !== moments) {
            current = moments;
            clock.retain(moments);
            // Leave room for games and readers before filling the view with sidewalk chats.
            ordered = moments.slice().sort((a, b) => priority(a) - priority(b));
        }
        const groups = [];
        const blockCount = bounds.blocked.length;
        const kind = (mode !== 'off' || names && !names.layer.hidden) && !state.visitingMoment && reserveStage();
        if (mode !== 'off' && !state.visitingMoment && bounds.bottom - bounds.top >= 56 && bounds.right - bounds.left > 120) {
            const limit = state.narrow ? 3 : 6;
            const main = kind && ordered.find(item => item.kind === kind && incident(item));
            if (main && clock.remaining(main.id) > 0) project(main, groups, limit, true);
            offscreen.length = 0;
            // Give visible moments first choice of positions. Distant
            // arrows can cluster with each other but never displace them.
            for (const item of ordered) {
                if (!incident(item) && mode !== 'all') break;
                if (item !== main && clock.remaining(item.id) > 0) project(item, groups, limit, false, true);
            }
            for (const item of offscreen) project(item, groups, limit);
        }
        if (names && !names.layer.hidden) names.draw(bounds, groups, !!menu || state.visitingMoment);
        bounds.blocked.length = blockCount;
        for (let i = 0; i < buttons.length; i++) {
            const el = buttons[i], group = groups[i];
            if (!group) { if (!el.hidden) el.hidden = true; continue; }
            const { items, x, y, edge, angle } = group, item = items[0];
            const signature = item.id + '/' + items.length + '/' + edge;
            let remaining = 0;
            for (const m of items) {
                clock.shown.add(m.id);
                remaining = Math.max(remaining, clock.remaining(m.id));
            }
            const opacity = state.reducedMotion.matches || remaining >= 1000 ? '' : (remaining / 1000).toFixed(2);
            if (el.fade !== opacity) { el.style.opacity = opacity; el.fade = opacity; }
            el.items = items;
            if (el.signature !== signature || el.hidden) {
                el.signature = signature;
                el.hidden = false;
                el.dataset.id = item.id;
                el.dataset.kind = item.kind;
                el.classList.toggle('everyday', !incident(item));
                el.classList.toggle('edge', edge);
                el.title = items.length > 1 ? items.length + ' live moments' : item.title;
                el.setAttribute('aria-label', items.length > 1 ? 'Choose from ' + el.title : 'Visit and pause · ' + item.title);
                const bubble = bubbles[item.kind] ?? defaultBubble;
                el.children[0].textContent = bubble.symbol;
                el.children[1].textContent = bubble.label;
                el.children[2].textContent = items.length > 1 ? '+' + (items.length - 1) : '';
            }
            if (edge) el.lastChild.style.transform = 'rotate(' + angle.toFixed(2) + 'rad)';
            const px = Math.round(x), py = Math.round(y);
            if (el.x !== px || el.y !== py) {
                el.x = px; el.y = py;
                el.style.transform = 'translate3d(' + px + 'px,' + py + 'px,0) translate(-50%,-50%)';
            }
        }
    }
    return {
        draw, close,
        suspend() { close(); clock.previous = null; clock.shown.clear(); },
        setNames(on) {
            if (on && !names) names = createPlaceNames(state, root, visitPlace);
            if (names) names.layer.hidden = !on;
        },
        set(value) {
            mode = value;
            close();
            try { localStorage.setItem(key, mode); } catch { /* Session only. */ }
        },
        dispose() { controller.abort(); resize.disconnect(); observer.disconnect(); root.remove(); }
    };
}
