# Calendar export (iCal) (15 Dec 2026; done 22 Dec)

**Status: done 22 Dec (step 1 8201928, step 2 c5a0f08, step 3 QA + fixes).** The owner picked this from BACKLOG "Later" on 15 Dec. This plan follows
the four product answers below (Q1–Q4); everything else is a technical default the owner can overrule.

Source: README idea (BACKLOG "Later"), the owner's choice (15 Dec). Comes after Greek alongside English (done, b0ee438).

## Problem for a school
Students and teachers live by their phone's calendar, not by a web page they have to sign in to. At a drama school
the week is a puzzle: Giorgos has Acting I on Tuesday and Voice on Thursday; Dimitra teaches at Athens on Monday and
Wednesday and takes ballet at Patras on Tuesday evening. Today each of them has to open SecretariArt and copy their
classes into their calendar by hand, and when Eleni moves a class the copy is wrong until they notice the bell or the
email. The front office gets the "what time is my class again?" calls this app was meant to stop.

After this milestone:
- Giorgos taps "Add to my calendar" once on My schedule. His Athens classes show up in his phone's calendar, every
  week of the term, in the right room, and in Greek because Greek is his language.
- When Eleni moves his Tuesday class, his phone's calendar follows on its next refresh, with no duplicate left behind.
- Dimitra gets one calendar with both schools: the classes she teaches at Athens and the ballet she takes at Patras,
  each naming its school. Her phone shows the Tuesday 18:00 clash the way it shows any other overlap.
- Nikos at Patras doesn't do anything. Neither school learns anything new about the other.

## What's there today (read from the code)
- **The week:** `ClassSession` is a group, room, day and start–end that happen every week of the term. A term is
  `OrganizationRules.TermStarts`/`TermEnds`, and both can be empty (an all-year school). `rules.InTerm(date)`
  tells whether a date counts.
- **One person's classes, all schools:** `ScheduleService.GetPersonalAsync(userId)` already returns the classes someone
  teaches and attends across all their schools (`Live()` memberships only, so a removed or pending member gets nothing),
  with the school and any personal clash. My schedule is built from it.
- **Per-class courses:** students check in to dated classes (`Booking`: session, date, `CancelledAt`), up to
  `PaymentDefaults.BookingDaysAhead` (28) days ahead. `BookingService.GetUpcomingForStudentAsync` lists them.
- **Times:** everything is school time (`SchoolTime`, Europe/Athens).
- **Signed tokens and anonymous endpoints:** `EmailTurnOffTokens` (Data Protection) and `EmailEndpoints` (anonymous;
  the token is the only authority) are the pattern for a link that works without signing in.
- **Copy a link:** the `CopyLinkButton` island (used for invite links) already exists.
- **Rate limits:** the named policies count posts only (`RateLimiting.Action`). A calendar feed is read with GET, so it
  needs a policy of its own that counts reads. The rejection log writes `Request.Path`, which would contain the token.
- **Logging:** `Microsoft.AspNetCore` logs at Warning, so the request lines that would show the path aren't written by
  default. A deployment that turns them up would write tokens to its logs (see "Rules it touches").

## Proposal

### Technical defaults (say if you disagree, otherwise no answer needed)
1. **One calendar per person, covering all their schools and roles.** That's Dimitra's teaching at Athens and her
   studying at Patras in one feed. Each event names its school, so nothing is mixed up. Not chosen: one feed per
   school. It would mean more links to manage, and Dimitra wants one calendar. A person with no live membership gets
   an empty calendar, not an error.
2. **Weekly classes are one repeating event each** (`RRULE:FREQ=WEEKLY`), not one event per date. The phone shows "repeats
   every Tuesday", and the feed stays small. The series starts at the first meeting on or after the later of the
   term's start and four weeks ago, so last month stays visible. It ends at the term's end (`UNTIL`, in UTC as RFC 5545
   requires). **All-year school (no term end):** the series runs 26 weeks ahead from today and is moved forward on
   every refresh. A copy left behind on a phone, after the link is turned off, then runs out by itself instead of
   repeating forever. A term starting later: the series starts on its first day. The term's dates are the only
   exceptions today. School holidays aren't in the model, so there's no `EXDATE`, and holidays stay out of scope.
3. **Times carry the Athens zone**, with an embedded `VTIMEZONE` for Europe/Athens (EET/EEST, changing on the last
   Sunday of March and October). Phones abroad show the class at the right local hour, and the change to summer time
   doesn't shift a class by an hour.
