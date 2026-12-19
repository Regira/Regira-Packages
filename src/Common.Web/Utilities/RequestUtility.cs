using System.Net;
using Microsoft.AspNetCore.Http;

namespace Regira.Web.Utilities;

public static class RequestUtility
{
    extension(HttpRequest request)
    {
        public string CurrentUrl()
        {
            return $"{request.Scheme}://{request.Host}{request.Path}{request.QueryString}";
        }

        public Uri GetBaseUrl()
        {
            return request.GetAbsoluteUrl();
        }

        /// <summary>
        /// <paramref name="relativeUrl"/> on the request's own scheme and host, or the root of that host when it is empty.
        /// </summary>
        /// <remarks>
        /// The scheme and host are the request's: its <c>Host</c> header, which the client writes, unless the host limits it
        /// with <c>AllowedHosts</c>, or takes them from a proxy it trusts with the forwarded-headers middleware. Redirect to
        /// the absolute URL returned, not to its path: a path such as <c>//host</c> read on its own leads to another host.
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// <paramref name="relativeUrl"/> leads to another scheme or host: an absolute URL on another scheme or host, a
        /// scheme-relative one (<c>//host</c>, <c>/\host</c>, <c>\\host</c>), one starting with whitespace or a control
        /// character, which a URL parser drops, or one that does not parse as a URL.
        /// </exception>
        public Uri GetAbsoluteUrl(string? relativeUrl = null)
        {
            var baseUri = new Uri($"{request.Scheme}://{request.Host.Value}");
            if (string.IsNullOrEmpty(relativeUrl))
            {
                return new Uri(baseUri.ToString());
            }
            // the parser drops leading whitespace and control characters, reads \ as /, and takes //host as another host
            if (char.IsWhiteSpace(relativeUrl[0]) || char.IsControl(relativeUrl[0])
                || relativeUrl.Length > 1 && relativeUrl[0] is '/' or '\\' && relativeUrl[1] is '/' or '\\')
            {
                throw new ArgumentException("The URL is not relative to this host.", nameof(relativeUrl));
            }
            if (!Uri.TryCreate(baseUri, relativeUrl, out var absolute)
                || Uri.Compare(absolute, baseUri, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
            {
                throw new ArgumentException("The URL is not relative to this host.", nameof(relativeUrl));
            }
            return absolute;
        }

        public Uri? GetReferrer()
        {
            return request.GetTypedHeaders().Referer;
        }

        public IPAddress? GetIPAddress()
        {
            return request.HttpContext.Connection.RemoteIpAddress;
        }
    }
}