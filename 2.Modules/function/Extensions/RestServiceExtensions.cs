using HandStack.Web.Authorization;

using Microsoft.AspNetCore.Http;

using function.Entity;

namespace function.Extensions
{
    public static class RestServiceExtensions
    {
        public static bool IsAllowAuthorization(this HttpContext httpContext)
        {
            return ModuleAuthorization.IsAllowed(httpContext, ModuleConfiguration.AuthorizationKey, ModuleConfiguration.AllowClientIP);
        }
    }
}
