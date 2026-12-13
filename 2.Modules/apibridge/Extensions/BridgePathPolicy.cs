using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

using apibridge.Entity;

namespace apibridge.Extensions
{
    public static partial class BridgePathPolicy
    {
        public const string GlobalIDHeaderName = "X-HandStack-GlobalID";
        public const string AdminTokenHeaderName = "X-Admin-Token";

        private static readonly string[] reservedPathPrefixes = ["/admin", "/health"];

        private static readonly HashSet<string> blockedRequestHeaders = new(StringComparer.OrdinalIgnoreCase)
        {
            "Host", "Connection", "Keep-Alive", "Proxy-Connection", "Proxy-Authenticate", "Proxy-Authorization",
            "TE", "Trailer", "Transfer-Encoding", "Upgrade", "Content-Length", "Cookie",
            "AuthorizationKey", AdminTokenHeaderName, "X-Api-Key", GlobalIDHeaderName,
            "X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto", "Forwarded", "X-Real-IP"
        };

        private static readonly HashSet<string> blockedResponseHeaders = new(StringComparer.OrdinalIgnoreCase)
        {
            "Connection", "Keep-Alive", "Proxy-Connection", "Proxy-Authenticate", "TE", "Trailer",
            "Transfer-Encoding", "Upgrade", "Set-Cookie"
        };

        private static readonly HashSet<string> allowedMethods = new(StringComparer.OrdinalIgnoreCase)
        {
            "GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"
        };

        public static bool IsValidServerID(string? serverID)
        {
            return string.IsNullOrWhiteSpace(serverID) == false && ServerIDRegex().IsMatch(serverID);
        }

        public static bool IsAllowedMethod(string? method)
        {
            return string.IsNullOrWhiteSpace(method) == false && allowedMethods.Contains(method);
        }

        public static bool IsBlockedRequestHeader(string headerName)
        {
            return blockedRequestHeaders.Contains(headerName);
        }

        public static bool IsBlockedResponseHeader(string headerName)
        {
            return blockedResponseHeaders.Contains(headerName);
        }

        public static bool TryNormalizePath(string? path, out string normalizedPath, out string error)
        {
            normalizedPath = "";
            error = "";

            if (string.IsNullOrWhiteSpace(path))
            {
                error = "경로가 비어 있습니다";
                return false;
            }

            var candidate = path.Trim();
            if (candidate.Contains("://", StringComparison.Ordinal) || candidate.StartsWith("//", StringComparison.Ordinal) || candidate.Contains('\\'))
            {
                error = "절대 URL이나 역슬래시 경로는 사용할 수 없습니다";
                return false;
            }

            if (candidate.StartsWith('/') == false)
            {
                error = "경로는 '/'로 시작해야 합니다";
                return false;
            }

            var queryIndex = candidate.IndexOfAny(['?', '#']);
            var pathPart = queryIndex > -1 ? candidate[..queryIndex] : candidate;
            if (pathPart.Contains('%'))
            {
                if (HasMalformedPercentEncoding(pathPart))
                {
                    error = "경로 인코딩을 해석할 수 없습니다";
                    return false;
                }

                string decoded;
                try
                {
                    decoded = Uri.UnescapeDataString(pathPart);
                }
                catch (UriFormatException)
                {
                    error = "경로 인코딩을 해석할 수 없습니다";
                    return false;
                }

                if (decoded.Contains('\\') || decoded.Contains('\0'))
                {
                    error = "경로에 허용되지 않는 문자가 있습니다";
                    return false;
                }

                if (HasDotSegment(decoded))
                {
                    error = "상위 경로('..')는 사용할 수 없습니다";
                    return false;
                }
            }

            if (HasDotSegment(pathPart))
            {
                error = "상위 경로('..')는 사용할 수 없습니다";
                return false;
            }

            normalizedPath = pathPart;
            return true;
        }

        public static bool IsReservedPath(string normalizedPath)
        {
            var decoded = SafeUnescape(normalizedPath);
            return reservedPathPrefixes.Any(prefix => MatchesPrefix(decoded, prefix));
        }

        public static bool IsAllowedRelayPath(ApiServerDefinition definition, string? path, out string normalizedPath, out string error)
        {
            ArgumentNullException.ThrowIfNull(definition);

            if (TryNormalizePath(path, out normalizedPath, out error) == false)
            {
                return false;
            }

            if (IsReservedPath(normalizedPath))
            {
                error = "관리·상태 경로는 중개할 수 없습니다";
                return false;
            }

            var prefixes = definition.RelayPathPrefixes ?? [];
            if (prefixes.Count == 0)
            {
                error = "중개 허용 경로(RelayPathPrefixes)가 설정되지 않았습니다";
                return false;
            }

            var decoded = SafeUnescape(normalizedPath);
            if (prefixes.Any(prefix => string.IsNullOrWhiteSpace(prefix) == false && MatchesPrefix(decoded, prefix.Trim())) == false)
            {
                error = "중개 허용 경로(RelayPathPrefixes)에 포함되지 않은 경로입니다";
                return false;
            }

            return true;
        }

        public static string CombineUrl(string baseUrl, string path, string queryString = "")
        {
            var trimmedBase = baseUrl.TrimEnd('/');
            var result = trimmedBase + path;
            if (string.IsNullOrWhiteSpace(queryString) == false)
            {
                result += queryString.StartsWith('?') ? queryString : "?" + queryString;
            }

            return result;
        }

        private static bool MatchesPrefix(string path, string prefix)
        {
            if (prefix.EndsWith('/'))
            {
                return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    || path.Equals(prefix.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
            }

            return path.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasMalformedPercentEncoding(string path)
        {
            for (var index = 0; index < path.Length; index++)
            {
                if (path[index] != '%')
                {
                    continue;
                }

                if (index + 2 >= path.Length || Uri.IsHexDigit(path[index + 1]) == false || Uri.IsHexDigit(path[index + 2]) == false)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasDotSegment(string path)
        {
            return path.Split('/').Any(segment => segment == ".." || segment == ".");
        }

        private static string SafeUnescape(string value)
        {
            try
            {
                return Uri.UnescapeDataString(value);
            }
            catch (UriFormatException)
            {
                return value;
            }
        }

        [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
        private static partial Regex ServerIDRegex();
    }
}
