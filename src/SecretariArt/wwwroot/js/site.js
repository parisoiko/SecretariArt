// Behaviour shared by every page, MVC and Blazor alike. It's loaded once per full page load: Blazor's enhanced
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

// Members: copy the invite link to share it, and say so on the button for a moment.
document.addEventListener('click', async e => {
    const button = e.target.closest?.('.invite-copy');
    if (!button) return;
    const label = button.querySelector('span');
    try {
        await navigator.clipboard.writeText(button.dataset.link);
        label.textContent = 'Link copied';
    } catch {
        window.prompt('Copy this invite link:', button.dataset.link);
    }
    setTimeout(() => label.textContent = 'Copy invite link', 2000);
});

// Members: narrow the people list by role (the segmented buttons) and by name, email or phone (the search box),
// ignoring case and accents like the server's TextMatch.Key, which wrote each row's data-name.
const peopleKey = text => text.trim().normalize('NFD').replace(/\p{Mn}/gu, '').toLowerCase().replace(/ς/g, 'σ');
function filterPeople() {
    const table = document.querySelector('.people-table');
    if (!table) return;
    const role = document.querySelector('.segmented button[aria-pressed="true"]')?.dataset.role ?? '';
    const term = peopleKey(document.querySelector('.people-search')?.value ?? '');
    let shown = 0;
    table.querySelectorAll('tbody tr').forEach(row => {
        row.hidden = !(role === '' || row.dataset.roles.split(' ').includes(role)) || !row.dataset.name.includes(term);
        if (!row.hidden) shown++;
    });
    document.querySelector('.people-none').hidden = shown > 0;
}
document.addEventListener('click', e => {
    const button = e.target.closest?.('.segmented button[data-role]');
    if (!button) return;
    button.parentElement.querySelectorAll('button').forEach(b => b.setAttribute('aria-pressed', b === button));
    filterPeople();
});
document.addEventListener('input', e => {
    if (e.target.matches?.('.people-search')) filterPeople();
});

// Course page, "Add students": narrow a group's long list of students by typing part of a name (same rule as above).
document.addEventListener('input', e => {
    if (!e.target.matches?.('.student-filter')) return;
    const term = peopleKey(e.target.value);
    e.target.closest('form').querySelectorAll('[data-name]').forEach(chip => chip.hidden = !chip.dataset.name.includes(term));
});

// Admin pages on a phone: the sections become one row that scrolls sideways; bring the current one into view.
// (Run once per page load. When enhanced navigation comes back in step 17, this needs Blazor's 'enhancedload' too.)
document.addEventListener('DOMContentLoaded', () =>
    document.querySelector('.admin-nav-link.active')?.scrollIntoView({ block: 'nearest', inline: 'center' }));
