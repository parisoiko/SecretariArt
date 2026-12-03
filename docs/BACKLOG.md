# Backlog

What's planned, why it matters to a school, and where it came from. Product decisions are the owner's; this file
records them. Updated 3 Dec 2026 (milestone 7 closed; next: plain messages, then B6).

## Now: milestone 8, plain messages (proposed)
Design: `docs/plans/2026-12-03-plain-messages.md` (three small steps, one QA run; open questions there).
- **(a) A refusal that belongs to one field shows under that field.** When the service says no (a duplicate
  classroom name, a one-off % out of range, an empty reason), today the message sits in a box at the top and the
  field looks fine: Eleni has to work out which field it means, and a screen-reader user hears nothing at the field.
  Refusals that belong to no field (timetable clashes) stay in the alert, and focus moves to it so it's read at once.
  Source: owner's decision (2 Dec), follows B14.
- **(b) Our own plain British English instead of .NET's and Identity's default messages**, including **B15**:
  Register with "abc" shows only "The field Password must be a string with a minimum length of 8 and a maximum
  length of 100." Every failing password rule should show as one message in our wording, so a new student fixes
  the password in one go. Source: owner's decision (2 Dec), QA B15 (2 Dec).

## Next
- **B6: remove a member from an organisation.** A school needs to take people off the list when they leave: a student
  who quit, a teacher who moved on. Today an admin can't. The owner chose to do it after M7. Still open (design
  needed): what happens to their enrolments, unpaid and future charges, upcoming classes and check-ins, a teacher's
  groups, and whether they can rejoin. Also unlocks QA of the class form's live "rights lost" check (see below).
  Source: QA B6 (1 Dec), owner's decision.

## Later (ideas from the README)
- **Online payments**: parents and students pay the fee themselves; the office stops typing in card and cash payments.
- **Real email delivery**: today emails are saved as `.eml` files, so invites and reminders don't actually reach people.
- **Calendar export (iCal)**: teachers and students see their classes in their phone's calendar.
- **Greek alongside English**: most staff and families at a Greek school work in Greek. (Milestone 8 gathers our
  messages in one wording; that makes a later translation easier, but isn't its aim.)

## Decided / done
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
- The class form's live "rights lost" check (someone stops being an admin while the form is open) can't be QA'd until
  B6 lets an admin remove a member; it has a component test (22b). Source: QA 2 Dec.
