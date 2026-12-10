using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

namespace SecretariArt.Tests.Integration;

// The app as in production, with or without Email:PublicUrl: links in emails (password reset, removal notices) are
// built from it, so outside Development the app refuses to start without a proper one rather than trust the Host
// header a request claims. Email:Delivery is Pickup unless a test gives other settings.
public class ProductionFactory(string? publicUrl, Dictionary<string, string?>? settings = null) : SecretariArtFactory
{
    protected override string Environment => "Production";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        if (publicUrl != null)
        {
            builder.UseSetting("Email:PublicUrl", publicUrl);
        }
        foreach ((string key, string? value) in settings ?? new() { ["Email:Delivery"] = "Pickup" })
        {
            builder.UseSetting(key, value);
        }
    }
}

public class StartupSettingsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("secretariart.example")]
    [InlineData("/relative")]
    [InlineData("ftp://secretariart.example")]
    public void InProduction_WithoutAProperPublicUrl_TheAppRefusesToStart(string? publicUrl)
    {
        using var factory = new ProductionFactory(publicUrl);

        Exception? failure = Record.Exception(() => factory.Services);

        Assert.NotNull(failure);
        OptionsValidationException invalid = Assert.IsType<OptionsValidationException>(Flatten(failure).OfType<OptionsValidationException>().First());
        Assert.Contains("Email:PublicUrl must be set to the site's public address", invalid.Message);
        // Stopped before the database was touched: nothing migrated or seeded.
        Assert.Equal(0, factory.TableCount());
    }

    [Fact]
    public async Task InProduction_WithAPublicUrl_TheAppStarts()
    {
        using var factory = new ProductionFactory("https://secretariart.example");

        HttpResponseMessage health = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.True(factory.TableCount() > 0);
    }

    // Email step 1: a server never saves its mail to a folder because a setting was forgotten, and SMTP without a host
    // or a sender stops the app at start, before the database is touched, with the setting named.
    [Theory]
    [InlineData(null, null, null, "Email:Delivery must be set outside Development")]
    [InlineData("Smtp", null, "no-reply@secretariart.example", "Email:Smtp:Host must be set")]
    [InlineData("Smtp", "smtp.secretariart.example", null, "Email:From must be set when Email:Delivery is Smtp")]
    [InlineData("Post", null, null, "Email:Delivery")]
    public void InProduction_WithoutProperDeliverySettings_TheAppRefusesToStart(string? delivery, string? host, string? from, string expected)
    {
        using var factory = new ProductionFactory("https://secretariart.example", new()
        {
            ["Email:Delivery"] = delivery,
            ["Email:Smtp:Host"] = host,
            ["Email:From"] = from,
        });

        Exception? failure = Record.Exception(() => factory.Services);

        Assert.NotNull(failure);
        Assert.Contains(expected, string.Join(" | ", Flatten(failure).Select(e => e.Message)));
        Assert.Equal(0, factory.TableCount());
    }

    // The password from the environment (here: a host setting, as Email__Smtp__Password would be) is accepted.
    [Fact]
    public async Task InProduction_WithSmtpSettings_TheAppStarts()
    {
        using var factory = new ProductionFactory("https://secretariart.example", new()
        {
            ["Email:Delivery"] = "Smtp",
            ["Email:From"] = "SecretariArt <no-reply@secretariart.example>",
            ["Email:Smtp:Host"] = "smtp.secretariart.example",
            ["Email:Smtp:UserName"] = "relay-user",
            ["Email:Smtp:Password"] = "from-the-environment",
        });

        HttpResponseMessage health = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    private static IEnumerable<Exception> Flatten(Exception exception)
    {
        yield return exception;
        IEnumerable<Exception> inner = exception is AggregateException aggregate ? aggregate.InnerExceptions
            : exception.InnerException != null ? [exception.InnerException] : [];
        foreach (Exception e in inner.SelectMany(Flatten))
        {
            yield return e;
        }
    }
}
