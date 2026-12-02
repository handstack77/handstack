using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.DataObject;
using HandStack.Web.MessageContract.Message;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

using transact.Entity;

namespace transact.Extensions
{
    public static class RestServiceExtensions
    {
        public static bool IsAllowAuthorization(this HttpContext httpContext)
        {
            string remoteIP = httpContext.GetRemoteIpAddress().ToStringSafe();
            ArgumentNullException.ThrowIfNull(httpContext);
            bool isLocalRequest = httpContext.Connection.RemoteIpAddress != null && IPAddress.IsLoopback(httpContext.Connection.RemoteIpAddress);
            string? authorizationKey;
            if (isLocalRequest == true)
            {
                authorizationKey = httpContext.Request.GetContainValue("AuthorizationKey");
            }
            else
            {
                authorizationKey = httpContext.Request.GetHeaderValue("AuthorizationKey");
            }

            var isAllowClientIP = ModuleConfiguration.AllowClientIP.Contains("*") || ModuleConfiguration.AllowClientIP.Contains(remoteIP);
            return ModuleConfiguration.AuthorizationKey == authorizationKey || isAllowClientIP;
        }

        public static bool IsAllowMetadataAuthorization(this HttpContext httpContext)
        {
            if (ModuleConfiguration.SecurityHardening.LockdownMetadataEndpoints == false)
            {
                return httpContext.IsAllowAuthorization();
            }

            string remoteIP = httpContext.GetRemoteIpAddress().ToStringSafe();
            ArgumentNullException.ThrowIfNull(httpContext);
            bool isLocalRequest = httpContext.Connection.RemoteIpAddress != null && IPAddress.IsLoopback(httpContext.Connection.RemoteIpAddress);
            string? authorizationKey;
            if (isLocalRequest == true)
            {
                authorizationKey = httpContext.Request.GetContainValue("AuthorizationKey");
            }
            else
            {
                authorizationKey = httpContext.Request.GetHeaderValue("AuthorizationKey");
            }

            var isAuthorizationKeyMatched = string.IsNullOrWhiteSpace(ModuleConfiguration.AuthorizationKey) == false && ModuleConfiguration.AuthorizationKey == authorizationKey;
            var isExplicitAllowClientIP = remoteIP != "*" && ModuleConfiguration.AllowClientIP.Contains(remoteIP);

            return isAuthorizationKeyMatched || isExplicitAllowClientIP;
        }

        public static string GetTrustedClientIP(this HttpContext httpContext)
        {
            return httpContext.GetRemoteIpAddress().ToStringSafe();
        }

        public static bool IsBypassAuthorizeIP(this HttpContext httpContext, string? requestSourceIP, bool allowLocalhostBypass)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            if (ModuleConfiguration.BypassAuthorizeIP.Contains("*"))
            {
                return true;
            }

            var hardening = ModuleConfiguration.SecurityHardening;

            if (allowLocalhostBypass == true && hardening.TrustedLocalhostBypass == true)
            {
                if (hardening.EnforceRealClientIP == true)
                {
                    var remoteIpAddress = httpContext.Connection.RemoteIpAddress;
                    if (remoteIpAddress != null && IPAddress.IsLoopback(remoteIpAddress) == true)
                    {
                        return true;
                    }
                }
                else if (httpContext.Request.Host.ToString().StartsWith("localhost") == true)
                {
                    return true;
                }
            }

            var candidateIP = hardening.EnforceRealClientIP == true
                ? httpContext.GetTrustedClientIP()
                : requestSourceIP.ToStringSafe();

            if (string.IsNullOrWhiteSpace(candidateIP) == true)
            {
                return false;
            }

