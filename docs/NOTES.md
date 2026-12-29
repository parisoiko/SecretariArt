# Design notes

Why SecretariArt is built the way it is: the decisions that aren't obvious from the code, and the alternatives I turned
down. Paths are relative to `src/SecretariArt/`.

## Contents

1. [One account, many organisations](#1-one-account-many-organisations)
2. [Keeping organisations apart](#2-keeping-organisations-apart)
3. [All clash rules in one place](#3-all-clash-rules-in-one-place)
4. [Generating a timetable with CP-SAT](#4-generating-a-timetable-with-cp-sat)
5. [Billing that can run any time](#5-billing-that-can-run-any-time)
6. [Check-ins that outlive their class](#6-check-ins-that-outlive-their-class)
7. [Security](#7-security)
8. [Messages](#8-messages)
9. [Testing](#9-testing)
10. [Two languages](#10-two-languages)
11. [Calendar export](#11-calendar-export)
12. [Cleaning up never-confirmed accounts](#12-cleaning-up-never-confirmed-accounts)
13. [Membership history](#13-membership-history)

---

## 1. One account, many organisations

The pain this app comes from: at a drama school's front office, the same teacher also taught at a dance studio across
town, and some students took classes at both. Each school planned its week alone, and the clashes surfaced on the day.

So a **person has one account**, and what they can do lives in **`Membership`** rows (user + organisation + role +
status). Dimitra can teach at Athens Drama School and study ballet at Patras Dance Studio with the same sign-in. Her
**My schedule** merges both, and an admin placing her Tuesday class at Athens is warned that she's busy elsewhere,
without being told where. Other schools' names stay private.

- Roles are per organisation (Admin / Teacher / Student), and a person can hold several in one organisation.
- Nobody grants themselves anything. A new organisation is a request that a **platform admin** approves; joining is an
  invite code that leads to a **pending** membership, which the organisation's admin approves or rejects (with a reason the
  person sees).
- **Leaving is a status, not a deletion** (B6). An admin removes a person's role (another admin's too, never the
  last admin's): the row becomes **Removed**, with when
  and by whom (`RemovedAt`, `RemovedById`), and grants nothing, like every status but Active. Keeping the row keeps the
  history (who was here, why a balance belongs to someone). If they come back through the invite code, the same row
  becomes a pending request again (see *Coming back* below). Approve takes Pending or Rejected only, so a crafted post
  can't bring a removed person straight back.
- A removed student keeps **My payments** (its link and Home's payments due) while they have charges anywhere, so the
  office can still be paid, and keeps their notifications. Everything else about that school goes from their pages.
- **A former student can still be charged a one-off** (B6 step 8, owner's decision). A cost from their time here
  (a costume, an exam fee) can turn up after they've left, so `BillingService.AddChargeAsync` takes anyone ever removed as a
  student there (`RemovedAt` set on their Student row, whatever has happened since: asked again, turned down), with no
  time limit. Never someone who was never a student there. Their bell says when they left ("{School} (you left on
  8 Dec): new charge: …"), so it isn't read as a sign they're still enrolled. Discounts are for current students
  only: no new fees are made for a former one, so a discount would apply to nothing. Their payments page
  (`PaymentsStudent.razor`) says "No longer a student here", has no *Change enrolments* link and no Discounts form,
  and keeps *Add a one-off charge*; `Statement.Current` and `Statement.Chargeable` decide. A form the service would
  refuse isn't shown at all. Found by QA (R1, 8 Dec).
- A removed teacher comes off every group they teach there (the classes stay, shown as "no teacher yet", and the admin
  is told how many groups need one), off the courses' teacher lists, and their availability there goes. Their other
  schools see nothing change, except that a clash warning their classes there caused disappears. A group's students
  aren't told its teacher changed.
- **The person removed is told once** (`Services/RemovalNotice.cs`): one bell notification and one email, built from
  the same facts. They name only that school, the roles removed, a teacher's groups (three by name, then "and 2 more
  groups"), and how many upcoming check-ins were cancelled (a count, folded into this one notice rather than the
  separate "check-ins cancelled" notice that Unenrol and moving group send). "What you still owe there is on My payments" appears only when something is owed. No reason and no
  "if this is a mistake" line: the admin types none. The bell is saved inside the removal's transaction, so it exists
  exactly when the removal does. So is the email, as a row in the outbox (below); it leaves within a minute or so,
  and a failed send is retried and undoes nothing.
- **A removal is all or nothing** (`RemoveAsync`, one transaction). Billing runs first, because it needs the
  membership still Active. Then the rows are *claimed* with one conditional update (Active → Removed, straight in the
  database). If two admins remove the same person at once, the second update waits for the first and finds nothing
  Active, so only one goes ahead and the other is told they were already removed. Any other change under the removal
  (the teacher edits their availability, someone saves the course) undoes the lot, claim and charges included, with
  "Something changed at the same moment; try again."
- **Accepted gap:** a group or course form saved at exactly the same instant, having read the teacher before the
  removal committed, can put them back on a group. The group then names someone who isn't a teacher there until an
  admin picks another; they get no access back. Locking every group and course a removal might touch would cost more
  than this rare double edit is worth. Likewise a stored timetable draft may still give a gap reason naming the
  removed teacher; the draft stays usable, and its groups simply have no teacher yet.
- **The remove page** (`Components/Pages/Admin/MemberRemove.razor`, Members' *Remove…* on each row): a tick per role
  they hold here, all ticked to start with, and under each what it takes with it (`PreviewRemovalAsync`). After the
  removal, Members' message links to what's left to do: their payments if they owe, and each course whose groups need
  a teacher. Members lists who was removed, as what, when and by whom (the latest 20, "the latest 20 of 26" beyond
  that). The school's only admin can't lose the Admin role (see *Removing an admin* below): their Admin role is listed
  without a tick, and if that is all they hold here, Members shows no *Remove…* link. Two form details:
  - A post for someone with nothing left to remove (a second click, an old tab) still finds a form of the same name,
    empty, that sends the admin back to Members with a message (for the only admin, left with just that role, the
    page shows the refusal where the form would be). Without that form, Blazor answers 400, because it only takes a
    post for a form the page renders.
  - A post with no box ticked sends no `Input.Roles` at all, so `Input` stays null. On a post the page starts from an
    empty model, never the default ticks, which would remove every role nobody chose. The service then refuses it,
    under the boxes: "Tick the roles to remove."
- **Coming back** (B6, owner's decisions). A removed person asks again with the invite code, at once: unlike a
  turned-down request there is no wait, because the admin chose to remove them, not to refuse a request they might
  repeat. Their request on Members says who removed them and when ("You removed them on 7 Dec 2026", or the other
  admin's name), then "Approving doesn't bring back their old places, discounts or groups", so nobody approves
  expecting the old set-up back. Home's request line adds "· removed before". The note belongs to the row, so it shows
  only on a request for the same role they were removed from. Approving gives the role and nothing else: places,
  discounts and groups are set up again by hand, and old charges stay as they were. `RemovedAt` and `RemovedById`
  stay after approval (history), and a second removal overwrites them. Billing treats classes before `RemovedAt` as
  settled, so that cut-off only ever moves forward and a later removal bills only classes since the earlier one. The
  Removed list shows people removed *now*: once they ask again they move to Waiting for approval, and a second
  removal replaces the first's date and name. It isn't a log (owner's decision, 8 Dec): a full membership history is
  a later backlog item. The turned-down note
  names who turned them down ("You turned down their last request on …", or the admin's name), from `DecidedById`
  below; rejections from before it was recorded keep the neutral "Their last request was turned down on …". Both
  dates are in school time, written en-GB.
- **Make admin** (B6, owner's decisions of 7 Dec). A school can have several admins. On Members' People table,
  *Make admin…* opens a page that asks first (`Components/Pages/Admin/MemberMakeAdmin.razor`) and lists what an admin
  can do. Only an approved teacher or student can be made one; nobody can ask to be an admin (joining as one is still
  refused). The Admin row is Active at once, because an admin decided it there and then, and their other roles stay.
  An old Admin row (a removed admin, say) is re-used, since the unique index allows one row per person, school and
  role. Two admins pressing at once: the index refuses a second new row, and re-using a row is a conditional update
  (only while it isn't Active), so exactly one goes ahead and the other is told "… is already an admin here."
  Accepted gap: if another admin removes their teacher or student role at the same instant, they can end up an admin
  only. Both admins asked for what happened, and the People table shows it.
- **The other admins are told** (owner's decision). The new admin gets a bell ("{School}: you're now an admin there.
  …"), and every other active admin of that school gets one too ("{School}: {Admin} made {Person} an admin.").
  Admin rights are the most powerful thing in a school, so if an admin's account were misused to hand them out, the
  others would see it at once rather than find out later. No email: the bell is enough for a change made inside the
  school. The page asks first all the same: undoing it means removing them as an admin, which tells everyone again.
- **Who decided is recorded** (`Membership.DecidedById`, migration `MembershipDecidedBy`). It's set when an admin
  approves, turns down or makes someone an admin, next to `DecidedAt`. Members shows it: "Made admin by you on 7 Dec
  2026" (or the other admin's name) under a person's roles, and the turned-down note above. It stays when a turned-down
  person asks again, so the request can say who turned them down, and is cleared when a removed person asks again:
  who approved them last time says nothing about the new request. It's empty for decisions made before it existed and
  for a school's first admin (the platform approved the school, not an admin of it).
- **Removing an admin** (B6 step 7, owner's decision Q1). Any admin can remove another admin, or themselves while
  another admin remains. The school's last admin is refused, for the whole form rather than under a tick, because it's
  about the school: "… the only admin here, and the school needs at least one: make someone else an admin first."
  The removed admin loses the admin pages at once: the `OrganizationAdmin` policy reads the database on every request,
  and a live island (Schedule's clash check) checks again on every change. Someone who removes their own Admin role
  lands on Home, as Members would now answer "access denied", and the message names the school. The other admins get a
  bell, as when one is made ("{School}: {Admin} removed {Person} as an admin and teacher. 2 groups have no teacher
  now."), and they choose the new teachers: an admin who has just given up the role can't open the course pages.
  Your own remove page speaks to you ("Tick the roles you're giving up here.", "You come off the teacher list…"), and
  you still get the same email as anyone removed (owner's decision, 8 Dec).
- **Never zero admins, even at the same moment.** Two admins removing each other (or each removing themselves) at the
  same instant could each read "the other is still an admin" before either writes, and both go ahead. So a removal
  that includes the Admin role does four things inside its transaction, in this order:
  1. *Lock* (`LockAdminsAsync`): a no-op update (`DecidedAt` set to itself) on the school's active admin rows, first,
     before anything else is written. The second removal waits here until the first commits or rolls back, and then
     reads what the first committed.
  2. The admin doing it must still be one: otherwise "You're no longer an admin here." (the other one got there first).
  3. The last-admin check.
  4. The *claim* (Active → Removed) also requires, in the same statement, another active admin (an `EXISTS`). The rule
     then holds in the write itself, not only in the read before it. Only a claim that includes Admin carries it.
  One definition of "an admin" serves all four and who is told: `Admins(org)`, an Approved Admin membership. The claim
  can only compare membership rows, so the checks must count the same rows.
- **SQL Server and SQLite behave differently here.** On SQL Server (read committed, with or without snapshot reads)
  the lock is what makes the second removal wait. SQLite already takes the whole database's write lock when a
  transaction begins (Microsoft.Data.Sqlite sends `BEGIN IMMEDIATE`), so removals run one at a time and the lock costs
  nothing. That's why the tests can't show the lock on SQLite: they show the claim's own guard instead (below, *Races
  made repeatable*), and the lock was checked by hand on LocalDB.
- **The index makes the lock small** (migration `MembershipAdminIndex`). A new index on (`OrganizationId`, `Role`,
  `Status`) replaces the one on `OrganizationId` alone (it also serves that foreign key). With it, the lock finds the
  school's admin rows without reading its other memberships, so a teacher's or student's removal running at the same
  time never waits on it, and the two can't deadlock (checked on LocalDB). `DecidedAt` is in no index, so the no-op
  update rewrites none.
- **Accepted:** the lock serialises only removals that include an Admin role, one school at a time; everything else
  runs as before. Making someone an admin isn't locked, since adding an admin can never leave a school with none. An
  admin removed while their tab is open keeps what's on screen until their next click, which is refused.
- Identity roles are used for one thing only: `PlatformAdmin`. Everything per-organisation is data, not roles, so it can be
  queried and shown ("pending since 3 Nov") instead of being buried in claims.

## 2. Keeping organisations apart

Every organisation-owned row carries an `OrganizationId`, and every query filters by it. That's a convention, so it is
backed by structure that makes it hard to forget:

- **One policy, read from the route.** Admin pages live under `admin/{organizationId}/...`, and the `OrganizationAdmin`
  policy (`Authorization/OrganizationAdminRequirement.cs`) reads that id from the route and checks for an active admin
  membership in an active organisation. Admin pages live in `Components/Pages/Admin/`, whose `_Imports.razor` puts the
  policy on every page in the folder, and they inherit `OrganizationPage`, which takes `OrganizationId` from the route as
  well, so the check and the page can't disagree. (Until milestone 7 the same job was done by an MVC base controller,
  `OrganizationAdminController`.)
- **Islands check again.** The one Interactive Server island, the class form's live clash check
  (`Components/Shared/SessionFields.razor`), keeps running on its own connection after the page was sent, so the page's
  policy check isn't enough. It asks "is this person an active admin here?" when it starts and again on every change,
  and stays refused once refused. The WebAssembly islands get only what the page already shows and call nothing on the
  server, so they need no check of their own.
- **Services take the organisation id** and use it in every lookup: `FindAsync(organizationId, courseId)`, never
  `FindAsync(courseId)`. Ids that come from forms (a teacher, a room, a student) are checked against the organisation
  before use.
- **A lesson from the security review (milestone 6).** One older MVC controller took `organizationId` as an action parameter.
  MVC binds a posted form field *before* the route value, so an admin of one school could post `organizationId=<another>`
  to their own URL: the policy approved the route's school, and the action changed the other one. It was fixed with
  `[FromRoute]`, and the Blazor pages and endpoints now take the organisation from the route only. As a safety net, the
  policy refuses any request whose form or query names a different organisation from its route, and an integration
  test keeps it that way.

## 3. All clash rules in one place

`Services/ScheduleChecker.cs` decides whether a class can go at a time and in a room. It sorts what it finds into two kinds:

| Kind | Effect | Examples |
|---|---|---|
| **Problem** | refused | a room double-booked (with changeover time); a teacher, group or student in two places (a teacher's classes at other organisations count); outside the school's days, hours or start times; a room without what the course needs (piano, mirrors) or too small for the students enrolled |
| **Warning** | saved, with a note | outside the teacher's availability or over their daily hours; a room smaller than the group's places; students (or the teacher, as a student) busy at another organisation; no teacher yet |

Everything that changes the timetable goes through it: the editor, enrolment and teacher changes (`TimetableClashes`),
the generator (problems become hard constraints and warnings become costs) and drafts (re-checked before use). With one
rulebook, the editor and the generator can't disagree about what is allowed. The checker is a pure function over a
`ScheduleContext` (the week's rooms, groups, sessions, availability and the people's other commitments), so it's tested
without a database.

## 4. Generating a timetable with CP-SAT

`Services/TimetableGenerator.cs` uses Google OR-Tools' **CP-SAT** solver.

- **One time axis for the week**, in minutes from Monday 00:00. "Two classes at once" is two intervals that overlap,
  whatever the day, so a single no-overlap constraint per room, teacher, group and student covers everything.
- Each session is an **optional interval** with a start from the times the Rules allow and one of the rooms that suit
  the course. Placing a session outweighs every other cost put together, so the solver places as many as it can and
  explains the rest, group by group (for example, the teacher teaches at another organisation at the only times left).
- **Soft rules are costs, ordered by the product owner**: teacher availability > daily hours > room size > a group once
  a day > starting on the hour > students busy elsewhere > an even week. The constants at the top of the file say this
  in code.
- **Two modes:** *Fill the gaps* keeps the current timetable and adds what's missing, and *Start over* re-plans the
  whole week. Either way the result is a **draft**: nothing changes until the admin looks at it and presses *Use this
  draft*. Before use it's re-checked with `ScheduleChecker`, because the timetable may have changed in the meantime.
- **Bounded:** a time limit, a 1% optimality gap (good enough for a timetable, and much faster to prove), four search
  workers, at most two generations at once across the server, and cancellation when the admin leaves the page.

I considered a hand-written greedy placer. It's simpler, but it can't trade one soft rule against another, and its first
bad choice can block every class after it. CP-SAT finds the best week the rules allow in a few seconds, and it reports
when it has proved nothing better exists.

## 5. Billing that can run any time

Payments are either **monthly** (billed automatically) or **per class attended** (students check in; last month's
classes are billed at the start of the next). `Services/BillingService.cs`:

- **Idempotent.** Every charge has a `Key` such as `M:{course}:{student}:{2026-11}`, unique per organisation. Billing
  can run from many places: when a payments page opens, and hourly in `BillingWorker`. Running it twice makes nothing new.
  The formats live in `ChargeKeys` and never change, because stored keys must keep matching: `M:` monthly fees, `P:`
  a month's classes attended, and `PR:{course}:{student}:{month}:{first check-in}` classes billed when a student is
  removed (below).
- **Removal bills what was attended, at once** (B6, owner's decision). `BillAttendedAsync` bills a removed student's
  attended and late-cancelled per-class check-ins straight away, this month's included, with the discounts and bundle
  cover they have *now*, before those go. It uses its own `PR:` key so the month's usual `P:` key stays free if they come
  back that month. From then on, their check-ins to classes that started before the removal count as settled: a later
  run never bills a class their bundle covered. `RepriceAsync` only touches current students, so a removed student's
  fees keep their amounts.
- **Charges keep their amounts.** A price or discount change only updates *this month's unpaid* fees (and says what it
  changed). Anything paid, part paid, waived or from an earlier month stays as it was billed.
- **Bundles:** the bundle price replaces its courses' prices only for students who take every course of the bundle,
  and never both in one month.
- **Discounts** stack multiplicatively (25% then 10% is 32.5% off) and can apply to everything, one course or one bundle.
  A named discount applies to a fee at most once (`PaymentSetupService.GiveDiscountAsync`): Siblings on everything and
  Siblings on Music Theory would take 25% twice off that course's fee, so the second is refused, whichever way round
  they're given. Siblings on a course and on a bundle can both stand, because a month's fee is either the bundle's or
  the course's, never both (QA, W4).
- **Time is the school's** (`SchoolTime`, Europe/Athens), so "this month" and due days don't shift with the server's time zone.
- **Money maths happens in memory.** SQLite, used by the tests, can't sum or compare `decimal` on the server, and
  the amounts per organisation are small.

## 6. Check-ins that outlive their class

For per-class courses, places are **per class**, not per enrolment: a group of 30 can share a studio of 12 places a
night. A check-in (`Booking`) records the course and the date as well as the class, so it stays valid history when the
class is moved or removed. Upcoming check-ins to a removed or moved class are cancelled (and the students told) through
one method, `BookingService.CancelUpcomingAsync`, called wherever classes go away, including when a draft is used.

## 7. Security

- **Sign-in:** Identity with lockout (5 tries, 10 minutes) and one message for "unknown email" and "wrong password"
  ("Wrong email or password."). A password reset also clears a lockout, so a locked-out person has a way back in.
- **One message left that says an account exists:** Sign in's lockout message ("Too many failed attempts…"), which
  only an existing account can reach. Kept on purpose (owner, 3 Dec): a locked-out person retrying in vain is worse.
  Register's "There's already an account with this email" went in email notifications step 9 (below). Whether the
  lockout message should go too, now that a confirmation email could carry the news instead, is a question for the
  owner (`docs/BACKLOG.md`).
- **Password reset:** the same answer whether or not the email has an account, links valid for two hours and usable
  once, and links built from a configured `Email:PublicUrl`, so a forged `Host` header can't point a reset link at someone
  else's site.
- **`Email:PublicUrl` is required outside Development** (B6). Every link in an email (reset, removal notice) comes from
  it; only Development may leave it empty and use the request's own address. The check (`ValidateOnStart` with
  `EmailSettingsValidator`, which checks every `Email` setting below too) is also forced in `Program.cs` right after `Build()`, before the database is migrated or
  seeded, so a misconfigured app stops with a clear message and touches nothing. `ValidateOnStart` alone would check only
  when the host starts, after the migration.
- **Email header lines are cleaned where every message is built** (`EmailMime.HeaderValue`, `Services/EmailSender.cs`).
  A subject or sender name can carry a name someone else typed (a school's), and a line break there would end the
  `Subject:` line and start another (`Bcc: …`). Control characters and the Unicode line and paragraph separators become
  one space; invisible format characters (zero-width spaces, the right-to-left override) are removed (step 8).
  Addresses aren't cleaned but refused: `maria@x.example` followed by a line break and `Cc: …` must be one
  address or nothing. Extra headers may not replace the ones the message is built from (`From`, `To`, `Subject`…).
  Both senders build their message with `EmailMime.Build`, so the `.eml` QA reads is what an SMTP server receives, and
  no caller has to remember.
- **Real email goes out by SMTP** (MailKit, `SmtpEmailSender`; email notifications step 1). Every provider offers SMTP
  (Postmark, Amazon SES, Brevo, a Microsoft 365 mailbox…), so choosing one is a setting and a bill, not code; a
  provider's own API would tie the code to one company. One connection per message: the app sends a handful an hour.
  The server's refusal is passed on as codes only, because its wording often quotes the address, and logs never hold
  an address, a body or the SMTP sign-in.
- **Notification emails go through an outbox** (`OutgoingEmail`, `IEmailOutbox`, `EmailOutboxSender`, `EmailWorker`;
  email notifications step 2). `Queue` adds a row to the caller's save, as the bell does, so the email exists exactly
  when its change does: a removal that rolls back emails nobody, and a mail server that's down never stops a removal
  or slows the page. `EmailWorker` sends what's due every minute. A failed send is tried again after 1 min, 5 min,
  30 min, 2 h and 6 h; after the sixth try the row is `Failed` and logged. Sending straight after the commit (as
  before) lost the email for good if the server was down or the app restarted at that moment.
- **At least once, not exactly once.** A message is marked Sent only after the server takes it. If the app stops in
  between, the row is sent again later: a rare duplicate is better than a lost notice. The outcome is recorded even
  while the app is shutting down, to keep that window small.
- **One row at a time, claimed in one statement.** The worker picks the oldest due row and claims it with a
  conditional update (only if still due), setting a `ClaimId` and a 15-minute lease, the same technique as a removal's
  claim. Two app instances never both take a row, and only the claim's holder records the outcome. 15 minutes is
  longer than any send can take (the SMTP timeout is at most 5), so a row is only taken over from a worker that died
  mid-send. Claiming one row just before its send, rather than a batch, means a shutdown never leaves rows claimed
  with a try counted but not made.
- **Old emails lose their text after 30 days** (owner's decision, 10 Dec). Address, subject (it names the school and
  the person's role), body and headers are cleared 30 days after the email was sent or given up on; the row keeps who
  (`UserId`), which school, what kind (`NotificationKind`) and when, so "were they told?" can still be answered. Logs never hold an address or subject, only the row's id and kind (the senders stopped
  logging the subject too).
- **Account emails don't use the outbox.** A password reset, a confirmation link and "you already have an account"
  carry a live one-use link, which must not sit in a table. Since step 9 they go through an in-memory queue instead
  (below).
- **An email address is confirmed before its account can sign in** (`IdentityOptions.SignIn.RequireConfirmedEmail`;
  email notifications step 9, owner's Q5 A). Since step 4 a school's emails go to whatever address was typed. A typo
  sends Giorgos's fees and class changes to a stranger, and anyone could register with someone else's address and
  join schools under it. Confirming first closes both. The cost is one more step for a new student at a busy front
  desk; the owner chose that over letting people in unconfirmed. Accounts made before this step were all marked
  confirmed by the `MarkAccountsConfirmed` migration (there are no real users yet), so nobody is locked out.
- **Register answers "Check your email" every time** (`RegistrationService.RegisterAsync`). Before, a taken address
  got "There's already an account with this email", which told anyone who typed an address whether its owner uses
  SecretariArt. Now the page reads the same and the difference goes by email, to the address's owner only:
  - a new address gets a confirmation link;
  - a taken, confirmed one gets "You already have a SecretariArt account": a Sign in link, and a Choose a new password
    link in case they forgot it;
  - a taken one never confirmed gets a "choose a password" link (a reset link), not a new confirmation link. Whoever
    started that account chose its password, and it may not be the address's owner. A new security stamp is set first,
    so every confirmation link sent before stops working.
  A password rule broken is still shown under its field, for a new and a taken address alike.
- **Confirmation links come from our own token provider** (`Services/EmailConfirmationTokens.cs`). Identity's
  built-in provider shares one lifespan setting with password reset (two hours, ours), too short for an email
  someone opens the next morning; ours lasts 24 hours. It can also say "expired" apart from "doesn't work", so the
  page can tell the person their link is only old. The code holds when it was made, the account, its own purpose and
  the account's security stamp, encrypted and signed with Data Protection (purpose `SecretariArt.EmailConfirmation.v1`,
  so a reset code or turn-off token isn't one). A password reset changes the stamp, so older links die. The clock is
  `TimeProvider`, so a test can let a link expire.
- **Opening the confirmation link confirms nothing; the button does, with the account's password**
  (`Components/Pages/Account/ConfirmEmail.razor`). Mail scanners and link previews open every link in an email,
  sometimes before the person sees it. If opening confirmed, someone who registered with another person's address
  would have it confirmed by that person's mail filter (this is called pre-hijacking: taking an account before its
  rightful owner has one). The password stops the same happening when the puzzled owner presses the button: only
  whoever chose the password can finish the account. The owner, who doesn't know it, follows "Choose a new one"
  instead. A wrong password counts towards the lockout, like on Sign in. The page names nobody, since the link may
  have been forwarded.
- **A password reset confirms the address.** The reset link came to that inbox, so it proves the address as well as a
  confirmation link does, and it is how the owner takes back an account a stranger started. If the reset is what
  confirmed it, the person is signed in and sent to My account with "Check your name and phone number": those were
  typed by whoever started the account, perhaps not them (the owner's default from the review). Nothing is cleared.
- **Until an address is confirmed, its emails say "Hello,"** without a name. The name is only what someone typed on a
  public form, and putting it in an email would let anyone send a stranger words of their choosing ("Hello Win a
  prize at …").
- **Sign in says "confirm first" only to someone with the right password** (`RegistrationService.WhyRefusedAsync`).
  Identity refuses an unconfirmed account before it checks the password, so on its own its answer would tell anyone
  that the address has an account waiting. We check the password ourselves first (a wrong one counts towards the
  lockout); only then does the page say "Confirm your email address first" with **Send the link again**. For an
  unknown address Identity answers at once, without the slow password hash a real account costs, so the time taken
  would give it away: we check the typed password against a fixed dummy hash, so both take about as long.
- **Send the link again answers the same always** (`ResendConfirmation.razor`): for an unknown address, a confirmed
  one and one waiting. Only the waiting one gets an email. It shares Forgot password's rate limit (`AccountRecovery`,
  per IP address), as does the confirm page's button, so neither can be used to flood an inbox or guess a password.
- **Account emails leave after the page has answered** (`Services/AccountEmails.cs`: `AccountEmailQueue`,
  `AccountEmailWorker`, `AccountEmailSender`). Register, Forgot password and Send the link again answer the same
  words either way, but sending inline would still give it away: a page with an email to build and send answers more
  slowly. So the page only puts the typed address in the queue, the same work for every address, and a background
  service looks the account up, chooses the email (or none), makes the link and sends it. Why this queue:
  - in memory (a `Channel`), never the database outbox: a live link must not sit in a table, so the request holds only
    the address and the link is made at send time;
  - not `Task.Run`: nobody would see it fail, it would have no scope for the database, and it would be cut off at
    shutdown;
  - bounded (1,000): a flood beyond that is dropped and logged, not queued without end; past half full it warns;
  - what is waiting when the app stops is lost. Accepted: the person asks for the link again.
- **At most one account email of each kind per address every 5 minutes** (`AccountEmailQueue.Gap`; review, step 9).
  Someone who types a stranger's address into Register or Forgot password again and again sends them one email, not
  hundreds. It is checked before queuing, where every address costs the page the same, so the answer doesn't change.
  A real person who asks twice within the gap still has the first email's link.
- **Signed-in sessions are re-checked every 2 minutes** (`SecurityStampValidatorOptions.ValidationInterval`; the
  default is 30). Identity compares the sign-in cookie with the account's security stamp, which a password reset
  changes. So when the owner takes back an account a stranger started, the stranger's session ends within minutes,
  not half an hour.
- **Only confirmed addresses get notification emails** (`NotificationService`). The bell is there either way. With
  sign-in needing confirmation this is nearly always everyone; it guards the gap of an account still waiting.
- **Never-confirmed accounts are never cleaned up**, for now. An address someone typed by mistake keeps its account
  (and the address) until its owner takes it back with a reset. Removing them after some days is in `docs/BACKLOG.md`.
- **Every email has one layout and one source of words** (`EmailContent`, `Components/Email/EmailLayout.razor`,
  `EmailRenderer`; email notifications step 3). An email is plain fields (greeting, paragraphs, one link, why you got
  it, which school). The HTML part comes from the layout component and the plain-text part from `PlainText()`, both
  reading the same fields, so the two parts can't drift apart and a Greek version later has one place to translate.
  The plain text is always sent: some people and programs read only that.
- **Built for mail programs, not browsers.** Inline styles and tables, because many programs drop `<style>` blocks
  and Outlook on Windows lays out with Word; one small `<style>` adds dark mode and narrow screens, and an email
  without it is still readable. No images, logos or tracking pixels: nothing reports who opened what, and nothing is
  fetched from outside. The full address sits under every button (owner's decision, 10 Dec), because some programs
  block buttons and a person should be able to see where a link goes. The footer is two lines: why you got this email,
  and who sent it (since step 8 a school's emails add a third: where replies go).
- **Typed names are encoded, Greek is not.** A school's or person's name goes in as text and Razor encodes it, so
  `<b>` or a quote in a name can't change the email. `HtmlRenderer`'s default encoder also turns every Greek letter
  into `&#x…;`, which makes the HTML several times bigger and the saved `.eml` unreadable. `EmailRenderer` gives its
  renderer its own small service provider with `HtmlEncoder.Create(UnicodeRanges.All)`: letters of any language pass
  as they are, while `<`, `>`, `&` and quotes are still encoded. The pages keep the app's own encoder.
- **Rendering happens inside the caller's transaction, and that's fine.** `QueueAsync` renders before it adds the row,
  so the removal's transaction waits for it. Rendering is a few milliseconds of in-memory work and touches no database,
  so it adds no locks and nothing that can fail halfway.
- **Every notification has a kind, and one table decides which are emailed** (`NotificationKind`,
  `Services/NotificationEmails.cs`; email notifications step 4). The owner's rule (Q1): everything addressed to you
  about your own classes, check-ins, payments and place at the school is emailed; notices about other people ("Eleni
  made Maria an admin") stay on the bell. Notifications from before kinds existed became `General`, bell only, so the
  migration emails nobody. The bell and the outbox share one list of kinds (`EmailKind` was merged into it), so every
  email can be traced to the notice it came with. `NotificationEmails.For` names every kind and throws for one it
  doesn't know, and a test runs through them all: a new kind can't quietly be emailed, or quietly not, until someone
  decides.
- **The bell and its email are added in one call** (`INotificationService.AddAsync`, `AddEachAsync`). Callers can't
  forget the email, and both land in the caller's save, so a change that rolls back rings no bell and sends nothing.
  Each email names only the school it's about, even for Dimitra, who is at two. `AddEachAsync` gives each person their
  own words (a draft used, check-ins cancelled) and reads the people, their roles and the school's name once per
  batch, not once per person.
- **Cancelled check-ins: one notice per student and school, per action** (owner's decision, 10 Dec). Deleting a
  course can cancel several of a student's classes at once; one email listing three by name, then "and 2 more", is
  better than five emails in a row.
- **Reminders are claimed before they're sent** (`BillingService.SendRemindersAsync`). Each charge is marked reminded
  with a conditional update (only while `ReminderSentAt` is empty), in the same transaction as its notice. With two
  app instances, the second waits for the first's commit and finds the charge already reminded, so nobody gets the
  same reminder twice. Now that a reminder is an email, a duplicate would be noticed.
- **A stopgap limit on actions that notify people** (`NotifyingChanges`, 60 posts a minute per person; owner's
  decision, 10 Dec). Each post can email a whole group, so a script, a stuck key or a stolen admin session could flood
  a school's families. One a second is far beyond an office filling in forms by hand. It stays since step 6: it
  limits what one admin can do, and the daily cap (below) limits what one person can receive.
- **Unconfirmed addresses were emailed until step 9** (owner's decision, 10 Dec): acceptable with no real users. Since
  step 9 only confirmed addresses are (above).
- **Some emails can be turned off, some can't** (`EmailSetting.CanTurnOff` in `Services/NotificationEmails.cs`; email
  notifications step 5, owner's Q3). Class changes, groups you teach, cancelled check-ins, receipts and waived charges
  can be turned off: they're news, and the bell still has them. Payment reminders, overdue notices, new charges,
  removed payments, leaving a school, becoming an admin and the outcome of a join or organisation request can't: they're about money owed or your place at a school, and the school
  counts on them reaching you. Turning a kind off never touches the bell (`NotificationService` adds the notice, then
  skips only the email). Each kind's setting sits beside its subject in the same table, so a new kind can't be added
  without choosing.
- **One list per person, not per school** (`EmailPreference`: user + kind, no `OrganizationId`; owner's Q3). The
  settings are about a person's inbox, so Dimitra chooses once for Athens and Patras. A school owns none of it, so
  it has no `OrganizationId`, on purpose. My account shows "Groups you teach" only to someone who teaches somewhere, or who
  turned it off already (so they can turn it back on).
- **Opening a turn-off link changes nothing** (`Components/Pages/Account/TurnOffEmails.razor`). Mail scanners and
  link previews open every link in an email, so a GET that turned emails off would turn them off for people who never
  clicked. The page asks, and only its button (a post) acts. It works signed out, acts on whoever the link names (not
  whoever is signed in), and names no one, since the email may have been forwarded.
- **One-click unsubscribe without an antiforgery token** (`Extensions/EmailEndpoints.cs`, RFC 8058). Optional emails
  carry `List-Unsubscribe` and `List-Unsubscribe-Post` headers, so mail programs show their own "Unsubscribe" button,
  which posts from the mail provider's servers with no cookie and no page. Antiforgery protects a visitor's sign-in
  from being used by another site; this endpoint ignores sign-in and acts only on the token, so there's nothing for
  it to protect. The token is the only authority: encrypted and signed with Data Protection (purpose
  `SecretariArt.EmailTurnOff.v1`, so a flash cookie or reset code isn't one), naming a user and a kind. It can only
  turn off one optional kind for one person, which they can undo on My account; a token for a compulsory kind is
  refused. Opening the address in a browser (older mail programs) leads to the page that asks.
- **Turn-off links never expire.** RFC 8058 asks that they keep working, and an email from last year
  should still do what it says. They also keep working after the person changes their email address: accepted,
  because what a link can do is small and undone on My account. They stop working only if the Data Protection keys
  are lost (`DataProtection:KeysDirectory` must be on a volume).
- **The "Email settings" link has no `#` in it** (`EmailLinks.SettingsPath`, `/account/emails`; QA E3). It used to be
  `/account/profile#emails`. The part after `#` (the fragment) never leaves the browser, so when someone signed out
  opened it, the server sent them to sign in with `ReturnUrl=/account/profile`, and they landed at the top of My
  account, the Emails section a screen further down. `/account/emails` is a real address, so it survives sign-in
  whole; it then redirects to `/account/profile#emails` (`Extensions/AccountEndpoints.cs`), which the browser can
  jump to. Emails sent before the fix still link to the old address, which still opens My account.
- **Turning a kind off is checked twice: when queued, and again when sent** (step 6). Until step 6 a queued email
  left within a minute, so a second check wasn't worth it. Now a class change can wait ten minutes and a receipt all
  night, so the worker looks again: a row whose kind was turned off while it waited is `Skipped`, and the bell still
  has it. In a group, only that change is dropped; the others still go.
- **Class changes made close together go as one email** (`EmailTiming.Grouped`, `EmailDigest.Merge`; step 6, owner's
  Q2). Eleni moving three of Giorgos's classes in five minutes should not mean three emails. A class change, a
  change to the groups you teach and a cancelled check-in wait `Email:GroupMinutes` (10 by default, 0 to 60; 0 sends
  each at once). When the first is due, every other class change for the same person and school made in its first ten
  minutes joins it: "Athens Drama School: 3 changes to your classes", each change's sentence in the order it was made.
  A class moved with a check-in on it is one email, not two. Never across schools: Dimitra's Athens and Patras changes
  stay two emails. The window is counted from the first change and doesn't stretch, so an admin working all morning
  can't hold a person's news back for hours.
- **Merging is a claim, like sending.** The worker claims the first row as usual, then takes the waiting rows with one
  conditional update (only rows still `Queued`, never tried, and only while its own claim holds). Each taken row is
  marked `Merged` with `MergedIntoId` pointing at the row that carried it. A second worker can't take the same row,
  and a row can't go both inside a group and on its own. On a retry the same rows go again. If the carrying row ends
  `Failed` or `Capped`, its merged rows are given the same status, so none reads as sent when it wasn't. To merge,
  the worker needs each change's words, not just a finished email, so rows keep their `EmailContent` (`Content`),
  cleared with the rest after 30 days.
- **Payment emails made at night wait for 08:00** (`EmailTiming.Daytime`, `EmailDigest.Daytime`). The hourly billing
  run or an admin working late shouldn't ping a phone at 02:00. From 22:00 to 08:00 Athens time they wait until 08:00;
  08:00 is safe from clock changes (Greece changes at 03:00 and 04:00), so the morning always comes exactly once.
  Class changes never wait: a 09:00 class moved at 07:30 matters now. A retry ignores the night: the email was due
  already.
- **At most 20 emails a day per person and school** (`EmailDigest.DailyLimit`; the plan's flood guard). A mistake or a
  stolen admin session could email a school's families all day; the per-admin rate limit slows that, this caps what
  each inbox gets. The day runs midnight to midnight Athens time. The 21st email is replaced by one saying "more news
  under the bell"; later ones are `Capped` and never sent, not even the next day (the bell has them, and a backlog
  arriving at once would be the flood again). Two app instances sending at the same moment may go one over: accepted.
- **Leaving a school and becoming an admin are never capped** (`PastTheLimit`; decided overnight on the owner's behalf,
  following the security auditor, to be confirmed). They don't count towards the 20 and always go. They're rare, and they
  are how a person learns that someone took over or emptied their school: a takeover that first sent 20 class changes
  must not be able to hide them. Payment emails stay capped.
- **A school's emails come from "{School} via SecretariArt"** (`EmailMime.SchoolSender`; email notifications step 8,
  owner's Q4). Giorgos should see at a glance that the email is from Athens Drama School, so the school's name leads.
  But every school sends from the one platform address (`Email:From`): a school's own domain would need its own DKIM
  and SPF set-up, which no drama school's office will do. "via SecretariArt" always stays, so a school reads as a
  customer of the platform, never as the platform itself. The name is cleaned like any header value and cut at 40
  characters (at a word if it can, never through the middle of an emoji), so "via SecretariArt" still shows in an
  inbox's sender column.
- **Replies go to the office, or the email says nobody reads them.** Families will press Reply. A school's admins can
  set an optional office email on the new Settings page (`/admin/{OrganizationId}/settings`), and it becomes the
  emails' Reply-To and a footer line: "Replies to this email go to the office at …". Without one, the footer says
  "Replies to this email aren't read: please contact Athens Drama School directly", rather than let a parent's
  question vanish silently. It is a separate field from `ContactEmail`: that is the requester's address for the
  platform admins and was never meant for families. Only one plain address is accepted, checked the way the email
  header will use it (`EmailMime.IsOneAddress`), so a saved office email can never make the school's emails fail.
- **The platform's own decisions come from plain "SecretariArt"** (`FromPlatform` in `NotificationEmails`). An
  organisation approved or turned down is the platform's word, not the school's, and a turned-down school has no office
  to reply to, so their footer says only "Sent by SecretariArt." (QA E2: it said "for {Org}", as if a turned-down
  school had sent it). Account emails (a password reset, a confirmation link, "you already have an account") are the same. `NotificationService` sets the sender on every other
  notification email from the school's row, so all of one school's emails agree, including the removal notice, which
  has its own wording.
- **Changing the office email is announced** (`OfficeEmailChanged`; decided overnight for the owner, following the
  security auditor, to be confirmed). Whoever holds the office email reads every reply to the school's emails. A
  stolen admin session could point it at a stranger's inbox and quietly collect parents' replies. So the school's
  other admins get a bell and an email naming who changed it and to what. It can't be turned off and goes past the
  daily limit, like becoming an admin. The old address gets a short note that it is no longer the office email. That
  note names neither the admin nor the new address (whoever reads the old inbox may have left the school), and it has no
  Reply-To. The page is rate-limited with the other actions that notify people (`NotifyingChanges`). The alert to
  the admins has no Reply-To either (`NoReplyTo`): replying "was this you?" must never reach the new address it warns
  about. Each admin and each old address gets at most 3 of these emails a day from one school
  (`OfficeChangeEmailsADay`); past that the admins still get the bell, so flipping the address can't flood an inbox.
- **Emails already queued keep their sender.** A row in the outbox carries the sender and Reply-To it was queued with,
  so a class change queued at 10:00 still answers to the old office if the address changed at 10:05. The page says so
  ("for a short while"). When the worker merges several class changes into one email, it takes the sender from the
  newest change, the same one the footer comes from, so the footer and Reply-To never name two different addresses.
- **Names that could pass for someone else are flagged, not refused** (`OrganizationNameCheck`, on the platform
  approval page; decided overnight for the owner, to be confirmed). The name now sits in every email's sender, so
  "SecretariArt Security – verify at secretariart-login.com" would make a school's emails look like the platform's.
  The approval page warns about a name with a web address, an email address or the word "SecretariArt" (also spelt
  with spaces, dashes or hidden characters in between). It doesn't refuse: a real school may have a dot in its name,
  and a platform admin reads every request anyway. Invisible characters are different: a zero-width space can hide
  "SecretariArt" from the check, and the right-to-left override can make "via SecretariArt" read backwards, so a name
  containing any is refused when the organisation is requested ("Type it again rather than pasting it"), and they are
  stripped from every header value too.
- **A decided request tells the person** (`JoinApproved`, `JoinTurnedDown`, `OrganizationApproved`,
  `OrganizationTurnedDown`; step 7). Until now Katerina only learnt she'd been approved by signing in again, and Sofia
  never heard about her organisation. Each outcome is a bell and an email, both pointing at Home, which lists your
  schools and requests (with the reason, if turned down). Home rather than a school's page, because someone turned
  down has no school page to open (decided overnight, to be confirmed). A turned-down email gives the reason the admin
  typed, but not when they may ask again (also to confirm). The footer of someone with no role there says why they
  got it: "because you asked to join Athens Drama School". An organisation's notice belongs to the requested
  organisation even when it's turned down: its row stays (`Rejected`), so the email names one school and the daily
  limit works as for any other.
- **Approvals go past the daily limit; turn-downs don't** (security review). An approval is rare and says "you're
  in", like becoming an admin. A turn-down carries the admin's own words, and before step 9 anyone could register a
  stranger's address, ask to join and be turned down again every ten minutes: without the limit, a school admin could
  send that stranger unlimited emails in words of their choosing. Counting them caps it at 20 a day; email
  confirmation (step 9) is the real cure, because now nobody can ask to join with an address that isn't theirs.
- **One decision, one notice: decisions are claims** (`MembershipService.ApproveAsync`/`RejectAsync`,
  `OrganizationService.ApproveAsync`/`RejectAsync`). Before step 7 two admins pressing Approve at once both "won", which
  did no harm: the row ended Active either way. Now each decision sends an email, so a race would send two, or an
  approval and a turn-down. So the page reads the request without tracking it, and the decision is one conditional
  update: "set Active where the status is still what I read". The first admin's update changes one row; the second
  changes none and gets "This request has already been handled." The notice is added in the same transaction, so a
  lost race tells nobody. That includes Approve racing Turn down: the approving admin saw a waiting request, not one
  just turned down. (Approving a turned-down request on purpose still works, from Turned down recently, where it shows
  as turned down.) The same answer comes from a Reject page left open in another tab: on a post it draws an empty
  form of the same name, so the service can say so instead of Blazor's bare 400 (QA E1; CLAUDE.md's hidden-form rule).
- **A claimed row stays saveable** (`Data/StoredUpdates.cs`, `db.AsStored`). `ExecuteUpdate` changes the database
  directly; EF's change tracker doesn't see it. If the same request already holds a tracked copy, that copy still says
  "Pending" (or "not reminded"), and the next `SaveChanges` could write the old value back or skip a later change.
  `AsStored` sets the new values on the copy and marks them as already stored: they aren't written again, and anything
  else changed on the copy is still saved. The payment reminder uses it too: a due date changed in the same context
  after the reminder's claim is now saved.
- **One overdue notice, the morning after** (`BillingService.SendOverdueNoticesAsync`, `Charge.OverdueNoticeSentAt`;
  owner's Q6). Eleftheria's case: her fee was due, she didn't pay, and nothing told her. The hourly billing run now
  sends one bell and email for each charge still owing something and not waived, from 08:00 school time the day after
  the due date: "Athens Drama School: €180.00 for Year 1 – Acting … was due on Saturday 5 September and is still
  unpaid." Then nothing more: the office follows up from the books. Each charge is claimed, like the reminder, so two
  app instances can't both send it. It counts towards the daily limit, and like every payment email it waits for
  08:00 if made at night.
- **A missed morning is caught up for a week, no longer** (`PaymentDefaults.OverdueCatchUpDays`). If the app was down
  on the morning, the notice still goes later; a fee due more than seven days ago is left to the office, who may have
  phoned already.
- **Former students get it too** (decided overnight, to be confirmed). What they owe stays theirs (B6), and the
  reminders already reach them. Their bell says when they left: "Athens Drama School (you left on 1 Sept): …".
- **Dates the office sets in the past send nothing.** A one-off charge added with its due date already passed is
  stamped as told: its "new charge" notice already gives the date, and a second email an hour later saying it's
  overdue would read as a telling-off. The same for a due date moved into the past. A due date moved to today or later
  clears the stamp, so if that date passes unpaid, one new notice goes (decided overnight, to be confirmed).
- **Deployment day sends nothing.** The `OverdueNotices` migration stamps every charge already past its due date
  (by the school's calendar, Europe/Athens), so the first hourly run doesn't email a week of unpaid fees at once to
  people the office may have spoken to. Only due dates that pass from then on get a notice. The demo data does the
  same for its overdue fees, and puts the notice on their bell so the wording can be seen.
- **The token sits in an address**, in the footer link and the header. It's cleared with the rest of the email after
  30 days (the outbox clears headers too), but a reverse proxy's access log may record it in the query string. The
  README's deployment notes say so.
- **How mail leaves must be said outside Development** (`Email:Delivery`: `Pickup` or `Smtp`, `EmailSettingsValidator`).
  Development, tests and QA save `.eml` files, so nobody gets real mail by accident; a server must choose, so it never
  ends up quietly saving its mail to a folder because a setting was forgotten. Like `PublicUrl`, a missing or wrong
  setting stops the app at start, naming the setting and the fix.
- **SMTP is encrypted outside Development.** `Security` must be `StartTls` (the default) or `SslOnConnect`; `Auto` is
  refused because it falls back to clear text when the server, or someone in between, doesn't offer encryption. `None`
  is allowed only for a server on the same machine or the Mailpit container, where nothing crosses the network. A
  timeout (1 to 300 seconds, default 30) keeps a hung server from holding the Forgot password page.
- **The SMTP user name and password never sit in a settings file.** They come from environment variables
  (`Email__Smtp__Password`) or, on a developer machine, `dotnet user-secrets`; the app refuses to start if an
  `appsettings*.json` file sets either. Those files are checked in and copied into the Docker image, where anyone with
  the code or the image could read the password.
- **Forgot password answers the same when a send fails.** A refused address or a server that's down is logged
  (without the address), and the page says what it says for an unknown address: an error page would tell a stranger
  the address has an account. Since step 9 the send happens after the page has answered (the account email queue),
  so a failure can't reach the page at all, and one failed email never stops the next.
- **`docker-compose.yml` listens on this machine only** (`127.0.0.1:8080`, Mailpit on `127.0.0.1:8025`): it's a trial
  set-up on one machine, not one to reach from the network. Mailpit (profile `mail`) is optional, so the
  trial still runs with `Pickup` and nothing else.
- **Rate limits** (`Extensions/RateLimiting.cs`): a global flood guard, plus sliding windows for sign-in, registration and
  password recovery (per IP), and for invite codes, organisation requests, timetable generation, member changes
  (`MemberChanges`, per person; 30 in 10 minutes, so a script or a stolen admin session can't empty a school in
  seconds; since email step 7 it also counts approving and turning down join and organisation requests, which now
  email the person) and admin
  actions that notify people (`NotifyingChanges`, above). Turning emails off from a link (`TurnOffEmails`) counts
  per address, 60 posts a minute: generous, because one-click posts come from a mail provider's few servers, shared
  by many families; a token can't be guessed, so the limit only keeps a script from keeping the database busy. Since
  milestone 8, My account's posts share sign-in's window: changing your password means typing the current one, so it
  could be used to guess it.
- **Browser headers** (`Extensions/SecurityHeaders.cs`): a Content Security Policy that runs scripts only from
  *files*, the site's own and Bootstrap's on jsdelivr (`script-src 'self' 'wasm-unsafe-eval' https://cdn.jsdelivr.net`).
  No page has an inline script, so there is no nonce: an injected `<script>` block is refused by the browser even if it
  got past Razor's encoding. `'wasm-unsafe-eval'` lets the browser compile WebAssembly for the islands; it allows nothing
  for JavaScript (`eval()` stays refused). Also `object-src 'none'`, `base-uri 'self'`, `form-action 'self'`, no
  framing (`frame-ancestors 'none'` and `X-Frame-Options: DENY`), `nosniff`, a same-origin referrer policy (so invite
  links don't leak) and a `Permissions-Policy` that turns off the camera, microphone and location.
- **Static files** are endpoints (`MapStaticAssets()` in `Program.cs`): compressed, fingerprinted and cached for good,
  open to signed-out visitors (the sign-in page's CSS) and outside the rate limits. There's no `<ImportMap />`, because
  it's an inline script the CSP would refuse; Blazor finds its files without it. `appsettings.json` turns off the
  Development catch-all for files added while running (`DisableStaticAssetNotFoundRuntimeFallback`), which had turned
  `GET /account/logout` from 405 into 404; the cost is that a new file in `wwwroot` needs a rebuild.
- **CSRF:** every form carries an anti-forgery token, and `UseAntiforgery()` checks it. Blazor pages refuse a bad or
  missing token by themselves; the minimal-API endpoints that answer shared forms (sign-out, approve, record payment…)
  are marked `.RequireAntiforgeryToken()` (`Extensions/AntiforgeryEndpoints.cs`), which refuses one with 400. Tests
  post without a token to those endpoints, and check that every post form on the main pages carries its own token.
  (Until milestone 7 this was MVC's global anti-forgery filter, and the CSP allowed inline scripts with a per-request
  nonce.)
- **Return addresses** (`Extensions/LocalUrls.cs`): a `returnUrl` is followed only inside the site, by the same rule as
  MVC's `Url.IsLocalUrl`: `/path`, but not `//host` or `/\host`, which browsers read as another site. Since milestone 8
  it also refuses any control character: browsers drop tabs and line breaks from an address, so `/<tab>/evil.example`
  would become `//evil.example`. The security review found no way to use this (Blazor encoded the redirect, so the tab
  never reached the browser), but the rule no longer depends on that, and `LocalUrlsTests` covers it.

## 8. Messages

When the app says no, the person should see where and why. Since milestone 8, every refusal from a service is one of
two kinds, and each has one place on the page:

| Kind | Where it shows | Examples |
|---|---|---|
| **A field's** | under that field, which is marked invalid and gets the cursor; no alert at the top | a classroom name already in use (Name); a session length the rules don't allow (Session length); a group's places fewer than its students (Places); availability ending before it starts (To) |
| **The form's** | in an alert above the fields (`<FormAlert>`), which gets the cursor | a class that clashes with another in the timetable, or falls outside the school's hours; a group or room posted from another organisation |

**The rule of thumb:** if changing one field is the only fix on this form, the refusal is that field's. If the fix is a
choice between several fields, or lies somewhere else in the app, it's the form's. So giving a group a teacher who
already teaches when it meets goes under **Teacher** (it's the only thing on the group's form that can fix it), while
the same clash on the class form stays in the alert (the day, the time or the room could each fix it).

How it works:
- A service names the field: `ServiceResult.Fail(message, nameof(ClassroomInput.Name))` (`Services/ServiceResult.cs`).
  A refusal with no field is the form's.
- The page calls `error = form.ShowRefusal(result)` (`Components/Shared/FieldMessages.cs`). If the form has that
  field, the message goes under it, linked like the model's own messages (`aria-invalid`, `aria-describedby`), and
  `error` stays null. Otherwise the text comes back for `<FormAlert>`. When the service and the form call a field
  differently, the page passes a rename (Rules: the service's `TeachingDays` is the form's `Days`).
- `site.js` puts the cursor on the first invalid field; if there's none, on the form's alert (`focusFormAlert()`), so a
  screen reader reads the reason at once. Flash messages after a button aren't form alerts and don't take focus.
- Availability posts to an endpoint that redirects back to My schedule, so the refusal can't stay in memory. It travels
  in the flash cookie as a `FieldRefusal` (form, field, message, and what was typed, as read):
  `FlashMessageService.Refuse` on the way out, `TakeRefusal` on the page. One post can be wrong in several places (no
  day and no start time, only possible if the browser's checks are bypassed), so a `FieldRefusal` can also carry
  `Others`: more fields' messages, by input name. `MessageFor` and `Invalid` read both, so every bad field shows at
  once, and the cursor goes to the first. Before the QA fix, a missing time gave one vague flash at the top (QA, W5).
  A post naming an organisation where the person isn't an approved teacher still gets a flash at the top: that
  organisation has no form on their page to put a message under.

**Several fields at once.** Prices is one form of many rows, and three prices can be wrong in one save. The service
returns `ServiceResult.Fail(problems, error)`: `Problems` is a list of `FieldProblem(Field, Message)`, each field named by
the row's id (`PaymentSetupService.CoursePriceField(id)` gives `"Courses[12].Price"`), so each message goes under its own
box. `Error` still holds them all as text, one per line, with the course's name, for anything that shows a refusal as
text. A post that names the same course twice is refused as a whole, in the alert: it can only come from a crafted form.
Every row's problem shows in one save, even when one box can't be read at all ("12,50,0"). The page then saves
nothing, but still passes the rows it could read to `PaymentSetupService.CheckPricesAsync` (the checks of
`SavePricesAsync`, without the saving), and merges those problems with its own "isn't an amount" ones. Before the QA
fix, one unreadable box hid a "-5" and a "0" beside it, so the admin found them one save at a time (QA, W2).

**Quote what exists.** Names are compared ignoring case and accents (`TextMatch`), so "solfege" matches "Solfège". The
refusal quotes the stored name, "There's already a course called Solfège.", not what was typed: the typed one may not
exist anywhere, and the stored one tells the admin which item is in the way (classrooms, courses, groups, bundles and
named discounts; QA, W1).

**Refusals through a redirect.** The charge cards' forms (Record payment, Change, Waive) post to endpoints that redirect
back, to the student's page or to Books (with its filter kept, through `returnUrl`). The endpoint calls
`flash.Report(http, result, formId, typed)`: a refusal that names a field goes into the flash cookie for that charge's
form, with what was typed; anything else is a flash message at the top, as before. On the page, `FieldRefusals` helpers
read it: `refusal.For(formId)` (only this charge's form), `MessageFor(field)`, `Invalid(field)` (for `aria-invalid`) and
`Typed(field, otherwise)`. The refused form opens by itself (`<details open>`), as typed.

**Cookie limits.** A browser drops a cookie over 4 KB, and the refusal would vanish with it. So the message is cut to 300
characters and each typed value to 200 (`FieldRefusals.Cut`, which never cuts a two-part character such as an emoji in
half), and the JSON keeps Greek letters as they are rather than escaping each to six bytes (a backslash, `u` and four
hex digits). That is safe because the cookie is encrypted and never written into HTML. The worst case stays under 4 KB.

**Links under a message** (B6). `FlashMessageService.Success(http, text, links)` leaves a success message with
`FlashLink`s (text and a site address; anything not local is dropped). A teacher with many groups could make that
cookie too big, so the JSON has a budget, `MaxJsonBytes` (2,400 bytes, about 3.3 KB once encrypted and encoded): links
are dropped from the end until it fits, and the message ends "and 3 more" (`TakeMoreLinks`). A budget in bytes rather
than a number of links, because Greek letters take two bytes each.

**What stays a flash message.** Buttons with no fields to fix: deleting a discount or a payment, Didn't come, Check in
and Cancel, approvals, a new invite code. There's no field to put the message under, so it goes at the top. Some
refusals stay in a form's alert because more than one field could fix them: "X already has this discount on Y" (another
discount or another course would do), or joining an organisation you're already in (another role or another code).

**The guard:** `ShowRefusal` puts a message on any property the form's model has, but a page only *shows* messages
for fields it renders a message element for. A service that names a field the page forgot would make the refusal
vanish. `EveryFieldAServiceCanName_HasAMessageTheFieldNames` (`AdministrationFlowTests`) opens each setup page and
checks that every field its service can name has exactly one message element, named by that field's input.

Rejected: a short "Please check the form" alert as well as the message under the field. On a long form it would be
easier to spot, but two places would say the same thing, and since B14 every other field error shows only under its
field.

### Our own wording

.NET and Identity come with their own messages: "The field Name must be a string with a maximum length of 100",
"The value '1.5' is not valid for 'Capacity'", "Passwords must have at least one uppercase ('A'-'Z')". They're written
for developers. Since milestone 8 every message a person can reach is ours, and it lives in one of three places:

- **`ViewModels/Messages.cs`:** the wording several forms share ("Use up to {1} characters.", the email and phone
  messages). Every validation attribute on a view model gives its own message (since Greek step 2, by name, read from
  `Resources/ValidationText` in the page's language: see section 10). When a post can't be read as the
  field's type (letters in a number box), Blazor writes its own sentence; `FieldMessages.Joined` swaps it for ours by
  the field's type (`Messages.Unreadable`: "Enter a whole number.", "Enter a date.", "Choose one of the options."), and
  shows only that one, not "required" as well.
- **`Services/PlainIdentityErrors.cs`:** an `IdentityErrorDescriber` (registered with `.AddErrorDescriber`) that
  rewords every Identity error, even ones no page shows yet. The account pages put each under its field: a wrong
  current password under Current password, a password rule under Password; an expired reset link goes in the form's
  alert. (A taken email used to go under Email; since email notifications step 9 Register never says so.)
- **`Services/PasswordRules.cs`:** the password rules themselves (`Apply`, used when Identity is registered) and the
  words for them. Identity reports each broken rule separately, and the form used to stop at the length, so a new
  student fixed one thing and met the next (B15). Now one sentence lists only what's missing: "Your password needs at
  least 8 characters, a capital Latin letter (A–Z) and a number." It says *Latin* because Identity counts only A–Z and
  a–z: a Greek capital doesn't count, and people should know why. The hint under the field comes from the same options.

**A gap: forms with a `FormName`.** The swap above needs Blazor's sentence to reach the form, and it only does when the
page's `[SupplyParameterFromForm]` has no `FormName` (Rules, Add classroom). A page with several forms names each one,
and then Blazor's form mapping keeps the error to itself: the field just comes back empty, so `[Required]` answered
"abc" in "Fees are due on day" with "Enter the day of the month." (QA, W3). Two small components close the gap
(`Components/Shared/`):
- `PostedValueValidator`, placed inside the `EditForm` as `<PostedValueValidator Prefix="Input" />`: on submit it looks
  at each posted number, date, time or choice; one that was sent with something but came out empty gets Blazor's own
  sentence, which `FieldMessages.Joined` then turns into ours ("Enter a whole number."). `Prefix` is the name of the
  page's model property, since the posted fields are called `Input.DueDay` and so on. Used on Payment settings, a
  student's one-off charge and the class form (`SessionForm`).
- `PostedInputNumber`, an `InputNumber` that writes back what was posted when it couldn't be read, so the box shows
  "1.5" again rather than coming back blank.
Only a tampered post can reach this (a number box won't take letters), but the message should still be the right one.
A select whose values are numbers (a group or room id, "Sessions start every") is marked `[Choice]` on the view model, so
an unreadable value says "Choose one of the options." rather than "Enter a whole number." (`Messages.Unreadable`).

**Counts and notifications.** A count in a message goes through `DisplayNames.Plural` ("1 place", "3 places"), never
"{n} places". Notifications start with the organisation's name and carry on in lowercase ("Athens Drama School: new
class: …"), because the name is the start of the sentence, not a heading.

**Why the form checks too.** `[PasswordRules]` (`ViewModels/PasswordRulesAttribute.cs`) runs the same rules with the
form's other fields, so every problem shows at once, on the first try. Identity still runs its own validator when the
password is saved; the two read the same options, and a test makes sure they agree.

**The guards** (`tests/.../Integration/PlainWordingTests.cs`):
- `EveryRefusedForm_SpeaksOurWords`: 21 forms, posted empty and then with every field wrong. No .NET phrase may appear,
  and each posted field gets its own message.
- `EveryValidationAttribute_HasOurMessage`: a reflection scan of both assemblies (the server and the WebAssembly
  islands). A new attribute without a message fails here before any page is opened.
- `TheFormsCheck_AgreesWithIdentity`: the form's check and Identity's real `PasswordValidator` give the same verdict on
  every sample password, Greek letters and emoji included, under our rules and under stricter ones.

**Found on the way.** Prices read "how it's paid" straight into the enum, so a crafted post with another value could
wipe a course's price or crash the page. It's now posted as text, and an unknown value is refused under that row
("Choose how it's paid.").

**Kept on purpose:** Sign in's lockout message (see section 7). Register's "There's already an account with this
email" was kept here too, until email confirmation replaced it (section 7, step 9). Sign in's other refusal, the same for an unknown email and a wrong password, is now a `<FormAlert>`, so the
cursor lands on it.

## 9. Testing

- **Service tests** run against SQLite in memory, a fresh database for each test, with a fake `TimeProvider`, so
  "the 5th of next month" is a fixed date.
- **Races made repeatable:** two admins at the same moment can't be timed by hand, so `Services/RemovalRaces.cs` has two
  EF Core interceptors (hooks that run inside the save) that make the other request happen at a chosen point of a
  removal: `RaceBeforeTransaction` (after the checks, before the claim) and `RaceBeforeSave` (inside the transaction,
  just before saving). The removal tests use them to show that one of two admins wins and that a change mid-removal
  undoes everything. A third, `RaceBeforeCommand`, runs the other request just before one chosen SQL statement (the
  claim), to show that the last-admin rule holds in the claim itself.
- **Component tests** use bUnit (`tests/SecretariArt.Tests/Components/`): one island rendered on its own in a test
  renderer, then clicked or typed in. They cover what only the running island does (the Rules summary following the
  fields, the people filter, the payment toggles, the copy button with a faked clipboard) and the live clash check's
  rights check: an outsider, a pending admin or a signed-out visitor gets no verdict, and nothing from the database
  appears in the markup. Each test was seen to fail against a deliberately broken copy before it was trusted.
- **Integration tests** start the whole app in memory (`WebApplicationFactory`) and go through the real forms: get the
  page, take its anti-forgery token, post the fields, follow the redirect. They cover the authorisation boundaries
  between organisations, rate limits (with low limits), password reset and email confirmation (emails are captured in
  memory; `RegisterNewUserAsync` confirms every new test account through the real confirm page), the security
  headers, the islands' first paint (their parameters decoded from the page), and field errors linked to their fields
  (`AssertErrorsLinked`).
- **Browser scripts** (Playwright with Edge) cover what only a real browser shows: WebAssembly starting under the CSP,
  focus after a refused save, a ticked box surviving a filter, accessibility with axe.
- **A QA agent:** a separate Claude session drives a copy of the app (`qa/`, port 5200, its own database) through
  Playwright, following `qa/TESTER.md`, a script of rounds and probes per milestone. It keeps a ledger of the data it
  created and files findings that I fix and it retests. Several real bugs were found this way, including an unclear
  error on a refused draft.
- **Accessibility:** every page reachable from the navigation was checked with axe-core at desktop width, and for
  horizontal overflow at phone width, for four kinds of user.
- **One culture for every test:** `TestCulture` (a module initialiser) pins every test to en-GB, so a laptop set to
  Greek gives the same results as CI. A test that wants Greek says so (`TestCulture.In(TestCulture.Greek, …)`).

## 10. Two languages

Most people at a Greek school read Greek first. The Greek milestone (`docs/plans/2026-12-11-greek.md`) lets everyone
choose Ελληνικά or English; step 1 laid the groundwork. The owner's answers (11 Dec): a switch on every page, saved on
the account; the device's language until someone chooses; emails and bell notices in each person's own language;
older notices stay as written; polite "εσείς"; role nouns avoided in sentences; an agreed glossary (for example
"ώρα μαθήματος" for one weekly class, "απαλλαγή" for waiving a charge, "μόνιμη έκπτωση" for a named discount).

**How a request gets its language.** In order: the culture cookie, then the browser's languages (Greek if it comes
before English), then en-GB (`Extensions/LocalizationExtensions.cs`). Not the address: ASP.NET Core can read
`?culture=el-GR`, but then a link Eleni shares would open in her language for Giorgos, and anyone could craft a link
that switches someone's site. Addresses stay English in both languages, so links in old emails keep working.

**The choice is the person's, kept in two places.** The switch writes a year-long cookie and, signed in,
`ApplicationUser.Language` (`"el"`, `"en"`, or null for an account that never chose). Signing in copies the account's
choice into the cookie (`OnSignedIn`), so Dimitra's phone and the office computer agree; an account that never chose
leaves the browser's language alone. Registering saves the page's language on the new account, so its emails will
follow it from the start. One edge the owner decided: someone who presses Ελληνικά on Sign in and then signs in into an
English account means Greek. So a press while signed out also leaves a small 30-minute marker cookie
(`.SecretariArt.LanguageChosen`, holding only "el" or "en"); at sign-in it wins and is saved on the account. Only a
press sets it, never the browser's languages, so an old cookie can't overwrite an account's choice.

**The switch** posts to `/language`: anonymous (Sign in needs it), with antiforgery, a return address only inside the
site (`LocalUrls`), and its own limit, `ChangeLanguage` (30 a minute). It only changes the person's own setting, but
each signed-in press writes to the database, so a script shouldn't be able to hammer it. It takes no email address,
so it can't tell anyone whether an account exists. Saving uses `ExecuteUpdate` on the one column, so a My account form
open in another tab still saves (the account's concurrency stamp is untouched).

**Hidden until finished.** `Localization:Greek` was on in Development and QA and off in production until step 8,
which switched it on everywhere. Off, there's no switch, `/language` answers 404, and neither a cookie nor a Greek
browser can choose Greek. A half-translated site should never reach a real school.

**Words in `.resx` files, by key.** One English and one Greek file per area (`Resources/SharedText.resx`,
`SharedText.el.resx`, …), on the server and in the client project, read with `IStringLocalizer`. Keys are short English
names (`Layout.SignOut`), never the English sentence, so fixing an English typo never loses the Greek. Rejected: C#
classes per language. The compiler would catch a missing word, but only a developer could edit the Greek, and
DataAnnotations, Identity and Blazor all expect `IStringLocalizer`. A test does the compiler's job instead
(`GreekResourcesTests`: every key in both languages, none empty, the same `{0}` placeholders, both forms of every
count, and every key the code asks for present). Greek, like English, has two forms for a count, so a counted phrase
is two keys, `Key.One` and `Key.Other`, chosen by `T.Plural(key, n)`.

**Who is the reader?** A page's thread runs in the reader's culture. But when Eleni moves a class, the notice is for
Giorgos, and the workers have no reader at all. So `DisplayNames` dates, days and money take the culture as a
parameter, and without one they're en-GB, never the thread's: otherwise a notice would come out in whichever language
the admin who caused it happened to read. For the same reason, text that's stored or read by a machine (a charge's
discount note, `ChargeKeys`, the solver's settings, demo notices) is built with `FormattableString.Invariant`, so
"12.5%" never turns into "12,5%" because a Greek page ran the code.

**School time, not server time.** Step 1 found pages using `.ToLocalTime()`, the server's time zone. A container runs
on UTC, two or three hours behind Athens, so "sent 23:30" could show the wrong day. Every time shown now goes through
`ToSchoolTime()` (Europe/Athens), as Members already did.

**The islands.** WebAssembly has no request to read a culture from. `blazor.web.js` is loaded with
`autostart="false"` and `site.js` starts it with `applicationCulture` read from `<html lang>`, which the server wrote
from the request. An inline script in `App.razor` would be the usual way, but the Content Security Policy allows no
inline scripts. The client loads Greek formatting data (`BlazorWebAssemblyLoadAllGlobalizationData`), which the
browser doesn't get by default.

**A side effect for browser scripts.** The switch's button comes before the page's own form, so a script that clicks
"the first submit button" now presses Ελληνικά. Sign-in and crawl scripts click `main button[type=submit]`.

### Step 2: the account pages, form messages and account emails

Register, Sign in, confirm, Forgot and Reset password, Send the link again, My account (with its email settings), the
turn-off page, Join and Register an organisation are now in both languages, with their refusals and emails.

**Validation messages by name, not as constants.** Until now each attribute carried a constant,
`[Required(ErrorMessage = "Enter your city.")]`. A constant can't change with the reader. MVC solves this with
`AddDataAnnotationsLocalization`, which looks each message up as it's shown; but that hook belongs to MVC's model
binding, and Blazor's `DataAnnotationsValidator` calls the attributes directly, so it never runs. The attributes'
own route does work everywhere: `ErrorMessageResourceType = typeof(Messages)` plus `ErrorMessageResourceName`, which
makes the attribute read a static property each time it words a message. `Messages`' properties read
`Resources/ValidationText(.el).resx` in the current request's culture, so the message follows the page. Rejected: a
custom validator component that translates after the fact (it would have to recognise English sentences). The admin
forms keep their English constants until steps 4 and 5.

**`ResourceText` for code that can't be given a localizer.** An attribute is made by the compiler, not by dependency
injection; `PasswordRules` and `PlainIdentityErrors` are shared by the form and Identity; an account email is worded
in a background service with no request. `Resources/ResourceText.cs` reads the same `.resx` files by the same keys
as `IStringLocalizer`, with the culture given or else the request's. It also has `AndList` ("a, b and c" / "α, β
και γ"), which the password sentence needs. Services that run inside a request (the join and organisation refusals
in `MembershipService` and `OrganizationService`) inject `IStringLocalizer<AccountText>` as usual.

**The password sentence** is built from parts in either language ("Ο κωδικός πρόσβασης πρέπει να έχει τουλάχιστον 8
χαρακτήρες και έναν αριθμό."). The rules are unchanged: a Greek capital still doesn't count, and the words still say
"Latin" so people know why.

**Which language an account email speaks (owner, 14 Dec).** The page asks for the email (Register, Forgot password,
Send the link again) and passes its own language. When the email is made, if the address has an account with a saved
language, that wins; otherwise the page's. So Giorgos, saved as Greek, gets a Greek reset link even from an English
computer at the office, and a stranger who types his address on an English page can't make his inbox switch language.
The look-up happens in `AccountEmailSender`, after the page has answered, so the answer and its timing are the same
whether or not the address has an account. A new account's confirmation follows its page either way, as that page's
language is what it was saved with. `EmailContent.Language` (stored with an outbox row) sets the footer's words and
the HTML's `lang`; rows queued before it carry none and stay English. Greek emails open "Γεια σας," with no name
(Q5 A).

**Email settings by key.** `EmailSetting` is now a key and whether it can be turned off; its label, topic and note
come from `EmailsText` (`Setting.{Key}.Label`, `.Topic`, `.Note`). My account and the turn-off page show them in the
page's language. Grouped emails used to merge only when their English topic matched; a Greek topic would never match
an English one, so `EmailTurnOff` now carries the setting's key and the digest compares that (old rows fall back to
the topic).

**Roles and organisation types.** Join's refusals name the role as its label in quotes ("Έχετε ήδη τον ρόλο
«Σπουδαστής»…"), one sentence per role, so the Greek never has to inflect a role noun (Q6 A). Organisation types
and role labels come from `SharedText` (`DisplayNames.Display(culture)`, `Label(culture)`).

**Testing it.** `GreekAccountPagesTests` opens 32 states of these pages in Greek (empty, refused, sent, signed in)
and fails on any word in Latin letters not on a short list (the site's name, "email", typed names): this finds text
nobody keyed, which the completeness test can't. `PlainWordingGreekTests` posts every account form empty and wrong
in Greek; `GreekResourcesStep2Tests` checks the keys built at run time (`Setting.{Key}.*`, `Role.{role}`).
`EmailDigestTurnOffTests` covers merging by key. One trap for anyone reading raw HTML: the localised text is
HTML-encoded, so an apostrophe arrives as `&#x27;` ("don&#x27;t"). Tests and browser scripts decode first.

**A test-only change.** `CopyLinkButton` waited two seconds with `Task.Delay(2000)`, and its test waited too, which
failed on a busy machine. It now waits through `TimeProvider`, which the client registers as on the server, and the
test moves a `ManualClock` on instead.

### Step 3: the student and teacher pages

Home, My schedule (the week grid, check-ins, Who's coming with a class's roster, availability), My payments and the
bell's page are now in both languages, with the answers to the buttons on them.

**Charges keep facts, not sentences.** Billing used to store each fee's words ("Acting I, December 2026") in
`Charge.Description`, so a Greek reader would have read English for ever. An automatic charge now stores the course's
or bundle's name as billed (`ItemName`) beside the kind, month, classes and amount it always had, and leaves
`Description` empty. `charge.Describe(culture)` (`Models/ChargeText.cs`) words it when shown; without a culture it's
English, for the notices and admin pages not yet translated. A one-off charge is still what the admin typed, the same
in every language. The name is kept as billed so that renaming a course doesn't rewrite past books.

**Old charges converted where it's safe (overnight default, for the owner to confirm).** The plan's default 8 said
charges made before this step would keep their stored English. The migration `ChargeItemName` converts them instead,
so last month's fees read in Greek too, but only where it can prove what the words were: it rebuilds in SQL the exact
English the old code wrote for that course, month and count, and converts the row only on a letter-for-letter match
(case-sensitive, also on SQL Server, whose default collation isn't). A course renamed or deleted since doesn't match,
and that charge keeps its English. `Down` rebuilds the English on SQL Server. The tests run the same SQL on SQLite.

**The clash warning is worded when shown.** `PersonalClash` keeps the other class's course, school and times;
`Words(culture)` makes the sentence. It names exactly what the English did, nothing more about the other school.

**Who gets which language.** `BookingService` (check in, cancel, mark away) and `AvailabilityService` answer the person
who pressed the button, so they use the request's language (`IStringLocalizer<ScheduleText>`). Notices they send to
someone else stay English until step 6. The bell's page shows stored notices as they are, marked `lang="en"` on a
Greek page so a screen reader pronounces them as English.

**Sorting doesn't depend on the language.** A statement used to break ties by `Description`. Sorting by the worded text
would order Giorgos' and Eleni's view of the same fees differently, so it sorts by month, then the stored name
(ordinal), then `Id`.

**Shared components follow the page.** The week grid, roster and role badge now read the page's language, on admin
pages too. So in Greek an admin page is mixed until step 5 (Greek badges and grid in English surroundings). Production
is unaffected while `Localization:Greek` is off.

**Overnight defaults, for the owner to confirm on QA.** Step 3 ran overnight, so these were decided by default:
1. Home greets in Greek with no name ("Καλώς ήρθατε", "Γεια σας"), as the emails do (Q5); English keeps "Hello,
   Giorgos". A name as typed reads wrong where Greek needs the vocative ("Γιώργο").
2. "Per class" is "ανά ώρα μαθήματος", and a dated class is "ώρα μαθήματος" everywhere. This changes the glossary's
   price row ("τιμή ανά μάθημα"); step 5's price pages follow the new wording.
3. Old automatic charges converted (above), not left in English.
4. Words outside the glossary: Ποιοι έρχονται, Πλήρες, Επόμενα; Εξοφλήθηκε, Μερικώς πληρωμένη, Ληξιπρόθεσμη από
   {date}, Προθεσμία: {date}, Εξοφλημένες και με απαλλαγή; Παρουσία, Δεν ήρθε, Τελικά ήταν εδώ; Απλό δάπεδο,
   Ελαστικό δάπεδο χορού, Τσιμεντένιο δάπεδο, Προβολικό, Συσκότιση; "Συγκρούεται με ώρα του μαθήματος X στη σχολή
   Y"; "έκπτωση «{0}» {1}% για: {2}"; "Giorgos ζητά ένταξη ως «Σπουδαστής»".
5. Shared components follow the page's language on admin pages too (above).

**Testing it.** `GreekStudentTeacherPagesTests` reads 30 states as Giorgos, Dimitra, Petros and Elena in Greek with a
stricter "no English left" check than step 2's: whole words only, typed text allowed only where a school or person
typed it (names; one-off charges' descriptions, nothing else), and the platform admin given a name that isn't an
English word, so "Admin" on a badge is still caught. A last test feeds the check an English badge and an
unconverted fee to prove it fails. `ChargeTextTests` covers `Describe()` and the migration (exact match;
a course renamed since, even only in case; a second run changes nothing; the English put back on the way down).
`GreekResourcesStep3Tests` checks the keys built at run time (floors, features, roles on Home), the Greek counts and
the clash in both languages; `WeekGridTests` runs in Greek; a Books search still finds an automatic fee by its course
and month.

### Step 4: the school's set-up pages

Members (with remove, make admin and reject), Rules, Classrooms, Courses, Groups, Bundles, Enrolments and Settings
are now in both languages, with their islands, refusals, confirm questions and answers. Still English: the platform
admin's reject page heading and its answers, and Generate's "Working it out…" (both step 5).

**One way to read a `.resx` outside a component.** Static code in an island (`RulesSummary`, which writes the
server's first paint and runs in the browser) can't be given a localizer. The client project now has
`Text/Words.cs` (`Get`, `Format`), and the server's `ResourceText.Get`/`Format` forward to it: the server references
the client, so the client is the only place both can share. The islands' words are client `.resx` files
(`RulesText`, `MembersText`, `CoursesText`), shipped to the browser as satellite assemblies for `en` and `el` only.

**Who reads the answer.** Six admin services (`MembershipService`, `OrganizationService`, `ClassroomService`,
`CourseService`, `EnrolmentService`, `RulesService`) inject `IStringLocalizer<AdminText>`: refusals and "done"
messages go to the admin who pressed, in their page's language. Notices to others (the removed person, the other
admins, a student whose class moved) stay English until step 6; `NoticesToOthers_StayEnglish_WhenTheAdminWorksInGreek`
holds that line. `TimetableClashes` and `CourseRules` take a culture for the same reason. The Greek clash says no
more than the English: another school's class is still only "ώρα μαθήματος σε άλλον οργανισμό" and a time.

**Names where each language puts them.** A sentence with a typed name ("{name} removed them on {date}") puts the
name in different places in Greek, and the name needs its own `lang`. `Components/Shared/NamedText.razor` takes the
worded sentence with `{0}` left in and puts a `<span lang>` there. Roles in a sentence come from
`DisplayNames.RolesInSentence`: English nouns ("a teacher and student"), Greek quoted labels («Εκπαιδευτικός» και
«Σπουδαστής») so Greek never inflects a role (Q6 A). `DisplayNames.Minutes` takes a culture ("1 ώ. 30 λεπ.").

**Confirm questions are worded by the page.** `site.js` shows `data-confirm` as it finds it and has no words of its
own, so each page builds the whole question with `T[…]`. The emails' sender suffix (" via SecretariArt") became
`EmailMime.SchoolSenderSuffix` so Settings can show and mark it as English until step 7.

**All admin validation messages in `Messages`.** The admin view models' last English constants are now named
properties read from `ValidationText`, as step 2 did for the account forms.

**Overnight defaults, for the owner to confirm on QA.** Step 4 ran overnight, so these were chosen by default:
1. Short durations «ώ.» and «λεπ.» ("1 ώ. 30 λεπ.").
2. "Αφαιρέθηκε στις {date} από τη διαχείριση ({name})": the pattern avoids a gendered pronoun for the person removed.
3. «χωρίς ανάθεση καθηγητή» for a group with no teacher (the owner's change, 15 Dec; first «χωρίς ανάθεση διδασκαλίας»).
4. «Το άτομο αυτό» / «το άτομο» for a person in sentences.
5. «Δικαιώματα διαχείρισης» for Make admin.
6. A typed name that starts a sentence takes a colon: "{name}: εγκρίθηκε η ένταξη ως «Σπουδαστής»."
7. «κατειλημμένες θέσεις» for places taken.
8. «Με λίγα λόγια» for "In short".
9. Slot choices «στο τέταρτο της ώρας / στη μισή ώρα / στην ακέραιη ώρα».
10. Greek placeholder examples («Α΄ έτος», «Μαύρο κουτί», «Απογευματινό»).
11. «Ώρες μαθήματος» to open the rules summary's first line.
12. «σε άλλον οργανισμό» for another school's class in a clash.

**Testing it.** `GreekAdminSetUpPagesTests` reads 39 states as Eleni in Greek (each page as it opens and as it
answers a refused save, confirm texts included) with the "no English left" check. Its allow-list is stricter than
before, and steps 2 and 3's detectors were tightened the same way: whole names of anyone, but first names and
initials only for the school's own people, never a last name alone. Otherwise the platform admin, named "Platform
Admin", would let an untranslated "Admin" through; each detector has a self-test that proves it catches one.
`GreekIslandsTests` renders `RulesFields`, `PeopleTable` and `StudentPicker` in Greek with bUnit;
`GreekResourcesStep4Tests` checks keys built at run time; the key scan now also reads literal `ResourceText` and
`Words` keys. 999 tests in all.

### Step 5: the timetable, payment and platform admin pages

The schedule editor, Generate and the draft, payment settings, prices, discounts, check-ins, a student's payments,
the Books, and the platform admin's pages are now in both languages, with their refusals and answers. Only bell
notices (step 6) and emails (step 7) are left.

**Reasons as phrases.** `ScheduleChecker`'s problems and warnings were English sentences, and a draft stored its
reasons ("No time works: …") in the database. Two admins of one school may read different languages, so a stored
sentence can't do. `Models/Phrase.cs` keeps a sentence as its facts: a `ScheduleText` key and a list of `PhraseArg`s
(a typed name, a time, a day, minutes, a count, room features, a group, a list of names, or another phrase).
`Words(culture)` builds the sentence for the reader. Rejected: storing both languages' sentences (a third language
would need a migration, and a fixed wording could never be corrected in old drafts). A phrase says exactly what the
English did; another school's class is still only a time.

**Old drafts.** A draft's reasons are stored as JSON in `DraftGap.Wording` (migration `DraftGapWording`). Only two
old reasons are always the same words (ran out of time; no classrooms), so only those are converted; the others carry
names, times and counts that can't be read back reliably, and keep their English, marked `lang="en"`, until the next
Generate replaces the draft. A reason that can't be read back says "Generate the draft again to see why.", never a
key or an error page. New drafts label a group "Course · Group" as typed; old ones keep "(group B)".

**Who reads the answer.** `ScheduleService`, `BillingService`, `PaymentSetupService` (with `RepriceResult.Describe`),
`OrganizationService`, `PaymentEndpoints` and `MoneyText` answer the admin who pressed in their language; notices
to others stay English until step 6. `OrganizationNameCheck.Warning` takes the platform admin's culture; the sender's
" via SecretariArt" stays English (marked) until step 7.

**Smaller things.** Generate's "Working it out…" comes from the button's `data-working`, worded by the page, as
`data-confirm` is: `site.js` still has no words. The Books search compares a charge's words in both languages, so
"December" and "Δεκέμβριος" both find December's fees whichever language the admin reads. An unnamed student in a
list of names is "a student" / «ένα άτομο» in the reader's language.

**For the owner to confirm on QA.** The Books search in both languages; old drafts converted only in part; " via
SecretariArt" in English on the approval page; and Greek words outside the glossary, listed in
`docs/plans/2026-12-11-greek.md`, "Decisions during step 5" (for example «Αυτόματη δημιουργία», «Έμειναν εκτός»,
«Δεν μπορεί να μπει εδώ», «Μηνιαία δίδακτρα», «Εξοφλημένα ή με απαλλαγή»).

**Testing it.** `GreekTimetablePaymentPagesTests` reads the timetable, payment and platform pages as admins in Greek
with the "no English left" check, including a clash refused, a session saved with a note, refused payment forms and a
flagged organisation name, and a draft reason that can't be read back. `DraftGapWordingTests` runs the migration's
SQL on SQLite (the two fixed reasons, the rest left alone, the way back). `GreekResourcesStep5Tests` checks every
phrase key and the keys built at run time in both languages. 1028 tests in all.

### Step 6: bell notices in each person's language

When Eleni moves a class, Giorgos (Greek) and Maria (English) are told by the same action. Until now the notice was
one English sentence for everyone; now each person gets theirs in the language saved on their account.

**A notice is words for any reader.** The services no longer pass a sentence to `INotificationService` but a
`Wording` (`Services/Wording.cs`): a small wrapper round a function from a culture to text, written
`Wording.Of(c => ResourceText.Format<NotificationsText>("Notice.Class.New", c, …))`. `NotificationService` looks up
every recipient's `ApplicationUser.Language` in one query per batch and calls the function once per person. No
language saved, or `Localization:Greek` off, means English. Never the thread's culture: the admin who pressed may
read the other language, and the hourly billing run has no reader at all.

**Worded once, then stored.** The owner's Q4: a notice keeps the words it was written in. So the finished text is
stored, cut to the bell's column, and is never worded again; someone who switches language later keeps their older
notices as they were. Rejected: storing facts and wording them when shown, as charges do (section 10, step 3). A
notice has dozens of shapes, and the owner wanted old ones left alone.

**Its language goes with it.** `Notification.Language` ("el" or "en"; migration `NotificationLanguage`) says what
the text was written in, and the bell page sets `lang` from it when it differs from the page. Guessing from the letters
was wrong once a notice could be English but name a course typed in Greek. Rows from before have none: they were
English.

**Emails, for now.** The email made from a notice is built from the same `Wording`, in English, until step 7. It is no
longer cut: only the bell's column has a limit, so a turned-down reason (up to 500 characters) now arrives whole.
`RemovalNotice` keeps the email and the link; its bell sentence is `BellText(…, culture)`.

**Smaller things.** "Unchanged" in the class form compares stored facts (the room's id), not worded text.
`DisplayNames.Truncate` never cuts an emoji in half. Greek lists of classes are separated with «·».

**For the owner to confirm on QA.** The decisions and Greek words in `docs/plans/2026-12-11-greek.md`, "Decisions
during step 6" (for example «Πριν: … Τώρα: …», «βγήκε από το ωρολόγιο πρόγραμμα», «κάποιος από τη διαχείριση»).

**Testing it.** `GreekNoticesTests` drives each kind of change with recipients in both languages (one class move:
Giorgos Greek, Maria English; Dimitra's two schools both in Greek; cancelled check-ins; teachers, enrolments, a draft
used, membership and organisation decisions, the office email; a long reason cut on the bell, whole in the email).
`GreekBellPageTests` checks that old and new notices keep their language and are marked. 1049 tests in all.

### Step 7: emails in each person's language

The same class move now sends Giorgos a Greek email and Maria an English one, as their bells already were.

**The language travels with the email.** An email is not sent when it's made: it waits in the outbox (a minute, or
until 08:00, or to be merged with other class changes). By then there is no request and no reader to ask. So every
queued email carries `EmailContent.Language` inside its stored JSON (`OutgoingEmail.Content`), and the worker words
the merged and "more news" emails from that, never from its own thread. No migration was needed; rows queued before
step 7 have no language and go in English. A row keeps the language it was queued in, even if Greek is switched off
later.

**The fixed words are keys.** `NotificationEmail` is now (Key, Lead, Page, Setting): the subject, the sentence before
the button, the button, the footer's "why you got this" and the "replies aren't read" note are `EmailsText` keys
(`Notify.*`), worded by `Compose` and `Why` in the reader's culture. Greek greets «Γεια σας,» with no name
(`EmailContent.Greet`), as the account emails do.

**No more English find-and-replace.** Some bells end by pointing at a page ("It's in your Schedule."), which the
email's button says instead. Step 6's email cut that pointer out by searching for the English words, which can't work
in Greek. Now the caller gives the email its own words: `Wording.Of(bell, email)`, read with `InEmail` (cancelled
check-ins, teaching changes). For the same reason `RemovalNotice` became a record of facts (the school, the roles,
the groups, the cancelled check-ins, what's owed), worded by `Bell(culture)` and `Email(culture)`; `AddAsync` takes
the email as a function of the culture.

**Merging two languages.** If someone switches language between two class changes, their merged email takes its
frame (subject, greeting, footer, button) from the newest change's language, and each change keeps the sentence it
was written in, as the bell does. Rejected: wording the old changes again, since the owner wanted notices kept as
written.

**Who reads the old office address's note.** That address belongs to the office, not to an account with a language.
The note goes in the language of the admin who made the change: it is the school speaking, it names nobody, and it
reveals only which language that admin uses.

**The sender.** "{School} via SecretariArt" becomes «{School} μέσω SecretariArt» for Greek readers. The school's part
(`EmailMime.SchoolSenderName`, cleaned and cut) and the suffix (`Sender.Via`) are separate, so the cut never depends
on a translation. Settings and the platform's name check show the sender in the page's language.

**The turn-off page** follows the visitor's language, never that of the account the link belongs to: whoever opens
the link sees the page they can read, and the page reveals nothing about the account.

**For the owner to confirm on QA.** The decisions and Greek words in `docs/plans/2026-12-11-greek.md`, "Decisions
during step 7" (for example «άλλαξαν οι ώρες μαθημάτων σας», «Άνοιγμα του Προγράμματος», «{N} αλλαγές στο
πρόγραμμά σας», which is broader than the English).

**Testing it.** `GreekEmailsTests`: one change gives one email per language; a merged email made by the worker, with
no request, in the rows' language; the plain-text and HTML parts say the same in Greek; the Greek subject encoded
correctly in the `.eml`; header cleaning in a Greek sender. `GreekTurnOffFlowTests` follows a Greek email's turn-off
link. 1062 tests in all.

### Step 8: QA in both languages, and switching it on

The last step ran the QA tester through every Greek round (49–55) in Greek and then in English
(`qa/reports/2026-12-15-run.md`, findings L1–L12), fixed what it found, and turned Greek on for everyone.

**On everywhere, unless turned off.** `Localization:Greek` is `true` in `appsettings.json`, and
`LocalizationSettings.Greek` defaults to `true`, so a deployment whose settings have no `Localization` section gets
Greek too. A school should never lose the language because someone trimmed a settings file. `false` still turns it
off: English only, no switch.

**The demo people have languages.** Dimitra and Giorgos read Greek, Eleni and Nikos English, so the demo shows one
school speaking two languages at once: Eleni moves a class, Giorgos' bell is Greek. The seeded bell notices are worded
in each person's language, with the same keys the timetable editor uses. Only a fresh seed sets them: an existing
database keeps what its people chose, because the seed never overwrites a person's own setting. To see the demo
languages on an older dev or QA database, delete it (or use the switch).

**Every page is checked in Greek, and stays checked.** `GreekEveryPageTests` reads what the earlier detectors left out
(Patras as its own admin, the error pages, My account for every role), and `EveryPage_IsReadInGreek_BySomeDetector`
lists every `@page` route by reflection and fails on any page no detector reads. So a page added next year can't
quietly ship in English. Tests that read a demo person's pages now pin the language (`SignInReadingAsync`) rather than
depend on the seed or on test order, and restore it afterwards (`KeepingLanguages`).

**What QA found and how it was fixed.**
- L12 (the serious one, in both languages, older than Greek): My account gave a 500 after sitting open a few minutes.
  The page rendered before its email settings had loaded. See `docs/BLAZOR-NOTES.md` section 32.
- L11: a merged email whose changes were written in two languages now marks each paragraph's `lang`
  (`EmailContent.ParagraphLanguages`), so a screen reader switches voice.
- L8: discount notes on charges are stored as facts with a point ("Staff family 12.5%"); `charge.DiscountText(culture)`
  shows "12,5%" to a Greek reader. The stored note is untouched, as with every stored fact.
- L9: money boxes are filled in with the page's decimal mark (`MoneyText.Field(amount, culture:)`); either mark is
  still read back.
- L10: a turned-down reason quoted on the bell is cut between words and its «…» closed (`Wording.Quoting`,
  `DisplayNames.CutAtWord`); the email still quotes it whole.
- L3: a missing space between two sentences on a class's check-in list (both languages).
- L1, L2, L4–L6 and the tester's notes: Greek wording (listed below for the owner).

**Why these choices, looking back over the milestone.**
- *`.resx` files.* The standard ASP.NET Core way, which DataAnnotations, Identity and Blazor all read, and a file a
  translator can edit without touching C#. The completeness a compiler would give is a test (`GreekResourcesTests`).
- *Notices worded when made.* A notice belongs to one person, and the owner wanted old ones kept as written. Charges
  and clashes are different: several people read them, each in their own language, so they store facts (steps 3, 5, 6).
- *Names never inflected.* Greek changes a noun's ending with its role in the sentence (Γιώργος, του Γιώργου, Γιώργο).
  Code can't do that reliably for a name someone typed, often in Latin letters. So every sentence keeps a typed name
  in a place where it needs no ending: after a colon ("{name}: εγκρίθηκε…"), in brackets, or as the subject. Greetings
  have no name at all («Γεια σας,»), and roles are quoted labels («Σπουδαστής») for the same reason.

**Overnight decisions, for the owner to confirm.** Demo languages on a fresh seed only; a missing `Localization`
section means Greek on; demo bells in each person's language; «Χωρίς ανάθεση καθηγητή» for a group with no teacher
(the owner's words, also in sentences; «Χωρίς καθηγητή» on timetable blocks); Make admin's button «Ανάθεση ρόλου
διαχειριστή» (the owner's); «όσοι
επηρεάζονται»; «ακυρώστε την»; «{0} μαθημάτων την εβδομάδα»; «όσο το δυνατόν συντομότερα»; «δεν μπορούν»; a
discount's scope as a phrase («για το μάθημα X» / «για το πακέτο μαθημάτων X» / «για όλα τα μαθήματα»; English
unchanged). **L7, decided by the owner:** the teaching hours read «Ώρες μαθημάτων Δευ–Σάβ, 09:00 έως 21:00»; «ώρα
μαθήματος» stays one class.

**Smaller things.** The empty week grid reads `Week.Nothing`; Administration's chooser is in both languages; the class
form's day and start-time row stacks below 20rem (a container query) so «Επιλέξτε…» isn't cut. Two Greek screenshots
were added (`docs/screenshots/schedule-el.png`, `my-schedule-el.png`). The README screenshot script
(`%TEMP%\sa-browser\readme-shots.mjs`, outside the repo) signs in as Dimitra and Giorgos, who now read Greek: run
again, it would take `my-schedule.png` and `phone-schedule.png` in Greek. Press English first in it to keep them
English. 1078 tests in all.

## 11. Calendar export

Students and teachers live by their phone's calendar. The calendar milestone puts their classes there
(`docs/plans/2026-12-15-calendar-export.md`). Step 1 is the file itself and a download on My schedule; step 2 adds
a personal subscription link, so the phone follows changes on its own; step 3 was the QA run and its fixes (both at
the end of this section).

**Our own writer, not a library.** `Services/Calendar/ICalWriter.cs` is about 120 lines. We only *write* calendars:
a handful of properties and one time zone. The parts RFC 5545 is strict about are few: escape `\ ; ,` and new lines,
fold lines at 75 *bytes* without splitting a Greek letter (two bytes in UTF-8), end every line with CRLF. Ical.Net is
a sound library, but it's mostly a parser and recurrence engine we'd never use, and every runtime package is one more
to watch for advisories (CLAUDE.md pins versions for that reason). So Ical.Net is in the **test** project only: the
tests read our output with it and expand the repeats, which checks our writer against an independent reader.
The writer also drops control characters, invisible format characters (such as U+202E, which reverses text) and
Unicode line separators from what a school typed, so a name can't break the file or disguise itself.

**One calendar per person, not one per school.** Dimitra teaches at Athens and takes ballet at Patras. She wants one
calendar, and one link to manage in step 2. Each event names its school (in its location and description), so
nothing gets mixed up, and neither school learns anything about the other: the file is what My schedule already
shows her. A class someone both teaches and attends appears once, as teaching. Students of a per-class course get
only the dated classes they checked in to (the owner's choice): a weekly event for every class would fill the
calendar with classes they don't plan to attend.

**Repeating events, with an end.** A weekly class is one event that repeats (`RRULE:FREQ=WEEKLY`) until the term
ends, so the phone says "every Tuesday" and the file stays small. An all-year school (no term end) gets 26 weeks
ahead, moved on at every download, so a copy left on a phone runs out instead of repeating for ever.

**Nothing before a class's last change.** A series starts at the first meeting on or after the term's start and four
weeks ago (so last month stays visible) that *starts after* the class was last changed (`ClassSession.UpdatedAt`). The timetable keeps only a
class's current day and time. If Eleni moves Acting I from Tuesday to Wednesday today, a series starting four weeks
back would claim it met on Wednesdays all month. A missing past week is better than a wrong one. The cost: changing
only the room hides the past weeks too. Past check-ins follow the same rule.

**The SEQUENCE number.** A calendar app replaces its copy of an event only if the new one has a higher `SEQUENCE`
(RFC 5545 3.8.7.4). So it must rise whenever an event's dates or times change: when the class changes, when the
school's term changes, and when the four-week (or 26-week) window slides on and moves the series' first or last
date. It's the seconds since 1 January 2020 of the latest of those, which stays within the 32-bit number the standard
allows until 2088. A second download with nothing changed gives the same number.

**Stable identities, with a fixed ending.** Each event's `UID` is `class-{id}@secretariart` or
`checkin-{id}@secretariart`. The UID is how a calendar app knows "this is the same event, updated", so a moved class
updates in place, and a class taken off the timetable simply isn't in the next file. The ending is fixed rather than
the site's address: if `Email:PublicUrl` ever changed, every event in everyone's calendar would otherwise be
duplicated. Never change the format.

**Words in the person's saved language.** "Teaching: Acting I · A" or «Διδασκαλία: Acting I · A», and the
calendar's name, follow `ApplicationUser.Language`, else English, never the request's. A calendar app fetching the
step 2 link sends no cookie, and the download says the same as the link will. What the school typed stays as typed.

**No one else's name.** No teacher, no other student, no email address (the owner's choice). Google or Apple keep
a copy of a subscribed calendar, so it should carry no one else's personal data. The teacher is one tap away on
My schedule, which every event links to.

**The download isn't cached.** `GET /schedule/calendar.ics` answers `Cache-Control: no-store`: it's someone's
timetable, and a shared computer's browser shouldn't keep it. It reads only the signed-in person, and takes nothing
from the address.

### The subscription link (step 2)

A subscription link is an address like `/calendar/{token}.ics` that the person pastes into Google, Apple or Outlook
once. The calendar app then fetches it by itself every few hours, with no cookie and no sign-in. So the token in the
address is the only thing standing between a stranger and someone's timetable, as with an email's turn-off link.
Everything below follows from that. The code: `Models/CalendarFeed.cs`, `Services/Calendar/CalendarFeedService.cs`,
`Extensions/CalendarFeedEndpoints.cs`, `CalendarFeedLimits` in `Extensions/RateLimiting.cs`.

**One link per person, 256 random bits.** `CalendarFeed` has the user's id as its key, so there's at most one. The
token is 32 random bytes from `RandomNumberGenerator`, written as base64url (43 characters of `A–Z a–z 0–9 - _`).
Guessing one is hopeless, so nothing else (no expiry, no second secret) is needed. Like `EmailPreference` it has no
`OrganizationId`: one link covers every school, and the feed is built fresh from live memberships at each fetch.

**The token is stored as it is, not hashed.** We hash passwords because a stolen table mustn't open accounts. Here
the trade is different. Dimitra adds the link to her phone, then a week later to her laptop: My schedule must show
the same link again. With a hash it couldn't, so she'd have to make a new one and her phone would stop updating. And
anyone who can read the `CalendarFeeds` table can already read every timetable those links would show, so a hash
would protect nothing extra.

**An exact match, case and all.** In base64url `aB` and `Ab` are different tokens. SQL Server's usual collation
ignores case, so the column uses `Latin1_General_BIN2` (byte by byte, set in the migration). As a second guard,
`OwnerAsync` compares the token it found with the one asked for in full, with `CryptographicOperations.FixedTimeEquals`
(fixed time, so how long the answer takes says nothing). Anything not shaped like a token isn't looked up at all.

**Every dead link looks the same.** A made-up token, an old one after "Make a new link", and a turned-off one all get
the site's ordinary 404. Nobody can tell a link that once worked from one that never did. Every answer, the 404 too,
carries `X-Robots-Tag: noindex` (no search engine keeps the address) and `Referrer-Policy: no-referrer` (a link
followed from wherever it shows doesn't pass the address on). `SecurityHeaders` used to overwrite every response's
Referrer-Policy with `same-origin`; it now only adds one when the response hasn't chosen its own.

**Why the feed's limits are counted inside the endpoint.** Our other limits are rate limiter policies, which decide
*before* the endpoint runs and can't wait for the database. The feed's fair limit depends on a database answer: is
this token someone's? So `CalendarFeedLimits` counts in the endpoint, in this order:
1. an address that has used up its tries at unknown tokens (`CalendarFeedUnknown`, 30 a minute) gets 429 with no
   look-up at all, until its window frees up;
2. a token that is no one's counts against its address and gets 404;
3. a real link counts against itself, keyed by its owner (`CalendarFeed`, 60 an hour).

Only real links get a counter, so a script sending made-up tokens can't fill memory. And `/calendar/` is left out of
the global per-address flood guard: Google and Apple fetch everyone's calendars from a few shared servers, so a
per-address limit would let one busy provider lock out everyone. The cost: a provider address that also keeps
fetching many dead links can be refused for its live ones for up to a minute. The two buttons on My schedule have a
limit of their own, `CalendarLink` (10 in 10 minutes, per person, not per address: pupils at one school share one).

**Caching.** The feed answers `Cache-Control: private, max-age=900`: the calendar app may keep it 15 minutes,
nothing shared (a proxy) may keep it at all. My schedule itself answers `no-store` whenever it shows the link,
because the page then holds the key.

**The link goes with the last class role.** When a removal leaves someone teaching or studying nowhere,
`MembershipService.RemoveAsync` deletes their link in the same transaction. They can no longer open My schedule to
turn it off, and if they join again later, an old link (perhaps one that leaked) mustn't come back to life: they
start with none. Removed from one school of several, or losing only an admin role, the link stays and that school
simply leaves the feed. Two removals of the same person at two schools at once could each still see the other's role
as live and both skip the delete, so each first locks the person's link row (a no-op update, taken before the admins'
lock so every removal locks in the same order). Removal is the only way a live teacher or student role ends;
deleting an account deletes its link with it (cascade).

**Warning: what else could write the token down.** The app's own log lines never hold a token: the rate limiter's
refusal line writes `/calendar/…` (`RateLimitPolicies.LoggablePath`). But three things outside our code would write
the full address, token and all:
- **request logging scopes** (`RequestPath`), printed by any logger with `IncludeScopes` turned on, JSON console
  loggers included;
- **raising `Microsoft.AspNetCore` to Information**, which logs every request's start and finish lines with its path;
- **a reverse proxy's access log** (nginx, IIS, a cloud load balancer).

A deployment should leave these off, or scrub `/calendar/…` paths from them, or treat its logs as holding everyone's
calendar links (and limit who can read them, and for how long).

### What the QA run taught us (step 3)

The QA run (`qa/reports/2026-12-22-calendar-run.md`) read every file as text and with a real calendar parser. It
found five things; four are fixed, one is known.

**The moment, not the day (C1).** "Nothing before the class's last change" used to mean the *day* of the change. At
18:28 Eleni moved a class to 09:00 the same Tuesday, and the calendar showed it at 09:00 that morning, a class that
never happened (it met at 10:00). The same with a room change: this afternoon's class showed in the new room. So now
the series starts at the first meeting whose start, in school time, is after the change: moved at 18:28 to 09:00
today, it starts next week; moved at 08:00 to 09:00 today, today's class is in. Past check-ins follow the same rule.

**Seconds, not minutes (C2).** Two moves in one minute (Wednesday, then back to Tuesday) gave the same `SEQUENCE`, so a
calendar app that fetched in between could keep Wednesday. Counting seconds since 2020 makes each change rise. Numbers
already sent, in minutes, are much smaller, so the switch only ever goes up. Two changes in the same second would
still tie, which nobody can do by hand.

**Every other `/calendar/` address is an ordinary 404 (C3).** The link with ".ics" cut off (some apps trim it) wasn't
the feed, so the sign-in rule caught it and redirected to sign-in with the whole address, token included, in
`ReturnUrl`: into browser history and any log of the query. Now a catch-all (`MapNotTheFeed` in
`CalendarFeedEndpoints`) answers anything else under `/calendar/`, any method, with the same anonymous 404 as a dead
token. It is not counted as an unknown try (apps that trim ".ics" fetch from shared provider addresses, and
counting them would get those addresses' real feeds refused); it doesn't carry the feed's mark, so the global flood guard still
covers it.

**A file name that isn't the token (C5).** Opening the link in a browser saved a file named after the token, leaving
the secret in the Downloads folder. The feed now sends `Content-Disposition: inline;
filename="secretariart-classes.ics"`, the download's name (`CalendarService.FileName`, shared by both).

**Known: renames don't raise SEQUENCE (C4).** Renaming a room, group, course or school changes the event's location,
title or description, but not `SEQUENCE` or `LAST-MODIFIED`: only classes and school rules record when they changed
(`UpdatedAt`). Most calendar apps replace a subscribed calendar's events at every refresh anyway; one that compares
`SEQUENCE` may keep an old name until the class's next change. Adding `UpdatedAt` to those four tables would close
it, if the owner wants.

## 12. Cleaning up never-confirmed accounts

An account whose address is never confirmed would stay for good, holding the address: a mistyped address at the front
desk leaves a stranger's address in our database. The owner chose to remove such accounts after 14 days, with no
reminder, once at install and then every night at 02:00 Athens time
(`docs/plans/2026-12-28-membership-history-and-cleanup.md`, part A). Step 1 only records two times; step 2 deletes.

**Two times on the account** (`Models/ApplicationUser.cs`, migration `AccountCreatedAndLinkTimes`). `CreatedAt` is
when the account was made, from `TimeProvider`: `RegistrationService.RegisterAsync` sets it in the same insert
(for a taken address it's never saved, so Register's work and timing stay the same for every address), and the seeds
set it too. `LastAccountLinkAt` is when an account email last carried a link to the account. No creation time was
kept before, so the migration gives every account still waiting to be confirmed the moment it runs: none is judged on
a guess, and such accounts go 14 days later, never at once. Confirmed accounts keep `CreatedAt` empty ("from before
it was recorded"): the clean-up never touches a confirmed account, so nothing reads it for them.

**The stamp comes before the link.** `AccountEmailSender` makes every confirmation, reset and "choose a password"
link, after the page has answered. Before it makes one, it stamps `LastAccountLinkAt` with one conditional
`ExecuteUpdate` on the account's row. Step 2 will delete only accounts not sent a link in the last 2 days (longer
than the 24-hour confirmation link and the 2-hour reset link), and it will delete with one conditional statement too.
So the database row decides which comes first. If the stamp wins, the clean-up skips the account and the link works.
If the clean-up wins, the stamp finds no row and nothing is sent: nobody gets a link to an account that's gone.
Stamping *after* sending would leave a gap where the email is on its way and the account can still be deleted.
An already-confirmed account asking for a confirmation is turned away before the stamp: no link, no stamp.

**Write-only after the insert.** Both columns have `SetAfterSaveBehavior(PropertySaveBehavior.Ignore)`
(`Data/SecretariArtDbContext.cs`): EF writes them on the insert and never again. The reason is Identity. It saves an
account with `Context.Update`, which writes *every* column from its copy. A copy loaded before the stamp (Sign in
counting a wrong password at the same moment, say) would put the old `LastAccountLinkAt` back, and the clean-up could
then take an account whose link had just been sent. The trap: changing either property on a tracked account and
calling `SaveChanges` (or `UserManager.UpdateAsync`) does nothing, with no error. Change them only with
`ExecuteUpdate`, in tests too; `AccountEmailSender` then uses `db.AsStored` so its own copy agrees (section 7).

### The clean-up (step 2)

**When an account goes** (`Services/UnconfirmedAccountCleanup.cs`). All of these must hold:
- its address was never confirmed. A confirmed account is never deleted, whatever else;
- `CreatedAt < cutoff`, the cutoff being `Accounts:UnconfirmedDays` (14) before now. It's a plain comparison: in SQL
  a comparison with NULL is never true, so an empty `CreatedAt` (a confirmed account from before step 1, or any row
  the migration missed) never matches, with no separate check. Never write `CreatedAt IS NULL OR …`;
- no account link was sent to it in the last 2 days (`LastAccountLinkAt`). That's longer than the 24-hour
  confirmation link and the 2-hour reset link, so a link that still works always finds its account;
- it holds nothing (`HoldsNothing`, below).

Each batch of 100 is one conditional `ExecuteDelete` that repeats every condition, so they're checked at the moment
of deleting, not when the candidates were read. An address confirmed or a link stamped in between keeps the account
(step 1's "the stamp comes before the link"). Small batches keep locks on the accounts table short. Two app
instances running it at once is harmless: each delete is conditional.

**"Holds nothing" goes beyond the plan.** The plan listed memberships, organisation requests, Identity roles,
charges, enrolments and check-ins. The code checks `NOT EXISTS` on *every* foreign key that would refuse the delete:
also being someone's `DecidedBy` or `RemovedBy` on a membership, student discounts, courses and groups taught, and
`Payments.RecordedBy`. None of these can exist for an account that never signed in. But if one ever did (a seeding
mistake, a future feature), a missing check would make the whole batch's delete fail on it, every night. With the
check, that account is skipped and counted as "kept, holding data". A new foreign key to the accounts table that
doesn't cascade must be added to `HoldsNothing`, and to the migration's SQL if its table existed when that migration
ran. Membership events (section 13) are the first: they're in `HoldsNothing` but not in the migration, whose SQL runs
before their table exists. What does cascade goes with the
account: Identity's claims, logins, tokens and roles, notifications, outgoing emails, email preferences, the calendar
link and teaching availability (normally none exist).

**02:00 Athens time, not 03:00** (`AccountCleanupWorker`). Athens changes its clocks at 03:00 local time. On the last
Sunday of March 03:00 never happens (the clock jumps to 04:00); on the last Sunday of October it happens twice. 02:00
happens exactly once every night. `NextRun` works out the next 02:00 in school time and the worker waits for it with
`Task.Delay(…, clock)`, so tests move a `ManualClock` across both clock changes instead of waiting for nights
(`Services/AccountCleanupWorkerTests.cs`). If the app is down at 02:00, nothing runs at start: the next night catches
up. If the timer wakes late (the machine slept), it runs once, then waits for the next 02:00, rather than running
every missed night in a row. An account kept one more day is harmless. It's also far from billing's 08:00 overdue run
and from anyone at a front desk.

**The one-off clean-up at install deletes nothing on day one** (migration `AccountCleanupAtInstall`). It runs the
same conditions, written once as SQL (`AccountCleanupTests` runs that SQL on SQLite and checks it deletes exactly what
the code would). But step 1, shipped the same day, gave every account then waiting to be confirmed `CreatedAt` = the
moment its migration ran, since no creation time was ever kept before. So on 28 Dec none is 14 days old, and every
account made since is younger still. Nobody is deleted on a guess; the first of them go 14 days later, in the nightly
run. The migration matters for a database where step 2 arrives more than 14 days after step 1: there it clears what has
waited long enough, at once, instead of at the first 02:00.

**The sentence.** Check your email (after Register and after Send the link again) and the confirmation email now say
"If you don't confirm your email address within 14 days, the sign-up is removed and you can simply register
again." It reads the same for every address, so it reveals nothing about whether one has an account. The number
comes from the setting, through `T.Plural` (`CheckEmail.RemovedAfter` in `AccountText`, `Confirm.RemovedAfter` in
`EmailsText`). No reminder email (owner, Q1).

**Logs and tests.** The run logs counts only ("Removed 3 never-confirmed accounts; kept 0 holding data"), never an
address, name or id, and nothing when both are 0. Tests switch the worker off (`Accounts:CleanUpInBackground=false`
in `SecretariArtFactory`) and call `RunAsync` themselves. The QA app keeps it on, on purpose: unconfirmed tester
accounts disappear 14 days after they were made.

**A worker that survives a timeout.** `BillingWorker` caught `ex is not OperationCanceledException`, meaning "not the
app stopping". But a database command that times out also throws an `OperationCanceledException`, which then ended
the worker (and, with the host's default, stopped the app). It now catches
`when (!stoppingToken.IsCancellationRequested)`, as `EmailWorker` and the account email worker already did, and the
new `AccountCleanupWorker` does the same: only the app's own stop is let through.

**Known, accepted by the owner (28 Dec): a sign-up kept alive by someone else.** Someone who registers *another person's* address can
keep that sign-up from being removed by pressing "Send the link again" every 2 days, since each link sent restarts
the 2-day window. They gain little: they still can't confirm without the email, and the real owner can always take
the address back with Register (which emails them a "Choose a password" link) or Forgot password. The owner
accepted it, and approved the 14-day sentence in both languages (28 Dec). Closing it would mean deleting an account while a link to it still works, which is worse.

**QA (step 6, round 58, `qa/reports/2026-12-28-run.md`): passed, no findings.** The sentence is on Check your
email and in both parts of the confirmation email, in both languages; the already-registered email doesn't have it;
the three Send-the-link-again answers (unknown, confirmed, waiting) read the same apart from the address. The removal
itself, at 02:00 after 14 days, can't be seen in one run: the tests cover it, and the QA app runs it for real.

## 13. Membership history

Each person's role at a school is one `Membership` row, and it keeps only the latest of everything: when they asked,
who decided, the last turn-down and its reason, the last removal. A re-join re-opens the same row, so when Petros is
removed in October and approved again in December, the removal is gone from view. The owner asked for the whole story,
for that school's admins only (`docs/plans/2026-12-28-membership-history-and-cleanup.md`, part B). Step 3 records it;
steps 4 and 5 add the pages that show it.

**A table of events, not more columns** (`Models/MembershipEvent.cs`). One row per thing that happened to one role of
one person at one school: `Kind` (asked, asked again after a turn-down or a removal, approved, turned down, removed,
made admin, first admin), `Role`, `At` (UTC), `ById` (who did it), `Reason` (turn-downs only) and `FromBefore`. More
columns on `Membership` could only ever hold "the last N"; a list of events holds every one. Facts only, as with
charges (section 8): the pages will word them in the reader's language, from the kind, the role, the current name of
whoever did it and the time in school time.

**History shows; the membership decides.** Nothing that decides what someone may do reads the events: the Members page,
the policies and every rule still read the `Membership` row. So a missing or odd event can at worst show something
wrong, never let someone in or keep them out.

**One door in, after the claim** (`Data/MembershipHistory.cs`). `MembershipHistory.Add` is the only code that writes
an event, and every service that changes a membership calls it: `JoinAsync` (asked, or asked again), `ApproveAsync`,
`RejectAsync` (with that turn-down's own reason, owner Q5), `RemoveAsync` (one per role claimed), `MakeAdminAsync`,
and `OrganizationService` when the platform approves a school (its first admin, with nobody as decider: platform staff
aren't named to schools). It's called after the change's claim succeeded and before the save that commits it, in the
same transaction. A decision that lost a race (two admins pressing at once) records nothing, exactly as it sends no
notice; a save that fails takes its event with it.

**Two holes the history showed.** Asking again after a turn-down or a removal used to change the row on a tracked
copy. Two clicks at once would both have re-opened it, and both would now record "asked again". It's now a
conditional claim like a decision (`ReopenAsync`): on the status as read and, after a turn-down, on that turn-down's
time, so one decided again in between is another request. The slower click is told how the request stands now. A
first request clicked twice at once was already refused by the unique index (person + school + role), but the second
click got an error page; it now gets "Your request … is already waiting for approval" (or "You're already a student
at …", if an admin was quick), and any
other save error is still thrown.

**Foreign keys, and why they differ.**
- **To the membership, by row and school together.** The event's `(MembershipId, OrganizationId)` points at an
  alternate key `(Id, OrganizationId)` on `Memberships`. `Id` alone is already unique, so the extra key costs one
  index, and in return the database itself refuses an event whose school isn't its membership's school. Cross-school
  privacy (section 2) then doesn't depend on every writer getting it right. It cascades: an event goes with its row.
- **To the person, the school and who did it: NO ACTION.** SQL Server refuses two cascading paths from one table to
  another, and users (and schools) already cascade to the events through memberships. NO ACTION rather than Restrict
  (which `DecidedById` uses) because NO ACTION is checked once the statement's cascades are done. So deleting a
  person or a school still takes their events through their memberships, including someone's own "asked" events, where
  they are also who did it. But an admin named on *another* person's events can't be deleted.
- **The clean-up** (section 12) therefore also keeps any account an event names, as the person or as who did it.

**Filling in what was kept** (owner Q4; migration `MembershipEvents`, `BackfillSql`). The migration turns what the
rows already held into events marked `FromBefore`, so the pages can say "earlier changes weren't recorded one by one;
this is what was kept". It only adds rows, once; `Down` drops the table. From each row:
- **Asked** (teachers and students; admins are appointed): at `RequestedAt`, by the person. If a removal or a
  turn-down came no later than `RequestedAt`, it was "asked again" after it (the later of the two when both did). A
  turn-down *after* `RequestedAt` answered this request, so it doesn't count.
- **Approved** (teachers and students, Active or Removed, with a `DecidedAt`): by `DecidedById`, empty when that
  wasn't recorded yet.
- **Turned down** (`LastRejectedAt`, with `RejectionReason`): by `DecidedById` only while the row is Rejected or
  Pending. On an approved row `DecidedById` is the approver, so nobody is named.
- **Removed** (`RemovedAt`, any role): by `RemovedById`.
- **Admin roles** (Active or Removed): made admin by `DecidedById`. With nobody recorded and held by whoever asked for
  the school, its first admin; otherwise "made admin" by someone not recorded (before B6 step 6).

`MembershipHistoryTests` runs this SQL on SQLite against rows of every kind. A fresh demo database is seeded *after*
the migrations ran, so the migration found nothing; `DbInitializer` runs the same `BackfillSql` once, only when that
start seeded the memberships and no event exists yet, so an upgraded database is never filled in twice
(`DemoHistoryTests`).

**Kept for good.** Like the payment books, events are never deleted by the app; a limit could be a later item. They
are small: a few rows per person per year.

**For the owner to confirm: turn-down reasons, kept for good.** Each turn-down's reason is now kept, as the owner
chose (Q5). Three things follow that weren't asked about directly:
- a reason is kept for good, as typed, with no way for anyone to correct or delete it. A hasty or unkind note stays;
- future admins of the school will read their predecessors' notes about a person, years later;
- the person it's about can't see it in the history (Q3), though they were told it when turned down.

A possible later fix, if the owner wants one: a platform-admin action "blank this reason" (the event stays, its reason
becomes "removed"), plus a hint under the Reject box ("the person reads this, and the school's admins keep it"). Nothing
is built for it now.

### A person's history page (step 4)

`/admin/{organizationId}/members/{userId}/history` (`Components/Pages/Admin/MemberHistory.razor`): the person's name,
their roles here now (with "waiting for approval", "turned down" or "removed" beside any that isn't live), then every
change, newest first. Every list on Members links to it: the people table, the waiting requests, the turned-down and
the removed lists. Read only and static.

**Not found tells nothing.** `MembershipHistoryService.GetPersonAsync` reads the person's membership rows at *this*
school first. None (a Patras-only person seen from Athens, or a made-up id) and it returns null before reading their
name or any event; the page calls `Navigation.NotFound()`. So both answer the same 404, word for word: an Athens admin
can't learn that a user id exists elsewhere by trying it. Teachers, students and other schools' admins never reach the
page (the `OrganizationAdmin` policy).

**One component words every event** (`Components/Shared/MembershipEventLine.razor`). It takes the facts (kind, role,
time, who) and words them in the page's language, so step 5's Member changes will read exactly the same:
- **Who did it:** "by you" for the admin reading the page, otherwise "by {name}" with the name as their account is
  named now (`NamedText`, so a Greek name carries its own `lang`). Asking, and removing yourself, name nobody else:
  the sentence already says who.
- **The first admin always reads "when SecretariArt approved the school"**, whoever the event records: platform staff
  are never named to a school.
- **Old decisions with nobody recorded** say only when.
- **A turn-down's reason** is shown as plain text (Blazor encodes it, so a typed `<b>` shows as typed), only here, on
  pages for that school's admins.

**What was kept, under one note.** Events filled in from old rows (`FromBefore`) are always older than recorded ones,
so they come last, under a single line: "Earlier changes weren't recorded one by one; this is what was kept." One note
for the group, not a mark on every line.

**"School", not "organisation".** The page's words say "this school" ("Roles at this school", "Only this school's
admins can see it"; Greek «σχολή»): it's what the admins reading it call their own place.

**Narrow screens.** The people table's row now has three buttons (History, Make admin, Remove). Below desktop width
(992px) they wrap rather than push Remove into a sideways scroll (`.table-actions-wrap`); in Greek they don't fit one
line at tablet width. On the waiting list the link sits under the person's details, not among Approve and Turn down,
which already fill a phone's width. And `.table-responsive` is now `position: relative`: each button's hidden "for
{name}" text (`visually-hidden`, which is absolutely positioned) was escaping the table's scroll box and widening the
whole page on a phone.

**For the owner to confirm: the Greek wording** (reviewed by us, not yet by the owner):
- first admin: «Ορίστηκε πρώτος διαχειριστής της σχολής» ("Made the first admin"), followed by «όταν το SecretariArt
  ενέκρινε τη σχολή»;
- made admin: «Ανατέθηκε ο ρόλος «Διαχειριστής»» ("Made an admin");
- who decided: «από τη διαχείριση ({name})» ("by {name}"), the same form as Members' «Αφαιρέθηκε στις … από τη
  διαχείριση ({name})»; for the reader, «από εσάς»;
- removing yourself: «Αποχώρησε ως «{role}»» ("left as") on History and Member changes, and «Αποχώρησε στις {date}»
  on Members' lists (step 6; «Αποχωρήσατε στις {date}» on your own row).

### Member changes (step 5)

`/admin/{organizationId}/members/changes` (`Components/Pages/Admin/MemberChanges.razor`, owner Q6): every event at
the school, newest first, 50 a page, each row the person's name (linked to their History) and then the same line as
on their page (`MembershipEventLine`). A **Member changes** button sits at the top of Members (beside the invite bar)
and of each History page. Read only, static, and it all works without JavaScript: the search is a GET form and the
pages are plain links.

**"Where to start", not "page 3".** The Newer / Older links carry the event the page ends at, as `?older={ticks}-{id}`
or `?newer={ticks}-{id}`: its stored time, then its id. The list is ordered by time and then id, so two events at the
same moment always keep one order. A page number would break while the office works: if Eleni approves someone while
Nikos reads page 2, everything moves down one, and page 3 repeats a row. "The 50 older than this one" never repeats
or skips a row, however many events arrive between clicks (`MemberChangesTests`). It's also cheaper: the database
starts at a point in the list rather than counting past every earlier page. Going Newer reads the 50 just above the
cursor, oldest first, and turns them round; when fewer than 50 are left that way, it shows the top page instead.
- **Parsed strictly** (`ChangesCursor.Parse`): two plain numbers joined by "-", at most 30 characters, a time that
  exists. Anything else (letters, a leading minus sign, a number too big) shows the newest page, never an error.
  `older` wins when an address carries both.
- **Only a position.** The cursor says where in *this* school's list to start; the school always comes from the
  route. A cursor copied from Patras's page, pasted into Athens's address, shows Athens's rows only.

**The search: names only, accents ignored, word by word.** `?q=` looks in the person's first and last name, never in
who decided or a turn-down's reason. Each word must be in the first or the last name, in any order, so "Eleni Pap"
and "Pap Eleni" both find Eleni Papadopoulou (step 6, QA H4: offices often write the surname first). Greek is often typed without accents ("Δημητρα" for "Δήμητρα"), and
SQL Server's collation keeps accents apart (SQLite's keeps case apart too), so the database can't do this match. So
`GetChangesAsync` reads this school's people (everyone with a membership row here, any status: every event's person
has one), matches them in memory with `TextMatch`, the same accent-blind, case-blind contains as the Members and
Books searches, and only then asks the database for the events of the matching ids. The text is tidied first
(`MembershipHistoryService.Search`): spaces at the ends dropped, runs of spaces made one (so splitting on a space
gives the words), and cut to 100 characters, the longest a name can be. A long search is cut, never refused. No match
says "No changes for anyone matching "…"" with a link back to every change.

**One parameter, however many ids.** The id list goes in as `EF.Parameter(ids).Contains(e.UserId)`. That sends the
whole list as **one** parameter, a JSON array the database unpacks (`OPENJSON` on SQL Server, `json_each` on
SQLite), rather than one parameter per id. A search for "a" at a large school can match thousands of people, and SQL
Server refuses a command with more than 2,100 parameters. Splitting the list into chunks would mean several queries,
and paging needs one ordered query. `ASearchMatchingThousandsOfPeople_StillPagesInOrder` covers it.

**Never kept by a browser.** Both history pages now set `Cache-Control: no-store` themselves: they show people's names
and admins' notes about them, which a shared computer's cache or a proxy shouldn't keep. They already *sent* "no-cache,
no-store", but only because the layout has a form, and ASP.NET Core marks any response that carries an antiforgery
token that way. A test checking for no-store would have passed even with nobody deciding it, and would go on passing
until someone removed the form, so it could never fail for the reason it exists. The page now says it, as My schedule
does while it shows a calendar link, and the test checks for exactly `no-store`.

### What the QA run taught us (step 6)

The QA run (`qa/reports/2026-12-28-run.md`, rounds 59–60 and five probes) found no blocker, major or minor problem.
Every change made at both schools was recorded once, in order, with the right person; nothing crossed between schools;
the filled-in rows sat under the note. Two cosmetic findings and two questions:

**"Removed themselves" on Members too (H1).** History said an admin who took their own role off "Removed themselves",
but Members' Removed list still read "Removed {date} by {their own name}", and in Greek «από τη διαχείριση ({name})»
of someone no longer an admin. Members now checks `RemovedById == UserId` first: "Removed themselves on {date}" on the
Removed list and "They removed themselves on {date}" on a waiting request, «Αποχώρησε στις {date}» in Greek. An admin
reading their own row (they took off a teacher role, say) gets "Removed yourself on {date}" / "You removed yourself
on {date}", «Αποχωρήσατε στις {date}».

**The People search hint fits (H2).** The box had room for 187px of text; «Αναζήτηση με όνομα, email ή τηλέφωνο» needs
about 267px. It's now at least 21rem wide from 768px (`.search-box-wide` in `site.css`), and below that, where every
search box takes the full width, it has a little less padding and smaller type, so the Greek fits a phone too.

**Surname first (H4).** See the search, above: word by word, in any order.

**"Turned down", everywhere.** The English message after a turn-down said "was rejected", while History, Member
changes and Members' own heading say "turned down". It now says "turned down" too.

**Newer after a change needs a second press, and that's right (H3).** With page 2 open, someone asks to join; pressing
**Newer** shows the 50 rows just above page 2's first row, without the new change, and with a **Newer** link of its
own, which then shows the top page with it. Nothing repeats or is skipped. That's what "where to start" means: Newer
asks for "the 50 just newer than this row", and those 50 haven't changed; the new event sits above them. Jumping
straight to the top would mean Newer sometimes skips rows the reader hasn't seen (all those between the cursor and
the top, when more than 50 arrived). Two presses that each show what they promise beat one that sometimes hides
rows. No code change; round 60 now expects it.
