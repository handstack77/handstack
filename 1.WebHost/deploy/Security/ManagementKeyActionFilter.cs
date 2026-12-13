using System;
using System.Linq;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace deploy.Security
{
    public sealed class ManagementKeyActionFilter(ManagementKeyValidator validator) : IAuthorizationFilter
    {
        private readonly ManagementKeyValidator validator = validator;

        public void OnAuthorization(AuthorizationFilterContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            if (validator.HasConfiguredKey() == false)
            {
                context.Result = Reject("Deploy:ManagementKey가 설정되지 않아 업로드를 거부합니다.");
                return;
            }

            var request = context.HttpContext.Request;
            if (request.Headers.TryGetValue(validator.ManagementHeaderName, out var keyValues) == false
                || validator.Validate(keyValues.FirstOrDefault()) == false)
            {
                context.Result = Reject("관리 키 확인 필요.");
            }
        }

        private static UnauthorizedObjectResult Reject(string message)
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message
            });
        }
    }
}
