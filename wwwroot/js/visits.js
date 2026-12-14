import * as THREE from 'three';
import { pickStory } from './world.js';
import { directory } from './address-book.js';
import { showApartment } from './apartment.js';

// One controller owns the temporary hover, pinned inspection and return trip.
// Keep the original camera until the entire visit ends, including a trip from
// a court's street view into an individual apartment.
export function createVisits(state, wake, transition, focusWindow, back) {
    const { world, camera, controls, container } = state;
    const signal = state.listeners.signal;
    const tip = document.createElement('div');
    tip.className = 'building-tip';
    tip.hidden = true;
    const name = document.createElement('strong'), status = document.createElement('span'), activity = document.createElement('small');
    tip.append(name,status,activity);
    const button = document.createElement('button');
    button.className = 'town-return';
    button.type = 'button';
    button.textContent = '← Back to town';
    button.hidden = true;
    button.addEventListener('click', back, {signal});
    container.append(tip, button);
    let room, pinned, origin, timer, hovered, pending, apartment, pointerX, pointerY, changed, lastTip, eventRoom;
    function remember() {
        origin ??= { target: controls.target.clone(), offset: camera.position.clone().sub(controls.target), zoom: camera.zoom };
        button.hidden = false;
    }
    function reveal(next) {
        if (room === next) return;
        room?.reveal(false);
        room = next;
        world.revealed = next?.id;
        changed = true;
        // A paused scene has no incoming frames to set up poses. Rebind the
        // current snapshot without advancing the owner or restarting the clock.
        if (state.snapshot.paused) state.life.applySnapshot(state.snapshot);
        state.forceStats = true;
        wake();
    }
    function hide() {
        clearTimeout(timer);
        hovered = null;
        tip.hidden = true;
        if (!pinned && !eventRoom) reveal(null);
    }
    // Live events have their own camera and Resume button. Keep the lift
    // through pointer leaves and camera drags, without pinning a story card.
    function event(id) {
        if (id == null && !eventRoom) return;
        eventRoom = world.interiors.get(id);
        if (!pinned) reveal(eventRoom);
    }
    function summary() {
        const story = world.storiesById.get(hovered);
        if (!story) return;
        name.textContent = story.name;
        status.textContent = story.status;
        if (hovered === 'firehouse') {
            activity.textContent = story.visitors;
        } else if (room && story.kind !== 'HOME') {
            const entries = directory(state, hovered)?.entries ?? [];
            const count = entries.length;
            const tasks = [...new Set(entries.map(e => e.status))].slice(0,2);
            activity.textContent = count ? count + ' inside · ' + tasks.join(' · ') : 'Empty inside';
        } else activity.textContent = story.kind === 'APARTMENTS' ? 'Select a window up close to look inside' : '';
        activity.hidden = !activity.textContent;
        tip.hidden = false;
        tip.style.left = Math.max(8,Math.min(pointerX+16, container.clientWidth-tip.offsetWidth-10)) + 'px';
        tip.style.top = (pointerY > tip.offsetHeight+25 ? pointerY-tip.offsetHeight-12 : pointerY+20) + 'px';
        lastTip = state.snapshot;
    }
    function move(e) {
        if (pinned || pending != null || apartment || state.visitingMoment || state.cinematic ||
            state.viewTween || state.follow || state.debugGroup?.visible || e.buttons || e.pointerType === 'touch') return;
        const { left, top, width, height } = state.renderer.domElement.getBoundingClientRect();
        const x = e.clientX-left, y = e.clientY-top;
        if (Math.hypot(x-pointerX, y-pointerY) < 4) return;
        pointerX = x; pointerY = y;
        clearTimeout(timer);
        // Test after the dwell, rather than raycasting the entire town on each
        // pointer event. Keep the original closed envelope as the hover target.
        function overRoom() {
            state.pointer.set(2*x/width-1, 1-2*y/height);
            state.raycaster.setFromCamera(state.pointer,camera);
            return room && state.raycaster.intersectObject(room.proxy,false).length;
        }
        if (hovered && overRoom()) { summary(); return; }
        if (hovered) hide();
        timer = setTimeout(() => {
            if (state.disposed || state.suspended || state.viewTween || pinned || state.follow || state.debugGroup?.visible ||
                state.cinematic || state.visitingMoment ||
                document.elementFromPoint(x+left,y+top) !== state.renderer.domElement) return;
            overRoom();
            const id = pickStory(world,state.raycaster);
            const story = world.storiesById.get(id);
            if (!story || story.followable || ['MAILBOX','PARKED SCENERY'].includes(story.kind)) return;
            hovered = id;
            reveal(world.interiors.get(id));
            summary();
        }, 175);
    }
    function leave(restore = false) {
        const saved = origin;
        origin = pinned = pending = eventRoom = null;
        if (apartment) {
            apartment.dispose();
            apartment = null;
            changed = true;
        }
        hide();
        button.hidden = true;
        if (restore && saved) {
            state.windowId = null;
            transition(saved.target, saved.zoom, saved.offset);
        }
        wake();
    }
    function pin(id) {
        const next = world.interiors.get(id);
        if (!next) return false;
        remember();
        eventRoom = null;
        pinned = id;
        hide();
        reveal(next);
        // Include the sidewalk in front of Ott’s Bar so a departure
        // stays on screen even when a phone sheet covers the lower view.
        const area = id === 'tavern' ? { box: next.box.clone() } : next;
        if (id === 'tavern') area.box.max.z += 3.5;
        const target = area.box.getCenter(new THREE.Vector3());
        // The new northern courts stand high behind the cinema across the
        // street. Look over their cornice without hiding the Bijou screen.
        const offset = (id === 'place-7' ? new THREE.Vector3(28,167,83) :
            new THREE.Vector3(16,99,101)).applyQuaternion(next.model.quaternion);
        transition(target,12,offset,area);
        return true;
    }
    function open(id) {
        if (!world.address.byResident[id]?.bedrooms || !state.snapshot.neighbors[id].active) return;
        remember();
        pinned = 'apartment';
        hide();
        reveal(null);
        pending = id;
        focusWindow(id);
    }
    function update(dt) {
        if (pending != null && !state.viewTween) {
            state.bubbles.suspend();
            apartment = showApartment(state,pending,wake);
            pending = null;
        }
        if (hovered && state.snapshot !== lastTip) summary();
        const dirty = changed;
        changed = false;
        if (!room || room.progress >= 1) return dirty;
        room.reveal(true, state.reducedMotion.matches ? 1 : Math.min(1,room.progress + Math.max(.04,dt/.21)));
        if (room.progress < 1) wake();
        return true;
    }
    function clearPreview() {
        pointerX = pointerY = undefined;
        if (hovered) { clearTimeout(timer); timer = setTimeout(hide,100); }
        else hide();
    }
    return {
        move, hide, leave, pin, open, event, update, clearPreview,
        get pinned() { return pinned; }, get apartment() { return apartment; },
        get room() { return room; },
        dispose() {
            clearTimeout(timer);
            button.remove();
            tip.remove();
            apartment?.dispose();
        }
    };
}
