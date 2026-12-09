# Backlog

What's planned, why it matters to a school, and where it came from. Product decisions are the owner's; this file
records them. Updated 8 Dec 2026 (B6 closed; next: email notifications).

## Now
- Nothing in progress. Next up: the email notifications milestone below.

## Next
- **Milestone: email notifications.** Today only two things are emailed: a password reset and "you were removed"
  (B6). Reminders that a fee is due and "your class moved" sit under the bell, which people only see when they sign in.
  A school's families and teachers live in their inbox, so the office ends up phoning or messaging them anyway. This
  milestone delivers email for real and sends the app's notifications by email too. Source: owner (4 Dec).
  - What exists: `IEmailSender` with one implementation, `PickupDirectoryEmailSender`, which saves `.eml` files to
    `Email:PickupDirectory` (plain text, the subject written straight into a header line); `Email:PublicUrl` for
    links in emails; the password reset email (`PasswordResetService`) as its only user before B6, then B6's removal
    email; `INotificationService` (bell notifications: one row per person, with an organisation and a link) for
    schedule changes, check-in cancellations, teacher changes and payment reminders (`BillingWorker`).
  - To settle when we get there: the provider (SMTP from the school's own mail, or a service such as SendGrid,
    Postmark or Amazon SES; secrets and sender domain set-up); which notifications also go by email (all, or a
    chosen few such as reminders and class changes) and whether they're sent at once or as a daily digest; opting out
    per person (and per kind); templates (plain text or HTML, the school's name and logo); failed sends and retries;
    Greek alongside English later (wording kept in one place, as milestone 8 did).
- After that, B6's own email becomes a real one with no further change (it already goes through `IEmailSender`).

## Later (ideas from the README)
- **Online payments**: parents and students pay the fee themselves; the office stops typing in card and cash payments.
- ~~Real email delivery~~: moved to Next as the email notifications milestone (owner, 4 Dec).
- **Membership history**: every removal and re-join listed for a person, rather than only who is removed now. Today
  each role is one row that a re-join re-opens, so Members' Removed list shows the latest state, not a log. Source:
  QA 8 Dec (B6 probes), owner's decision.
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
