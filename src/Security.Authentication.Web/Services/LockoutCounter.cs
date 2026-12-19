using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Regira.Security.Authentication.Web.Services;

/// <summary>
/// Counts a failed attempt so that attempts made at the same time each count. Identity's stores refuse an update whose
/// concurrency stamp has moved on (<c>ConcurrencyFailure</c>), and <c>UserManager.AccessFailedAsync</c> reports that
/// as a failed result: of several wrong passwords sent at once, one would count. A refused update is retried on the
/// user as the store holds it now, read in a scope of its own: outside any transaction the request opened, so the count
/// stays when the request rolls back. Past the last retry the attempt goes uncounted, and a warning says so.
/// </summary>
internal static class LockoutCounter
{
    private const int MaxRetries = 10;

    public static async Task AccessFailed<TUser>(UserManager<TUser> userManager, TUser user, IServiceProvider? services)
        where TUser : class
    {
        var result = await userManager.AccessFailedAsync(user);
        if (services == null || !IsConcurrencyFailure(userManager, result))
        {
            return;
        }

        var userId = await userManager.GetUserIdAsync(user);
        for (var retry = 0; retry < MaxRetries; retry++)
        {
            using var scope = services.CreateScope();
            var freshManager = scope.ServiceProvider.GetRequiredService<UserManager<TUser>>();
            var fresh = await freshManager.FindByIdAsync(userId);
            if (fresh == null)
            {
                return;
            }
            result = await freshManager.AccessFailedAsync(fresh);
            if (!IsConcurrencyFailure(freshManager, result))
            {
                return;
            }
        }
        services.GetService<ILoggerFactory>()?.CreateLogger(typeof(LockoutCounter).FullName!)
            .LogWarning("A failed sign-in of user {UserId} was not counted toward lockout: the store refused the update {Retries} times for concurrent ones.", userId, MaxRetries + 1);
    }

    private static bool IsConcurrencyFailure<TUser>(UserManager<TUser> userManager, IdentityResult result)
        where TUser : class
        => !result.Succeeded && result.Errors.Any(error => error.Code == userManager.ErrorDescriber.ConcurrencyFailure().Code);
}
