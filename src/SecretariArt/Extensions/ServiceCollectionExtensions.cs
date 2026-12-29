using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecretariArt.Authorization;
using SecretariArt.Data;
using SecretariArt.Models;
using SecretariArt.Services;

namespace SecretariArt.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddSecretariArtData(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<SecretariArtDbContext>(options =>
            options.UseSqlServer(configuration.GetConnectionString("SecretariArt")));
        return services;
    }

    public static IServiceCollection AddSecretariArtIdentity(this IServiceCollection services)
    {
        services.AddIdentity<ApplicationUser, IdentityRole>(options =>
            {
                options.User.RequireUniqueEmail = true;
                // At least 8 characters, a capital and a small Latin letter and a number (no symbol needed).
                PasswordRules.Apply(options.Password);
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
                // Email notifications step 9 (owner, Q5 A): nobody signs in before proving the address is theirs, so a
                // school's emails never go to a stranger because of a typo. Confirmation links come from our own
                // provider (EmailConfirmationTokens: 24 hours, and it can tell an old link from a broken one).
                options.SignIn.RequireConfirmedEmail = true;
                options.Tokens.EmailConfirmationTokenProvider = EmailConfirmationTokens.ProviderName;
            })
            .AddEntityFrameworkStores<SecretariArtDbContext>()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>()
            // Identity's messages in our own words (milestone 8).
            .AddErrorDescriber<PlainIdentityErrors>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<EmailConfirmationTokens>(EmailConfirmationTokens.ProviderName);

        // A password-reset link works for two hours (the default is a day): long enough to find the email, short
        // enough that an old message in someone's inbox is no use to whoever reads it later.
        services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(2));

        // A signed-in browser's cookie is checked against the account's security stamp every 2 minutes (the default is
        // 30): a password reset then signs out every other session within minutes (review, step 9: whoever started an
        // account with someone else's address loses it as soon as the owner chooses a new password). The app's clock,
        // so tests can move it.
        services.AddOptions<SecurityStampValidatorOptions>().Configure<TimeProvider>((options, clock) =>
        {
            options.ValidationInterval = TimeSpan.FromMinutes(2);
            options.TimeProvider = clock;
        });

        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/account/login";
            options.LogoutPath = "/account/logout";
            options.AccessDeniedPath = "/account/access-denied";
            // Signing in sets this browser's language from the account (Greek milestone, owner Q1 A).
            options.Events.OnSignedIn = LanguageCookie.FromAccountAsync;
        });

        services.AddAuthorization(options =>
        {
            // Everything requires a signed-in user unless marked [AllowAnonymous] (login, register, error pages).
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            options.AddPolicy(Policies.OrganizationAdmin, policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new OrganizationAdminRequirement()));
        });
        services.AddScoped<IAuthorizationHandler, OrganizationAdminHandler>();

        return services;
    }

    public static IServiceCollection AddSecretariArtServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IInviteCodeGenerator, InviteCodeGenerator>();
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IMembershipService, MembershipService>();
        services.AddScoped<IMembershipHistoryService, MembershipHistoryService>();
        services.AddScoped<IRulesService, RulesService>();
        services.AddScoped<IClassroomService, ClassroomService>();
        services.AddScoped<ICourseService, CourseService>();
        services.AddScoped<IEnrolmentService, EnrolmentService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IScheduleService, ScheduleService>();
        services.AddScoped<IAvailabilityService, AvailabilityService>();
        services.AddScoped<ITimetableDraftService, TimetableDraftService>();
        services.AddSingleton<GenerationSlots>();
        services.AddScoped<IBookingService, BookingService>();
        // Calendar milestone: one person's classes as an iCalendar file.
        services.AddScoped<ICalendarService, CalendarService>();
        services.AddScoped<ICalendarFeedService, CalendarFeedService>();
        services.AddScoped<IBillingService, BillingService>();
        services.AddScoped<IPaymentSetupService, PaymentSetupService>();
        services.AddHostedService<BillingWorker>();

        // Email (EmailSettingsValidator): outside Development the site's public address and the way mail leaves are
        // required, so no link in an email is ever built from the Host header a request claims and a server never
        // quietly saves its mail to a folder; SMTP needs a host and a sender; the SMTP user name and password never
        // come from an appsettings file. Checked at start: a wrong setting stops the app with a message saying which.
        services.AddOptions<EmailSettings>()
            .Bind(configuration.GetSection("Email"))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailSettings>, EmailSettingsValidator>();
        services.AddSingleton<PickupDirectoryEmailSender>();
        services.AddSingleton<SmtpEmailSender>();
        services.AddSingleton<IEmailSender>(provider =>
            provider.GetRequiredService<IOptions<EmailSettings>>().Value.DeliveryOrDefault == EmailDelivery.Smtp
                ? provider.GetRequiredService<SmtpEmailSender>()
                : provider.GetRequiredService<PickupDirectoryEmailSender>());
        // Every email's HTML and plain-text parts, from one layout (EmailLayout).
        services.AddSingleton<EmailRenderer>();
        // Notification emails: queued in the same save as their change, sent by the worker every minute.
        services.AddScoped<IEmailOutbox, EmailOutbox>();
        services.AddScoped<EmailOutboxSender>();
        services.AddHostedService<EmailWorker>();
        // Which emails each person gets, and the signed links in emails that turn one kind off (step 5).
        services.AddSingleton<EmailTurnOffTokens>();
        services.AddScoped<IEmailPreferenceService, EmailPreferenceService>();
        // Account emails with a one-use link (password reset, confirmation, "you already have an account", step 9):
        // queued in memory by the page and sent after it has answered, so how long a page takes can't tell whether an
        // address has an account (AccountEmailQueue).
        services.AddSingleton<AccountEmailQueue>();
        services.AddScoped<AccountEmailSender>();
        services.AddHostedService<AccountEmailWorker>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<IRegistrationService, RegistrationService>();
        // Never-confirmed accounts go after Accounts:UnconfirmedDays (owner: 14), checked every night at 02:00 Athens time.
        services.AddOptions<AccountCleanupSettings>()
            .Bind(configuration.GetSection(AccountCleanupSettings.Section))
            .Validate(s => s.UnconfirmedDays >= 1, "Accounts:UnconfirmedDays must be at least 1.")
            .ValidateOnStart();
        services.AddScoped<IUnconfirmedAccountCleanup, UnconfirmedAccountCleanup>();
        services.AddHostedService<AccountCleanupWorker>();
        services.AddScoped<FlashMessageService>();
        // Greek alongside English: the request's language, the switch, the .resx files (Extensions/LocalizationExtensions.cs).
        services.AddSecretariArtLocalization(configuration);

        services.AddHttpContextAccessor();
        // X-Frame-Options comes from SecurityHeaders (DENY), not from anti-forgery (SAMEORIGIN, only on pages with forms).
        services.AddAntiforgery(options => options.SuppressXFrameOptionsHeader = true);
        services.AddScoped<ICurrentUserMemberships, CurrentUserMemberships>();

        // Blazor components: rendered on the server as static HTML, plus small interactive islands that run on the server
        // over a SignalR connection (Interactive Server, step 18) or in the browser (WebAssembly, step 19,
        // SecretariArt.Client).
        services.AddRazorComponents()
            .AddInteractiveServerComponents()
            .AddInteractiveWebAssemblyComponents();
        // Gives every component a [CascadingParameter] Task<AuthenticationState>: who is signed in, without reaching
        // for HttpContext (which interactive components won't have).
        services.AddCascadingAuthenticationState();

        return services;
    }
}
