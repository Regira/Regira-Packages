namespace Regira.Office.Clients.DependencyInjection;

public class OfficeClientOptions
{
    public string BaseUrl { get; set; } = null!;
    [Obsolete("Use License instead: services.UseRegira(LICENSE_KEY). Will be removed in v7.", false)]
    public string? ApiKey { get; set; }
}
