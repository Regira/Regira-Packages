using Regira.Security.Authentication.Web.Constants;
using System.ComponentModel.DataAnnotations;

namespace Regira.Security.Authentication.Web.Models;

/// <summary>
/// The body of <c>POST auth?clientApp=…</c>. <c>clientApp</c>, the token audience, is an optional query parameter, not a
/// member of this body. Without it the token carries the configured audience (<c>Jwt:Audience</c>), where a token for
/// that audience validates (with several JWT schemes, the last-registered one's), or the request answers <c>400</c>; one that is sent is, where the JWT scheme configures
/// audiences, one of them, or the request answers <c>400</c>.
/// </summary>
public record AuthenticateInput
{
    [Required, MaxLength(AccountInputLimits.UserName)]
    public string Username { get; set; } = null!;
    [Required, MaxLength(AccountInputLimits.Password)]
    public string Password { get; set; } = null!;
}