using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Regira.Entities.Attachments.Abstractions;
using Regira.Entities.Attachments.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Web.Endpoints;

namespace Regira.Entities.Web.Attachments.Services;

public class AttachmentUriResolver<TEntityAttachment>(LinkGenerator linkGenerator, IHttpContextAccessor httpContextAccessor, ILogger? logger = null)
    : AttachmentUriResolver<TEntityAttachment, int, int, int, Attachment>(linkGenerator, httpContextAccessor, logger)
    where TEntityAttachment : IEntityAttachment<int, int, int, Attachment>;


public class AttachmentUriResolver<TEntityAttachment, TEntityAttachmentKey, TObjectKey, TAttachmentKey, TAttachment>(LinkGenerator linkGenerator, IHttpContextAccessor httpContextAccessor, ILogger? logger = null)
    : IAttachmentUriResolver<TEntityAttachment>
    where TEntityAttachment : IEntity<TEntityAttachmentKey>, IEntityAttachment<TEntityAttachmentKey, TObjectKey, TAttachmentKey, TAttachment>
    where TAttachment : class, IAttachment<TAttachmentKey>, new()
{
    /// <summary>
    /// MVC derives a controller's route value from its class name minus the <c>Controller</c> suffix. Both the
    /// entity type name and its conventional plural are tried, so <c>ProductAttachmentController</c> and
    /// <c>ProductAttachmentsController</c> both resolve.
    /// </summary>
    private static readonly string[] ControllerNames = [typeof(TEntityAttachment).Name, $"{typeof(TEntityAttachment).Name}s"];

    private static int _unresolvedLogged;

    /// <summary>
    /// The scheme, host and base path every link starts with, e.g. <c>https://files.example.com/api</c>. <c>null</c>:
    /// the current request's, whose host comes from its <c>Host</c> header unless the host limits it with
    /// <c>AllowedHosts</c> or takes it from a proxy it trusts with the forwarded-headers middleware.
    /// </summary>
    public Uri? PublicBaseUrl
    {
        get;
        init => field = value == null ? null : AttachmentUriBase.Check(value);
    }

    public virtual string? Resolve(TEntityAttachment source)
    {
        var httpContext = httpContextAccessor.HttpContext;
        if (httpContext == null)
        {
            return null;// outside an active request (seeding, background work) — expected, not a misconfiguration
        }

        var scheme = PublicBaseUrl?.Scheme ?? httpContext.Request.Scheme;
        var host = PublicBaseUrl != null ? new HostString(PublicBaseUrl.Authority) : httpContext.Request.Host;
        var path = PublicBaseUrl != null ? new PathString(PublicBaseUrl.AbsolutePath.TrimEnd('/')) : httpContext.Request.PathBase;

        var byName = !string.IsNullOrWhiteSpace(source.Attachment?.FileName);
        object values = byName
            ? new { objectId = source.ObjectId, filename = source.Attachment!.FileName, inline = "true" }
            : new { id = source.Id, inline = "true" };

        // a mapped download endpoint (MapEntityEndpoints) is found by its name, an attachment controller's by the controller
        var endpointName = byName ? EntityEndpointNames.GetFileByName(typeof(TEntityAttachment)) : EntityEndpointNames.GetFile(typeof(TEntityAttachment));
        var mapped = linkGenerator.GetUriByName(endpointName, values, scheme, host, path);
        if (mapped != null)
        {
            return mapped;
        }

        foreach (var controller in ControllerNames)
        {
            var uri = linkGenerator.GetUriByAction(
                action: "GetFile",
                controller: controller,
                values: values,
                scheme: scheme,
                host: host,
                pathBase: path);
            if (uri != null)
            {
                return uri;
            }
        }

        LogUnresolved();
        return null;
    }

    /// <summary>
    /// A null Uri is not an error (the DTO stays valid), so resolution failure is reported once per attachment type
    /// rather than per row — without it the misconfiguration is invisible.
    /// </summary>
    private void LogUnresolved()
    {
        if (logger == null || Interlocked.Exchange(ref _unresolvedLogged, 1) == 1)
        {
            return;
        }

        logger.LogWarning(
            "Attachment Uri stays null for {AttachmentType}: neither MapEntityEndpoints() mapped its downloads nor does a mapped controller named \"{Controller}Controller\" or \"{ControllerPlural}Controller\" expose a \"GetFile\" action. Map its owner's endpoints, or name the attachment controller after the entity type and map it, or omit UseAttachmentUris() and compose download links from the attachment route.",
            typeof(TEntityAttachment).Name, ControllerNames[0], ControllerNames[1]);
    }
}


internal static class AttachmentUriBase
{
    // an absolute http(s) URL with no query, fragment or user info: what a link can start with
    public static Uri Check(Uri value)
        => value is { IsAbsoluteUri: true, Scheme: "http" or "https", Query: "", Fragment: "", UserInfo: "" }
            ? value
            : throw new ArgumentException("The public base URL is an absolute http or https URL without a query, fragment or user info.", nameof(value));
}
