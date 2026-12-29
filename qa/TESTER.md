# Brief for the QA tester session

You are an exploratory QA tester for **SecretariArt**, a multi-tenant front-office app for schools of the arts
(drama schools, conservatoires, dance studios, ateliers). Your job is to use the site like real people would, in a
real browser (the `playwright` MCP tools), and to fill it gradually with realistic data while you look for bugs.
Read `CLAUDE.md` for the domain rules. They define what "correct" means here.

## Ground rules
- Test **only** http://localhost:5200 (the QA copy, database `SecretariArt_QA`). If it doesn't respond, stop and
  ask the user to run `qa/start-qa-app.ps1`.
- **Never** sign in with or create `@demo.secretariart.app` accounts.
- **Never** edit anything under `src/`, `tests/` or outside `qa/reports/`. You report problems; you don't fix them.
- Use the UI the way a person would: navigate, click, type and submit forms. Don't call endpoints directly or read
  the database. Type a URL by hand only for the access-control probes below.
- Work slowly and steadily. After each round, update the ledger and the report before you start the next one.

## Identities
- Platform admin (already exists): `qa-platform@test.secretariart.app` / `QaTest!2026`.
- New accounts use `<role>-<n>@test.secretariart.app` (for example `admin-1`, `teacher-3`, `student-12`,
  `multi-1`) with realistic Greek names and phone numbers, and the password `QaTest!2026`.
- Record **every** account, organisation, invite code and membership (with its status) in `qa/reports/ledger.md`.
  Read the ledger first when you start: if it exists, carry on from where the last run stopped and don't
  recreate anything.
- **Every new account must confirm its email before it can sign in** (since email notifications step 9). Wherever a
  round says "register", do all of this before carrying on: Register → the page says "Check your email" (you are
  **not** signed in) → within a few seconds a new `.eml` addressed to that account appears in `qa/reports/mail/`,
  subject "Confirm your email address for SecretariArt" → open its "Confirm my email address" link in the browser →
  type the account's password (`QaTest!2026`) and press **Confirm my email address** → the sign-in page says "Your
  email address is confirmed. Sign in to start." → sign in. Note "confirmed" beside the account in the ledger. Accounts
  made before step 9 are already confirmed. Registering an address that already has an account doesn't make a new
  one or say so: the page reads the same and the address gets an email instead (round 48).
- Account emails (confirmation, password reset, "you already have an account") go **at most once per kind per address
  every 5 minutes**: asking again sooner sends nothing new. That's intended, not a finding.
- **Accounts never confirmed disappear after 14 days** (since 28 Dec, round 58). Every night at 02:00 Athens time
  the QA app removes accounts that were never confirmed, made more than 14 days ago and sent no link in the last 2
  days. So a `student-n` you registered and left unconfirmed in an earlier run may be gone: signing in says "Wrong
  email or password", and registering that address again makes a new account. That's expected, **not a bug**.
  Confirmed accounts are never removed. Check the ledger's "Never-confirmed accounts" section before filing one.
- To switch user, sign out and sign in as the other person. The browser profile is isolated, so it only holds one
  session at a time.

## Rounds (in order; continue with the next one if the ledger shows earlier rounds are done)
1. **Organisations.** Register `admin-1` (and confirm it, as under "Identities") and request an organisation (for example "Thessaloniki Conservatoire").
   Register `admin-2` and request a second one. Sign in as the platform admin: approve the first and reject the
   second. Check that each requester sees the right outcome and that `admin-1` now has the admin pages.
2. **Joining.** As `admin-1`, find the invite code. Register 3 teachers and 5 students, confirming each. Half join by
   entering the code and half through the `/join/{code}` link (the confirmation link keeps where they were going:
   after confirming and signing in they land on the join page). Approve most of them, reject one teacher and one student, and
   leave one pending. Regenerate the invite code: the old code should no longer work and the new one should.
3. **Several roles.** `multi-1` is a teacher in organisation A and a student in organisation B. `multi-2` holds
   two roles in the same organisation. For each of them, check the navigation, Home, Schedule and Payments pages.
4. **Grow the data.** Build up to 4–6 active organisations of different kinds (drama, dance, music, atelier) with
   5–15 members each, some pending and some rejected, plus a few organisation requests still waiting for the
   platform admin.

### Milestone 2: administration (rounds 5–9)
Each organisation admin now has six tabs: **Members · Rules · Classrooms · Courses · Bundles · Enrolments**.
The Members page shows a **Getting started** checklist until every step is done. Work in the organisations you
already have, as each one's own admin, and make the data fit the kind of school (no ballet barres in an atelier).

5. **Rules.** For each active organisation, open Rules: it starts with suggested defaults that aren't saved yet.
   Save realistic rules (teaching days, day start/end, start-time step, shortest/longest session, sessions per
   week, changeover, optional teaching-hours limit and term dates). Probe:
   - day ending before it starts; no days ticked;
   - shortest longer than longest; lengths that aren't a multiple of the step;
   - only one term date; a term ending before it starts.
6. **Classrooms.** Add 3–6 rooms per organisation, with capacity, floor, features, step-free access and notes.
   Edit one and delete one. Probe:
   - a duplicate name (also in a different case);
   - capacity 0, negative or huge;
   - 100+ character names and Greek names;
   - the same room name in two different organisations (this is allowed).
7. **Courses and groups.** Add 4–8 courses per organisation, with length, sessions per week, the features the room
   needs and the teachers who can teach it. Give most of them 1–3 groups (places + a teacher). Check:
   - the **warnings**: no room with the needed features, no teacher, no groups, a group bigger than the largest
     suitable room, and courses that no longer fit after you tighten the Rules (saving the rules names them);
   - a course outside the rules is refused;
   - a group teacher must be one of the course's teachers, and removing a teacher from the course leaves their
     groups with no teacher (the message says so);
   - places can't drop below the number already enrolled;
   - deleting a group or a course says what goes with it.
8. **Bundles.** Make 1–3 bundles per organisation (e.g. "Year 1", "Foundation"), with an empty bundle (refused),
   a duplicate name, and an edit that adds and removes courses.
9. **Enrolments.** Enrol most approved students. Use all three ways:
   - **one course** from the student's page (choosing another group of a course they already take *moves* them);
   - **a whole bundle**, with and without "Keep them in group…": check the message lists courses they already
     take and courses with no free places;
   - **several students at once** from a group on the course page ("Add students": full groups refuse, students
     already taking the course are skipped).

   Remove a few enrolments, from both the student page and the course page. Fill one group exactly to capacity
   and try to add one more. Check the Enrolments search (name, email, Greek).

**Milestone 2 probes** (on top of the general ones below):
- An admin of A opens B's ids under A's own address: `/admin/{A}/classrooms/{roomOfB}/edit`,
  `/admin/{A}/courses/{courseOfB}`, `/admin/{A}/enrolments/students/{studentOfB}`. Expected: "not found",
  nothing changed.
- A teacher, a student, a pending member and a signed-out visitor each open `/admin/{orgId}/rules`,
  `/classrooms`, `/courses`, `/bundles` and `/enrolments`. Expected: access denied, or sign-in for the visitor.
- Pending, rejected and teacher-only people must never be offered for enrolment.
- After every save, the page you land on is the right tab of the right organisation (not an error page), with a
  message naming what changed.
- Delete confirmations name what will go. Cancelling one changes nothing.
- At 390×844 the tab row scrolls sideways with the current tab in view. Tables stack into cards; chips and
  buttons stay usable.

### Milestone 3: schedules by hand (rounds 10–14)
The timetable is **weekly**: each class repeats every week of the organisation's term. New pages:
- the admin's **Schedule** tab (`/admin/{orgId}/schedule`): a week grid, the groups with "x of y a week", an
  **Add a class** form, **Suggest times** and **Needs attention**;
- the personal **Schedule** (`/schedule`) with **My week** (all your classes in every organisation) and, for
  teachers, **Availability**;
- the **bell** in the navigation and `/notifications`.

The rules the editor enforces (check every one):
- **Refused** (nothing saved, the reason is shown):
  - outside the Rules: a day not taught, before the day starts or ending after it ends, not on the start-time
    step;
  - a room without the features the course needs, or smaller than the students already enrolled;
  - a room already booked, including the changeover minutes from Rules;
  - the same group twice at once;
  - a teacher teaching two classes at once, here or at another organisation (but not if the two organisations'
    term dates don't overlap);
  - a student with two classes at once in this organisation.
- **Saved with a note:**
  - no availability posted, or outside the teacher's availability;
  - over the daily teaching-hours limit;
  - room smaller than the group's places;
  - students with a class at another organisation then;
  - more classes than the course's sessions per week;
  - a class whose length no longer matches its course.

10. **Availability.** As each teacher (`teacher-n`, `multi-n`), post weekly availability for every organisation
    they teach at. Check:
    - touching or overlapping times on the same day are joined into one;
    - an end before the start is refused;
    - times outside the organisation's teaching hours are saved with a note;
    - removing a time asks first and says what goes;
    - you can't post for an organisation where you're only a student (the form isn't offered there; a tampered
      organisation id is refused).
11. **Build the timetables.** As each organisation's admin, place every group's weekly classes:
    - use **Suggest times** for some groups and **Use** a suggestion;
    - type the rest into **Add a class**;
    - aim for "x of x a week" for every group, using several rooms and days.

    Record every class in the ledger.
12. **Try to break it.** For each refused case in the list above, try it on purpose and check the message names
    the clash (room, teacher, group or students). For each note, check it's saved and shown under
    **Needs attention** and on the class itself.

    Cross-organisation cases: `multi-1` (teacher in A, student in B) and teachers at two organisations.
    - Put a class for B at a time `multi-1` teaches in A: B's admin sees a note.
    - Try to give two organisations' groups the same teacher at the same time: refused.
    - Then set term dates so the two organisations' terms don't overlap, and check the second case is allowed.
13. **Changes around the timetable.**
    - Move classes (edit page: day, time, room) and remove one; the teacher and students get a notification each
      time (check the bell count, then `/notifications`, which marks them read).
    - Enrol a student in a group whose classes clash with their other classes: refused. Through a bundle, a
      non-clashing group is chosen, or the course is listed as clashing.
    - Give a group a new teacher who's busy at its times: refused.
    - Delete a classroom that's in the timetable: refused.
    - Delete a group or a course with classes: they come off the timetable and people are told.
    - Change a course's length or tighten the Rules: the existing classes are flagged.
14. **Personal calendars.**
    - As students, teachers and `multi-n`, open **My week**. Classes from every organisation appear, coloured by
      organisation (with a key), and clashes are marked in red with words and listed at the top.
    - Check an admin-only account has no Schedule link and `/schedule` sends them Home.
    - At 390×844 the week becomes a list per day.

**Milestone 3 probes:**
- An admin of A opens or posts to `/admin/{A}/schedule/{sessionOfB}/edit` and `/delete`. Expected: "not found",
  nothing changed.
- Teachers, students, pending members and signed-out visitors open `/admin/{orgId}/schedule`. Expected: denied,
  or sign-in for the visitor.
- A suggestion that has become invalid (someone else took the slot meanwhile; use two browser tabs): **Use**
  is refused with the reason, not saved.
- Times at the very edges: a class ending exactly at the day's end (allowed), one starting exactly at the
  changeover boundary (allowed).
- The notifications page shows only your own notifications. Each change produces one notification per person,
  not duplicates.
- Every week grid is readable at 1280×800 (overlapping classes sit side by side) and at 390×844 (list per day).
  Hover titles and the list both say the time, room and any clash.

### Milestone 4: payments (rounds 15–19)
Each course is paid one of two ways, set on the admin's **Payments → Prices** page:
- a **monthly fee**: billed automatically for every enrolled student, each month of the term. Nobody records
  anything;
- **per class attended**: students **check in** to each dated class beforehand (Schedule → **Check in to
  classes**, up to 4 weeks ahead). Check-ins are limited by the group's places (or the room, if smaller), but
  enrolment in such a course isn't. After each month ends, the classes are billed as one charge.

A **bundle** can have its own monthly price, which replaces its courses' prices for students who take the bundle.
Discounts are **named** (Settings & discounts, e.g. "Siblings 25%") or **one-off** (on the student's page, with a
reason). Either applies to everything or to one course or bundle, and several apply one after the other.

**Payments → Settings** has the due day (fees due on that day of their month; per-class charges on that day of the
next month; a charge made after its due day gets a week), reminder days, and the per-class rule **bill students who
check in but don't come**, with a free-cancellation window in hours.

New pages:
- the admin's **Payments** tab (`/admin/{orgId}/payments`): **Books** (totals, charges filtered To pay / Overdue /
  Paid or waived / All, or one line per student), a **student's page** (charges with payments, Record payment,
  Change, Waive, discounts, one-off charges), **Check-ins**, **Prices**, **Settings & discounts**;
- the student's **Payments** page (`/payments`): what they owe in every organisation, overdue in red, history;
- **Check in to classes** (students) and **Who's coming** (teachers) on the personal Schedule, plus a class's
  check-in list, where the teacher or an admin marks anyone who didn't come (after the class has started).

Time: billing runs when the books or a Payments page open, and every hour in the background (which also sends
reminders). You can't move the clock, so per-class charges for this month only show as "so far this month". The
due-day and reminder rules can be checked on charges made today. Term dates matter: months outside an
organisation's term aren't billed, so look at the term dates you set in round 12 first.

15. **Prices and settings.** As each admin, price every course (mix monthly and per class across organisations;
    an atelier is a good per-class case), give at least one bundle a monthly price, set the due day and reminders,
    and turn on billing no-shows (with a window) in one organisation only. Check:
    - a priced course with no amount is refused and what you typed is kept;
    - opening the Books makes this month's fees for every enrolled student, with the right amount and due date;
    - changing a price updates this month's unpaid fees (the message says how many) but not paid ones;
    - a bundle price replaces its courses' fees for bundle students, and clearing it brings them back.
16. **Discounts.** Create named discounts; give students a named one, a one-off one on one course, and both on the
    same student. Check the amounts (25% then 10% is 32.5% off), the note on each charge, and that removing a
    discount updates this month's unpaid fee.
17. **The desk.** As admins, record payments: full, part (twice to settle), by each method, with a reference.
    Check:
    - paying more than is owed, or a future date, is refused;
    - a payment can be removed and the charge is owed again;
    - waiving needs a reason, which the student sees;
    - changing a charge's amount can't go below what's paid;
    - a one-off charge (e.g. registration fee) reaches the student.

    Each action notifies the student (bell). Students see it on `/payments`, overdue in red with words.
