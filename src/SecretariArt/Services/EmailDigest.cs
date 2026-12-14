using System.Text.Json;
using SecretariArt.Models;

namespace SecretariArt.Services;

// Email notifications step 6: the emails the outbox writes itself, from what the queued rows say (their EmailContent),
// and the times it sends at.
//   Merge:    several class changes to one person at one school, in one email (owner, Q2 A).
//   Overflow: the one email that says the day's limit is reached and the rest are under the bell (plan, default 10).
//   Daytime:  a payment email made at night waits until 08:00 school time (plan, default 9).
public static class EmailDigest
{
    // Payment emails made from this hour until 08:00 school time wait for the morning.
    public static readonly TimeOnly NightStarts = new(22, 0), MorningStarts = new(8, 0);

    // At most this many emails a day to one person from one school (counted in school days, midnight to midnight
    // Europe/Athens), then one Overflow email; anything more that day is Capped, never sent. The pages that notify
    // people are rate-limited per admin (NotifyingChanges, a minute's worth of posts), but a mistake or a stolen
    // admin session could still email a school's families all day: this caps what each person gets. Leaving a school
    // and becoming an admin are never held back and don't count (NotificationEmails.GoesPastTheLimit).
    public const int DailyLimit = 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(EmailContent content) => JsonSerializer.Serialize(content, Json);

    public static EmailContent? Deserialize(string? json) => json == null ? null : JsonSerializer.Deserialize<EmailContent>(json, Json);

    // When an email made at `utc` may leave. In the day (08:00 to 22:00 school time): at once. At night: 08:00 school
    // time, the same morning or the next. 08:00 is never skipped or repeated by a clock change in Athens (they happen
    // at 03:00 and 04:00), so the morning always exists once.
    public static DateTime Daytime(DateTime utc)
    {
        DateTime local = utc.ToSchoolTime();
        TimeOnly time = TimeOnly.FromDateTime(local);
        if (time >= MorningStarts && time < NightStarts)
        {
            return utc;
        }
        DateOnly morning = DateOnly.FromDateTime(local);
        if (time >= NightStarts)
        {
            morning = morning.AddDays(1);
        }
        return TimeZoneInfo.ConvertTimeToUtc(morning.ToDateTime(MorningStarts), SchoolTime.Zone);
    }

    // The start of the school day `utc` falls in (midnight Europe/Athens), in UTC: where the daily limit counts from.
    public static DateTime SchoolDayStart(DateTime utc) =>
        TimeZoneInfo.ConvertTimeToUtc(DateOnly.FromDateTime(utc.ToSchoolTime()).ToDateTime(TimeOnly.MinValue), SchoolTime.Zone);

    // One email for several class changes, oldest first:
    //   Subject: "Athens Drama School: 3 changes to your classes"
    //   Body:    "Hello Giorgos," / each change's sentence, in the order they were made / the link to My schedule
    // The greeting and the footer's "why" come from the newest (the person's roles then). The turn-off link (and the
    // one-click headers) only when every change in it can be turned off with the same switch; otherwise the footer
    // has the settings link alone, as on emails that can't be turned off.
    public static EmailContent Merge(IReadOnlyList<EmailContent> changes)
    {
        if (changes.Count == 1)
        {
            return changes[0];
        }
        EmailContent newest = changes[^1];
        string what = DisplayNames.Plural(changes.Count, "change") + " to your classes";
        // Each change's own sentence, then anything said after it (the page named when there's no link), once.
        List<string> paragraphs = [.. changes.Where(c => c.Paragraphs.Count > 0).Select(c => c.Paragraphs[0])];
        paragraphs.AddRange(changes.SelectMany(c => c.Paragraphs.Skip(1)).Distinct());
        EmailTurnOff? turnOff = changes.All(c => c.TurnOff != null) && changes.Select(c => c.TurnOff!.SettingKey).Distinct().Count() == 1
            ? newest.TurnOff
            : null;
        return newest with
        {
            Subject = newest.School == null ? Capitalised(what) : $"{newest.School}: {what}",
            Paragraphs = paragraphs,
            Link = changes.Select(c => c.Link).FirstOrDefault(l => l != null),
            After = [.. changes.SelectMany(c => c.After).Distinct()],
            TurnOff = turnOff,
        };
    }

    // The email sent instead of the one over the day's limit. `about`: what the capped email said (its greeting,
    // footer and settings link are kept); siteUrl: where the bell's page is, if known.
    public static EmailContent Overflow(EmailContent about, string school, string? siteUrl)
    {
        string? link = siteUrl is { Length: > 0 } ? siteUrl.TrimEnd('/') + "/notifications" : null;
        return about with
        {
            Subject = $"{school}: more news under the bell",
            Paragraphs =
            [
                $"You've had a lot of news from {school} today, so we won't email you about it again until tomorrow.",
                "Nothing is lost: everything is under the bell when you sign in to SecretariArt.",
            ],
            Link = link == null ? null : new EmailLink("Read it all on Notifications", "Open Notifications", link),
            After = [],
            // About the limit, not one kind: nothing to turn off here.
            TurnOff = null,
        };
    }

    // The site's address an email's own links were built with (its settings link), when the worker has no
    // Email:PublicUrl (Development, where links come from the request that made the change).
    // (Content queued before QA E3 links to the section itself.)
    public static string? SiteOf(EmailContent content) =>
        content.SettingsUrl is not { } settings ? null
        : settings.EndsWith(EmailLinks.SettingsPath, StringComparison.Ordinal) ? settings[..^EmailLinks.SettingsPath.Length]
        : settings.EndsWith(EmailLinks.SettingsSection, StringComparison.Ordinal) ? settings[..^EmailLinks.SettingsSection.Length]
        : null;

    private static string Capitalised(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];
}
