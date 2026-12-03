# Milestone 8: plain messages (draft, 3 Dec 2026)

## Goal and why
When the app says no, the person should see where and why, in words the school would use.
- Eleni adds a second classroom called "Studio 1". Today "There's already a classroom called Studio 1" sits in a box
  at the top and the Name field looks fine. After: the message is under Name, the field is marked invalid, and focus
  goes there (as B14 does for the model's own checks).
- Nikos gives a one-off discount of 120 %: the message goes under the % field, not the top of the page.
- Eleni moves a class onto a room already in use: that's not one field's fault, so it stays in the alert, and focus
  moves to the alert so a screen reader reads it at once (today it says nothing until she goes looking).
- A new student (or Dimitra changing her password) types "abc": one message under Password lists everything that's
  wrong, in our words, instead of .NET's "must be a string with a minimum length of 8 and a maximum length of 100"
  and then, on the next try, two more Identity rules (B15).

## Scope
- (a) Service refusals on a form: each one is either a field's (shown under that field) or the form's (alert, focus).
  About 100 `ServiceResult.Fail` calls in 13 services; only the ones a form shows are in scope (classrooms, courses,
  groups, bundles, rules, availability, sessions, payment settings / prices / discounts / payments, organisation
  request, join code).
- (b) Every default message a person can reach, rewritten: DataAnnotations defaults (bare `[Required]`, `StringLength`,
  `Compare`, `Range`), Blazor's input parsing ("The X field must be a number."), and Identity's errors (password rules,
  duplicate email, invalid or expired reset link, wrong current password, lockout).
- **Out of scope:** translation (Greek is a later idea, though this gathers our wording in one place); changing any
  rule itself (password length stays 8, no symbol needed); flash messages after a successful save; refusals from
  row buttons that post to endpoints and redirect (they stay flash messages: there's no field to put them under).

## Rules it touches
- Services stay the place for business rules; a refusal gains an optional field name, pages stay thin.
- Cross-organisation privacy: no new message may reveal another organisation's data (B7 stays silent).
- `ScheduleChecker`: its problems stay form-level (alert + focus); its warnings still save with a note.
- Billing and notifications: unchanged.
- Accessibility: reuse B14's linking (`aria-invalid`, `aria-describedby`, `FieldMessages`), and site.js's
  "focus the first invalid field" gets one sibling: focus the alert when there's no invalid field.

## Steps
1. **Field refusals, the mechanism + setup pages.** `ServiceResult` gets an optional field; a page puts a field's
   refusal under it with `FieldMessages.AddMessage`, otherwise in the alert, which takes focus. Classrooms, courses,
   groups, bundles, rules, availability, session form (clashes stay in the alert). Service tests assert the field;
   integration tests assert the message is linked to its input; a browser check of focus.
2. **Field refusals, payments and organisations.** Payment settings, prices, named and one-off discounts (%, reason),
   record payment, organisation request, join code. Same tests.
3. **Our own wording (b) and B15.** An Identity error describer in our words; Register, Reset password and My account
   show all failing password rules as one message; model defaults replaced (`Messages` holds shared phrases); a test
   that fails if a reachable page shows a default .NET phrase ("The field", "must be a string", "Passwords must").
Then: TESTER rounds for the three, QA run, fixes, retest.

## Questions for the owner
1. **One milestone or two steps?** (A) One small milestone, three steps, one QA run at the end. *Recommended*: (a)
   and (b) touch the same forms (Register is in both), so one run checks them together. (B) Two separate steps,
   each with its own QA run: each lands sooner, but twice the QA.
2. **A field's refusal: under the field only, or also at the top?** (A) Under the field only, focus on it.
   *Recommended*: the same as every other field error since B14; one place to look. (B) Under the field and a short
   "Please check the form" alert at the top: easier to spot on a long form, but two places say the same thing.
3. **Password message: what does it list?** (A) Only what's missing, in one sentence ("Your password needs at least
   8 characters and a capital letter."). *Recommended*: says exactly what to fix. (B) The whole rule whenever any
   part fails ("Use at least 8 characters, with a capital letter, a small letter and a digit."): one fixed sentence,
   easy to read, but makes people check rules they already meet. Either way, the rule is also shown as the hint
   under the field before they type.
