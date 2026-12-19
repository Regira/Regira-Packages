using Microsoft.AspNetCore.Http;
using Regira.Web.Utilities;

namespace Web.HTML.Testing;

/// <summary>
/// <see cref="RequestUtility"/>'s absolute URL stays on the request's own scheme and host: an input that a URL parser
/// reads as another host is refused.
/// </summary>
[TestFixture]
public class RequestUtilityTests
{
    private static HttpRequest Request()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("app.example.com");
        return context.Request;
    }

    [TestCase(null, "https://app.example.com/")]
    [TestCase("", "https://app.example.com/")]
    [TestCase("/files/1", "https://app.example.com/files/1")]
    [TestCase("files/1?inline=true", "https://app.example.com/files/1?inline=true")]
    [TestCase("/a//b", "https://app.example.com/a//b")]
    public void A_Relative_Url_Lands_On_The_Requests_Host(string? relative, string expected)
    {
        Assert.That(Request().GetAbsoluteUrl(relative).ToString(), Is.EqualTo(expected));
    }

    [TestCase("//elsewhere.example/x")]
    [TestCase("/\\elsewhere.example/x")]
    [TestCase("\\\\elsewhere.example/x")]
    [TestCase("\\/elsewhere.example/x")]
    [TestCase("https://elsewhere.example/x")]
    [TestCase("http://app.example.com/x")]
    [TestCase("javascript:alert(1)")]
    [TestCase(" //elsewhere.example/x")]
    [TestCase("\t//elsewhere.example/x")]
    [TestCase("\u0001//elsewhere.example/x")]
    [TestCase("\n/x")]
    [TestCase("http:elsewhere.example")]    // another scheme without slashes: not a URL the parser can read
    [TestCase("http://[elsewhere")]
    public void A_Url_That_Leads_Elsewhere_Is_Refused(string relative)
    {
        Assert.Throws<ArgumentException>(() => Request().GetAbsoluteUrl(relative));
    }
}
