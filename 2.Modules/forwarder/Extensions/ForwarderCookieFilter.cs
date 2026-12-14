using System;
using System.Collections.Generic;
using System.Linq;

using forwarder.Entity;

using HandStack.Web;

namespace forwarder.Extensions
{
    public static class ForwarderCookieFilter
    {
        public static string FilterRequestCookie(IEnumerable<string?> cookieHeaders, string requestKey)
        {
            ModuleConfiguration.ForwardCookies.TryGetValue(requestKey, out var allowedNames);
            var cookies = cookieHeaders
                .SelectMany(header => (header ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Where(cookie => GetCookieNames(cookie).All(name => IsHostCookie(name) == false || allowedNames?.Contains(name, StringComparer.OrdinalIgnoreCase) == true));
            return string.Join("; ", cookies);
        }

        public static IEnumerable<string> FilterResponseCookies(IEnumerable<string> setCookies)
        {
            return setCookies.Where(setCookie => GetCookieNames(setCookie).Any(IsHostCookie) == false);
        }

        private static IEnumerable<string> GetCookieNames(string cookie)
        {
            return cookie.Split(';', 2)[0]
                .Split(',')
                .Select(segment => segment.Trim().TrimStart('=').Split('=', 2)[0].Trim());
        }

        private static bool IsHostCookie(string name)
        {
            var prefix = GlobalConfiguration.CookiePrefixName;
            var sessionCookieName = GlobalConfiguration.SessionCookieName;
            return (string.IsNullOrEmpty(prefix) == false && name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase) == true)
                || (string.IsNullOrEmpty(sessionCookieName) == false && string.Equals(name, sessionCookieName, StringComparison.OrdinalIgnoreCase) == true)
                || string.Equals(name, "X-CSRF-TOKEN", StringComparison.OrdinalIgnoreCase) == true
                || name.StartsWith(".AspNetCore.", StringComparison.OrdinalIgnoreCase) == true;
        }
    }
}
