# Backlog

What's planned, why it matters to a school, and where it came from. Product decisions are the owner's; this file
records them. Updated 11 Dec 2026 (email notifications done).

## Now
- Nothing in progress. The next milestone is the owner's choice (see Next).

## Next
- Not chosen yet: the product-planner and the owner pick from Later, and from the questions email notifications left
  open (under "Decided / done").

## Later (ideas from the README)
- **Online payments**: parents and students pay the fee themselves; the office stops typing in card and cash payments.
- ~~Real email delivery~~: done as the email notifications milestone (owner, 4 Dec; done 11 Dec).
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
  - **Decided overnight (10–11 Dec) on the owner's behalf, for the owner to confirm:**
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
  - **Open questions for the owner:**
    - Sign in's lockout message ("Too many failed attempts…") still tells anyone who tries five wrong passwords that
      the address has an account (kept on 3 Dec). Keep it, or revisit it now that a real email could tell the
      account's owner instead?
    - Never-confirmed accounts stay for good (see Later): remove them after some days, perhaps after a reminder?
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
