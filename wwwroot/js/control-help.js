export function initialize(panel) {
    const listeners = new AbortController();
    const options = { signal: listeners.signal };
    let active = null, leaveTimer;
    let decisionOrigin;

    // A live history can retire the open decision while the pointer is stationary.
    const anchorObserver = new ResizeObserver(() => {
        if (active && !active.button.getClientRects().length) dismiss();
    });

    function dismiss(restoreFocus = false) {
        clearTimeout(leaveTimer);
        if (!active) return;
        const { button, popup } = active;
        anchorObserver.disconnect();
        // Restore while still active so focusin won't immediately open the tooltip.
        if (restoreFocus && button.isConnected) button.focus({ preventScroll: true });
        active = null;
        if (popup.matches(':popover-open')) popup.hidePopover();
        popup.hidden = true;
        popup.removeAttribute('popover');
        popup.style.removeProperty('left');
        popup.style.removeProperty('top');
        button.setAttribute('aria-expanded', 'false');
    }

    function position({ button, popup, decision }) {
        const anchor = button.getBoundingClientRect(), bounds = popup.getBoundingClientRect();
        let left = panel.getBoundingClientRect().left - bounds.width - 12;
        let top = anchor.top + (anchor.height - bounds.height) / 2;
        if (decision) {
            // The journey can span the whole screen. Choose the roomier side,
            // or go above/below the icon for a tooltip in a narrow viewport.
            left = anchor.left > innerWidth - anchor.right ? anchor.left - bounds.width - 8 : anchor.right + 8;
            if (left < 12 || left + bounds.width > innerWidth - 12) {
                left = anchor.left + (anchor.width - bounds.width) / 2;
                top = anchor.top > innerHeight - anchor.bottom ? anchor.top - bounds.height - 8 : anchor.bottom + 8;
            }
        }
        popup.style.left = `${Math.max(12, Math.min(innerWidth - bounds.width - 12, left))}px`;
        popup.style.top = `${Math.max(12, Math.min(innerHeight - bounds.height - 12, top))}px`;
    }

    function show(button, pinned) {
        clearTimeout(leaveTimer);
        const decision = button.classList.contains('decision-help-button');
        const tooltip = decision && !pinned;
        if (active?.pinned && !pinned) return;
        if (active?.button === button && active.tooltip === tooltip) { active.pinned ||= pinned; return; }
        dismiss();
        const popup = document.getElementById(tooltip ? button.getAttribute('aria-describedby') : button.dataset.controlHelp);
        const floating = tooltip || matchMedia('(min-width: 701px) and (min-height: 501px)').matches;
        active = { button, popup, pinned, floating, decision, tooltip };
        anchorObserver.observe(button);
        popup.hidden = false;
        if (!tooltip) button.setAttribute('aria-expanded', 'true');
        // The top layer escapes the scrolling menu on desktop. Narrow screens use
        // an in-flow explanation instead, so help never covers another setting.
        if (floating) {
            popup.setAttribute('popover', 'manual');
            popup.showPopover();
            position(active);
        } else {
            popup.scrollIntoView({ block: 'nearest' });
        }
        if (decision && pinned) popup.focus({ preventScroll: true });
    }

    // Capture the source before Blazor makes the story inert. A link inside
    // help returns to its info button because that popup will be closed.
    document.addEventListener('click', event => {
        const link = event.target.closest('.configure-randomness, .configure-eligibility');
        if (!link) return;
        decisionOrigin = {
            button: active?.popup.contains(link) ? active.button : link,
            expanded: panel.querySelector('.society-controls')?.open,
            scroll: panel.scrollTop
        };
        dismiss();
    }, { ...options, capture: true });

    function focusDecisionSetting(key) {
        const slider = panel.querySelector('#' + key);
        if (!slider) return;
        slider.closest('details').open = true;
        slider.focus({ preventScroll: true });
        slider.scrollIntoView({ block: 'center' });
    }

    function returnToDecision() {
        if (!decisionOrigin) return;
        const { button, expanded, scroll } = decisionOrigin;
        decisionOrigin = null;
        const society = panel.querySelector('.society-controls');
        if (society) society.open = !!expanded;
        panel.scrollTop = scroll;
        if (button.isConnected) {
            button.focus({ preventScroll: true });
            button.scrollIntoView({ block: 'nearest' });
        }
    }

    document.addEventListener('pointerover', event => {
        if (event.pointerType !== 'mouse') return;
        const button = event.target.closest('.control-help-button');
        if (button) show(button, false);
        if (active?.popup.contains(event.target)) clearTimeout(leaveTimer);
    }, options);
    document.addEventListener('pointerout', event => {
        if (!active || active.pinned || active.tooltip && active.button === document.activeElement) return;
        if (!active.button.contains(event.target) && !active.popup.contains(event.target)) return;
        const next = event.relatedTarget instanceof Node ? event.relatedTarget : null;
        if (!active.button.contains(next) && !active.popup.contains(next))
            leaveTimer = setTimeout(() => dismiss(), 180);
    }, options);
    document.addEventListener('click', event => {
        const button = event.target.closest('.control-help-button');
        if (button) {
            if (active?.button === button && active.pinned) dismiss(true);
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
            dismiss(!active.tooltip);
        } else if (event.key === 'Escape' && panel.contains(event.target) && decisionOrigin) {
            event.preventDefault();
            panel.querySelector('.decision-return')?.click();
        }
    }, options);
    document.addEventListener('focusin', event => {
        if (active?.button.contains(event.target) || active?.popup.contains(event.target)) return;
        dismiss();
        if (event.target.matches('.decision-help-button')) show(event.target, false);
    }, options);
    document.addEventListener('focusout', event => {
        if (active?.tooltip && event.target === active.button && !active.button.matches(':hover') &&
            !active.popup.matches(':hover')) dismiss();
    }, options);
    document.addEventListener('scroll', event => {
        if (!active?.floating || !event.target.contains(active.button)) return;
        if (active.decision) position(active);
        else dismiss();
    }, { ...options, capture: true });
    window.addEventListener('resize', () => dismiss(), options);
    return { focusDecisionSetting, returnToDecision, dispose() { dismiss(); listeners.abort(); } };
}
