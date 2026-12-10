# Email notifications (9 Dec 2026, owner's answers in; done 11 Dec 2026)

**Status: done.** All ten steps are in, and the QA run's findings (E1–E4) are fixed and retested. The decisions taken
overnight for the owner to confirm are listed in `docs/BACKLOG.md` ("Decided / done").

The owner answered Q1–Q6 on 9 Dec, choosing A each time; see "Decisions" at the end. The steps below follow them.

Source: owner (4 Dec), BACKLOG "Next". Follows B6 (done, 7a62a17).

## Problem for a school
Everything the app tells people today goes under the bell, and the bell is only seen by someone who signs in. Eleni
moves Giorgos' Tuesday Acting I class at Athens Drama School to Thursday: Giorgos learns it when he turns up on
Tuesday to an empty room, unless the office phones him. Eleftheria's Year 1 bundle fee is overdue: the reminder sat
under her bell three days before it was due and she never saw it. Dimitra teaches at Athens and studies at Patras:
she would have to sign in every day to know whether either school changed something. So the office keeps phoning
and messaging people by hand, which is the front-office work the app was meant to take away.

Only two messages are emailed today (password reset, "you were removed"), and neither is really sent: they are saved
as `.eml` files in a folder.

After this milestone:
- Giorgos gets an email "Athens Drama School: your classes changed" with the new day and a link to his Schedule.
- Eleftheria gets the reminder before the due date and, if it's still unpaid, a notice the day after (Q6).
- Dimitra gets Athens emails and Patras emails separately; each names only its own school.
- Eleni's office address is the Reply-To on Athens emails, so "can I swap groups?" lands in her inbox (Q4).
- Nobody gets mail at an address they never proved is theirs (Q5).

## What's there today (read from the code)
- **Sending:** `IEmailSender.SendAsync(EmailMessage(To, Subject, Body))` (`Services/EmailSender.cs`). One
  implementation, `PickupDirectoryEmailSender`, writes a plain-text `.eml` to `Email:PickupDirectory` (default
  `App_Data/mail`, relative to the content root), From is hard-coded `SecretariArt <no-reply@secretariart.app>`, and
  `HeaderValue` strips control characters and Unicode line/paragraph separators from header lines. Registered as a
  singleton in `ServiceCollectionExtensions`.
- **Links:** `Email:PublicUrl`, required outside Development (`ValidateOnStart`, forced in `Program.cs` before
  migrating); only Development falls back to the request's address.
- **Who sends today:** `PasswordResetService` (inline, the person is waiting) and `MembershipService.RemoveAsync`
  (`EmailRemovedAsync`, after the commit; a failure is logged and undoes nothing, NOTES section 7). Both build
  links from `PublicUrl`.
- **Bell:** `INotificationService.Add(userIds, organizationId, text, url)` adds rows to the caller's unit of work, so a
  notification exists exactly when its change does. `Notification` has `UserId`, `OrganizationId`, `Text`, `Url`,
  `CreatedAt`, `ReadAt`: **no kind**, so today nothing can tell a payment reminder from a class change.
- **Every place that raises a notification:**

