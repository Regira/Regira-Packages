using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Web.Constants;
using Regira.Security.Authentication.Web.Models;
using System.ComponentModel.DataAnnotations;

namespace Regira.Security.Authentication.Web.Endpoints;

public static class AccountEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps the routes of <c>AccountControllerBase</c> and <c>PasswordControllerBase</c> (<c>auth</c>, <c>auth/password</c>)
    /// as minimal-API endpoints, for an app without controllers. Each runs the controller's own action, so the requests,
    /// the action's answers and the protections are the same: the lockout, the check of the audience and of the mailed page, the
    /// revoking of refresh tokens, the maximum lengths (<c>400</c>) and the 16 KB body limit (<c>413</c>).
    /// <para>
    /// Unlike the controllers, the endpoints that act on the signed-in user require one by themselves: they carry the
    /// default authorization policy, and the fallback policy too where the host sets one. Sign-in, <c>refresh-token</c>,
    /// recovery and reset allow anonymous callers. Set <see cref="AccountEndpointsOptions.RateLimitingPolicy"/> to limit
    /// the endpoints that take a credential.
    /// </para>
    /// <para>
    /// An app with a lockout policy of its own, or another second credential, keeps the controllers, or excludes the
    /// endpoint and maps its own over <c>AccountSignInService&lt;TUser&gt;</c>. Creating accounts is
    /// <see cref="MapUserEndpoints{TUser}"/>.
    /// </para>
    /// </summary>
    /// <returns>The <c>auth</c> group, for what applies to every endpoint of it.</returns>
    /// <exception cref="InvalidOperationException">An endpoint that issues a token is mapped and no <c>ITokenHelper</c> is registered.</exception>
    public static RouteGroupBuilder MapAccountEndpoints<TUser>(this IEndpointRouteBuilder endpoints, Action<AccountEndpointsOptions>? configure = null)
        where TUser : IdentityUser<string>
    {
        var options = new AccountEndpointsOptions();
        configure?.Invoke(options);
        if ((options.Maps(AccountEndpoint.SignIn) || options.Maps(AccountEndpoint.Refresh))
            && endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(ITokenHelper)) == false)
        {
            throw new InvalidOperationException(
                $"The account endpoints issue tokens and no {nameof(ITokenHelper)} is registered: call AddJwtAuthentication, or leave out " +
                $"{nameof(AccountEndpoint)}.{nameof(AccountEndpoint.SignIn)} and {nameof(AccountEndpoint)}.{nameof(AccountEndpoint.Refresh)} with Exclude.");
        }

        var group = endpoints.MapGroup("auth").WithTags("Account");
        var revealsLockout = options.RevealsLockout;
        var fallback = FallbackPolicy(endpoints);

        if (options.Maps(AccountEndpoint.SignIn))
        {
            group.MapPost("", ([FromBody] AuthenticateInput input, [FromQuery] string? clientApp, HttpContext http)
                    => MappedAccountActions.Account<TUser>(http, revealsLockout).Authenticate(input, clientApp).Answer())
                .TakesInput().AllowAnonymous().LimitRate(options)
                .Produces<AuthenticateResponseDto>().Produces<AuthenticateResponseDto>(StatusCodes.Status401Unauthorized);
        }
        if (options.Maps(AccountEndpoint.Validate))
        {
            group.MapPost("validate", Handler(http => MappedAccountActions.Account<TUser>(http, revealsLockout).Validate().Answer()))
                .RequireSignedInUser(fallback)
                .Produces(StatusCodes.Status204NoContent);
        }
        if (options.Maps(AccountEndpoint.Refresh))
        {
            group.MapPost("refresh", Handler(http => MappedAccountActions.Account<TUser>(http, revealsLockout).Refresh().Answer()))
                .RequireSignedInUser(fallback)
                .Produces<AuthenticateResponseDto>();
        }
        if (options.Maps(AccountEndpoint.RefreshToken))
        {
            group.MapPost("refresh-token", ([FromBody] RefreshTokenInput input, HttpContext http)
                    => MappedAccountActions.Account<TUser>(http, revealsLockout).RefreshToken(input).Answer())
                .TakesInput().AllowAnonymous().LimitRate(options)
                .Produces<AuthenticateResponseDto>().Produces<AuthenticateResponseDto>(StatusCodes.Status401Unauthorized)
                .ProducesProblem(StatusCodes.Status404NotFound);
        }
        if (options.Maps(AccountEndpoint.PersonalData))
        {
            group.MapGet("personal-data", Handler(http => MappedAccountActions.Account<TUser>(http, revealsLockout).GetPersonalData().Answer()))
                .RequireSignedInUser(fallback)
                .Produces<Dictionary<string, string>>();
        }
        if (options.Maps(AccountEndpoint.ChangePassword))
        {
            group.MapPost("password", ([FromBody] ChangePasswordInput input, HttpContext http)
                    => MappedAccountActions.Password<TUser>(http).UpdatePassword(input).Answer())
                .TakesInput().RequireSignedInUser(fallback).LimitRate(options)
                .Produces(StatusCodes.Status200OK);
        }
        if (options.Maps(AccountEndpoint.RecoverPassword))
        {
            group.MapPost("password/recover", ([FromBody] RecoverPasswordInput input, HttpContext http)
                    => MappedAccountActions.Password<TUser>(http).RecoverPassword(input, Mailer(http)).Answer())
                .TakesInput().AllowAnonymous().LimitRate(options)
                .Produces(StatusCodes.Status200OK);
        }
        if (options.Maps(AccountEndpoint.ResetPassword))
        {
            group.MapPost("password/reset", ([FromBody] ResetPasswordInput input, HttpContext http)
                    => MappedAccountActions.Password<TUser>(http).ResetPassword(input).Answer())
                .TakesInput().AllowAnonymous().LimitRate(options)
                .Produces(StatusCodes.Status200OK);
        }

        return group;
    }

    /// <summary>
    /// Maps the routes of <c>UserControllerBase</c> as minimal-API endpoints, for an app without controllers:
    /// <c>POST users</c>, which creates an account, and the anonymous <c>POST users/confirm-email</c>. Each runs the
    /// controller's own action.
    /// <para>
    /// Unlike the controller, which lets any signed-in user create accounts until <c>CanCreateUser</c> is overridden,
    /// the endpoint asks who may: <paramref name="createPolicy"/> is required. Open sign-up is said out loud too, with
    /// <c>.AllowAnonymous()</c> on the returned group; rate-limit it there (<c>.RequireRateLimiting("…")</c>).
    /// <c>AllowAnonymous()</c> on a group these endpoints are mapped under opens <c>POST users</c> as well: it wins over
    /// every policy.
    /// </para>
    /// </summary>
    /// <param name="endpoints">The app, or a group such as <c>app.MapGroup("/api")</c>.</param>
    /// <param name="createPolicy">
    /// The authorization policy <c>POST users</c> requires, by the name <c>AddAuthorization</c> gives it, e.g. one that
    /// requires an administrator's role. A signed-in user is required besides.
    /// </param>
    /// <returns>The <c>users</c> group, for what applies to both endpoints.</returns>
    /// <exception cref="ArgumentException"><paramref name="createPolicy"/> is blank.</exception>
    /// <exception cref="InvalidOperationException">No policy of that name is registered.</exception>
    public static RouteGroupBuilder MapUserEndpoints<TUser>(this IEndpointRouteBuilder endpoints, string createPolicy)
        where TUser : IdentityUser<string>, new()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(createPolicy);
        // an unknown name would fail each request instead; a policy provider of the app's own may build it per request
        if (endpoints.ServiceProvider.GetService<IAuthorizationPolicyProvider>()?.GetType() == typeof(DefaultAuthorizationPolicyProvider)
            && AuthorizationOf(endpoints).GetPolicy(createPolicy) == null)
        {
            throw new InvalidOperationException(
                $"No authorization policy '{createPolicy}' is registered for POST users: add it with AddAuthorization(o => o.AddPolicy(\"{createPolicy}\", …)).");
        }

        var group = endpoints.MapGroup("users").WithTags("Users");
        group.MapPost("", ([FromBody] UserInput input, HttpContext http)
                => MappedAccountActions.Users<TUser>(http).Create(input, Mailer(http)).Answer())
            .TakesInput().RequireSignedInUser(FallbackPolicy(endpoints)).RequireAuthorization(createPolicy)
            .Produces(StatusCodes.Status200OK);
        group.MapPost("confirm-email", ([FromBody] ConfirmEmailInput input, HttpContext http)
                => MappedAccountActions.Users<TUser>(http).ConfirmEmail(input).Answer())
            .TakesInput().AllowAnonymous()
            .Produces(StatusCodes.Status200OK);
        return group;
    }

    // typed as Delegate: a lambda that takes the HttpContext alone also converts to a RequestDelegate, whose result
    // is dropped, so the endpoint would answer an empty 200
    private static Delegate Handler(Func<HttpContext, Task<IResult>> action) => action;

    private static IEmailSender Mailer(HttpContext http) => http.RequestServices.GetRequiredService<IEmailSender>();

    /// <summary>
    /// What <c>[ApiController]</c> and <c>[RequestSizeLimit]</c> do for the controllers' actions: the body limit, and the
    /// input's DataAnnotations before the handler runs, on every target framework and without <c>AddValidation()</c>.
    /// </summary>
    private static RouteHandlerBuilder TakesInput(this RouteHandlerBuilder endpoint)
        => endpoint
            .WithMetadata(new RequestSizeLimitAttribute(AccountInputLimits.RequestBody))
            .AddEndpointFilter(async (context, next) =>
            {
                // the input is every handler's first parameter; null for a body that is null, empty or missing, since the
                // filters still run after a required body was not bound
                if (context.Arguments[0] is not { } input)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { [string.Empty] = ["A non-empty request body is required."] });
                }
                var results = new List<ValidationResult>();
                if (Validator.TryValidateObject(input, new ValidationContext(input), results, validateAllProperties: true))
                {
                    return await next(context);
                }
                return Results.ValidationProblem(results
                    .SelectMany(result => result.MemberNames.DefaultIfEmpty(string.Empty), (result, member) => (member, result.ErrorMessage))
                    .GroupBy(error => error.member)
                    .ToDictionary(errors => errors.Key, errors => errors.Select(error => error.ErrorMessage ?? string.Empty).ToArray()));
            })
            .ProducesValidationProblem();

    /// <summary>
    /// The default policy, and the fallback policy with it: authorization metadata takes an endpoint out of the fallback
    /// policy, which may be the stricter one.
    /// </summary>
    private static RouteHandlerBuilder RequireSignedInUser(this RouteHandlerBuilder endpoint, Lazy<AuthorizationPolicy?> fallback)
    {
        endpoint.RequireAuthorization();
        endpoint.Add(builder =>
        {
            if (fallback.Value is { } policy)
            {
                builder.Metadata.Add(policy);
            }
        });
        return endpoint;
    }

    /// <summary>
    /// The host's fallback policy, from the provider as the authorization middleware asks it: an app's own provider may
    /// bring the policy. Asked when the endpoints are built, on the first request, so a provider that needs a database the
    /// app prepares after mapping can answer, and once for all endpoints of a mapping call. A provider that throws fails
    /// the building and with it the request, and is asked again on the next one: no endpoint exists without the policy.
    /// </summary>
    private static Lazy<AuthorizationPolicy?> FallbackPolicy(IEndpointRouteBuilder endpoints)
        // PublicationOnly: the other modes keep the exception
        => new(() => endpoints.ServiceProvider.GetService<IAuthorizationPolicyProvider>()?.GetFallbackPolicyAsync().GetAwaiter().GetResult(),
            LazyThreadSafetyMode.PublicationOnly);

    private static RouteHandlerBuilder LimitRate(this RouteHandlerBuilder endpoint, AccountEndpointsOptions options)
        => string.IsNullOrWhiteSpace(options.RateLimitingPolicy) ? endpoint : endpoint.RequireRateLimiting(options.RateLimitingPolicy);

    private static AuthorizationOptions AuthorizationOf(IEndpointRouteBuilder endpoints)
        => endpoints.ServiceProvider.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
}