4. **Stable identities:** a weekly class is `UID:class-{sessionId}@{host}` and a check-in is
   `UID:checkin-{bookingId}@{host}` (host from `Email:PublicUrl`). Moving a class or changing its room updates the same
   event. A class taken off the timetable, a cancelled check-in or a school the person left simply isn't in the next
   refresh, so the phone removes it. `LAST-MODIFIED` comes from `ClassSession.UpdatedAt`, and `SEQUENCE` from its
   ticks. **A class a person both teaches and attends** (possible at one school) appears once, as teaching.
5. **Words in the person's saved language** (`ApplicationUser.Language`, else English, never the request's). Calendar
   apps fetch without a cookie, and the download follows the same rule so both say the same thing. What a school typed
   (course, group, room, school names) stays as typed. The calendar's name is "SecretariArt: My classes" / «SecretariArt:
   Τα μαθήματά μου», with no person's name. All words are in `.resx` in both languages (`ScheduleText` `Calendar.*`).
6. **A small hand-written iCal writer** (`Services/Calendar/ICalWriter.cs`, about 150 lines). It does text escaping
   (`\`, `;`, `,`, new lines), drops control characters, folds lines at 75 *octets* without splitting a Greek letter
   (two bytes each in UTF-8), and uses CRLF line ends. We only *write* calendars: a handful of properties, one fixed
   time zone. **Not chosen as a runtime dependency: Ical.Net** (5.2.4 on NuGet, MIT, maintained by ical-org, about
   41 M downloads). It's a sound library, but it's mostly a parser and recurrence engine we don't need, it brings in
   more dependencies than we use, and every package is one more thing to watch for advisories (CLAUDE.md pins
   versions for exactly that reason). **We use it in the tests only:** the tests parse our output with Ical.Net and
   expand the recurrences. That checks our writer against an independent reader, and the dates it gives must equal
   the in-term dates `BookingService` works out. The developer runs `dotnet list package --vulnerable
   --include-transitive` after adding it.
7. **The secret link** (with Q1 A): `GET /calendar/{token}.ics`. The token is 32 random bytes (base64url, 43
   characters) in a new table `CalendarFeed` (UserId as key, Token with a unique index, CreatedAt; migration). It's per
   person, so there's no `OrganizationId`, like `EmailPreference`. The token is stored as it is, so My schedule can show
   the link again when Dimitra adds it on her laptop too (Google Calendar shows its own "secret address" the same way).
   Storing only a hash would mean making a new link, which breaks her phone's copy. Anyone who can read the database
   can already read every timetable, so the stored token adds nothing to what they'd learn.
   - **Make a new link** replaces the token. **Turn off** deletes the row. The old link then answers 404, which
     looks the same as a token that never existed. Nothing tells whether an address or an account exists, since the
     link takes no address.
   - **Removed from a school:** the link stays, because it belongs to the person. That school's classes leave the
     feed at the next refresh, because the feed is built from `Live()` memberships every time. Rejoining brings them
     back. B6 needs no new rule.
   - **Password change or reset:** the link is kept, because a reset would otherwise silently empty everyone's phone
     calendar. My schedule's card says "if you think someone else has this link, make a new one". (Owner may overrule;
     not asked, as it changes one line.)
   - **The link is never emailed** and never put in a notification.
   - **The endpoint** is anonymous (`AllowAnonymous`), GET and HEAD only, no antiforgery (nothing changes), and it
     answers `text/calendar; charset=utf-8` with `Cache-Control: private, max-age=900`, `X-Robots-Tag: noindex`
     and `Referrer-Policy: no-referrer`. The page that shows the link sends `Cache-Control: no-store`.
   - **Rate limit:** a new policy `CalendarFeed` that counts reads, partitioned by the token. Google and Apple fetch
     from shared servers, so a per-IP limit would let one busy provider address lock out other people. The policy
     allows 60 reads an hour per token, far above any calendar app's refresh. Requests with an unknown token share a
     per-IP window (30 a minute), so a guessing script, pointless against 256 bits, can't keep the database busy.
     The global flood guard still applies.
   - **Never log the token:** the rate limiter's rejection log writes `/calendar/…` with the token cut out, and a test
     checks this. `docs/NOTES.md` warns that raising `Microsoft.AspNetCore` logging to Information writes request
     paths, and so tokens.
   - **The feed holds nothing beyond what's needed:** no other person's name (see Q3), no student lists, no email
     addresses, no prices.
8. **One-off download** (`GET /schedule/calendar.ics`, signed in, from the person's own session) gives the same events
   as a file to import. It's for people who don't want a link that lives outside the site, and it's what QA can test
   on a phone without a public address. It's a snapshot: a later change doesn't follow it, and the page says so.
9. **Text in each event** (with Q3 A): `SUMMARY` "Acting I · A", or "Teaching: Acting I · A" / «Διδασκαλία: Acting I ·
   A» for a class you teach. `LOCATION` "Studio 2, Athens Drama School". `DESCRIPTION` holds the school and a link
   to My schedule (`Email:PublicUrl` + `/schedule`; the request's host in Development). No clash note: the calendar
   shows the overlap itself, and B7 stays as decided.
10. **Admins' school-wide feed: not now.** It goes to BACKLOG "Later". An admin who also teaches or studies gets their
    own classes like anyone.
11. **Out of scope:** school holidays and one-off cancellations (not in the model), reminders and alarms (each phone
    sets its own), availability in the calendar, a "last read by a calendar app" display, CalDAV or two-way sync, and
    pushing changes (calendar apps poll: Google every 8–24 hours, Apple and Outlook more often). Because of that
    polling, the page says the bell and emails remain how you hear about a change at short notice.

## Rules it touches
- **Cross-organisation privacy:** the feed is the person's own, so Dimitra seeing both schools in it is what My
  schedule already shows her. No school sees anything of another, and the feed never names another student. A
  per-class student's feed shows only their own check-ins (Q2 A).
- **Sign-in everywhere:** the one exception is the feed URL, where the token is the only authority, as with the email
  turn-off link. It reads, never writes, and reveals nothing for an unknown token.
- **Billing:** untouched. Check-ins are only read.
- **`ScheduleChecker`:** untouched. The feed shows the timetable as stored.
- **Notifications:** none new. A change to a class already sends its bell and email, and the feed follows on its own.
- **`BookingService.CancelUpcomingAsync`:** check-ins it cancels drop out of the feed with no extra code, because
  cancelled check-ins are filtered.
- **Languages:** every word in both `.resx` files. The "no English left" detectors read the new card on My schedule
  (and the feed's text, in a test of its own).
- **Rate limits / CSP:** a new policy (above). The `webcal://` link is a plain `<a href>` and copying uses the existing
  island, so there's no inline script.

## Steps
Each step comes with its tests, then reviewer and security on the diff. S is about a day of developer work and
review, M two to three days.

1. **The calendar itself and the download (M).** `ICalWriter` (escaping, folding, CRLF, VTIMEZONE), `CalendarService`
   (`BuildAsync(userId)`: `GetPersonalAsync` + rules + the student's live check-ins → events, worded in the person's
   saved language), the signed-in `GET /schedule/calendar.ics`, a "Download for your calendar" link on My schedule,
   `Calendar.*` words in both languages, and Ical.Net added to the test project only. Tests:
   - writer: escaping, Greek folded at 75 octets and never mid-letter, CRLF, `UNTIL` in UTC across the October clock change;
   - parsed with Ical.Net, Giorgos' expanded dates equal the in-term dates (term start and end, a term starting next month, the 26-week all-year window);
   - Dimitra's feed has both schools, with the Athens classes marked teaching;
   - a removed member's school is gone;
   - a per-class student sees only check-ins, and a cancelled one is gone;
   - a moved class keeps its UID;
   - Greek for Giorgos, English for Eleni;
   - no other person's name or address in the file.

   **As built (16 Dec), defaults the coordinator chose after review, for the owner to confirm:**
   - *Nothing before a class's last change.* A weekly series starts no earlier than the school date the class was
     last changed (`ClassSession.UpdatedAt`), and a past check-in dated before that, or on a day the class no longer
     meets, is left out. A class moved today would otherwise show its last four weeks at the new time. The cost: a
     room-only change hides the past weeks too. Wrong times are worse than missing past ones.
   - *SEQUENCE and LAST-MODIFIED rise whenever an event's dates change* (RFC 5545 3.8.7.4): the latest of the class's
     `UpdatedAt`, the school's rules' `UpdatedAt`, and the day the four-week (or 26-week all-year) window last moved
     the series' first (or last) date. That day is exact, not "the start of the week": the window moves the first
     date on the class's own weekday, not on Mondays. Minutes since 2020, so it stays a 32-bit number. A download
     later the same day gives the same SEQUENCE.
   - *UIDs have a fixed end*, `class-{id}@secretariart` and `checkin-{id}@secretariart`, so a change of
     `Email:PublicUrl` doesn't duplicate everyone's events. The link in DESCRIPTION still uses `Email:PublicUrl`.
   - The card shows only when the file would hold something (`ICalendarService.HasEventsAsync`, the same rules as
     the file): not for a per-class student with no check-in yet, nor when every term is over.
   - Admin-typed names lose invisible format characters (U+202E, U+200B…) and Unicode line separators.
2. **The subscription link (M).** The `CalendarFeed` table (migration), the anonymous `GET/HEAD /calendar/{token}.ics`,
   the `CalendarFeed` rate limit policy that counts reads, response headers, the token cut out of the rejection log,
   and on My schedule a "Your classes in your calendar" card: turn on, copy (`CopyLinkButton`), "Open in calendar
   app" (`webcal://`), short Google, Apple and Outlook instructions, make a new link and turn off (`data-confirm`),
   working without JavaScript. Tests, integration through the real forms:
   - an anonymous fetch works, and needs no cookie;
   - after a new link the old one is 404, and after turning off it's 404, the same as a made-up token;
   - removed from a school, that school's classes are gone and the link still works;
   - a Greek person's feed is Greek whatever the fetching client's Accept-Language;
   - the rate limit counts GETs per token, and unknown tokens per IP;
   - the log never holds the token;
   - the "no English left" detector reads the card;
   - the forms share My account's sign-in limit.

   **As built (20 Dec), decisions not in the plan above, for review.** Items marked *(coordinator, for the owner)*
   were decided after review and security on 20 Dec; the owner may overrule them.
   - *The token is stored as it is* (as planned). The column compares byte by byte on SQL Server
     (`Latin1_General_BIN2`, set in the migration), since a base64url token's case is part of it, and the service
     compares the token it found in full again (fixed time) in case a column ever ignores case. Anything not shaped
     like a token (43 characters of `A–Z a–z 0–9 - _`) isn't looked up at all.
   - *Make a new link / Turn off post to endpoints* (`/schedule/calendar-link`, `/schedule/calendar-link/off`,
     `Extensions/CalendarFeedEndpoints.cs`), not to My schedule's own forms, so their rate limit doesn't cover My
     schedule's check-ins. Plain forms, so they work without JavaScript. If a second tab turns the link off at the very
     moment a first link is being made, the press says "changed in another window, try again" rather than claiming a
     link; any other database failure (an account deleted meanwhile) is not hidden. Make refuses, with words of its
     own, anyone with no live teacher or student role (an admin only, or a tab left open after their last removal).
     *Residual:* a Make pressed in the same instant as that last removal can pass its check just before the removal
     commits and save just after it, leaving a link for someone with no classes (an empty calendar, gone at their next
     removal, or they can turn it off once back). Closing it would mean Make taking the removal's lock too; not done.
   - *(coordinator, for the owner) Their limit is per person:* a new policy `CalendarLink` (`RateLimits:CalendarLink`,
     10 presses in 10 minutes), not the per-address sign-in limit the plan named. Pupils at one school share an address,
     and these buttons need a signed-in person anyway.
   - *(coordinator, for the owner) The feed's limits are counted in the endpoint* (`CalendarFeedLimits`), not by a
     rate limiter policy, which decides before the endpoint and can't wait for the database. In order: an address
     that has used up its tries at unknown tokens (`RateLimits:CalendarFeedUnknown`, 30 a minute) gets 429 with no
     database look-up at all, its real links included, until its window frees up; a token that isn't anyone's counts
     against its address and gets 404; a real link counts against itself, keyed by its owner
     (`RateLimits:CalendarFeed`, 60 an hour). Only real links get a counter, so made-up tokens can't fill memory, and a
     real link is never counted as unknown. The global per-address flood guard leaves the feed endpoint alone (marked
     with metadata, so any other address under `/calendar/`, or a POST to the feed's, is still guarded): calendar
     apps fetch from a few shared servers (Google's, Apple's), and the feed's own limits are bounded. The cost: a
     provider address that also fetches many turned-off links can be refused for its live ones for up to a minute.
   - *The 404 is the site's ordinary 404 page*, the same for a turned-off, replaced or made-up token, apart from its
     fresh antiforgery token and the address asked for (the language switch comes back to it). `X-Robots-Tag:
     noindex` and `Referrer-Policy: no-referrer` are on the 404 too. `SecurityHeaders` now keeps a response's own
     `Referrer-Policy` instead of overwriting it with `same-origin`.
   - *Cache:* the feed answers `Cache-Control: private, max-age=900` (the plan's default 7, not `no-store`). My schedule
     sends `no-store` whenever it shows a link.
   - *The card shows for someone with a link even when the calendar would be empty* (a term that's over), so they can
     still turn it off; the download part shows only when the file has events, as in step 1.
   - *(coordinator, for the owner) The link goes with the last class role.* When a removal leaves someone teaching or
     studying nowhere (`MembershipService.RemoveAsync`, in its transaction), their link is deleted: they could no
     longer open My schedule to turn it off, and coming back later must not revive an old link that may have leaked.
     They start with none. Removed from one school of several, or losing only an admin role, the link stays and that
     school leaves the feed. Each such removal first takes a lock on the person's link row, so two removals of the
     same person at two schools at once can't each miss the other. Removal is the only way a live teacher or student
     role ends (turning down applies to pending requests; an organisation is rejected only while pending; deleting an
     account deletes the link with it).
   - *Copy* reuses `CopyLinkButton` with new optional parameters (the page's own words, `LiveOnly` so nothing renders
     until it can work, a class and `aria-describedby`); Members is unchanged apart from `data-live="on"` once live.
     Without JavaScript the link is in a read-only box to copy by hand.
   - *Product names* ("Google Calendar", "Apple Calendar", "Outlook") are marked `lang="en"` in both languages; the
     instructions name no menu paths that change between versions, and nothing about the site's address (Google can't
     reach localhost, but that's for QA to know, not the card).
   - *Logging:* the rejection log line writes `/calendar/…` (see step 3 for what else could record a token).
3. **QA, docs (S).** QA rounds in Greek and English. Download on a phone and open it in its calendar. Subscribe from
   a desktop calendar (Outlook, Thunderbird or Apple Calendar) to the QA app on :5200. Move a class, refresh, and check
   there's no duplicate. Turn off. Google Calendar can't reach a localhost address, so subscribing from Google is
   checked once the app has a public address. Then `docs/NOTES.md` (why hand-written, why a stored token, logging
   warning), CLAUDE.md domain rules, the README, `qa/TESTER.md` and BACKLOG.
   - *Logging warning for `docs/NOTES.md` (from step 2's security review):* the app's own lines never hold a token,
     but three things outside them would write the feed's address, token and all: request logging scopes
     (`RequestPath`, printed by any logger with `IncludeScopes` on, JSON console loggers included), raising
     `Microsoft.AspNetCore` to Information (request start and finish lines), and a reverse proxy's access log (nginx,
     IIS, a cloud load balancer). A deployment should leave these off, or scrub `/calendar/…` paths, or treat its logs
     as holding everyone's links.

   **Step 3, QA fixes (22 Dec).** From `qa/reports/2026-12-22-calendar-run.md` (C1–C5). Defaults the coordinator
   chose, for the owner to confirm:
   - *C2, SEQUENCE counts seconds since 2020-01-01 UTC* (was minutes), so two changes of dates in one minute each
     raise it. Still a 32-bit INTEGER until 2088; values already sent (minutes) only jump up, so it keeps rising. Still
     the latest of the class's `UpdatedAt`, the rules' `UpdatedAt` and the window-slide day. Two changes in the same
     second would still tie (not reachable by hand).
   - *C1, "nothing before the class's last change" is the moment, not the day.* A weekly series starts at the first
     meeting (on or after term start and four weeks back) whose start, in school time, is after the class's
     `UpdatedAt`: moved at 18:28 to 09:00 today, it starts next week; moved at 08:00 to 09:00 today, today's 09:00 is
     in. A check-in for a class that started before the class's `UpdatedAt` is left out the same way.
   - *C3, any other address under `/calendar/`* (the link without `.ics`, a trailing `/`, anything) answers the same
     ordinary 404 anonymously, any method, with `noindex` and `no-referrer`, never a redirect to sign-in with the
     token in `ReturnUrl`. Not counted with the unknown tokens (`CalendarFeedUnknown`): apps that trim `.ics` fetch
     from shared provider addresses and would use up that budget, getting the address's real feeds refused. It carries
     no `FeedEndpoint` mark, so the global flood guard covers it.
   - *C5, the feed sends `Content-Disposition: inline; filename="secretariart-classes.ics"`*, the download's name
     (`CalendarService.FileName`, shared), so a browser that saves it never names the file after the token.
   - *C4, known, not fixed:* renaming a room, group, course or school changes LOCATION, SUMMARY or DESCRIPTION but
     not SEQUENCE or LAST-MODIFIED, because none of those tables tracks an `UpdatedAt` (only `ClassSession` and
     `OrganizationRules` do), and no column was added just for this. Most calendar apps replace a subscribed
     calendar's events on every refresh anyway; one that compares SEQUENCE may keep an old name until the class's
     next change. Adding `UpdatedAt` to those four tables would close it, if the owner wants.

## QA probes this makes possible
- **Moves follow:** subscribe as Giorgos, move Acting I A from Tuesday to Wednesday as Eleni, then refresh. The
  class has moved, with no Tuesday copy left behind. Change only its room and check the location changes.
- **Dimitra's two schools:** one calendar, with Athens teaching and Patras ballet each naming its school, and the
  Tuesday clash showing as an overlap.
- **Removal:** remove Dimitra as a student at Patras. Her ballet is gone on the next refresh, and Athens stays.
- **Per-class:** check in to two Contemporary classes and cancel one. Only the other shows.
- **Term edges:** the last event falls on the term's last teaching day, and a class in late October keeps its hour
  across the clock change.
- **Link hygiene:** make a new link, and the old one is 404. Turn off, and it's 404. A made-up token gives the same
  404 in about the same time. The page source and response headers don't cache the link.
- **Greek:** Dimitra's Athens events read «Διδασκαλία: …», and her calendar is named «SecretariArt: Τα μαθήματά μου».
  Course names stay as typed. Eleni's (English) download is in English.

## Questions for the owner
**Answered by the owner 15 Dec: all four as recommended (Q1 A link + download, Q2 A checked-in classes only,
Q3 A no names, Q4 A a card on My schedule).**

Four product calls. Everything else above is a technical default.

**Q1. How do people get their classes into their calendar?**
- **A (recommended): a personal subscription link, plus a one-off download.** The phone keeps itself up to date, so
  a moved class follows without anyone doing anything, and the download is there for people who don't want a link.
  Trade-off: anyone who gets hold of the link can see that person's class times and rooms until they make a new one.
  That's the same deal Google Calendar's own "secret address" offers.
- B: download only. Nothing lives outside the site, but the copy goes stale at the first change, which is the
  "what time is my class?" problem again.
- C: link only. One thing to explain, but no option for people wary of links.
- Why it matters: it decides whether step 2 is built at all.

**Q2. For courses paid per class attended, which classes go in a student's calendar?**
- **A (recommended): only the dated classes they've checked in to.** The calendar shows where they've said
  they'll be. A cancelled check-in disappears, and checking in adds the class at the next refresh.
- B: every weekly class of their group, whether checked in or not. It's a reminder that a class is on, but the calendar
  fills with classes they don't plan to attend, and per-class students often come every other week.
- C: both, with the weekly ones marked "not checked in". It's complete, but it's two events at the same hour for
  every class they do attend.
- Why it matters: it changes what step 1 reads, and how Dimitra's Contemporary classes at Patras look.

**Q3. What does each event say?**
- **A (recommended): course and group, room, school, "Teaching:" on your own classes, and a link to My schedule. No
  teacher's name.** The feed is often fetched and kept by Google or Apple, so it should carry no one else's
  personal data. The teacher is one tap away on My schedule.
- B: A plus the teacher's full name on students' events. It's handy, but every student's calendar provider then holds
  the teacher's name.
- Why it matters: it's the one place where another person's data could leave the site.

**Q4. Where do people find it?**
- **A (recommended): a card at the bottom of My schedule**, holding the download, the link, copy, "Open in calendar
  app", the short instructions, and make new / turn off. It sits next to the classes it exports, and people who have
  no classes (admins only) don't see it.
- B: on My account, beside email settings. Account settings stay in one place, but it's further from the schedule,
  and admins with no classes see a feature they can't use.
- Why it matters: it decides which page step 2 changes and which "no English left" detector reads it.
