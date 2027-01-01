using System.IO;
using System.Linq;

using HandStack.Core.ExtensionMethod;
using HandStack.Web;
using HandStack.Web.Authorization;
using HandStack.Web.Modules;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace HandStack.Demo
{
    public class ModuleInitializer : IModuleInitializer
    {
        private readonly string moduleID = typeof(ModuleInitializer).Assembly.GetName().Name!;

        public void ConfigureServices(IServiceCollection services, IWebHostEnvironment environment, IConfiguration configuration)
        {
        }

        public void Configure(IApplicationBuilder app, IWebHostEnvironment? environment, ICorsService corsService, ICorsPolicyProvider corsPolicyProvider)
        {
            var module = GlobalConfiguration.Modules.FirstOrDefault(p => p.ModuleID == moduleID);
            if (module == null)
            {
                return;
            }

            var assetDirectory = PathExtensions.Combine(module.BasePath, "wwwroot", moduleID);
            if (Directory.Exists(assetDirectory) == false)
            {
                return;
            }

            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(assetDirectory),
                RequestPath = "/" + moduleID,
                OnPrepareResponse = httpContext =>
                {
                    WithOnlyIPFilter.TryRejectStaticFile(httpContext.Context, $"{moduleID} ModuleInitializer/Configure");
                }
            });
        }
    }
}
