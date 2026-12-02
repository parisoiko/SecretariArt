namespace SecretariArt.Client.Payments;

// What a course's price box shows for each way of paying. The client can't see the server's CoursePricing enum, so the
// names are text here; a test checks they match the enum.
public static class PriceUnit
{
    public const string NotSet = "NotSet", PerClass = "PerClass";

    // The text after the amount: "a class" for a per-class course, otherwise "a month".
    public static string For(string? pricing) => pricing == PerClass ? "a class" : "a month";

    // A course with no way to be paid has no price: its box is off (a disabled field isn't posted, so it saves as none).
    public static bool IsOff(string? pricing) => pricing == NotSet;
}
