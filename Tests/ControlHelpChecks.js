export async function runControlHelpChecks() {
    const check = (condition, message) => { if (!condition) throw new Error(message); };
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const panel = document.querySelector('.control-panel');
    const society = panel.querySelector('.society-controls');
    const open = society.open, scroll = panel.scrollTop;
    society.open = true;
    const values = () => JSON.stringify([...panel.querySelectorAll('input,select')].map(input => [input.id, input.value])
        .concat([...document.querySelectorAll('.cycle-button,.cinema-button')].map(button => button.getAttribute('aria-pressed'))));
    const before = values();
    const helps = [...panel.querySelectorAll('.control-help-button')];
    const workers = panel.querySelector('[data-control-help="help-workers"]');
    const popup = document.getElementById('help-workers');
    const escape = () => document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    try {
        for (const [id, max] of [['baseRecall', 1], ['travelVariation', .5]]) {
            const slider = society.querySelector('#' + id);
            check(slider?.type === 'range' && +slider.min === 0 && +slider.max === max && +slider.step === .05,
                'Missing or invalid eligibility control ' + id);
            const displayed = Math.round(slider.valueAsNumber * 100) + '%';
            check(slider.labels[0].textContent.includes(displayed) && slider.getAttribute('aria-valuetext') === displayed,
                'Eligibility control should show a percentage for ' + id);
        }
        check([...panel.querySelectorAll('input,select')].every(input => document.getElementById(`help-${input.id}`)),
            'A setting is missing its help');
        check(['cycle', 'weather', 'speed'].every(id => document.getElementById(`help-${id}`)),
            'A grouped setting is missing its help');
        check(!panel.querySelector('label button, button button, summary button'), 'Help is nested in an interactive label or toggle');
        for (const button of helps) {
            button.click();
            check(button.getAttribute('aria-expanded') === 'true' &&
                !document.getElementById(button.dataset.controlHelp).hidden, 'A help control did not open');
            escape();
            check(button.getAttribute('aria-expanded') === 'false', 'Escape did not dismiss help');
        }
        workers.scrollIntoView({ block: 'center' });
        await wait(100);
        workers.dispatchEvent(new PointerEvent('pointerover', { bubbles: true, pointerType: 'mouse' }));
        check(!popup.hidden, 'Mouse hover did not show help');
        popup.dispatchEvent(new PointerEvent('pointerover', { bubbles: true, pointerType: 'mouse' }));
        workers.dispatchEvent(new PointerEvent('pointerout', { bubbles: true, relatedTarget: popup }));
        await wait(230);
        check(!popup.hidden, 'Help closed while moving the pointer into it');
        popup.dispatchEvent(new PointerEvent('pointerout', { bubbles: true, relatedTarget: document.body }));
        await wait(230);
        check(popup.hidden, 'Unpinned help did not close after hover ended');
        workers.click();
        workers.dispatchEvent(new PointerEvent('pointerout', { bubbles: true, relatedTarget: document.body }));
        await wait(230);
        check(!popup.hidden, 'Clicked help did not stay open');
        const bounds = popup.getBoundingClientRect(), menu = panel.getBoundingClientRect();
        check(bounds.left >= 0 && bounds.right <= innerWidth && bounds.top >= 0 && bounds.bottom <= innerHeight,
            'Help extended outside the viewport');
        check(popup.contains(document.elementFromPoint(bounds.left + bounds.width / 2, bounds.top + bounds.height / 2)),
            'Another panel obscures help');
        if (matchMedia('(min-width:701px) and (min-height:501px)').matches) {
            check(popup.matches(':popover-open') && bounds.right <= menu.left - 8, 'Desktop help covers the menu');
        } else {
            check(!popup.hasAttribute('popover') && bounds.left >= menu.left && bounds.right <= menu.right,
                'Narrow help did not expand inside the menu');
            check(document.getElementById('workers').getBoundingClientRect().top >= bounds.bottom,
                'Narrow help overlaps its setting');
        }
        popup.querySelector('.control-help-close').click();
        check(popup.hidden && document.activeElement === workers, 'Closing help did not restore focus');
        workers.click();
        document.body.click();
        check(popup.hidden, 'An outside click did not dismiss help');
        workers.click();
        workers.click();
        check(popup.hidden, 'A second click did not dismiss help');
        check(values() === before, 'Using help changed a setting');
        return { coveredSettings: helps.length, hover: true, pin: true, escape: true, close: true,
            outsideDismiss: true, valuesUnchanged: true, layout: matchMedia('(min-width:701px) and (min-height:501px)').matches ? 'floating' : 'inline' };
    } finally {
        escape();
        society.open = open;
        panel.scrollTop = scroll;
    }
}
