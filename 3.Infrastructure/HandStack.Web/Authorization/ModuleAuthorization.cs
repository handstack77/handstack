using System;
using System.Collections.Generic;
using System.Net;
using System.Security.Cryptography;
using System.Text;

using HandStack.Web.Extensions;

using Microsoft.AspNetCore.Http;

namespace HandStack.Web.Authorization
{
    public static class ModuleAuthorization
    {
        public const string AuthorizationKeyHeaderName = "AuthorizationKey";

        private const string HostAccessIDPlaceholder = "HANDSTACK_HOSTACCESSID";

        private const string DerivationContext = "HANDSTACK_MODULE_AUTHORIZATION";

        private static readonly string[] ProxyHeaderNames =
        [
            "X-Forwarded-For",
            "X-Forwarded-Host",
            "X-Forwarded-Proto",
            "X-Original-For",
            "Forwarded",
            "X-Real-IP",
            "X-Client-IP",
            "CF-Connecting-IP",
            "True-Client-IP",
            "Via"
        ];

        private static readonly Lazy<string> processRandomKey = new(() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant());

        public static string ResolveAuthorizationKey(string? configuredKey)
        {
            return string.IsNullOrWhiteSpace(configuredKey) == false ? configuredKey : DeriveAuthorizationKey();
        }

        public static string DeriveAuthorizationKey()
        {
            return DeriveAuthorizationKey(GlobalConfiguration.HostAccessID);
        }

        public static string DeriveAuthorizationKey(string? hostAccessID)
        {
            if (string.IsNullOrWhiteSpace(hostAccessID) == true || string.Equals(hostAccessID.Trim(), HostAccessIDPlaceholder, StringComparison.OrdinalIgnoreCase) == true)
            {
                return processRandomKey.Value;
            }

            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(DerivationContext + ":" + hostAccessID));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        public static bool IsAllowed(HttpContext httpContext, string? authorizationKey, IEnumerable<string>? allowClientIP, bool allowWildcard = true)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            return IsLocalDirectRequest(httpContext) == true
                || IsAuthorizationKeyMatched(httpContext, authorizationKey) == true
                || IsAllowedClientIP(httpContext, allowClientIP, allowWildcard) == true;
        }

        public static bool IsLocalDirectRequest(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            var remoteIpAddress = httpContext.Connection.RemoteIpAddress;
            if (remoteIpAddress == null)
            {
                return false;
            }

            foreach (var headerName in ProxyHeaderNames)
            {
                if (httpContext.Request.Headers.ContainsKey(headerName) == true)
                {
                    return false;
                }
            }

            if (IPAddress.IsLoopback(remoteIpAddress) == true)
            {
                return true;
            }

            var localIpAddress = httpContext.Connection.LocalIpAddress;
            return localIpAddress != null && NormalizeIPAddress(remoteIpAddress).Equals(NormalizeIPAddress(localIpAddress)) == true;
        }

        public static bool IsAuthorizationKeyMatched(HttpContext httpContext, string? authorizationKey)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            if (string.IsNullOrWhiteSpace(authorizationKey) == true)
            {
                return false;
            }

            var requestKey = httpContext.Request.GetHeaderValue(AuthorizationKeyHeaderName);
            if (string.IsNullOrWhiteSpace(requestKey) == true)
            {
                return false;
            }

            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(authorizationKey), Encoding.UTF8.GetBytes(requestKey));
        }

        public static bool IsAllowedClientIP(HttpContext httpContext, IEnumerable<string>? allowClientIP, bool allowWildcard = true)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            if (allowClientIP == null)
            {
                return false;
            }

            string? remoteIP = null;
            foreach (var item in allowClientIP)
            {
                var allowedIP = item?.Trim();
                if (string.IsNullOrEmpty(allowedIP) == true)
                {
                    continue;
                }

                if (allowedIP == "*")
                {
                    if (allowWildcard == true)
                    {
                        return true;
                    }

                    continue;
                }

                remoteIP ??= httpContext.GetRemoteIpAddress();
                if (string.Equals(allowedIP, remoteIP, StringComparison.OrdinalIgnoreCase) == true)
                {
                    return true;
                }
            }

            return false;
        }

        private static IPAddress NormalizeIPAddress(IPAddress ipAddress)
        {
            return ipAddress.IsIPv4MappedToIPv6 == true ? ipAddress.MapToIPv4() : ipAddress;
        }
    }
}
