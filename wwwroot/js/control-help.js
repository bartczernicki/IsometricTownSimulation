export function initialize(panel) {
    const listeners = new AbortController();
    const options = { signal: listeners.signal };
    let active = null, leaveTimer;

    function dismiss(restoreFocus = false) {
        clearTimeout(leaveTimer);
        if (!active) return;
        const { button, popup } = active;
        active = null;
        if (popup.matches(':popover-open')) popup.hidePopover();
        popup.hidden = true;
        popup.removeAttribute('popover');
        popup.style.removeProperty('left');
        popup.style.removeProperty('top');
        button.setAttribute('aria-expanded', 'false');
        if (restoreFocus && button.isConnected) button.focus({ preventScroll: true });
    }

    function show(button, pinned) {
        clearTimeout(leaveTimer);
        if (active?.button === button) { active.pinned ||= pinned; return; }
        dismiss();
        const popup = document.getElementById(button.dataset.controlHelp);
        const floating = matchMedia('(min-width: 701px) and (min-height: 501px)').matches;
        active = { button, popup, pinned, floating };
        popup.hidden = false;
        button.setAttribute('aria-expanded', 'true');
        // The top layer escapes the scrolling menu on desktop. Narrow screens use
        // an in-flow explanation instead, so help never covers another setting.
        if (floating) {
            popup.setAttribute('popover', 'manual');
            popup.showPopover();
            const menu = panel.getBoundingClientRect(), anchor = button.getBoundingClientRect();
            const bounds = popup.getBoundingClientRect();
            popup.style.left = `${Math.max(12, menu.left - bounds.width - 12)}px`;
            popup.style.top = `${Math.max(12, Math.min(innerHeight - bounds.height - 12,
                anchor.top + anchor.height / 2 - bounds.height / 2))}px`;
        } else {
            popup.scrollIntoView({ block: 'nearest' });
        }
    }

    panel.addEventListener('pointerover', event => {
        if (event.pointerType !== 'mouse') return;
        const button = event.target.closest('.control-help-button');
        if (button) show(button, false);
        if (active?.popup.contains(event.target)) clearTimeout(leaveTimer);
    }, options);
    panel.addEventListener('pointerout', event => {
        if (!active || active.pinned) return;
        const next = event.relatedTarget instanceof Node ? event.relatedTarget : null;
        if (!active.button.contains(next) && !active.popup.contains(next))
            leaveTimer = setTimeout(() => dismiss(), 180);
    }, options);
    document.addEventListener('click', event => {
        const button = event.target.closest('.control-help-button');
        if (button && panel.contains(button)) {
            if (active?.button === button && active.pinned) dismiss();
            else show(button, true);
        } else if (active?.popup.contains(event.target)) {
            if (event.target.closest('.control-help-close')) dismiss(true);
        } else {
            dismiss();
        }
    }, options);
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape' && active) {
            event.preventDefault();
            event.stopImmediatePropagation();
            dismiss(true);
        }
    }, options);
    document.addEventListener('focusin', event => {
        if (active && !active.button.contains(event.target) && !active.popup.contains(event.target)) dismiss();
    }, options);
    panel.addEventListener('scroll', () => { if (active?.floating) dismiss(); }, { ...options, capture: true });
    window.addEventListener('resize', () => dismiss(), options);
    return { dispose() { dismiss(); listeners.abort(); } };
}
