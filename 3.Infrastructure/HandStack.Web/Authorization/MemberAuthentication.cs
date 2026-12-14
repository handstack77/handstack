using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.MessageContract.DataObject;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Newtonsoft.Json;

namespace HandStack.Web.Authorization
{
    public static class MemberAuthentication
    {
        public static List<string> GetRoleIDs(this ClaimsPrincipal? principal)
        {
            var roleIDs = principal?.FindFirst("ApplicationRoleID")?.Value ?? principal?.FindFirst("Roles")?.Value;
            return roleIDs.ToStringSafe().SplitComma();
        }

        public static async Task<ClaimsPrincipal?> AuthenticateMemberAsync(this HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            var scheme = $"{GlobalConfiguration.CookiePrefixName}.AuthenticationScheme";
            var schemeProvider = httpContext.RequestServices.GetService<IAuthenticationSchemeProvider>();
            var hasScheme = schemeProvider != null && await schemeProvider.GetSchemeAsync(scheme) != null;
            if (hasScheme == true)
            {
                var ticket = await httpContext.AuthenticateAsync(scheme);
                if (ticket.Succeeded == true && ticket.Principal.Identity?.IsAuthenticated == true)
                {
                    return ticket.Principal;
                }
            }

            var token = httpContext.Request.Cookies[$"{GlobalConfiguration.CookiePrefixName}.BearerToken"];
            if (TryReadHostBearerToken(token, out var bearerToken, out var expiresAt) == false)
            {
                return null;
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity(CreateClaims(bearerToken.Policy), scheme));
            if (hasScheme == true && httpContext.Response.HasStarted == false)
            {
                await httpContext.SignInAsync(scheme, principal, new AuthenticationProperties
                {
                    IsPersistent = true,
                    AllowRefresh = false,
                    ExpiresUtc = expiresAt
                });
            }

            httpContext.User = principal;
            return principal;
        }

        private static bool TryReadHostBearerToken(string? token, out BearerToken bearerToken, out DateTimeOffset expiresAt)
        {
            bearerToken = new BearerToken();
            expiresAt = default;

            var parts = (token ?? "").Split('.');
            if (parts.Length != 3 || parts[2] != GlobalConfiguration.HostAccessID.ToSHA256())
            {
                return false;
            }

            try
            {
                var userID = parts[0].DecodeBase64();
                var json = parts[1].DecryptAES((GlobalConfiguration.HostAccessID + userID).ToSHA256().PaddingRight(32));
                var candidate = JsonConvert.DeserializeObject<BearerToken>(json);
                var verifyTokenID = candidate?.Policy?.VerifyTokenID;
                if (candidate?.Policy == null || string.IsNullOrEmpty(userID) == true || candidate.Policy.UserID != userID || string.IsNullOrEmpty(verifyTokenID) == true)
                {
                    return false;
                }

                var unsignedJson = json.Replace($"\"VerifyTokenID\":\"{verifyTokenID}\"", "\"VerifyTokenID\":\"\"", StringComparison.Ordinal);
                var expiredAt = candidate.ExpiredAt ?? candidate.CreatedAt?.AddDays(1);
                if (unsignedJson.ToSHA256() != verifyTokenID || expiredAt == null || new DateTimeOffset(expiredAt.Value) <= DateTimeOffset.Now)
                {
                    return false;
                }

                bearerToken = candidate;
                expiresAt = new DateTimeOffset(expiredAt.Value);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static List<Claim> CreateClaims(Policy policy)
        {
            var claims = (policy.Claims ?? []).Select(item => new Claim(item.Key, item.Value ?? "")).ToList();
            foreach (var (type, value) in new (string, string?)[]
            {
                ("UserID", policy.UserID),
                ("UserName", policy.UserName),
                ("UserNo", policy.UserNo),
                ("Email", policy.Email),
                ("Roles", string.Join(",", policy.Roles ?? []))
            })
            {
                if (claims.Any(claim => claim.Type == type) == false)
                {
                    claims.Add(new Claim(type, value ?? ""));
                }
            }

            return claims;
        }
    }
}
