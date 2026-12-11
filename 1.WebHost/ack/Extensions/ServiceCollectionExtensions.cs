using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

using HandStack.Web;
using HandStack.Web.Extensions;
using HandStack.Web.Modules;

using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;

using Serilog;

namespace ack.Extensions
{
    public static class ServiceCollectionExtensions
    {
        private static readonly ModuleConfigurationManager modulesConfig = new();
        private static ModuleAssemblyLoader? moduleAssemblyLoader;

        public static IServiceCollection AddModules(this IServiceCollection services)
        {
            var modules = modulesConfig.GetModules().ToArray();
            moduleAssemblyLoader?.Dispose();
            moduleAssemblyLoader = new ModuleAssemblyLoader(modules);

            foreach (var module in modules)
            {
                if (module.IsBundledWithHost == false)
                {
                    Log.Logger.Information("LoadModule: {ModuleID}, moduleBasePath: {ModuleBasePath}", module.ModuleID, module.BasePath);
                    module.Assembly = moduleAssemblyLoader.LoadModule(module);
                }
                else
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
                    Log.Logger.Error("LoadModule: {ModuleID} 어셈블리를 찾지 못했습니다. DLL 없음 또는 ModuleID와 어셈블리 이름 불일치, moduleBasePath: {ModuleBasePath}", module.ModuleID, module.BasePath);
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

            foreach (var module in modules.Where(x => x.IsBundledWithHost == false))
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
