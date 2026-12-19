using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Jwt.Models;

namespace Regira.Security.Authentication.Jwt.Services;

public class JwtTokenHelper(JwtTokenOptions options) : ITokenHelper
{
    private readonly string _secret = options.Secret;
    private readonly string? _algorithm = options.Algorithm ?? SecurityAlgorithms.HmacSha512Signature;
    private readonly string? _authority = options.Authority;
    private readonly string? _defaultAudience = options.Audience;
    private readonly int _defaultLifeSpan = options.LifeSpan;
    private readonly bool _includeIssuedDate = options.IncludeIssuedDate;
    private readonly ICollection<string>? _validAudiences = options.Audiences;


    /// <summary>
    /// A signed token with <paramref name="claims"/>, for <paramref name="audience"/> (the configured one when
    /// <c>null</c>), that expires after <paramref name="lifeSpan"/> seconds (the configured <c>LifeSpan</c> when
    /// <c>null</c>).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The lifespan is 0 or below: every token carries an expiry.</exception>
    public string Create(IEnumerable<Claim> claims, string? audience = null, int? lifeSpan = null)
    {
        var secretKey = Encoding.ASCII.GetBytes(_secret);
        var symmetricKey = new SymmetricSecurityKey(secretKey);

        lifeSpan ??= _defaultLifeSpan;
        if (lifeSpan <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lifeSpan), lifeSpan,
                "Every token carries an expiry: give a lifeSpan in seconds above 0, or leave it null for the configured LifeSpan.");
        }

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _authority,
            // no audience (null or whitespace): the configured one
            Audience = string.IsNullOrWhiteSpace(audience) ? _defaultAudience : audience,
            Expires = DateTime.UtcNow.AddSeconds(lifeSpan.Value),
            SigningCredentials = new SigningCredentials(symmetricKey, _algorithm),
            IssuedAt = _includeIssuedDate ? DateTime.UtcNow : null
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var token = tokenHandler.CreateToken(tokenDescriptor);
        return tokenHandler.WriteToken(token);
    }
    /// <summary>
    /// Whether <paramref name="token"/> is one the scheme <c>AddJwtAuthentication</c> registers with these options
    /// accepts: signed with the secret, from the <c>Authority</c> when one is set, for one of the audiences when any is
    /// set, and not expired (no clock skew).
    /// </summary>
    public async Task<bool> Validate(string token)
    {
        var secretKey = Encoding.ASCII.GetBytes(_secret);
        var symmetricKey = new SymmetricSecurityKey(secretKey);

        var audiences = JwtAudiences.Resolve(_validAudiences, _defaultAudience);
        var tokenHandler = new JsonWebTokenHandler();
        var validationParams = new TokenValidationParameters
        {
            IssuerSigningKey = symmetricKey,
            ValidIssuer = _authority,
            ValidateIssuer = _authority != null,
            ValidAudiences = audiences.Length > 0 ? audiences : null,
            // as the scheme: without an audience configured, a token's audience is not checked
            ValidateAudience = audiences.Length > 0,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero
        };
        var validateResult = await tokenHandler.ValidateTokenAsync(token, validationParams);

        return validateResult.IsValid;
    }
}