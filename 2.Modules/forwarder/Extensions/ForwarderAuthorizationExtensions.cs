using System;
using System.Linq;
using System.Net;

using forwarder.Entity;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.Authorization;
using HandStack.Web.Extensions;
using HandStack.Web.Helper;
using HandStack.Web.MessageContract.DataObject;

using Microsoft.AspNetCore.Http;

namespace forwarder.Extensions
{
    public static class ForwarderAuthorizationExtensions
    {
        private static readonly string[] LocalClientNames = ["127.0.0.1", "::1", "localhost"];

        public static bool IsAllowAuthorization(this HttpContext httpContext)
        {
            var remoteIP = httpContext.GetRemoteIpAddress().ToStringSafe();
            ArgumentNullException.ThrowIfNull(httpContext);
            var isLocalRequest = httpContext.Connection.RemoteIpAddress != null && IPAddress.IsLoopback(httpContext.Connection.RemoteIpAddress);
            var authorizationKey = isLocalRequest
                ? httpContext.Request.GetContainValue("AuthorizationKey")
                : httpContext.Request.GetHeaderValue("AuthorizationKey");

            var isAllowClientIP = ModuleConfiguration.AllowClientIP.Contains("*") || ModuleConfiguration.AllowClientIP.Any(item => item == remoteIP);
            return ModuleConfiguration.AuthorizationKey == authorizationKey || isAllowClientIP;
        }

        public static bool IsAllowClientIP(this HttpContext httpContext)
        {
            var clientIP = httpContext.GetRemoteIpAddress();
            var isLocalDirectRequest = ModuleAuthorization.IsLocalDirectRequest(httpContext);
            return ModuleConfiguration.AllowClientIP.Any(p => p == "*"
                || p == clientIP
                || (isLocalDirectRequest == true && LocalClientNames.Contains(p, StringComparer.OrdinalIgnoreCase) == true));
        }

        public static bool TryAuthorizeBearerToken(this HttpContext httpContext, out BearerToken? bearerToken, out string message)
        {
            bearerToken = null;
            message = "BearerToken 헤더 확인 필요";

            if (httpContext.IsAllowClientIP() == false)
            {
                message = "허용된 클라이언트 IP 확인 필요";
                return false;
            }

            ArgumentNullException.ThrowIfNull(httpContext);
            var token = httpContext.Request.Headers["BearerToken"].ToString();
            if (string.IsNullOrWhiteSpace(token) == true)
            {
                return false;
            }

            if (TokenHelper.TryParseToken(token, out bearerToken) == false || bearerToken == null)
            {
                message = "BearerToken 기본 무결성 확인 필요";
                return false;
            }

            if (bearerToken.ExpiredAt.HasValue == true && bearerToken.ExpiredAt.Value < DateTime.Now)
            {
                bearerToken = null;
                message = "BearerToken 만료 확인 필요";
                return false;
            }

            if (bearerToken.Policy == null || string.IsNullOrWhiteSpace(bearerToken.Policy.UserID) == true)
            {
                bearerToken = null;
                message = "BearerToken 사용자 정보 확인 필요";
                return false;
            }

            if (string.IsNullOrWhiteSpace(bearerToken.Policy.UserNo) == true)
            {
                bearerToken = null;
                message = "BearerToken 사용자 번호 확인 필요";
                return false;
            }

            if (bearerToken.CreatedAt.HasValue == false)
            {
                bearerToken = null;
                message = "BearerToken 생성일시 확인 필요";
                return false;
            }

            message = "";
            return true;
        }
    }
}
