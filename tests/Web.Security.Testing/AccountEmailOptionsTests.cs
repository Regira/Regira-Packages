using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Regira.Security.Authentication.Web.Controllers;
using Regira.Security.Authentication.Web.Models;
using Shouldly;
using Xunit;

namespace Web.Security.Testing;

// The registration the guides recommend: bound from configuration and validated on start, so a host without an origin
// stops at startup instead of failing its first password recovery. The host runs IStartupValidator when it starts.
public class AccountEmailOptionsTests
{
    [Fact]
    public void ValidatedOnStart_WithoutAnOrigin_StopsTheHost()
    {
        using var provider = Register(new() { ["Authentication:AccountEmails:SiteName"] = "Example" });

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate())
            .Message.ShouldContain("lists no origin");
    }

    [Fact]
    public void ValidatedOnStart_WithAnOrigin_BindsIt()
    {
        using var provider = Register(new()
        {
            ["Authentication:AccountEmails:SiteName"] = "Example",
            ["Authentication:AccountEmails:AllowedOrigins:0"] = "https://app.example.com"
        });

        provider.GetRequiredService<IStartupValidator>().Validate();
        var options = provider.GetRequiredService<IOptions<AccountEmailOptions>>().Value;
        options.AllowedOrigins.Single().ShouldBe("https://app.example.com");
        options.SiteName.ShouldBe("Example");
    }

    // Without AllowedPages, any page on an allowed origin gets a link
    [Theory]
    [InlineData("https://app.example.com/reset-password")]
    [InlineData("https://app.example.com/somewhere/else")]
    [InlineData("https://app.example.com/#/reset-password")]
    public void FindAllowedPage_WithoutAllowedPages_TakesAnyPageOnTheOrigin(string url)
        => Options().FindAllowedPage(url).ShouldNotBeNull();

    // With AllowedPages, a link opens one of those pages only: same path and same fragment; the query is replaced
    [Theory]
    [InlineData("https://app.example.com/reset-password", true)]
    [InlineData("https://app.example.com/reset-password?next=x", true)]
    [InlineData("https://APP.example.com/reset-password", true)]
    [InlineData("https://app.example.com/#/confirm-email", true)]
    [InlineData("https://app.example.com/Reset-Password", false)]
    [InlineData("https://app.example.com/reset-password/", false)]
    [InlineData("https://app.example.com/reset-password#elsewhere", false)]
    [InlineData("https://app.example.com/somewhere/else", false)]
    [InlineData("https://app.example.com/", false)]
    [InlineData("https://app.example.com/#/elsewhere", false)]
    [InlineData("https://other.example.com/reset-password", false)]
    public void FindAllowedPage_WithAllowedPages_TakesThosePagesOnly(string url, bool allowed)
    {
        var options = Options();
        options.AllowedPages.Add("https://app.example.com/reset-password");
        options.AllowedPages.Add("https://app.example.com/#/confirm-email");

        (options.FindAllowedPage(url) != null).ShouldBe(allowed);
    }

    // A page listed on an origin that is not allowed opens nothing: both lists must hold it
    [Fact]
    public void FindAllowedPage_PageOnAnOriginNotAllowed_IsRefused()
    {
        var options = Options();
        options.AllowedPages.Add("https://other.example.com/reset-password");

        options.FindAllowedPage("https://other.example.com/reset-password").ShouldBeNull();
    }

    [Fact]
    public void FindAllowedPage_AllowedPageThatIsNoUrl_Throws()
    {
        var options = Options();
        options.AllowedPages.Add("/reset-password");

        Should.Throw<InvalidOperationException>(() => options.FindAllowedPage("https://app.example.com/reset-password"))
            .Message.ShouldContain("AllowedPages");
    }

    private static AccountEmailOptions Options() => new() { AllowedOrigins = ["https://app.example.com"] };

    // as in security.instructions → Mailed links: allowed origins
    private static ServiceProvider Register(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddOptions<AccountEmailOptions>()
            .Bind(configuration.GetSection("Authentication:AccountEmails"))
            .Validate(o => o.AllowedOrigins.Count > 0, "Authentication:AccountEmails:AllowedOrigins lists no origin.")
            .ValidateOnStart();
        return services.BuildServiceProvider();
    }
}
