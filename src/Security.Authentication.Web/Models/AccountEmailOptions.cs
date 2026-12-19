namespace Regira.Security.Authentication.Web.Models;

/// <summary>
/// What the password-reset and email-confirmation mails may carry. Bound from configuration, so the application decides
/// where a mailed token can go and what the mail is called — never the caller who asked for it.
/// <para>
/// Read per request by <c>PasswordControllerBase</c> and <c>UserControllerBase</c> through <c>IOptions</c>, e.g.
/// <c>services.Configure&lt;AccountEmailOptions&gt;(configuration.GetSection("Authentication:AccountEmails"))</c>.
/// </para>
/// </summary>
public class AccountEmailOptions
{
    /// <summary>
    /// The origins (scheme, host and port, e.g. <c>https://app.example.com</c>) the page a mailed link opens may be on.
    /// A request's <c>siteUrl</c> or <c>confirmEmailUrl</c> on another origin answers <c>400</c>.
    /// <para>
    /// With none listed, a request that needs a link throws <see cref="InvalidOperationException"/>: a link the caller
    /// chose would hand a genuine token to whoever chose it.
    /// </para>
    /// </summary>
    public ICollection<string> AllowedOrigins { get; set; } = [];

    /// <summary>
    /// The pages a mailed link may open, as absolute URLs (<c>https://app.example.com/reset-password</c>, or a hash route
    /// such as <c>https://app.example.com/#/reset-password</c>). With any listed, a request's <c>siteUrl</c> or
    /// <c>confirmEmailUrl</c> must be one of them: the same origin, the same path (case-sensitive) and the same
    /// fragment, a page without a fragment matching only a page without one; its query is ignored, as the link replaces
    /// it. Each page's origin is one of <see cref="AllowedOrigins"/> too. With none listed, any page on an allowed origin
    /// gets a link: list the reset and confirm pages so a caller cannot choose another page on the origin, one that
    /// might pass the link's token on.
    /// </summary>
    public ICollection<string> AllowedPages { get; set; } = [];

    /// <summary>The application's name, which starts the password-reset mail's subject ("Example Password Reset").</summary>
    public string? SiteName { get; set; }
}
