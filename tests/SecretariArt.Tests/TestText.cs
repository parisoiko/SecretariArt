using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SecretariArt.Resources;

namespace SecretariArt.Tests;

// The site's words for services built by hand in tests (Greek milestone): the app's own .resx files, read as the app
// reads them, in the thread's culture (TestCulture pins it to en-GB; a Greek test sets el-GR around its call).
internal static class TestText
{
    private static readonly ResourceManagerStringLocalizerFactory Factory =
        new(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance);

    public static IStringLocalizer<T> For<T>() => new StringLocalizer<T>(Factory);

    public static IStringLocalizer<AccountText> Account { get; } = For<AccountText>();

    public static IStringLocalizer<ScheduleText> Schedule { get; } = For<ScheduleText>();

    public static IStringLocalizer<AdminText> Admin { get; } = For<AdminText>();

    public static IStringLocalizer<PaymentsText> Payments { get; } = For<PaymentsText>();
}