            foreach (var ip in ModuleConfiguration.BypassAuthorizeIP)
            {
                if (string.IsNullOrWhiteSpace(ip) == false && candidateIP.IndexOf(ip) > -1)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsRateLimited(this HttpContext httpContext, string? operatorID, string? token, out string exceededReason)
        {
            exceededReason = "";
            var rateLimit = ModuleConfiguration.SecurityHardening.RateLimit;
            if (rateLimit == null || rateLimit.Enabled == false)
            {
                return false;
            }

            var clientIP = httpContext.GetTrustedClientIP();
            if (rateLimit.PerIpPerMinute > 0 && string.IsNullOrWhiteSpace(clientIP) == false)
            {
                if (TransactRateLimiter.TryAcquire($"ip:{clientIP}", rateLimit.PerIpPerMinute, out var ipCount) == false)
                {
                    exceededReason = $"IP '{clientIP}' 분당 요청 한도 초과({ipCount}/{rateLimit.PerIpPerMinute})";
                    return true;
                }
            }

            var tokenKey = string.IsNullOrWhiteSpace(token) == false ? token : operatorID;
            if (rateLimit.PerTokenPerMinute > 0 && string.IsNullOrWhiteSpace(tokenKey) == false)
            {
                if (TransactRateLimiter.TryAcquire($"token:{tokenKey}", rateLimit.PerTokenPerMinute, out var tokenCount) == false)
                {
                    exceededReason = $"토큰 분당 요청 한도 초과({tokenCount}/{rateLimit.PerTokenPerMinute})";
                    return true;
                }
            }

            return false;
        }

        public static bool TryValidateInputLimits(TransactionRequest request, out string exceptionText)
        {
            ArgumentNullException.ThrowIfNull(request);

            exceptionText = "";
            var hardening = ModuleConfiguration.SecurityHardening;

            if (hardening.MaxRoutes > 0 && request.System?.Routes != null && request.System.Routes.Count > hardening.MaxRoutes)
            {
                exceptionText = $"요청 경로 수 한도 초과({request.System.Routes.Count} > {hardening.MaxRoutes})";
                return false;
            }

            if (hardening.MaxDataMapSetCount > 0 && request.PayLoad != null)
            {
                var rawCount = request.PayLoad.DataMapSetRaw?.Count ?? 0;
                var setCount = request.PayLoad.DataMapSet?.Count ?? 0;
                var mapSetCount = Math.Max(rawCount, setCount);
                if (mapSetCount > hardening.MaxDataMapSetCount)
                {
                    exceptionText = $"입력 데이터맵 수 한도 초과({mapSetCount} > {hardening.MaxDataMapSetCount})";
                    return false;
                }
            }

            return true;
        }

        public static Regex CreatePermissionRegex(string pattern)
        {
            var timeoutMilliseconds = ModuleConfiguration.SecurityHardening.RegexTimeoutMilliseconds;
            var matchTimeout = timeoutMilliseconds > 0 ? TimeSpan.FromMilliseconds(timeoutMilliseconds) : Regex.InfiniteMatchTimeout;
            return new Regex(pattern, RegexOptions.None, matchTimeout);
        }

        public static void Append(this List<DynamicParameter> parameters, string parameterName, DbType dbType, object? value)
        {
            ArgumentNullException.ThrowIfNull(parameters);

            parameters.Add(new DynamicParameter() { ParameterName = parameterName, DbType = dbType.ToString(), Value = value });
        }

        public static object? Value(this List<TransactField> parameters, string prop)
        {
            object? val = null;
            ArgumentNullException.ThrowIfNull(parameters);
            foreach (var item in parameters)
            {
                if (item.FieldID == prop)
                {
                    val = item.Value;
                    break;
                }
            }

            return val;
        }

        public static Model? GetBusinessModel(this List<Model> models, string modelID)
        {
            Model? result = null;
            lock (models)
            {
                var findModels = from item in models
                                 where item.Name == modelID
                                 select item;

                result = findModels.FirstOrDefault();
            }

            return result;
        }

        public static bool IsContain(this List<DatabaseColumn> dbColumns, string columnName)
        {
            var cols = from item in dbColumns
                       where item.Name == columnName
                       select item;

            return cols.Any();
        }
    }

    internal static class TransactRateLimiter
    {
        private static readonly MemoryCache cache = new(new MemoryCacheOptions());

        private sealed class Counter
        {
            public int Count;
        }

        public static bool TryAcquire(string key, int limitPerMinute, out int currentCount)
        {
            currentCount = 0;
            if (limitPerMinute <= 0)
            {
                return true;
            }

            var minuteBucket = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60;
            var cacheKey = $"{key}|{minuteBucket}";
            var counter = cache.GetOrCreate(cacheKey, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2);
                return new Counter();
            })!;

            lock (counter)
            {
                counter.Count++;
                currentCount = counter.Count;
                return counter.Count <= limitPerMinute;
            }
        }
    }

    public enum CommonDbType
    {
        BigInt = 0,
        Binary = 1,
        Bit = 2,
        Char = 3,
        DateTime = 4,
        Decimal = 5,
        Float = 6,
        Image = 7,
        Int = 8,
        Money = 9,
        NChar = 10,
        NText = 11,
        NVarChar = 12,
        Real = 13,
        UniqueIdentifier = 14,
        SmallDateTime = 15,
        SmallInt = 16,
        SmallMoney = 17,
        Text = 18,
        Timestamp = 19,
        TinyInt = 20,
        VarBinary = 21,
        VarChar = 22,
        Variant = 23,
        Xml = 25,
        Udt = 29,
        Structured = 30,
        Date = 31,
        Time = 32,
        DateTime2 = 33,
        DateTimeOffset = 34,
    }
}


