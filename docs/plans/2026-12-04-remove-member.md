# B6: remove a member from an organisation (4 Dec 2026, owner's answers in)

The owner answered Q1–Q7 on 4 Dec; see "Decisions" at the end. The steps below follow them.

## Goal and why
People leave. Giorgos stops coming to Athens Drama School in December; Petros moves to another school. Today Eleni
can approve and reject requests but can't take anyone off: Giorgos stays on every enrolment list, keeps being billed
each month, can still check in to classes, and Petros stays the teacher of groups he no longer teaches. The office
ends up keeping a second list on paper of who has really left, which is the pain the app was built to remove.

After B6:
- Eleni removes Giorgos as a student. His places in groups end, his upcoming check-ins are cancelled (he's told), no
  new monthly fee is made for him, but what he already owes stays in the books and on his own My payments, so the
  office can still take his payment.
- Eleni removes Petros as a teacher. His groups lose their teacher (the timetable keeps their classes, with the
  usual "no teacher yet" warning) and the page tells her which groups need a new one.
- Dimitra teaches at Athens and studies at Patras. If Athens removes her as a teacher, Patras sees and learns
  nothing; her Patras student side is untouched. Her Tuesday 18:00 clash between the two disappears from her
  schedule, because she no longer teaches that Athens group.
- Nikos at Patras can't be locked out of his own school by mistake: the last admin can't be removed.

## What's there today (read from the code)
- `Membership` is one row per person, organisation **and role** (Dimitra could be teacher and student at one school:
  two rows). Statuses: Pending, Active, Rejected. Everything that grants access goes through `Status == Active`
  (`MembershipQueries.Live()`, `Approved(role)`, `HasApprovedAsync`, `Membership.IsLive`), so a new status is
  excluded everywhere at once.
- Access is read from the database on every request (`OrganizationAdminHandler` → `IsActiveAdminAsync`;
  `CurrentUserMemberships`), not from the sign-in cookie. A removal takes effect on the person's next click, with no
  sign-out needed. The class form's Interactive Server island (`SessionFields.razor`) re-checks on every change.
- Each organisation has exactly **one** admin today: the person who requested it (`OrganizationService.ApproveAsync`).
  Nobody can be made an admin later, and joining as admin is refused. So "an admin removes another admin" can't
  happen yet, and nor can the live "rights lost" QA probe.
- Members (`Members.razor`): Waiting for approval, People (the `PeopleTable` WebAssembly island, plain rows, no
  actions), Turned down recently. Approve is an endpoint (`MemberEndpoints.cs`); Reject has its own page.
- Unenrolling (`EnrolmentService.UnenrolAsync`) deletes the enrolment and cancels upcoming check-ins to the group's
  classes through `BookingService.CancelUpcomingAsync` (the student is told). That's the model for a student's side.
- Taking a teacher off a course (`CourseService`) already unassigns their groups there. Changing a group's teacher
  notifies the old and new teacher. That's the model for a teacher's side.
- Billing (`EnsureChargesAsync`) makes monthly fees only for approved students, so removal stops new fees by itself.
  Check-ins of past months are billed whatever the membership (a class attended is owed). The books, a student's
  statement (`GetStatementAsync`) and My payments (`GetMineAsync`) already include people who have charges but no
  membership; recording a payment doesn't check membership. Adding a one-off charge does (approved students only).
- Drafts name groups, not people; the teacher is read from the group when the draft is shown or used. "No teacher"
  is a warning, not a problem, so a draft stays usable.
- **Gap found:** Home's "Your requests" shows every membership that isn't Active as "Waiting for approval"
  (`WaitingMemberships` in `OrganizationViewModels.cs`); a removed membership would show there wrongly.
- **Gap found:** `ApproveAsync` accepts any membership that isn't Active, so a crafted post to
  `/members/{id}/approve` could bring a removed person straight back.

## Scope
- An admin removes a person from their organisation, ticking which of the person's roles go (all ticked by
  default). Any admin can make an approved teacher or student an admin too, and remove another admin, but never
  the last one.
- Soft removal: the membership row stays with a new status, **Removed**, plus when and by whom. The history stays
  (who was here, the charges they owe) and the row is reused if they come back (one row per person, organisation and
  role, as today). Hard deletion would lose the "removed on" history and the reason a balance belongs to someone.
- What each role takes with it:

| Role | What happens | What stays |
|---|---|---|
| Student | Enrolments deleted (as Unenrol does); upcoming check-ins cancelled and the person told, not billed; their discounts here deleted (a returning student's are decided again) | Every charge, paid or not, and its payments; check-ins already attended (this month's are billed on the 1st as usual); reminders for what they still owe |
| Teacher | Taken off every group they teach (classes stay, "no teacher yet") and off the courses' teacher lists; their availability here deleted | Classes and their students' check-ins (the class still happens with a new teacher) |
| Admin | Loses the admin pages at once | What they recorded (payments, drafts) keeps their name |

