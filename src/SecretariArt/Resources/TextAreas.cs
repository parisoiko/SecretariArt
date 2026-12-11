namespace SecretariArt.Resources;

// The site's words, one pair of .resx files per area beside this file: SharedText.resx (English) and
// SharedText.el.resx (Greek). A page asks for an area's words with @inject IStringLocalizer<SharedText> T and reads
// them by key: T["Nav.Home"]. Keys are short English names, never the English sentence, so mending the English never
// loses the Greek. A count picks its form with T.Plural("Key", n) (keys Key.One and Key.Other, SecretariArt.Client.Text).
// GreekResourcesTests checks that every key has both languages, with the same {0} placeholders.
// Empty classes: the type only names the files (IStringLocalizerFactory finds "SecretariArt.Resources.SharedText").

// The layout, navigation, error pages and flash messages (Greek step 1).
public sealed class SharedText;

// Register, sign in, confirm, password pages, My account, email settings, join (step 2).
public sealed class AccountText;

// The organisation's administration pages (steps 4 and 5).
public sealed class AdminText;

// Schedules, availability, check-ins, the timetable (steps 3 and 5).
public sealed class ScheduleText;

// Payments, charges, prices, discounts, Books (steps 3 and 5).
public sealed class PaymentsText;

// Emails' greeting, footer and digest (step 7).
public sealed class EmailsText;

// Bell notices (step 6).
public sealed class NotificationsText;

// Form messages: validation attributes and Identity's (step 2).
public sealed class ValidationText;
