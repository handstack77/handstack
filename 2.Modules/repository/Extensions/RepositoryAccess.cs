using System;
using System.Linq;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;
using HandStack.Web;
using HandStack.Web.Authorization;

using Microsoft.AspNetCore.Http;

namespace repository.Extensions
{
    public static class RepositoryAccess
    {
        public static async Task<bool> IsAllowedDownloadAsync(HttpContext httpContext, string? accessMethod)
        {
            switch (accessMethod)
            {
                case "public":
                    return true;
                case "private":
                    return await IsSignedInAsync(httpContext);
                default:
                    return IsAllowedReferer(httpContext);
            }
        }

        public static void ApplyFileSandbox(HttpContext httpContext, string? contentType)
        {
            var headers = httpContext.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            if (string.Equals(contentType, "application/pdf", StringComparison.OrdinalIgnoreCase) == true)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(GlobalConfiguration.ContentSecurityPolicy) == false && headers.ContainsKey("Content-Security-Policy") == false)
            {
                headers.Append("Content-Security-Policy", GlobalConfiguration.ContentSecurityPolicy);
            }

            headers.Append("Content-Security-Policy", "sandbox allow-scripts allow-forms allow-popups allow-modals allow-downloads");
        }

        public static string GetPostMessageTargetOrigin(HttpContext httpContext)
        {
            return Uri.TryCreate(httpContext.Request.Headers.Origin.ToString(), UriKind.Absolute, out var origin) == true && IsAllowedUri(httpContext, origin) == true
                ? origin.GetLeftPart(UriPartial.Authority)
                : "/";
        }

        private static async Task<bool> IsSignedInAsync(HttpContext httpContext)
        {
            if (await httpContext.AuthenticateMemberAsync() != null)
            {
                return true;
            }

            var token = httpContext.Request.Cookies["BearerToken"];
            if (string.IsNullOrWhiteSpace(token) == true)
            {
                token = httpContext.Request.Headers["BearerToken"];
            }

            if (string.IsNullOrWhiteSpace(token) == true)
            {
                token = httpContext.Request.Query["BearerToken"];
            }

            return MemberAuthentication.TryReadHostBearerToken(token.ToStringSafe(), out _, out _);
        }

        private static bool IsAllowedReferer(HttpContext httpContext)
        {
            return Uri.TryCreate(httpContext.Request.Headers.Referer.ToString(), UriKind.Absolute, out var referer) == true && IsAllowedUri(httpContext, referer) == true;
        }

        private static bool IsAllowedUri(HttpContext httpContext, Uri uri)
        {
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            {
                return false;
            }

            var requestHost = httpContext.Request.Host;
            if (string.Equals(uri.Host, requestHost.Host, StringComparison.OrdinalIgnoreCase) == true
                && (requestHost.Port.HasValue == true ? uri.Port == requestHost.Port.Value : uri.IsDefaultPort == true))
            {
                return true;
            }

            return GlobalConfiguration.WithOrigins.Any(item => Uri.TryCreate(item, UriKind.Absolute, out var origin) == true
                && origin.Scheme == uri.Scheme
                && string.Equals(origin.Host, uri.Host, StringComparison.OrdinalIgnoreCase) == true
                && origin.Port == uri.Port);
        }
    }
}
