namespace Regira.Security.Authentication.Web.Endpoints;

/// <summary>The endpoints <c>MapAccountEndpoints&lt;TUser&gt;()</c> maps, for <see cref="AccountEndpointsOptions.Exclude"/>.</summary>
public enum AccountEndpoint
{
    /// <summary><c>POST auth</c></summary>
    SignIn,
    /// <summary><c>POST auth/validate</c></summary>
    Validate,
    /// <summary><c>POST auth/refresh</c>: renews a still-valid access token</summary>
    Refresh,
    /// <summary><c>POST auth/refresh-token</c>: exchanges a refresh token; <c>404</c> when refresh tokens are not registered</summary>
    RefreshToken,
    /// <summary><c>GET auth/personal-data</c></summary>
    PersonalData,
    /// <summary><c>POST auth/password</c></summary>
    ChangePassword,
    /// <summary><c>POST auth/password/recover</c></summary>
    RecoverPassword,
    /// <summary><c>POST auth/password/reset</c></summary>
    ResetPassword
}

/// <summary>How <c>MapAccountEndpoints&lt;TUser&gt;()</c> maps the account endpoints.</summary>
public class AccountEndpointsOptions
{
    private readonly HashSet<AccountEndpoint> _excluded = [];

    /// <summary>
    /// The rate-limiting policy of the endpoints that take a credential or send a mail: sign-in, <c>refresh-token</c>,
    /// and the change, recovery and reset of a password. <c>null</c> by default: the endpoints carry no limit of their own,
    /// as the controllers carry none. Name a policy <c>AddRateLimiter</c> defines, partitioned by client, and add
    /// <c>app.UseRateLimiter()</c>; without that middleware the policy limits nothing.
    /// <para>
    /// It does not cover the anonymous <c>users/confirm-email</c> of <c>MapUserEndpoints</c>: limit that one with
    /// <c>.RequireRateLimiting("…")</c> on the group <c>MapUserEndpoints</c> returns.
    /// </para>
    /// </summary>
    public string? RateLimitingPolicy { get; set; }

    /// <summary>
    /// Whether sign-in tells a locked-out account so: <c>isLockedOut: true</c> and Identity's <c>lockedOutEnd</c> in the
    /// <c>401</c>. <c>false</c> by default, so it answers as an unknown name and a wrong password do. Setting it tells any
    /// caller which names have an account.
    /// </summary>
    public bool RevealsLockout { get; set; }

    /// <summary>The endpoints that are not mapped (<see cref="Exclude"/>).</summary>
    public IReadOnlySet<AccountEndpoint> Excluded => _excluded;

    /// <summary>Leaves these endpoints out, for an app that maps its own in their place or does not offer them.</summary>
    public AccountEndpointsOptions Exclude(params AccountEndpoint[] endpoints)
    {
        _excluded.UnionWith(endpoints);
        return this;
    }

    internal bool Maps(AccountEndpoint endpoint) => !_excluded.Contains(endpoint);
}
