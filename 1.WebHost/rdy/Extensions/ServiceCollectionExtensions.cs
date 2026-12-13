using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

using HandStack.Web;
using HandStack.Web.Extensions;
using HandStack.Web.Modules;

using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;

using Serilog;

namespace rdy.Extensions
{
    public static class ServiceCollectionExtensions
    {
        private static readonly ModuleConfigurationManager modulesConfig = new();

        private static readonly Dictionary<string, Assembly> staticModuleAssemblies = new()
        {
            ["apibridge"] = typeof(global::apibridge.ModuleInitializer).Assembly,
            ["command"] = typeof(global::command.ModuleInitializer).Assembly,
            ["dbclient"] = typeof(global::dbclient.ModuleInitializer).Assembly,
            ["function"] = typeof(global::function.ModuleInitializer).Assembly,
            ["graphclient"] = typeof(global::graphclient.ModuleInitializer).Assembly,
            ["logger"] = typeof(global::logger.ModuleInitializer).Assembly,
            ["prompter"] = typeof(global::prompter.ModuleInitializer).Assembly,
            ["repository"] = typeof(global::repository.ModuleInitializer).Assembly,
            ["transact"] = typeof(global::transact.ModuleInitializer).Assembly,
            ["wwwroot"] = typeof(global::wwwroot.ModuleInitializer).Assembly,
        };

        public static IServiceCollection AddModules(this IServiceCollection services)
        {
            foreach (var module in modulesConfig.GetModules())
            {
                if (staticModuleAssemblies.TryGetValue(module.ModuleID, out var assembly) == true)
                {
                    module.Assembly = assembly;
                    Log.Logger.Information($"LoadModule: {module.ModuleID}, StaticBundled");
                }
                else if (module.IsBundledWithHost == true)
                {
                    var assemblyPath = Path.Combine(AppContext.BaseDirectory, $"{module.ModuleID}.dll");
                    if (File.Exists(assemblyPath) == true)
                    {
                        module.Assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
                        Log.Logger.Information($"LoadModule: {module.ModuleID}, IsBundledWithHost");
                    }
                }

                if (module.Assembly == null)
                {
                    Log.Logger.Error("LoadModule: {ModuleID} 어셈블리를 찾지 못했습니다. rdy는 정적 포함 모듈과 IsBundledWithHost 모듈만 로드합니다. rdy.csproj ProjectReference와 ServiceCollectionExtensions의 staticModuleAssemblies를 확인하세요, moduleBasePath: {ModuleBasePath}", module.ModuleID, module.BasePath);
                    continue;
                }

                GlobalConfiguration.Modules.Add(module);
            }

            var unloadedModuleNames = ModuleLoadVerifier.FindUnloadedModuleNames(GlobalConfiguration.ModuleNames, GlobalConfiguration.Modules);
            if (unloadedModuleNames.Count > 0)
            {
                foreach (var unloadedModuleName in unloadedModuleNames)
                {
                    Log.Logger.Error("LoadModule: {ModuleID} 요청했지만 로드되지 않았습니다. 모듈 폴더, module.json, DLL을 확인하세요", unloadedModuleName);
                }

                throw new InvalidOperationException($"로드하지 못한 모듈: {string.Join(", ", unloadedModuleNames)}");
            }

            return services;
        }

        public static IServiceCollection AddCustomizedMvc(this IServiceCollection services, IList<ModuleInfo> modules)
        {
            var mvcBuilder = services
                .AddMvc(o =>
                {
                    o.EnableEndpointRouting = false;
                    o.ModelBinderProviders.Insert(0, new InvariantDecimalModelBinderProvider());
                })
                .AddViewLocalization()
                .AddModelBindingMessagesLocalizer(services)
                .AddNewtonsoftJson();

            ArgumentNullException.ThrowIfNull(modules);
            foreach (var module in modules)
            {
                if (module.Assembly != null)
                {
                    AddApplicationPart(mvcBuilder, module.Assembly);
                }
            }

            return services;
        }

        public static IMvcBuilder AddModelBindingMessagesLocalizer(this IMvcBuilder mvc, IServiceCollection services)
        {
            return mvc.AddMvcOptions(o =>
            {
            });
        }

        private static void AddApplicationPart(IMvcBuilder mvcBuilder, Assembly assembly)
        {
            var partFactory = ApplicationPartFactory.GetApplicationPartFactory(assembly);
            foreach (var part in partFactory.GetApplicationParts(assembly))
            {
                mvcBuilder.PartManager.ApplicationParts.Add(part);
            }

            var relatedAssemblies = RelatedAssemblyAttribute.GetRelatedAssemblies(assembly, throwOnError: false);
            foreach (var relatedAssembly in relatedAssemblies)
            {
                partFactory = ApplicationPartFactory.GetApplicationPartFactory(relatedAssembly);
                foreach (var part in partFactory.GetApplicationParts(relatedAssembly))
                {
                    mvcBuilder.PartManager.ApplicationParts.Add(part);
                }
            }
        }
    }
}
