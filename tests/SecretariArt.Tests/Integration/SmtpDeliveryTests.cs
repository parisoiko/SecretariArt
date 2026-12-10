using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MimeKit;
using SecretariArt.Services;
using SecretariArt.Tests.Services;

namespace SecretariArt.Tests.Integration;

// The app with Email:Delivery = Smtp, pointed at SmtpStub: the sender the settings choose is the one that sends, and a
// real form (Forgot password) puts a real message on the wire.
public sealed class SmtpFactory(int port) : SecretariArtFactory
{
    protected override bool CaptureEmails => false;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Email:Delivery", "Smtp");
        builder.UseSetting("Email:From", "SecretariArt <no-reply@secretariart.test>");
        builder.UseSetting("Email:PublicUrl", "https://secretariart.test");
        builder.UseSetting("Email:Smtp:Host", "127.0.0.1");
        builder.UseSetting("Email:Smtp:Port", port.ToString());
        builder.UseSetting("Email:Smtp:Security", "None");
    }
}

public sealed class SmtpDeliveryTests
{
    [Fact]
    public async Task WithSmtpDelivery_ForgotPassword_SendsTheLinkThroughTheServer()
    {
        await using var server = new SmtpStub();
        using var factory = new SmtpFactory(server.Port);
        Assert.IsType<SmtpEmailSender>(factory.Services.GetRequiredService<IEmailSender>());
        HttpClient owner = factory.CreateBrowser();
        string email = await owner.RegisterNewUserAsync("Rena");

        HttpResponseMessage sent = await factory.CreateBrowser()
            .SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = email });

        Assert.Contains("Check your email", await sent.Content.ReadAsStringAsync());
        await factory.AccountEmailsSentAsync();
        // The one after registering's confirmation email.
        SmtpStub.Delivery delivery = server.Received.Last();
        Assert.Equal([email], delivery.Recipients);
        MimeMessage message = MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(delivery.Data)));
        Assert.Equal("Reset your SecretariArt password", message.Subject);
        Assert.Contains("https://secretariart.test/account/reset-password?email=", message.TextBody);
    }

    [Fact]
    public void WithPickupDelivery_TheFolderSenderIsChosen()
    {
        using var factory = new FolderFactory();

        Assert.IsType<PickupDirectoryEmailSender>(factory.Services.GetRequiredService<IEmailSender>());
    }

    // A send that fails (server down, address refused) must not show: the page reads exactly as for an address with
    // no account, or Forgot password would tell a stranger which addresses have one.
    [Fact]
    public async Task WhenTheSendFails_ForgotPassword_AnswersAsForAnUnknownAddress()
    {
        var failing = new ThrowingEmailSender();
        using var factory = new FailingFactory(failing);
        string known = await factory.CreateBrowser().RegisterNewUserAsync("Rena");
        string unknown = $"rena.{Guid.NewGuid():N}@test.example";
        int before = failing.Attempts;  // registering's confirmation email

        HttpResponseMessage failed = await factory.CreateBrowser()
            .SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = known });
        HttpResponseMessage nobody = await factory.CreateBrowser()
            .SubmitFormAsync("/account/forgot-password", "/account/forgot-password", new() { ["Input.Email"] = unknown });

        await factory.AccountEmailsSentAsync();
        Assert.Equal(before + 1, failing.Attempts);
        Assert.Equal(nobody.StatusCode, failed.StatusCode);
        Assert.Equal(Normalise(await nobody.Content.ReadAsStringAsync()), Normalise(await failed.Content.ReadAsStringAsync()));
        Assert.Contains("Check your email", await failed.Content.ReadAsStringAsync());
    }

    // Both addresses are "rena.<32 hex>@test.example": the same page once the hex is masked, and the per-request
    // tokens (anti-forgery) too.
    private static string Normalise(string html) =>
        Regex.Replace(Regex.Replace(html, "[0-9a-f]{32}", "X"), "[A-Za-z0-9+/_-]{40,}=*", "T");

    private sealed class FolderFactory : SecretariArtFactory
    {
        protected override bool CaptureEmails => false;
    }

    private sealed class FailingFactory(IEmailSender sender) : SecretariArtFactory
    {
        protected override bool CaptureEmails => false;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton(sender);
            });
        }
    }
}
