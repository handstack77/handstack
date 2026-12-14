using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace repository.Extensions
{
    public sealed class FileSandboxAttribute : ResultFilterAttribute
    {
        public override void OnResultExecuting(ResultExecutingContext context)
        {
            if (context.Result is FileResult fileResult)
            {
                RepositoryAccess.ApplyFileSandbox(context.HttpContext, fileResult.ContentType);
            }
        }
    }
}
