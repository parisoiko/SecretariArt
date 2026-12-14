// Behaviour shared by every page. It's loaded once per full page load: Blazor's enhanced
// navigation swaps the page content without reloading scripts, so everything here listens on the document, which
// stays the same.

// Forms marked data-confirm (deletes, removals) ask first; the text names what will go. When one form serves a button
// per row (Classrooms, Bundles), each button carries its own text: e.submitter is the button that sent the form.
document.addEventListener('submit', e => {
    const message = e.submitter?.dataset?.confirm ?? e.target.dataset?.confirm;
    if (message && !confirm(message)) {
        e.preventDefault();
        e.stopImmediatePropagation();
    }
}, true);

// The element the address's #part names, if any. decodeURIComponent throws on a malformed address ("#%"), which would
// stop this script before it listens for enhanced navigation: such a part names nothing.
function hashTarget() {
    if (location.hash.length <= 1) return null;
    try {
        return document.getElementById(decodeURIComponent(location.hash.slice(1)));
    } catch {
        return null;
    }
}

// After every page: a full load, or one of Blazor's enhanced navigations, which swap the page in place
// ('enhancedload'; blazor.web.js has run by DOMContentLoaded, as it's the last script on the page).
function afterPageLoad() {
    // On a phone the admin sections, and the Payments pages' pills, become rows that scroll sideways: bring the
    // current one into view (QA, P17).
    for (const current of document.querySelectorAll('.admin-nav-link.active, .sub-pills .active')) {
        current.scrollIntoView({ block: 'nearest', inline: 'center' });
    }

    // A page opened at a part of itself (a charge on a student's page, #charge-12, after Record payment; the one-off
    // charge form after adding one): the message about what just happened is shown there, where the person is looking,
    // not at the top of the page, scrolled out of sight (QA, B10, B11).
    const target = hashTarget();
    if (target && target.id !== 'content' && target.id !== 'admin-content') {
        const messages = [...document.querySelectorAll('.flash')].filter(m => !target.contains(m));
        if (messages.length > 0) target.prepend(...messages);
    }
}
// A refused save: move focus to the first field with a problem, so a screen reader reads the field, "invalid" and the
// reason (its aria-describedby) together, and the person can put it right at once (QA, B14). In the part of the page the
// address points to, if any (the form that was sent, B10/B11). Returns whether there was one.
function focusFirstInvalidField() {
    const visible = field => !field.disabled && field.getClientRects().length > 0;
    const target = hashTarget();
    const invalid = [...document.querySelectorAll('[aria-invalid="true"]')].filter(visible);
    const field = (target && invalid.find(f => target.contains(f))) || invalid[0];
    if (!field) return false;
    field.focus();
    keepFocus(field);
    return true;
}

// A refused save with no field to blame (a clash in the timetable): move focus to the form's alert, so a screen reader
// reads the reason at once, rather than nothing until the person goes looking (milestone 8). Only the alert of a refused
// form (.form-alert, focusable with tabindex -1), not the flash messages, which report what a button did. In the part
// of the page the address points to, if any. Returns whether there was one.
function focusFormAlert() {
    const target = hashTarget();
    const alerts = [...document.querySelectorAll('.form-alert')].filter(a => a.getClientRects().length > 0);
    const alert = (target && alerts.find(a => target.contains(a))) || alerts[0];
    if (!alert) return false;
    alert.focus();
    keepFocus(alert);
    return true;
}

