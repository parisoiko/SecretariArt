# Backlog

What's planned, why it matters to a school, and where it came from. Product decisions are the owner's; this file
records them. Updated 10 Dec 2026 (email notifications steps 1–9 done).

## Now
- **Milestone: email notifications.** Before it, only two things were emailed: a password reset and "you were removed"
  (B6), and both were only saved as `.eml` files. Reminders that a fee is due and "your class moved" sat under the
  bell, which people only see when they sign in. A school's families and teachers live in their inbox, so the office
  ends up phoning or messaging them anyway. This milestone delivers email for real (SMTP), sends the app's
  notifications by email too (through an outbox with retries), and adds email settings, the school as sender, email
  confirmation and an overdue notice. Source: owner (4 Dec).
  - Design: `docs/plans/2026-12-09-email-notifications.md` (10 steps). Done: step 1 (real delivery by SMTP), step 2
    (outbox and worker; owner, 10 Dec: an email's text is cleared after 30 days), step 3 (the email layout; owner,
    10 Dec: the full address under every button, a two-line footer, the look as built), step 4 (a kind on every
    notification, and emails for them; owner, 10 Dec: a 60-a-minute limit on admin actions that notify people until
    step 6's daily cap, cancelled check-ins grouped into one notice per student and school, unconfirmed addresses
    still emailed until step 9), step 5 (email settings and unsubscribe: one list per person for all their schools,
    class emails and receipts can be turned off, a link in each optional email and one-click unsubscribe; turn-off
    links don't expire and keep working after an email change, accepted), step 6 (grouping, quiet hours and the daily
    cap: class emails for one person and school within `Email:GroupMinutes`, 10 by default, go as one; payment emails
    made 22:00–08:00 wait for 08:00; 20 emails a day per person and school, then one "more news under the bell";
    two app instances may go one over the cap, accepted). **Decision taken overnight for the owner to confirm:**
    leaving a school and becoming an admin don't count towards the cap and are never held back by it (the security
    auditor's advice: they warn of a takeover and are rare); payment emails stay capped. Step 7 (the missing notices:
    a join or organisation request approved or turned down, with the reason, bell and email; one overdue notice the
    morning after a fee's due date, from 08:00, for a week at most; a decision is claimed so two admins deciding at once
    tell the person once; approving and turning down count under the member-changes rate limit; approvals go past
    the daily limit, turn-downs count under it, as they carry an admin's own words; the migration marks fees already
    overdue as told, so deployment day sends none). **Defaults taken overnight for the owner to confirm:** former
    students still owing get the overdue email too (their bell says when they left); a due date moved to a later date
    earns one new overdue notice (one moved into the past, or a charge added already overdue, gets none); a turned-down
    email gives the reason but not when they can ask again; the decision emails link to Home (someone turned down has
    no school page). Step 8 (the school as sender, owner's Q4: a school's emails come from "{School} via
    SecretariArt" at the one platform address, the name cut at 40 characters; replies go to an optional office email
    its admins set on the new Settings page, otherwise the footer says replies aren't read; organisation request
    outcomes and account emails come from plain "SecretariArt"; emails already queued keep the address they were
    queued with; names with invisible characters are refused when requested). **Defaults taken overnight for the
    owner to confirm (following the security auditor):** changing the office email tells the school's other admins
    (bell and email, can't be turned off, past the daily limit) and sends the old address a short note; names that
    could pass for a website or for SecretariArt are flagged on the platform approval page, not refused.
    Step 9 (email confirmation, owner's Q5 A): nobody signs in before confirming their address; Register always
    answers "Check your email" (a taken address gets an email instead: "you already have an account", or a "choose a
    password" link if it was never confirmed); the confirm page acts only on its button and asks for the account's
    password, so a stranger who registered your address first can't have you confirm it for them; a password reset
    confirms too; account emails leave after the page answers, one of each kind per address every 5 minutes; only
    confirmed addresses get notification emails; existing accounts were marked confirmed.
    **Question for the owner:** Sign in's lockout message ("Too many failed attempts…") still tells anyone who tries
    five wrong passwords that the address has an account (kept by the owner on 3 Dec). Keep it as it is, or revisit it
    now that real emails could tell the account's owner instead?
    **Next: step 10 (QA run and docs for the milestone).**
    Technical defaults (SMTP via MailKit, outbox, `.eml` pickup kept for dev/tests/QA, plain text + HTML,
    preferences per person) are in the plan.
  - Owner's decisions (9 Dec, Q1–Q6 all A): email everything about yourself, bell-only for notices about others;
    sent at once, class changes within ~10 minutes grouped per person and school; class emails and receipts can be
    turned off, payment reminders, overdue notices, charges and account/membership emails can't; from "<School> via
    SecretariArt" with Reply-To an optional office email; email confirmed before sign-in, Register answers the same
    either way; one overdue email the morning after the due date.
  - Gaps found while designing: nobody is told their join request was approved or turned down, nor an organisation
    request's outcome; nothing is sent once a fee is overdue (Eleftheria's case). Covered in step 7 (done).

## Next
- Nothing queued. Pick from Later once email notifications is done.

## Later (ideas from the README)
- **Online payments**: parents and students pay the fee themselves; the office stops typing in card and cash payments.
- ~~Real email delivery~~: moved to Next as the email notifications milestone (owner, 4 Dec).
- **Membership history**: every removal and re-join listed for a person, rather than only who is removed now. Today
  each role is one row that a re-join re-opens, so Members' Removed list shows the latest state, not a log. Source:
  QA 8 Dec (B6 probes), owner's decision.
- **Cleaning up never-confirmed accounts**: an account whose address was never confirmed stays for good, holding the
  address (its owner can still take it back with Forgot password). Removing them after some days, perhaps with a
  reminder first, keeps mistyped and abandoned sign-ups out of the database. Source: email notifications step 9 (10 Dec).
- **Calendar export (iCal)**: teachers and students see their classes in their phone's calendar.
- **Greek alongside English**: most staff and families at a Greek school work in Greek. (Milestone 8 gathers our
  messages in one wording; that makes a later translation easier, but isn't its aim.)

## Decided / done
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
