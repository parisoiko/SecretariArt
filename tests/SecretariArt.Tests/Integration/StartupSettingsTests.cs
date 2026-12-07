using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

namespace SecretariArt.Tests.Integration;

// The app as in production, with or without Email:PublicUrl: links in emails (password reset, removal notices) are
// built from it, so outside Development the app refuses to start without a proper one rather than trust the Host
// header a request claims.
public class ProductionFactory(string? publicUrl) : SecretariArtFactory
{
    protected override string Environment => "Production";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        if (publicUrl != null)
        {
            builder.UseSetting("Email:PublicUrl", publicUrl);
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
