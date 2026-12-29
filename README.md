# SecretariArt

[![CI](https://github.com/parisoiko/SecretariArt/actions/workflows/ci.yml/badge.svg)](https://github.com/parisoiko/SecretariArt/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![Licence: MIT](https://img.shields.io/badge/license-MIT-green)

**The front office for schools of the arts.** SecretariArt helps drama schools, conservatoires, dance studios, ateliers
and rehearsal spaces with the hardest part of running them: fitting students, courses, teachers and classrooms into a
weekly timetable, and keeping track of who owes what.

I worked at a drama school's front office, where all of this was done by hand. The same teacher taught at a dance studio
across town, students took classes at both, and each school planned its week alone. SecretariArt is the tool I wished
we'd had: one account per person across every school they belong to, a timetable editor that knows about everyone's
other commitments, a solver that drafts the whole week, and payment books that keep themselves up to date.

![The weekly timetable editor](docs/screenshots/schedule.png)

## What it does

| Who | What they can do |
|---|---|
| **Admin** | sets the school's rules (days, hours, changeover time, teaching limits); sets the office email that replies to the school's emails go to; manages classrooms with their features, courses with groups and bundles, and enrolments; builds the timetable by hand or has it **generated**; sets prices and discounts; records payments and chases overdue ones; approves who joins, removes who leaves and makes others admins (or removes them; a school always keeps one); reads each person's history at the school (every request, decision and removal, with who and when) and every change at the school in one list, searchable by name |
| **Teacher** | posts their weekly availability; sees what they teach, where and when, across every school; marks no-shows on check-in lists |
| **Student** | sees their week across every school they attend, with clashes flagged; checks in to pay-per-class sessions; sees what they owe and when it's due |
| **Platform admin** | approves new organisations (names that could pass for a website or for SecretariArt are flagged) |

- **One account everywhere:** the same person can teach at one school and study at another. Roles come from memberships, not from separate logins.
- **Conflict checks while you edit:** room double-bookings, teachers or students in two places (even at another school), rooms without a piano or mirrors when the course needs one. Real conflicts are refused; softer ones (outside a teacher's availability, a small room) are saved with a warning.
- **Automatic timetables:** Google OR-Tools' CP-SAT solver fills the gaps or plans the week from scratch, and respects the school's own order of priorities. The result is a draft to review, never a surprise.
- **Payments:** monthly fees billed automatically, or per class attended with check-ins and places per class. Bundles, stacked discounts, due days, reminders, one overdue notice the morning after a fee was due, and an overdue list. Someone who has left keeps their charges, and can still be given a one-off charge. Billing is idempotent, so it runs whenever a page opens and hourly in the background.
- **Notifications** when a class moves, a request to join or to register an organisation is approved or turned down (with the reason), or a fee is due or overdue. Everything about your own classes, check-ins, payments and place at a school also comes by email (one per school, naming only that school); notices about other people stay on the bell. Class changes made within ten minutes of each other arrive as one email ("Athens Drama School: 3 changes to your classes"); payment emails made at night wait until 08:00; and nobody gets more than 20 emails a day from one school (the 21st says the rest are under the bell). Class emails and receipts can be turned off on My account or from the email itself (including the mail program's own Unsubscribe button); reminders, overdue notices, charges and the outcome of a request can't, and the bell keeps everything. A school's emails come from "Athens Drama School via SecretariArt", and replies go to the office email its admins set on **Settings** (without one, the email says replies aren't read); the other admins are told whenever it changes.
- **Self-service accounts:** confirm your email address before you first sign in (the link asks for your password, so
  nobody else can finish an account with your address), edit your details, change your password, reset a forgotten
  one by email. Registering never reveals whether an address already has an account: that news goes to the address
  itself, by email. A sign-up nobody confirms is removed after 14 days (checked every night at 02:00 Athens time),
  so a mistyped address doesn't stay in the database; the person can simply register again.
- **Greek and English:** everyone picks Ελληνικά or English with the switch on every page, and the choice is saved
  on their account. Pages, messages, bell notices and emails follow each person's own language, so from one class
  move Giorgos reads a Greek notice and Maria an English one. Dates and amounts read the Greek way in Greek
  ("Πέμπτη 4 Δεκεμβρίου", "1.234,50 €"). What a school typed (course, room and school names, a reason) stays as typed.
- **Classes in your own calendar:** My schedule offers your classes as a calendar file (`.ics`) for your phone or
  computer: every school you teach or study at in one calendar, each class repeating weekly to the end of term, in
  your own language, with no one else's name in it. Per-class students get the classes they checked in to. Or make
  a private subscription link once, add it to Google, Apple or Outlook, and a moved class moves in your calendar by
  itself; make a new link or turn it off at any time.

| Generated draft | A student's statement |
|---|---|
| ![A generated timetable draft](docs/screenshots/draft.png) | ![A student's payment statement](docs/screenshots/statement.png) |

| My schedule, across two schools | Members and join requests |
|---|---|
| ![A teacher's week across two schools](docs/screenshots/my-schedule.png) | ![Members](docs/screenshots/members.png) |

| School rules | On a phone |
|---|---|
| ![Rules](docs/screenshots/rules.png) | <img src="docs/screenshots/phone-schedule.png" alt="My schedule on a phone" width="260"> |

| In Greek: the timetable editor, with what the school typed left as typed |
|---|
| ![The weekly timetable editor in Greek](docs/screenshots/schedule-el.png) |

## How it's built

### The front end: static pages, with islands where they pay

Every page is a Blazor component that the server renders as plain HTML (**static server rendering**). Forms are
ordinary HTML posts: the page checks and saves on the server, then redirects. Nothing stays running in the browser or
on the server between requests, so most pages cost no more than a classic server-rendered site.

A few parts of a page need to react while you choose or type. Those are **islands**: one component on an otherwise
static page that becomes interactive once the page has loaded. There are two kinds:

| Kind | Where it runs | Used for | Choose it when |
|---|---|---|---|
| **Interactive Server** | on the server, over a SignalR connection the page keeps open | the live clash check on *Add a class* and *Move it* (`Components/Shared/SessionFields.razor`) | the work needs server data that must not go to the browser: the whole timetable, other schools' commitments |
| **WebAssembly** | in the browser (.NET compiled to WebAssembly, from `SecretariArt.Client`) | the Rules summary; Members' people filter and *Copy invite link*; the *Add students* filter; the payment forms' toggles (price unit, no-show hours, one-off discount fields) | the work needs only what is already on the page, so no request and no open connection |

The rule of thumb: stay static; add an island only where reacting while you type helps. Pick WebAssembly if the page
already holds everything the island needs, and Interactive Server if it needs the database. Each island is rendered on
the server first, so the page is complete before .NET starts in the browser (controls that need it, like the people
filter, appear once it runs). Its inputs post with the static form
around it, and the page still validates and saves; the island only advises and shows.

**Enhanced navigation:** following a link fetches the next page and Blazor swaps it in place, with no white flash and
scripts left loaded. `wwwroot/js/site.js` reruns its per-page work on Blazor's `enhancedload` event and moves focus to
the new page's heading.

The step-by-step story of the move from MVC, with what each Blazor idea replaced, is in
[docs/BLAZOR-NOTES.md](docs/BLAZOR-NOTES.md).

### The rest

| Concern | How | Where |
|---|---|---|
| Multi-tenancy | every organisation-owned row has `OrganizationId`; services take it on every lookup | `Services/`, `Data/SecretariArtDbContext.cs` |
| Authorisation | a fallback "signed in" policy; an `OrganizationAdmin` policy that reads the organisation from the route (and refuses a form that names another); admin pages inherit `OrganizationPage` | `Authorization/`, `Components/Pages/Admin/OrganizationPage.cs` |
| Clash rules | one pure checker (problems refuse, warnings note), shared by the editor, enrolments, the generator and drafts | `Services/ScheduleChecker.cs` |
| Timetable generation | CP-SAT over one week axis in minutes: optional intervals, no-overlap per room/teacher/group/student, ordered soft costs | `Services/TimetableGenerator.cs` |
| Billing | idempotent charges keyed per course, student and month, made on page load and by a hosted service | `Services/BillingService.cs`, `Services/BillingWorker.cs` |
| Time | the school's time zone (Europe/Athens) and an injected `TimeProvider`, so tests can move the clock | `Services/SchoolTime.cs` |
| Security | Identity with lockout, password reset, rate limits, a Content Security Policy that runs script files only (no inline scripts), anti-forgery tokens on every form post (the mail programs' one-click unsubscribe has none: it trusts only a signed token) | `Extensions/RateLimiting.cs`, `Extensions/SecurityHeaders.cs` |
| Hosting | health check, forwarded headers behind a proxy, persisted data-protection keys, compressed and fingerprinted static files (`MapStaticAssets`), Dockerfile | `Extensions/HostingExtensions.cs`, `Program.cs`, `Dockerfile` |

The reasoning behind these, and the alternatives I turned down, is in [docs/NOTES.md](docs/NOTES.md).

### Tech stack

| Area | Technology |
|---|---|
| Web | ASP.NET Core 10 Blazor: static server rendering, with Interactive Server and WebAssembly islands; Bootstrap 5 |
| Data | EF Core 10, SQL Server (LocalDB in development), migrations applied at start-up |
| Accounts | ASP.NET Core Identity |
| Solver | Google OR-Tools CP-SAT |
| Email | MailKit: SMTP to any provider, or `.eml` files in a folder for development and tests |
| Languages | ASP.NET Core localisation: `.resx` files in English and Greek, read by key with `IStringLocalizer`; a test checks every key exists in both |
| Tests | xUnit: service tests on in-memory SQLite, bUnit component tests, `WebApplicationFactory` integration tests through the real forms |
| QA | a separate Claude agent driving the app with Playwright from a written test plan ([qa/](qa/README.md)) |
| CI | GitHub Actions: build, test and build the Docker image on every push |

### Project structure

```
src/SecretariArt/           the web app (runs on the server)
├── Authorization/    the OrganizationAdmin policy
├── Components/       Blazor: App and Routes, Layout/ (layouts, navigation, admin sidebar),
│                     Pages/ (Account/, Admin/, Organizations/, Platform/, personal pages), Shared/
├── Data/             DbContext, migrations, start-up seeding (demo data in Development)
├── Extensions/       service registration, endpoints for forms several pages share, rate limits,
│                     security headers, hosting
├── Models/           entities: organisations, memberships, courses, sessions, charges…
├── Services/         business rules, each returning a ServiceResult; the checker, the generator,
│                     Calendar/ (the .ics writer, the subscription link)
├── ViewModels/       one per form, [Required] always explicit
└── wwwroot/          CSS and site.js (small shared behaviour: confirmations, focus, scrolling)
src/SecretariArt.Client/    the WebAssembly islands (Rules, Members, Courses, Payments), plus code both sides
                            share (TextMatch, EmailBreaks, the FieldError component)
tests/SecretariArt.Tests/   Services/ (unit), Client/ (the Rules summary and price units), Components/ (bUnit) and
                            Integration/ (whole app in memory)
qa/                         the QA agent's test plan and launcher
docs/                       design notes, Blazor notes, backlog and screenshots
```

## Getting started

**Requirements:** the [.NET 10 SDK](https://dotnet.microsoft.com/download) and SQL Server LocalDB (part of Visual Studio,
or the free SQL Server Express installer) on Windows. Elsewhere, use Docker (below).

```bash
git clone https://github.com/parisoiko/SecretariArt.git
cd SecretariArt
dotnet run --project src/SecretariArt
```

Open http://localhost:5100. On first start the database is created and, in Development, filled with two schools,
their courses, a timetable, enrolments and last month's fees. Every demo account's password is `Demo!2026`:

| Email | Who |
|---|---|
| `eleni@demo.secretariart.app` | admin of Athens Drama School (invite code `ATHENS26`); reads English |
| `nikos@demo.secretariart.app` | admin of Patras Dance Studio (invite code `PATRAS26`); reads English |
| `dimitra@demo.secretariart.app` | teaches at Athens, studies ballet at Patras (her Tuesday 18:00 clashes on purpose); reads Greek |
| `giorgos@demo.secretariart.app` | student at Athens; reads Greek |
| `platform@demo.secretariart.app` | platform admin: approves new organisations |

Things to try:
- As Eleni, open **Schedule** and add a class: pick a group, a day, a time and a room, and watch the verdict beside
  the fields change as you choose.
  Then **Generate** → *Start over* for a whole new week, compare, and discard or use it.
- As Dimitra, open **My schedule**: Athens teaching and Patras ballet in one week, with the clash flagged (in Greek,
  her saved language; **English** in the header switches).
- As Eleni (English), move one of Giorgos' classes: his bell and email are in Greek, the other students' in English.
  (The demo people's languages are set only when the database is first filled; an older database keeps them as they
  were, so use the switch or delete the database to start again.)
- **Forgot your password?** on the sign-in page: in Development the email is saved as an `.eml` file under
  `src/SecretariArt/App_Data/mail` instead of being sent, with an `.html` file beside it to see the formatted email in a browser.
- **Create an account** with a new address: the page says "Check your email", and the newest `.eml` holds the
  confirmation link. Open it and enter your password to confirm, then sign in. Try registering with
  `giorgos@demo.secretariart.app` too: the page reads the same, and Giorgos gets an email saying he already has an
  account instead (in Greek, his language).
- As Eleni, move one of Petros' classes on **Schedule**, then open the newest `.eml` for Petros: its footer has
  "Turn off emails about class changes" (try it signed out) and "Email settings", which opens **My account → Emails**.

## Tests

```bash
dotnet test
```

Four kinds of test, from fastest to slowest. Test a rule in the fastest kind that can see it.

- **Service tests** (`Services/`, and `Client/` for the Rules summary and price units) cover each service against SQLite
  in memory with a movable clock: the clash rules, the generator's priorities, billing across month ends and price
  changes, check-ins and cancellations, the Rules summary's wording.
- **Component tests** (`Components/`, with [bUnit](https://bunit.dev)) render one island on its own and click or type
  in it: the Rules summary following the fields, the people filter ignoring case and accents, the payment toggles, the
  copy button (with the clipboard faked), and the live clash check answering only an active admin of the school.
- **Integration tests** (`Integration/`) start the whole app in memory and go through the real forms with
  anti-forgery tokens. They cover sign-in, registration and password reset, organisation requests, invite codes and
  approvals, authorisation between organisations (including a form that names a different school), every admin
  page, the islands' first paint, field errors linked to their fields, every form's messages in our own words (no
  .NET or Identity default wording), rate limits and the security headers.
- **In a real browser:** during development, Playwright scripts drive the app in Edge for what only a browser shows
  (WebAssembly starting under the security policy, focus, accessibility checks with axe). And each milestone was
  tested by a QA agent: a separate Claude session that drives a copy of the app in a browser, following
  [qa/TESTER.md](qa/TESTER.md). Its findings were fixed and retested before each milestone was closed.

## Deploying

The app is a standard ASP.NET Core app with SQL Server. A container image builds from the `Dockerfile`, and
`docker-compose.yml` runs it with a SQL Server next to it:

```bash
SA_PASSWORD='Choose-a-strong-one1' ADMIN_PASSWORD='Another-strong-one1' docker compose up --build
```

It answers on http://localhost:8080, on this machine only (a trial set-up, not one to reach from the network), and
saves emails as files in the `mail` volume.

Settings (environment variables use `__` for nesting, e.g. `Email__PublicUrl`):

| Setting | What it's for |
|---|---|
| `ConnectionStrings:SecretariArt` | the SQL Server database; migrations are applied at start-up |
| `PlatformAdmin:Email`, `:Password`, `:FirstName`, `:LastName` | the first platform admin, created at start-up if missing |
| `Email:PublicUrl` | **required outside Development**: the site's public address, an absolute http(s) URL (e.g. `https://secretariart.example`), for links in emails (password reset, email confirmation, removal notices). Without it the app stops at start with a message saying so, rather than build links from the Host header a request claims |
| `Email:Delivery` | **required outside Development**: `Smtp` to send email, or `Pickup` to only save each message as an `.eml` file in `Email:PickupDirectory` (default `App_Data/mail`; the default in Development, tests and QA) |
| `Email:From` | the sender, `no-reply@your-domain` or `SecretariArt <no-reply@your-domain>`; required with `Smtp`, on a domain your mail provider sends for. Every school sends from this address, named "{School} via SecretariArt", with Reply-To its office email when it has one |
| `Email:Smtp:Host`, `:Port`, `:Security` | the SMTP server (any provider: Postmark, Amazon SES, Brevo, SendGrid, a Microsoft 365 or Google Workspace mailbox). Port defaults to 587; `Security` is `StartTls` (default, refuses a server without encryption), `SslOnConnect` (port 465), or `None`, which outside Development is only accepted for a server on the same machine or the Mailpit container (`localhost`, `127.0.0.1`, `mailpit`). `Auto` is refused there (it falls back to clear text) |
| `Email:Smtp:UserName`, `:Password` | the SMTP sign-in, both or neither. **Only from environment variables** (`Email__Smtp__Password`) **or, on a developer machine, `dotnet user-secrets`**: the app refuses to start if either is in an `appsettings*.json` file. Never logged |
| `Email:Smtp:TimeoutSeconds` | how long to wait for the server, 1 to 300 (default 30) |
| `Email:GroupMinutes` | how long a class change waits for others to the same person at the same school, to go out with them as one email: 0 to 60 minutes (default 10; 0 sends each at once) |
| `DataProtection:KeysDirectory` | where sign-in keys are kept, so a restart doesn't sign everyone out and the turn-off links in emails already sent keep working (set in the image to `/data/keys`; mount a volume) |
| `ForwardedHeaders:Enabled`, `:KnownProxies`, `:KnownNetworks` | behind a reverse proxy: trust its `X-Forwarded-For`/`-Proto`, so rate limits see real visitors and HTTPS is detected |
| `RateLimits:*` | per-action limits (see `Extensions/RateLimiting.cs`) |
| `Generation:TimeLimitSeconds`, `:MaxConcurrent` | how long one timetable generation may take, and how many may run at once |
| `Accounts:UnconfirmedDays`, `:CleanUpInBackground` | how many days an account whose address was never confirmed is kept (default 14; at least 1), and whether the nightly clean-up at 02:00 Athens time runs (default `true`). Only accounts that hold nothing and were sent no link in the last 2 days are removed; confirmed accounts never are. The first migration with it also removes, once, those already past their days |
| `Localization:Greek` | Greek alongside English, with a language switch on every page: on by default (also when the setting is missing); `false` makes the site English only, with no switch |

`GET /health` answers 200 when the database is reachable, for a load balancer to probe.

Calendar subscription links (`/calendar/{token}.ics`) open without signing in, so their address is a secret. The
app's own log lines never contain one, but these would: logging scopes (`IncludeScopes`, which adds each request's
path), raising `Microsoft.AspNetCore` above `Warning` to `Information`, and a reverse proxy's access log. Leave them
off, scrub `/calendar/…` paths, or treat those logs as holding everyone's links (`docs/NOTES.md` section 11).

### Sending email

Each message goes out as plain text and HTML (one layout for every email, no images or tracking) through the SMTP server in the settings above; a
wrong or missing setting stops the app at start with a message naming it. Notification emails are saved with the
change they tell of and sent by a background job within about a minute, retried for several hours if the server is
down; their text is cleared after 30 days. Class changes wait `Email:GroupMinutes` and go out together, payment
emails made between 22:00 and 08:00 (Athens time) wait until 08:00, and each person gets at most 20 emails a day from
one school (a notice that they've left a school, been made an admin or had a request approved always goes). The
overdue notice goes from 08:00 the day after a fee was due; charges already overdue when you first deploy this
version are marked as told, so nobody gets a backlog of overdue emails on day one. Every address is confirmed before
its account can sign in, and only confirmed addresses get notification emails; accounts that existed before
confirmation arrived are marked confirmed when the database is migrated. Account emails (password reset,
confirmation, "you already have an account") leave a moment after the page answers, from a queue in memory, at most
one of each kind per address every 5 minutes; one waiting when the app stops is lost, and the person asks again.
Before going live:

1. Pick a provider and create SMTP credentials; set `Email__Delivery=Smtp`, `Email__From`, `Email__Smtp__Host`
   (`__Port`, `__Security` if not 587 with STARTTLS) and `Email__Smtp__UserName` / `Email__Smtp__Password` as
   environment variables (or your host's secret store), never in a file in the image.
2. Set up the sending domain with the provider: the SPF and DKIM DNS records it gives you, and a DMARC record
   (start with `v=DMARC1; p=none; rua=mailto:…`). Without them mail lands in spam or is refused.
3. Send yourself a password reset (**Forgot your password?** on the sign-in page) and check it arrives, with its link
   pointing at `Email:PublicUrl`.
4. For the mail program's own **Unsubscribe** button: emails that can be turned off carry `List-Unsubscribe` and
   `List-Unsubscribe-Post` headers (one-click, RFC 8058). Gmail and Yahoo only honour them when the DKIM signature
   covers both headers: open a received email's original source and check that the `h=` list in its
   `DKIM-Signature` line includes `List-Unsubscribe` and `List-Unsubscribe-Post`.
5. Each email's turn-off link carries a token in its address (`/emails/turn-off?token=…`, and the one-click address).
   A reverse proxy's access log records query strings by default; leave them out of the log there, or keep that
   log short-lived. The token can only turn off one kind of optional email for one person.

To try real SMTP without a provider, `docker compose --profile mail up` (with `EMAIL_DELIVERY=Smtp`) starts Mailpit, a
local server that keeps every message and shows it on http://localhost:8025. On a developer machine, run Mailpit and
set `Email__Delivery=Smtp`, `Email__From=no-reply@secretariart.local`, `Email__Smtp__Host=localhost`,
`Email__Smtp__Port=1025`, `Email__Smtp__Security=None`.

## Status

Built in twelve milestones: accounts and organisations · administration · schedules by hand · payments · automatic
timetable generation · polish (account self-service, a security review, accessibility, deployment, documentation) · a
new front end in Blazor (it was ASP.NET Core MVC until then), checked in production mode and by a final QA run ·
plain messages (a refusal shows under the field that can fix it, in our own words) · email notifications (real
delivery by SMTP, notifications by email with settings and one-click unsubscribe, grouping, night-time waiting and a
daily limit, request outcomes and the overdue notice, the school as sender, and email confirmation before sign-in),
checked by its own QA run · Greek alongside English (a language switch on every page, saved on the account; every
page, message, bell notice and email in each person's own language), checked by a QA run in both languages ·
calendar export (your classes as a calendar file, or a private subscription link your calendar app follows),
checked by its own QA run · membership history and clean-up (each person's History page and a school-wide Member
changes list for the school's admins, and sign-ups nobody confirmed removed after 14 days), checked by its own QA run.
Along the way: removing a member who has left, with several admins per school. Ideas for later: online payments.

## Licence

[MIT](LICENSE)
