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


// Rules: "In short" and the day bar follow the form as it's filled in. The server writes both for the first paint, so
// this only runs on a change. (Step 19 replaces it with a WebAssembly component.)
function updateRulesSummary(form) {
    const value = name => form.elements[`Input.${name}`]?.value ?? '';
    const minutes = m => { m = +m; const h = Math.floor(m / 60), r = m % 60; return h === 0 ? `${r} min` : r === 0 ? `${h} h` : `${h} h ${r} min`; };
    // "14 Sep 2026", as the server writes it (d MMM yyyy); toLocaleDateString wrote "14 Sept" (QA, B8).
    const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    const date = d => {
        if (!d) return '';
        const [year, month, day] = d.split('-').map(Number);
        return `${day} ${months[month - 1]} ${year}`;
    };
    const time = t => t.slice(0, 5);
    const set = (key, html) => form.querySelector(`[data-summary="${key}"]`).innerHTML = html;
    const days = () => {
        const all = [...form.querySelectorAll('input[name="Input.Days"]')];
        const on = all.map(d => d.checked);
        const picked = all.filter(d => d.checked).map(d => d.dataset.day);
        const first = on.indexOf(true), last = on.lastIndexOf(true);
        if (picked.length === 0) return 'on no days yet';
        return picked.length > 2 && on.slice(first, last + 1).every(Boolean) ? `${all[first].dataset.day}–${all[last].dataset.day}` : picked.join(', ');
    };
    const toMinutes = t => { const [h, m] = (t || '0:0').split(':').map(Number); return h * 60 + m; };
    const slot = form.elements['Input.SlotMinutes'];
    set('days', `Classes <strong>${days()}</strong>, ${time(value('DayStarts'))} to ${time(value('DayEnds'))}`);
    set('length', `Each class lasts <strong>${minutes(value('MinSessionMinutes'))} to ${minutes(value('MaxSessionMinutes'))}</strong> and starts on ${slot.options[slot.selectedIndex].text}`);
    set('week', `A course meets <strong>${value('MinSessionsPerWeek')} to ${value('MaxSessionsPerWeek')} times</strong> a week`);
    set('break', `<strong>${value('BreakBetweenSessionsMinutes') || 0} min</strong> free in a room between classes`);
    set('hours', value('MaxTeachingHoursPerDay') ? `No teacher teaches more than <strong>${value('MaxTeachingHoursPerDay')} h</strong> a day` : 'No daily limit on teaching hours');
    set('term', value('TermStarts') && value('TermEnds') ? `Term runs <strong>${date(value('TermStarts'))} to ${date(value('TermEnds'))}</strong>` : 'No term dates: all year round');
    const fill = form.querySelector('.day-bar-fill'), from = toMinutes(value('DayStarts')), to = toMinutes(value('DayEnds'));
    fill.style.left = `${from / 14.4}%`;
    fill.style.width = `${Math.max(0, to - from) / 14.4}%`;
}
for (const type of ['input', 'change']) {
    document.addEventListener(type, e => {
        const form = e.target.closest?.('.rules-layout');
        if (form) updateRulesSummary(form);
    });
}

// Generate a timetable: a few seconds of work, so say so, and don't let a second click start it again.
document.addEventListener('submit', e => {
    const button = e.target.matches?.('.generate-form') && e.target.querySelector('.generate-button');
    if (!button) return;
    button.disabled = true;
    button.querySelector('span').textContent = 'Working it out…';
});

// Prices: the price box says what the price is per, and is only needed once the course has a way to be paid. The
// server writes both for the first paint, so this only runs on a change. (Step 21: a WebAssembly component.)
document.addEventListener('change', e => {
    const select = e.target.closest?.('.pricing-select');
    if (!select) return;
    document.getElementById('unit-' + select.dataset.row).textContent = select.value === 'PerClass' ? 'a class' : 'a month';
    document.getElementById('price-' + select.dataset.row).disabled = select.value === 'NotSet';
});

// Payment settings: the cancellation window only matters when no-shows are billed. (Step 21 too.)
document.addEventListener('change', e => {
    if (!e.target.matches?.('.bill-no-shows')) return;
    e.target.closest('form').querySelector('.cancel-hours').hidden = !e.target.checked;
});

// A student's page in the books: the percentage and reason are for a one-off discount only. (Step 21 too.)
document.addEventListener('change', e => {
    if (e.target.id !== 'discount-kind') return;
    const custom = e.target.value === 'custom';
    e.target.closest('form').querySelectorAll('.custom-only').forEach(el => {
        el.hidden = !custom;
        el.querySelector('input').required = custom;
    });
});
