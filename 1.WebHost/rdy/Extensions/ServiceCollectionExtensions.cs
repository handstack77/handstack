using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

using HandStack.Core.ExtensionMethod;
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
                else if (module.IsBundledWithHost == false)
                {
                    TryLoadModuleAssembly(module.ModuleID, module);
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

        private static void TryLoadModuleAssembly(string moduleID, ModuleInfo module)
        {
            var moduleBasePath = module.BasePath.Replace("\\", "/");
            var binariesFolder = new DirectoryInfo(moduleBasePath);

            Log.Logger.Information($"LoadModule: {moduleID}, moduleBasePath: {moduleBasePath}");

            if (binariesFolder.Exists == true)
            {
                var files = binariesFolder.GetFileSystemInfos("*.dll", SearchOption.AllDirectories);
                foreach (var file in files)
                {
                    Assembly? assembly = null;
                    try
                    {
                        if (file.FullName.Replace("\\", "/").IndexOf($"/runtimes/") > -1)
                        {

                        }
                        else
                        {
                            var filePath = file.FullName.Replace("\\", "/").Replace(moduleBasePath, "");
                            if (ShouldSkipLoading(module.LoadPassAssemblyPath, PathExtensions.Join(module.BasePath, filePath)) == false)
                            {
                                assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(file.FullName.Replace("\\", "/"));
                            }
                        }
                    }
                    catch (FileLoadException fileLoadException)
                    {
                        assembly = Assembly.Load(new AssemblyName(Path.GetFileNameWithoutExtension(file.Name)));

                        if (assembly == null)
                        {
                            Log.Logger.Error(fileLoadException, $"LoadModule: {moduleID}, moduleBasePath: {moduleBasePath}");
                            throw;
                        }

                        var assemblyName = assembly.GetName().Name;
                        var loadedAssemblyVersion = assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
                        var tryToLoadAssemblyVersion = FileVersionInfo.GetVersionInfo(file.FullName.Replace("\\", "/")).FileVersion;

                        if (tryToLoadAssemblyVersion != loadedAssemblyVersion)
                        {
                            Log.Logger.Warning($"파일 {file.FullName.Replace("\\", "/")} {tryToLoadAssemblyVersion}을(를) 로드할 수 없습니다. 이미 {assemblyName} {loadedAssemblyVersion}이(가) 로드되었습니다.");
                        }
                    }

                    if (assembly != null && assembly.GetName().Name == module.ModuleID)
                    {
                        module.Assembly = assembly;
                    }
                }
            }
        }

        private static bool ShouldSkipLoading(List<string> paths, string filePath)
        {
            foreach (var path in paths)
            {
                if (path == filePath)
                {
                    return true;
                }

                if (path.EndsWith("/**") == true)
                {
                    var directoryPath = path.Replace("/**", "");
                    if (filePath.StartsWith(directoryPath) == true)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
