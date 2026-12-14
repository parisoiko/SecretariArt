using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Resources;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// Greek step 6 (owner, Q4 A): the bell's page shows each notice in the language it was written in, whatever the page
// reads in now, and says so to screen readers: Greek on an English page is marked lang="el", English on a Greek page
// lang="en" (notices from before step 6 were written in English). Its own app: it adds notices.
public class GreekBellPageTests(SecretariArtFactory factory) : IClassFixture<SecretariArtFactory>
{
    private const string Giorgos = "giorgos@demo.secretariart.app";

    private async Task SetLanguageAsync(string? language)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SecretariArtDbContext>();
        await db.Users.Where(u => u.Email == Giorgos).ExecuteUpdateAsync(set => set.SetProperty(u => u.Language, language));
    }

    // A notice made as the services make them: worded for Giorgos in his language of the moment.
    private async Task NotifyAsync(string key)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SecretariArtDbContext>();
        var notifications = scope.ServiceProvider.GetRequiredService<INotificationService>();
        string giorgos = await db.Users.Where(u => u.Email == Giorgos).Select(u => u.Id).SingleAsync();
        int athens = await db.Organizations.Where(o => o.Name == "Athens Drama School").Select(o => o.Id).SingleAsync();
        await notifications.AddAsync([giorgos], athens, NotificationKind.MadeAdmin,
            Wording.Of(c => ResourceText.Format<NotificationsText>(key, c, "Athens Drama School")), "/");
        await db.SaveChangesAsync();
    }

    private const string OldNotice = "Athens Drama School: a notice from before step 6.";

    // A notice as stored before Greek step 6: English, with no language.
    private void AddOldNotice() => factory.Query(db =>
    {
        string giorgos = db.Users.Single(u => u.Email == Giorgos).Id;
        db.Notifications.Add(new Notification { UserId = giorgos, Kind = NotificationKind.MadeAdmin, Text = OldNotice, CreatedAt = factory.UtcNow.AddDays(-1) });
        return db.SaveChanges();
    });

    // Each notice's text with its lang attribute (null: none, the page's own).
    private static List<(string Text, string? Lang)> Notices(string html) =>
        Regex.Matches(html, @"<span class=""notification-text""(?: lang=""(?<lang>[a-z]+)"")?>(?<text>[^<]*)</span>")
            .Select(m => (WebUtility.HtmlDecode(m.Groups["text"].Value), m.Groups["lang"].Success ? m.Groups["lang"].Value : (string?)null))
            .ToList();

    [Fact]
    public async Task EachNotice_KeepsTheLanguageItWasWrittenIn_AndSaysSo()
    {
        // Giorgos chose Greek: a notice now is Greek, and his page (signing in copies his choice) is Greek.
        await SetLanguageAsync(Languages.Greek);
        await NotifyAsync("Notice.MadeAdmin");
        AddOldNotice();
        HttpClient greekPage = factory.CreateBrowser();
        await greekPage.SignInAsync(Giorgos);
        List<(string Text, string? Lang)> onGreek = Notices(await greekPage.GetStringAsync("/notifications"));

        Assert.Contains(onGreek, n => n.Text.StartsWith("Athens Drama School: σας δόθηκαν δικαιώματα διαχείρισης.") && n.Lang == null);
        // The demo's, seeded in his language since step 8: Greek, the page's own.
        Assert.Contains(onGreek, n => n.Text.StartsWith("Athens Drama School: νέα ώρα μαθήματος") && n.Lang == null);
        // One written in English before step 6 (no language stored): marked English on the Greek page.
        Assert.Contains(onGreek, n => n.Text == OldNotice && n.Lang == "en");
        Assert.All(onGreek.Where(n => n.Lang == "en"), n => Assert.DoesNotMatch(@"\p{IsGreek}", n.Text.Replace("Athens Drama School", "")));

        // He switches back to English: the Greek notice stays Greek (Q4 A), marked so; the new one is English.
        await SetLanguageAsync(Languages.English);
        await NotifyAsync("Notice.MadeAdmin");
        HttpClient englishPage = factory.CreateBrowser();
        await englishPage.SignInAsync(Giorgos);
        List<(string Text, string? Lang)> onEnglish = Notices(await englishPage.GetStringAsync("/notifications"));

        Assert.Contains(onEnglish, n => n.Text.StartsWith("Athens Drama School: σας δόθηκαν δικαιώματα διαχείρισης.") && n.Lang == "el");
        Assert.Contains(onEnglish, n => n.Text.StartsWith("Athens Drama School: you're now an admin there.") && n.Lang == null);
        Assert.DoesNotContain(onEnglish, n => n.Lang == "en");
    }
}
