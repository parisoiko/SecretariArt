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
    const target = location.hash.length > 1 && document.getElementById(decodeURIComponent(location.hash.slice(1)));
    if (target && target.id !== 'content' && target.id !== 'admin-content') {
        const messages = [...document.querySelectorAll('.flash')].filter(m => !target.contains(m));
        if (messages.length > 0) target.prepend(...messages);
    }
}
document.addEventListener('DOMContentLoaded', () => {
    afterPageLoad();
    window.Blazor?.addEventListener('enhancedload', () => {
        afterPageLoad();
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

// Generate a timetable: a few seconds of work, so say so, and don't let a second click start it again.
document.addEventListener('submit', e => {
    const button = e.target.matches?.('.generate-form') && e.target.querySelector('.generate-button');
    if (!button) return;
    button.disabled = true;
    button.querySelector('span').textContent = 'Working it out…';
});
