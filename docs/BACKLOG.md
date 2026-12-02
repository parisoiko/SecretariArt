# Backlog

What's planned, why it matters to a school, and where it came from. Product decisions are the owner's; this file
records them. Updated 2 Dec 2026.

## Now: milestone 7 (Blazor), last steps
- **Step 21: the payment form toggles in WebAssembly** (Prices: unit and price box; Settings: cancellation hours;
  a student's page: one-off discount fields). Same behaviour for the school; it moves the last form toggles out of
  `site.js`. Source: M7 plan.
- **Step 22: component tests, B14, docs, final QA run.**
  - B14: a field's error isn't linked to its field (`aria-describedby`), so a screen-reader user hears "invalid" but
    not why. That includes the WebAssembly islands' `FieldError`. Source: QA B14 (1 Dec).
  - Component tests (bUnit), including the class form island's authorization check, which no test covers yet.
    Source: BLAZOR-NOTES step 18.
  - Final QA: also retest G6 (and confirm G8, G9).

## Next
- **B6: remove a member from an organisation.** A school needs to take people off the list when they leave: a student
  who quit, a teacher who moved on. Today an admin can't. The owner chose to do it after M7. Still open (design
  needed): what happens to their enrolments, unpaid and future charges, upcoming classes and check-ins, a teacher's
  groups, and whether they can rejoin. Source: QA B6 (1 Dec), owner's decision.
- **G6: on the week grid, one-hour classes cut off the teacher's name.** An admin can't see who teaches a short class
  without hovering. Changed after its last retest ("first name · room"), so it needs a retest before more work.
  Source: QA G6 (26 Nov).

## Later (ideas from the README)
- **Online payments**: parents and students pay the fee themselves; the office stops typing in card and cash payments.
- **Real email delivery**: today emails are saved as `.eml` files, so invites and reminders don't actually reach people.
- **Calendar export (iCal)**: teachers and students see their classes in their phone's calendar.
- **Greek alongside English**: most staff and families at a Greek school work in Greek.

## Decided
- B7: enrolling a student whose group overlaps their class at another organisation says nothing, so one school learns
  nothing about the other (privacy). The student still sees the conflict on their own schedule. Source: QA B7, owner.
- The generator's preference order is fixed in `TimetableGenerator.cs`. Source: owner (M5).
- G8 (20 s Start over) and G9 (Kalamata's week piled onto Mon/Tue): fixed in the 26 Nov retest (2.8 s, days evenly
  spread). Source: QA G8, G9.
- B8–B13 (M7 QA): fixed in the 1 Dec retest.

## Left on purpose
- Per-class courses have places per class; enrolment itself isn't capped. Source: CLAUDE.md (M4).
- Generate's "Working it out…" stays a script in `site.js`: saying "wait" needs no server or WebAssembly.
  Source: BLAZOR-NOTES step 18.
