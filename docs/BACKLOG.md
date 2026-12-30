# Backlog

What's planned, why it matters to a school, and where it came from. Product decisions are the owner's; this file
records them. Updated 29 Dec 2026 (membership history and never-confirmed clean-up done, six steps; every open confirmation
confirmed; next not chosen).

## Now
- Nothing in progress. The owner added six items on 30 Dec (O1–O6 in Next); which comes first isn't chosen yet.
  The order is under "Order" in Next (owner, 30 Dec).
- Online payments is the very last milestone: after O1–O6, as the last step before going into production (owner,
  30 Dec). See "Before production" in Next.
- No open confirmations: the owner confirmed every earlier default and wording on 29 Dec ("ok to all").

## Next
- **The owner's six items (30 Dec 2026), O1–O6.** Not chosen yet; none designed. Each lists its size, what it
  depends on, the rules from CLAUDE.md that shape it, and the questions to answer before it starts (the planner's
  recommendation first). Source for all six: owner (30 Dec).
- **O1. A security check of the whole app.** Every step gets a security check on its diff, but nobody has read the
  whole app at once since milestone 6; things that are fine one step at a time can add up (anonymous addresses,
  tokens, cross-school reads). For a school: one school seeing another's students or fees ends trust in the app.
  - Size: a step (the audit, read-only) plus 1–3 fix steps, depending on what it finds.
  - Scope: every route and endpoint against `OrganizationAdmin` and the route-only rule; every anonymous address
    (calendar feed, email turn-off, `/health`, static files); account flows (register, confirm, reset, lockout,
    timing); islands' parameters (WebAssembly code is public); raw SQL (`ExecuteUpdate`/`ExecuteDelete`, migration
    SQL); email headers; CSP and headers; rate limits; logs (no addresses, subjects, bodies, `/calendar/` paths,
    tokens or turn-down reasons); secrets and production defaults; Dockerfile; vulnerable packages
    (`dotnet list package --vulnerable --include-transitive`).
  - Output: findings with ids (SEC1, SEC2…), each with how bad it is, who could do it, and a suggested fix; the
    owner picks fix / leave on purpose; fixes go through developer, review and a re-check of each finding. Already
    known items in the auditor's list aren't raised again.
  - Order: first. It's cheap, and O4 then adds a new place where data could leak, so O4 gets its own check.
  - Q1 Tools: (A, recommended) the auditor agent plus the package check, and switch on GitHub's Dependabot alerts for
    packages: free, catches new package advisories between audits; (B) also add a code scanner (CodeQL) to CI: more
    noise to sort through, slower CI; (C) agent only, once.
  - Q2 Where the findings live: (A, recommended) open findings stay in the session and the backlog says only
    "SEC3, open" until fixed, then the full write-up goes into `docs/` — safe whether the GitHub repo is public or
    not; (B) a full report in `qa/reports/` at once: simpler, but describes open holes in git.
