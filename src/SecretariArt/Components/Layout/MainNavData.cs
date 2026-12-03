using System.Security.Claims;
using SecretariArt.Services;

namespace SecretariArt.Components.Layout;

// What MainNav shows: the person's roles (which sections) and how many notifications are unread (the bell).
public sealed record MainNavData(UserRoles Roles, int Unread)
{
    // Where an error page finds it, loaded before rendering (ErrorPageExtensions.UseErrorPageNavigation).
    public const string ItemKey = nameof(MainNavData);

    public static readonly MainNavData Nothing = new(new UserRoles(false, false, false), 0);

    public static async Task<MainNavData> LoadAsync(IServiceProvider services, ClaimsPrincipal user, bool countUnread)
    {
        UserRoles roles = await services.GetRequiredService<ICurrentUserMemberships>().GetRolesAsync();
        int unread = countUnread && user.FindFirstValue(ClaimTypes.NameIdentifier) is string userId
            ? await services.GetRequiredService<INotificationService>().UnreadCountAsync(userId)
            : 0;
        return new MainNavData(roles, unread);
    }

    public static MainNavData? Preloaded(HttpContext context) => context.Items[ItemKey] as MainNavData;
}
