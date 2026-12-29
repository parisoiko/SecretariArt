# Membership history and cleaning up never-confirmed accounts (28 Dec 2026)

**Status: done 28 Dec 2026. Six steps, all 28 Dec: steps 1–2 the clean-up (step 1 30a56b1), steps 3–5 the history (recording, History page, Member changes), step 6 QA (`qa/reports/2026-12-28-run.md`, rounds 58–60, no blocker/major/minor) and its fixes (H1 "Removed themselves/yourself" on Members, H2 the People search shows its whole hint, H4 word-by-word search in any order, English "turned down"; H3 decided: Newer needing a second press is correct). Open for the owner: turn-down reasons kept for good; the Greek wording (FirstAdmin, MadeAdmin, «από τη διαχείριση ({name})», «Αποχώρησε ως/στις», «Αποχωρήσατε στις»); "Removed themselves on {date}" in English (NOTES §13, BACKLOG).** The owner picked both items from BACKLOG
"Later" on 28 Dec. Everything not asked below is a technical default the owner can overrule.

Source: BACKLOG "Later": membership history (QA 8 Dec, B6 probes; owner's decision to leave it for later) and cleaning
up never-confirmed accounts (email notifications step 9, 10 Dec; kept in Later by the owner on 11 Dec).

## Owner's answers (28 Dec)
- **Q1 A:** an unconfirmed sign-up is removed after **14 days, with no reminder**.
- **Q2 C, with a change:** **both** a one-off clean-up in the migration at install (never-confirmed accounts older
  than 14 days that hold nothing, the same safety rules) **and** a regular check in code, **once a night**, not hourly
  (the hour: 02:00 Athens time, see Part A default 6).
- **Q3 A:** a person's history is seen by **that school's admins only**.
- **Q4 A:** **fill in what the app already kept**, marked "earlier changes weren't recorded one by one".
- **Q5 A:** **keep each turn-down with its own reason**.
- **Q6 C:** **both** the per-person History link on Members **and** a school-wide "Member changes" list (newest
  first, searchable by name, in pages), the list as its own step.

## One milestone, two parts, cleanup first
The two items share a theme (people's accounts and memberships over time) and one QA run, but they touch different
code and can ship apart. So it's **one milestone with two parts**, each part shippable on its own:

- **Part A, cleaning up never-confirmed accounts (steps 1–2), first.** It's small, touches only registration and one
  background job, and holds no product risk now the owner has chosen the days. Doing it first also means the history
  in Part B never has to think about an account that might disappear: an account that can be cleaned up has, by
  construction, no membership and so no history (see Part A default 3).
- **Part B, membership history (steps 3–5)**, then **QA and docs for both (step 6)**.

## Problem for a school
**History.** At Athens, Eleni removes Petros as a teacher in October; in December he asks to come back and she approves
him. Today the Members page shows him as an ordinary teacher again: his single Teacher row was re-opened, so the
removal note went and "who approved him the first time" was cleared. If Petros was turned down twice before he was
first accepted, only the latest reason is left. When a parent rings to ask "wasn't Maria a student here last year?",
or a new office assistant wonders why Yannis was removed in the spring, the office has nothing to look at. Members'
Removed list shows who is removed *now*, not what happened.

After Part B: Eleni opens Petros on the Members page and reads, newest first, "Approved as a teacher by Eleni, 3 Dec ·
Asked to join again as a teacher, 2 Dec · Removed as a teacher by Eleni, 14 Oct · Approved as a teacher by Nikos…".
On "Member changes" she sees everything that happened at Athens this week, newest first, and can search for a name.
Nikos at Patras sees nothing of it: Dimitra's history at Athens is Athens's, her history at Patras is Patras's.

**Cleanup.** Since 10 Dec a new account can't sign in until its email address is confirmed. A student who mistypes
their address at the front desk, or someone who signs up and never comes back, leaves an account that stays for good
and holds the address. The real owner can still take it back with Forgot password, but the table only grows, and a
mistyped stranger's address sits there indefinitely. After Part A, an account nobody confirmed is removed after 14
days; the person can simply register again.

## What's there today (read from the code)
- **Memberships:** one row per person, school and role (unique index). `JoinAsync` re-opens a Rejected or Removed row
  as Pending (clearing `DecidedAt`, and `DecidedById` after a removal); `ApproveAsync`, `RejectAsync`,
  `RemoveAsync` (`ClaimAsync`) and `MakeAdminAsync` change it by conditional update inside a transaction that also
  adds the notice; `OrganizationService` adds the first Admin row when the platform approves a school. Stored on the
  row: `RequestedAt`, `DecidedAt`, `DecidedById`, `LastRejectedAt` + `RejectionReason`, `RemovedAt` + `RemovedById`:
  the latest of each, never a list.
- **Members page** (`Components/Pages/Admin/Members.razor`): waiting requests (with "removed before" / "turned down
  before" notes), the people table, Turned down and Removed lists (latest state, capped counts).
- **Accounts:** `ApplicationUser` has no "created" date. Only `RegistrationService.RegisterAsync` creates accounts
  (plus the seeding). There's no account deletion and no email change anywhere. An unconfirmed account can't sign in,
  so it can't join a school, ask for one, get notices, make a calendar link or set email preferences: in practice it
  holds nothing but its Identity row. Accounts from before 10 Dec were all marked confirmed (`MarkAccountsConfirmed`),
  so every unconfirmed account was made on or after 10 Dec.
- **Links an unconfirmed account can have out there:** a confirmation link (24 h, `EmailConfirmationTokens`), and a
  reset or "choose a password" link (2 h, Identity's provider). All are built in one place,
  `AccountEmailSender.SendAsync`, after the page has answered.
- **What goes with a deleted user** (cascade, `SecretariArtDbContext`): memberships, notifications, outgoing emails,
  email preferences, calendar feed, availability, and Identity's own claims, logins, tokens and roles. **Restrict**
  (deleting would fail): an organisation they requested, being someone's `DecidedBy`/`RemovedBy`, charges, enrolments,
  check-ins, discounts, groups and course lists they teach.
- **Background jobs:** `BillingWorker` (hourly) and `EmailWorker` (every minute) are `BackgroundService`s with a
  `…:RunInBackground` switch (off in tests), a 10-second start-up wait and a `PeriodicTimer`; the work itself is a
  scoped service the tests call directly with `ManualClock`.

## Part A: cleaning up never-confirmed accounts

### Technical defaults (say if you disagree, otherwise no answer needed)
1. **What counts as "never confirmed":** `EmailConfirmed` is false, the account was created more than 14 days ago
   (Q1), **and no account link has been sent to it in the last 2 days** (longer than the 24-hour confirmation link and
   the 2-hour reset link). So an account is never deleted while any link to it could still work: someone pressing
   Confirm, or choosing a password from a reset link, at that moment always finds their account. Two new columns on
   the account: `CreatedAt` (set by `RegisterAsync` from `TimeProvider`) and `LastAccountLinkAt`.
2. **`AccountEmailSender` stamps `LastAccountLinkAt` before it makes a link** (confirmation, reset, "choose a
   password"), by conditional update on the account row. If the account is gone by then (cleaned up a moment
   earlier), the update touches nothing and no email is sent, so nobody gets a dead link. The cleanup deletes by
   conditional delete with the same conditions, so the two are decided by the database row, whichever comes first.
3. **Belt and braces: never delete an account that holds anything.** Besides being unconfirmed, the account must have
   no membership row (any status), no organisation it requested, no Identity role (the platform admin) and no
   charge, enrolment or check-in. None of these can exist for an account that never signed in, but if one ever does
   (a seeding mistake, a future feature), the account is skipped and counted in the log as "kept, holds data", never
   deleted. **A confirmed account is never deleted**, whatever else. The migration's one-off clean-up (default 8)
   uses exactly the same conditions, written once as SQL in the migration.
4. **What's deleted:** the account row; the database takes Identity's own rows (claims, logins, tokens, roles) and any
   notifications, queued emails, email preferences and calendar link with it (all cascade; normally none exist).
   Nothing else is touched. Anything waiting in the in-memory account email queue for that address finds no account
   and sends nothing (as today for an unknown address).
5. **Nothing tells whether an address has an account.** The cleanup runs in the background, not in any page. After a
   cleanup, Register for that address creates a new account and answers "Check your email", exactly as before. "Send
   the link again" for a cleaned-up address sends nothing, as for any unknown address, so the Check-your-email page and
   the confirmation email say, for everyone, "if you don't confirm within 14 days, the sign-up is removed and you can
   simply register again" (words in both languages; the same for every address, so it reveals nothing). No reminder
   email (Q1).
6. **When it runs: once a night, at 02:00 Athens time** (owner, Q2). A new `AccountCleanupWorker` works out the next
   02:00 in school time (`SchoolTime`, Europe/Athens) from `TimeProvider` and waits for it with
   `Task.Delay(…, clock)`, then calls a scoped `UnconfirmedAccountCleanup.RunAsync()`, which reads "now" from the same
   clock. **Why 02:00 and not 03:00:** Athens changes its clocks at 03:00 local time, so on the last Sunday of March
   03:00 never happens (the clock jumps to 04:00) and on the last Sunday of October it happens twice; 02:00 happens
   exactly once every night. It's also far from billing's 08:00 overdue run and from anyone at a front desk. If the
   app is down at 02:00, that night is skipped and the next night catches up (nothing is time-critical: an account
   kept one more day is harmless). Off in tests (`Accounts:CleanUpInBackground=false`); tests call `RunAsync` with
   `ManualClock`, and test the "next 02:00" sum across both clock changes. Deletes in batches of 100 so one run never
   holds locks for long. Settings: `Accounts:UnconfirmedDays` (14). Two app instances running it at once is harmless:
   each delete is conditional.
7. **Logging:** counts only ("Removed 3 never-confirmed accounts; kept 0 holding data"), never an address, name or id.
8. **The one-off clean-up at install** (owner, Q2): step 2's migration deletes, once, every never-confirmed account
   whose `CreatedAt` is more than 14 days before the migration runs, that has no link sent in the last 2 days and
   holds nothing (defaults 1 and 3, the same conditions in SQL). It works because step 1 (shipped earlier) already
   records `CreatedAt` and `LastAccountLinkAt`. **Accounts from before step 1 have no `CreatedAt`**: no creation date
   was ever kept, so the migration can't tell whether one is 15 days old or was made yesterday. Following the owner's
   "older than 14 days", step 1's migration gives them `CreatedAt` = the moment it runs; they then go 14 days later,
   in the nightly check, never at once. (They're at most a few weeks old, made by QA and testing only: there are no
   real users yet.) Confirmed accounts keep `CreatedAt` empty ("from before it was recorded"); nothing reads it for
   them. Read the migration before applying it (CLAUDE.md); a test runs its SQL on SQLite against accounts of every
   kind.
9. **Out of scope:** deleting confirmed accounts (a person asking to close their account is a separate item, with
   charges and history to think about), a platform admin page listing unconfirmed accounts, and cleaning up anything
   else (old notifications, old turned-down requests).

### Rules it touches
- **Never say whether an address has an account:** kept (default 5).
- **Account emails:** no new kind (no reminder, Q1); a sentence added to the confirmation email.
- **Cross-organisation privacy, billing, `ScheduleChecker`, notifications:** untouched (such an account has none).
- **The owner's rule on deleting data:** answered (Q2): both a migration that runs once and a nightly check in code.

## Part B: membership history

### What's recorded
One row per thing that happened to one role of one person at one school, added **in the same transaction as the
change itself**, after its claim succeeded. A decision that lost a race (two admins at once) records nothing, just as
it sends nothing.

| Event | Written by | Who (`ById`) | Extra |
|---|---|---|---|
| Asked to join | `JoinAsync`, new row | the person | |
| Asked to join again | `JoinAsync`, re-opened row (after turned down or removed) | the person | what it followed |
| Approved | `ApproveAsync` (also approving a turned-down request after all) | the admin | |
| Turned down | `RejectAsync` | the admin | the reason given, each time (Q5) |
| Removed | `RemoveAsync`, one per role claimed | the admin, or themselves | |
| Made admin | `MakeAdminAsync` | the admin | |
| First admin of the school | `OrganizationService` approve | none (shown as "when SecretariArt approved the school"; platform staff aren't named to schools) | |

Not recorded: enrolments, group or course changes, payments (other histories, other items), and nothing about
another school.

### Technical defaults (say if you disagree, otherwise no answer needed)
1. **A new table `MembershipEvent`**: `Id`, `OrganizationId`, `MembershipId` (cascade with its membership), `UserId`
   (the person), `Role`, `Kind` (string enum), `At` (UTC), `ById` (nullable, Restrict like `DecidedById`), `Reason`
   (turned down only, same length limit as `RejectionReason`), `FromBefore` (true for rows filled in from old data).
   Indexes on `OrganizationId + UserId + At` (a person's page) and `OrganizationId + At` (Member changes). Every query
   filters by `OrganizationId` from the route.
2. **Facts stored, words when shown**: "Removed as a teacher by Eleni Papadopoulou, 14 Oct 2026, 10:12" is worded on
   the page in its language from `Kind`, `Role`, `ById`'s name and `At` (school time). Keys in `AdminText` in both
   languages. Typed names via `NamedText`. Sorted by `At` then `Id` (stored values), never by worded text.
3. **The membership row stays the source of truth** for what someone can do now. History is only read for showing;
   no permission or rule reads it. Members keeps its current lists as they are.
4. **One helper adds events** (`MembershipHistory.Add(db, …)`), called by the five services, so a new kind of change
   can't forget its event. A test runs through every `MembershipEventKind` and checks it has words in both languages.
5. **The admin's name** is the account's current name (as on Members today), even if that admin has since left.
   "You" when it's the admin reading.
6. **Old data (Q4):** what's on the rows today becomes events marked `FromBefore`, with the pages saying "Earlier
   changes weren't recorded one by one; this is what was kept." From each row: Asked (`RequestedAt`), Approved
   (`DecidedAt` + `DecidedById`, for rows Active or Removed), Turned down (`LastRejectedAt`, `RejectionReason`,
   `DecidedById` if still Rejected), Removed (`RemovedAt`, `RemovedById`). Filled in by the migration that adds the
   table (runs once; it only adds rows, deletes nothing).
7. **Turned-down reasons are shown to the school's admins only** (Q3, Q5): they're one admin's words about a person.
   Each turn-down keeps its own reason (Q5).
8. **History is kept for good**, like the payment books; a limit could be a later item.
9. **Search on Member changes** matches the person's first or last name (contains, like the Books search), not the
   admin's, not the reason. 50 changes a page, newest first, with Newer / Older links that work without JavaScript
   (a plain GET with `page` and `q` in the query; the school still comes from the route only).
10. **Out of scope:** the person seeing their own history (Q3), exporting the history, editing or deleting events by
    hand, a platform-wide view, filtering Member changes by kind or date (search by name only, as asked).

### Rules it touches
- **Cross-organisation privacy:** each event carries `OrganizationId`; both pages read the school from the route. The
  person's page answers the ordinary "not found" for someone who has never had a membership row at that school, so an
  admin can't probe other schools' people by id. Dimitra's Patras events never appear at Athens, on either page, and
  a search for her name at Athens finds only Athens events.
- **Admin pages:** both under `/admin/{organizationId}/…`, `@inherits OrganizationPage`, `OrganizationAdmin` policy;
  teachers and students are refused.
- **Removal (B6) and its races:** `RemoveAsync` writes one event per role it claims, inside its transaction; the race
  tests (`RemovalRaces.cs`) check that two admins at once leave exactly one Removed event.
- **Notifications:** none new. History is read on a page; nobody is told an event was recorded.
- **Billing, `ScheduleChecker`:** untouched.
- **Languages:** every word in both `.resx`; both new pages join a Greek detector
  (`EveryPage_IsReadInGreek_BySomeDetector` fails until they do).

## Steps
Six steps. Each comes with its tests, then reviewer and security on the diff. S is about a day of developer work and
review, M two to three days.

**Part A**
1. **When accounts start, and when a link was last sent (S).** Columns `CreatedAt` and `LastAccountLinkAt` on the
   account; migration (existing unconfirmed accounts get `CreatedAt` = the moment it runs, default 8). `RegisterAsync`
   sets `CreatedAt`; `AccountEmailSender` stamps `LastAccountLinkAt` by conditional update before building any link,
   and sends nothing if the account has gone. Tests: a new account has `CreatedAt` from the clock; each link kind
   stamps it; a send for an account deleted meanwhile sends nothing; Register's answer and timing are unchanged.
2. **The cleanup: once at install, then nightly (M).** The migration's one-off clean-up (default 8),
   `UnconfirmedAccountCleanup` + `AccountCleanupWorker` at 02:00 Athens time (defaults 1–7), and the 14-day sentence
   on Check-your-email and in the confirmation email, both languages. Tests with `ManualClock`: an account past 14
   days is deleted (and Identity's rows with it); a confirmed one never is, however old; one 13 days old stays; one
   sent a link yesterday stays; one holding a membership (made by hand in the test) stays and is counted as kept; the
   platform admin stays; registering again after cleanup works and confirms; a confirm or reset pressed with a live
   link always succeeds; the next run time is 02:00 Athens across the March and October clock changes; the
   migration's SQL deletes the same accounts the code would, and nothing else; the log holds no address.

**Part B**
3. **Recording (M).** `MembershipEvent` table and the migration with the backfill (Part B default 6), the helper, and
   the event written by Join, Approve, Reject (with its reason), Remove, Make admin and the school's approval. Tests:
   each action writes exactly one event per role, with who and when; two turn-downs keep both reasons; a lost race
   writes none (approve vs reject, two removals, two make-admins); a re-join after removal keeps the old Removed
   event; backfilled rows match the old columns and are marked `FromBefore`; another school's events are never read.
4. **A person's history page (M).** `/admin/{organizationId}/members/{userId}/history`: the person's name and current
   roles here, then events newest first, worded in the page's language, with the "earlier changes weren't recorded
   one by one" note when any event is `FromBefore`. A "History" link beside each person on Members (people table,
   waiting, turned down, removed lists). Tests: bUnit for the wording of every kind in both languages; integration:
   an Athens admin gets "not found" for a Patras-only person and for a made-up id; a teacher (not admin) is refused;
   the Greek detector reads the page.
5. **Member changes, the school-wide list (S/M).** `/admin/{organizationId}/members/changes`: every event at the
   school, newest first, 50 a page (Newer / Older), a search box by the person's name, each row naming the person
   with a link to their history page; linked from Members (and from each history page back). Tests: order and paging
   (an event added between pages doesn't repeat or skip one, paging by `At` + `Id`); search finds by first or last
   name and in Greek letters; Patras events never appear at Athens, searched or not; a teacher is refused; works
   without JavaScript; the Greek detector reads the page.
6. **QA and docs (S).** QA rounds in Greek and English: leave an account unconfirmed, move the QA clock or lower
   `Accounts:UnconfirmedDays`, check it goes at 02:00 and that registering again works; remove, re-invite and approve
   Petros and read his history and Member changes; turn Katerina down twice and see both reasons; check Patras sees
   nothing of Athens. Then `docs/NOTES.md` (why a link stamp guards the cleanup, why 02:00, why history is a separate
   table rather than more columns), CLAUDE.md domain rules, the README, `qa/TESTER.md` and BACKLOG.

## Risks
- **Deleting the wrong account** is the one irreversible thing here. Guarded three ways: confirmed accounts are never
  touched; an account holding any data is skipped; and an account with a link sent in the last 2 days is skipped, so
  a confirm or reset in flight always wins. Each delete is a single conditional statement, so the conditions are
  checked at the moment of deleting, not when the list was read. The migration's SQL repeats the same conditions,
  and a test compares the two.
- **The install clean-up can't judge accounts from before step 1** (no creation date was kept). They get 14 days from
  step 1's install instead (Part A default 8), so nothing is deleted on a guess.
- **Someone confirms late** (after day 14): their link is long dead anyway (24 hours), and Check-your-email and the
  email told them; they register again in a minute and lose nothing, because the account held nothing.
- **The backfill is incomplete by nature:** a person removed, re-joined and removed again before today shows only the
  latest of each. Marked as such on both pages, not passed off as the full story.
- **Turned-down reasons accumulate** (Q5): an admin's words about a person are now kept each time, for good. Shown to
  that school's admins only, never logged, never emailed again.
- **History grows for good** (default 8); it's small (a few rows per person per year), and Member changes pages it.

## Questions for the owner
**Answered by the owner 28 Dec:** Q1 A (14 days, no reminder); Q2 both a one-off clean-up in the migration and a
nightly check in code (the owner's change: once a night, not hourly); Q3 A (admins only); Q4 A (fill in, marked);
Q5 A (each reason kept); Q6 C (both pages, Member changes as its own step). The options as they were put:

**Q1. How long does an unconfirmed sign-up wait before it's removed, and does it get a reminder first?**
- **A (recommended, chosen): 14 days, no reminder.**
- B: a reminder after 7 days, removal at 14.
- C: 30 days, no reminder.

**Q2. The removal of unconfirmed sign-ups: a regular check, or a one-off clean-up?**
- A (recommended): a regular check, every hour, in the app itself.
- B: a one-off clean-up when the update is installed (a migration), and nothing after.
- **C (chosen, with a change): both, the regular check running once a night instead of hourly.**

**Q3. Who can see a person's membership history at a school?**
- **A (recommended, chosen): that school's admins only.**
- B: the admins, and the person themselves.

**Q4. What about what happened before this update?**
- **A (recommended, chosen): fill in what the app already kept, marked "earlier changes weren't recorded one by one".**
- B: start empty from the day it's installed.

**Q5. Turned-down requests: keep the reason each time, or only the latest?**
- **A (recommended, chosen): keep each turn-down with its own reason.**
- B: record each turn-down, keep only the latest reason.

**Q6. Where does the office find the history?**
- A (recommended): a "History" link beside each person on Members.
- B: one school-wide list "Member changes".
- **C (chosen): both.**
