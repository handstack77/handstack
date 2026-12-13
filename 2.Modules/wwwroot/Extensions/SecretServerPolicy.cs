using System;
using System.Collections.Generic;
using System.Linq;

namespace wwwroot.Extensions
{
    public static class SecretServerPolicy
    {
        public static bool TryCreateRequestUri(string? baseUrl, string? keyName, int serverPort, IEnumerable<string>? allowedBaseUrls, out Uri? requestUri)
        {
            requestUri = null;
            if (string.IsNullOrWhiteSpace(keyName) == true || keyName == "." || keyName == "..")
            {
                return false;
            }

            var selfBaseUrl = $"http://localhost:{serverPort}";
            var targetBaseUrl = Normalize(string.IsNullOrWhiteSpace(baseUrl) == true ? selfBaseUrl : baseUrl);
            if (targetBaseUrl == null)
            {
                return false;
            }

            var isAllowed = string.Equals(targetBaseUrl, selfBaseUrl, StringComparison.Ordinal) == true
                || (allowedBaseUrls ?? []).Any(item => string.Equals(targetBaseUrl, Normalize(item), StringComparison.Ordinal) == true);
            if (isAllowed == false)
            {
                return false;
            }

            requestUri = new Uri($"{targetBaseUrl}/secrets/{Uri.EscapeDataString(keyName)}");
            return true;
        }

        private static string? Normalize(string? url)
        {
            if (Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) == false
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || uri.UserInfo.Length > 0
                || uri.Query.Length > 0
                || uri.Fragment.Length > 0)
            {
                return null;
            }

            return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        }
    }
}
