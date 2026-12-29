# SecretariArt

A multi-tenant "front office" web app for schools of the arts (drama schools, conservatoires, dance studios, ateliers,
rehearsal spaces): admins manage rules, classrooms, courses, enrolments, schedules and payment books; teachers post
availability and see their schedule; students see their schedule (with cross-organisation conflict warnings) and payment
deadlines, each in English or Greek. ASP.NET Core 10 with Blazor (static server rendering plus small Interactive Server and WebAssembly islands;
it was MVC until milestone 7), EF Core 10 (SQL Server LocalDB), ASP.NET Core Identity, Bootstrap 5.

## Layout
- `src/SecretariArt/`: Authorization, Components (App, Routes, Layout, Pages, Pages/Admin, Shared), Data (DbContext,
  DbInitializer, Migrations), Extensions (registrations, endpoints), Models, Resources (`.resx`), Services, ViewModels, wwwroot
- `src/SecretariArt.Client/`: WebAssembly islands by feature, their words (`Resources/`), island parameter types and
  plain code both sides share (`Text/`, `Forms/FieldError`); no server types (the server references it, not the reverse)
- `tests/SecretariArt.Tests/`: service tests on in-memory SQLite (`Services/`; `Client/` for the Rules summary and
  price units), bUnit component tests (`Components/`, islands via `WebAssemblyIslandTest`) and `WebApplicationFactory`
  integration tests that drive the real forms (`Integration/`, shared `SecretariArtFactory`; `RegisterNewUserAsync`
  confirms through the real page, `AccountEmailsSentAsync` waits for the account email queue)
- `.github/workflows/ci.yml`: build + test, and build the Docker image, on every push to `main`
- `docs/`: NOTES.md (design decisions), BLAZOR-NOTES.md (milestone 7, step by step), BACKLOG.md, README screenshots;
  `Dockerfile` + `docker-compose.yml` at the root

