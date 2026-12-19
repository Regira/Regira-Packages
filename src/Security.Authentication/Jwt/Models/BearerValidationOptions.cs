using Microsoft.AspNetCore.Authentication.JwtBearer;
using Regira.Security.Authentication.Core.Models;

namespace Regira.Security.Authentication.Jwt.Models;

/// <summary>
/// Validating bearer tokens that something else issued — Entra ID, Auth0, Keycloak, Duende, Okta.
/// <para>
/// Separate from <see cref="JwtTokenOptions"/> because that type conflates issuing with validating: it requires a
/// <c>Secret</c> and always derives a symmetric key, which cannot validate an authority that signs with rotating
/// asymmetric keys published at a JWKS endpoint. Registering these options registers <b>no</b>
/// <c>ITokenHelper</c> — this scheme reads tokens, it does not mint them.
/// </para>
/// </summary>
public class BearerValidationOptions
{
    public string AuthenticationScheme { get; set; } = JwtBearerDefaults.AuthenticationScheme;

    /// <summary>
    /// The issuer's base URL. Signing keys are discovered from <c>{Authority}/.well-known/openid-configuration</c>
    /// and refreshed as the authority rotates them.
    /// </summary>
    public string? Authority { get; set; }

    /// <summary>Overrides the metadata URL derived from <see cref="Authority"/>.</summary>
    public string? MetadataAddress { get; set; }

    /// <summary>
    /// A shared symmetric key, for an issuer that signs with HMAC instead of publishing a JWKS. Mutually
    /// exclusive with <see cref="Authority"/> / <see cref="MetadataAddress"/>. ASCII characters only: the key is the
    /// secret's ASCII bytes, and registration refuses a secret holding any other character.
    /// </summary>
    public string? Secret { get; set; }

    /// <summary>
    /// The value this API's tokens carry in their <c>aud</c> claim, such as the client id or App ID URI the issuer
    /// knows the API by. Registration requires an audience (this or <see cref="Audiences"/>) unless
    /// <see cref="AcceptAnyAudience"/> is set.
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Several accepted audiences. Takes precedence over <see cref="Audience"/> when it names at least one; an empty
    /// list, or one holding only blank entries, leaves <see cref="Audience"/> in force.
    /// </summary>
    public ICollection<string>? Audiences { get; set; }

    /// <summary>
    /// ⚠️ Accepts a token whatever audience it was issued for, so any token the issuer signed for another application
    /// is accepted too. For the rare API that is meant to accept every token of its issuer; registration refuses it
    /// beside an <see cref="Audience"/> or <see cref="Audiences"/>. Also for an issuer that writes no <c>aud</c> claim.
    /// It sets <c>ValidateAudience</c> to <c>false</c> before <see cref="Configure"/> runs, so a <see cref="Configure"/> that
    /// checks the audience itself (an <c>AudienceValidator</c>, audiences per tenant) sets
    /// <c>TokenValidationParameters.ValidateAudience = true</c> again, or its check never runs. Default <c>false</c>.
    /// </summary>
    public bool AcceptAnyAudience { get; set; }

    /// <summary>
    /// Accepted issuers. Left null, the issuer advertised by the discovery document is used — correct for a
    /// single-tenant authority and <b>wrong for a multi-tenant one</b>, where each tenant issues under its own id.
    /// </summary>
    public ICollection<string>? ValidIssuers { get; set; }

    /// <summary>
    /// ⚠️ Leave on outside local development. Off, the host will fetch signing keys over plain HTTP, which lets
    /// anything on the path decide who is allowed in.
    /// </summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>Keep the raw token in the authentication properties, for calling a downstream API with it.</summary>
    public bool SaveToken { get; set; }

    public bool ValidateLifetime { get; set; } = true;

    /// <summary>Zero, matching the rest of the package: a token expires exactly when it says it does.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.Zero;

    public string NameClaimType { get; set; } = RegiraClaimTypes.Name;

    /// <summary>
    /// ⚠️ Provider-specific. Entra spells app roles <c>roles</c> — <c>role</c> singular matches nothing there, and
    /// the symptom is a 403 against a token that visibly contains the role.
    /// </summary>
    public string RoleClaimType { get; set; } = RegiraClaimTypes.Role;

    /// <summary>Source claim types folded into the canonical set once the token validates.</summary>
    public ClaimNormalizationOptions Claims { get; } = new();

    /// <summary>
    /// Applied last, for anything not exposed here. Replacing <c>Events</c> wholesale is safe — the normalization
    /// hook is chained after whatever this leaves behind, so it cannot be dropped by accident. The audience requirement is
    /// checked before this runs, so an audience set only here does not count: set <see cref="Audience"/> or <see cref="Audiences"/>.
    /// </summary>
    public Action<JwtBearerOptions>? Configure { get; set; }
}