- A confirmation page before anything happens, showing exactly what will change: "2 enrolments end, 1 upcoming
  check-in is cancelled, €180 still owed stays in the books; teaches 3 groups (Acting I A, …) which will need a
  teacher". After removal, a summary message and links (their payments page, the groups needing a teacher).
- Members gets a "Removed" list (like Turned down recently): who, which role, when, by whom.
- The person removed is told once, by a bell notification **and an email** (through `IEmailSender`, which today
  saves `.eml` files). The admin types no reason. Their Home no longer lists the school, except under My payments
  if they owe money there.
- **Out of scope:** leaving a school on your own (Q4: the office removes people); choosing a replacement teacher on
  the remove page (Q3); a reason for the removal (Q6); deleting an account or personal data (GDPR erasure: a separate
  item); a platform admin removing people; suspending a whole organisation; telling a group's students that its
  teacher changed (not done for teacher changes today either); real email delivery (the email milestone after B6).

## Rules it touches
- **Cross-organisation privacy:** removal acts on one organisation's rows only (every query filtered by
  `OrganizationId`). Messages to the person name only that school. Another school sees no change except that clash
  warnings involving the removed classes disappear, as they would after any unenrol (B7 stays silent).
- **Billing:** charges keep their amounts; nothing is deleted. No new monthly fee after removal (the billing run
  skips non-approved students already). Past check-ins still billed. Waiving stays a per-charge action with a reason.
- **ScheduleChecker / TimetableClashes:** a teacher's groups unassigned means their classes get the "no teacher yet"
  warning; no new problems can appear (removal only takes constraints away). Drafts stay usable.
- **Check-ins:** all removal of classes from a student goes through `BookingService.CancelUpcomingAsync`, in the same
  save as the removal.
- **Notifications and email:** the person removed gets one bell notification and one email for the whole removal
  (the roles removed; for a teacher, the groups they no longer teach; for a student, that what they owe is on My
  payments). Both name only that school. The email is sent after the removal is saved; if sending fails, the
  removal stands and the failure is logged (the bell notification is already there). Links use `Email:PublicUrl`.
  The subject and body include the school's name, so no line breaks may reach the email's header lines (the
  `.eml` writer puts the subject straight into a header; security auditor to check).
- **Authorization:** the remove page and endpoint sit under `/admin/{organizationId}/members/...` (policy reads the
  route); the person and membership are looked up filtered by that organisation. A rate limit on the post, per
  `RateLimiting.cs` (security auditor to confirm which policy).
- **Membership status:** `Approve` refuses a Removed membership; `Join` handles Removed (Q5); Home's "Your requests"
  leaves Removed out.

## Steps
Each step: service tests on SQLite, then integration or component tests where a page changes; reviewer + security
on the diff.

