using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.Authorization;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace HandStack.Web.Extensions
{
    public class UserSignMiddleware(RequestDelegate next)
    {
        private readonly RequestDelegate next = next;

        public async Task InvokeAsync(HttpContext httpContext)
        {
            var endpoint = httpContext.GetEndpoint();
            ArgumentNullException.ThrowIfNull(httpContext);
            if (string.IsNullOrWhiteSpace(Path.GetExtension(httpContext.Request.Path)) == false || endpoint?.Metadata?.GetMetadata<IAllowAnonymous>() is object)
            {
            }
            else
            {
                var authorizeUserAttribute = endpoint?.Metadata?.GetMetadata<AuthorizeUserAttribute>();
                if (authorizeUserAttribute != null)
                {
                    var controller = httpContext.GetControllerByUrl();
                    if (controller != null)
                    {
                        if (controller.MethodInfo.GetCustomAttribute<AllowAnonymousAttribute>() == null)
                        {
                            var principal = await httpContext.AuthenticateMemberAsync();
                            var accountRoles = (principal?.FindFirst("Roles")?.Value).ToStringSafe().Split(",", StringSplitOptions.RemoveEmptyEntries);
                            var authorizeRoles = authorizeUserAttribute.Roles.Select(item => item.ToString()).ToList();
                            if (principal == null || (authorizeRoles.Count != 0 && authorizeRoles.Any(accountRoles.Contains) == false))
                            {
                                httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
                                await httpContext.Response.WriteAsync("401 Unauthorized");
                                return;
                            }
                        }
                    }
                    else
                    {
                        var unAuthorizedPath = string.Empty;
                        var requestPath = httpContext.Request.Path.ToString();

                        if (File.Exists(httpContext.MapPath(unAuthorizedPath)) == true)
                        {
                            httpContext.Response.Redirect(unAuthorizedPath);
                        }
                        else
                        {
                            await httpContext.Response.WriteAsync("401 Unauthorized");
                        }
                    }
                }
            }

            await next(httpContext);
        }
    }
}

