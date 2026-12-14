import { Vector3 } from 'three';

// The permanent signs live in the scene. These optional labels use regular
// browser text, independent of canvas resolution, camera angle and quality.
const skip = new Set(['MAILBOX', 'PARKED SCENERY', 'VEHICLE', 'NEIGHBOR', 'STRAY CAT', 'STRAY DOG']);

export function createPlaceNames(state, root, visit) {
    const entries = [], visible = [], projected = new Vector3();
    const venues = new Map([...state.world.venues.values()].map(v => [v.story.id, v]));
    const layer = document.createElement('div');
    layer.className = 'place-names';
    layer.setAttribute('role', 'group');
    layer.setAttribute('aria-label', 'Visit a labeled place');
    root.prepend(layer);
    for (const [id, story] of state.world.storiesById) {
        if (id !== story.id || id === 'train' || skip.has(story.kind)) continue;
        const node = document.createElement('button');
        node.className = 'map-name';
        node.dataset.id = id;
        node.textContent = story.name;
        node.onclick = () => visit(id);
        layer.append(node);
        const point = story.object.getWorldPosition(new Vector3());
        const height = state.world.envelopes.get(story.object)?.h;
        point.y += height ?? (story.kind === 'LANDMARK' ? 14 : 3);
        entries.push({ node, point, venue: venues.get(id), id });
    }
    // Measure only on first use. Toggling the overlay never adds a read to
    // the animation loop or changes the resolution of the 3D renderer.
    for (const entry of entries) entry.width = Math.ceil(entry.node.offsetWidth);
    for (const { node } of entries) node.hidden = true;

    function draw(bounds, groups, covered) {
        const { left, right, top, bottom, width, height, blocked } = bounds;
        const centerX = (left + right) / 2, centerY = (top + bottom) / 2;
        const narrow = state.narrow;
        const limit = covered ? 0 : narrow ? 4 : 9;
        const half = narrow ? 25 : 20;
        const bubbleWidth = narrow ? 31 : 65;
        visible.length = 0;
        for (const e of entries) {
            projected.copy(e.point).project(state.camera);
            e.x = Math.round((1 + projected.x) * width * .5);
            e.y = Math.round((1 - projected.y) * height * .5) - half - 6;
            e.l = e.x - e.width / 2 - 5;
            e.r = e.x + e.width / 2 + 5;
            e.score = Math.hypot(e.x - centerX, e.y - centerY) -
                (e.venue?.open ? 32 : 0) - (e.id === state.selected ? 100 : 0);
        }
        // Give the clearest space to the most central places. Live events
        // and sheet controls always have priority over a name.
        entries.sort((a, b) => a.score - b.score);
        for (const e of entries) {
            const { node, x, y, l, r } = e;
            if (visible.length >= limit || l < left || r > right || y - half < top || y + half > bottom ||
                visible.some(v => v.l < r && v.r > l && Math.abs(v.y - y) < half * 2 + 3) ||
                groups.some(g => g.x - bubbleWidth < r && g.x + bubbleWidth > l && Math.abs(g.y - y) < half + 26) ||
                blocked.some(b => b.left < r && b.right > l && b.top < y + half && b.bottom > y - half)) {
                if (!node.hidden) node.hidden = true;
                continue;
            }
            visible.push(e);
            if (node.hidden) node.hidden = false;
            if (e.venue && (e.open !== e.venue.open || e.status !== e.venue.story.status)) {
                e.open = e.venue.open;
                node.dataset.open = String(e.open);
                node.title = e.status = e.venue.story.status;
                node.setAttribute('aria-label', e.venue.story.name + ', ' + node.title);
            }
            if (e.lastX !== x || e.lastY !== y) {
                e.lastX = x; e.lastY = y;
                node.style.transform = 'translate(' + Math.round(x - e.width / 2) + 'px,' + y + 'px) translateY(-50%)';
            }
        }
    }
    return { draw, layer };
}