| Where | What | To whom |
|---|---|---|
| `ScheduleService.Notify` | a class added, moved, removed | the group's students and teacher |
| `TimetableDraftService` (use a draft) | "the timetable is ready / rebuilt / new classes", one per person | teachers and students affected |
| `CourseService` (teacher change) | "you now teach …" / "you no longer teach …" | new and old teacher |
| `CourseService.TakeOffTimetableAsync` | a course or group deleted, its classes off the timetable | its students and teacher |
| `BookingService.CancelUpcomingAsync` | a check-in cancelled (class moved/removed, unenrolled, moved group) | the student |
| `BillingService.SendRemindersAsync` (hourly, `BillingWorker`) | "€180 for … is due on …", once per charge (`ReminderSentAt`), `ReminderDays` before (default 3) | the student |
| `BillingService` record / delete payment | payment received / payment removed, owed again | the student |
| `BillingService.AddChargeAsync` | a new one-off charge (a former student's says when they left) | the student |
| `BillingService` waive | a charge waived | the student |
| `MembershipService.RemoveAsync` | removed (bell + email, `RemovalNotice`) | the person |
| `MembershipService` admin notices | "X made Y an admin", "X removed Y as …" | the other admins |
| `MembershipService.MakeAdminAsync` | "you're now an admin there" | the new admin |

- **Gaps found:** nothing tells a person their request to join was approved or turned down (`ApproveAsync` and
  `RejectAsync` add no notification, although Reject asks for a reason "so the person knows why"); nothing tells
  Sofia her organisation request was decided (`OrganizationService`); and there is no "overdue" notice: once the due
  date passes, nothing more is sent (Eleftheria).
- **Billing clock:** `BillingWorker` runs hourly (off in tests via `Billing:RunInBackground=false`), so a reminder can
  be made at 01:00 school time.
- **Accounts:** `EmailConfirmed` exists (Identity) but nothing uses it; seeded accounts are set confirmed. Register says
  "There's already an account with this email", kept on purpose until confirmation emails exist (NOTES section 7).
  My account can't change the email address.
- **Tests:** `CapturedEmails` replaces `IEmailSender` in `SecretariArtFactory`; `TestEmail` and
  `ThrowingEmailSender` for service tests. **QA:** `qa/start-qa-app.ps1` sets `Email__PickupDirectory` to
  `qa/reports/mail/`; the tester reads the newest `.eml` with the Read tool (rounds 25, 39–43).
- **Deployment:** `Dockerfile` keeps `/app/App_Data` (saved mail) and `/data/keys` (Data Protection keys) on volumes;
  `docker-compose.yml` sets `Email__PublicUrl`; README "Deploying" says real sending is "a matter of implementing
  `IEmailSender`". No mail packages referenced yet.
- **Rate limits:** member changes, generation and the account pages are limited; editing classes and recording
  payments (which notify many people) are not.

## Proposal

### Technical defaults I'm deciding (say if you disagree, otherwise no answer needed)
1. **Delivery: SMTP through MailKit**, one new `SmtpEmailSender`. SMTP works with every provider the school might
   choose (Postmark, Amazon SES, Brevo, SendGrid, or a Microsoft 365 / Google Workspace mailbox), so the choice of
   provider is a deployment setting and a monthly bill, not code. A provider's HTTP API would tie the code to one
   company for little gain at this size. Bounce handling (webhooks) is out of scope.
2. **Local development, tests and QA keep the `.eml` pickup folder.** `Email:Delivery` = `Pickup` or `Smtp`: the
   default `Pickup` applies only in Development; Production requires `Email:Delivery` set explicitly (checked at
   start, like `PublicUrl`), so a deployment never ends up saving mail to a folder by accident, while
   `docker-compose.yml` still works without Mailpit by setting `Pickup`. With `Smtp`, `Email:Smtp:Host` and
   `Email:From` are required, and outside Development `Email:Smtp:Security` must be `StartTls` or `SslOnConnect`
   (no unencrypted SMTP carrying passwords and personal data). The pickup sender also writes an `.html` beside each `.eml` so QA and the owner can open it in a
   browser. `docker-compose.yml` gains an optional Mailpit service (profile `mail`) for trying real SMTP locally.
3. **Secrets:** `Email:Smtp:UserName` / `:Password` only from environment variables or user-secrets, never in
   `appsettings*.json`; never logged. Sending-domain set-up (SPF, DKIM, DMARC) is a deployment step for the README.
4. **An outbox, not inline sending.** A new `OutgoingEmail` row is written **in the same save** as the bell
   notification (so an email exists exactly when its change does, which is stronger than "send after commit"). A new
   `EmailWorker` (background service, every minute, `Email:RunInBackground=false` in tests, with `SendDueAsync`
   callable directly) claims due rows with a conditional update (two app instances never send one twice, same
   technique as `RemovalRaces`), sends, and on failure retries with back-off (1 min, 5 min, 30 min, 2 h, 6 h), then
   marks the row failed and logs it (no address in the log). The save is never undone by a send. Bodies are cleared
   30 days after sending (they hold personal data); the row keeps who, what kind, when.
   **Exception:** account emails carrying a one-use link (password reset, email confirmation, "you already have an
   account") never go through the outbox (a live link must not sit in a table). From step 9 they leave after the
   response through an in-memory queue (see step 9).
5. **One email = one school.** Grouping never mixes organisations; the school's name leads the subject; Reply-To
   (Q4) is that school's. For Dimitra, Athens and Patras never share an email.
6. **Plain text and HTML in one message** (multipart). HTML from one Razor component, `EmailLayout`, rendered with
   Blazor's `HtmlRenderer` (encodes everything a school or person typed); no images or logos (the app has no uploads),
   no tracking pixels, no external CSS. The plain text is the same wording. English only; wording comes from the bell
   texts (milestone 8), so a later Greek version has one place to translate.
7. **Wording:** the email body is the bell text plus a button/link to the same page (`PublicUrl` + `Url`) and a footer
   ("You get this because you're a student at Athens Drama School · Email settings · Turn off these emails"). The
   subject is short per kind ("Athens Drama School: your classes changed").
8. **Preferences are per person, across schools** (one list on My account), by kind. Simpler for Dimitra than per
   school, and what she decides is about her inbox, not about a school.
9. **Quiet hours:** payment emails made at night wait until 08:00 school time (`SchoolTime`); class changes go at once
   (a 09:00 class moved at 07:30 matters).
10. **Flood guard:** at most 20 notification emails a person a day per school; beyond that, one "and more changes
    are under your bell" email. Editing classes isn't rate-limited, so this stops a mistake or a stolen admin session
    from flooding a school's families.
11. **Only confirmed addresses get notification emails** (with Q5 A, that's everyone).

## Scope
- Real delivery (SMTP), outbox and worker, the HTML/plain layout, a kind on every notification, emails for the
  kinds chosen in Q1, grouping (Q2), preferences and an unsubscribe link (Q3), the school's sender name and office
  address (Q4), email confirmation (Q5), an overdue notice (Q6), and the two missing notices (join request decided,
  organisation request decided) as bell + email.
- **Out of scope:** changing your email address (My account doesn't allow it today); bounce and complaint webhooks;
  SMS or push; marketing or newsletters from the school; logos and colour themes per school; Greek (later item);
  emails to parents as separate people (a student's account has one address); an admin page listing failed emails
  (the log has them; a later item if needed); calendar invites (iCal is a later item).

## Rules it touches
- **Cross-organisation privacy:** one email per school; an email names only its own school; Reply-To only on that
  school's emails; grouping (Q2) is per person **and** school. Dimitra removed at Athens still gets nothing that
  mentions Patras (B6 probe, now by real email). B7 stays silent: there's no notice to either school of a clash.
- **Billing:** emails don't change any amount. Reminder and overdue state stay on the charge (`ReminderSentAt`, new
  `OverdueNoticeSentAt`), so `BillingWorker` stays idempotent and a re-run sends nothing twice. Money in memory, as
  always.
- **ScheduleChecker:** untouched. Session changes already notify; they now carry a kind so they can be emailed.
- **Notifications:** `INotificationService.Add` gains a `NotificationKind`; every call site above passes one. The bell
  is unchanged for the person; the email is queued by the same call, after checking the kind and the person's
  preferences. "Send after commit; a failed send is logged and never undoes the save" becomes "queued in the save,
  sent after it, retried, never undoes the save" (NOTES and CLAUDE.md updated).
- **Security:** header lines still cleaned in every sender (MailKit encodes headers, but display names carry a
  school's typed name: cleaned before); HTML encoded by Razor; links only from `PublicUrl`; unsubscribe and confirm
  links are signed with Data Protection (purpose-bound, keys already persisted to `/data/keys`); the one-click
  unsubscribe POST (`List-Unsubscribe-Post`, RFC 8058) comes from mail providers without an antiforgery token, so that
  one endpoint is anonymous, antiforgery off, and trusts only the signed token; no addresses or bodies in logs.
- **Rate limits:** the new anonymous pages (unsubscribe, confirm, resend confirmation) get policies in
  `RateLimiting.cs` (resend shares `AccountRecovery`, per IP); the per-person daily email cap above.
- **Authorization:** the fallback policy still covers everything; unsubscribe and confirm are the only new
  `[AllowAnonymous]` routes, each acting only on what its signed token names.

## Steps
Each step: service tests on SQLite, integration or component tests where a page changes; reviewer + security on the
diff.

1. **Real delivery.** (Done 9 Dec, daace9a; explicit `Email:Delivery` outside Development, encrypted SMTP only, Forgot password answers the same on a failed send.) MailKit package; `EmailMessage` grows optional `HtmlBody`, `FromName`, `ReplyTo`, extra headers;
   `SmtpEmailSender`; `Email:Delivery`, `Email:From`, `Email:Smtp:*` settings with start-up validation outside
   Development; pickup writes multipart `.eml` plus `.html`. Password reset and the removal email now go through
   whichever sender is configured. Tests: the MIME message built from an `EmailMessage` (no network: headers cleaned,
   both parts present, a school name with a line break can't add a header); settings validation refuses a missing
   host, a Production start without an explicit `Email:Delivery`, and `Smtp:Security` other than `StartTls` or
   `SslOnConnect` outside Development. Docs: README settings table; `docker-compose.yml` sets `Email__Delivery`
   explicitly (Pickup, so it runs without Mailpit) with Mailpit as an optional profile.
2. **Outbox and worker.** (Done 10 Dec; one-row claims with a 15-minute lease; address, subject and text cleared after 30 days (owner); the removal email queued in the removal's transaction.) `OutgoingEmail` table (migration), `EmailWorker`, claim/retry/back-off/fail, body clearing.
   `RemovalNotice` moves to the outbox (queued in the removal's transaction). Tests with `FakeTimeProvider`: queued in
   the same save (a rolled-back removal queues nothing), retried after a throwing sender, failed after the last try,
   two workers claiming at once send once, a send failure never touches the removal.
3. **The email layout.** (Done 10 Dec; `EmailContent` + `EmailLayout.razor` via `EmailRenderer`, Greek kept readable; removal and reset emails moved onto it.) `EmailLayout.razor` (HTML) and its plain-text twin, rendered with `HtmlRenderer`; subject,
   button, footer (why you got it; the preferences link comes in step 5). Tests: a school called
   `<b>Athens</b>` comes out encoded; links start with `PublicUrl`; text and HTML say the same.
   **Owner's decisions (10 Dec):** the full address is written out under every button, including the long password
   reset link (so it can be copied when the button doesn't work); a two-line footer: "You get this email because…" /
   "Sent by SecretariArt for <school>."; the look as built: grey page, white card, site-blue button, a dark-mode
   version, no logo.
4. **A kind on every notification, and emails for them** (Q1). (Done 10 Dec; NotificationEmails decides; owner: NotifyingChanges rate limit now, cancelled check-ins grouped per action, unconfirmed addresses emailed until step 9.) `NotificationKind` (stored as text; old rows get
   `General`), `INotificationService.Add(…, kind, …)`, every call site in the table passes its kind, and `Add` queues
   the email for the kinds Q1 chose. Tests per call site: Giorgos gets one email when his class moves; Petros gets
   "you now teach"; the other-admins notices stay bell-only (if Q1 A); Dimitra's emails name only one school each.
5. **Email settings and unsubscribe** (Q3). (Done 11 Dec; one box per kind, "Groups you teach" only for teachers; waived charge optional, removed payment always sent; links never expire.) `EmailPreference` (user, kind, off); an "Emails" section on My account
   (boxes for what can be turned off, the rest listed as "always sent"); signed unsubscribe link in each optional
   email's footer, a confirm page, and the one-click `List-Unsubscribe` headers. Tests: turned-off kinds queue
   nothing but the bell still appears; a tampered or other-purpose token is refused; `AssertErrorsLinked` on the form.
6. **Grouping, quiet hours and the cap** (Q2). (Done 11 Dec; class, teaching and check-in emails grouped; removal and make-admin emails never capped and not counted, decided overnight, to confirm.) Class-change emails wait a few minutes and are merged per person and
   school ("3 changes to your classes at Athens Drama School"); payment emails made at night wait until 08:00; the
   daily cap. Tests with the clock: Eleni's three edits in a row make one email for Giorgos; an Athens and a Patras
   change for Dimitra make two.
7. **The missing notices.** (Done 11 Dec; decisions claimed and rate-limited, turned-down emails under the daily cap; overdue once from 08:00, backfilled on deployment.) Join request approved / turned down (with the admin's reason), organisation request
   approved / turned down (Sofia), each bell + email; the overdue notice (Q6) in `BillingWorker`
   (`OverdueNoticeSentAt`, migration). Tests: Eleftheria gets one overdue notice and no second on the next run; a
   charge paid or waived before the day gets none; Katerina approved at Athens is told.
8. **The school as sender** (Done 11 Dec; Settings page for the office email; changes announced to the other admins and the old address, no Reply-To, 3 a day; misleading names flagged, invisible characters refused.) (Q4). From name "Athens Drama School via SecretariArt"; an optional office email on the
   organisation (admin settings page, validated, migration); Reply-To on that school's emails; without it, the footer
   says replies aren't read and to contact the office. Tests: Reply-To only on that school's emails; a crafted post
   for another school's settings refused.
   **A school's name can mislead even when encoded** (security check, step 3): a school registered as "SecretariArt
   Security Team - verify at secretariart-login.com" could email its members something that looks like it comes from
   the platform. So: keep the footer's "Sent by SecretariArt for {School}", which marks the school clearly as a
   customer of the platform, not the platform itself; consider refusing, or at least flagging, web and email
   addresses in organisation names on the platform admin's approval page (to decide in this step); and never put an
   unchecked school name in From or Reply-To. The display name is cleaned as a header value, and the Reply-To address
   is only the office email an admin entered and the app validated, never anything taken from the name.
9. **Email confirmation** (Done 11 Dec; confirm button needs the password, a reset confirms, account emails via the in-memory queue, one per kind per address every 5 minutes.) (Q5). Identity `RequireConfirmedAccount`; Register always answers "We've sent a link to …"
   (a taken address gets a "you already have an account: sign in or reset your password" email instead); confirm page
   (signed, one use); "send the link again" (rate-limited); sign-in for an unconfirmed account says so and offers the
   link. Existing accounts are set confirmed by the migration (there are no real users yet; demo and QA accounts are
   seeded confirmed). NOTES section 7: the "already an account" message goes. Integration tests drive the real forms.
   **Timing must not tell (security check, step 1):** once Register and Forgot password answer the same either way,
   the password reset email and the "you already have an account" email (and the confirmation email, so both paths
   match) are sent after the response, from an in-memory queue: a `Channel` read by a hosted service. Never the
   database outbox (a live one-use link must not sit in a table) and never `Task.Run` fire-and-forget (unobserved,
   lost at shutdown, no scope). Sending inline would make a taken address answer slower or faster than a new one, and
   the response time would reveal which addresses have accounts, undoing this step's privacy gain. A lost message
   on restart is acceptable: the person asks for the link again. Tests: the page answers before the sender runs
   (a deliberately slow sender), and the queue sends the message afterwards.
10. **QA run and docs.** (Done 11 Dec; QA run `qa/reports/2026-12-11-run.md`, rounds 44–48: E1 a Reject on a request
    already handled gave a bare 400, now "already handled"; E2 organisation request emails end "Sent by SecretariArt.";
    E3 the "Email settings" link is `/account/emails`, which survives sign-in; E4 a dangling `aria-describedby`; all
    four fixed in the Email retest.) QA probes below; README (deploying with SMTP, the domain set-up), NOTES (outbox, why SMTP,
    privacy of one-school emails), CLAUDE.md (call `Add` with a kind; the outbox rule replaces "send after commit"),
    TESTER rounds, BACKLOG.

## QA probes this makes possible
- **A class moves:** as Eleni, move Acting I A from Tuesday to Thursday: one `.eml` per student of the group and its
  teacher in `qa/reports/mail/`, subject naming Athens, the link opening My schedule; three edits in a row make one
  email per person (Q2); the `.html` twin looks right at 390 px wide.
- **Dimitra across schools:** a change at Athens and one at Patras: two emails, each naming one school, each with its
  own Reply-To (Q4).
- **Payments:** a one-off charge for Giorgos: one email; record a payment: a receipt email (if Q1 A); a fee due
  within the reminder days: one reminder, none on the next run; the overdue notice (Q6) needs the clock, so service
  tests cover it and QA checks the wording in a seeded case.
- **Turning things off:** Giorgos turns off class emails on My account: the next move makes a bell but no email;
  the unsubscribe link from an email works signed out; a changed token is refused; payment reminders can't be turned
  off (if Q3 A).
- **Registration:** a new address gets a confirmation link, signing in before confirming says so; an existing
  address gets "you already have an account" and the page reads the same either way; the link works once.
- **Failures:** QA app with a pickup folder made read-only (or Smtp pointed at a closed port): the change still saves,
  the log shows the retries, and the email goes once the folder is writable again.
- **Header and HTML injection:** a school named with a line break and `<script>`: subject on one line, HTML encoded.

## Questions for the owner
Six product calls; everything else above I've decided as a technical default.

**Q1. Which notifications should also go by email?** (Today everything goes only under the bell, which you see when
you sign in.)
- **A (recommended): everything addressed to you about your own classes, payments and place at the school.** Giorgos
  gets an email when his class moves, when a check-in is cancelled, for a reminder, a new charge, a payment received
  (a receipt) and a waived charge; Petros when he's given or taken off a group; Katerina when her request is approved.
  Only notices about *other* people stay bell-only (Eleni is told "Nikos made Maria an admin" on the bell only).
  Why: the bell is the full record, the inbox is where people actually look, and the office stops phoning.
- B: only the urgent few: class changes, payment reminders and overdue, and being removed. Fewer emails, but
  receipts and "you're approved" still need a phone call or go unseen.
- C: everything, including the admin-to-admin notices. Admins are in the app every day anyway; more mail for little.

**Q2. One email per change, or grouped?** (Example: Eleni moves Acting I A's Tuesday class, then its Thursday class,
then changes its room, within five minutes.)
- **A (recommended): at once, but class changes made within ~10 minutes are grouped into one email per person and
  school.** Giorgos gets one "3 changes to your classes at Athens Drama School" email. Payments and approvals go one
  by one. Why: timely enough for a class moved for tomorrow, without three emails for one edit session.
- B: one email per change, at once. Simplest; Giorgos gets three emails in five minutes.
- C: a daily summary (one email a day at, say, 18:00), except password, confirmation and removal. Quietest, but a
  class moved at 08:00 for 10:00 is told too late.

**Q3. What can people turn off?** (Every email is a service message about their own school, not marketing; the bell
keeps everything whatever they choose.)
- **A (recommended): they can turn off class emails and receipts, but not payment reminders, overdue notices, new
  charges, or account and membership emails.** Eleftheria can't switch off the overdue notice for her fee. Why: fees
  are the school's main reason to want email, and a reminder that can be switched off is one the office has to make
  by phone again.
- B: they can turn off every kind except account emails (password reset, confirmation). Most respectful of the
  inbox; the school can't count on reminders arriving.
- C: no choices at all. Simplest; people who find it too much mark it as spam, which hurts delivery for every school.

**Q4. Who do the emails come from, and where do replies go?**
- **A (recommended): from "Athens Drama School via SecretariArt" at one SecretariArt address, with Reply-To set to an
  office email the school's admin can enter.** Giorgos replies "can I move to group B?" and it lands in Eleni's
  office inbox. A school without an office email gets "replies aren't read: contact the office". Why: families see
  their school's name and can reply, with no mail set-up for the school.
- B: from "SecretariArt", replies never read. Nothing for schools to set, but families reply into a void.
- C: from the school's own address (office@athensdrama.gr). Most natural, but each school must set up its domain
  for sending (SPF/DKIM), which small schools can't do; otherwise mail lands in spam.

**Q5. Should people confirm their email address?**
- **A (recommended): yes, before they can sign in.** Register always says "We've sent you a link", whether or not the
  address is taken (an existing address gets a "you already have an account" email instead), which closes the "There's
  already an account" leak kept in NOTES. Why: Giorgos' fees and timetable must not go to a stranger because of a typo
  in his address, and the app stops telling anyone which addresses have accounts.
- B: they can sign in at once, but get no emails and can't join a school until they confirm. Smoother at a busy
  front desk; Register keeps saying "There's already an account".
- C: no confirmation; emails go to whatever was typed. Least friction, the typo risk stays.

**Q6. What happens when a fee goes overdue?** (Today the only notice is the reminder a few days before the due date;
after it passes, nothing more is sent. Eleftheria's Year 1 bundle fee is overdue.)
- **A (recommended): one overdue email the morning after the due date, then nothing more; the office follows up.**
  "Athens Drama School: €180 for the Year 1 bundle was due on … and is still unpaid." Why: one firm nudge catches the
  forgetful; repeated automatic chasing feels harsh coming from a school, and the office knows who has a reason.
- B: weekly until paid, at most four times. Collects more, but can sour relations with a family that already spoke
  to the office.
- C: no overdue notice; the office follows up from the Books' Overdue list as today.

## Decisions (owner, 9 Dec 2026)
- **Q1 → A.** Everything addressed to a person about their own classes, payments and place at the school also goes
  by email (class changes, cancelled check-ins, reminders, new charges, receipts, waived charges, teacher changes,
  join and organisation requests decided, removal, made admin). Notices about other people (admin to admin) stay
  bell-only. (Not chosen: only the urgent few; everything including admin notices.)
- **Q2 → A.** Sent at once; class changes made within about 10 minutes are grouped into one email per person and
  school. Payments and approvals go one by one. (Not chosen: one email per change; a daily summary.)
- **Q3 → A.** Class emails and receipts can be turned off. Payment reminders, overdue notices, new charges and
  account and membership emails can't. The bell keeps everything either way. (Not chosen: everything but account
  emails can be turned off; no choices.)
- **Q4 → A.** From "<School> via SecretariArt" at one SecretariArt address; Reply-To is an optional office email the
  school's admin enters; without one, the footer says replies aren't read. (Not chosen: from SecretariArt with no
  reply; from the school's own domain.)
- **Q5 → A.** The email address is confirmed before signing in; Register answers the same whether or not the address
  is taken (a taken one gets a "you already have an account" email). (Not chosen: sign in at once but no emails or
  joining until confirmed; no confirmation.)
- **Q6 → A.** One overdue email the morning after the due date, then nothing more; the office follows up. (Not chosen:
  weekly until paid; no overdue notice.)
