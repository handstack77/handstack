using HandStack.Web.Authorization;

using Microsoft.AspNetCore.Http;

using repository.Entity;

namespace repository.Extensions
{
    public static class RestServiceExtensions
    {
        public static bool IsAllowAuthorization(this HttpContext httpContext)
        {
            return ModuleAuthorization.IsAllowed(httpContext, ModuleConfiguration.AuthorizationKey, ModuleConfiguration.AllowClientIP);
        }
    }
}
