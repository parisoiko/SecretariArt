# Backlog

What's planned, why it matters to a school, and where it came from. Product decisions are the owner's; this file
records them. Updated 2 Dec 2026 (step 22 split into sub-steps).

## Now: milestone 7 (Blazor), step 22 in five turns
Step 21 (payment form toggles in WebAssembly) is done and pushed (a69173c). Step 22 is split so each turn can be
approved with "next":
- **22: field errors linked to their fields (B14), and fresh islands on every visit.** A screen-reader user who gets
  a refused form hears "invalid" but not why. That's 63 messages across 16 EditForms (14 pages and shared forms) and 4
  islands. Rules (and the other WebAssembly islands) can also show an unsaved change after following the same tab
  again, as the payment pages did before step 21. Source: QA B14 (1 Dec), step 21 review.
- **22b: component tests (bUnit).** The islands' behaviour (Rules summary, people filter, Add students, the payment
  toggles, copy link) is tested only in a browser script today. The class form's check that the person is still an
  admin has no test at all. Source: M7 plan, BLAZOR-NOTES step 18.
- **22c: the docs.** README "How it's built" and structure, CLAUDE.md (client project, island conventions),
  docs/NOTES.md §7 (still describes the MVC nonce and the global anti-forgery filter), TESTER rounds for the islands,
  and BLAZOR-NOTES completed. Source: M7 plan.
- **22d: release checks and the final QA run.** Production mode locally (/health, headers, WebAssembly under the CSP),
  the Docker image built in CI with both projects. QA retests B14 and G6, and confirms G8 and G9. Source: M7 plan.
- **22e: fixes, retest, close the milestone.** Source: milestone workflow.

## Next
- **B6: remove a member from an organisation.** A school needs to take people off the list when they leave: a student
  who quit, a teacher who moved on. Today an admin can't. The owner chose to do it after M7. Still open (design
  needed): what happens to their enrolments, unpaid and future charges, upcoming classes and check-ins, a teacher's
  groups, and whether they can rejoin. Source: QA B6 (1 Dec), owner's decision.
- **G6: on the week grid, one-hour classes cut off the teacher's name.** An admin can't see who teaches a short class
  without hovering. Changed after its last retest ("first name · room"), so it needs a retest before more work.
  Retest planned in 22d. Source: QA G6 (26 Nov).
- **Small things QA noticed but didn't file** (to confirm in 22d): the student "Check in" buttons don't say which class
  or date to a screen reader, so a blind student can't tell them apart; the Books search doesn't match emails
  (Enrolments does), so the office can't find a payer by email; no space before "·" in the Schedule tab's summary.
  Source: QA 1 Dec, "Other observations".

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