- **O2. Agents trying every scenario as users, and some of it as automatic tests.** QA rounds cover each
  milestone's new pages (60 rounds in `qa/TESTER.md`), but nobody walks the whole app as each kind of person after a
  change elsewhere. A scenario catalogue makes "everything still works" checkable, and the most important paths can
  run on every push without an agent.
  - Size: a milestone, about 4 steps: (1) personas and the catalogue (platform admin, school admin, teacher, student,
    Dimitra's teacher-here-student-there, pending person, removed person, signed-out visitor; each in Greek and
    English; desktop and 390px/320px), every page and flow listed with what "works" means; (2) a fresh QA database per
    run (drop `SecretariArt_QA`, migrate, seed demo data; runs that change data start from it), and the tester works
    persona by persona; (3) a small set of automatic browser tests (sign in, enrol, a class move, record a payment,
    the language switch, a phone-width check) with Playwright, run by `dotnet test`; (4) a full agent run and docs.
  - Depends on: O1, O4, O5 and O6 done first (owner, 30 Dec: it tests the finished app); before O3 (its browser
    scripts take the guides' screenshots).
  - Constraints: tests run on in-memory SQLite and `SecretariArt_QA` is SQL Server, so automatic browser tests need
    their own app instance (Kestrel, not the in-memory test server); emails are files (Pickup); rate limits are raised
    in tests; agent runs take hours and tokens, so the full catalogue runs per milestone, not per push.
  - Q1 Automatic tests in CI: (A, recommended) a small set (about 10 paths) on every push, with a browser download in
    CI: slower CI by a few minutes, catches breakage the same day; (B) the same set, but run only on request or
    nightly: fast pushes, later warning; (C) no automatic browser tests, agents only: no upkeep, nothing between runs.
  - Q2 How wide each run is: (A, recommended) every persona in one language and desktop width, plus a rotating
    slice in the other language and at phone width; (B) every persona × both languages × both widths each time:
    complete, about four times longer; (C) only what the milestone touched, as now.
- **O3. Guides with screenshots: student, teacher, school admin (and platform admin).** Today the front office
  explains every screen by phone; a guide per role lets a school hand new teachers and families a link. For us: the
  platform admin guide doubles as our own support notes.
  - Size: a milestone, about 5 steps: the screenshot script (demo data, fixed widths, both languages, re-run on any
    UI change), then one step per guide, then a check that every guide step still matches the app.
  - Depends on: O6 (screenshots of a design about to change are thrown away) and O2 (its browser scripts take them).
  - Constraints: screenshots only from demo data (no real names or addresses); Greek text is longer and screens
    differ per language; if in-app, each new `@page` needs a Greek detector (`EveryPage_IsReadInGreek_BySomeDetector`)
    and every word a key in both `.resx` files.
  - Q1 Languages: (A, recommended) Greek and English, with screenshots in each: Greek schools read Greek; double the
    writing and screenshots; (B) English first, Greek later; (C) Greek only.
  - Q2 Where they live: (A, recommended) help pages inside the app (a "Help" link per page leading to that page's
    section, each role sees its own guide): found where people are stuck, follows the language switch; (B) Markdown
    in `docs/guides/` on GitHub: quickest, but schools won't find it; (C) a PDF per role: easy to print and send,
    goes out of date silently; (D) a separate documentation site.
  - Q3 How deep: (A, recommended) every task a role does, one page per task with steps and screenshots, but not every
    refusal message; (B) every scenario including every error: complete, several times longer to keep current.
- **O4. Good logging, and a platform admin page to read the logs.** When a school says "it didn't save", we can't
  see what happened today: logs go to the console only, and an error page shows no number to quote. Structured logs
  with an id per request, stored where a page can read them, make support possible without a server login.
  - Size: a milestone, about 5 steps, shared with O5's first items: (1) go through every log line: levels, structured
    fields, a request id on every line, and a scrubber that refuses addresses, tokens and `/calendar/` paths; (2) the
    error page shows "Error id ABC123" matching the log (O5); (3) storage with retention; (4) the Logs page under
    Platform (filters: time, level, area, request id, school), (5) tests, a security check, docs.
  - Depends on: O1 first (the audit reads today's log lines; this changes them).
  - Constraints: never log an address, subject, body, `/calendar/` path, token or turn-down reason
    (`RateLimitPolicies.LoggablePath`); logs must say "who" without saying who to everyone: a user id is personal
    data, so it needs a retention limit; the page is platform admin only (`PlatformAdmin`), `no-store`, rate limited,
    never an island, and shows text as plain text; a log table must not hold a foreign key to users (or it must join
    `HoldsNothing` and the clean-up would never remove that account); writing logs must never slow or break a
    request.
  - Q1 Where logs are kept: (A, recommended) a table in our own database, written in the background, cleared after
    the retention period: no new server, the page is ours, filters by school; (B) Seq (a log server with its own
    search page): better search, one more thing to host and secure, our page would link out; (C) a hosted log service:
    nothing to run, but logs (with user ids) leave our servers, which needs a privacy note.
  - Q2 How long: (A, recommended) 30 days, then deleted; (B) 7 days; (C) 90 days.
  - Q3 What a line may say about a person: (A, recommended) the account id and the school id only, never a name or
    address: enough to follow a support call, nothing readable in a leaked log; (B) no person at all: safer, but "what
    happened to Dimitra's save" can't be found.
  - Q4 Who reads them: (A, recommended) platform admins only; (B) also each school's admins, their own school's
    lines only: more help for schools, more to get wrong (cross-school leaks), and lines must be worded in Greek.
- **O5. Everything else that helps support and debugging.** The planner's list, each marked; "risky" ones need the
  owner's yes.
  - *Error id on the error page* (small, in O4 step 2): the person quotes "ABC123", we find the request.
  - *Background jobs' status* (a step): last run, last success and last failure of billing, email and clean-up on a
    Platform page. A stopped billing worker today goes unnoticed until fees are missing.
  - *Email delivery status* (a step): counts of waiting, sent, failed, merged and capped emails per school and kind,
    and the last error text of failures; never an address, subject or body (CLAUDE.md). Answers "they never got the
    email" without reading anyone's mail.
  - *Version and health details* (small): build number, commit, applied migrations, email delivery mode, workers'
    heartbeat, on the Platform page only; `/health` stays a plain anonymous yes/no (no version for attackers).
  - *Error alerting* (a step): a new kind of error emails the platform admins, at most once an hour per kind, with
    the error id only (no personal data in the email). Depends on O4.
  - *Account look-up for "I can't sign in"* (a step, risky): a platform admin types an address and sees confirmed or
    not, locked out until, last link sent, memberships. The most common support call; but it's the one place that
    says whether an address has an account, so platform admins only, rate limited, every look-up recorded.
  - *Audit trail of money and timetable actions* (a milestone, about 3 steps): who recorded, waived or removed a
    payment, changed a price or discount, moved a class, changed rules or settings, shown like Member changes. "Who
    waived this fee?" is a real front office question. Like `MembershipHistory`: facts, written in the change's
    transaction, that school's admins only; any foreign key to users joins `HoldsNothing`.
  - *A runbook in `docs/`* (small): how to start, migrate, restore a backup, rotate SMTP secrets, what each worker
    does and what to do when it stops. Belongs to "Before production" too.
  - *Backups and a restore drill* (a step, before production): see "Before production".
  - *Metrics / OpenTelemetry* (Later): only worth it once there's a hosted place to send them.
  - *Feature flags* (left on purpose): settings like `Localization:Greek` already do this; a flag system adds code
    paths nobody tests.
  - *"View as" a person / impersonation* (risky; recommended: don't build): a platform admin seeing the app as
    Giorgos would see another school's fees and history, break the one-account privacy every rule protects, and any
    action taken would carry his name. The account look-up and logs answer most of the same calls.
  - Q1 Which to build: (A, recommended) error id, jobs' status, email status, version details, error alerting and
    the runbook with O4 as one "Support and logs" milestone (about 8 steps), and the audit trail as its own milestone
    later; (B) also the account look-up; (C) only the error id and jobs' status for now.
  - Q2 The account look-up: (A, recommended) not now: logs and email status cover most calls without a new way to
    learn who has an account; (B) build it, platform admins only, every look-up recorded.
  - Q3 Impersonation: (A, recommended) left on purpose, never built; (B) a read-only view with the person's consent
    each time, recorded: a milestone of its own, with its own security check.
- **O6. A cleaner, more modern look, with loading signs.** Some pages have grown crowded step by step (Members,
  Books, the timetable editor, the payment pages, My schedule at phone width), and nothing shows that a click is
  working while the next page loads. For a school: the office uses this all day, so every saved click counts.
  - Size: a step for the review, then a milestone of about 4–6 steps, one page group each.
  - (1) A review pass first, no changes: screenshots of every page in both languages at desktop and 390px, the
    cluttered ones marked with what to change; the owner picks which pages and how far.
  - (2) Loading signs. "Loading" here means three things: moving between pages (enhanced navigation: a thin bar at the
    top after a short pause), pressing Save (the button disables and shows a small spinner until the next page), and
    islands starting (a placeholder until live). All in `site.js`, delegated on `document`; Generate's "Working it
    out…" already does this one way.
  - (3) The refresh itself, page group by page group.
  - Depends on: O1, O4 and O5 first (owner, 30 Dec); before O2 and O3, which test and show the finished look.
  - Constraints: CSP (no inline scripts or `onclick=`), works without JavaScript (nothing only-live left dead),
    accessibility mustn't regress (`aria-busy`, reduced-motion for spinners, contrast, field errors still linked,
    `AssertErrorsLinked`), Greek words are longer (test at 320px in Greek), scroll boxes stay `position: relative`,
    Bootstrap 5 stays (no new UI library loaded from a new CDN without changing the CSP).
  - Q1 How far: (A, recommended) declutter the crowded pages and add loading signs, keeping today's Bootstrap look
    with a tidier palette and spacing: low risk; (B) also a new look of its own (colours, type, logo, cards): more
    "modern", touches every page, needs the guides' screenshots afterwards anyway; (C) loading signs only.
  - Q2 Who chooses the pages: (A, recommended) the owner picks from the review's screenshots; (B) the planner picks
    the five most crowded and the owner approves the list.
- **Order (owner, 30 Dec).** O1 security check (cheap, and reads the code before O4 changes it) → O4 + O5 "Support
  and logs" (makes every later QA finding easier to trace) → O6, the UI review and then the refresh → O2 personas,
  catalogue and browser tests, and O3 guides, after O1, O4, O5 and O6 (owner: they test and show the finished app,
  so they come last; O3's screenshots taken by O2's scripts) → the rest of "Before production" → online payments,
  last (owner, 30 Dec). The audit trail (O5) fits after O3 or after production, as the owner prefers.
- **Before production.** Going live needs work of its own besides O1–O6. Rough list, each a step unless marked:
  - hosting: where the app and SQL Server run (a VPS with Docker or a managed service), not LocalDB;
  - a domain and HTTPS, `Email:PublicUrl` set, `ForwardedHeaders:*` behind the proxy (or every visitor shares one
    address for rate limits);
  - Data Protection keys kept outside the container (otherwise every restart signs everyone out and breaks flash
    cookies and email links);
  - real SMTP with SPF, DKIM and DMARC on the domain, so school emails don't land in spam;
  - secrets only in environment variables or a vault; the platform admin's own password; demo data off
    (`SeedDemoData`); real rate limits (QA raises them);
  - backups of the database, kept elsewhere, and one restore drill written down (small, with the runbook from O5);
  - a privacy notice and terms (who holds a school's data, how long, how to ask for it or have it deleted; the
    school as controller and us as processor), and a cookie note (only necessary cookies today);
  - a way to answer "send me / delete my data" (export of one person's data; deleting an account that holds data
    isn't built: the never-confirmed clean-up only removes empty ones) — a milestone-sized item if done in the app;
  - monitoring: an uptime check on `/health` and error alerting (O5);
  - a final full QA run with real rate limits on the production-like setup;
  - **last: online payments** (owner, 30 Dec), then go live.
  - Q1 Hosting: (A, recommended) a small VPS in the EU running the existing Docker image with SQL Server: cheapest,
    we manage updates and backups; (B) Azure App Service + Azure SQL (EU region): backups and HTTPS handled, monthly
    cost higher; (C) decide later, at "Before production". Answer changes the backup, secrets and logging steps.
  - Q2 Data requests: (A, recommended) handled by hand from a runbook at first (a platform admin exports and deletes
    on request); (B) built into My account (download my data, close my account): a milestone, needed if many schools
    join.

## Later (ideas from the README)
- **Online payments**: parents and students pay the fee themselves; the office stops typing in card and cash payments.
  Owner (30 Dec): the very last milestone, after O1–O6, as the last step of "Before production" (in Next).
- ~~Real email delivery~~: done as the email notifications milestone (owner, 4 Dec; done 11 Dec).
- ~~Membership history~~ and ~~cleaning up never-confirmed accounts~~: done 28 Dec (see below).
- ~~Calendar export (iCal)~~: done 22 Dec (see below).
- ~~A school-wide calendar for admins~~: dropped by the owner 28 Dec (a calendar with every class would be too
  cluttered; the Timetable page already shows the whole week). Was: the office subscribes to the whole timetable (every room, every group) in its
  own calendar. Left out of calendar export on purpose: one person's feed is enough to start with, and a school-wide
  link carries every teacher's and group's times. Source: calendar export design (15 Dec), default 10.
- ~~Greek alongside English~~: done 15 Dec (see below).

## Decided / done
- **Small: the invite bar's copy button at 320px: done 30 Dec 2026.** In Greek the copy button's label wraps to two
  lines and overflowed the bar's fixed button height; `.invite-bar .btn-sm` now has a `min-height` (the buttons still
  match when it fits on one line). Source: membership history step 5 (28 Dec).
- **Membership history and cleaning up never-confirmed accounts: done 28 Dec 2026.** One milestone, two parts, six
  steps, all on 28 Dec. Design: `docs/plans/2026-12-28-membership-history-and-cleanup.md`. QA run
  `qa/reports/2026-12-28-run.md` (rounds 58–60 and five probes): no blocker, major or minor findings; H1 (Members said
  someone who removed themselves was removed "by" themselves), H2 (the People search cut off its own hint) and H4
  (Member changes didn't find "Last First") fixed, and the English turn-down message now says "turned down"; H3
  (Newer after a change made between pages needs a second press) is correct, nothing repeats or skips, no change
  (`docs/NOTES.md` section 13).
  - **Cleaning up never-confirmed accounts (steps 1–2).** An account whose address was never confirmed stayed for
    good, holding the address: a mistyped address at the front desk left a stranger's address in the database. Now
    it's removed after 14 days, with no reminder (Q1), nightly at 02:00 Athens time and once at install (Q2); the
    person just registers again. Never a confirmed account, never one holding data, never one with a live link.
    Owner (28 Dec): accepted that someone who registers another person's address can keep that sign-up from going by
    asking for a new link every 2 days (`docs/NOTES.md` section 12); the 14-day sentence approved. Source: email
    notifications step 9 (10 Dec); owner's choice (28 Dec).
  - **Membership history (steps 3–5).** Every request, approval, turn-down, removal, re-join and make admin for a
    person at a school is recorded, with who decided and when (step 3; what the rows already kept is filled in under
    "earlier changes weren't recorded one by one", Q4); each person has a History page linked from every list on
    Members (step 4); and Member changes lists the whole school's changes, newest first, 50 a page, searchable by
    name, word by word in any order (step 5). Owner's answers (28 Dec): that school's admins only (Q3); each turn-down
    keeps its own reason (Q5); both the per-person link and the school-wide list (Q6). Source: QA 8 Dec (B6 probes),
    owner's choice (28 Dec).
  - **Confirmed by the owner (29 Dec):**
    - each turn-down's reason is kept for good, as typed, with no way to correct or delete one, and future admins
      read their predecessors' notes; a possible later fix is a platform-admin "blank this reason" action and a hint
      under the Reject box (`docs/NOTES.md` section 13);
    - the Greek wording: «Ορίστηκε πρώτος διαχειριστής της σχολής» (first admin), «Ανατέθηκε ο ρόλος «Διαχειριστής»»
      (made admin), «από τη διαχείριση ({name})» (by {name}), «Αποχώρησε ως «{role}»» (removed themselves, on
      History and Member changes) and «Αποχώρησε στις {date}» (on Members; «Αποχωρήσατε στις {date}» on your own row);
    - "Removed themselves on {date}" in English on Members' Removed list, "They removed themselves on {date}" on a
      waiting request, and "Removed yourself on {date}" on your own row.
- **Calendar export (iCal): done 22 Dec 2026.** Teachers and students see their classes in their phone's calendar, so
  a moved class follows on its own and the office stops getting "what time is my class?" calls. One calendar per
  person across all their schools, each event naming its school, worded in their own language. Step 1, the calendar
  file and its download on My schedule, done 16 Dec; step 2, the personal subscription link (make new / turn off),
  done 20 Dec; step 3, QA and docs, done 22 Dec. Owner's answers (15 Dec): link plus download; per-class courses show
  only checked-in classes; no names in events; the card lives on My schedule. QA run
  `qa/reports/2026-12-22-calendar-run.md` (rounds 56–57, Greek and English): C2 (two changes in one minute gave the
  same `SEQUENCE`), C1 (a class changed today could appear earlier today, at a time or in a room it never had), C3 (the
  link without ".ics" sent the token to the sign-in page) and C5 (a browser saved the feed under the token's name)
  fixed. Design: `docs/plans/2026-12-15-calendar-export.md`. Source: README idea, owner's choice (15 Dec).
  - **Defaults chosen along the way, confirmed by the owner (29 Dec):**
    - a moved class's past is hidden: its series starts at the first meeting after its last change (even a room
      change hides the weeks before), since the timetable only knows the class's current time and room;
    - event identities end `@secretariart` (fixed, not the site's address, so a new address never duplicates events);
    - the wording «Λήψη για το ημερολόγιό σας» (the download button) and «Το πρόγραμμά σας: {link}» (in each event);
    - the link is deleted when a removal ends the person's last teacher or student role anywhere (joining again
      starts with no link); losing only Admin keeps it;
    - calendar apps may keep the feed for 15 minutes (`private, max-age=900`), so a change can take that long to
      show, on top of the app's own refresh;
    - a tiny race, left as it is: if a removal ending the person's last class role lands in the instant between
      "Make a link"'s check and its save, a link is left behind. It shows an empty calendar (the feed reads live
      memberships at every fetch), but it isn't deleted, so it would still work if they joined again;
    - C4, known: renaming a room, group, course or school changes the event's words but not its `SEQUENCE`, so a
      calendar app that compares it may keep an old name until the class's next change. Adding a "last changed"
      date to those four tables would close it.
- **Greek alongside English: done 15 Dec 2026.** Glossary agreed 11 Dec; step 1, groundwork and the switch, done
  11 Dec; step 2, account pages and form messages, done 14 Dec; steps 3–8 (student and teacher pages, the school's
  set-up admin pages, timetable, payment and platform admin pages, bell notices and emails in each person's language,
  then QA in both languages and switching it on) done 15 Dec. Greek is now on everywhere (`Localization:Greek`;
  `false` still turns it off). QA run `qa/reports/2026-12-15-run.md` (rounds 49–55, each in Greek then English):
  L12 (My account gave a 500 after sitting open a while; older than Greek, both languages) and L11 (a merged email
  didn't mark sentences in the other language) fixed; L8 (discount percentages «12.5%» on Greek pages), L9 (money
  boxes pre-filled with a point), L10 (a quoted reason cut on the bell left its «…» open), L3 (a missing space on
  check-in lists) and the wording findings L1, L2, L4–L6 fixed; L7 decided (below).
  - **L7, decided by the owner 15 Dec:** the rules summary's teaching hours read «Ώρες μαθημάτων Δευ–Σάβ, 09:00 έως
    21:00»; «ώρα μαθήματος» stays the word for one class.
  - **Step 8's decisions, taken overnight, confirmed by the owner (29 Dec):** the demo people's languages (Dimitra and
    Giorgos Greek, Eleni and Nikos English) are set on a fresh seed only, so existing dev and QA databases keep
    theirs; a settings file with no `Localization` section means Greek on; the demo bells are seeded in each
    person's language; a group with no teacher reads «Χωρίς ανάθεση καθηγητή» (the owner's words, 15 Dec;
    «Χωρίς καθηγητή» on timetable blocks); the Make admin button reads «Ανάθεση ρόλου διαχειριστή» (the owner's); and the QA wording fixes «όσοι
    επηρεάζονται», «ακυρώστε την», «{0} μαθημάτων την εβδομάδα», «όσο το δυνατόν συντομότερα», «δεν μπορούν», and a
    discount's scope as a phrase («για το μάθημα X» / «για το πακέτο μαθημάτων X» / «για όλα τα μαθήματα»;
    English unchanged).
  - **Earlier steps' choices, all confirmed by the owner (29 Dec).** Owner's decision in step 2 (14 Dec): an email to an existing account (already registered, password
  reset, the link sent again) is in the account's saved language, otherwise the page's; still to confirm on QA:
  "κωδικός πρόσβασης", "Διατήρηση της σύνδεσης", roles as quoted labels («Σπουδαστής»), "δικαιώματα διαχείρισης" and
  the organisation types' Greek names. Step 3 ran overnight; its defaults, for the owner to confirm: Home greets in
  Greek with no name ("Καλώς ήρθατε", "Γεια σας"); "per class" is "ανά ώρα μαθήματος" (the glossary's price row
  changes from "ανά μάθημα"; step 5's price pages follow); fees billed before step 3 are converted so they read in
  Greek too (unlike the plan's default 8), except those whose course was renamed since; a list of Greek words
  outside the glossary (listed in `docs/NOTES.md` section 10, "Step 3"); and the week grid, roster and role badges follow
  the page's language on admin pages too, so admin pages are mixed in Greek until step 5. Step 4 also ran overnight;
  its defaults, for the owner to confirm: «ώ.» and «λεπ.» for short durations; "Αφαιρέθηκε στις {date} από τη
  διαχείριση ({name})" (no gendered pronoun); «χωρίς ανάθεση καθηγητή» for a group with no teacher (was «χωρίς ανάθεση διδασκαλίας», the owner changed it 15 Dec); «Το άτομο
  αυτό» / «το άτομο» for a person; «Δικαιώματα διαχείρισης» for Make admin; "{name}: …" when a typed name starts a
  sentence; «κατειλημμένες θέσεις»; «Με λίγα λόγια» for "In short"; slot choices «στο τέταρτο της ώρας / στη μισή
  ώρα / στην ακέραιη ώρα»; Greek placeholder examples («Α΄ έτος», «Μαύρο κουτί», «Απογευματινό»); «Ώρες μαθήματος» in
  the rules summary; «σε άλλον οργανισμό» (`docs/plans/2026-12-11-greek.md`, "Decisions during step 4"). Step 5's, for the owner to
  confirm: the Books search finds a fee by its words in either language; old drafts convert only their two fixed
  reasons (the rest stay English until the next Generate, and old group labels keep "(group B)"); the name check showed
  " via SecretariArt" in English until step 7 (now in the page's language); and a list of Greek words outside the glossary ("Decisions during
  step 5"). Step 6's, for the owner to confirm: a notice is worded once, when made, in its reader's language then,
  and stores that language; Greek lists of classes use «·»; a moved class reads «… μεταφέρθηκε. Πριν: … Τώρα: …»;
  emails are no longer cut (a long turned-down reason goes whole); and Greek words outside the glossary ("Decisions
  during step 6"). Step 7's, for the owner to confirm: an email's language travels inside the stored email (older
  ones English, and a queued one keeps its language even if Greek is switched off); a merged email's frame follows
  the newest change; the old office address's note is in the acting admin's language; the turn-off page and the
  sender shown on Settings follow the page's language; the sender reads «{School} μέσω SecretariArt»; and Greek
  words outside the glossary ("Decisions during step 7"). Most staff and families at a Greek school work and read in Greek; today every page, bell notice and email is English, so parents phone the office to
  ask what a fee reminder means and some teachers won't use the app at all. Everyone chooses Ελληνικά or English;
  pages, messages, notices and emails follow; dates and amounts read the Greek way; what a school typed stays as
  typed. Eight steps: groundwork and the switch, account pages and form messages, student and teacher pages, admin
  set-up pages, timetable and payment pages, bell notices per person, emails per person, then QA in both languages
  and docs. Owner's decisions (11 Dec), Q1–Q7 all A: a switch on every page, saved on the account; the device's
  language until they choose, saved at registration; emails and bell notices in each person's own language; older
  notices stay as written; polite "εσείς", emails open "Γεια σας," with no name; role nouns avoided in sentences,
  the general form in lists; the owner corrects the glossary before step 1, then reads each step's pages in Greek on
  QA before it's committed. Design: `docs/plans/2026-12-11-greek.md`. Source: README idea, owner's choice (11 Dec).
- **Email notifications: done 11 Dec 2026.** Before it, only a password reset and "you were removed" were emailed,
  and both were only saved as files; everything else sat under the bell, which people only see when they sign in.
  Ten steps: real delivery by SMTP, an outbox with retries, one email layout (HTML and plain text), an email for every
  notice about yourself, email settings with one-click unsubscribe, grouping with night-time waiting and a daily
  limit of 20 per person and school, the missing notices (requests decided, the overdue notice), the school as
  sender (with an office email for replies), email confirmation before sign-in, then QA and docs. QA run
  `qa/reports/2026-12-11-run.md` (rounds 44–48): E1 (Reject on a request already handled gave a bare 400), E2
  (organisation request emails said "Sent by SecretariArt for {Org}"), E3 (the "Email settings" link lost its place
  through sign-in) and E4 (a dangling `aria-describedby`), all fixed and retested. Owner's decisions: Q1–Q6 all A
  (9 Dec); an email's text cleared after 30 days, the full address under every button, a two-line footer, the look
  as built, a 60-a-minute limit on admin actions that notify people, and one cancelled-check-ins notice per student
  and school for each action (10 Dec). Design: `docs/plans/2026-12-09-email-notifications.md`. Source: owner (4 Dec).
  - **Owner's decisions (taken overnight 10–11 Dec, confirmed by the owner as built on 11 Dec):**
    - Leaving a school and becoming an admin (and also an approved request and a changed office email) are never
      held back by the daily limit and don't count towards it: they're rare and can warn of a takeover. Payment
      emails and turned-down requests do count.
    - Class changes, changes to the groups you teach and cancelled check-ins are grouped into one email (within
      `Email:GroupMinutes`, 10 minutes).
    - A waived charge's email can be turned off; a removed payment's is always sent.
    - Email settings are one box per kind of email, in one list per person for all their schools.
    - Turn-off links never expire, and keep working after an email change.
    - Former students who still owe get the overdue email too (their bell says when they left).
    - A due date moved to a later date earns one new overdue notice (one moved into the past gets none).
    - A turned-down email gives the admin's reason, not when they may ask again.
    - The decision emails link to Home (someone turned down has no school page).
    - Changing the office email tells the school's other admins (bell and email) and sends the old address a note.
    - Names that could pass for a website or for SecretariArt are flagged on the platform approval page, not refused.
    - A password reset confirms the address, signs the person in and lands on My account with "Check your name and
      phone number" (they may have been typed by a stranger who started the account).
    - Sign in's lockout message ("Too many failed attempts…") stays as it is, although it tells anyone who tries
      five wrong passwords that the address has an account (kept on 3 Dec, confirmed 11 Dec; question closed).
    - Never-confirmed accounts stay for good for now; cleaning them up stays in Later, not picked (11 Dec).
  - **Question closed (owner, 29 Dec):** turned-down requests count under the 20-a-day limit, with no tighter limit
    of their own.
- **B6 (remove a member): done 8 Dec 2026.** Eight steps: the Removed status and a student's side, a teacher's side,
  the remove page, the bell and email, coming back through the invite code, make admin, removing an admin (never the
  last), then QA and docs. QA run `qa/reports/2026-12-08-run.md` (rounds 39–43): R1 (a removed student's payments page
  offered Change enrolments and discounts) and R2 (your own Remove page said "they") fixed afterwards; W6 retest fixed.
  Owner's decisions in step 8: anyone ever removed as a student can still be given a one-off charge, with no time
  limit (the bell says when they left); discounts only for current students; forms the service would refuse are
  hidden; removing yourself still sends the email; the Removed list shows only people removed now (history is a
  later item). Design: `docs/plans/2026-12-04-remove-member.md`. Source: QA B6 (1 Dec), owner's decisions.
- **Milestone 8 (plain messages): done.** Step 1 (refusals under their field on the setup pages), step 2 (payment
  and organisation pages, the charge cards' refusals through a redirect), step 3 (our own wording, including B15).
  QA run `qa/reports/2026-12-03-run.md` (round 38): W1–W5 fixed afterwards, with a typo and plural pass. Design:
  `docs/plans/2026-12-03-plain-messages.md`. Source: owner's decision (2 Dec), QA.
- W4: a named discount applies to a fee at most once. The same discount on everything and on one course is refused
  either way round; on a course and on a bundle both can stand (a fee is one or the other). Source: QA W4.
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
- The class form's live "rights lost" check (someone stops being an admin while the form is open): QA'd in round 43
  once B6 made it reachable (8 Dec, nothing saved); it also has a component test (22b). Source: QA 2 Dec, 8 Dec.
- On SQL Server the hourly reminder run holds its claimed charges until it commits, so recording a payment on one of
  them can wait a few seconds while the run renders its emails. Committing every N charges would shorten it.
  Source: code review, email step 4 (10 Dec).
- My schedule at phone width (390px), from before the calendar export: axe reports heading-order (the week's agenda
  goes from the page's h1 straight to h3 day headings) and the red clash text in the agenda at 3.85:1 contrast
  (#dc3545 on #fde8e6, below 4.5:1). The crawl runs axe at desktop width only, so it doesn't count them.
  Source: calendar step 1 browser check (16 Dec).
