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
            })
            .AddEntityFrameworkStores<SecretariArtDbContext>()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>()
            // Identity's messages in our own words (milestone 8).
            .AddErrorDescriber<PlainIdentityErrors>()
            .AddDefaultTokenProviders();

        // A password-reset link works for two hours (the default is a day): long enough to find the email, short
        // enough that an old message in someone's inbox is no use to whoever reads it later.
        services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(2));

        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/account/login";
            options.LogoutPath = "/account/logout";
            options.AccessDeniedPath = "/account/access-denied";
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
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<FlashMessageService>();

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
