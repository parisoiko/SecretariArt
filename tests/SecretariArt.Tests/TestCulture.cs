using System.Globalization;
using System.Runtime.CompilerServices;

namespace SecretariArt.Tests;

// Every test runs in British English, whatever the machine's own language (Greek milestone, default 4): a Greek
// developer's laptop and CI give the same results. Pages under test take their language from the request instead
// (RequestLocalization), and the Greek tests set el-GR themselves.
internal static class TestCulture
{
    public static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    public static readonly CultureInfo Greek = CultureInfo.GetCultureInfo("el-GR");

    [ModuleInitializer]
    internal static void PinToBritishEnglish()
    {
        CultureInfo.DefaultThreadCurrentCulture = English;
        CultureInfo.DefaultThreadCurrentUICulture = English;
        CultureInfo.CurrentCulture = English;
        CultureInfo.CurrentUICulture = English;
    }

    // Runs code with this thread in another culture, then puts it back.
    public static T In<T>(CultureInfo culture, Func<T> work)
    {
        (CultureInfo culture, CultureInfo ui) before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        try
        {
            return work();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }
    }
}
