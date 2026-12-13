using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;

using apibridge.DataClient;
using apibridge.Encapsulation;
using apibridge.Entity;
using apibridge.Events;
using apibridge.Extensions;
using apibridge.Services;

using HandStack.Core.ExtensionMethod;
using HandStack.Web;
using HandStack.Web.Authorization;
using HandStack.Web.Modules;

using Mediator;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

using Newtonsoft.Json;

using Serilog;
using Serilog.Events;
using Serilog.Sinks.SystemConsole.Themes;

namespace apibridge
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
                Log.Logger.Error("[{LogCategory}] " + message, $"{ModuleConfiguration.ModuleID} ModuleInitializer/ConfigureServices");
                throw new FileNotFoundException(message);
            }

            var moduleConfigJson = JsonConvert.DeserializeObject<ModuleConfigJson>(PlatformSettings.ReadAllText(moduleSettingFilePath));
            if (moduleConfigJson == null)
            {
                var message = $"Json Deserialize 오류 module.json 파일 확인 필요: {moduleSettingFilePath}";
                Log.Logger.Error("[{LogCategory}] " + message, $"{ModuleConfiguration.ModuleID} ModuleInitializer/ConfigureServices");
                throw new FileLoadException(message);
            }

            ApplyModuleConfig(moduleConfigJson);

            BridgeMapper.LoadContract(Log.Logger);
            ApiServerRegistry.LoadAll(Log.Logger);

            services.AddHttpClient(ModuleConfiguration.ModuleID, client => client.Timeout = System.Threading.Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    UseProxy = false,
                    AutomaticDecompression = DecompressionMethods.None,
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5)
                });
            services.AddSingleton<ApiServerSupervisor>();
            services.AddHostedService<ApiServerMonitorService>();
            services.AddTransient<IBridgeDataClient, BridgeDataClient>();
            services.AddTransient<IRequestHandler<ApiBridgeRequest, object?>, ApiBridgeRequestHandler>();
            services.AddTransient<IRequestHandler<ApiBridgeRefreshRequest, bool>, ApiBridgeRefreshRequestHandler>();
        }

        private static void ApplyModuleConfig(ModuleConfigJson moduleConfigJson)
        {
            var moduleConfig = moduleConfigJson.ModuleConfig;
            ModuleConfiguration.ModuleID = moduleConfigJson.ModuleID;
            ModuleConfiguration.Version = moduleConfigJson.Version;
            ModuleConfiguration.IsBundledWithHost = moduleConfigJson.IsBundledWithHost;
            ModuleConfiguration.SystemID = moduleConfig.SystemID;
            ModuleConfiguration.AuthorizationKey = ModuleAuthorization.ResolveAuthorizationKey(moduleConfig.AuthorizationKey);
            ModuleConfiguration.AllowClientIP = (moduleConfig.AllowClientIP ?? [])
                .Where(p => string.IsNullOrWhiteSpace(p) == false)
                .Select(p => p.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            ModuleConfiguration.BusinessServerUrl = moduleConfig.BusinessServerUrl;
            ModuleConfiguration.IsLogServer = moduleConfig.IsLogServer;
            ModuleConfiguration.LogServerUrl = moduleConfig.LogServerUrl;
            ModuleConfiguration.IsContractFileWatching = moduleConfig.IsContractFileWatching;

            foreach (var fileSyncManager in ModuleConfiguration.BridgeFileSyncManager.Values)
            {
                fileSyncManager.Dispose();
            }

            ModuleConfiguration.BridgeFileSyncManager.Clear();
            ModuleConfiguration.ContractBasePath.Clear();
            foreach (var basePath in moduleConfig.ContractBasePath ?? [])
            {
                var contractBasePath = GlobalConfiguration.GetBaseDirectoryPath(basePath);
                if (string.IsNullOrWhiteSpace(contractBasePath) == false && ModuleConfiguration.ContractBasePath.Contains(contractBasePath) == false)
                {
                    ModuleConfiguration.ContractBasePath.Add(contractBasePath);
                }
            }

            if (ModuleConfiguration.ContractBasePath.Count == 0)
            {
                ModuleConfiguration.ContractBasePath.Add(GlobalConfiguration.GetBaseDirectoryPath($"../contracts/{ModuleConfiguration.ModuleID}"));
            }

            ModuleConfiguration.ServerDefinitionPath = GlobalConfiguration.GetBaseDirectoryPath(moduleConfig.ServerDefinitionPath, PathExtensions.Combine(ModuleConfiguration.ContractBasePath[0], "servers"));
            ModuleConfiguration.ServerBasePath = GlobalConfiguration.GetBaseDirectoryPath(moduleConfig.ServerBasePath);
            ModuleConfiguration.StateBasePath = GlobalConfiguration.GetBaseDirectoryPath(moduleConfig.StateBasePath);
            ModuleConfiguration.ServerLogBasePath = GlobalConfiguration.GetBaseDirectoryPath(moduleConfig.ServerLogBasePath);
            ModuleConfiguration.DotNetExecutablePath = string.IsNullOrWhiteSpace(moduleConfig.DotNetExecutablePath) ? "dotnet" : moduleConfig.DotNetExecutablePath.Trim();
            ModuleConfiguration.HealthCheckIntervalSeconds = moduleConfig.HealthCheckIntervalSeconds > 0 ? moduleConfig.HealthCheckIntervalSeconds : 10;
            ModuleConfiguration.HealthCheckTimeoutSeconds = moduleConfig.HealthCheckTimeoutSeconds > 0 ? moduleConfig.HealthCheckTimeoutSeconds : 3;
            ModuleConfiguration.DefaultRequestTimeoutSeconds = moduleConfig.DefaultRequestTimeoutSeconds > 0 ? moduleConfig.DefaultRequestTimeoutSeconds : 30;
            ModuleConfiguration.MaxRequestTimeoutSeconds = Math.Max(ModuleConfiguration.DefaultRequestTimeoutSeconds, moduleConfig.MaxRequestTimeoutSeconds > 0 ? moduleConfig.MaxRequestTimeoutSeconds : 300);
            ModuleConfiguration.MaxResponseBytes = moduleConfig.MaxResponseBytes > 0 ? moduleConfig.MaxResponseBytes : 10485760;
            ModuleConfiguration.BuildTimeoutSeconds = moduleConfig.BuildTimeoutSeconds > 0 ? moduleConfig.BuildTimeoutSeconds : 300;
            ModuleConfiguration.MaxLogLines = moduleConfig.MaxLogLines > 0 ? moduleConfig.MaxLogLines : 2000;
            ModuleConfiguration.TransactionManagementActions = (moduleConfig.TransactionManagementActions ?? [.. ModuleConfiguration.SupportedManagementActions])
                .Where(p => string.IsNullOrWhiteSpace(p) == false)
                .Select(p => p.Trim().ToLowerInvariant())
                .Where(p => ModuleConfiguration.SupportedManagementActions.Contains(p))
                .Distinct()
                .ToList();

            ModuleConfiguration.IsTransactionLogging = moduleConfig.IsTransactionLogging;
            ModuleConfiguration.ModuleLogFilePath = string.IsNullOrWhiteSpace(moduleConfig.ModuleLogFilePath) ? "apibridge.log" : new FileInfo(moduleConfig.ModuleLogFilePath).FullName.Replace("\\", "/");
            if (ModuleConfiguration.IsTransactionLogging == true)
            {
                ModuleConfiguration.ModuleLogger = CreateLoggerConfiguration(ModuleConfiguration.ModuleLogFilePath).CreateLogger();
            }

            ModuleConfiguration.IsConfigure = true;
        }

        private static LoggerConfiguration CreateLoggerConfiguration(string logFilePath)
        {
            var fileInfo = new FileInfo(logFilePath);
            if (string.IsNullOrWhiteSpace(fileInfo.DirectoryName) == false)
            {
                if (fileInfo.Directory == null || fileInfo.Directory.Exists == false)
                {
                    Directory.CreateDirectory(fileInfo.DirectoryName);
                }

                logFilePath = string.IsNullOrWhiteSpace(GlobalConfiguration.ProcessName)
                    ? fileInfo.FullName.Replace("\\", "/")
                    : PathExtensions.Combine(fileInfo.DirectoryName, GlobalConfiguration.ProcessName + "_" + fileInfo.Name);
            }

            return new LoggerConfiguration()
                .Enrich.FromLogContext()
                .MinimumLevel.Override("Microsoft", LogEventLevel.Error)
                .MinimumLevel.Override("System", LogEventLevel.Error)
                .WriteTo.Console(
                    outputTemplate: "[{Timestamp:HH:mm:ss.fff} {Level:u3}] {Message:lj}{NewLine}{Exception}",
                    theme: AnsiConsoleTheme.Code)
                .WriteTo.File(
                    path: logFilePath,
                    outputTemplate: "[{Timestamp:HH:mm:ss.fff} {Level:u3}] {Message:lj}{NewLine}{Exception}",
                    fileSizeLimitBytes: 104857600,
                    rollOnFileSizeLimit: true,
                    rollingInterval: RollingInterval.Day,
                    flushToDiskInterval: TimeSpan.FromSeconds(1),
                    buffered: true);
        }

        public void Configure(IApplicationBuilder app, IWebHostEnvironment? environment, ICorsService corsService, ICorsPolicyProvider corsPolicyProvider)
        {
            ArgumentNullException.ThrowIfNull(app);
            var module = GlobalConfiguration.Modules.FirstOrDefault(p => p.ModuleID == ModuleID);
            if (string.IsNullOrWhiteSpace(ModuleID) == false && module != null)
            {
                var wwwrootDirectory = PathExtensions.Combine(module.BasePath, "wwwroot", module.ModuleID);
                if (string.IsNullOrWhiteSpace(wwwrootDirectory) == false && Directory.Exists(wwwrootDirectory) == true)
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
                                    Log.Logger.Warning("[{LogCategory}] corsService.ApplyResult 확인 필요 {RequestPath}", $"{ModuleConfiguration.ModuleID} ModuleInitializer/Configure", httpContext.Context.Request.Path);
                                }
                            }
                        }
                    });
                }
            }

            var serviceScopeFactory = app.ApplicationServices.GetRequiredService<IServiceScopeFactory>();
            var watchPaths = ModuleConfiguration.ContractBasePath.ToList();
            var definitionPath = ModuleConfiguration.ServerDefinitionPath;
            if (string.IsNullOrWhiteSpace(definitionPath) == false
                && watchPaths.Any(basePath => Path.GetFullPath(definitionPath).StartsWith(Path.GetFullPath(basePath), StringComparison.OrdinalIgnoreCase)) == false)
            {
                watchPaths.Add(definitionPath);
            }

            foreach (var basePath in watchPaths)
            {
                if (Directory.Exists(basePath) == false || ModuleConfiguration.IsContractFileWatching == false)
                {
                    continue;
                }

                var fileSyncManager = new FileSyncManager(basePath, ModuleConfiguration.ContractFileWatcherFilter);
                fileSyncManager.MonitoringFile += async (WatcherChangeTypes changeTypes, FileInfo fileInfo) =>
                {
                    if (GlobalConfiguration.IsRunning == false || (changeTypes != WatcherChangeTypes.Deleted && changeTypes != WatcherChangeTypes.Created && changeTypes != WatcherChangeTypes.Changed))
                    {
                        return;
                    }

                    try
                    {
                        using var scope = serviceScopeFactory.CreateScope();
                        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                        var actionResult = await mediator.Send(new ApiBridgeRefreshRequest(changeTypes.ToString(), fileInfo.FullName));
                        if (actionResult == false && changeTypes != WatcherChangeTypes.Deleted)
                        {
                            Log.Warning("[{LogCategory}] {FilePath} 파일 갱신 확인 필요.", $"{ModuleConfiguration.ModuleID} ModuleInitializer/Configure", fileInfo.FullName);
                        }
                    }
                    catch (Exception exception)
                    {
                        Log.Error(exception, "[{LogCategory}] {FilePath} 파일 갱신 확인 필요.", $"{ModuleConfiguration.ModuleID} ModuleInitializer/Configure", fileInfo.FullName);
                    }
                };

                Log.Information("[{LogCategory}] apibridge File Sync ContractBasePath: {BasePath}", $"{ModuleConfiguration.ModuleID} ModuleInitializer/Configure", basePath);
                fileSyncManager.Start();
                ModuleConfiguration.BridgeFileSyncManager[basePath] = fileSyncManager;
            }
        }
    }

    internal class Program
    {
        static void Main()
        {
            Console.WriteLine("apibridge");
        }
    }
}
