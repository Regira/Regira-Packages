using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Web.Controllers;

namespace Regira.Security.Authentication.Web.Endpoints;

/// <summary>
/// The controllers' own actions behind the mapped endpoints, so the lockout, the timing, the audience check, the mailed
/// links and the revoking of refresh tokens have one implementation. Built per request and never seen by MVC, which
/// discovers public controllers only: the host needs no <c>AddControllers()</c>. What MVC adds around an action (model
/// validation, the body limit, authorization) is on the endpoints.
/// </summary>
internal static class MappedAccountActions
{
    private const string LogCategory = "Regira.Security.Authentication.Web.Endpoints";

    public static AccountControllerBase<TUser> Account<TUser>(HttpContext http, bool revealsLockout)
        where TUser : IdentityUser<string>
        => new AccountActions<TUser>(
            // null only on a host that maps none of the endpoints that issue a token: MapAccountEndpoints checks it
            http.RequestServices.GetService<ITokenHelper>()!,
            http.RequestServices.GetRequiredService<UserManager<TUser>>(),
            http.RequestServices.GetRequiredService<IUserClaimsPrincipalFactory<TUser>>(),
            http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger(LogCategory),
            revealsLockout) { ControllerContext = ContextOf(http) };

    public static PasswordControllerBase<TUser> Password<TUser>(HttpContext http)
        where TUser : IdentityUser<string>
        => new PasswordActions<TUser>(http.RequestServices.GetRequiredService<UserManager<TUser>>()) { ControllerContext = ContextOf(http) };

    public static UserControllerBase<TUser> Users<TUser>(HttpContext http)
        where TUser : IdentityUser<string>, new()
        => new UserActions<TUser>(http.RequestServices.GetRequiredService<UserManager<TUser>>()) { ControllerContext = ContextOf(http) };

    /// <summary>The action's answer as the controller gives it, without MVC's result executors.</summary>
    public static async Task<IResult> Answer(this Task<IActionResult> action)
        => await action switch
        {
            ObjectResult result => Results.Json(result.Value, statusCode: result.StatusCode ?? StatusCodes.Status200OK),
            // [ApiController] answers an error status without a body with a ProblemDetails
            StatusCodeResult { StatusCode: >= 400 } result => Results.Problem(statusCode: result.StatusCode),
            StatusCodeResult result => Results.StatusCode(result.StatusCode),
            ChallengeResult => Results.Challenge(),
            ForbidResult => Results.Forbid(),
            var other => throw new NotSupportedException($"A mapped account endpoint cannot answer with {other.GetType().Name}.")
        };

    private static ControllerContext ContextOf(HttpContext http) => new() { HttpContext = http };

    private sealed class AccountActions<TUser>(ITokenHelper tokenHelper, UserManager<TUser> userManager,
        IUserClaimsPrincipalFactory<TUser> claimsFactory, ILogger? logger, bool revealsLockout)
        : AccountControllerBase<TUser>(tokenHelper, userManager, claimsFactory, logger)
        where TUser : IdentityUser<string>
    {
        protected override bool RevealsLockout => revealsLockout;
    }

    private sealed class PasswordActions<TUser>(UserManager<TUser> userManager) : PasswordControllerBase<TUser>(userManager)
        where TUser : IdentityUser<string>;

    private sealed class UserActions<TUser>(UserManager<TUser> userManager) : UserControllerBase<TUser>(userManager)
        where TUser : IdentityUser<string>, new();
}