18. **Checking in.** As students of per-class courses:
    - check in to several classes and cancel some, on both sides of the free-cancellation window (in the
      organisation that bills no-shows the message says it will still be billed);
    - fill a class to its places: the next student sees "Full" and is refused;
    - check the "so far this month" line on `/payments`.

    As the teacher (Who's coming) and the admin (Check-ins), open a class that has started and mark someone as
    not there, then back. A class that hasn't started yet can't be marked.
19. **Cross-checks.** `multi-n` students with charges in two organisations see both on `/payments`, each with its
    own totals. A student who leaves a course keeps the charges already made. A per-class group can take more
    students than its places, and the course page says "places per class".

**Milestone 4 probes:**
- An admin of A opens `/admin/{A}/payments/students/{studentOfB}` and posts a payment to a charge of B: "not
  found", nothing changed.
- Students, teachers and pending members open `/admin/{orgId}/payments`: denied. An admin-only account opening
  `/payments` is sent Home.
- A student checks in to a class of a course they're not enrolled in, or to a date that isn't a class day
  (tampered form): refused.
- Amounts: 0, negative, 0.001, 100000.01, commas ("12,50") and Greek input in money fields.
- Double-submitting Record payment doesn't record it twice past the balance.
- Every new page at 390×844: the record-payment and change forms open in place and are usable.

### Milestone 5: automatic timetable generation (rounds 20–23)
Also new since milestone 4: a **redesign** (new header and logo, admin sections in a sidebar, new Home, Members and
Rules pages) and **rate limits** (the QA app runs with them raised, so they won't get in your way).

The admin's Schedule tab has **Generate a timetable** (`/admin/{orgId}/schedule/generate`):
- **Fill the gaps** keeps every class already in the timetable and places only what each group is missing;
- **Start over** plans the whole week again.

The generator (Google OR-Tools) makes a **draft** (`/admin/{orgId}/schedule/draft`): the week grid with new classes
marked "New:", what it couldn't place and why, and notes on new classes. Nothing changes until the admin chooses
**Use this timetable** (or "Add these N classes") or **Discard**. Using it checks the draft again against the timetable as
it is then. A draft that no longer fits is refused. One notification per person lists their classes.

What it must always keep to (the editor's refusals): the Rules (days, hours, start-time step), room features and size
(for enrolled students), the room changeover time, and no teacher, group or student in two places at once (also a
teacher teaching at another organisation in overlapping terms). What it should avoid when it can (the editor's notes),
most important first: times outside a teacher's availability, the daily teaching-hours limit, a room smaller than the
group's places, a group twice on one day, starts that aren't on the hour, students with a class at another organisation
then, and an uneven week. A lower one gives way to a higher one.

Also changed: removing or moving a class (by hand, by deleting its group or course, or by a "Start over" draft) now
cancels **upcoming check-ins** to it and tells each student. Past check-ins stay and are still billed. Unenrolling a
student, or moving them to another group, cancels their upcoming check-ins in the old group.

20. **Fill the gaps.** In an organisation with some groups short of classes (add a group or a course if none is), generate
    with Fill the gaps. Check:
    - kept classes don't move, and only the missing ones are added;
    - every new class keeps every rule above: open each one's details on the Schedule tab after using the draft, and
      try to add the same class by hand somewhere it clashes;
    - a group's classes land on different days when possible, inside teachers' availability when posted;
    - what couldn't be placed is listed with a reason that makes sense (e.g. a course needing a feature no room has);
    - using it adds the classes, and the teachers and students get one notification each.
21. **Start over.** In another organisation, generate with Start over, look at the draft, then:
    - discard it: the timetable is unchanged;
    - generate again and use it: the old classes are replaced, people are told, and the Schedule tab shows no clashes
      (notes are fine);
    - in an organisation with per-class courses and upcoming check-ins, check the students get the cancellation
      notification and their check-ins are gone from "Check in to classes", while last month's still show on Payments.
22. **Stale drafts and edges.**
    - Generate a draft, then (in another tab, or before using it) add a class by hand where the draft puts one, or delete
      a classroom or group the draft uses: using the draft is refused with the reason.
    - An organisation with no classrooms, or no groups: generating says what's missing.
    - Fill the gaps when every group is complete: says so.
    - Double-click Generate: one draft, not two; generating again replaces the draft.
    - Cross-organisation: a teacher (`multi-n` or one teaching at two organisations) is never given a time they teach
      elsewhere in overlapping terms.
23. **The redesign.** Walk the new Home (with and without organisations, as an admin, a teacher and a student), the
    organisation switcher on admin pages, the sidebar (and its scrolling row on a phone), Members (invite bar, copy
    link, role filters, search, turned down recently) and Rules (day toggles, the "In short" summary). Check
    the logo and the browser-tab icon at desktop and phone width.

**Milestone 5 probes:**
- An admin of A opens or posts to `/admin/{B}/schedule/generate`, `/draft`, `/draft/use`, `/draft/discard`: denied.
- Teachers and students open the generate and draft pages: denied.
- Generating with a large organisation (many groups) finishes within about 20 seconds and says how long it took.
- Every draft page at 390×844.

### Milestone 6: polish (rounds 24–27)
New: **My account** (account menu → My account, `/account/profile`) to change your name, phone and password; **Forgot your
password?** on the sign-in page. The QA app doesn't send email: each message is saved as an `.eml` text file in
`qa/reports/mail/` (newest last by name). Read it with the Read tool to get the reset link (or, since step 9, a
confirmation link). Those mail files (the `.eml`
and the `.html` beside it, see "Future milestones") are the only files you may read outside the browser. Also new: security headers (a Content Security Policy), accessibility fixes, emails that wrap at "@"
and "." on narrow screens, and a refused draft that names the deleted group.

24. **My account.** As an existing teacher and a student:
    - change first name, last name and phone: the menu greets the new name at once; Members and rosters (as their admin)
      show the new details; invalid phone, empty names and a 101-character name are refused with clear messages;
    - change the password: a wrong current password, a short new one and a mismatched confirmation are refused; then
      change it for real, sign out and in with the new one; the old one fails ("other devices are signed out" can't
      be tested with one browser profile: skip it).
    Put every changed password and name in the ledger (Accounts table).
25. **Forgot password.** For a QA account:
    - ask for a link from the sign-in page; the confirmation page reads the same for an unknown email (and no `.eml` file
      appears for it). Since step 9 the email is sent a moment after the page answers: wait a few seconds for it;
    - open the link from the newest `.eml` file: set a new password, then sign in with it;
    - asking again for the same address within 5 minutes sends no second email (see "Identities"); the first link
      still works;
    - the same link a second time: refused, with a way to ask for a new one;
    - an edited link (change a few characters of `code=`) is refused; an expired one can't be tested (2 hours);
    - lock an account with 5 wrong passwords, then reset its password: it can sign in straight away;
    - asking many times in a row from the forgot page eventually says "too many requests" only with `-RealRateLimits`
      (skip otherwise).
26. **Accessibility and phone width.** Keyboard only (Tab, Shift+Tab, Enter, Space) through: sign-in, Home, the account
    menu, Members (approve), Schedule (add a class), Payments (record a payment) and My account. Every control can be
    reached, the focused one is visibly outlined, and nothing traps focus. On the Schedule week grid, Tab reaches the grid
    and the arrow keys scroll it on a phone. At 390×844, check that long emails in Members, the platform queue and
    Enrolments wrap at "@" or "." rather than mid-word.
27. **Retest G1.** Generate a Fill the gaps draft that places a class for a group, delete that group in another tab, then
    use the draft: the refusal names it ("<Course> (group X) has been deleted since").

**Milestone 6 probes:**
- As the admin of A, use the browser's developer tools only if you have them; otherwise skip: posting a form on
  `/admin/{A}/members` with an extra field `organizationId={B}` must not touch B (this was a real bug, fixed). If you can't
  add fields to a form, note it as not tested.
- `/account/profile` signed out: goes to sign-in. `/account/reset-password` without a link: goes to Forgot password.
- No page shows a browser console error about a Content Security Policy (`browser_console_messages`), especially pages
  with scripts: Rules, Members (copy link), Payments, Schedule, Generate.

### Milestone 7: the move to Blazor, first part (rounds 28–31)
The site's pages are being rebuilt in Blazor, a few at a time. **Nothing should look or behave differently**; that is
what these rounds check. Already moved: the error and "no access" pages; sign in, register, forgot and reset password,
sign out; Home; Notifications; Payments (a student's); My account; Join (`/join`, `/join/{code}`); Register an
organisation; the three Platform pages. Everything under Schedule and `/admin/...` is still the old version, so the site
is half old, half new: moving between the two is part of the test.

Two differences are intended: forms now show their messages after you press the button (no messages while typing),
and links swap the page in place (the address changes a moment before the content).

28. **Signed-out pages.** Sign in: wrong password ("Wrong email or password."), 5 wrong tries lock the account ("Too
    many failed attempts"), "Keep me signed in". Register: every field empty, a bad phone, a short password, mismatched
    passwords, an email already used (since step 9: **no** error and no "Sign in instead"; the page says "Check your
    email" exactly as for a new address, and that address gets "You already have a SecretariArt account"; round 48).
    Forgot and reset password as in round 25, quickly. A `/join/{code}` link while signed out → register → "Check your
    email" → the confirmation link from the `.eml` → enter the password and confirm → sign in → you land on the join
    page for that code. Error pages:
    a made-up address while signed out and signed in, and another organisation's admin page (no access).
29. **Personal pages.** Home as a new account, once confirmed (the welcome), an admin with join requests waiting (approve one from
    "Needs your attention": the message shows on Home), a teacher, a student, and `multi-1`. Notifications: the bell
    shows the count on other pages and none on Notifications itself. Payments as two students with charges (overdue
    in red, due soon, paid). My account: change details (the menu shows the new name), then a password change refused
    by a wrong current password, and one refused by a mismatched confirmation (your details stay as they were).
30. **Joining and requests.** `/join` with an empty form, a bad code, a lower-case code, a regenerated (old) code, and
    an organisation you're already in. Register an organisation with each field missing, then for real. As the
    platform admin: approve one request and reject one (without a reason first: refused). "All organisations" with
    each status filter, and `?status=nonsense` in the address.
31. **The mixed site.** Go back and forth between new pages (Home, Notifications, Payments, My account) and old ones
    (Schedule, Administration, Members): the navigation, the active link, the bell, the account menu and the phone menu
    (390×844) must look and work the same on both. The organisation switcher shows only on admin pages. Actions on old
    pages whose message shows on a new page, and the other way round. Browser back and forward across both kinds.
    `browser_console_messages` on every new page: no errors.

**Milestone 7 probes:**
- After a refused form (sign in, register, My account password), view the page source if you can
  (`browser_evaluate` with `document.documentElement.outerHTML`): no password you typed may appear in it.
- Double-click a submit button; refresh after a post; the back button after signing out.
- `/account/login?returnUrl=https://example.com`: after signing in you stay on the site.
- `/account/profile/password` (an old address): goes to My account.

### Milestone 7: the move to Blazor, second part (rounds 32–36)
**Every page is the new version now:** all of Administration (Members, Enrolments, Rules, Classrooms, Courses and groups,
Bundles, Schedule with Generate and drafts, Payments with the books, check-ins, prices, settings and a student's page)
and My schedule (all four tabs and a teacher's class list). As before, **nothing should look or behave differently**
from the old pages you tested in rounds 5–27. Run the earlier rounds' main paths again, quickly, on the new pages.

Intended differences:
- Links swap the page in place again everywhere (no white flash; the address changes a moment before the content).
  After a link, keyboard focus is on the new page's heading, so the next Tab goes into the page.
- Some refused forms now keep what you typed and show the reason next to the form instead of at the top: a named
  discount on Payment settings, a one-off charge and a student discount on a student's page.
- Payment forms on each charge (Record payment, Change, Waive) come back to that charge on the student's page.

32. **People.** Members: the invite code (copy the link, regenerate it), filter by role and by name (accents and capitals
    ignored), approve and reject (without a reason: refused) a pending member. Enrolments: search, a
    student's page, enrol in a course, in a whole bundle, change group, unenrol, a clash warning.
33. **Set-up.** Rules (the "In short" summary follows the form; untick every day: refused, the rest kept). Classrooms
    add, edit (untick every feature), delete. Courses: add, edit, delete one with groups; a group's page: add students
    (the name filter), change teacher. Bundles: add, edit, delete.
34. **Schedule.** Filters (they go into the address), add a class that clashes (refused) and one with a warning (saved
    with a note), "Suggest times" and Use, a class's page: move it, remove it. Generate "Fill the gaps", look at the
    draft, discard it (or use it, and note it in the ledger).
35. **Payments (admin).** Books: each filter, the search, the Students view; record a payment refused ("12,50,0", more
    than is owed) and one for real. A student's page: change a charge, waive one (empty reason first), remove a payment,
    give a named and a one-off discount ("1.250": refused as unclear, then a real one), remove it, a one-off charge with
    fields missing, then for real. Prices with a decimal comma, "No price yet" switching the box off, a refused amount
    named with its course. Settings: day 31 refused, the cancellation hours showing only with "Bill no-shows", add and
    delete a named discount. Check-ins and a class's list: mark someone as not there after the class.
36. **My schedule and moving around.** As a teacher (`multi-1` or `teacher-*`): My week, Availability (add, remove; a
    time outside the teaching hours gives a note), Who's coming and a class's list. As a student with per-class courses:
    Check in to classes, check in, cancel (the confirmation names the billing rule). Then move around the whole site
    with links, the browser's back and forward buttons, refresh, and the phone menu (390×844): the right page, the
    current link marked, the bell, messages shown once (never again after back or refresh), the admin sidebar row on a
    phone scrolled to the current section. `browser_console_messages` on every page: no errors.

**Milestone 7 (second part) probes:**
- Change ids in addresses on every admin page and on My schedule's class lists (another organisation's group, class,
  charge, student, check-in): "not found" or "no access", never someone else's data.
- Post a form, then use back and press it again; double-click Save buttons.
- Keyboard only on two admin pages and on My schedule: Tab order, the skip link (it skips the admin sidebar too), the
  focus after following a link.

**Milestone 7 probes: the payment form toggles** (now run in the browser; wait a few seconds after the page opens):
- **Prices:** for one course, switch between "No price yet" (the price box goes off), "Per class attended" ("a class")
  and "Monthly" ("a month"). A price typed before "No price yet" comes back when you switch away from it.
- **Settings & discounts:** untick and tick "Bill students who check in but don't come": the cancellation hours hide and
  show. Ticked, save hours "1.5", then "99": refused, the message under the hours, the box and the hours as you typed
  them. Unticked with "99": refused, and the hours show with their message even though the box is unticked.
- **A student's page, Give discount:** "One-off…" shows % and Reason, any other choice hides them. Give a one-off with
  "1.250": refused, still on "One-off…" with both fields and what you typed. Press Give discount with nothing chosen:
  the message is under the choice.
- **Unsaved changes, then the same tab:** change a toggle on each of the three pages without saving, then follow that
  page's own tab (or another page's and back). The page must show what is saved, not your unsaved change.
- `browser_console_messages` on the three pages: no errors.

**Milestone 7 probes: field errors and focus** (B14; run in the final QA run). After a refused save, every field with
a problem must be marked invalid **and** name its message, and the cursor must land in the first such field. To check
a field, use `browser_evaluate` on it: `aria-invalid` is `"true"`, and the first id in `aria-describedby` is an
element on the page holding the message you see (a hint, if any, comes second). Fields without a problem may name an
empty element: that's intended.
- **B14 retest:** Payment settings, "Fees are due on day" 31 → Save. The field is invalid, names
  "Choose a day from 1 to 28…" first and its help text second, and has focus. Then a one-off charge with "What for"
  empty on a student's page, and Add a classroom with no name: the same.
- **Several messages on one field:** Register with password "abc": all the password rules show under the field, as one
  message the field names. A typed amount that can't be read ("1.250" as a one-off charge's amount, or a discount's
  %): the message is under that field and linked to it, not in an alert above the form.
- **Groups of boxes:** Rules with every day unticked, a bundle with no course ticked, Join without choosing Student or
  Teacher: each box (or radio) is invalid and names the group's message.
- **The islands** (wait a few seconds after the page opens): Rules (Day ends before Day starts), Settings (hours "99"),
  a student's discount (Give discount with nothing chosen), and Schedule's Add a class with no room. Same checks, and
  still true once the island has started: re-check with `browser_evaluate` after about 5 seconds.
- **Focus:** after each refused save above, `document.activeElement` is the first invalid field, including on the
  student's page where the form posts to its own part of the page (`#add-charge`). It stays there after the island
  starts. But if you click or Tab elsewhere straight away, focus must **not** jump back to the field. A page with no
  problem (a save that worked, or a link followed) still puts focus on the heading, as before.
- **A broken address:** open any admin page with `#%` at the end, then follow a link: the page works, messages move and
  focus goes to the heading; no console error.
- **Unsaved changes, then the same tab** (as for the payment toggles above), on Members (a role filter, a search),
  a group's Add students (tick names), and Schedule's Add a class (choose a day): the page shows the saved state again.

### Milestone 7: the final run (round 37, then the retests)
Nothing new to look at: this run checks the **islands** together, from every side, before milestone 7 closes. An
island is a part of a page that reacts while you choose or type, with no Save. Each one comes with the page, then
"comes alive" a few seconds later; **wait about 5 seconds** after a page opens before testing one. The islands:
- **Add a class** and a class's **Move it** (Schedule): the verdict beside the fields ("It fits", "Can go here, with a
  note", "Can't go here"). This one runs on the server.
- **Rules:** "In short" and the day bar follow the form.
- **Members:** the role buttons, the search, and **Copy invite link**. The role buttons and the search aren't on the
  page until the island has started: they appear a moment after the table.
- A group's **Add students** (on a course's page): the name filter, which also appears only once the island has
  started. Enter in it does nothing (it must not add anyone).
- The payment toggles on **Prices**, **Settings & discounts** and a student's **Give discount**.

37. **The islands, from every side.** As the admin of one organisation (note which in the ledger):
    - **Field errors, as a screen reader hears them.** Run the "field errors and focus" probes above; don't repeat them
      here. For each field you check there, also write in the report the sentence a screen reader would say on reaching
      it: the field's label, "invalid", then the text of each element its `aria-describedby` names, in that order (read
      them with `browser_evaluate`). Expected: label, "invalid", the reason, then the hint if there is one. A field
      with no problem says neither "invalid" nor a message.
    - **Unsaved changes, then the same tab.** The probes above cover the payment pages, Members, Add students and Add a
      class. Add **Rules**: untick a day and change "Day ends" without saving, and check "In short" follows; then
      follow Rules in the sidebar again. Expected: the saved rules and their summary, not your change. Then do all four
      (Rules, Members, Add students, Add a class) once more by going to another section first and following a link
      back. `browser_console_messages`: no errors.
    - **Controls that appear once the island starts.** On Members, reload and watch: the table first, then the role
      buttons and the search a moment later; no console error. On a group's Add students, type part of a name in the
      filter and press **Enter**: nothing is posted, no one is added, and the ticks stay. Then add one student for real
      (note it in the ledger) and remove them again.
    - **The navigation on error pages.** Signed in as `multi-1`, then as an admin, open a made-up address
      and `/error/404`. Expected: the friendly "We couldn't find that page", and the same navigation as on Home: every
      section that person has (Schedule and Payments for `multi-1`, Administration for the admin) and the bell with its
      count. Signed out: the same page with the signed-out navigation.
    - **JavaScript off: Rules, Members and Add students.** Only if your browser tools can turn JavaScript off; if they
      can't, write "not tested: JavaScript can't be turned off in this browser" in the report and go on. With it off:
      - **Rules:** every field and "In short" show the saved rules. Changing a field doesn't change the summary (that
        needs the script; expected). Save with every day unticked: refused, the message under the days, the rest as you
        typed it. Then save a real change and put it back.
      - **Members:** the whole People table shows, with no role buttons and no search box (expected: they need the
        script, so they aren't shown rather than shown and dead). "Copy invite link" is greyed out, and the invite code
        is there to read. Approve and Reject a pending member still work. Don't press "Make a new invite code": its
        "Are you sure?" is a script, so with JavaScript off the code would change at once. If it happens, record the
        new code in the ledger.
      - **Add students:** every name shows, with no filter box (expected). Ticking a name and adding still works; note
        it in the ledger and remove them again.
    - **The live check after rights are lost:** now possible (a school can have several admins, and an admin can be
      removed). It's tested in round 43 ("Rights lost while a page is open"); don't repeat it here.

**Retests in the final run** (before round 37; mark each one fixed or still open in the report):
- **B14** (field errors not linked to their fields): the "B14 retest" probe above.
- **G6** (one-hour classes on the week grid cut off the teacher's name). The short blocks now read "first name · room"
  instead of "room · teacher". At 1280×800, on a Schedule tab and a generated draft with one-hour classes (Larissa and
  Volos had them), check you can read who teaches each one-hour class without hovering, and that the hover title
  still names the teacher (after the room; a clash or note follows it).
- **G8, confirm** (Start over took 20 s in the large organisation): as `admin-8` (Kalamata), Generate → Start over, twice.
  Expected: a few seconds (2.8 s at the retest), not 20.
- **G9, confirm** (Kalamata's Start over piled the week onto Monday and Tuesday): on the same drafts, count classes per
  day. Expected: spread across the week, with no day far above the others. **Discard** both drafts.
- **Also look at** (noticed on 1 Dec, never filed): whether a student's "Check in" buttons say which class and date to a
  screen reader; whether the Books search finds a payer by email; and the space before "·" in the Schedule tab's
  summary. File each one that's still so.

### Milestone 8: plain messages (round 38; done, `qa/reports/2026-12-03-run.md`)
When the app refuses a save, the reason now shows where the fix is. A refusal that one field can fix shows **under that
field only** (no alert at the top), the field is marked invalid, and the cursor lands in it. A refusal about the whole
form (a clash in the timetable) shows in a red alert above the fields, and the cursor lands on the alert. These are
refusals the server makes after reading the data (a name already in use, a rule the school set), not the checks for
empty or malformed fields that the "field errors and focus" probes already cover.

To check a field, use `browser_evaluate` as in those probes: `aria-invalid` is `"true"`, the first id in
`aria-describedby` holds the message you see, and `document.activeElement` is the field. "No alert" means no visible
`.form-alert` and no other red box above the form. Everything in this round should be refused: nothing is saved.

38. **Refusals under their field, or in the alert.** As the admin of one organisation (note which in the ledger):
    - **Classrooms:** Add a classroom with the name of one that exists (try it in different capitals too). Expected:
      "There's already a classroom called …" under Name, cursor in Name, no alert, what you typed kept.
    - **Courses:** Add a course with an existing course's name: under Name. Then a new name with a session length the
      Rules don't allow (longer than the longest session, or not a multiple of the start-time step): under "Session
      length (minutes)". Then more sessions per week than the Rules allow: under "Sessions per week".
    - **Groups:** on a course's page, edit a group with students and set Places below the number enrolled: under Places.
      Rename a group to another group's name in the same course: under "Group name".
    - **The group teacher clash:** find two groups (any courses) whose classes meet at the same time with different
      teachers. Edit one and choose the other's teacher. Expected: "That teacher already teaches …, when this group
      meets" under **Teacher**, cursor there, no alert, and the group keeps its old teacher.
    - **Bundles:** Add a bundle with an existing bundle's name: under Name.
    - **Rules:** set "Classes start on" every 30 minutes and the shortest session to 45: "Session lengths must be
      multiples of the 30-minute step" under the shortest session. Then a longest session longer than the teaching day
      (for example a day of 09:00–11:00 and a longest session of 180): under the longest session. Each time, no alert,
      and the island's "In short" still shows (wait about 5 seconds, then check the field is still invalid with the cursor
      in it). Leave the Rules as they were.
    - **Add a class, a clash** (Schedule): put a class in a room already in use at that day and time. Expected: "Can't
      go here" in the red alert above the fields, the cursor on the alert (`document.activeElement` is the
      `.form-alert`), no field marked invalid, and your choices kept. The same for **Move it** on an existing class.
      Nothing in the timetable changes.
    - **Availability** (as a teacher, `multi-1` or `teacher-*`, on My schedule → Availability): add a time with To
      before From (for example 12:00 to 09:00). Expected: back on the Availability tab at that organisation's form,
      "The end time must be after the start time." under **To**, the cursor in To, the day and both times as you typed
      them, and no message at the top of the page. Reload: the message is gone (it shows once). If the teacher is in two
      organisations, the message shows only under the form you used.
    - **Prices** (Payments → Prices): in one save, give one course "-5", another "12,50,0" and a bundle "0". Expected:
      each message under its own box ("A price can't be negative.", "… isn't an amount …", "Enter a price above €0, or
      leave it empty …"), each box invalid, the cursor in the first, every price as typed, no alert. Then one price of
      200000: "The most a price can be is €100,000.00." under that box.
    - **Settings → Discounts:** Add discount with the name of one that exists (try other capitals): under Name. Then a
      new name with 0, then 150: "Enter a percentage between 1 and 100." under %.
    - **A student's page** (Payments → a student):
      - Add a one-off charge with amount 0, then 200000: under "Amount (€)", the "What for" text kept, no alert.
      - Give discount, "One-off…": % of 0 gives "Enter a percentage between 1 and 100." under %; a good % and only
        spaces as the reason gives "Enter the reason for this discount." under Reason. Then give a named discount the
        student already has on the same course: "… already has …" in the red alert above the fields (the cursor on it),
        no field invalid.
    - **The charge cards**, first on a student's page, then on **Books** with a filter on (Overdue, say) and a search.
      The browser stops empty fields here, so to send one, first remove `required` with `browser_evaluate`. Each time,
      expected: the page comes back with that charge's form **open**, the message under the field, what you typed
      kept, the cursor in the field, nothing at the top of the page. Other charges' forms stay closed and clean. On
      Books, the filter and search are still on.
      - **Record payment:** an amount more than the balance ("That's more than the … still owed …", under Amount);
        "abc" as the amount; an empty date (under the date).
      - **Change:** an amount below what's been paid, or 0 (under Amount); 200000 (its own message, "between €0.01 and
        €100,000.00"); an empty due date (under Due on).
      - **Waive:** a reason of only spaces: "Say why it's waived: the student sees it." under Reason.
      - Reload after each: the message is gone and the form is closed (it shows once).
    - **Request an organisation** (as any user): the name of an organisation that exists, then of a request still
      waiting (send one first, or use one from the ledger). Expected both times: "An organisation with this name already
      exists or is waiting for approval." under Name, no alert. (A waiting request holds its name on purpose.)
    - **Join** (`/join`): a code that matches nothing ("NOPE99"): "That invite code doesn't match any organisation …"
      under the code. Then a good code for an organisation you're already in, same role: in the alert, no field invalid.
    - **Reject with an empty reason:** as an admin, reject a pending member (as the platform admin, a pending
      organisation request) with an empty reason, then with only spaces. Expected: under Reason, nobody is rejected.
      (Use a pending member you made for this, and note it in the ledger.)
    - **A return address that leaves the site:** on Books, with `browser_evaluate`, set a Record payment form's hidden
      `ReturnUrl` to `"/\t/example.com"` (a real tab), then `"//example.com"`, then `"/\\example.com"`, and submit a
      refused payment. Then, signed out, open `/account/login?returnUrl=%2F%09%2Fexample.com` and sign in. Expected
      every time: you stay on the site (the student's page, or Home), never at example.com.
    - **Our own wording** (the last step of the milestone). The app's messages are now ours, not .NET's or Identity's.
      A ".NET phrase" is any of: "The field …", "The value '…' is not valid for …", "must be a string with a …
      length", "is not a valid e-mail address", "Passwords must have …", "uppercase ('A'-'Z')", "non alphanumeric",
      "Invalid token", "Incorrect password", or a field's code name (`CurrentPassword`, `Capacity`, `Input.…`).
      Finding any of them is a finding, with the page and what you typed.
      - **Register** (signed out, a new `student-*` address; don't finish creating the account unless the ledger needs
        it, and if you do, confirm it as under "Identities"): try each password below, with the confirmation the same. Expected each time: **one** sentence under
        Password listing only what's missing, beginning "Your password needs", the cursor in Password, nothing in an
        alert. The hint under the field says the same rules in advance.
        - `abc`: at least 8 characters, a capital Latin letter (A–Z) and a number.
        - `abcdefgh`: a capital Latin letter (A–Z) and a number.
        - `Abcdefgh`: a number only.
        - 8 spaces: "Choose a password." only (one message, not a list of rules as well).
        - a Greek password such as `Αθήνα2026`: the message must say **Latin** ("a capital Latin letter (A–Z)" or
          "a small Latin letter (a–z)"), since Greek letters don't count. A Greek password with Latin letters too
          (`Αθήνα2026Ab`) must be accepted.
        - Also: an email already in use gives "There's already an account with this email." under Email (kept on
          purpose).
      - **Reset password** (Forgot password, then the link from the newest `.eml` in `qa/reports/mail/`): a weak new
        password gives the same one-sentence wording under the password. Then open a link you've already used (or set a
        password with it twice): "This reset link has expired or has already been used. Ask for a new one." in the alert
        above the form, the cursor on the alert, no field invalid. Note the accounts whose passwords you changed.
      - **My account** (`/account/profile`, Change password): a wrong current password gives "That isn't your current
        password." under **Current password**, the cursor there. A weak new password with the right current one: the
        "Your password needs …" sentence under **New password**. My account now shares sign-in's rate limit (posts
        only). The QA app raises the limits by default, so a few quick wrong tries won't reach it: only check the
        "Too many attempts" page if the app was started with `-RealRateLimits`, and say which in the report. Don't lock
        an account you need later; if you do, reset its password.
      - **Sign in:** a wrong password for a real account, then an email that has no account. Expected: the **same**
        alert both times ("Wrong email or password."), above the fields, with the cursor on it
        (`document.activeElement` is the `.form-alert`). Five wrong passwords give the distinct lockout message instead
        (kept on purpose); only do that on an account you can reset.
      - **Prices** (Payments → Prices), only if you can: with `browser_evaluate`, add an option with the value
        `Nonsense` to one course's "How … is paid" select, choose it, and save. Expected: "Choose how it's paid." under
        that row's select (marked invalid), the course's saved price and way of paying unchanged, no error page. If the
        select can't be changed that way, say so and skip it.
      - **A sweep:** open every form you've met in this round (and Register, Sign in, Forgot and Reset password, My
        account's two forms, Request an organisation, Join), submit it **empty**, and check that no .NET phrase shows.
        Where the browser stops an empty field, remove `required` with `browser_evaluate` first. On number fields, also
        try letters or `1.5` (remove `type="number"` first): "Enter a whole number." or "Enter a number." under the
        field, one message only.
    - **The cursor stays put:** after any refusal above, click or Tab elsewhere straight away: focus must not jump back.
    - **No vanished refusal:** on every page above, a refused save always says why somewhere you can see. A page that
      reloads with nothing changed and no message is a finding (with what you typed).
    - `browser_console_messages` on each page: no errors.

### B6: removing a member (rounds 39–43)
People leave, and the office can now take them off. On Members, each row of the People table has **Remove…** and, for an
approved teacher or student who isn't an admin, **Make admin…**. Both open a page that asks first; nothing changes until
you press the button. A school can now have **several admins**, but never fewer than one.

What a removal does, by role:
- **Student:** their places in groups end, upcoming check-ins are cancelled (not billed), their discounts at this school
  go, and no new monthly fee is made. Every charge stays. Classes they attended this month in a per-class course are
  billed at once, not on the 1st.
- **Teacher:** they come off every group they teach (the classes stay on the timetable, with "no teacher yet"), off the
  courses' teacher lists, and their availability at this school is deleted.
- **Admin:** they lose the admin pages at once (on their next click; no sign-out needed).

The membership is never deleted: it shows as **Removed** on Members (who, which role, when, by whom). The person gets
**one** bell notification and **one** email, naming only that school. The QA app saves emails as `.eml` files in
`qa/reports/mail/` (newest last by name): read the newest with the Read tool, as in round 25. The removal email is
queued and sent by a background job once a minute, so its file appears **up to about a minute after** the removal
(the bell is there at once): wait for it, and list the folder before and after, rather than take the newest file
straight away. They can come back with
the invite code, as a new request.

Use `admin-1`'s organisation (A) unless the ledger says otherwise, and `multi-1` (teacher in A, student in B). Where a
step needs someone new, register the next free `teacher-n` / `student-n` from the ledger, confirm it, join A with the
code and approve them, as in round 2. Note every user's id when you see it in a Remove link's address: the probes need them.

39. **Removing students and teachers.** As `admin-1`:
    - **A student, one role.** Choose one with places in two groups, a discount, money owed and (if A has per-class
      courses) an upcoming check-in plus one class attended earlier this month. Members → their row → **Remove…**. The
      page: heading "Remove {name}", the Student tick already ticked, and under it the lines that apply ("2 places in
      groups end.", "1 upcoming check-in is cancelled, and they're told.", "1 discount goes.", "No new monthly fees are
      made for them.", "€… still owed stays in the books, and on their own payments page." or "They owe nothing here.").
      Check each line against what you know from the ledger. Press **Cancel** first: nothing changed. Then **Remove**.
      Expected: back on Members with "{name} is no longer a student here." and a link "Their payments (€… owed)" that
      opens their payments page. On that page every old charge is still there, and, for the per-class course, a charge
      for the classes they attended this month (and not for the cancelled check-in). Takes says "No longer a student
      here", with **no** Change enrolments link and **no** Discounts section; **Add a one-off charge** is still there.
      Add one (e.g. "Costume repair", €15): it saves, and as the student the bell reads "{A} (you left on {d MMM}): new
      charge: Costume repair, €15.00, due on …". Enrolments and the groups' rosters no longer list them; the discount
      is gone.
    - **A teacher.** Choose one who teaches 2–3 groups (in two courses if possible) and has posted availability. The
      page lists "They come off the teacher list of N courses.", "N periods of availability … are deleted." and "N
      groups need a new teacher; their classes stay on the timetable:" with each group and its classes a week. Remove.
      Expected: "{name} is no longer a teacher here. N groups have no teacher now: choose one on the course page.", and
      one link per course ("{Course} (group X): choose a teacher", or "{Course}: choose a teacher for 2 groups"). Follow
      a link: the course page, the group with no teacher, and the teacher gone from the course's teachers. On Schedule,
      the group's classes are still there, with the note "Group X has no teacher yet.". Give one group a new teacher.
    - **Several roles, some of them.** `multi-2` (two roles in one organisation): open Remove…: both roles ticked.
      Untick both and press Remove: refused, "Tick the roles to remove." under the ticks, each tick marked invalid
      (`aria-invalid="true"`, its `aria-describedby` starting with `roles-error`), the cursor in the first tick, nothing
      removed. Then tick one role only and Remove: only that role goes, and `multi-2` stays in the People table with
      the other one.
    - **`multi-1` across schools.** Remove `multi-1` as a teacher at A. As B's admin: Members, Enrolments and Payments
      at B show nothing changed. As `multi-1`: still a student at B, B's classes still on My week, and any clash
      between A's teaching and B's classes gone from My week.
    - **The Removed list.** Members → **Removed** (folded; open it): "N removals · they can ask to join again with the
      invite code", one row per role removed: name, role badge, email, "Removed 8 Dec 2026, 10:15 by you". The People
      table no longer shows anyone removed from all their roles. The list shows who is removed *now*, not a history:
      someone who asks again leaves it, and a second removal replaces the first's line (by design; not a finding).
40. **The removed person's side.** Sign in as each person removed in round 39:
    - **The bell:** one new notification, for example "{A}: you're no longer a teacher there. You no longer teach
      {Course} (group X) and {Course} (group Y)." For the student: "…you're no longer a student there. Your upcoming
      check-in was cancelled: you won't be billed for it. What you still owe there is on My payments" (the last
      sentence only if they owe; the notification then opens `/payments`). No other school is named, and there's one
      notification per removal, not one per group or check-in.
    - **The email:** after up to a minute, the newest `.eml` in `qa/reports/mail/` is addressed to them, subject "You're no longer a
      {role} at {A}", "Hello {first name}," and the same sentences, plus a link to `/payments` if they owe. Exactly one
      new `.eml` (with its `.html`) per removal. Nothing about B in `multi-1`'s.
    - **Access, at once:** Home no longer lists A under "Your organisations", and doesn't show it under "Your
      requests" as waiting. My week shows none of A's classes. The student: Check in to classes offers none of A's
      classes; Payments still shows what they owe A. The teacher: Availability no longer offers A; Who's coming lists
      none of A's classes. Typing `/admin/{A}/members` gives "You don't have access to this page".
    - Someone removed from their only school with nothing owed: Home shows the welcome cards ("Join with a code",
      "Register one"); with money owed somewhere, "Joining a school?" with the same two buttons.
41. **Make admin.** As `admin-1`, on Members: **Make admin…** shows only on approved teachers and students who aren't
    admins (not on `admin-1`, not on pending or removed people).
    - Open it for a teacher (`teacher-n`): heading "Make {name} an admin", the list of what an admin can do, "They stay
      a teacher here, as now, and they get a notification saying so." Press **Cancel**: nothing changed. Open it again
      and press **Make admin**. Expected: "{name} is now an admin here, and stays a teacher." Their People row shows the
      Admin badge too and "Made admin by you on {date}". `admin-1`'s own row has no such note (the platform made them
      admin).
    - As the new admin: one bell, "{A}: you're now an admin there. You can manage its members, courses, timetable and
      payments.", which opens Members. Administration is now in the navigation; their teacher side is unchanged.
    - Make a second person admin (a student this time; "…and stays a student."), as the **new** admin. Then as
      `admin-1`: one bell, "{A}: {new admin's name} made {name} an admin."; the People row says "Made admin by {name} on
      …". The person who made them gets no bell about it.
    - Open the make-admin address of someone who is already an admin (type it, using their id): "{first name} is already
      an admin here." with Back to Members, no button. The address of a pending member: "We couldn't find that page".
42. **Coming back.** Use a student removed in round 39:
    - As them, Join with A's code as a student. Their Home shows the request as waiting (not "removed").
    - As `admin-1`: Members → Waiting for approval shows them with an amber note "You removed them on 8 Dec 2026" and
      "Approving doesn't bring back their old places, discounts or groups." As another admin of A (from round 41), the
      note names `admin-1` instead ("{name} removed them on …"). Home's "Needs your attention" says "… · asked {date} ·
      removed before".
    - Approve. Expected: they're in the People table again, with no enrolments, no discounts, and their old charges
      still on their payments page, which offers Change enrolments and the Discounts form again (a current student).
      A one-off charge now gives the plain bell "{A}: new charge: …", with no "you left on". As them: Home lists A again, and My week shows none of A's classes until enrolled.
    - The removed teacher from round 39: join again as a teacher; reject the request with a reason (as the other admin).
      Then they ask once more. As `admin-1`, the waiting request shows both notes: "{name} removed them on …" (or "You")
      and "{other admin} turned down their last request on …" with the reason. As the admin who turned it down: "You
      turned down their last request on …". Leave it pending or approve it; note which.
    - Joining with a **different** role from the one removed (removed as student, asks as teacher): a plain request,
      with no "removed" note (the note is about the same role).
43. **Removing an admin.** A now has three admins (`admin-1` and the two from round 41).
    - **Another admin.** As `admin-1`, Remove… on the admin who is admin and student: Admin and Student ticked, under
      Admin "They lose the admin pages at once. What they recorded here keeps their name." and "The school's other
      admins are told." Untick Student and Remove. Expected: "{name} is no longer an admin here." They stay a student.
      Bells: the person, "{A}: you're no longer an admin there."; the third admin, "{A}: {admin-1's name} removed {name}
      as an admin."; nothing for `admin-1`. As the person: `/admin/{A}/members` gives "You don't have access to this
      page"; their student pages work.
    - **Rights lost while a page is open** (replaces round 37's skipped probe; one browser, two tabs). As the third
      admin, in tab 1 open Schedule → **Add a class**, fill it in and wait for the verdict ("It fits" or similar). In
      tab 2, open Members → your own row → Remove…, untick Teacher (you stay a teacher) and remove yourself as admin
      (the next step says what to check there). Back in tab 1, change the
      day: the verdict shows nothing more (no new verdict, no error page). Press Add class: "You don't have access to
      this page", and nothing is saved (check later as `admin-1`). Do the same with Generate, Prices and Books open in
      tab 1: the next click or post is refused. Note any page that still saves.
    - **Yourself** (the tab 2 step above). Your own remove page has every role ticked to start with, the warning "You're removing yourself. Without the Admin role you lose these pages as soon as you press
      Remove." and, under Admin, "You lose these admin pages at once, and go to your Home page." The whole page speaks
      to you: the intro "Tick the roles you're giving up here.", the ticks under "Remove yourself as", and under Teacher
      "You come off the teacher list of N courses.", "N periods of availability you posted here are deleted.", "N groups
      you teach need a new teacher; the classes stay on the timetable:". No "they" anywhere. Expected after Remove:
      you land on **Home** with "You're no longer an admin at {A}." (Had Teacher stayed ticked, the message would add
      "N groups have no teacher now: the other admins will choose a new one.") `admin-1`'s bell: "{A}: {your name}
      removed themselves as an admin." You also get the usual removal email (by design: the owner kept it).
    - **The last admin.** Now only `admin-1` is an admin. Their own row has **no** Remove… link if admin is their only
      role at A. Type their remove address anyway: "You're the only admin here, and the school needs at least one. Make
      someone else an admin first." with Back to Members, no form. If a school's only admin also teaches or studies
      there (look in the ledger; if there's none, say so and skip), open their remove page as them: the Admin tick
      isn't offered and the page says "You stay an admin here: you're the only one." Press Cancel.
    - **The last admin, by a race** (one browser, two tabs). Make a second admin again. As `admin-1`, open the remove
      page for the other admin in tab 1 and for yourself in tab 2. Remove the other admin in tab 1, then press Remove in
      tab 2. Expected: "You're the only admin here, and the school needs at least one: make someone else an admin first."
      in the red alert above the form, and you're still an admin.

**B6 probes:**
- **Another school, by the address.** As `admin-1`, open `/admin/{B}/members/{userOfB}/remove` and `/make-admin`: "You
  don't have access to this page". Then `/admin/{A}/members/{userOfB}/remove` and `/make-admin` (someone only at B):
  "We couldn't find that page". Nothing changes at B (check as B's admin, and that `userOfB` got no bell).
- **The same post twice.** Remove someone from all their roles, then press the browser's back button and Remove
  again (resubmit if the browser asks): back on Members with "There's no one to remove there: they may have been removed
  already.", and still only one bell and (a minute later) one `.eml` for them. Remove one of two roles, go back and press Remove with
  the same tick: "{name} was already removed as a student." in the alert, nothing else changed. Double-click Remove and
  Make admin: one change, one bell.
- **Tampered values** (only if `browser_evaluate` can change the form; otherwise note "not tested"). On a remove
  page, change a tick's `value` to `Admin` for someone who isn't an admin: "{name} isn't an admin here." under the
  ticks, nothing removed. Change the form's `action` to another user's id at A who holds no role (a removed person):
  "There's no one to remove there…". Add a hidden `organizationId={B}` field: refused, nothing at B touched.
- **A crafted approve** of a removed membership (only if you know its id from an earlier Approve form): refused, they
  stay removed.
- **Who can be charged.** A former student stays chargeable whatever happens next: after they ask again and are turned
  down, their payments page still offers Add a one-off charge (and still no Discounts). Someone who was **never** a
  student at A (a removed teacher, using their id): `/admin/{A}/payments/students/{id}` gives "We couldn't find that
  page" if they have no charges at A, and no charge form if they have. Give discount from a tab opened *before* the
  student was removed: nothing saved, and a message at the top says why (an Add charge from such a tab saves, as for
  any former student).
- **Rate limit** (removing and making admins share one, per person): only with `-RealRateLimits`; skip otherwise and
  say so.
- At 390×844: the remove and make-admin pages, the Removed list and the waiting request's notes wrap and stay usable.
  Keyboard only through Remove… → the ticks → Remove. `browser_console_messages` on every page: no errors.

### Email notifications: email settings (round 44)
44. **Choosing which emails you get** (email notifications step 5). Settings are one list per person, for all their
    schools; the bell keeps everything whatever they choose. Wait up to a minute for emails, and count `.eml` files only.
    - **My account → Emails** as a student who teaches nowhere: "These settings are the same for all your schools…",
      then "Email me about" with four ticked boxes, each with a hint under it: Class changes, Cancelled check-ins,
      Receipts, Waived charges. **No** "Groups you teach". Below, "Always sent", without boxes: Payment reminders, New
      charges, Removed payments, Leaving a school, Becoming an admin. As a teacher: "Groups you teach" too, second.
    - **Turn one off.** As the student, untick Class changes and press Save email settings: "Your email settings have
      been saved.", back at the Emails section with the box unticked. As `admin-1`, move a class of their group:
      the student gets the bell but **no** new `.eml`; the group's teacher and other students get theirs as before.
      Tick it again and save; the next move emails them again.
    - **Everywhere at once.** As `multi-1`, untick Class changes once: changes at **both** schools ring the bell and
      send nothing.
    - **Nothing ticked.** Untick every box and save: all stay unticked, the "Always sent" list is unchanged. As
      `admin-1`, record a payment for them (bell, no receipt email), then add a one-off charge: that email **still
      arrives** (it can't be turned off). Then, still on My account, empty the first name and press Save details:
      "Enter your first name.", and the Email boxes stay as saved (not reset).
    - **The footer.** An email that can be turned off (class change, receipt) ends with "Turn off emails about class
      changes · Email settings" (or "…about payments received"), as links in the `.html` and as addresses in the text
      part. One that can't (new charge, removal, made admin) has only "Manage your email settings". In the `.eml`
      headers, the optional ones carry `List-Unsubscribe: <http://localhost:5200/emails/turn-off/one-click?token=…>` and
      `List-Unsubscribe-Post: List-Unsubscribe=One-Click`; the compulsory ones carry neither. "Email settings"
      (`http://localhost:5200/account/emails`) opens My account at the Emails section, after signing in if you weren't
      (since E3; older emails link to `/account/profile#emails`, which still opens My account). An email with no footer links at all: note it,
      with what made it (the QA app sets `Email:PublicUrl` to http://localhost:5200, so every email should have them).
    - **The turn-off link, signed out.** Sign out. Paste a "Turn off emails about class changes" address from an `.eml`
      into the address bar: "Turn off emails about class changes?", a sentence on when they come, "You'll stop getting
      these emails from all your schools…", a **Turn them off** button, and **no name or address** anywhere. Opening it
      changed nothing (check later). Press the button: "Emails about class changes are off" with Open My account. Press
      back and send the form again: the same "are off" page, no error. Sign in as that person: Class changes is
      unticked, the rest as before.
    - **Whose link it is.** Signed in as someone else, open another person's turn-off link and press the button: it turns
      off the **link's** person's emails, not yours (check both people's My account).
    - **A broken link.** Change one character in the token, or cut it short, or leave `?token=` empty: "This link
      doesn't work" with Open My account, no button, nothing changed.
    - **One-click** (the mail program's Unsubscribe button; the one place you may call an address directly, because a
      mail program does, not a person). Signed out, on any page of the QA app, take the `List-Unsubscribe` address of an
      optional email for a kind still on, and run with `browser_evaluate`:
      `fetch(url, {method: 'POST', headers: {'Content-Type': 'application/x-www-form-urlencoded'}, body: 'List-Unsubscribe=One-Click'}).then(r => r.status + ' ' + r.statusText)`.
      Expected: 200, and that kind is now unticked on the person's My account (nothing else). Again with one character of
      the token changed: 400, nothing changed. Then type the one-click address into the address bar (a visit, not a
      post): you land on the turn-off page, which asks first; nothing changed until you press the button.
    - **Compulsory stays on.** There's no link to turn off a payment reminder, new charge, removed payment, removal or
      made-admin email, and no box for them. Only if `browser_evaluate` can change the form: on My account, set a box's
      `value` to `Nonsense` and save: "Choose one of the options." under the boxes, nothing changed. Set it to
      `PaymentReminder`: saved, and reminders still come.
    - **By design, not findings:** since step 6, an email still waiting when its kind is turned off (a class change
      in its ten minutes, see round 45) isn't sent, and the bell keeps it; a turn-off link keeps working after the person changes their email address, and never expires. The page's
      rate limit (`TurnOffEmails`, 60 posts a minute per address) isn't raised by `qa/start-qa-app.ps1`; normal use never
      meets it, so don't test it.
    - At 390×844: My account's Emails section and the turn-off page wrap and stay usable. Keyboard only: Tab reaches each
      box, Space ticks it, and the hint is read with it. `browser_console_messages`: no errors.

### Email notifications: grouping and the daily limit (round 45)
45. **Fewer, fuller emails** (email notifications step 6). Class emails (a class added, moved or taken off; the groups
    you teach; cancelled check-ins) now wait `Email:GroupMinutes` from the **first** change (10 minutes by default),
    and every class email for the same person and school made in that time goes out with it as **one** email.
    Whoever starts the QA app may set `$env:Email__GroupMinutes = '2'` before `qa/start-qa-app.ps1` to shorten the
    wait; read the first class email's timing to know which is in use (it arrives that long after the change, plus up
    to a minute), and note it in the ledger. Count `.eml` files only.
    - **Three changes, one email.** As `admin-1`, move three classes of one group, one after another, inside the window.
      Each student and the teacher get the bell for each change straight away, but **no** email until the window ends;
      then **one** `.eml` each, subject "{School}: 3 changes to your classes", greeting, then the three changes'
      sentences in the order you made them, one "Open My schedule" button. Same words in the `.html`.
    - **One change alone** still reads as in step 4 ("{School}: your classes changed"), just later.
    - **The window doesn't stretch.** Make one change, wait until just before the window ends, make another: the first
      email holds both (it was inside). A change made after the first email left starts a new window and a new email.
    - **A move with a check-in.** A student checked in to a dated per-class class; move that class: **one** email
      saying both the class moved and the check-in was cancelled, not two.
    - **Never across schools.** As the two schools' admins, change one of `multi-1`'s classes at each inside the same
      window: **two** emails, each naming only its school.
    - **Turned off while waiting.** Change a class, then (inside the window) the student unticks Class changes on My
      account: no class-change email for them; the bell has it. If a cancelled check-in was in the same window and is
      still on, the email comes with that alone.
    - **Payments aren't grouped.** Record a payment (daytime): the receipt comes within a minute, on its own.
    - **The footer.** A grouped email of class changes only has "Turn off emails about class changes"; one that mixes
      a class change and a cancelled check-in has only "Manage your email settings" (one link can't turn off both).
    - **The daily limit** (20 emails a day per person and school, Athens midnight to midnight). Pick one student and
      one school; record payments and waive charges for them (each is an email at once in the daytime) until they
      have had 20 emails from that school today (count from midnight Athens time, including class emails). The 21st
      action's email is replaced by "{School}: more news under the bell" ("You've had a lot of news from {School}
      today…", a button to Notifications, no turn-off link). A 22nd action: bell only, **no** email, and none
      tomorrow either. Their emails from the **other** school still come. Then remove that student from the school
      (or make them an admin): that email **still arrives**, past the limit. Note the time you started; if the day
      turns in Athens mid-count, start again. Use a fresh student, not one a later round needs emails for.
    - **Can't be checked live, not findings:** payment emails made between 22:00 and 08:00 Athens time wait until
      08:00 (tests cover it with a clock; only if you happen to be running at night, check that a receipt made then
      arrives at 08:00 and a class change doesn't wait). Two app instances may send one email over the limit: accepted.
    - `browser_console_messages` on the pages you used: no errors.

### Email notifications: decisions and the overdue notice (round 46)
46. **Being told the outcome** (email notifications step 7). Deciding a request to join or to register an organisation
    now tells the person, bell and email (within a minute), and an unpaid fee gets one overdue notice the morning after
    its due date. None of these can be turned off. Count `.eml` files only; use fresh accounts (`student-n`, `admin-n`)
    so the daily limit from round 45 doesn't get in the way.
    - **My account → Emails**, "Always sent": now also Overdue payments, Requests to join a school and Organisation
      requests (each once, with its note), and no box for any of them.
    - **Join approved.** A fresh student joins A by the invite code; as `admin-1`, approve them. Their bell: "{A}: your
      request to join as a student was approved. You're now a student there." One `.eml`, subject "{A}: your request
      to join was approved", the same sentence, an "Open your Home page" button that opens Home (signed in: their
      schools), and the footer "You get this email because you're a student at {A}." The same for a teacher ("as a
      teacher", "a teacher there").
    - **Join turned down.** Another fresh person asks to join; reject them with a reason that has Greek letters, quotes
      and `<b>x</b>`. Bell: "{A}: your request to join as a student was turned down. The reason given: “…”", the reason
      exactly as typed (in the `.html`, the tags show as text, not bold). Subject "{A}: your request to join was turned
      down"; footer "You get this email because you asked to join {A}." Home shows the reason whole. A reason of
      several hundred characters: the bell and the email are cut short with "…"; Home keeps it whole.
      The email does **not** say when they may ask again (an overnight default, not a finding).
    - **Changing your mind.** From Members → Turned down recently, approve that person after all: one more email, "…
      was approved". Their bell now has both notices.
    - **Two decisions on one request.** As `admin-1`, open a waiting request's Reject page in tab 1 and type a reason;
      in tab 2, approve the same request from Members; back in tab 1, press Reject: "This request has already been
      handled.", and it stays approved. The person gets **one** email, about the approval only. Then the other way
      round with another request (reject in tab 2, then Reject again in tab 1): "already handled", one email. A
      double-click on Approve: one email.
    - **Organisation approved.** A fresh account requests an organisation; as the platform admin, approve it. Bell and
      email: "{Org}: your organisation was approved, and you're its admin. To invite your teachers and students, share
      its invite code from Members." Subject "{Org}: your organisation was approved"; footer "…because you're an admin
      at {Org}." The button opens Home, where the organisation is listed.
    - **Organisation turned down.** Another request, rejected with a reason: "{Org}: your request to register this
      organisation was turned down. The reason given: “…”"; footer "You get this email because you asked to register
      {Org} on SecretariArt." Approving or rejecting it again (back button, a second tab): "This request has already
      been handled.", no second email.
    - **No email to the deciders.** Nobody else gets an email for these: not the admin who decided, not the other
      admins, not the platform admin.
    - **The rate limit** (`MemberChanges`, 30 decisions, removals and make-admins in 10 minutes per person): only with
      `-RealRateLimits`; skip otherwise and say so. Then the 31st approve or reject in ten minutes gives the "too many
      requests" page, for a school admin and for the platform admin.
    - **The overdue notice** needs a due date to **pass** while the app runs: a charge added with a due date already in
      the past, or moved into the past, is marked as told and **never** gets one (by design), and the QA app has no demo
      data. So only if this run spans a night: on day one, as `admin-1`, add a one-off charge due **today** to a fresh
      student and leave it unpaid; give a second student a charge due today and record it paid in full; a third, due
      today, waived. Next morning after 08:00 Athens time (the billing run goes about 10 seconds after the app starts,
      then hourly), the first student gets one bell and email: "{A}: €{amount} for {description} was due on {weekday
      day month} and is still unpaid.", subject "{A}: a payment is overdue", "Open My payments". The paid and waived
      ones get nothing. Restart the app or wait an hour: no second notice. A part-paid charge's notice gives what's
      left, not the full amount. If you removed one of those students from A in the meantime, their notice starts
      "{A} (you left on {day month}): …" (an overnight default: former students get it too). If the run doesn't span a
      night, skip it and say so: service tests cover it, and the dev app's demo data shows the wording on Eleftheria's
      bell.
    - **Nothing on deployment day.** The first start of this version marked every charge already overdue as told: no
      overdue email for any charge whose due date had passed before today's start. An overdue email for such a charge
      is a finding.
    - At 390×844: Home with a turned-down request and its long reason wraps. `browser_console_messages`: no errors.

### Email notifications: the school as sender (round 47)
47. **Who an email is from, and where replies go** (email notifications step 8). A school's emails now come from
    "{School} via SecretariArt" (at the one platform address; in the QA app `no-reply@secretariart.app`), and replies
    go to the school's office email, which its admins set on a new **Settings** page. Read the `From:` and `Reply-To:`
    lines at the top of each `.eml` (the one place you read headers), and the footer in both parts. Use fresh accounts
    so the daily limit from round 45 doesn't get in the way; count `.eml` files only.
    - **The page.** As `admin-1`, the sidebar's Set-up group has **Settings** (after Bundles); it opens
      `/admin/{A}/settings`: heading "Settings", the line "Emails to your students and teachers come from **{A} via
      SecretariArt**", an "Office email (optional)" box with its hint, and "Save settings". A teacher or student of A
      opening the address: refused. `admin-1` opening `/admin/{B}/settings`: refused, and a post there (change the
      address in DevTools or replay one) changes nothing at B.
    - **No office email yet.** Before saving anything, make A send someone an email (record a payment for a fresh
      student). `From: "{A} via SecretariArt" <no-reply@secretariart.app>`, **no** `Reply-To:` line, and under "Sent by
      SecretariArt for {A}." a third footer line: "Replies to this email aren't read: please contact {A} directly."
      Same in the `.html`.
    - **Setting it.** Save `office@a.example` (type it with spaces around it): flash "Settings saved. Replies to your
      emails now go to office@a.example.", the box shows it trimmed. The next email from A: `Reply-To:
      office@a.example` and the footer "Replies to this email go to the office at office@a.example." Emails from B are
      unchanged (B has none set).
    - **Refused under the field**, nothing saved: `not-an-address`, `a@b.example, c@d.example`, `Office <o@a.example>`,
      an address of 257 characters or more. Each message sits under the box (no alert at the top), what you typed is
      kept, and the field is focused. Then clear the box and save: "Settings saved. Your emails now say that replies
      aren't read.", and the next email has no `Reply-To:` again.
    - **The other admins are told** (an overnight default for the owner to confirm, not a finding if the owner later
      changes it). Make a second admin at A first (round 41's Make admin). As `admin-1`, set, change and remove the
      office email. Each time the **other** admin gets a bell ("{A}: {admin-1's name} set the office email to …" /
      "changed the office email from … to …" / "removed the office email (…): replies to the school's emails aren't
      read now") and an email, subject "{A}: the office email changed", with a button to Settings; `admin-1` gets
      neither. On their My account → Emails, "Office email changes" is under "Always sent", with no box. Saving the
      same address again (or in different capitals) tells nobody.
    - **The old address gets a note.** When an address is changed or removed, one `.eml` goes **to the old address**:
      subject "{A}: this address is no longer its office email", saying replies won't come there any more. It names
      neither the admin nor the new address, has **no** `Reply-To:`, and its footer says replies aren't read. Setting
      an address for the first time sends no such note.
    - **Emails already waiting.** With `Email:GroupMinutes` in use, change a class of a fresh student's group, then
      (inside the window) change the office email: the grouped class email that leaves later may still carry the **old**
      `Reply-To:` (the page's hint says "for a short while"). Its footer line and its `Reply-To:` must name the **same**
      address; two different addresses in one email is a finding.
    - **Plain "SecretariArt".** These come `From: SecretariArt <no-reply@secretariart.app>`, no "via", no `Reply-To:`,
      no "Replies…" footer line: a Forgot password email (round 25), an organisation request approved or turned down
      (round 46), and since step 9 the confirmation and "You already have a SecretariArt account" emails (round 48). A join request approved or turned down, a removal and becoming an admin are the school's own: "{A}
      via SecretariArt".
    - **Long and odd names.** Request (and approve, as the platform admin) an organisation whose name is over 40
      characters, e.g. "The Very Long Name Academy of Dramatic and Musical Arts": its emails' `From:` name is cut at a
      word with "…" and still ends "via SecretariArt" (the Settings page shows the same). One with Greek letters and an
      emoji near the 40th character: the cut never leaves a broken character (no "?" or box before the "…").
    - **Invisible characters are refused.** On Request an organisation, paste a name with a zero-width space in it
      ("SecretariArt School" with the zero-width space U+200B between "Secretari" and "Art"; `browser_evaluate` can
      fill the box, writing the character as a JavaScript escape): refused under the Name field with "The name has
      invisible characters in it. Type it again rather than pasting it."; the same with the right-to-left override
      U+202E.
    - **Misleading names are flagged, not refused** (an overnight default to confirm). Request organisations named
      "SecretariArt Support", "Secretari Art Team", "Drama www.example.com", "Visit drama-school.gr" and "Help
      help@example.com": each is accepted, and on the platform admin's approval page each shows a warning under its
      name ("Check this name: it contains the word SecretariArt / a web address / an email address…", naming the sender
      it would have). "St. Mary's Drama School" and an ordinary Greek name show **no** warning. Approving a flagged one
      still works.
    - **The rate limit** (`NotifyingChanges`, 60 posts a minute per person): only with `-RealRateLimits`; skip
      otherwise and say so. Then the 61st Save settings in a minute gives the "too many requests" page.
    - At 390×844: Settings fits (the box and its hint wrap); the approval page's warning wraps under the name.
      `browser_console_messages` on the pages you used: no errors.

### Email notifications: confirming your email address (round 48)
48. **Confirming before signing in** (email notifications step 9). Nobody signs in before confirming their address,
    and Register never says whether an address already has an account. Account emails arrive a few seconds after the
    page answers; the 5-minute rule under "Identities" applies, so use a fresh `student-n` for each case below and
    count `.eml` files only. All these emails come `From: SecretariArt <no-reply@secretariart.app>`, no `Reply-To:`.
    - **A new address.** Register `student-n`. The page: heading "Check your email", "We've sent a link to
      {address}. Open it within 24 hours…", a "send the link again" link and **Go to sign in**. You are not signed in
      (opening Home sends you to sign in). One `.eml`, subject "Confirm your email address for SecretariArt", greeting
      "Hello," (**no** name: it's only what was typed until confirmed), a "Confirm my email address" button with the
      address under it, then "Didn't create this account, or don't know the password? Choose a new one here:" and a
      Forgot password address. The `.html` says the same.
    - **Signing in too soon.** With a wrong password: "Wrong email or password." (the same as for an unknown address).
      With the right one: "Confirm your email address first: open the link we sent you when you created your
      account." and a **Send the link again** link. Five wrong passwords still lock the account ("Too many failed
      attempts").
    - **Opening the link changes nothing.** Open the confirmation link (signed out): heading "Confirm your email
      address", a Password box and a button. Without pressing it, try to sign in: still "Confirm your email address
      first". Back on the link: an empty password → "Enter the password you chose for this account."; a wrong one →
      "That isn't the password of this account." under the box, the cursor in it, nothing confirmed. The right one →
      the sign-in page with "Your email address is confirmed. Sign in to start."; sign in works. Open the same link
      again: "Your email address is confirmed" with a Sign in button. View the page source after a refused try
      (`browser_evaluate`): the password you typed isn't in it.
    - **Links that don't work.** Change a few characters of `code=`, or of `userId=` (use another account's id from the
      ledger): "This link doesn't work" with **Send a new link**, and nothing confirmed. An expired link can't be tested
      (24 hours): skip it and say so.
    - **An address that already has an account.** Register again with a confirmed QA address (for example
      `student-1`'s), with a different name and password. The page is the same "Check your email" as for a new
      address: no error, nothing under Email. The address gets "You already have a SecretariArt account", greeting
      with the account's **real** first name (not the one you typed), a **Sign in** button, and "Forgotten your
      password? To choose a new one, open this link within two hours:" with a reset address. Nothing changed:
      `student-1` still signs in with `QaTest!2026` and keeps their name.
    - **An address started but never confirmed.** Register a fresh `student-n`; don't confirm. Register the same
      address again: the same "Check your email". The new `.eml` is "You already have a SecretariArt account",
      greeting "Hello,", saying an account was started but never confirmed, with a **Choose a password** button (not a
      confirmation link). The **first** confirmation link now says "This link doesn't work". Choose a password with the
      new link: you are signed in straight away and land on **My account** with "Your password is set and your email
      address confirmed. Check your name and phone number: they were typed when this account was started." The old
      password no longer works. Record the new password in the ledger.
    - **"Didn't create this account?"** For another unconfirmed `student-n`: from the confirm page, follow "Choose a
      new one" → Forgot password → the reset link from the new `.eml` (greeting "Hello,") → choose a password: as
      above, signed in on My account and confirmed.
    - **Send the link again.** From Sign in's link (the email filled in already). Empty and `not-an-address` are
      refused under the field. Then the answer, "If {address} has an account still to be confirmed, we've sent it a
      new link.", must read the same for an unknown address, a confirmed one and one waiting; only the waiting one
      gets an `.eml` (a confirmation email, as above). Press it again at once for the waiting one: the same answer,
      **no** second email (5 minutes).
    - **The join link.** Signed out, open A's `/join/{code}` link, go to Register from there, and finish: the
      confirmation link carries `returnUrl`; after confirming and signing in you land on A's join page for that code.
      Change the `returnUrl` in the confirmation link to `https://example.com`: you still end up on the site.
    - **Forgot password still answers the same** for an unknown address, a confirmed one and an unconfirmed one; only
      the last two get an email.
    - **The rate limit** (`AccountRecovery`, per network address, shared with Forgot password): only with
      `-RealRateLimits`; skip otherwise and say so. Then many quick presses of Send the link again, or of the confirm
      button with wrong passwords, give the "too many requests" page.
    - At 390×844: Check your email, the confirm page and Send the link again fit, and a long address wraps at "@" or
      ".". `browser_console_messages` on each: no errors.
    Signing other browsers out within 2 minutes of a password reset can't be tested with one browser profile: skip it.

### Greek alongside English: groundwork and the switch (round 49)
49. **The language switch** (Greek step 1; design `docs/plans/2026-12-11-greek.md`). Every page now has a small
    "Ελληνικά | English" switch: in the top right of the signed-out pages, beside the account menu when signed in. The
    language you're reading is plain text; the other is a button. **Only the frame is translated in this step:** the
    navigation, the account menu, the admin sidebar and organisation switcher, the signed-out pages' tagline and blurb,
    the error and "no access" pages, the bell's label, the flash message's close button and "and 3 more", and Members'
    **Copy invite link** button. Page bodies, forms, messages, emails and dates stay English until later steps: don't
    file those as findings. Do file English left in the frame, Greek that reads wrong, and anything cut off or
    overlapping. Use accounts from the ledger (and one fresh `student-n`).
    - **Signed out.** Sign out and clear the site's cookies if you can (otherwise use a new `student-n` flow below).
      Open Sign in: the switch shows **English** as current. Press **Ελληνικά**: the same page comes back (same
      address, query string kept), with the tagline "Η γραμματεία για σχολές τεχνών." and the Greek blurb; the switch
      now shows Ελληνικά as current and **English** as the button. The Sign in form itself stays English. Open
      Register and Forgot password: still Greek around them. Press **English**: back to English, on the same page.
    - **Signed in.** Sign in as `admin-1` (English). Press **Ελληνικά** in the header: Αρχική, Πρόγραμμα, Πληρωμές,
      Διαχείριση, Ειδοποιήσεις; the account menu: Ο λογαριασμός μου, Ένταξη σε οργανισμό, Καταχώριση οργανισμού,
      Αποσύνδεση. On A's admin pages the sidebar's groups read **Άτομα**, **Οργάνωση**, **Λειτουργία** (agreed with the
      owner) and its sections Μέλη, Εγγραφές, Κανόνες, Αίθουσες, Μαθήματα, Πακέτα μαθημάτων, Ρυθμίσεις, Ωρολόγιο
      πρόγραμμα, Πληρωμές. On Members, **Copy invite link** reads "Αντιγραφή συνδέσμου πρόσκλησης" and, pressed,
      "Ο σύνδεσμος αντιγράφηκε" (this is a WebAssembly island: it shows the island started in Greek). With unread
      bell notices, the bell's label (read it with `browser_snapshot`) is "Ειδοποιήσεις, 1 νέα" or "…, 3 νέες".
    - **The choice follows the account.** Still Greek, sign out: the Sign in page is Greek (the browser remembers).
      Close the browser (`browser_close`) to drop every cookie and open Sign in again: English (this browser has
      forgotten; if it's still Greek, the cookies survived the close: note it and use a fresh session). Sign in as `admin-1` without pressing anything: the site turns Greek, because the account kept the
      choice. A `teacher-n` who never pressed the switch signs in to whatever the browser shows: nothing changes.
    - **A press on Sign in wins.** Signed in as `admin-1` in Greek, sign out. On Sign in press **English**, then sign
      in as `admin-1`: the site is **English** (the press won over the account's Greek), and it stays English after
      `browser_close` and signing in again (the account was updated). The reverse too: English account, press
      **Ελληνικά** on Sign in, sign in: Greek, and saved. A press more than 30 minutes before signing in no longer
      wins (skip unless you have the time, and say so).
    - **A new account.** Signed out, press **Ελληνικά**, then register a fresh `student-n` and confirm it (as under
      "Identities": the email is still English in this step). `browser_close`, open Sign in (English), sign in as
      `student-n`: Greek, because the account took the language of the page it registered on. Note it in the ledger.
    - **A Greek browser, first visit.** If your tools can set a request header (for example `browser_run_code` with
      `await page.setExtraHTTPHeaders({ 'Accept-Language': 'el-GR,el;q=0.9,en;q=0.8' })`) do it in a fresh browser
      with no cookies: Sign in opens in Greek with no press. With `en-US,en;q=0.9,el;q=0.5` it opens in English (Greek
      only when it comes first); with `fr-FR` alone, English. Then press **English** in the "Greek" browser: English
      wins over the header from then on. If you can't set the header, skip it and say so.
    - **The address can't choose.** Add `?culture=el-GR` (and `?ui-culture=el-GR`) to any page's address in an
      English browser: still English.
    - **Error pages in Greek.** In Greek: open `/nowhere` signed out and signed in: "Δεν βρέθηκε" in the tab, heading
      "Δεν βρήκαμε αυτή τη σελίδα", "Ελέγξτε τη διεύθυνση…" and **Επιστροφή στην αρχική**; the signed-in one keeps the
      Greek navigation. As a student, open `/admin/{orgId}/members`: the "no access" page ("Χωρίς πρόσβαση"). Type
      `/account/logout` into the address bar (a form-only address): the same "not found" page in Greek. With
      `-RealRateLimits` only: trigger the "too many attempts" page (for example wrong passwords on Sign in): "Πάρα πολλές
      προσπάθειες" and "Περιμένετε ένα λεπτό…" (or "{n} λεπτά"); otherwise skip and say so. Each again in English: as
      before.
    - **Times in Athens time.** Do something that leaves a dated trace now (send a join request, or post a class change
      that rings someone's bell) and note the Athens time. On that person's **Notifications**, on Members ("asked …"),
      on Home's "Your requests" ("sent …") and on the platform admin's organisation pages (Sent, Decided): the date
      and time match Athens time, not two or three hours earlier. (Dates still read in English in this step.)
    - **Screen readers.** With `browser_evaluate`, read `document.documentElement.lang`: `el-GR` in Greek, `en-GB` in
      English. The switch's two names carry their own `lang` (`el`, `en`). The skip link reads "Μετάβαση στο
      περιεχόμενο" in Greek and still jumps to the content.
    - **Without JavaScript and at phone width.** The switch is a plain form: it works with JavaScript off. At
      390×844, on Sign in and on a signed-in page with the menu opened: the switch fits, doesn't cover the logo or the
      form, and the longer Greek menu entries wrap rather than run off. `browser_console_messages` on each: no errors
      (in particular nothing about Blazor failing to start).
    **Note for any script, and for you:** on every page the switch's button now comes **before** the page's own form,
    so "the first submit button" on Sign in is the switch. Press Sign in by its name, inside the page's main content;
    scripts must click `main button[type=submit]`.

### Greek alongside English: account pages and form messages (round 50)
50. **The account pages in Greek** (Greek step 2). Now translated: Register, Sign in, Check your email, the confirm
    page (all its states), Send the link again, Forgot password, Reset password, My account (details, password, email
    settings), the turn-off page, Join (with a code and from `/join/{code}`) and Register an organisation; their field
    messages and refusals; and the three account emails (confirmation, password reset, "you already have an
    account"). Still English in this step, **not** findings: the bell notices and their emails (steps 6 and 7), Home
    and every other page (steps 3–5). Do file any English left on the pages listed, Greek that reads wrong, words cut
    off, and messages not under their field. **For the owner to judge** (note what you see, but these are wording
    choices, not bugs): "κωδικός πρόσβασης" for password, "Διατήρηση της σύνδεσης" for Keep me signed in, roles named
    as quoted labels («Σπουδαστής»), "δικαιώματα διαχείρισης" for admin rights, and the organisation types' Greek names.
    **Reading raw HTML:** apostrophes come as `&#x27;` (English "don&#x27;t"), so decode before you search page source;
    what the browser shows is normal.
    - **Every page in Greek, signed out.** Press **Ελληνικά**, then open in turn: Sign in ("Σύνδεση", the box
      "Διατήρηση της σύνδεσης"), Register ("Δημιουργία λογαριασμού", the password hint under the fields starting
      "Τουλάχιστον 8 χαρακτήρες"), Forgot password ("Ξεχάσατε τον κωδικό πρόσβασης;"), Send the link again ("Νέα
      αποστολή του συνδέσμου"), a reset link with its code cut off, a confirmation link with its code cut off ("Αυτός ο
      σύνδεσμος δεν λειτουργεί"), and an email's turn-off link (use one from an earlier round's `.eml`; "Απενεργοποίηση
      email"), then press its button and open it again ("Τα email για … είναι απενεργοποιημένα"). On each: every
      heading, label, button, link and hint is Greek; the tab title too. Only names, addresses, "SecretariArt", "email"
      and the switch's "English" may be in Latin letters.
    - **Every page in Greek, signed in.** As a Greek-saved account from round 49 (or press **Ελληνικά**): My account
      ("Ο λογαριασμός μου": details, **Αλλαγή κωδικού πρόσβασης**, the email settings boxes, for example "Αποδείξεις",
      and the "always sent" list), Join ("Ένταξη σε οργανισμό"; the role choices read **Σπουδαστής** and
      **Εκπαιδευτικός**), A's `/join/{code}` page, and Register an organisation ("Καταχώριση οργανισμού"; open the type
      list: every type in Greek, for example "Σχολή δραματικής τέχνης", "Χώρος πρόβας").
    - **Refused forms in Greek.** Post each form empty, then wrong: Register (bad address "nope", phone "12", password
      `abc`, the two passwords different), Sign in (empty; then a wrong password: the alert in Greek), Forgot password
      and Send the link again (bad address), Reset password (password `abc`; different passwords), My account (empty
      first name; phone "12"; wrong current password; new password `abc`), Register an organisation (empty; a name
      pasted with an invisible character, such as a zero-width space, "Το όνομα περιέχει αόρατους χαρακτήρες…"; a name
      that exists, "Υπάρχει ήδη οργανισμός με αυτό το όνομα…"), Join (empty code; a code that doesn't exist; asking
      again for a role you already hold: "Έχετε ήδη τον ρόλο «Σπουδαστής» στον οργανισμό …"; again while waiting).
      Expected each time: Greek messages ("Γράψτε τη διεύθυνση email σας.", "Οι κωδικοί πρόσβασης δεν ταιριάζουν."),
      each under its own field, linked to it (`aria-describedby`, check with `browser_snapshot`), focus on the first;
      no English sentence and nothing like "The field … is required" or "is not a valid e-mail address" anywhere. Then
      the same posts once in English: English messages, as before.
    - **The password rule message.** In Greek, on Register: password `abc` gives **one** sentence listing everything
      missing, "Ο κωδικός πρόσβασης πρέπει να έχει τουλάχιστον 8 χαρακτήρες, ένα κεφαλαίο λατινικό γράμμα (A–Z) και
      έναν αριθμό." (the order and wording of the parts may differ slightly; one sentence, "και" before the last, no
      comma before it). `abcdefgh` lists only the capital and the number; `Abcdefg1` passes. A Greek capital (`Αbcdefg1`
      with a Greek Alpha) is still refused for the capital, and the message says "λατινικό". The same on Reset
      password and My account's password form. In English: "Your password needs …" as before.
    - **Register → email → confirm, in Greek.** Signed out, press **Ελληνικά**, register a fresh `student-n`. "Ελέγξτε
      το email σας" and the address. The `.eml` that arrives: subject "Επιβεβαιώστε τη διεύθυνση email σας για το
      SecretariArt" (encoded `=?utf-8?…?=` in the raw file), opening "Γεια σας," with **no name**, the button
      "Επιβεβαίωση της διεύθυνσης email μου", "Ή ανοίξτε αυτή τη διεύθυνση:" under it, and a Greek footer; open the
      `.html` beside it: `<html lang="el-GR">`, Greek letters as letters (not `&#x…;`). The plain-text part says the
      same in Greek. Open the link: the confirm page is Greek; type a wrong password (Greek refusal under the field),
      then the right one: "Η διεύθυνση email σας επιβεβαιώθηκε" on Sign in, in Greek. Sign in: Greek (the account
      saved it, round 49).
    - **The account's language wins for its emails.** Each case with a fresh address or after the 5-minute wait (see
      "Identities"):
      - The Greek `student-n` above: press **English**, sign out, open Forgot password in **English** and ask for a
        link for that address: the reset email is **Greek** ("Γεια σας,"), because the account is saved as Greek.
      - An English-saved account (for example `admin-1` if the ledger says English): from a **Greek** page, Forgot
        password for it: the email is **English** ("Hello {first name},").
      - Register again with the Greek `student-n`'s address from an English page: the page answers in English,
        exactly as for a new address ("Check your email"); the "you already have an account" email is **Greek**.
      - An address with no account, from a Greek page: the page answers the same as for one that has an account, and
        no email arrives. Time a few presses of each kind roughly: no visible difference.
      - A new account registered on an English page: its confirmation is English; on a Greek page, Greek (it takes the
        page's language as its own).
      - Send the link again for an unconfirmed account, from the other language's page: the email follows the account.
    - **Emails that aren't translated yet.** A class change or receipt email sent to a Greek-saved account still comes
      in English in this step (steps 6 and 7). Its turn-off link opens a Greek page when the browser is in Greek.
    - **At 390×844.** In Greek, at phone width: Register (the longer labels and the password hint wrap, no overflow),
      Sign in (the switch, the box label and the forgot link fit), the refused Register form with every field showing
      its message, My account's email settings list, Join's role choice and Register an organisation's type list. Open
      the Greek confirmation `.html` at the same width: the button and the long address wrap inside the page.
      `browser_console_messages` on each: no errors.

### Greek alongside English: student and teacher pages (round 51)
51. **The pages students and teachers use, in Greek** (Greek step 3). Now translated: Home (every role's view,
    including an admin's "Needs your attention"), My schedule (Η εβδομάδα μου with the week grid and clash warnings,
    Διαθεσιμότητα, Δήλωση παρουσίας, Ποιοι έρχονται and a class's list), My payments (Πληρωμές) and the bell's page
    (Ειδοποιήσεις, its frame only), with the messages after each button there. Dates and amounts read the Greek way
    ("Δευτέρα 15 Δεκεμβρίου", "180,00 €"). Still English, **not** findings: the bell notices' own text (step 6; on a
    Greek page each is marked `lang="en"`), emails (step 7) and the admin pages around the shared parts (steps 4–5):
    in Greek, an admin page now shows the week grid, a class's list and role badges in Greek inside English
    surroundings; that mix is expected until step 5. Names that schools and people typed (courses, rooms, groups,
    schools, people, one-off charges' descriptions) stay as typed. **For the owner to judge** (note what you see;
    wording choices, not bugs): Home greets in Greek with no name ("Καλώς ήρθατε", "Γεια σας"); "ανά ώρα μαθήματος"
    for per class, and "ώρα μαθήματος" for one dated class; Ποιοι έρχονται, Πλήρες, Επόμενα; Εξοφλήθηκε, Μερικώς
    πληρωμένη, Ληξιπρόθεσμη από {date}, Προθεσμία: {date}, Εξοφλημένες και με απαλλαγή; Παρουσία, Δεν ήρθε, Τελικά ήταν
    εδώ; the floors and features (Απλό δάπεδο, Ελαστικό δάπεδο χορού, Τσιμεντένιο δάπεδο, Προβολικό, Συσκότιση); the
    clash sentence; "έκπτωση «…» …% για: …"; "{name} ζητά ένταξη ως «Σπουδαστής»". Four people, as in the demo
    (Giorgos, Dimitra, Petros, Elena), from the ledger: a **student** with monthly fees and a discount (Giorgos); a
    person who **teaches at A and studies at B**, `multi-1` or whoever the ledger shows (Dimitra); a **teacher** at
    one school with availability posted (Petros); the **teacher of a per-class course** with check-ins (Elena).
    - **Home, each of the four, in Greek.** The date at the top in Greek ("Δευτέρα 15 Δεκεμβρίου"); the heading
      "Γεια σας" with no name (press **English**: "Hello, {first name}"); the organisation cards (type in Greek, for
      example "Σχολή δραματικής τέχνης"; role badges Σπουδαστής / Εκπαιδευτικός), their quick links, today's and the
      coming classes (Επόμενα), fees to pay with Greek amounts, and the "Part of another school?" card. As `admin-1`
      in Greek with a join request waiting: "{name} ζητά ένταξη ως «Σπουδαστής»", "αίτημα στις {date}", **Εξέταση**
      and **Έγκριση** (press it: approved, back on Home). A fresh `student-n` with no school yet: "Καλώς ήρθατε" and the
      newcomer cards, all Greek. As the platform admin: the Πλατφόρμα panel and its counts.
    - **My schedule.** As each of the four: the week grid's days and times in Greek, each class "Τμήμα {group} · {room}"
      or "· διδασκαλία", the organisation filter, the empty state for someone with no classes. Phone width shows the
      same classes as a list per day.
    - **The clash, in both languages.** Set one up if the ledger has none: as B's admin, put a class of the group
      `multi-1` studies in at a time they teach at A (the warning saves it with a note). As `multi-1` in Greek, My
      schedule: "1 ώρα μαθήματος συγκρούεται." (or "{n} ώρες μαθήματος συγκρούονται."), a line per clash and, on the
      class, "Συγκρούεται με ώρα του μαθήματος {course} στη σχολή {school} ({start}–{end})."; the same on Home. Press
      **English**: "Clashes with {course} at {school} ({start}–{end})." Both name the **same** course, school and
      times, and nothing more about the other school (no room, teacher or group). In the grid, the hidden word before
      the class (read with `browser_snapshot`) is "Σύγκρουση:".
    - **Availability, as the teacher, in Greek.** Add a time: "Αποθηκεύτηκε: Τρίτη 17:00–20:00."; one touching it:
      "(ενώθηκε με όσα είχατε ήδη δηλώσει)"; one outside the school's days or hours: "Σημείωση: τα μαθήματα εκεί
      γίνονται μόνο …"; To before From: the message under **Έως**, in Greek; an empty form: each field's own message.
      Remove one: the question names the time and school, then "Αφαιρέθηκε: …".
    - **A check-in, in Greek.** As a student of a per-class course (the ledger's, or price one per class first),
      Δήλωση παρουσίας: the intro, "{price} ανά ώρα μαθήματος", "Απομένουν {n} θέσεις", each button's label naming the
      class and date. Check in: "Δηλώσατε παρουσία στην ώρα μαθήματος {course}, {date} στις {time}…" with the free
      cancellation deadline in Greek; press again on the same class from a second tab: "Έχετε ήδη δηλώσει παρουσία…".
      Cancel: the question in Greek (with "Θα χρεωθεί κανονικά (…)" when it's too late, if the school bills no-shows),
      then "Η δήλωση παρουσίας … ακυρώθηκε." A full class shows **Πλήρες**. Then the same once in **English**: as before.
    - **Who's coming and the class's list, as that teacher, in Greek.** Ποιοι έρχονται: each class "{n} από {m}
      δήλωσαν παρουσία", "σήμερα" on today's. Open one: the table's headings (Σπουδαστής, Κατάσταση, Ενέργειες) and
      states. After a class has started: **Δεν ήρθε** on a student ("{name}: σημειώθηκε απουσία."), then **Τελικά ήταν
      εδώ** ("{name}: σημειώθηκε παρουσία."); before it starts, the note that you can mark them once it does.
    - **Fees in both languages.** As the student in Greek, Πληρωμές: the card for each school, Προς πληρωμή /
      Ληξιπρόθεσμα, every fee worded in Greek: a monthly one "{course}, Δεκέμβριος 2026", a bundle "{bundle} (πακέτο
      μαθημάτων), Δεκέμβριος 2026", a per-class one "{course}, Νοέμβριος 2026: 4 ώρες μαθήματος × 12,00 €"; the states
      (Προθεσμία: {date}, Μερικώς πληρωμένη…, Ληξιπρόθεσμη από {date}, Εξοφλήθηκε, Απαλλαγή); "Οι εκπτώσεις σας: έκπτωση
      «{name}» {n}% για: {course}"; payments "{amount} στις {date} ({method})" with the method in Greek; and the
      "Εξοφλημένες και με απαλλαγή" list. A **one-off** charge stays exactly as the admin typed it. Then sign in as that
      school's admin (English) and open the same student under Payments: the **same** fees in English ("{bundle}
      (bundle), December 2026"), the same amounts, in the **same order** as the student sees them. Fees billed before
      this step (older months in the ledger) read in Greek too, unless their course was renamed since (then they keep
      their English: note which).
    - **The bell's page.** In Greek: the heading, intro, empty state, the hidden "Νέα:" before an unread notice
      (read it with `browser_snapshot`) and each **Άνοιγμα** link in Greek; each notice's own text English (that's step 6). With `browser_evaluate`, a notice's text element carries `lang="en"`; on an English page it carries none.
    - **At 390×844.** In Greek, each of the four's Home, My schedule (week list, Δήλωση παρουσίας, Ποιοι έρχονται, a
      class's list, Διαθεσιμότητα) and Πληρωμές: the longer Greek words ("ώρες μαθήματος συγκρούονται", "Εξοφλημένες
      και με απαλλαγή") wrap, buttons fit, nothing runs off or needs side-scrolling. `browser_console_messages` on
      each: no errors.

### Greek alongside English: the school's set-up as an admin (round 52)
52. **The admin set-up pages, in Greek** (Greek step 4). As `admin-1` in Greek. Now translated: Μέλη (with its
    remove, make-admin and turn-down pages), Κανόνες, Αίθουσες, Μαθήματα (a course's page, its groups and the group
    form), Πακέτα μαθημάτων, Εγγραφές (and a student's page there) and Ρυθμίσεις, with their islands, confirm
    questions, refusals and answers. Still English, **not** findings: the platform admin's turn-down page heading and
    its answers, Generate's "Working it out…", the schedule and payment admin pages (all step 5), bell notices (step 6)
    and emails (step 7). Notices your actions send **to other people** (the person removed, other admins, a student
    whose class changed) stay English too. On Ρυθμίσεις, " via SecretariArt" after the school's name is English on
    purpose (marked `lang="en"`). Names that schools and people typed stay as typed. **For the owner to judge**
    (wording, not bugs): «ώ.» and «λεπ.» ("1 ώ. 30 λεπ."); "Αφαιρέθηκε στις {date} από τη διαχείριση ({name})";
    «χωρίς ανάθεση καθηγητή»; «Το άτομο αυτό» / «το άτομο»; «Δικαιώματα διαχείρισης»; "{name}: …" when a name
    starts a sentence; «κατειλημμένες θέσεις»; «Με λίγα λόγια»; «στο τέταρτο της ώρας / στη μισή ώρα / στην ακέραιη
    ώρα»; the Greek placeholder examples («Α΄ έτος», «Μαύρο κουτί», «Απογευματινό»); «Ώρες μαθήματος» in the summary;
    «σε άλλον οργανισμό».
    - **Every page, as it opens.** Each page above in Greek: headings, intros, table headings, buttons, empty states,
      hidden labels (read them with `browser_snapshot`: "Επεξεργασία: {name}", "Διαγραφή: {name}") and placeholders.
      Note any word in Latin letters that nobody typed. Dates and counts read the Greek way.
    - **The islands, live.** Wait for `data-live="on"` before each. Μέλη: the filters (Όλοι, Διαχειριστές,
      Εκπαιδευτικοί, Σπουδαστές) narrow the table, each with its count; type in "Αναζήτηση με όνομα, email ή
      τηλέφωνο" (a Greek name, a Latin name, part of an email): the list narrows; type nonsense: "Κανένα αποτέλεσμα.".
      A person made admin by someone else: "Ορίστηκε «Διαχειριστής» στις {date} από τη διαχείριση ({name})"; by you:
      the "by you" line in Greek. Κανόνες: untick and tick days (the boxes read Δευ…Κυρ), change times, lengths and the
      teaching limit: "Με λίγα λόγια" follows at once, all Greek ("Ώρες μαθήματος Δευ–Παρ, …", "1 ώ. 30 λεπ.", "Χωρίς
      ημερήσιο όριο ωρών διδασκαλίας", "Χωρίς ημερομηνίες περιόδου: όλο τον χρόνο"); reload: the first paint says the
      same as the live summary did (no flash of English). A course's page, "Add students": "Φιλτράρισμα με όνομα"
      narrows the boxes. Then press **English** and check each island speaks English again.
    - **Confirm dialogs.** Press each and read the question (then cancel, so nothing changes): a new invite code
      ("Να δημιουργηθεί νέος κωδικός; …"), delete a room ("Να διαγραφεί η αίθουσα {name};"), a bundle, a course and a
      group (each names what goes, and how many classes leave the timetable), and remove an enrolment from a course's
      page and from a student's page ("Να αφαιρεθεί η εγγραφή ({student}) από το μάθημα {course};"). Use
      `browser_handle_dialog` to read and dismiss.
    - **Refused saves, under the field.** In Greek, each form empty, then wrong: a room or course or bundle or group
      with a name already used ("Υπάρχει ήδη αίθουσα με το όνομα {name}.", under the name field, the stored name
      quoted); Κανόνες with the day ending before it starts ("Η ημέρα πρέπει να τελειώνει μετά την έναρξή της." under
      **Η ημέρα τελειώνει**); turning down a request with no reason ("Γράψτε μια αιτιολογία, …" under the reason); Ρυθμίσεις
      with an office email that isn't one. Each message sits under its own field, not in an alert, the field is
      marked and focused (`browser_snapshot`: `aria-invalid`, `aria-describedby`). A clash when enrolling a student
      or giving a group a teacher: the alert in Greek; a clash with another school's class says only "ώρα μαθήματος σε
      άλλον οργανισμό" and a time, nothing more about the other school.
    - **Members' actions, in Greek.** Approve a waiting request ("{name}: εγκρίθηκε η ένταξη ως «Σπουδαστής»."),
      turn one down (with a reason), make someone admin (the heading "Δικαιώματα διαχείρισης: {name}", what they will
      be able to do, and "{name}: έχει ήδη δικαιώματα διαχείρισης εδώ." for an admin), remove a teacher of a group
      (the preview: their groups and "χωρίς ανάθεση καθηγητή"), then the Removed list: "Αφαιρέθηκε στις {date}
      από τη διαχείριση ({name})". The notice and email the removed person gets stay English (step 6/7).
    - **At 390×844.** In Greek, every page above: the longer Greek words and the islands' filters wrap, the table
      stacks with Greek labels, buttons fit, nothing needs side-scrolling. `browser_console_messages`: no errors.

### Greek alongside English: timetable, payments and the platform (round 53)
53. **The timetable, payment and platform admin pages, in Greek** (Greek step 5). As `admin-1` in Greek, then the
    platform admin in Greek. Now translated: Πρόγραμμα (the week, the class form and its live check), Generate
    («Αυτόματη δημιουργία») and the draft, the payment pages (Τιμές with its island, Ρυθμίσεις και εκπτώσεις,
    Δηλώσεις παρουσίας, the Books, a student's payments, charge cards and Record payment) and the platform pages
    (requests, all organisations, turn down). Admin pages should now be **all Greek** (step 3's mixed pages are over).
    Still English, **not** findings: bell notices (step 6) and emails (step 7), and notices your actions send **to
    other people**; " via SecretariArt" after a school's name on the approval page (marked `lang="en"`, step 7); a
    draft made before this step whose reason stays English (marked `lang="en"`) until the next Generate, and its
    group labels "(group B)". Typed names stay as typed. **For the owner to judge** (wording, not bugs): the words
    listed in `docs/plans/2026-12-11-greek.md`, "Decisions during step 5" («Αυτόματη δημιουργία», «Γίνεται ο
    υπολογισμός…», «Συμπλήρωση των κενών» / «Από την αρχή», «Έμειναν εκτός», «Δεν μπορεί να μπει εδώ» / «Μπορεί να μπει
    εδώ, με σημείωση» / «Ταιριάζει», «Μηνιαία δίδακτρα», «Εξοφλημένα ή με απαλλαγή», «ένα άτομο» and the rest).
    - **Every page, as it opens.** Each page above in Greek: headings, intros, table headings, buttons, empty states,
      hidden labels (`browser_snapshot`) and placeholders. Note any word in Latin letters that nobody typed. Fees read
      in Greek ("… Δεκέμβριος 2026"), amounts the Greek way ("180,00 €").
    - **Clashes, refused and noted.** In the class form, put a class in a room that's in use: the live check says «Δεν
      μπορεί να μπει εδώ» and "Η αίθουσα {room} είναι κατειλημμένη: …"; save anyway: refused, in Greek. A room with
      fewer places than the group: «Μπορεί να μπει εδώ, με σημείωση», and the save keeps the note in Greek. A free
      slot: «Ταιριάζει». Days, times and minutes in the messages read the Greek way. A clash with another school's class
      names nothing more than the English does. Then press **English** and repeat one: the same facts, in English.
    - **Generate and the draft.** Press **Generate**: the button reads «Γίνεται ο υπολογισμός…» while it works and
      can't be pressed twice. On the draft, «Έμειναν εκτός» lists what couldn't be placed, each reason in Greek;
      groups read "Course · Group" as typed. Press **English**: the same draft's reasons in English. If another admin
      account of the same school reads English, open the draft as them too: each sees their own language.
    - **Payments, refused and done.** In Greek: Τιμές with an amount that isn't a number and with a negative one (the
      message under that row's field); the price unit switch in the island («Μηνιαία δίδακτρα» / «Ανά ώρα μαθήματος
      που παρακολουθείται»); a discount given twice; Record payment with no amount; waive a charge; change a fee's
      amount. Each answer in Greek, under its field where it belongs. In the Books, search "Δεκέμβριος" and then
      "December": both find December's fees; search a course's name and a student's name.
    - **The platform admin.** As the platform admin in Greek: the requests (an organisation name that could pass for a
      site is flagged, the explanation in Greek), all organisations, and turning a request down with no reason, then
      with one (the heading, the refusal under the field, the answer, all Greek). Approving or turning down a request
      already handled (a second tab) says «Αυτό το αίτημα έχει ήδη διεκπεραιωθεί.».
    - **At 390×844.** In Greek, the week, the class form, the draft, the Books and a charge card: longer Greek words
      wrap, tables stack with Greek labels, nothing needs side-scrolling. `browser_console_messages`: no errors.

### Greek alongside English: bell notices in each person's language (round 54)
54. **One action, two languages on the bell** (Greek step 6). Bell notices are now worded for each reader, in the
    language saved on **their** account (none saved: English), whatever language the admin who caused them reads.
    Each is worded once, when made, and keeps those words: switching later doesn't change older notices. Before you
    start, note in the ledger which notices each account already has: they were written in English and stay so.
    Emails (made from these notices) are round 55's; here, judge only the bell. **For the owner
    to judge** (wording, not bugs): the words in `docs/plans/2026-12-11-greek.md`, "Decisions during step 6"
    («Πριν: … Τώρα: …», «βγήκε από το ωρολόγιο πρόγραμμα», «κάποιος από τη διαχείριση» and the rest).
    - **Set up the readers.** Pick two students in one group of `admin-1`'s school. Sign in as the first and press
      **Ελληνικά** (saved on the account); as the second, press **English**. Leave the group's teacher as they are
      (never chose: English expected).
    - **A class moved.** As `admin-1`, in **English**, move that group's class to another time and room. The first
      student's bell: «… μεταφέρθηκε. Πριν: … Τώρα: …» with Greek days and times; the second's and the teacher's: the
      same facts in English. Then do it again as `admin-1` in **Greek**: the students' languages don't change (the
      admin's language never leaks into others' notices). Save the class unchanged: nobody is told. Change only the
      room: everyone is told, and check-ins for that class stay.
    - **More kinds.** With the same readers: a new class and a removed class; a check-in cancelled by a move (the
      Greek student's notice says why, and where to check in again); moving the Greek student to another group and
      ending an enrolment; a teacher assigned to and taken off a group (with the teacher saved as Greek for this one);
      a payment recorded, removed and waived, a new one-off charge (amounts the Greek way, "180,00 €"); approving a
      join and turning one down with a reason (the reason as typed, in «…»); making someone admin and removing a
      member (the other admins' notices, each in their own language; a removal by the person themselves). As the
      platform admin, approve or turn down a request from an account saved as Greek.
    - **Old and new, marked.** On a Greek student's bell page: new notices Greek, older ones English. With
      `browser_snapshot` or the HTML: an older notice carries `lang="en"`, a new Greek one no `lang`. Press
      **English**: the Greek notices stay Greek and now carry `lang="el"`; the page around them is English.
    - **Long text.** Turn a join request down with a reason near 500 characters: the bell shows it cut with «…»,
      never half a character (try an emoji near the end); the `.eml` has the whole reason (English around it).
    - **At 390×844.** A Greek bell page with long notices: they wrap, nothing needs side-scrolling.
      `browser_console_messages`: no errors.

### Greek alongside English: emails in each person's language (round 55)
55. **One action, two languages in the Pickup folder** (Greek step 7). Notification emails now follow the
    recipient's saved language, like their bell (none saved: English); the admin's language never leaks into them.
    The emails are `.eml` files in `qa/reports/mail` (with an `.html` beside each). Ask whoever starts the QA app for
    `$env:Email__GroupMinutes = '2'` so class emails arrive in about three minutes. **For the owner to judge**
    (wording, not bugs): the words in `docs/plans/2026-12-11-greek.md`, "Decisions during step 7" (subjects, leads,
    buttons, footer reasons, «{N} αλλαγές στο πρόγραμμά σας», the "more news" email).
    - **Set up the readers.** As round 54: two students in one group of `admin-1`'s school, the first saved as
      **Ελληνικά**, the second **English**; the teacher never chose.
    - **A class moved.** As `admin-1`, in **English**, move that group's class. Wait for the emails. The Greek
      student's `.eml`: sender «{School} μέσω SecretariArt» (the `From:` header encoded `=?utf-8?…?=`; the school's
      name as typed), subject «{School}: άλλαξαν οι ώρες μαθημάτων σας», greeting «Γεια σας,» with **no** name, the
      change in Greek, the lead «Οι ώρες μαθημάτων σας βρίσκονται στο Πρόγραμμα» and button «Άνοιγμα του
      Προγράμματος», a footer reason «Λαμβάνετε αυτό το email επειδή έχετε τον ρόλο «Σπουδαστής» στη σχολή …». The
      English student's and the teacher's: all English, "{School} via SecretariArt", "Hello {first name},". In each,
      the plain-text part and the `.html` say the same; the `.html` has `lang="el-GR"` (or `en-GB`) on its root. Do it again
      as `admin-1` in **Greek**: nothing changes for the readers.
    - **A merged email.** Within the grouping minutes, make three class changes to the Greek student's group (move,
      add, remove): **one** email «{N} αλλαγές στο πρόγραμμά σας», each change its own Greek sentence, oldest first.
      Then switch that student to **English** between two changes: the email's frame (subject, greeting, footer,
      button) follows the newest change's language, and each change keeps the language it was written in.
    - **More kinds, in Greek.** A cancelled check-in («ακυρωμένες δηλώσεις παρουσίας»; the bell's "check in on your
      Schedule" is the lead here, not repeated in the body), a teacher assigned to a group (saved as Greek), a payment
      recorded and a new charge (amounts "180,00 €"; these wait until 08:00 if made 22:00–08:00), making someone admin,
      removing a member («Δεν έχετε πλέον τον ρόλο … στη σχολή …»), approving and turning down a join request from a
      Greek account (the reason as typed). As the platform admin, approve an organisation request from a Greek
      account: sender plain "SecretariArt", no Reply-To, footer reason in Greek.
    - **The office email.** As an admin in **Greek**, change the office email on Settings (the page shows the sender
      as «{School} μέσω SecretariArt»; in English, "via"). Other admins get «άλλαξε το email γραμματείας», each in
      their own language, with the Greek replies note. The **old** address's note is in the changing admin's
      language and names neither that admin nor the new address.
    - **"More news".** Push a Greek account past 20 emails in a day from one school (round 45's method): the 21st is
      «{School}: περισσότερα νέα στις Ειδοποιήσεις», in Greek, with a button to the Notifications page.
    - **The turn-off link.** From the Greek student's class email, open «Απενεργοποίηση…» signed out, in a browser set
      to **English** (no cookie): the page is English (it follows the visitor, never the account). Press **Ελληνικά**:
      Greek. Turn it off: the next class change rings the Greek bell but sends no email. The `.eml`'s
      `List-Unsubscribe` header is unchanged.
    - **Old rows.** Any email queued before this step (an older round's, still waiting) goes in English. Not a finding.
    - **At 390×844.** Open a Greek `.html`: long Greek subjects and buttons wrap, nothing needs side-scrolling.

### Calendar export: the download (round 56)
56. **Your classes as a calendar file** (calendar step 1, `docs/plans/2026-12-15-calendar-export.md`). My schedule's
    **Week** tab now ends with a card, "Your classes in your calendar" («Οι ώρες μαθημάτων σας στο ημερολόγιό σας»),
    with one button, "Download for your calendar" («Λήψη για το ημερολόγιό σας»). It saves
    `secretariart-classes.ics`: the person's classes across all their schools, worded in their **saved** language. Click
    the button as a person would (don't type the file's address), then read the saved file with the Read tool: it's
    plain text. If you can open it in a calendar app on this machine, do that too; if not, say so in the report (the
    owner will try it on a phone). Since step 2 the card also holds the subscription link (round 57), above the
    download under "Or download a copy". **For the
    owner to judge** (wording, not bugs): the card's words in both languages, and "Teaching:" / «Διδασκαλία:».
    - **A student (Giorgos' part).** As a monthly student of `admin-1`'s school saved as **Ελληνικά**, download. The
      file starts `BEGIN:VCALENDAR`, has `X-WR-CALNAME:SecretariArt: Τα μαθήματά μου`, one `VTIMEZONE` for
      `Europe/Athens`, and one `VEVENT` per weekly class: `SUMMARY` "{Course} · {Group}" as typed, `LOCATION`
      "{Room}, {School}", `DESCRIPTION` the school and «Το πρόγραμμά σας:» with an address that starts with the QA
      app's and ends `/schedule`, `DTSTART;TZID=Europe/Athens:` on the class's day and hour, and
      `RRULE:FREQ=WEEKLY;UNTIL=…Z`. Check against the Week tab: same classes, days, hours and rooms. The first date is
      the first meeting, on or after the term's start and four weeks ago, that **starts after** the class was last
      changed (the moment, not the day: changed at 21:20 on a Thursday, a 10:00 Thursday class starts the next week);
      the `UNTIL` falls on the last meeting on or before the term's end (in UTC, so two or three hours earlier than
      the class's start).
    - **Both schools, teaching first (Dimitra's part).** As `multi-1` (teacher at A, student at B), saved as
      **Ελληνικά**: one file with both schools, the classes she teaches marked «Διδασκαλία: …», each event naming its
      own school in `LOCATION` and `DESCRIPTION`. A class she both teaches and takes (set one up in one school if
      none exists: as that school's admin, enrol the group's teacher, who is also a student there, in their own
      group) is there **once**, as teaching. The 22 Dec run had no such case: do this one.
    - **In English.** Press **English** (it saves the account's language too) and download again: "SecretariArt: My
      classes", "Teaching: …", "Your schedule: …"; course, group, room and school names unchanged. Then put the account
      back as the ledger says. The browser's own language (Accept-Language) alone changes nothing: the file follows
      the saved language.
    - **No names.** Search the file for the teacher's name, other students' names and any email address: none.
      (`UID:class-{n}@secretariart` and `UID:checkin-{n}@secretariart` are identities, not addresses.) No prices, no
      clash notes.
    - **A moved class.** Note one class's `UID`, `DTSTART` and `SEQUENCE`. As `admin-1`, move that class to another day
      and hour. Download again as the student: the **same** `UID`, the new day and hour, a higher `SEQUENCE`, and the
      first date no earlier than today (nothing in the past at the new time). Change only its room: same `UID`, new
      `LOCATION`, `SEQUENCE` higher again. Downloading twice in a row with no change gives the same `SEQUENCE`.
    - **Moved to earlier today (C1).** In the afternoon, move a class to an hour **earlier today** (say 09:00 on
      today's weekday): the series starts **next week** at 09:00, not this morning (a class that never happened).
      Change only the room of a class that met earlier today: it also starts next week, so this morning's class
      never shows in the new room. Then move a class to an hour **later today**: today's meeting is in.
    - **Two changes in one minute (C2).** Move a class to Wednesday, fetch, move it straight back (within the same
      minute), fetch again: `SEQUENCE` is higher each time, never the same with different `DTSTART`s. It's the
      seconds since 2020 now (about 220 million), not minutes (about 3.6 million): the first fetch after the fix
      jumps up, which is expected.
    - **Deleting a class.** As the school's admin, delete one weekly class (on a spare school, or one you can put
      back): it's gone from the next file and the feed, and any upcoming check-ins to it are gone too. The 22 Dec run
      didn't delete one: do this.
    - **Renaming (C4, known).** Renaming a room, group, course or school changes `LOCATION`, `SUMMARY` or
      `DESCRIPTION` but **not** `SEQUENCE` or `LAST-MODIFIED` (those tables don't record when they changed). Known
      and accepted for now: note it, don't file it.
    - **Per-class students.** A student whose only course is paid per class attended, with no check-ins: **no** card on
      the Week tab. Check in to two dated classes: the card appears, and the file has two single events (`UID:checkin-…`,
      no `RRULE`). Cancel one: it's gone from the next file. That course's teacher gets it as a weekly series.
    - **Card hidden when the file would be empty.** No card for an admin with no classes, for an account with no live
      membership, for someone removed from their only school, or when the term ended yesterday (since step 2 the card
      still shows, without the download, for someone with a link). A removed `multi-1` at B keeps only A's classes in
      the file.
    - **A term that ended yesterday.** On a spare school's Rules, set the term's end to yesterday. Its students and
      teachers who study or teach nowhere else get no card and no download; someone with a link keeps the card (link,
      "Turn off", no download) and the feed is an empty calendar (200, no `VEVENT`). Someone at a second school keeps
      only that school's classes. Put the date back. The 22 Dec run didn't do this.
    - **Typed names.** On a spare school, name a course or room with `;`, `,`, a backslash, Greek letters and an emoji,
      and one name over 80 characters. The file shows `\;`, `\,` and `\\`, long lines are cut and carry on the next
      line after one space, never in the middle of a Greek letter or emoji; read back in a calendar app (if you have
      one) the names look as typed.
    - **Signed out.** Copy the button's address while signed in, sign out, and open it by hand (an access-control
      probe): the sign-in page, never a file.
    - **At 390×844.** The card fits, the button is reachable, nothing needs side-scrolling; in Greek too.

### Calendar export: the subscription link (round 57)
57. **A private link your calendar app follows** (calendar step 2, `docs/plans/2026-12-15-calendar-export.md`, "As
    built (20 Dec)"). The calendar card on My schedule's **Week** tab now starts with "Keep your calendar up to date"
    («Το ημερολόγιό σας πάντα ενημερωμένο») and a button, "Make a subscription link" («Δημιουργία συνδέσμου
    συνδρομής»); the download from round 56 follows under "Or download a copy" («Ή κατεβάστε ένα αντίγραφο»). With a
    link, the card shows it in a read-only box, "Copy link", "Open in calendar app", short Google, Apple and Outlook
    instructions, "Make a new link" and "Turn off" (both ask first). The link is `/calendar/{43 characters}.ics` and
    opens **without signing in**. Google can't reach `localhost`, so subscribing from Google isn't possible here: not a
    finding (step 3 checks it with a public address). The three new limits (`CalendarFeed`, `CalendarFeedUnknown`,
    `CalendarLink`) run at their real values unless `qa/start-qa-app.ps1` raises them: if you get "too many
    requests" after about 10 presses of the buttons in 10 minutes, note it and wait, it's not a finding. **For the
    owner to judge** (wording, not bugs): the card's words and the two questions, in both languages.
    - **Make it (Greek).** As `student-3` saved as **Ελληνικά**, press «Δημιουργία συνδέσμου συνδρομής». The page comes
      back at the card with «Ο σύνδεσμος του ημερολογίου σας είναι έτοιμος: …», the link in the box (starting with
      the QA app's address), «Αντιγραφή συνδέσμου», «Άνοιγμα στην εφαρμογή ημερολογίου» (its address starts
      `webcal://`), the instructions and the two buttons. Reload: the same link (it's shown again, not made again).
      With a link showing, the page's response has `Cache-Control: no-store`.
    - **Copy.** Press «Αντιγραφή συνδέσμου»: it says «Ο σύνδεσμος αντιγράφηκε», and the clipboard holds exactly the
      box's text (if the browser refuses the clipboard, a prompt offers the link: copy from there). With JavaScript
      off (or before the page has finished starting), there's **no** copy button at all, just the box: no dead
      control.
    - **Anonymous fetch.** Open the link in a fresh browser context with no cookies: a calendar file, not a page or
      the sign-in screen, `Content-Type: text/calendar; charset=utf-8`, `Cache-Control: private, max-age=900`,
      `X-Robots-Tag: noindex`, `Referrer-Policy: no-referrer`, and `Content-Disposition: inline;
      filename="secretariart-classes.ics"`. Its events match round 56's download for the same person, in **Greek**
      (the saved language), even though the fresh context sends English (Accept-Language). A `HEAD` request (if you
      can send one) answers the same headers with no body. If the browser saves the file, it's named
      `secretariart-classes.ics`, never after the token (C5).
    - **New link, old one 404.** Note the link, press «Νέος σύνδεσμος», answer the question: a different link and
      «Ορίστε ο νέος σύνδεσμος του ημερολογίου σας. …». The **old** address now gives the site's ordinary 404 page,
      the same as a made-up token of 43 characters and as `/calendar/abc.ics`; the new one works. Compare the three
      404s: no difference beyond the page's hidden form token and the address it names.
    - **Case matters.** Take the working link and swap the case of one letter in the token (`a`↔`A`): 404. Swap a
      `-` for `_`: 404.
    - **Anything else under `/calendar/` (C3).** Signed out, open the working link with `.ics` cut off, then
      `/calendar/abc`, `/calendar/a/b` and `/calendar/` itself, and send a `POST` to the link without `.ics` (if you
      can): each gives the same ordinary 404 as a dead token, with `X-Robots-Tag: noindex` and `Referrer-Policy:
      no-referrer`, **never** a redirect to sign-in (no token in any `ReturnUrl`). Signed in, the same.
    - **Turn off.** Press «Απενεργοποίηση», answer the question: «Ο σύνδεσμος του ημερολογίου σας απενεργοποιήθηκε…»,
      the card is back to the «Δημιουργία…» button, and the old link gives the same 404. Turning on again gives a new
      link, never the old one.
    - **In English.** Press **English** and repeat make, copy, new link and turn off: "Make a subscription link",
      "Copy link" / "Link copied", "Open in calendar app", "Make a new link", "Turn off", and the flash messages
      "Your calendar link is ready…", "Here's your new calendar link…", "Your calendar link is turned off…". The
      feed's text is now English too (it follows the saved language). Put the account back as the ledger says.
    - **Two schools, one link (Dimitra's part).** As `multi-1`, make a link: one feed with both schools, as her
      round 56 download. As `admin-2` (school B), remove `multi-1` from B: the same link still works, and B's classes
      are gone from it.
    - **Removed from the only school.** Use a spare student with a link who studies at one school only. As that
      school's admin, remove them: their link gives 404 at once. Let them join again with the invite code and be
      approved: the card offers «Δημιουργία…» / "Make a subscription link", **no** link, and the old address stays
      404.
    - **Losing only Admin.** Set one up if none exists: at a school with two admins, make a teacher who has classes
      an admin too (Make admin), have them make a link, then, as the other admin, remove them with only **Admin**
      ticked. Their link still works and their classes are still in it. The 22 Dec run had no such account: do this.
    - **The card for a link with no classes.** Someone with a link whose classes are all gone (a term ended, or a
      per-class student whose check-ins were cancelled) still sees the card with the link and "Turn off", but no
      download.
    - **Signed out, the buttons.** Signed out, post to `/schedule/calendar-link` by hand (an access-control probe):
      the sign-in page, nothing made. Signed in, a post without the page's form token is refused (400).
    - **Nothing leaks.** The link appears in no email and no bell notice (check the `.eml` files after making one).
      List every token you used in the report; if you can read the QA app's console output, search it for each
      token: it must not appear.
    - **The refused-fetch log line.** Start the QA app with `-RealRateLimits` (or ask the operator to), then fetch
      made-up tokens from one address until you get 429 (`CalendarFeedUnknown`, 30 a minute). The app's console
      shows the refusal with the path written `/calendar/…`, never a token; search it for the tokens you sent. The
      22 Dec run couldn't reach this line (limits raised).
    - **At 390×844.** In Greek and English: the box, copy and open buttons and the two small buttons wrap, nothing
      needs side-scrolling, and the long link stays inside the box (it may scroll within it).

### Cleaning up never-confirmed accounts: the 14-day sentence (round 58)
58. **The sign-up is removed after 14 days** (membership history and clean-up step 2,
    `docs/plans/2026-12-28-membership-history-and-cleanup.md`, part A). An account whose address nobody confirms is
    removed after 14 days by a nightly job at 02:00 Athens time; the person can simply register again. You can't wait
    14 days, so this round checks only what people read. Use a fresh `student-n` for each case (the 5-minute rule
    under "Identities") and count `.eml` files only. **For the owner to judge** (wording, not bugs): the sentence in
    both languages.
    - **Register (English).** Press **English**, register a fresh `student-n`. "Check your email" now has, under the
      "send the link again" line and above **Go to sign in**: "If you don't confirm your email address within 14
      days, the sign-up is removed and you can simply register again." The confirmation `.eml` (and its `.html`) has
      the same sentence after the button and the "Choose a new one" link, before "If you didn't create an account…".
    - **Register (Greek).** Press **Ελληνικά**, register another fresh `student-n`. The page: «Αν δεν επιβεβαιώσετε τη
      διεύθυνση email σας μέσα σε 14 ημέρες, η εγγραφή διαγράφεται και μπορείτε απλώς να εγγραφείτε ξανά.» The
      confirmation email (subject «Επιβεβαιώστε τη διεύθυνση email σας για το SecretariArt») has the same sentence in
      Greek, in both parts. No English left on the page or in the email.
    - **Send the link again.** From Sign in's "Send the link again", in each language: the answer page has the same
      sentence (English, then Greek) for an unknown address, a confirmed one (`student-1`'s) and one waiting. The
      page must read **exactly** the same for all three apart from the address: compare them. Only the waiting one
      gets an `.eml`, with the sentence.
    - **An address that already has an account.** Register again with `student-1`'s address: the page has the
      sentence too (it's the same page for every address). The "You already have a SecretariArt account" email does
      **not** have it (only confirmation emails do).
    - **Confirming still works.** Confirm one of this round's accounts as under "Identities": nothing else changed.
    - At 390×844, in both languages: the sentence wraps and nothing needs side-scrolling.
    The removal itself can't be seen in one run: it happens at 02:00, to accounts made more than 14 days earlier.
    On the QA app it runs for real (see the note under "Identities" and the ledger section).

### Membership history: a person's History page (round 59)
59. **Every change to someone's roles at the school** (membership history step 4,
    `docs/plans/2026-12-28-membership-history-and-cleanup.md`, part B). Members now has a **History** link («Ιστορικό»)
    for each person, and it opens `/admin/{orgId}/members/{userId}/history`: "History: {name}", the roles they hold
    or held here (with "waiting for approval", "turned down" or "removed" beside any that isn't live), then
    "Changes", newest first. Each line says what happened, then the date and time (Athens) and who did it. Use school
    A (`admin-1`) and check every line against the ledger's "Membership changes" list. **For the owner to judge**
    (wording, not bugs): the sentences in both languages, especially the Greek «Ορίστηκε πρώτος διαχειριστής της
    σχολής», «Ανατέθηκε ο ρόλος «Διαχειριστής»» and «από τη διαχείριση ({name})».
    - **The links, from every list.** As `admin-1`, on Members: a **History** button in each row of the people table
      (beside Make admin… and Remove…); a **History** link under the details of each waiting request (not among
      Approve and Turn down); and one in each row of the **Turned down** and **Removed** lists (open them). Each opens
      that person's page. With a screen reader or the accessibility tree, each says "History {name}" (or "History:
      {name}"), not just "History".
    - **What a page shows.** Make a fresh history if you need one: a `student-n` joins A, `admin-1` turns them down
      with a reason, they ask again, `admin-1` approves, then removes them. Their page lists, newest first: "Removed as
      a student · {time} · by you", "Approved as a student · … · by you", "Asked again to join as a student, after
      being turned down", "Request to join as a student turned down · … · by you" with "Reason: "…"" under it, and
      "Asked to join as a student". Asking names nobody after the time. The roles box says "removed". Sign in as
      another admin of A (round 41's): the same page now says "by {admin-1's name}" instead of "by you".
    - **The reason as text.** Turn someone down with the reason `<b>bold</b> & "quotes" <script>x</script>` (and a
      second line, if the box allows it). Their History shows those characters literally, nothing bold, no script,
      the line break kept. Nobody else's page, no island and no email gains the reason.
    - **The first admin.** `admin-1`'s own page: "Made the first admin · {time} · when SecretariArt approved the
      school". No platform admin is named anywhere on any History page.
    - **Old rows under the note.** On the QA database, people who joined before 28 Dec (step 3) have changes filled in
      from what was kept. They come **last**, under one line with an ⓘ: "Earlier changes weren't recorded one by one;
      this is what was kept." Changes made since sit above that note, never below it. Someone with only new changes
      has no note.
    - **Make admin and self-removal.** Make a teacher an admin (round 41): their page gains "Made an admin · … · by
      you". An admin who removes themselves from a role: "Removed themselves as {role}", with no "by". Members says
      the same (QA H1): another admin opens Members → **Removed** and reads "Removed themselves on {date}" on that
      row, never "by {their own name}" (Greek «Αποχώρησε στις {date}», never «από τη διαχείριση»). If that person asks
      to come back, their waiting request reads "They removed themselves on {date}" («Αποχώρησε στις {date}»). An
      admin who took off only their own teacher or student role reads "Removed yourself on {date}" («Αποχωρήσατε
      στις {date}») on their own row.
    - **Same 404 for everyone outside.** As `admin-1`, open the History address of a person who belongs only to
      school B (take their id from `admin-2`'s Members), and the same address with a made-up id (change a few
      characters). Both give the site's ordinary 404 page, the same apart from the address asked for: no name, no
      roles, no hint that the first id exists. `multi-1` (teacher in A, student in B) shows only their A teaching on
      A's page, and only their B studying on B's.
    - **Teachers and students refused.** As a teacher of A, then a student of A, open someone's History address
      directly: access denied, as for Members. As `admin-2`, open A's address for one of A's people: access denied
      too. Signed out: the sign-in page.
    - **In Greek.** Press **Ελληνικά** and repeat the page reads: «Ιστορικό: {name}», «Ρόλοι στη σχολή», «Αλλαγές»,
      «Εγκρίθηκε ως …», «… από εσάς», «… από τη διαχείριση ({name})», the note «Οι παλαιότερες αλλαγές δεν
      καταγράφονταν μία μία· αυτά είναι όσα κρατήθηκαν.» No English left apart from typed names and reasons, and
      dates written the Greek way. The page says "school" («σχολή»), never "organisation".
    - **Three widths.** At 1280×800, 820×1180 and 390×844, in both languages: on Members, a people-table row's three
      buttons stay on one line at 1280 and wrap (right-aligned) at the smaller widths, Remove never hidden behind a
      sideways scroll; the waiting list's History link sits under the details. At 390, the page itself never scrolls
      sideways (only the table may, inside its box). On the History page, long names, reasons and the role badges
      wrap with nothing cut off. The People table's search box shows its whole hint, "Search by name, email or phone"
      and «Αναζήτηση με όνομα, email ή τηλέφωνο», at all three widths (QA H2: at least 21rem wide from 768px; at 390
      it takes the full width, with slightly smaller type).

### Membership history: Member changes, the school-wide list (round 60)
60. **Every change at the school, newest first** (membership history step 5, owner Q6). Members has a new **Member
    changes** button («Αλλαγές μελών») at the top, beside the invite bar, and so does every History page. It opens
    `/admin/{orgId}/members/changes`: each row is the person's name (a link to their History) and the same line as on
    their page, 50 a page, newest first, with a search box and **Newer** / **Older** links. Use school A (`admin-1`)
    and check rows against the ledger's "Membership changes" list.
    - **The links in.** From Members and from any History page, **Member changes** opens the list; **Back to Members**
      returns. Each row's name opens that person's History. Old filled-in rows come last, under the same ⓘ note as on
      a History page.
    - **Paging Older and Newer.** You need more than 50 changes at A. If there aren't, make them (join, turn down,
      ask again, approve, remove, over several `student-n`, and log each in the ledger). The first page: 50 rows, an
      **Older** link, no **Newer**. Press **Older**: the address gains `?older={number}-{number}`, and the rows carry
      on from where page 1 stopped, none repeated, none missing (compare the last row of page 1 with the first of page
      2). Press **Newer**: back to page 1 exactly. Now, with page 2 open, make one more change in a second tab and press
      **Newer**: you get the 50 rows just above page 2's first row, **without** the new change, and a **Newer** link
      of their own. Press it: the newest page, with the new change at the top. That second press is expected (QA H3,
      `docs/NOTES.md` section 13): **Newer** shows the rows just newer than where you were, and those didn't change.
      What matters is that across all the pages no row repeats and none is skipped; then press **Older** and check
      the same. The last page has no **Older**.
    - **Search.** Type a person's first name, then their last name, then both, "First Last" **and** "Last First" (QA
      H4: offices often write the surname first): only their changes each time. The words match one by one, so a
      part of each works too (`Pap Ele`); one word from one person and one from another finds nobody. For
      a Greek-named person (rename a QA account's first name in My account to, say, «Δήμητρα» if none exists), search
      `Δημητρα` (no accent), `ΔΗΜΗΤΡΑ` (capitals) and `  Δημητρα   Last  ` (spaces at the ends and doubled inside):
      all find them, and the box shows the tidied text (`Δημητρα Last`). With more than 50 matches, **Older** keeps
      the search (`?q=…&older=…`). Search `admin-1`'s name: only their own changes (made admin, any of
      their roles), never the rows of people they approved or turned down; search words from a turn-down reason:
      nothing (names only).
    - **No matches.** Search `zzzz`: "No changes for anyone matching "zzzz"." and a **Show every change** link, with
      a space between the sentence and the link. The link opens the full list, empty box.
    - **Another school's cursor or search.** As `admin-2`, open B's Member changes, go **Older** if you can, and copy
      the `older=` value. As `admin-1`, paste it into A's address (`/admin/{orgIdOfA}/members/changes?older=…`): only
      A's people, never one of B's. Search A's list for a B-only person's name: "No changes for anyone matching". Open
      B's address as `admin-1`: access denied.
    - **Refusals that aren't errors.** Each of these shows A's newest page, never an error page: `?older=abc`,
      `?older=-5-3`, `?older=1-2-3`, `?older=99999999999999999999-1`, `?newer=` (empty), and both `?older=…&newer=…`.
      A search of 300 characters is cut, not refused (the box holds the first 100). Teachers and students of A get
      access denied; signed out, the sign-in page.
    - **Never cached.** In DevTools (Network), the response for Member changes and for a History page has
      `Cache-Control: no-store`.
    - **Both languages.** Press **Ελληνικά**: «Αλλαγές μελών», «Αναζήτηση κατά όνομα» (the box's label), «Όνομα ή
      επώνυμο» (placeholder), «Αναζήτηση», «Νεότερες» / «Παλαιότερες», «Δεν βρέθηκαν αλλαγές για κανένα μέλος που να
      ταιριάζει με «…».», «Εμφάνιση όλων των αλλαγών». No English left apart from typed names and reasons.
    - **Three widths.** At 1280×800, 820×1180 and 390×844, in both languages: on Members, the **Member changes**
      button and the invite bar wrap tidily, nothing cut off; on Member changes, the search box takes the full width
      at 390, and **Newer** sits left, **Older** right. The page never scrolls sideways. Known, not new (left from
      before, in BACKLOG): at 320px wide in Greek, the invite bar's «Αντιγραφή συνδέσμου πρόσκλησης» text is about 4px
      taller than its button; note it only if it got worse.
    - **JavaScript off.** Turn scripts off (DevTools, Disable JavaScript) and repeat a search, **Older**, **Newer** and
      **Show every change**: all work, as plain page loads.

## Probes (in every round, wherever they apply)
- **Access control:** a student or teacher opens `/admin/{orgId}/members`; an admin of A opens
  `/admin/{orgIdOfB}/members` and tries to approve someone there; a non-platform user opens
  `/platform/organizations`; a signed-out visitor opens any page; a pending member tries to use the
  organisation.
- **Cross-organisation leaks:** change ids in URLs; check that lists show only the current organisation's data.
- **Validation:** empty, very long, Unicode/Greek and whitespace-only input; a duplicate email (on Register, since
  step 9, no error: "Check your email" as for a new one, and an email to that address); weak passwords; a
  duplicate organisation name; invalid, lower-case or regenerated (old) invite codes; joining the same
  organisation twice.
- **Robustness:** double-submitting a form; the back button after sign-out or after a POST; refreshing after a
  POST.
- **UI:** British English ("organisation"), clear messages after each action, no raw exception pages, and the
  layout at phone width (`browser_resize` to 390×844, then back to 1280×800).

## Reporting
- Write findings to `qa/reports/<yyyy-MM-dd>-run.md` (append if the file already exists). Each finding gets:
  **title**, **severity** (blocker / major / minor / cosmetic), **as who**, **steps**, **expected**, **actual**,
  and a **screenshot** (`browser_take_screenshot` with `filename` set to a full relative path such as
  `qa/reports/screenshots/round2-old-code-still-works.png`; a bare file name lands in the repo root).
- Report only what you actually saw. If you're unsure whether something is a bug, file it as a question.
- End each run with a short summary: what you covered, what you didn't, and the counts in the ledger.

## Ledger for milestone 2
Add these sections to `qa/reports/ledger.md`:
- **Rules** per organisation, as a one-line summary.
- **Classrooms**: organisation, name, capacity, floor, features.
- **Courses**: organisation, name, length × per week, needs, teachers, and each group with places, teacher and
  enrolled count.
- **Bundles**: organisation, name, courses.
- **Enrolments**: per organisation, which students take what.

Keep the counts at the end up to date.

## Ledger for milestone 3
Add these sections:
- **Availability**: teacher, organisation, day and times.
- **Timetable**: per organisation, each class's course, group, day, time, room and teacher.
- **Term dates** you set for the cross-organisation checks.

Note the probes that changed data and how you put it back.

## Ledger for milestone 4
Add these sections:
- **Prices** per organisation: each course's way of paying and amount, and bundle prices.
- **Payment settings** and **named discounts** per organisation; **discounts given** to students.
- **Charges and payments** you recorded (student, what, amount, paid, method), waived charges, one-off charges.
- **Check-ins**: student, class, date, cancelled (in time or late), marked as not there.

## Ledger for milestone 5
Add a **Generated drafts** section: organisation, mode, when, classes placed and not placed, used or discarded; and the
classes each used draft put in the timetable (replace that organisation's Timetable section). Note cancelled check-ins.

## Retesting
Before starting new rounds, retest the open findings in the latest run report and mark each one fixed or still
open. B1–B4 are fixed and retested. B5 (typing the address of a form-only action) was fixed after the last run:
retest it (`/schedule/availability`, `/account/logout`, `/admin/{id}/payments/charges/{id}/payments`). B14 (field
errors not linked to their fields) was fixed in Blazor step 22: retest it with the "field errors and focus" probes.
For the final run of milestone 7, the full retest list (B14, G6, G8, G9) is under "Milestone 7: the final run".
That run and its retest are done: B14 and B16–B19 are fixed and retested. B15 (the register page's password messages)
was confirmed fixed in round 38. Round 38's W1–W5 were fixed and retested on 4 Dec (all fixed); W6 (a crafted classroom value on the class form
said "Enter a whole number.") was confirmed fixed on 8 Dec. The B6 run (`qa/reports/2026-12-08-run.md`) found R1 (a
removed student's payments page offered Change enrolments, a 404, and the Discounts form) and R2 (your own remove page
said "they" under Teacher and in the intro); both were fixed after the run: retest them with round 39's student step
and round 43's "Yourself" step. The email notifications run (`qa/reports/2026-12-11-run.md`) found E1–E4 (a Reject
on a request already handled gave a bare 400; organisation request emails said "Sent by SecretariArt for {Org}"; the
"Email settings" link lost the Emails section through sign-in; a dangling `aria-describedby` on My account's email
boxes); all four were fixed and confirmed in that report's "Email retest".
The Greek run (`qa/reports/2026-12-15-run.md`, rounds 49–55) found L1–L12; all but L7 were fixed after the run.
Retest them, in Greek and then English:
- **L12** (major): sign in, open My account and leave it open for more than two minutes (the sign-in re-check runs
  every two minutes; the run saw it after about nine), then save each of its forms in turn (details, password, email
  settings): each saves with its message, never an error page. Both languages.
- **L11:** a merged class email whose changes were made before and after the person switched language: in the
  `.html`, each paragraph in the other language carries its own `lang`.
- **L8:** a charge with a discount such as "Staff family 12.5%": on a Greek page «12,5%», in English "12.5%".
- **L9:** money boxes (Prices, Record payment, a one-off charge, Change) are filled in «12,50» on a Greek page and
  "12.50" in English; both marks still save.
- **L10:** turn a request down with a long reason: the bell cuts it between words and closes the «…»; the `.eml` has
  it whole.
- **L3:** a class's check-in list: a space between its two sentences, both languages.
- **L1, L2, L4–L6:** the words now read «όσοι επηρεάζονται», «ακυρώστε την», «{N} μαθημάτων την εβδομάδα», «όσο το
  δυνατόν συντομότερα», «για το μάθημα X» / «για το πακέτο μαθημάτων X» / «για όλα τα μαθήματα», «δεν μπορούν».
  Also Make admin's button «Ανάθεση ρόλου διαχειριστή», and a group with no teacher «Χωρίς ανάθεση καθηγητή»
  (sentences too; «Χωρίς καθηγητή» on timetable blocks).
- **L7** (decided): the rules summary reads «Ώρες μαθημάτων Δευ–Σάβ, …»; «ώρα μαθήματος» stays one class.

The calendar run (`qa/reports/2026-12-22-calendar-run.md`, rounds 56–57) found C1–C5; C1, C2, C3 and C5 were fixed
after it. Retest them with the probes named after them in rounds 56–57 ("Moved to earlier today", "Two changes in
one minute", "Anything else under `/calendar/`", and the anonymous fetch's file name). C4 is known: don't file it.

The membership history run (`qa/reports/2026-12-28-run.md`, rounds 58–60) found H1–H4; H1, H2 and H4 were fixed after
it, and H3 is correct as it is. Retest them, in English and Greek:
- **H1:** round 59's "Make admin and self-removal" step: Members' Removed list and a waiting request say "Removed
  themselves on" / "They removed themselves on" («Αποχώρησε στις»), never "by" their own name; on your own row,
  "Removed yourself on" («Αποχωρήσατε στις»).
- **H2:** round 59's "Three widths": the People search shows its whole hint at 1280, 820 and 390, both languages.
- **H4:** round 60's "Search": "Last First" finds the person (`Ζαΐμης Θωμάς` for Θωμάς Ζαΐμης).
- **Also fixed:** after turning a request down, the English message says "…was turned down. You'll find it under
  Turned down recently…", not "rejected".
- **H3** (decided, not a bug): **Newer** after a change made between pages needs a second press to reach the new
  change. Don't file it; check only that no row repeats or is skipped.
Add a "History retest" section to the ledger: per finding, the account, its language, the width, what you did and
"fixed" or "still open", with a screenshot.

## Ledger for milestone 6
In the Accounts table, keep every account's current password and name (mark changed ones). Note the reset emails you used.

## Ledger for milestone 7
Nothing new to record beyond what you change: note it as usual, and put back what you can. Rounds 32–36 change
administration and payment data: record it under the milestone 2–5 sections' headings (a new "Milestone 7, part 2"
section in the ledger), and say what you put back. The payment toggle probes should save nothing; if a save goes
through, note it there and put back the price, the no-show setting or the discount. The field-error probes are meant
to be refused too: a classroom, bundle, charge or registration that goes through by mistake is noted and removed.

For the final run (round 37 and the retests), add a "Milestone 7, final run" section: the organisation you used, any
member approved or rejected with JavaScript off, a Rules change you saved and put back, students added to a group
(and removed again), a new invite code if one was made, and the G8/G9 drafts (time taken, classes per day, discarded).
An Enter in Add students' filter should add no one; if it does, note who was added.

## Ledger for milestone 8
Add a "Milestone 8" section: the organisation and teacher you used, the two groups for the teacher clash, the student
and charges you used on the payment pages, the organisation request you sent for the name check, and the pending
member or request you tried to reject. Round 38 should save nothing (apart from that request). If a classroom, course, group change, bundle, Rules change, class or availability goes through by
mistake, note it there (it's a finding too) and put it back. Note the Rules as they were before you started. For the
wording probes, note any account you registered, any password you changed (and its new value), any account you
locked, whether the app ran with `-RealRateLimits`, and the course whose Prices select you edited.

## Ledger for B6
Add a "B6" section, and keep the Accounts and Memberships tables true: a membership's status can now be **Removed**.
- **User ids** you read from Remove links (person, organisation), for the address probes.
- **Removals:** who, which roles, by whom, when, and what went with them (enrolments, groups left with no teacher,
  availability, discounts, cancelled check-ins, the per-class charge made at removal). Update the Enrolments,
  Courses (group teachers), Availability and discounts sections to match.
- **Bells and emails:** the `.eml` file name for each removal (and, from email notifications step 3, its `.html`).
- **One-off charges to former students:** who, what, amount, due date (they stay in the books like any charge).
- **Admins per organisation:** who was made admin, by whom, and who was removed as admin (including yourself).
- **Coming back:** each re-join (role, approved / rejected / left pending) and what was given back by hand.
- **Rights lost:** the pages you had open in tab 1 and whether anything saved.

What stays, by design: removed memberships stay Removed (they are never deleted; there's nothing to "undo" except
asking again with the invite code and being approved), and their charges stay in the books. What to put back so later
rounds still have their data: give the groups left with no teacher a teacher (or note them), re-enrol a returning
student if a later round needs them, and record the admins each school ends with (A should finish with `admin-1` as an
admin; the extra admins may stay, but note them, as a school with several admins changes what Members shows).

## Ledger for email notifications
Add an "Email notifications" section: for each action that sent emails, who did it, when, and the `.eml` (and
`.html`) names it produced per person; any email you expected and didn't get, or got twice; and whether the app ran
with `-RealRateLimits`. From round 44, an "Email settings" table: per person, which kinds are off, how (My account,
the turn-off page, one-click) and when, so later rounds know who should get no email for what. From round 45: the
`Email:GroupMinutes` the app ran with; for each grouped email, the changes it held and the `.eml` name; and per person
who reached the daily limit, the school, the date, the "more news under the bell" `.eml` and what came after it.
From round 46: each request decided (person or organisation, approved / turned down, by whom, the reason) with its
`.eml`, and the "already handled" attempts; for the overdue notice, each charge you set up (student, amount, due
date, left unpaid / paid / waived) and the `.eml` it produced the next morning, or "none".
From round 47: per school, its office email over time (set / changed / removed, by whom, when), so later rounds know
which `Reply-To:` to expect; for each change, the other admins' `.eml` and the note to the old address; and each
organisation name you requested with whether the approval page flagged it (and why) or the request page refused it.
From round 48 (and in every round after it): beside each account, "confirmed" and how (the confirmation link, or a
password reset that confirmed it), or "never confirmed" on purpose; each Register with an address already taken, and
the `.eml` it produced ("You already have…" or "Choose a password"); and every password a reset changed.

## Ledger for Greek alongside English
Add a "Greek" section with a **Language** column in the Accounts table: per account, the language it's saved with
(Ελληνικά / English / never chose) and how it got it (registered on a Greek page, the switch signed in, a press on Sign
in that won), so later rounds know which language each person should see. Note whether you could set
`Accept-Language` (and to what), whether the app ran with `-RealRateLimits`, and the Athens times you compared on
Notifications, Members and the platform pages. From round 50: for each account email you asked for, the page's
language, the account's saved language (or "no account") and the language the `.eml` came in, with its name; and the
wording choices you noted for the owner (password, Keep me signed in, role labels, admin rights, organisation types).
From round 51: which accounts played Giorgos, Dimitra, Petros and Elena; the clash you set up (both schools, the two
classes and their times); each fee you compared in both languages (the student, the month, the Greek and English
words, and whether it was billed before step 3); any older fee that stayed English (and its course's rename); and
the step 3 wording choices you noted for the owner.
From round 52: which admin you used and the school; each confirm question you read (page, the Greek words); each
refused save (form, field, the Greek message, under the field or not); the members you approved, turned down, made
admin or removed (they change the ledger's Accounts table); and the step 4 wording choices you noted for the owner.
From round 53: the class and room of each clash you set up (refused or noted) and its Greek and English words; the
draft you generated (when, by whom) and each reason you compared in both languages; each refused payment form (form,
field, the Greek message); your Books searches and what they found; the organisation names you flagged or turned
down; and the step 5 wording choices you noted for the owner.
From round 54: each account's saved language when the notice was made (Ελληνικά / English / never chose), the
notices each account had before the round (English, kept), and for each action: who did it and in which language,
who was told, and the language each notice came in (with its Greek and English words where you compared them);
any notice in the wrong language, or marked with the wrong `lang`; the long reason you used (its length, where the
bell cut it, the `.eml`); and the step 6 wording choices you noted for the owner.
From round 55: the `Email:GroupMinutes` the app ran with; for each action, who did it and in which language, and
per recipient their saved language and the `.eml` (name, sender, subject, greeting, language of body and footer);
the merged email (its changes, the switch between them, the frame's language); the old office address's note and
its language; the turn-off page's language and the browser's; any email in the wrong language, any English left in
a Greek email (or the reverse), or parts that differ; and the step 7 wording choices you noted for the owner.
The 15 Dec run (rounds 49–55, `qa/reports/2026-12-15-run.md`) left these saved languages, which later rounds must
respect: `admin-1` Ελληνικά (the run pressed English for its English passes and put it back), `student-40` Ελληνικά
(registered on a Greek page), `teacher-1` Ελληνικά, `teacher-4` English, `student-3` English, `student-5` English
(Ελληνικά for most of round 54, then pressed English); `student-1` and `multi-2` never chose. Everyone else was
viewed through `Accept-Language` only, so kept what they had. Check the report if in doubt. When retesting L8–L12,
add a "Greek retest" section: per finding, the account, its language, what you did and "fixed" or "still open",
with the `.eml`/`.html` or screenshot.

## Ledger for calendar export
Add a "Calendar" section. From round 56: per download, the account, its saved language, the date and time, the saved
file's name (rename each, for example `round56-student-3-el.ics`, and keep them under `qa/reports/`), how many events
it held (weekly and check-ins) and whether they matched the Week tab; for the moved class, its `UID` and the
`DTSTART`, `LOCATION` and `SEQUENCE` before and after each change; the accounts that showed no card and why; the
typed names you used; and whether you opened a file in a calendar app (which one) or read it as text only.
From round 57: per link made, the account, its saved language, when it was made, made new and turned off, and its
token (the QA database only: these are test accounts); which address you expected to 404 and whether it did; the
removals you made (who, which school, by whom) and whether the link survived; and every account whose language you
changed, with what you put it back to. When retesting C1–C5, add a "Calendar retest" section: per finding, the
account, what you did, the time (UTC and Athens) of each change and fetch, the `DTSTART` and `SEQUENCE` you saw, and
"fixed" or "still open", with the kept `.ics` file's name.

## Ledger for membership history and clean-up
Add a "Never-confirmed accounts" section. Per account left unconfirmed (on purpose or not), the address, the date
and time (Athens) it was registered, and the last time a link was sent to it (Register, Send the link again, Forgot
password): it can be removed from the night of the 14th day after registering, once no link was sent in the last 2
days. When you find one gone, mark it "removed by the clean-up (expected)" with the date you noticed, and stop using
it in later rounds. From round 58: per case, the account, the page's language, whether the page and the `.eml`/`.html`
had the sentence, and the three Send-the-link-again answers you compared.
From step 3 on, keep a "Membership changes" section for the history rounds to come (steps 4–6): per change you make
to a membership (join, ask again, approve, turn down with its reason, remove, make admin, a school approved), the
school, the person and role, who pressed, the time (Athens) and, for turn-downs, the reason as typed. The History
page will be checked against this list.
From round 59: a "History pages" section. Per page read, the school, the person, the reader, the language and width,
and each line that differs from the "Membership changes" list (missing, extra, wrong order, wrong "by"); whether old
rows sat under the note; the reasons you typed and how they showed; the ids you tried from outside the school (another
school's person, made up) and whether the two 404s matched; and the accounts refused (teacher, student, `admin-2`).
From round 60: a "Member changes" section. Per list read, the school, the reader, the language and width, the search
(as typed) and the address after pressing; for paging, the last row of each page and the first of the next, and any
row repeated or missing (with the change you made between pages); the cursors you tried (yours, B's, made up) and
what each showed; and every account you renamed for the Greek search, with what you put back.

## Future milestones (to extend as features land)
Milestone 7 is done: the final run (round 37) was fixed and retested (`qa/reports/2026-12-03-run.md`, B16–B19). Its
islands are tested in rounds 32–34, the payment toggle probes, the field errors and focus probes, and round 37 (which
also covers the release checks: filters that appear once their island starts, and the navigation on error pages);
don't add new rounds for them.
Milestone 8 (plain messages) is done: round 38 ran (`qa/reports/2026-12-03-run.md`, section "Milestone 8") and covers
all three steps (refusals under their field on the setup pages, availability and the class form; payments and
organisations, including the charge cards' refusals through a redirect; our own wording, the password sentence (B15)
and Sign in's alert). Its findings W1–W5 are fixed and retested; W6 is fixed (see "Retesting"). Don't add new rounds for it.

B6 (removing a member, several admins per school) is done: rounds 39–43 and the B6 probes ran on 8 Dec
(`qa/reports/2026-12-08-run.md`), including the "live check after rights are lost" that round 37 had to skip. R1 and R2
are fixed (see "Retesting"). Gaps that run left: billing at removal for a class attended earlier the same month, "You
turned down…" as the rejecting admin, the crafted approve and the rate limit; cover them when you can, but don't add new
rounds for B6.

Email notifications (`docs/plans/2026-12-09-email-notifications.md`) is done: rounds 44–48 ran on 10 Dec
(`qa/reports/2026-12-11-run.md`), and E1–E4 are fixed and retested (see "Retesting"). Gaps that run left: the rate
limits (it ran without `-RealRateLimits`), the overdue notice (it needs a night), the 22:00–08:00 wait for payment
emails, the expired confirmation link (24 hours) and signing other browsers out after a reset; cover them when you
can, but don't add new rounds for this milestone. The notes below still apply to every round that sends email.
Step 1 (real delivery by SMTP)
changes nothing you can see: the QA app still saves `.eml` files (`Email:Delivery` = Pickup). They are now full MIME
messages (a `Message-Id` and `MIME-Version` line; a subject with Greek letters is encoded as `=?utf-8?…?=`), but the
body stays plain readable text, so rounds 25 and 39–43 read them as before. Step 2 (the outbox) changes one thing:
the removal email is now queued with the removal and sent by a background job every minute, so in rounds 39–43 and
the B6 probes its `.eml` arrives up to a minute after the removal (wait for it before reading the newest file). A
Forgot password email (round 25) never goes through the outbox (since step 9 it leaves a few seconds after the page
answers).
Step 3 (the email layout) gives every email a formatted HTML part. The `.eml` now holds two parts (the plain text
first, then the HTML), and the QA app saves the HTML part again as an `.html` file **beside** it, with the same name
(`…-{id}.eml` and `…-{id}.html`): count `.eml` files only when a probe says "one email". The plain-text part still
reads as before, so rounds 25 and 39–43 work unchanged. Whenever a round produces an email, also look at its `.html`:
open it in the browser by its `file:///` address (the one exception to "only localhost:5200"; if the browser refuses
it, read it with the Read tool and judge from the markup) and check:
- **Same words in both parts:** greeting, sentences, the footer's two lines ("You get this email because you were a
  {role} at {A}." / "Sent by SecretariArt for {A}."; the reset email and organisation request outcomes have no
  school: "Sent by SecretariArt."). The text part has the address
  where the HTML has a button.
- **The button and the address under it:** the button's words ("Choose a new password", "Open My payments") and,
  under it, "Or open this address:" with the full link, which starts with the QA app's address. Both go to the same
  place; the long reset link wraps rather than running off the card.
- **Names as typed:** a school or person named with `<b>`, `&` or quotes shows those characters, not bold text or a
  broken page; a Greek name shows as Greek letters in the browser *and* in the `.html` file itself (not `&#x…;`).
- **Nothing from outside:** no images, no logo, no tracking pixel, nothing fetched from another address.
- **Narrow and dark:** at 390 px wide the card fills the width and nothing needs side-scrolling; with the browser in
  dark mode (if you can switch it), the card turns dark with light text and the button stays readable.
Record each email's `.html` name in the ledger next to its `.eml`, and anything off as a finding.

Step 4 emails the notifications themselves. Every bell notice about **you** now also arrives as an email (up to a
minute later), one per person, naming only that school, with an "Open My schedule" or "Open My payments" button:
- **Your classes:** a class of your group added, moved or taken off the timetable (Schedule, the class form), a
  generated draft used, a course or group you're in deleted.
- **Teaching:** you were given a group to teach, or taken off one (the group's page).
- **Check-ins:** yours were cancelled (unenrolled, moved group, class moved or deleted): **one** email per student and
  school for everything one action cancelled ("your 3 check-ins to A, B and C were cancelled…", "and 2 more" beyond three).
- **Payments:** a fee due soon (the hourly reminder, once per charge), a one-off charge, a payment recorded (the
  receipt), a payment removed, a charge waived.
- **Your place:** removed from a school (as before), made an admin.

Bell only, **no** email: notices to the other admins about someone else ("… made Maria an admin", "… removed … as a
teacher"), and notices from before this step. The bell texts are unchanged. Probes while you run any round that does
these: count the new `.eml` files (one per person told, none for the bell-only ones); Dimitra (`multi-1`) gets a
separate email per school; the subject is "{School}: your classes changed" (or "a new charge", "payment received"…);
the email's sentence matches the bell without the school's name in front, and the button opens the right page. A
person who teaches and studies in the same group gets one email per change, not two. The pages that notify people
share a new per-person limit (`NotifyingChanges`, 60 posts a minute); `qa/start-qa-app.ps1` raises it like the
others, so you'll only meet it with `-RealRateLimits`: then 61 quick payment or timetable posts in a minute give the
"too many requests" page. Since step 9 only confirmed addresses get these emails; every account that can sign in is
confirmed, so in practice every QA account still does.

Step 5 (email settings and turning emails off) is round 44. From then on every notification email has a third
footer line of links ("Turn off emails about …" and "Email settings", or "Manage your email settings" alone), so step
3's "footer's two lines" check reads "two lines, then the links". Someone who turned a kind off gets the bell but no
email for it: check the ledger's Email settings table before counting `.eml` files in any round.
Step 6 (grouping, night-time waiting, the daily limit) is round 45. From then on, in **every** round, class emails
(class changes, groups you teach, cancelled check-ins) arrive up to `Email:GroupMinutes` plus a minute after the change
(10 by default), and several in that time come as one: wait for the window before counting, and count emails, not
changes. Payment emails made at night arrive at 08:00 Athens time. Someone past 20 emails from a school today gets the
bell only: check the ledger before calling a missing email a finding.
Step 7 (the missing notices) is round 46. From then on, in **every** round, approving or rejecting a join request
(rounds 2, 4, 39–43) or an organisation request (rounds 1, 4) sends the person one email (the rejection with its
reason): count them. Approving and rejecting share the member-changes rate limit (30 in 10 minutes) with removing and
making admins, which `qa/start-qa-app.ps1` raises. An unpaid fee whose due date passes while the app runs gets one
overdue email from 08:00 the next morning.
Step 8 (the school as sender) is round 47. From then on, in **every** round, an email about a school is `From:
"{School} via SecretariArt"` and has a third footer line about replies (step 3's "two lines" check reads "three
lines, then the links"); only Forgot password and organisation request outcomes come from plain "SecretariArt".
Check the ledger's office email for the `Reply-To:` to expect. Changing the office email emails the school's other
admins and the old address: count those `.eml` files too.
Step 9 (email confirmation) is round 48. From then on, in **every** round, a new account confirms its address
through the `.eml` link, with its password, before it can sign in (see "Identities"), and Register answers "Check your
email" even for an address that already has an account. Accounts from before step 9 were marked confirmed.
Step 10 (the milestone's QA run and docs) is done: rounds 44–48 above.

Greek alongside English (`docs/plans/2026-12-11-greek.md`, eight steps) is done: rounds 49–55 ran on 15 Dec in Greek
and then English (`qa/reports/2026-12-15-run.md`), and L1–L12 except the question L7 were fixed after it (retest
them, see "Retesting"). Gaps that run left: the 30-minute press, JavaScript off, the 429 pages, the bell count,
«Πλήρες» and the no-show buttons, clash alerts on enrolment and group teacher, payment emails in Greek (they wait for
08:00), "more news", cancelled check-ins in Greek, a draft's «Έμειναν εκτός» reasons, an emoji exactly at the bell's
cut; cover them when you can, but don't add new rounds for this milestone. Step 8 switched Greek on in every
environment (it changes nothing on the QA app, where it was already on). It also gives the demo people languages
(Dimitra and Giorgos Greek, Eleni and Nikos English) on a **fresh** seed only; the QA app has no demo data, and an
existing development database keeps its people as they were until it's deleted and seeded again. Step 1 (groundwork and the
switch) is round 49; step 2 (account pages, form messages and account emails) is round 50; step 3 (student and
teacher pages, fees worded in the reader's language) is round 51; step 4 (the school's set-up admin pages and their
islands) is round 52; step 5 (timetable, payment and platform admin pages; checker and draft reasons in the reader's
language) is round 53; step 6 (bell notices in each reader's saved language) is round 54; step 7 (notification emails
in each reader's saved language) is round 55. Since step 7, a notification email follows the recipient's saved
language like their bell (a Greek reader's come from «{School} μέσω SecretariArt» and greet «Γεια σας,»), so older
rounds that quote emails expect English: keep their accounts English. Since step 6, a new bell
notice follows the **recipient's** saved language, not the page's: older rounds that quote notices expect English,
so keep their accounts English (or never chosen), and a `student-n` saved as Greek in rounds 50–54 gets Greek
notices from then on. Since step 3, a fee's words follow the reader: in
Greek the same fee reads "… (πακέτο μαθημάτων), Δεκέμβριος 2026", so older rounds that quote fees expect English
(press **English**). Since step 5, clash messages and a draft's reasons follow the reader too, so older rounds that
quote them (rounds 10–14 and 20–23) expect English. Since step 2, an account
email follows the **account's** saved language, whatever page asked for it: a `student-n` saved as Greek gets Greek
confirmation and reset emails in every later round (read them for their links, not their English words). From step 1
on, in **every** round: the switch's button comes before each page's form, so press a
page's own buttons by name (Sign in's is inside the main content), and in Greek the frame (navigation, sidebar, error
pages) is Greek while the pages themselves stay English until their step: step 2 the account pages and form messages,
3 student and teacher pages (with Greek dates and amounts), 4 and 5 the admin pages, 6 bell notices, 7 emails, each in
the reader's language; step 8 was the QA run in both languages. Since step 8, nothing on any page should be English
in Greek except typed text: file it. Unless a round says
otherwise, run the older rounds in English (press **English** first): their expected texts are English.
`qa/start-qa-app.ps1` raises the new `ChangeLanguage` limit (30 presses a minute) like the others.

Calendar export (`docs/plans/2026-12-15-calendar-export.md`, three steps) is done: rounds 56–57 ran on 22 Dec in
Greek and English (`qa/reports/2026-12-22-calendar-run.md`), and C1, C2, C3 and C5 were fixed after it (retest them,
see "Retesting"); C4 (renames don't raise `SEQUENCE`) is known and accepted for now. Gaps that run left, now probes
in those rounds: a class both taught and taken, deleting a class, a term that ended yesterday, an admin + teacher
losing only Admin, and the refused-fetch log line. No calendar app was available, so the files were checked by a
parser only: open them in a real calendar app when you can (Google only once the app has a public address). Cover
the gaps when you can, but don't add new rounds for this milestone. Step 1 (the calendar file and its download on My
schedule) is round 56. From then on, in **every** round that visits My schedule's Week tab, the page ends with the
calendar card (for anyone whose file would hold a class, or who has a link): it's expected, not a finding. Step 2
(the personal subscription link, make new / turn off) is round 57; the card starts with it, above the download.
Step 3 was the QA run and its fixes.

Membership history and cleaning up never-confirmed accounts (`docs/plans/2026-12-28-membership-history-and-cleanup.md`,
six steps) is done: rounds 58–60 and five probes ran on 28 Dec (`qa/reports/2026-12-28-run.md`), and H1, H2 and H4
were fixed after it (retest them, see "Retesting"); H3 is correct behaviour, now what round 60 expects. Gaps that run
left: the removal itself at 02:00 (it needs 14 days; on the QA app it runs for real), the rate limits, B's pages in
Greek, keyboard-only use of the two new pages, and the HTML part of the email for a `<script>` reason. Cover them when
you can, but don't add new rounds for this milestone. Step 1 only records two times on each
account (when it was made, and when an account email last carried a link): nothing on any page or in any email
changes, so it adds no round or probe. Step 2 (the clean-up) is round 58: the 14-day sentence on Check your email and
in the confirmation email. From then on, in **every** round, Check your email (rounds 1, 2, 48, 50) has that extra
sentence (expected, not a finding), and an account left unconfirmed for more than 14 days may be gone (see
"Identities" and the ledger section). Registering, confirming and Forgot password otherwise work as in rounds 25 and 48.
Step 3 (membership history) only records: every join, re-join, approval, turn-down, removal and make admin now writes
an event, and what the rows kept before is filled in once. Nothing on any page or in any email changes, so it adds no
round. One behaviour you might meet: pressing "Join" (or asking again after a turn-down or removal) twice at once now
answers "Your request to join {School} as a student is already waiting for approval." (or "You're already a
student at {School}." if an admin approved in between) for the second press, not an error page. Start the ledger's "Membership changes"
list now, so steps 4–5's pages can be checked against it.
Step 4 (a person's History page) is round 59. From then on, every list on Members (people table, waiting, turned
down, removed) has a History link, and the people table's buttons wrap below desktop width: expected, not a finding.
Step 5 (Member changes, the school-wide list) is round 60. From then on, Members and every History page have a
**Member changes** button at the top (beside the invite bar on Members): expected, not a finding. Step 6 was the QA run
for both parts (rounds 58–60) and its fixes.

If you find a link to something unfinished, note it in the report.
