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
            if (Uri.TryCreate(httpContext.Request.Headers.Referer.ToString(), UriKind.Absolute, out var referer) == false
                || (referer.Scheme != Uri.UriSchemeHttp && referer.Scheme != Uri.UriSchemeHttps))
            {
                return false;
            }

            var requestHost = httpContext.Request.Host;
            if (string.Equals(referer.Host, requestHost.Host, StringComparison.OrdinalIgnoreCase) == true
                && (requestHost.Port.HasValue == true ? referer.Port == requestHost.Port.Value : referer.IsDefaultPort == true))
            {
                return true;
            }

            return GlobalConfiguration.WithOrigins.Any(item => Uri.TryCreate(item, UriKind.Absolute, out var origin) == true
                && origin.Scheme == referer.Scheme
                && string.Equals(origin.Host, referer.Host, StringComparison.OrdinalIgnoreCase) == true
                && origin.Port == referer.Port);
        }
    }
}
