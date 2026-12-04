using System.Security.Claims;
using SecretariArt.Services;

namespace SecretariArt.Components.Layout;

// What MainNav shows: the person's roles (which sections), how many notifications are unread, and whether they have
// any at all (the bell).
public sealed record MainNavData(UserRoles Roles, int Unread, bool HasNotifications = false)
{
    // Where an error page finds it, loaded before rendering (ErrorPageExtensions.UseErrorPageNavigation).
    public const string ItemKey = nameof(MainNavData);

    public static readonly MainNavData Nothing = new(new UserRoles(false, false, false), 0);

    public static async Task<MainNavData> LoadAsync(IServiceProvider services, ClaimsPrincipal user, bool countUnread)
    {
        UserRoles roles = await services.GetRequiredService<ICurrentUserMemberships>().GetRolesAsync();
        var notifications = services.GetRequiredService<INotificationService>();
        string? userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        int unread = countUnread && userId != null ? await notifications.UnreadCountAsync(userId) : 0;
        // Teachers and students always get the bell; anyone else once they have notifications (read or not).
        bool hasNotifications = roles.IsTeacher || roles.IsStudent || unread > 0 ||
                                (userId != null && await notifications.HasAnyAsync(userId));
        return new MainNavData(roles, unread, hasNotifications);
    }

    public static MainNavData? Preloaded(HttpContext context) => context.Items[ItemKey] as MainNavData;
}