1. **Removed status and a student's side (service only).** (Done 4 Dec; also bills attended classes at removal, `PR:` keys, and re-opens a Removed row on Join.) `MembershipStatus.Removed`, `RemovedAt`, `RemovedById`
   (one migration; enum stored as text, so no data change). `MembershipService.RemoveAsync(organizationId, userId,
   roles, byUserId)` for the student role: delete enrolments with check-ins cancelled (sharing Unenrol's code),
   delete their discounts here, one save. `PreviewRemovalAsync` returns the counts and balance the page will show.
   Close the two gaps (Approve refuses Removed; Home's requests leave it out). Tests: charges untouched, no new
   monthly fee next run, past check-ins still billed, upcoming ones cancelled (the check-in notice as today), My
   payments still shows the school, other organisations' rows untouched.
2. **A teacher's side.** (Done 4 Dec; removal runs in one transaction with a conditional claim.) Groups unassigned automatically (Q3), off courses' teacher lists, availability deleted.
   Tests include Dimitra: removed as Athens teacher, her Patras enrolments and clash warnings change as expected and
   nothing at Patras is written.
3. **The remove page.** (Done 4 Dec; flash messages can carry links, one per course.) `admin/{organizationId}/members/{userId}/remove`: the person, a tick per role they hold here
   (all ticked; Q2), the preview of what each ticked role takes with it, Remove. No reason field (Q6). People table
   rows gain a "Remove…" link (the island gets a plain URL per row, no server types). Flash summary with links
   (their payments page, the groups needing a teacher); post/redirect/get. Members' "Removed" list (who, which
   role, when, by whom). Integration tests drive the real form; nothing ticked is a field refusal
   (`AssertErrorsLinked`); a crafted post for another organisation's person is refused.
4. **Telling the person: bell and email** (Q6). (Done 4 Dec; bell saved with the removal, email after commit; Email:PublicUrl required outside Development.) One notification and one email per removal, from the same text: the
   school, the roles removed, a teacher's groups, and for a student "what you still owe there is on My payments"
   with a link built from `Email:PublicUrl`. Sent through `IEmailSender` after the save; a failed send is logged and
   undoes nothing. No line break from the school's name can reach the email's header lines. Tests with a recording
   `IEmailSender`: one email, the right address, only that school named; a throwing sender leaves the removal saved.
5. **Coming back** (Q5). (Done 7 Dec; note on the same role only, no wait after a removal.) `JoinAsync` re-opens a Removed row as a pending request, as with a rejected one; the request
   on Members shows "You removed them on 4 Dec 2026" like the turned-down note. Approving gives access back without
   the old enrolments or discounts. Tests.
6. **Make admin** (Q1). (Done 7 Dec; other admins told by bell; `DecidedById` records who approved, turned down or made admin.) A row action on Members: give an approved teacher or student the Admin role (a new Admin
   membership row, Active at once), with a bell notification to them. Tests, including another organisation's
   member refused.
7. **Removing an admin** (Q1). (Done 7 Dec; admin rows locked first, index on OrganizationId + Role + Status, other admins told.) The Admin role in `RemoveAsync`: any admin can remove another; the last admin is
   refused (whole-form message, also on a crafted post); removing yourself is allowed when another admin exists (the
   page warns you'll lose these pages; afterwards you land on Home). The live "rights lost" check is now reachable.
8. **QA run and docs.** (Done 8 Dec; QA rounds 39–43, R1/R2 fixed; former students can still get one-off charges, never discounts; the Removed list stays "removed now", history is a later item.) QA probes below; BACKLOG, NOTES (soft removal and why), README, TESTER rounds, CLAUDE.md
   (the Removed status, "call RemoveAsync, never delete a membership").

## QA probes this makes possible
- **Rights lost, live** (needs two admins, step 6): admin-1 opens Schedule → Add a class and fills it in; admin-2,
  in another session, removes admin-1's admin role; admin-1 changes the day: the live check shows nothing more, and
  Add class is refused (access denied), nothing saved. Also on Generate, Prices and Books in the same way (plain
  posts: the next click is refused).
- **A removed student:** Home no longer lists the school; My schedule shows none of its classes and none of its
  conflict warnings; checking in (including a crafted post to the check-in endpoint) is refused; My payments still
  shows what they owe there, and the admin can still record a payment; no new monthly fee next month (service test,
  as QA can't move the clock).
- **A removed teacher:** the groups show "no teacher yet" on the schedule; availability no longer offers the school,
  and a crafted availability post for it is refused; their own schedule drops those classes.
- **Dimitra across schools:** removed as Athens teacher → Patras pages unchanged; her Tuesday 18:00 clash gone from
  her schedule; Patras's admin sees no trace.
- **Guards:** last admin can't be removed (and not by a crafted post); a crafted approve on a removed membership is
  refused; removing a person of another organisation by changing the address gives access denied; double-submitting
  Remove is harmless (the second says they're already removed).
- **Coming back:** through the invite code: a pending request with the "removed on" note; approving gives access
  back but not the old enrolments or discounts.
- **Their Home:** a removed membership doesn't appear as "Waiting for approval".
- **Telling them:** one bell notification and one `.eml` in the QA app's pickup folder per removal, naming only that
  school; Dimitra removed at Athens gets nothing that mentions Patras.

## Decisions (owner, 4 Dec 2026)
- **Q1 → A.** Several admins per school: any admin can make an approved teacher or student an admin, and remove
  another admin; never the last one. (Not chosen: one admin only; a founder only they can remove.)
- **Q2 → A.** One page per person, a tick per role, all ticked by default.
- **Q3 → A.** A removed teacher comes off their groups automatically; the classes stay with "no teacher yet" and the
  confirmation links to them. (Not chosen: refuse until reassigned; choose replacements on the page.)
- **Q4 → A.** No "Leave" in B6: the office removes people.
- **Q5 → A.** They come back through the invite code: a pending request showing "removed on …"; old enrolments and
  discounts don't come back. (Not chosen: only the admin restores them.)
- **Q6 → a bell notification and an email**, with no reason typed by the admin. I see no strong case for a reason:
  the message is factual, a reason is read by the person and has to be worded on the spot, and the office speaks to
  someone who leaves anyway. The email goes through `IEmailSender` (`.eml` files today); real delivery is the email
  milestone after B6.
- **Q7 → A.** Every charge stays; the confirmation shows the balance and links to the student's payments page, where
  any one can be waived with a reason. (Not chosen: a "waive this month" tick; waiving automatically.)
