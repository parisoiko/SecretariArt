using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Tests.Integration;

// QA L12 (Greek milestone): My account after the page sat open a while. Every 2 minutes the sign-in cookie is checked
// against the account (SecurityStampValidator), which loads the account into this request's database context, so
// the page's own lookup of it then finishes at once and Blazor renders before the forms were made ("EditForm requires
// either a Model parameter, or an EditContext parameter": a 500). In both languages, on every form of the page.
// SQLite answers at once, so the page's next database call (the email choices) is made slow here, as SQL Server is.
public class MyAccountAfterAWhileTests : IDisposable
{
    private readonly SlowChoicesFactory _factory = new();

    private sealed class SlowChoicesFactory : SecretariArtFactory
    {
        public EmailConfirmationExpiryTests.MovingClock Clock { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(Clock);
                services.RemoveAll<IEmailPreferenceService>();
                services.AddScoped<EmailPreferenceService>();
                services.AddScoped<IEmailPreferenceService>(sp => new SlowChoices(sp.GetRequiredService<EmailPreferenceService>()));
            });
        }
    }

    private sealed class SlowChoices(IEmailPreferenceService inner) : IEmailPreferenceService
    {
        public Task<IReadOnlySet<NotificationKind>> TurnedOffAsync(string userId) => inner.TurnedOffAsync(userId);

        public async Task<IReadOnlyList<NotificationKind>> ChoicesAsync(string userId)
        {
            await Task.Delay(50);
            return await inner.ChoicesAsync(userId);
        }

        public Task<ServiceResult> SaveAsync(string userId, IReadOnlyCollection<string> receive) => inner.SaveAsync(userId, receive);
        public Task<TurnOffLink?> ReadLinkAsync(string? token) => inner.ReadLinkAsync(token);
        public Task<ServiceResult> TurnOffAsync(string? token) => inner.TurnOffAsync(token);
    }

    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> SignedInAsync(string language)
    {
        HttpClient browser = _factory.CreateBrowser();
        await browser.RegisterNewUserAsync("Lina");
        await browser.SubmitFormAsync("/account/profile", "/language", new() { ["language"] = language, ["returnUrl"] = "/account/profile" });
        return browser;
    }

    [Theory]
    [InlineData(Languages.English, "Your email settings have been saved.")]
    [InlineData(Languages.Greek, "Οι ρυθμίσεις email σας αποθηκεύτηκαν.")]
    public async Task SavingEmailSettings_TenMinutesLater_Saves(string language, string saved)
    {
        HttpClient browser = await SignedInAsync(language);
        string page = await browser.GetStringAsync("/account/emails");

        _factory.Clock.Advance(TimeSpan.FromMinutes(10));
        HttpResponseMessage response = await browser.SubmitFormAsync("/account/profile", "/account/profile",
            new() { ["_handler"] = "emails", ["Emails.Receive"] = nameof(NotificationKind.PaymentReceived) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(saved, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
        Assert.NotEmpty(page);
    }

    // The other forms, and the page itself, after the same wait.
    [Fact]
    public async Task ThePageAndItsOtherForms_TenMinutesLater_Answer()
    {
        HttpClient browser = await SignedInAsync(Languages.Greek);

        _factory.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/account/profile")).StatusCode);

        _factory.Clock.Advance(TimeSpan.FromMinutes(10));
        HttpResponseMessage details = await browser.SubmitFormAsync("/account/profile", "/account/profile",
            new() { ["_handler"] = "profile", ["Profile.FirstName"] = "Lina", ["Profile.LastName"] = "Tester", ["Profile.PhoneNumber"] = "+30 690 000 0000" });
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);

        _factory.Clock.Advance(TimeSpan.FromMinutes(10));
        HttpResponseMessage password = await browser.SubmitFormAsync("/account/profile", "/account/profile",
            new() { ["_handler"] = "password", ["Password.CurrentPassword"] = "Wrong!2026", ["Password.NewPassword"] = "abc", ["Password.ConfirmPassword"] = "abc" });
        Assert.Equal(HttpStatusCode.OK, password.StatusCode);
    }
}