// Two things take focus back from that field (or alert) to the page while it loads, and the field gets it again if the person
// hasn't moved on (nothing else has focus, and they haven't clicked or focused anything else):
// - the browser's jump to the address's #part, after the page has loaded (B10/B11: the form posts to its own section);
// - an interactive island (WebAssembly, or Interactive Server) starting a few seconds later: it replaces the fields
//   rendered on the server, so the field is then its replacement (the same id, or the same name and value).
let stopKeepingFocus = () => {};
function keepFocus(field) {
    stopKeepingFocus();
    const selector = field.id ? `#${CSS.escape(field.id)}`
        : `[name="${CSS.escape(field.name)}"]` + (field.type === 'checkbox' || field.type === 'radio' ? `[value="${CSS.escape(field.value)}"]` : '');
    let current = field;
    // Enhanced navigation changes the address before it swaps the page in: never focus a field on the way out.
    const address = location.href;
    const restore = () => {
        if (location.href !== address) return stopKeepingFocus();
        if (document.activeElement && document.activeElement !== document.body) return;
        if (!current.isConnected) current = document.querySelector(selector) ?? current;
        if (current.isConnected) current.focus({ preventScroll: true });
    };
    const islands = new MutationObserver(() => { if (!current.isConnected) restore(); });
    islands.observe(document.body, { childList: true, subtree: true });
    const loaded = () => setTimeout(restore);
    window.addEventListener('load', loaded, { once: true });
    // The person moved on: focus went, or they pressed, somewhere other than the field (or its replacement).
    const movedOn = e => { if (e.target !== current && !e.target.matches?.(selector)) stopKeepingFocus(); };
    document.addEventListener('focusin', movedOn, true);
    document.addEventListener('pointerdown', movedOn, true);
    stopKeepingFocus = () => {
        islands.disconnect();
        window.removeEventListener('load', loaded);
        document.removeEventListener('focusin', movedOn, true);
        document.removeEventListener('pointerdown', movedOn, true);
    };
    // Islands start within seconds (WebAssembly's first download included); after that, stop watching.
    setTimeout(stopKeepingFocus, 30000);
}

// Blazor's script is loaded with autostart="false" (App.razor), so it starts here, telling the WebAssembly islands the
// page's language: <html lang> is the request's culture ("el-GR" or "en-GB"), and .NET in the browser then formats
// dates and numbers and picks the islands' words (Resources/*.el.resx) to match (Greek milestone). blazor.web.js is
// the last script on the page, so it has run by DOMContentLoaded.
function startBlazor() {
    const culture = document.documentElement.lang || 'en-GB';
    window.Blazor?.start({ webAssembly: { applicationCulture: culture } });
}

document.addEventListener('DOMContentLoaded', () => {
    startBlazor();
    afterPageLoad();
    // A full load: the browser's own autofocus is skipped once something has focus, so the field with a problem wins.
    // An invalid field comes first: when there is one, the refusal is about it.
    focusFirstInvalidField() || focusFormAlert();
    window.Blazor?.addEventListener('enhancedload', () => {
        afterPageLoad();
        stopKeepingFocus();
        if (focusFirstInvalidField() || focusFormAlert()) return;
        // A full load starts reading at the top of the new page; a swap leaves focus on the link that was clicked, so
        // a screen reader wouldn't hear that the page changed. Move focus to the page's heading, as single-page apps
        // do (and as Blazor's FocusOnNavigate does for interactive pages). Not for a jump to a part of the page.
        if (!location.hash) {
            const heading = document.querySelector('main h1');
            if (heading) {
                heading.tabIndex = -1;
                heading.focus({ preventScroll: true });
            }
        }
    });
});

// Generate a timetable: a few seconds of work, so say so, and don't let a second click start it again. The words come
// from the button (data-working), worded by the page in its language: this file has none of its own (Greek step 5).
document.addEventListener('submit', e => {
    const button = e.target.matches?.('.generate-form') && e.target.querySelector('.generate-button');
    if (!button) return;
    button.disabled = true;
    if (button.dataset.working) {
        button.querySelector('span').textContent = button.dataset.working;
    }
});

// A filter box inside a form (Add students on a course): Enter in it would post the form, adding whoever is ticked.
// It only narrows the list, so Enter does nothing there. Marked data-no-submit; listening on the document covers
// boxes a WebAssembly island renders later.
document.addEventListener('keydown', e => {
    if (e.key === 'Enter' && e.target.matches?.('input[data-no-submit]')) {
        e.preventDefault();
    }
});
