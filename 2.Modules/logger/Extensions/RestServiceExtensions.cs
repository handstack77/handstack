using HandStack.Web.Authorization;

using logger.Entity;

using Microsoft.AspNetCore.Http;

namespace logger.Extensions
{
    public static class RestServiceExtensions
    {
        public static bool IsAllowAuthorization(this HttpContext httpContext)
        {
            return ModuleAuthorization.IsAllowed(httpContext, ModuleConfiguration.AuthorizationKey, ModuleConfiguration.AllowClientIP);
        }
    }
}
