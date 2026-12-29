# Backlog

What's planned, why it matters to a school, and where it came from. Product decisions are the owner's; this file
records them. Updated 28 Dec 2026 (membership history and never-confirmed clean-up done, six steps; next not chosen).

## Now
- Nothing in progress. The next milestone isn't chosen; online payments is the idea left in Later.
- **Open confirmations for the owner** (details under "Decided / done" below):
  - calendar export's seven defaults;
  - the Greek milestone's overnight wording and the defaults of steps 3–8, to confirm on QA;
  - the email notifications' turn-down limit (do turn-downs need a tighter limit than 20 a day?).

## Next
- **Small: the invite bar's copy button at 320px.** On Members at 320px wide in Greek, the «Αντιγραφή συνδέσμου
  πρόσκλησης» text is about 4px taller than its button (the bar's buttons have a fixed height). A possible fix: a
  `min-height` instead of the fixed height on `.invite-bar .btn-sm`. Older than step 5; seen in its browser check.
  Source: membership history step 5 (28 Dec).
- Not chosen yet: online payments (in Later).

## Later (ideas from the README)
- **Online payments**: parents and students pay the fee themselves; the office stops typing in card and cash payments.
- ~~Real email delivery~~: done as the email notifications milestone (owner, 4 Dec; done 11 Dec).
- ~~Membership history~~ and ~~cleaning up never-confirmed accounts~~: done 28 Dec (see below).
- ~~Calendar export (iCal)~~: done 22 Dec (see below).
- ~~A school-wide calendar for admins~~: dropped by the owner 28 Dec (a calendar with every class would be too
  cluttered; the Timetable page already shows the whole week). Was: the office subscribes to the whole timetable (every room, every group) in its
  own calendar. Left out of calendar export on purpose: one person's feed is enough to start with, and a school-wide
  link carries every teacher's and group's times. Source: calendar export design (15 Dec), default 10.
- ~~Greek alongside English~~: done 15 Dec (see below).

## Decided / done
- **Membership history and cleaning up never-confirmed accounts: done 28 Dec 2026.** One milestone, two parts, six
  steps, all on 28 Dec. Design: `docs/plans/2026-12-28-membership-history-and-cleanup.md`. QA run
  `qa/reports/2026-12-28-run.md` (rounds 58–60 and five probes): no blocker, major or minor findings; H1 (Members said
  someone who removed themselves was removed "by" themselves), H2 (the People search cut off its own hint) and H4
  (Member changes didn't find "Last First") fixed, and the English turn-down message now says "turned down"; H3
  (Newer after a change made between pages needs a second press) is correct, nothing repeats or skips, no change
  (`docs/NOTES.md` section 13).
  - **Cleaning up never-confirmed accounts (steps 1–2).** An account whose address was never confirmed stayed for
    good, holding the address: a mistyped address at the front desk left a stranger's address in the database. Now
    it's removed after 14 days, with no reminder (Q1), nightly at 02:00 Athens time and once at install (Q2); the
    person just registers again. Never a confirmed account, never one holding data, never one with a live link.
    Owner (28 Dec): accepted that someone who registers another person's address can keep that sign-up from going by
    asking for a new link every 2 days (`docs/NOTES.md` section 12); the 14-day sentence approved. Source: email
    notifications step 9 (10 Dec); owner's choice (28 Dec).
  - **Membership history (steps 3–5).** Every request, approval, turn-down, removal, re-join and make admin for a
    person at a school is recorded, with who decided and when (step 3; what the rows already kept is filled in under
    "earlier changes weren't recorded one by one", Q4); each person has a History page linked from every list on
    Members (step 4); and Member changes lists the whole school's changes, newest first, 50 a page, searchable by
    name, word by word in any order (step 5). Owner's answers (28 Dec): that school's admins only (Q3); each turn-down
    keeps its own reason (Q5); both the per-person link and the school-wide list (Q6). Source: QA 8 Dec (B6 probes),
    owner's choice (28 Dec).
  - **Confirmed by the owner (29 Dec):**
    - each turn-down's reason is kept for good, as typed, with no way to correct or delete one, and future admins
      read their predecessors' notes; a possible later fix is a platform-admin "blank this reason" action and a hint
      under the Reject box (`docs/NOTES.md` section 13);
    - the Greek wording: «Ορίστηκε πρώτος διαχειριστής της σχολής» (first admin), «Ανατέθηκε ο ρόλος «Διαχειριστής»»
      (made admin), «από τη διαχείριση ({name})» (by {name}), «Αποχώρησε ως «{role}»» (removed themselves, on
      History and Member changes) and «Αποχώρησε στις {date}» (on Members; «Αποχωρήσατε στις {date}» on your own row);
    - "Removed themselves on {date}" in English on Members' Removed list, "They removed themselves on {date}" on a
      waiting request, and "Removed yourself on {date}" on your own row.
- **Calendar export (iCal): done 22 Dec 2026.** Teachers and students see their classes in their phone's calendar, so
  a moved class follows on its own and the office stops getting "what time is my class?" calls. One calendar per
  person across all their schools, each event naming its school, worded in their own language. Step 1, the calendar
  file and its download on My schedule, done 16 Dec; step 2, the personal subscription link (make new / turn off),
  done 20 Dec; step 3, QA and docs, done 22 Dec. Owner's answers (15 Dec): link plus download; per-class courses show
  only checked-in classes; no names in events; the card lives on My schedule. QA run
  `qa/reports/2026-12-22-calendar-run.md` (rounds 56–57, Greek and English): C2 (two changes in one minute gave the
  same `SEQUENCE`), C1 (a class changed today could appear earlier today, at a time or in a room it never had), C3 (the
  link without ".ics" sent the token to the sign-in page) and C5 (a browser saved the feed under the token's name)
  fixed. Design: `docs/plans/2026-12-15-calendar-export.md`. Source: README idea, owner's choice (15 Dec).
  - **Defaults chosen along the way, for the owner to confirm:**
    - a moved class's past is hidden: its series starts at the first meeting after its last change (even a room
      change hides the weeks before), since the timetable only knows the class's current time and room;
    - event identities end `@secretariart` (fixed, not the site's address, so a new address never duplicates events);
    - the wording «Λήψη για το ημερολόγιό σας» (the download button) and «Το πρόγραμμά σας: {link}» (in each event);
    - the link is deleted when a removal ends the person's last teacher or student role anywhere (joining again
      starts with no link); losing only Admin keeps it;
    - calendar apps may keep the feed for 15 minutes (`private, max-age=900`), so a change can take that long to
      show, on top of the app's own refresh;
    - a tiny race, left as it is: if a removal ending the person's last class role lands in the instant between
      "Make a link"'s check and its save, a link is left behind. It shows an empty calendar (the feed reads live
      memberships at every fetch), but it isn't deleted, so it would still work if they joined again;
    - C4, known: renaming a room, group, course or school changes the event's words but not its `SEQUENCE`, so a
      calendar app that compares it may keep an old name until the class's next change. Adding a "last changed"
      date to those four tables would close it.
- **Greek alongside English: done 15 Dec 2026.** Glossary agreed 11 Dec; step 1, groundwork and the switch, done
  11 Dec; step 2, account pages and form messages, done 14 Dec; steps 3–8 (student and teacher pages, the school's
  set-up admin pages, timetable, payment and platform admin pages, bell notices and emails in each person's language,
  then QA in both languages and switching it on) done 15 Dec. Greek is now on everywhere (`Localization:Greek`;
  `false` still turns it off). QA run `qa/reports/2026-12-15-run.md` (rounds 49–55, each in Greek then English):
  L12 (My account gave a 500 after sitting open a while; older than Greek, both languages) and L11 (a merged email
  didn't mark sentences in the other language) fixed; L8 (discount percentages «12.5%» on Greek pages), L9 (money
  boxes pre-filled with a point), L10 (a quoted reason cut on the bell left its «…» open), L3 (a missing space on
  check-in lists) and the wording findings L1, L2, L4–L6 fixed; L7 decided (below).
  - **L7, decided by the owner 15 Dec:** the rules summary's teaching hours read «Ώρες μαθημάτων Δευ–Σάβ, 09:00 έως
    21:00»; «ώρα μαθήματος» stays the word for one class.
  - **Step 8's decisions, taken overnight, for the owner to confirm:** the demo people's languages (Dimitra and
    Giorgos Greek, Eleni and Nikos English) are set on a fresh seed only, so existing dev and QA databases keep
    theirs; a settings file with no `Localization` section means Greek on; the demo bells are seeded in each
    person's language; a group with no teacher reads «Χωρίς ανάθεση καθηγητή» (the owner's words, 15 Dec;
    «Χωρίς καθηγητή» on timetable blocks); the Make admin button reads «Ανάθεση ρόλου διαχειριστή» (the owner's); and the QA wording fixes «όσοι
    επηρεάζονται», «ακυρώστε την», «{0} μαθημάτων την εβδομάδα», «όσο το δυνατόν συντομότερα», «δεν μπορούν», and a
    discount's scope as a phrase («για το μάθημα X» / «για το πακέτο μαθημάτων X» / «για όλα τα μαθήματα»;
    English unchanged).
  - **Earlier steps' choices, still for the owner to confirm on QA.** Owner's decision in step 2 (14 Dec): an email to an existing account (already registered, password
  reset, the link sent again) is in the account's saved language, otherwise the page's; still to confirm on QA:
  "κωδικός πρόσβασης", "Διατήρηση της σύνδεσης", roles as quoted labels («Σπουδαστής»), "δικαιώματα διαχείρισης" and
  the organisation types' Greek names. Step 3 ran overnight; its defaults, for the owner to confirm: Home greets in
  Greek with no name ("Καλώς ήρθατε", "Γεια σας"); "per class" is "ανά ώρα μαθήματος" (the glossary's price row
  changes from "ανά μάθημα"; step 5's price pages follow); fees billed before step 3 are converted so they read in
  Greek too (unlike the plan's default 8), except those whose course was renamed since; a list of Greek words
  outside the glossary (listed in `docs/NOTES.md` section 10, "Step 3"); and the week grid, roster and role badges follow
  the page's language on admin pages too, so admin pages are mixed in Greek until step 5. Step 4 also ran overnight;
  its defaults, for the owner to confirm: «ώ.» and «λεπ.» for short durations; "Αφαιρέθηκε στις {date} από τη
  διαχείριση ({name})" (no gendered pronoun); «χωρίς ανάθεση καθηγητή» for a group with no teacher (was «χωρίς ανάθεση διδασκαλίας», the owner changed it 15 Dec); «Το άτομο
  αυτό» / «το άτομο» for a person; «Δικαιώματα διαχείρισης» for Make admin; "{name}: …" when a typed name starts a
  sentence; «κατειλημμένες θέσεις»; «Με λίγα λόγια» for "In short"; slot choices «στο τέταρτο της ώρας / στη μισή
  ώρα / στην ακέραιη ώρα»; Greek placeholder examples («Α΄ έτος», «Μαύρο κουτί», «Απογευματινό»); «Ώρες μαθήματος» in
  the rules summary; «σε άλλον οργανισμό» (`docs/plans/2026-12-11-greek.md`, "Decisions during step 4"). Step 5's, for the owner to
  confirm: the Books search finds a fee by its words in either language; old drafts convert only their two fixed
  reasons (the rest stay English until the next Generate, and old group labels keep "(group B)"); the name check showed
  " via SecretariArt" in English until step 7 (now in the page's language); and a list of Greek words outside the glossary ("Decisions during
  step 5"). Step 6's, for the owner to confirm: a notice is worded once, when made, in its reader's language then,
  and stores that language; Greek lists of classes use «·»; a moved class reads «… μεταφέρθηκε. Πριν: … Τώρα: …»;
  emails are no longer cut (a long turned-down reason goes whole); and Greek words outside the glossary ("Decisions
  during step 6"). Step 7's, for the owner to confirm: an email's language travels inside the stored email (older
  ones English, and a queued one keeps its language even if Greek is switched off); a merged email's frame follows
  the newest change; the old office address's note is in the acting admin's language; the turn-off page and the
  sender shown on Settings follow the page's language; the sender reads «{School} μέσω SecretariArt»; and Greek
  words outside the glossary ("Decisions during step 7"). Most staff and families at a Greek school work and read in Greek; today every page, bell notice and email is English, so parents phone the office to
  ask what a fee reminder means and some teachers won't use the app at all. Everyone chooses Ελληνικά or English;
  pages, messages, notices and emails follow; dates and amounts read the Greek way; what a school typed stays as
  typed. Eight steps: groundwork and the switch, account pages and form messages, student and teacher pages, admin
  set-up pages, timetable and payment pages, bell notices per person, emails per person, then QA in both languages
  and docs. Owner's decisions (11 Dec), Q1–Q7 all A: a switch on every page, saved on the account; the device's
  language until they choose, saved at registration; emails and bell notices in each person's own language; older
  notices stay as written; polite "εσείς", emails open "Γεια σας," with no name; role nouns avoided in sentences,
  the general form in lists; the owner corrects the glossary before step 1, then reads each step's pages in Greek on
  QA before it's committed. Design: `docs/plans/2026-12-11-greek.md`. Source: README idea, owner's choice (11 Dec).
- **Email notifications: done 11 Dec 2026.** Before it, only a password reset and "you were removed" were emailed,
  and both were only saved as files; everything else sat under the bell, which people only see when they sign in.
  Ten steps: real delivery by SMTP, an outbox with retries, one email layout (HTML and plain text), an email for every
  notice about yourself, email settings with one-click unsubscribe, grouping with night-time waiting and a daily
  limit of 20 per person and school, the missing notices (requests decided, the overdue notice), the school as
  sender (with an office email for replies), email confirmation before sign-in, then QA and docs. QA run
  `qa/reports/2026-12-11-run.md` (rounds 44–48): E1 (Reject on a request already handled gave a bare 400), E2
  (organisation request emails said "Sent by SecretariArt for {Org}"), E3 (the "Email settings" link lost its place
  through sign-in) and E4 (a dangling `aria-describedby`), all fixed and retested. Owner's decisions: Q1–Q6 all A
  (9 Dec); an email's text cleared after 30 days, the full address under every button, a two-line footer, the look
  as built, a 60-a-minute limit on admin actions that notify people, and one cancelled-check-ins notice per student
  and school for each action (10 Dec). Design: `docs/plans/2026-12-09-email-notifications.md`. Source: owner (4 Dec).
  - **Owner's decisions (taken overnight 10–11 Dec, confirmed by the owner as built on 11 Dec):**
    - Leaving a school and becoming an admin (and also an approved request and a changed office email) are never
      held back by the daily limit and don't count towards it: they're rare and can warn of a takeover. Payment
      emails and turned-down requests do count.
    - Class changes, changes to the groups you teach and cancelled check-ins are grouped into one email (within
      `Email:GroupMinutes`, 10 minutes).
    - A waived charge's email can be turned off; a removed payment's is always sent.
    - Email settings are one box per kind of email, in one list per person for all their schools.
    - Turn-off links never expire, and keep working after an email change.
    - Former students who still owe get the overdue email too (their bell says when they left).
    - A due date moved to a later date earns one new overdue notice (one moved into the past gets none).
    - A turned-down email gives the admin's reason, not when they may ask again.
    - The decision emails link to Home (someone turned down has no school page).
    - Changing the office email tells the school's other admins (bell and email) and sends the old address a note.
    - Names that could pass for a website or for SecretariArt are flagged on the platform approval page, not refused.
    - A password reset confirms the address, signs the person in and lands on My account with "Check your name and
      phone number" (they may have been typed by a stranger who started the account).
    - Sign in's lockout message ("Too many failed attempts…") stays as it is, although it tells anyone who tries
      five wrong passwords that the address has an account (kept on 3 Dec, confirmed 11 Dec; question closed).
    - Never-confirmed accounts stay for good for now; cleaning them up stays in Later, not picked (11 Dec).
  - **Open question for the owner:**
    - Turned-down requests count under the 20-a-day limit, which caps how many of an admin's own words a person can
      be sent. Is that enough, or should turn-downs have a tighter limit of their own?
- **B6 (remove a member): done 8 Dec 2026.** Eight steps: the Removed status and a student's side, a teacher's side,
  the remove page, the bell and email, coming back through the invite code, make admin, removing an admin (never the
  last), then QA and docs. QA run `qa/reports/2026-12-08-run.md` (rounds 39–43): R1 (a removed student's payments page
  offered Change enrolments and discounts) and R2 (your own Remove page said "they") fixed afterwards; W6 retest fixed.
  Owner's decisions in step 8: anyone ever removed as a student can still be given a one-off charge, with no time
  limit (the bell says when they left); discounts only for current students; forms the service would refuse are
  hidden; removing yourself still sends the email; the Removed list shows only people removed now (history is a
  later item). Design: `docs/plans/2026-12-04-remove-member.md`. Source: QA B6 (1 Dec), owner's decisions.
- **Milestone 8 (plain messages): done.** Step 1 (refusals under their field on the setup pages), step 2 (payment
  and organisation pages, the charge cards' refusals through a redirect), step 3 (our own wording, including B15).
  QA run `qa/reports/2026-12-03-run.md` (round 38): W1–W5 fixed afterwards, with a typo and plural pass. Design:
  `docs/plans/2026-12-03-plain-messages.md`. Source: owner's decision (2 Dec), QA.
- W4: a named discount applies to a fee at most once. The same discount on everything and on one course is refused
  either way round; on a course and on a bundle both can stand (a fee is one or the other). Source: QA W4.
- **Milestone 7 (Blazor): done.** Steps 1–21, then 22 (field errors linked to their fields, B14), 22b (component
  tests, bUnit), 22c (docs), 22d (release checks, final QA run) and 22e (fixes, retest). Final run
  `qa/reports/2026-12-02-run.md`; retest `2026-12-03-run.md` confirmed B16–B19 fixed (B15 moved to milestone 8 on
  purpose). G6 fixed in the 22d run. Source: M7 plan, QA.
- B7: enrolling a student whose group overlaps their class at another organisation says nothing, so one school learns
  nothing about the other (privacy). The student still sees the conflict on their own schedule. Source: QA B7, owner.
- The generator's preference order is fixed in `TimetableGenerator.cs`. Source: owner (M5).
- G8 (20 s Start over) and G9 (Kalamata's week piled onto Mon/Tue): fixed in the 26 Nov retest, confirmed again in
  the 2 Dec final run. Source: QA G8, G9.
- B8–B13 (M7 QA): fixed in the 1 Dec retest. B16–B19: fixed in the 3 Dec retest.
- The order after M7: plain messages (a, b) first, then B6. Source: owner (2 Dec).

## Left on purpose / known
- Per-class courses have places per class; enrolment itself isn't capped. Source: CLAUDE.md (M4).
- Generate's "Working it out…" stays a script in `site.js`: saying "wait" needs no server or WebAssembly.
  Source: BLAZOR-NOTES step 18.
- Rules "In short" shows the typed times ("09:00 to 08:00") while the Day ends error is showing: the message under
  the field explains it, and the summary reflects what's typed. Source: QA 2 Dec, other observations.
- With JavaScript off, removing a student from a group has no confirmation (`data-confirm` is a script), like "Make a
  new invite code". Source: QA 2 Dec.
- Signed out, a made-up address goes to sign-in rather than a 404: everything requires sign-in, so the site doesn't
  reveal which addresses exist. Source: QA 30 Nov, 2 Dec.
- The Books search by email also matches by domain ("gmail" finds every Gmail payer): it's a contains-search, like
  names. Source: QA 3 Dec (B18 retest).
- The class form's live "rights lost" check (someone stops being an admin while the form is open): QA'd in round 43
  once B6 made it reachable (8 Dec, nothing saved); it also has a component test (22b). Source: QA 2 Dec, 8 Dec.
- On SQL Server the hourly reminder run holds its claimed charges until it commits, so recording a payment on one of
  them can wait a few seconds while the run renders its emails. Committing every N charges would shorten it.
  Source: code review, email step 4 (10 Dec).
- My schedule at phone width (390px), from before the calendar export: axe reports heading-order (the week's agenda
  goes from the page's h1 straight to h3 day headings) and the red clash text in the agenda at 3.85:1 contrast
  (#dc3545 on #fde8e6, below 4.5:1). The crawl runs axe at desktop width only, so it doesn't count them.
  Source: calendar step 1 browser check (16 Dec).
