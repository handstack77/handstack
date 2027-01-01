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

using Newtonsoft.Json;

using Serilog;

using demo.Entity;

namespace demo
{
    public class ModuleInitializer : IModuleInitializer
    {
        public string? ModuleID;

        public ModuleInitializer()
        {
            ModuleID = typeof(ModuleInitializer).Assembly.GetName().Name;
        }

        public void ConfigureServices(IServiceCollection services, IWebHostEnvironment environment, IConfiguration configuration)
        {
            var module = GlobalConfiguration.Modules.FirstOrDefault(p => p.ModuleID == ModuleID);
            if (module == null)
            {
                return;
            }

            var moduleSettingFilePath = module.ModuleSettingFilePath;
            if (File.Exists(moduleSettingFilePath) == false)
            {
                var message = $"module.json 파일 확인 필요: {moduleSettingFilePath}";
                Log.Logger.Error("[{LogCategory}] " + message, $"{ModuleID} ModuleInitializer/ConfigureServices");
                throw new FileNotFoundException(message);
            }

            var configurationText = PlatformSettings.ReadAllText(moduleSettingFilePath);
            var moduleConfigJson = JsonConvert.DeserializeObject<ModuleConfigJson>(configurationText);
            if (moduleConfigJson == null)
            {
                var message = $"Json Deserialize 오류 module.json 파일 확인 필요: {moduleSettingFilePath}";
                Log.Logger.Error("[{LogCategory}] " + message, $"{ModuleID} ModuleInitializer/ConfigureServices");
                throw new FileLoadException(message);
            }

            var moduleConfig = moduleConfigJson.ModuleConfig;
            ModuleConfiguration.ModuleID = moduleConfigJson.ModuleID;
            ModuleConfiguration.Version = moduleConfigJson.Version;
            ModuleConfiguration.IsBundledWithHost = moduleConfigJson.IsBundledWithHost;
            ModuleConfiguration.SystemID = moduleConfig.SystemID;
            ModuleConfiguration.AuthorizationKey = ModuleAuthorization.ResolveAuthorizationKey(moduleConfig.AuthorizationKey);
            ModuleConfiguration.BusinessServerUrl = moduleConfig.BusinessServerUrl;
            ModuleConfiguration.ModuleBasePath = GlobalConfiguration.GetBaseDirectoryPath(moduleConfig.ModuleBasePath, module.BasePath);
            ModuleConfiguration.ModuleFilePath = GlobalConfiguration.GetBaseDirectoryPath(moduleConfig.ModuleFilePath, module.BasePath);
            ModuleConfiguration.ModuleLogFilePath = GlobalConfiguration.GetBaseFilePath(moduleConfig.ModuleLogFilePath);
            ModuleConfiguration.IsConfigure = true;
        }

        public void Configure(IApplicationBuilder app, IWebHostEnvironment? environment, ICorsService corsService, ICorsPolicyProvider corsPolicyProvider)
        {
            var module = GlobalConfiguration.Modules.FirstOrDefault(p => p.ModuleID == ModuleID);
            if (!string.IsNullOrWhiteSpace(ModuleID) && module != null)
            {
                var wwwrootDirectory = PathExtensions.Combine(module.BasePath, "wwwroot", module.ModuleID);
                if (!string.IsNullOrWhiteSpace(wwwrootDirectory) && Directory.Exists(wwwrootDirectory) == true)
                {
                    app.UseStaticFiles(new StaticFileOptions
                    {
                        FileProvider = new PhysicalFileProvider(PathExtensions.Combine(wwwrootDirectory)),
                        RequestPath = "/" + ModuleID,
                        ServeUnknownFileTypes = true,
                        OnPrepareResponse = httpContext =>
                        {
                            if (WithOnlyIPFilter.TryRejectStaticFile(httpContext.Context, $"{ModuleConfiguration.ModuleID} ModuleInitializer/Configure") == true)
                            {
                                return;
                            }

                            var policy = corsPolicyProvider.GetPolicyAsync(httpContext.Context, null)
                            .ConfigureAwait(false)
                            .GetAwaiter().GetResult();

                            if (policy != null)
                            {
                                try
                                {
                                    var corsResult = corsService.EvaluatePolicy(httpContext.Context, policy);
                                    corsService.ApplyResult(corsResult, httpContext.Context.Response);
                                }
                                catch
                                {
                                    Log.Logger.Warning("[{LogCategory}] " + $"corsService.ApplyResult 확인 필요 {httpContext.Context.Request.Path}", $"{ModuleConfiguration.ModuleID} ModuleInitializer/Configure");
                                }
                            }
                        }
                    });
                }
            }
        }
    }
}