## Commands (from the repo root)
- Run: `dotnet run --project src/SecretariArt` (http://localhost:5100) or F5 in VS Code. Start-up migrates the database and
  seeds the platform admin, plus demo data in Development (`SeedDemoData`).
- Test: `dotnet test`
- Migrations (from `src/SecretariArt/`): `dotnet ef migrations add <Name> -o Data/Migrations`. `dotnet-ef` is a local tool.
- If F5 is running, `bin/` is locked: build/test with `-o <tmp>`.
- Manual QA agent: `qa/README.md` (separate app on :5200 with database `SecretariArt_QA`, Playwright tester session).

## Domain rules
- One account per person; what they can do comes from `Membership` (user + organisation + role + status). Roles are
  Admin / Teacher / Student; a person can hold different roles in different organisations (or several in one).
- Sign-in needs a confirmed email (`RequireConfirmedEmail`; `RegistrationService`, links from `EmailConfirmationTokens`,
  24 h, tied to the security stamp). Register always answers "Check your email" (a taken address gets an email
  instead, never an error); the confirm page acts only on its button, with the account's password; a password reset
  confirms too. Account emails with a one-use link (reset, confirmation, already-registered) go after the response via
  `AccountEmailQueue` (in memory, one per kind per address per 5 min), never the outbox. Notification emails go only
  to confirmed addresses. Never say whether an address has an account, in words or in time taken (except the lockout).
- Account times (for the never-confirmed clean-up, `docs/plans/2026-12-28-membership-history-and-cleanup.md`):
  `ApplicationUser.CreatedAt` is set on insert (Register, seeds; null = confirmed before it was kept);
  `AccountEmailSender` stamps `LastAccountLinkAt` by conditional `ExecuteUpdate` *before* making any link, and sends
  nothing if no row was stamped (account gone). Both are write-only after insert (`SetAfterSaveBehavior(Ignore)`): a
  tracked save or `UpdateAsync` silently drops changes to them, so change them only with `ExecuteUpdate`, tests included.
- Never-confirmed clean-up (`Services/UnconfirmedAccountCleanup.cs`, settings `Accounts:UnconfirmedDays` 14): one
  conditional `ExecuteDelete` per batch of 100 removes an account only if unconfirmed, `CreatedAt < cutoff` (never
  `IS NULL OR`), no link in the last 2 days, and it holds nothing (`HoldsNothing`: NOT EXISTS on every restricting
  foreign key; add any new one there, and in migration `AccountCleanupAtInstall`'s SQL if its table existed then).
  Never a confirmed account.
  Logs counts only. Every Check-your-email page and the confirmation email say the days, the same for every address.
- New organisations: requested by any user → approved by a platform admin (Identity role `PlatformAdmin`) → requester becomes Admin.
  Names with invisible characters are refused; names that could pass for a site or SecretariArt are flagged on the
  approval page (`OrganizationNameCheck`), never refused.
- Joining: invite code / link (`/join/{code}`) → pending membership → an admin of that organisation approves.
  Leaving: `MembershipService.RemoveAsync` marks the row Removed (never delete a membership); joining again re-opens it
  as Pending (a conditional claim, like a decision).
  The person gets one bell + one email (`RemovalNotice`).
  A removed teacher comes off groups (classes stay, no teacher), course lists and availability there.
  When the removal ends the person's last live Teacher/Student role anywhere, their `CalendarFeed` is deleted in the
  same transaction (its row locked first, before `LockAdminsAsync`); coming back starts with no link.
  One transaction that claims the rows (Active → Removed, conditional update); race tests use `RemovalRaces.cs`.
  Admins: any admin can remove another or themselves, never the last. With Admin ticked, `LockAdminsAsync` (a no-op
  update on the school's admin rows, kept small by the index on OrganizationId + Role + Status) runs first in the
  transaction, then the checks, and the claim itself requires another admin. "An admin" is always `Admins(org)`.
  Make admin: `MakeAdminAsync` (an approved teacher or student only; Active at once, re-uses an old Admin row; the
  other admins get a bell). Who decided goes in `DecidedById` beside `DecidedAt` (approve, turn down, make admin).
  Deciding a join or organisation request claims it by conditional update on the status as loaded, and tells the
  person (bell + email, `Join…`/`Organization…` kinds) in the same transaction; the loser of a race gets "already handled".
- Membership history (`MembershipEvent`: facts, `OrganizationId`, `FromBefore` = filled in from old rows; NOTES §13)
  is for showing only: what someone can do is always the `Membership` row's. Write events only with
  `MembershipHistory.Add`, after the change's claim succeeded, in its transaction (a lost race records nothing). Every
  change to a membership writes one (one per role). Pages filter by the route's `OrganizationId`: a person's
  History (`Admin/MemberHistory.razor`, `IMembershipHistoryService.GetPersonAsync`: no membership row here = null,
  read nothing more, `NotFound()`, the same 404 as a made-up id); word an event only with `Shared/MembershipEventLine`
  (FirstAdmin names nobody from the platform). History's turn-down reasons are for that school's admins only, shown
  as plain text: never in an island or a log, never emailed again. Member changes (`Admin/MemberChanges.razor`,
  `GetChangesAsync`): 50 a page, cursor `?older=`/`?newer=` `{ticks}-{id}` (`ChangesCursor.Parse`: bad = the top);
  `?q=` first/last name only (`Search`: 100 chars, spaces collapsed), word by word in any order (each word in the
  first or last name, so "Last First" works), matched with `TextMatch` in memory over this school's memberships, then
  `EF.Parameter(ids).Contains`. Members words a self-removal "Removed themselves" (`RemovedById == UserId`; "yourself" on your own row), as History does.
- Claims: change a row with `ExecuteUpdate` only while it's still as read (one decision, one notice); then
  `db.AsStored(tracked, e => …)` (`Data/StoredUpdates.cs`) updates a tracked copy without re-saving it, so later changes still save.
- Everything requires sign-in (fallback policy; token-only exceptions: email turn-off links, the calendar feed). Organisation admin pages use the `OrganizationAdmin` policy, which reads
  `{organizationId}` from the route: every admin route must contain it. Pages and endpoints read the organisation from
  the route only; the policy refuses a request whose form or query names another organisation.
- Any organisation-owned data must carry `OrganizationId`, and queries must filter by it.
- Admin pages live in `Components/Pages/Admin/` (addresses `/admin/{OrganizationId}/...`): `@inherits OrganizationPage`
  (loads the organisation, then calls `LoadAsync`), the folder's `_Imports.razor` adds the policy and `AdminLayout`
  (sidebar, organisation switcher), and `<AdminHeading Title Intro>` sets the heading. Sections are `AdminSections`
  (`Components/Layout/AdminSections.cs`). A student takes a course in one group (unique index).
- The timetable is weekly (`ClassSession`: group, room, day, start–end, every week of the term). All clash rules live in
  `ScheduleChecker` (problems refuse, warnings save with a note); enrolment and group-teacher changes use
  `TimetableClashes`. Session changes notify the group's teacher and students (bell + email). A personal clash is
  `PersonalClash` (facts), worded when shown with `Words(culture)`.
- Payments: a course is paid monthly (billed automatically) or per class attended (students check in to dated classes,
  `BookingService`; places are per class, enrolment isn't capped). `BillingService.EnsureChargesAsync` makes what's due
  (idempotent via `Charge.Key`) when pages open and hourly in `BillingWorker` (`Billing:RunInBackground=false` in tests).
  Charges keep their amounts; only current students' unpaid fees this month follow price or discount changes. A removed
  student's attended classes are billed at removal (`BillAttendedAsync`, `PR:` keys). A named discount
  applies to a fee at most once (`PaymentSetupService.GiveDiscountAsync`). Overdue: `SendOverdueNoticesAsync` (hourly
  from 08:00 school time) sends one notice per unpaid, unwaived charge due in the last `OverdueCatchUpDays` (7), former
  students too, claimed via `Charge.OverdueNoticeSentAt`; a charge added or moved into the past is stamped (no notice). Times and dates are the
  school's (`SchoolTime`, Europe/Athens). SQLite can't sum or compare decimals: do money maths in memory.
  Automatic charges store facts (`ItemName` = the name as billed, month, classes; `Description` empty) and are worded
  when shown by `charge.Describe(culture?)`: never show `Description` directly (only one-off charges' typed text).
  `DiscountNote` stores percentages invariantly ("12.5%"); show it with `charge.DiscountText(culture)`.
  Sort by stored values (ordinal), never by worded text.
- Timetable generation: `TimetableGenerator` (pure, CP-SAT over one week axis in minutes) plans from a `ScheduleContext`;
  hard constraints = ScheduleChecker's problems, soft ones = its warnings. `TimetableDraftService` stores one draft per
  organisation and re-checks it with ScheduleChecker before using it. Check-ins keep their `CourseId` and outlive their
  class: removing or moving classes cancels upcoming check-ins via `BookingService.CancelUpcomingAsync` (call it
  wherever classes go away).
- Calendar export (`docs/plans/2026-12-15-calendar-export.md`): `Services/Calendar/` (`ICalWriter`, our own RFC 5545
  writer: escaping, 75-octet folding, CRLF, Europe/Athens `VTIMEZONE`; Ical.Net only in tests, to read it back).
  `CalendarService.BuildAsync` = one calendar per person, every live membership and role (from `GetPersonalAsync`;
  taught and attended = once, as teaching); weekly classes are one `RRULE` series (term, or 26 weeks ahead all-year),
  from the first meeting (on or after term start and 4 weeks back) that starts after the class's last change (the
  moment, not the day); per-class students get only their live check-ins, minus any that started before that change.
  UIDs `class-{id}@secretariart` / `checkin-{id}@secretariart` never change (fixed suffix, not the site's address).
  `SEQUENCE` (seconds since 2020, 32-bit) / `LAST-MODIFIED` must rise whenever an event's dates change (class, rules,
  window sliding); renaming a room, group, course or school doesn't raise them (no `UpdatedAt` there; known).
  Words in the person's saved language, else English (never the request's); no person's name or address in a file.
  `HasEventsAsync` follows the same rules (My schedule's card shows only then). Download: signed-in
  `GET /schedule/calendar.ics` (`MyScheduleEndpoints`, `no-store`). Subscription link (step 2): `CalendarFeed` (one per
  person, key `UserId`, no `OrganizationId`; token = 32 random bytes base64url, stored as-is so the link can be shown
  again; column `Latin1_General_BIN2` on SQL Server + a fixed-time compare in `CalendarFeedService.OwnerAsync`: case
  counts; not token-shaped = no look-up). Anonymous `GET/HEAD /calendar/{token}.ics` (`CalendarFeedEndpoints`):
  `private, max-age=900`, `X-Robots-Tag: noindex`, `Referrer-Policy: no-referrer` (`SecurityHeaders` only `TryAdd`s
  its own), `Content-Disposition: inline` named `CalendarService.FileName` (never the token); made-up, replaced and
  turned-off tokens, and any other `/calendar/...` address (any method; not counted as unknown, only the flood guard), get the same ordinary
  404 anonymously, never a sign-in redirect carrying the token. Make/new and turn off post to endpoints
  (antiforgery, `CalendarLink`), not page forms. Never log a `/calendar/` path (`RateLimitPolicies.LoggablePath`);
  never email or notify the link; My schedule sends `no-store` while it shows one.

## Conventions
- Registrations live in `Extensions/ServiceCollectionExtensions.cs`; `Program.cs` stays short.
- Business rules live in services returning `ServiceResult`; pages and endpoints stay thin.
- Shared helpers, use them rather than writing the logic again: `MembershipQueries` (`Live()`, `Approved(role)`,
  `HasApprovedAsync`) and `Membership.IsLive` for "who counts here"; `PaymentQueries` (settings or defaults, per-class
  courses); `DisplayNames` (`group.Title()`, `session.When()`, `TimeRange`, `WeekIndex`, `ToneClass`, `Truncate`,
  `Plural` for every count in a message; enum labels take a culture); `ChargeText` (`charge.Describe(culture?)`);
  `User.UserId()`; `ChargeKeys` (stored formats, never change them); `PaymentDefaults` for payment constants.
- Primary constructors for injection; `TimeProvider` for "now" and for waits (`Task.Delay(…, clock)`; the client
  registers it too), so tests move time themselves (`ManualClock`).
- Background jobs (`BackgroundService`, each off in tests by a setting, the work a scoped service tests call):
  `BillingWorker` hourly, `EmailWorker` every minute, `AccountCleanupWorker` nightly at 02:00 Athens (never 03:00:
  DST skips or doubles it; `Accounts:CleanUpInBackground`; the QA app keeps it on). Catch with
  `when (!stoppingToken.IsCancellationRequested)`, not `ex is not OperationCanceledException` (a database timeout is one).
- Enums are stored as strings. Read every migration before applying it.
- Rate limits (`Extensions/RateLimiting.cs`, section `RateLimits`): a global flood guard per person or IP, and stricter
  sliding windows on sign-in (My account shares it), registration and password recovery (per IP; confirm and resend
  the link share it), invite codes, organisation requests,
  timetable generation, member changes (`MemberChanges`: remove, make admin, approve or turn down join and organisation
  requests) and every admin action that notifies people (`NotifyingChanges`) (per person),
  and turning emails off from a link (`TurnOffEmails`, per IP) and the language switch (`ChangeLanguage`, per person or IP),
  the calendar link buttons (`CalendarLink`, per person). Add `[EnableRateLimiting(...)]` to any new page or endpoint someone could script
  (the policies count posts only). The calendar feed counts reads in its endpoint (`CalendarFeedLimits`: an IP over
  `CalendarFeedUnknown` gets 429 before any look-up; unknown tokens count per IP; `CalendarFeed` per link, by owner,
  only after a hit); only the feed endpoint (marked `CalendarFeedEndpoints.FeedEndpoint`, not the `/calendar/` prefix) is exempt from the global flood guard (shared provider IPs); Make refuses anyone with no live Teacher/Student role. Behind a reverse proxy, set `ForwardedHeaders:*` (`Extensions/HostingExtensions.cs`),
  or every visitor shares the proxy's address. Tests raise the limits (`SecretariArtFactory.Limits`).
- Content Security Policy (`Extensions/SecurityHeaders.cs`): scripts only from files (the site's, jsdelivr), plus
  `'wasm-unsafe-eval'` for WebAssembly: no inline `<script>` blocks, no inline event handlers (`onclick=`), no
  `javascript:` URLs. Scripts go in `wwwroot/js/site.js`, delegated on `document` (enhanced navigation swaps pages
  without rerunning scripts; per-page work runs on Blazor's `enhancedload` too).
- Static files: `MapStaticAssets()` (anonymous, no rate limit); link them with `@Assets["…"]` in `App.razor`; no
  `<ImportMap />` (inline script, CSP). A file added to `wwwroot` while running needs a rebuild.
- A scroll box must be `position: relative` (`.table-responsive` is): a `visually-hidden` span (absolute) inside it
  otherwise escapes and widens the whole page at phone width.
- Emails go through `IEmailSender`: `Email:Delivery` picks `Pickup` (`.eml` files in `Email:PickupDirectory`; the
  default in Development, tests, QA) or `Smtp` (MailKit, `Email:From` + `Email:Smtp:*`); both build with `EmailMime.Build`,
  which cleans header values. `EmailSettingsValidator` checks it all at start; SMTP user name/password only from env
  vars or user-secrets, never `appsettings*.json`. Links in emails use `Email:PublicUrl`, required outside Development
  (checked in `Program.cs` before migrating). New emails are an `EmailContent` (plain fields; HTML part from
  `Components/Email/EmailLayout.razor`, text part from `PlainText()`) rendered by `EmailRenderer`; Pickup saves an
  `.html` beside each `.eml`. Notifications: every one has a `NotificationKind`; add them only with
  `INotificationService.AddAsync` / `AddEachAsync` (they take a `Wording`; each person their own words), which also queue the email in the
  same save when `NotificationEmails.For(kind)` says so (a new kind throws there until decided, and must also choose
  an `EmailSetting(Key, CanTurnOff)`, words in `EmailsText` `Setting.{Key}.*`: class emails and receipts can be
  turned off; money owed and your place at a school no; grouped emails merge by that key). A turned-off
  kind (`EmailPreference`: user + kind, one list per person, no `OrganizationId`) still rings the bell, just no email.
  Optional emails carry a signed turn-off link (`EmailTurnOffTokens`) and List-Unsubscribe one-click
  (`Extensions/EmailEndpoints.cs`: anonymous, no antiforgery, the token is the only authority). Under it,
  `IEmailOutbox.QueueAsync` adds an `OutgoingEmail` row; `EmailWorker` sends them every minute with retries (`Email:RunInBackground=false` in tests,
  `SecretariArtFactory.SendQueuedEmailsAsync()`). When a row leaves is `NotificationEmails` `Timing`: class kinds are
  `Grouped` (wait `Email:GroupMinutes`, then the worker merges that person's and school's waiting class rows into one
  email by conditional update, `Merged`/`MergedIntoId`), payment kinds `Daytime` (made 22:00–08:00 Athens, wait for
  08:00), the rest `AtOnce`. `EmailDigest.DailyLimit` (20 a day per person and school): the 21st becomes "more news
  under the bell", later ones `Capped`; `PastTheLimit` kinds (Removed, MadeAdmin, JoinApproved, OrganizationApproved,
  OfficeEmailChanged) don't count and always go (turned-down ones
  carry an admin's own words, so they count). Turned off while
  waiting: `Skipped`. Sender: `NotificationService` sets `FromSchool` + the school's `OfficeEmail` on every
  notification email ("{School} via SecretariArt", `EmailMime.SchoolSender(school, culture)`, suffix `Sender.Via` per language; Reply-To the office email, else the footer
  says replies aren't read); `FromPlatform` kinds (organisation request outcomes) and account emails are plain
  "SecretariArt", no Reply-To, footer "Sent by SecretariArt." (no "for {School}"). The office email is set on the admin Settings page (`SaveOfficeEmailAsync`: other
  admins get `OfficeEmailChanged`, the old address a note). Account emails (password reset) go straight to `IEmailSender`; a
  failed send never undoes the save. Never log an address, subject or body. Show emails with `<EmailText Value="…" />` (wraps at "@" and ".").
- Forms (static SSR): `EditForm` + `[SupplyParameterFromForm]` with a `FormName`, several per page by name; buttons of
  many rows share one always-present form (`form="id"` + name/value); per-row forms with their own fields, or actions
  several pages share, post to minimal-API endpoints (`Extensions/*Endpoints.cs`) with `.RequireAuthorization(...)` and
  `.RequireAntiforgeryToken()`, and a plain `<form>` there needs `<AntiforgeryToken />`. `[Required]` is always explicit
  on view models. Validation attributes always carry our message (`ViewModels/Messages`); Identity wording lives in
  `PlainIdentityErrors`; password rules in `PasswordRules` (the form and Identity read the same options). A
  `FormName` model loses Blazor's "value not valid" errors (the field comes back empty, so `[Required]` speaks): put
  `<PostedValueValidator Prefix="Input" />` in the EditForm (the property's name) and use `PostedInputNumber` for
  number boxes. Mark a select with number values `[Choice]`. Amounts are posted as text and read with `MoneyText` (either mark), shown back with `MoneyText.Field(amount, culture:)` (the page's mark). After a post: `FlashMessageService` (a
  protected cookie) + `NavigationManager.NavigateTo` (post/redirect/get); next-step links via `Flash.Success(http, text, links)` (cut to the cookie
  budget); `returnUrl` only through `LocalUrls`. A form that some states hide: on a post, render an empty EditForm with
  the same FormName there (otherwise Blazor answers 400). Checkbox lists: on a post, start from an empty model (nothing
  ticked leaves `Input` null); with several forms on the page, only when `Request.Form["_handler"]` is this form's name.
- Refusals: one that belongs to one field names it (`ServiceResult.Fail(msg, nameof(XInput.Y))`) and the page shows it
  with `error = form.ShowRefusal(result, renames?)` (under the field, no alert); whole-form ones (clashes) go to
  `<FormAlert Message="@error" />`. Many rows at once (Prices): `ServiceResult.Fail(problems, error)` with
  `Problems` (`FieldProblem`, field keyed by row id). Via an endpoint redirect: `Flash.Report(http, result, formId,
  typed)`, read back with `TakeRefusal` + `FieldRefusals` (`For`, `MessageFor`, `Invalid`, `Typed`); several fields
  at once via `FieldRefusal.Others`. Buttons with no field stay flash messages. "Already exists" quotes the stored name.
- A page whose data loads asynchronously starts with `@if (data == null) { return; }`: the first render runs before
  loading finishes (an admin page with a posted form: `@if (!Loaded || Input == null)`, because on a post the posted
  model is filled before loading ends). Layout components that use the database inherit `OwningComponentBase`.
- Static by default. Behaviour on what's already on the page: a WebAssembly island (`src/SecretariArt.Client`);
  needing server data: Interactive Server.
- Islands in a static form: plain-data parameters (no server types; options as `Choice` lists), plain inputs named as
  the page's model so they post with its form, messages via `FieldMessages.Of(form)`, `@key` with a per-request key
  (`RenderKey` on admin pages; SessionForm has its own; siblings need distinct keys), one island around a whole table,
  `data-live="on"` on islands that render state once started (tests wait for it). Controls that only work live render
  only when `RendererInfo.IsInteractive` (no dead controls without JavaScript).
- A page showing personal notes or someone's history sets `Cache-Control: no-store` itself (the History pages, My
  schedule with a link); don't count on antiforgery's "no-cache, no-store", which comes only with a form.
- A long id list in a query: `EF.Parameter(ids).Contains(...)` sends one JSON parameter (OPENJSON / json_each), never
  one per id (SQL Server's 2,100 limit).
- Re-executed error pages (404/403/429) don't await components' async work: layout data comes preloaded
  (`UseErrorPageNavigation`, `MainNavData`). Test such gaps with a deliberately slow service (SQLite answers at once).
- An Interactive Server island re-checks authorisation itself, on start and on every call, with a fresh scope per call.
- Field messages: `<FieldMessage For Id="{field id}-error">` in an EditForm, `<FieldError>` in islands (never
  `ValidationMessage`); every field has `aria-describedby="{id}-error {hint id}"`; plain inputs and box groups set
  `aria-invalid` themselves (`Errors.Invalid`, `context.Invalid`); page-level field problems via `form.AddMessage`.
  Test with `AssertErrorsLinked`. `site.js` focuses the first invalid field after a refused save.
- Languages (Greek milestone, `docs/plans/2026-12-11-greek.md`): en-GB and el-GR, chosen per request by the culture
  cookie, then Accept-Language, then en-GB (never the query string; `Extensions/LocalizationExtensions.cs`). The switch
  (`LanguageSwitch`, posts to `/language`) sets the cookie and `ApplicationUser.Language`; signing in copies the
  account's into the cookie, except a switch pressed signed out in the last 30 min (`.SecretariArt.LanguageChosen`),
  which wins and is saved. `Localization:Greek` is on everywhere (a missing setting means on; `false` = English only,
  no switch). No text in markup or services without a key in both languages: words live in `Resources/*.resx` +
  `*.el.resx` (server and client), read with `IStringLocalizer<Area>` by short
  English keys; counts with `T.Plural` (`Key.One`/`Key.Other`); every key in both languages (`GreekResourcesTests`).
  Islands get the culture from `<html lang>` via `site.js` (`blazor.web.js` has `autostart="false"`).
  `DisplayNames` dates, days and money take an optional culture: the page passes its own, code wording for someone
  else passes theirs; the default is en-GB, never the thread's. Stored or machine text uses
  `FormattableString.Invariant`. UTC times shown go through `ToSchoolTime()`, never `ToLocalTime()`. Tests run in
  en-GB (`TestCulture`). Validation messages: `Messages` properties read from `ValidationText`, named in attributes
  with `ErrorMessageResourceType = typeof(Messages)` + `ErrorMessageResourceName` (never a constant `ErrorMessage`:
  Blazor's validator ignores DataAnnotations localisation). Code that can't inject a localizer, or words for
  someone else, uses `Resources/ResourceText` (`Get`/`Format` with an explicit culture, `AndList`); it forwards to the
  client's `Text/Words`, which plain C# in islands uses (`RulesSummary`). A typed name inside a worded sentence:
  `<NamedText Text="@T["Key", "{0}", …]" Name="…" />` (each language places it, with its own `lang`).
  `data-confirm` questions are worded whole in Razor with `T[…]` (`site.js` has no words). Account emails
  take the account's saved language, else the page's, chosen in `AccountEmailSender` after the response (timing);
  `EmailContent.Language` sets the footer and `lang`; Greek greets "Γεια σας," with no name. Localised text
  HTML-encodes apostrophes (`&#x27;`): decode before searching raw HTML. Store facts, word them when shown (charges,
  clashes, checker/draft reasons via `Phrase`: a `ScheduleText` key + `PhraseArg`s, JSON in `DraftGap.Wording`;
  `site.js` words like Generate's come from `data-*` attributes). A service answers the person who pressed in the request's language. Bell notices to others are a
  `Wording` (`Services/Wording.cs`, `Wording.Of(c => …)`; `Same` in tests only): `NotificationService` words each in the
  recipient's saved `ApplicationUser.Language` (else English; never the thread's), stores the finished text and
  `Notification.Language` (null = old, English); the bell page marks `lang` from it. Their emails are in the same
  language: `Compose`/`Why` take the culture, words in `EmailsText` (`Notify.*`), and `EmailContent.Language` travels
  in the outbox row's JSON (none: English), so the worker words merged (frame from the newest change) and "more news"
  emails from it, never its thread. A bell that points at its page gives the email its own words with
  `Wording.Of(bell, email)` (read by `InEmail`); AddAsync's `email` is a `Func<CultureInfo, EmailContent>`;
  `RemovalNotice` is facts (`Bell(culture)`, `Email(culture)`). Shared components follow the page's language, admin pages included.
  "No English left" tests (`Greek*PagesTests`, `GreekEveryPageTests`) allow only typed text: anyone's full name, first names only for the
  school's own people (never "Admin" through "Platform Admin"); each detector has a self-test that it still fails.
  `EveryPage_IsReadInGreek_BySomeDetector` lists every `@page` route: a new page fails until a detector reads it.
  Demo people have languages, so a test reading a demo person's pages pins one: `SignInReadingAsync(email, language)`;
  `factory.SetLanguage(email, lang)` for what someone receives; `factory.KeepingLanguages()` restores them after.
- Comments explain *why*. UI text is British English ("organisation").
- Package versions: Microsoft.AspNetCore.* (WebAssembly ones included) and Microsoft.Extensions.Localization 10.0.16,
  EF Core 10.0.16 (and the dotnet-ef tool). 10.0.16 because earlier ones carry known vulnerabilities: GHSA-rqwp-67g9-2w53
  (Microsoft.Extensions.Validation, high, through Components.WebAssembly), GHSA-47j5-f64q-w7xc and GHSA-fq9x-gv3c-8fxr
  (Identity, moderate and high); before that, GHSA-g27p-qf6j-c96c (Components.WebAssembly.Server 10.0.13). Check with
  `dotnet list package --vulnerable --include-transitive`.

## Demo data (Development)
Password for every demo account: `Demo!2026`. Platform admin `platform@demo.secretariart.app`; Eleni (admin, Athens Drama
School, code ATHENS26), Nikos (admin, Patras Dance Studio, PATRAS26), Dimitra (teacher Athens + student Patras),
Giorgos (student Athens), Katerina (pending student Athens), Sofia (pending organisation request). Milestone 2 adds
rules, classrooms, courses with groups, the "Year 1 – Acting" bundle and enrolments for Athens (plus teacher Petros and
students Maria, Yannis, Eleftheria, Christos, Ioanna, Stavros) and Patras (teacher Elena). Milestone 3 adds a weekly
timetable for both, Dimitra's and Petros' availability in Athens, and notifications; Dimitra's Tuesday 18:00 classes
clash on purpose (Athens teaching vs Patras ballet). Milestone 4 adds prices (Athens monthly, Year 1 bundle €180;
Patras ballet monthly, Contemporary per class, billing no-shows), Siblings/Scholarship discounts, last month's Athens
bundle fees in every state (Eleftheria overdue) and Dimitra's Contemporary check-ins. The Greek milestone gives
Dimitra and Giorgos Greek, Eleni and Nikos English, and the demo bells in each one's language (a fresh seed only: an
existing database keeps people as they are). See `Data/DbInitializer.cs`.

## Roadmap
Plan with milestones: 1 accounts & organisations (done) · 2 administration (rules, classrooms, courses/groups/bundles,
enrolments; done) · 3 schedules by hand (availability, editor with conflict checks, calendars, notifications; done) ·
4 payments (prices, check-ins, discounts, charges, books; done) · 5 automatic generation with Google OR-Tools CP-SAT
(drafts: fill the gaps or start over; done) · 6 polish (account self-service, security review, accessibility,
deployment: Dockerfile, /health; docs/NOTES.md and README; done) · 7 Blazor front end (static SSR + islands;
done, `docs/BLAZOR-NOTES.md`) · 8 plain messages (done) · 9 email notifications (done) · Greek alongside English
(done, 8 steps) · calendar export (iCal; done, 3 steps) · membership history and never-confirmed clean-up (done, 6 steps).
Next: see `docs/BACKLOG.md`.

## Agents (`.claude/agents/`)
The main session coordinates. It talks to the user, asks the product questions, and commits only on their word. The agents:
`product-planner` (`docs/BACKLOG.md`, designs, questions for the user) → `developer` (the only one that edits code) →
`code-reviewer` + `security-auditor` in parallel (read-only, on the diff) → the developer fixes → `qa-tester` for
milestone-sized work (QA app :5200, `qa/TESTER.md`) → `docs-teacher` (BLAZOR-NOTES, README, CLAUDE.md, TESTER.md rounds, the
user's explanation). Then report and stop. Agents never commit.
