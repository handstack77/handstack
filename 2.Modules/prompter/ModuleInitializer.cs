using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;

using HandStack.Core.ExtensionMethod;
using HandStack.Web;
using HandStack.Web.Entity;
using HandStack.Web.Modules;

using Mediator;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

using Newtonsoft.Json;

using prompter.DataClient;
using prompter.Encapsulation;
using prompter.Entity;
using prompter.Events;
using prompter.Extensions;

using RestSharp;

using Serilog;
using Serilog.Events;
using Serilog.Sinks.SystemConsole.Themes;

namespace prompter
{
    public class ModuleInitializer : IModuleInitializer, IModuleRuntimeConfigurationPropertyHandler
    {
        public string? ModuleID;

        public ModuleInitializer()
        {
            ModuleID = typeof(ModuleInitializer).Assembly.GetName().Name;
        }

        public void ConfigureServices(IServiceCollection services, IWebHostEnvironment environment, IConfiguration configuration)
        {
            var module = GlobalConfiguration.Modules.FirstOrDefault(p => p.ModuleID == ModuleID);
            if (module != null)
            {
                var moduleSettingFilePath = module.ModuleSettingFilePath;
                if (File.Exists(moduleSettingFilePath) == true)
                {
                    var configurationText = PlatformSettings.ReadAllText(moduleSettingFilePath);
                    var moduleConfigJson = JsonConvert.DeserializeObject<ModuleConfigJson>(configurationText);

                    if (moduleConfigJson != null)
                    {
                        var moduleConfig = moduleConfigJson.ModuleConfig;
                        ModuleConfiguration.ModuleID = moduleConfigJson.ModuleID;
                        ModuleConfiguration.Version = moduleConfigJson.Version;
                        ModuleConfiguration.ModuleBasePath = GlobalConfiguration.GetBaseDirectoryPath(moduleConfig.ModuleBasePath, module.BasePath);
                        ModuleConfiguration.DatabaseContractPath = GlobalConfiguration.GetBaseDirectoryPath(moduleConfig.DatabaseContractPath, PathExtensions.Combine(ModuleConfiguration.ModuleBasePath, "Contracts", "dbclient"));
                        ModuleConfiguration.AuthorizationKey = string.IsNullOrEmpty(moduleConfig.AuthorizationKey) == false ? moduleConfig.AuthorizationKey : GlobalConfiguration.SystemID + GlobalConfiguration.RunningEnvironment + GlobalConfiguration.HostName;
                        ModuleConfiguration.IsBundledWithHost = moduleConfigJson.IsBundledWithHost;

                        ModuleConfiguration.IsContractFileWatching = moduleConfig.IsContractFileWatching;
                        foreach (var basePath in moduleConfig.ContractBasePath)
                        {
                            ModuleConfiguration.ContractBasePath.Add(GlobalConfiguration.GetBaseDirectoryPath(basePath));
                        }

                        ModuleConfiguration.BusinessServerUrl = moduleConfig.BusinessServerUrl;
                        ModuleConfiguration.IsTransactionLogging = moduleConfig.IsTransactionLogging;
                        ModuleConfiguration.IsChatHistoryConsoleShow = moduleConfig.IsChatHistoryConsoleShow;
                        ModuleConfiguration.DefaultLLMTimeout = moduleConfig.DefaultLLMTimeout;
                        ModuleConfiguration.DefaultPromptResultFieldID = string.IsNullOrWhiteSpace(moduleConfig.DefaultPromptResultFieldID) == true ? "PromptResult" : moduleConfig.DefaultPromptResultFieldID;
                        ModuleConfiguration.ModuleLogFilePath = string.IsNullOrEmpty(moduleConfig.ModuleLogFilePath) == true ? "transaction.log" : new FileInfo(moduleConfig.ModuleLogFilePath).FullName.Replace("\\", "/");
                        if (ModuleConfiguration.IsTransactionLogging == true)
                        {
                            var loggerConfiguration = CreateLoggerConfiguration(ModuleConfiguration.ModuleLogFilePath);
                            ModuleConfiguration.ModuleLogger = loggerConfiguration.CreateLogger();
                        }
                        ModuleConfiguration.IsLogServer = moduleConfig.IsLogServer;
                        ModuleConfiguration.LogServerUrl = moduleConfig.LogServerUrl;

                        ModuleConfiguration.LLMSource.Clear();
                        if (moduleConfig.LLMSource != null && moduleConfig.LLMSource.Count > 0)
                        {
                            foreach (var item in moduleConfig.LLMSource)
                            {
                                ModuleConfiguration.LLMSource.Add(new LLMSource()
                                {
                                    ApplicationID = item.ApplicationID,
                                    ProjectID = item.ProjectID,
                                    DataSourceID = item.DataSourceID,
                                    LLMProvider = item.LLMProvider,
                                    ApiKey = item.ApiKey,
                                    ModelID = item.ModelID,
                                    Endpoint = item.Endpoint,
                                    Temperature = item.Temperature,
                                    TopP = item.TopP,
                                    MaxOutputTokens = item.MaxOutputTokens,
                                    ContextTokens = item.ContextTokens,
                                    Think = item.Think,
                                    Stream = item.Stream,
                                    IsEncryption = item.IsEncryption,
                                    Comment = item.Comment
                                });
                            }
                        }

                        ApplyAllowedOllamaDecisionModels(moduleConfig.AllowedOllamaDecisionModels);
                        ApplyAllowedOllamaImageDecisionModels(moduleConfig.AllowedOllamaImageDecisionModels);

                        ModuleConfiguration.AllowedKernelPlugins.Clear();
                        if (moduleConfig.AllowedKernelPlugins != null && moduleConfig.AllowedKernelPlugins.Count > 0)
                        {
                            foreach (var item in moduleConfig.AllowedKernelPlugins)
                            {
                                ModuleConfiguration.AllowedKernelPlugins.Add(item);
                            }
                        }

                        ModuleConfiguration.AllowedMcpServers.Clear();
                        if (moduleConfig.AllowedMcpServers != null && moduleConfig.AllowedMcpServers.Count > 0)
                        {
                            foreach (var item in moduleConfig.AllowedMcpServers)
                            {
                                ModuleConfiguration.AllowedMcpServers.Add(item);
                            }
                        }

                        ModuleConfiguration.AllowedCliTools.Clear();
                        if (moduleConfig.AllowedCliTools != null && moduleConfig.AllowedCliTools.Count > 0)
                        {
                            foreach (var item in moduleConfig.AllowedCliTools)
                            {
                                ModuleConfiguration.AllowedCliTools.Add(item);
                            }
                        }

                        ModuleConfiguration.AllowedBuiltinTools.Clear();
                        if (moduleConfig.AllowedBuiltinTools != null && moduleConfig.AllowedBuiltinTools.Count > 0)
                        {
                            foreach (var item in moduleConfig.AllowedBuiltinTools)
                            {
                                if (string.IsNullOrWhiteSpace(item) == false)
                                {
                                    ModuleConfiguration.AllowedBuiltinTools.Add(item.Trim());
                                }
                            }
                        }

                        ModuleConfiguration.AllowedBodyFileBasePaths.Clear();
                        if (moduleConfig.AllowedBodyFileBasePaths != null && moduleConfig.AllowedBodyFileBasePaths.Count > 0)
                        {
                            foreach (var item in moduleConfig.AllowedBodyFileBasePaths)
                            {
                                ModuleConfiguration.AllowedBodyFileBasePaths.Add(GlobalConfiguration.GetBaseDirectoryPath(item, module.BasePath));
                            }
                        }

                        ModuleConfiguration.DriveBasePaths.Clear();
                        if (moduleConfig.DriveBasePaths != null && moduleConfig.DriveBasePaths.Count > 0)
                        {
                            foreach (var item in moduleConfig.DriveBasePaths)
                            {
                                ModuleConfiguration.DriveBasePaths.Add(GlobalConfiguration.GetBaseDirectoryPath(item, module.BasePath));
                            }
                        }

                        ModuleConfiguration.ImageGenerationDataSourceID = moduleConfig.ImageGenerationDataSourceID.ToStringSafe();
                        ModuleConfiguration.ImageGenerationModelID = string.IsNullOrWhiteSpace(moduleConfig.ImageGenerationModelID) == true ? "gpt-image-1" : moduleConfig.ImageGenerationModelID;
                        ModuleConfiguration.GeneratedImageBasePath = string.IsNullOrWhiteSpace(moduleConfig.GeneratedImageBasePath) == true
                            ? GlobalConfiguration.GetBaseDirectoryPath("../modules/prompter/generated-images", module.BasePath)
                            : GlobalConfiguration.GetBaseDirectoryPath(moduleConfig.GeneratedImageBasePath, module.BasePath);
                        ModuleConfiguration.SkillBasePath = string.IsNullOrWhiteSpace(moduleConfig.SkillBasePath) == true
                            ? GlobalConfiguration.GetBaseDirectoryPath("../modules/prompter/skills", module.BasePath)
                            : GlobalConfiguration.GetBaseDirectoryPath(moduleConfig.SkillBasePath, module.BasePath);
                        ModuleConfiguration.SkillsBaseUrl = string.IsNullOrWhiteSpace(moduleConfig.SkillsBaseUrl) == true ? "https://skills.sh" : moduleConfig.SkillsBaseUrl.TrimEnd('/');
                        ModuleConfiguration.SkillsApiBearerToken = moduleConfig.SkillsApiBearerToken.ToStringSafe();
                        ModuleConfiguration.EnableSkillSearch = moduleConfig.EnableSkillSearch;
                        ModuleConfiguration.EnableSkillInstall = moduleConfig.EnableSkillInstall;

                        ModuleConfiguration.AllowClientIP = moduleConfig.AllowClientIP;
                        ModuleConfiguration.IsConfigure = true;
                    }
                    else
                    {
                        var message = $"Json Deserialize 오류 module.json 파일 확인 필요: {moduleSettingFilePath}";
                        Log.Logger.Error("[{LogCategory}] " + message, $"{ModuleConfiguration.ModuleID} ModuleInitializer/ConfigureServices");
                        throw new FileLoadException(message);
                    }
                }
                else
                {
                    var message = $"module.json 파일 확인 필요: {moduleSettingFilePath}";
                    Log.Logger.Error("[{LogCategory}] " + message, $"{ModuleConfiguration.ModuleID} ModuleInitializer/ConfigureServices");
                    throw new FileNotFoundException(message);
                }

                ArgumentNullException.ThrowIfNull(environment);
                PromptMapper.LoadContract(Log.Logger);

                services.AddScoped<ModuleApiClient>();
                services.AddHttpClient();
                services.AddHttpClient("prompter.llm", client =>
                {
                    client.Timeout = System.Threading.Timeout.InfiniteTimeSpan;
                });
                services.AddHttpClient("prompter.decision", client =>
                {
                    client.Timeout = System.Threading.Timeout.InfiniteTimeSpan;
                    client.MaxResponseContentBufferSize = 1024 * 1024;
                }).ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false });
                services.AddTransient<SystemOneClient>();

                services.AddSingleton(new PromptLoggerClient(Log.Logger, ModuleConfiguration.ModuleLogger));
                services.AddTransient<OpenAICompatibleChatClient>();
                services.AddTransient<LMStudioChatClient>();
                services.AddTransient<ClaudeChatClient>();
                services.AddTransient<GeminiChatClient>();
                services.AddTransient<OllamaChatClient>();
                services.AddSingleton<LLMChatClientFactory>();
                services.AddSingleton<PromptBuiltinToolService>();
                services.AddSingleton<PromptToolExecutor>();
                services.AddTransient<IPromptClient, PromptClient>();

                services.AddTransient<IRequestHandler<PrompterRequest, object?>, PrompterRequestHandler>();
            }
        }

        public bool CanHandleModuleConfigurationProperty(string propertyName)
        {
            ArgumentNullException.ThrowIfNull(propertyName);

            return propertyName.Equals(nameof(ModuleConfig.LLMSource), StringComparison.Ordinal)
                || propertyName.Equals(nameof(ModuleConfig.AllowedOllamaDecisionModels), StringComparison.Ordinal)
                || propertyName.Equals(nameof(ModuleConfig.AllowedOllamaImageDecisionModels), StringComparison.Ordinal);
        }

        public void ApplyModuleConfigurationProperty(ModuleInfo module, string propertyName, object? value, ModuleConfigurationReloadResult result)
        {
            if (propertyName.Equals(nameof(ModuleConfig.AllowedOllamaDecisionModels), StringComparison.Ordinal) == true)
            {
                ApplyAllowedOllamaDecisionModels(value as List<string>);
            }
            else if (propertyName.Equals(nameof(ModuleConfig.AllowedOllamaImageDecisionModels), StringComparison.Ordinal) == true)
            {
                ApplyAllowedOllamaImageDecisionModels(value as List<string>);
            }
            else
            {
                var llmSources = value as List<LLMSource> ?? [];
                PromptMapper.ReloadDataSourceMappings(llmSources, Log.Logger);
                ModuleConfiguration.LLMSource = llmSources.Select(item => item with { }).ToList();
            }

            ArgumentNullException.ThrowIfNull(result);
            result.AppliedKeys.Add($"ModuleConfig:{propertyName}");
        }

        private static void ApplyAllowedOllamaDecisionModels(IEnumerable<string>? models)
        {
            ModuleConfiguration.AllowedOllamaDecisionModels = (models ?? [])
                .Where(model => string.IsNullOrWhiteSpace(model) == false)
                .Select(model => model.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        private static void ApplyAllowedOllamaImageDecisionModels(IEnumerable<string>? models)
        {
            ModuleConfiguration.AllowedOllamaImageDecisionModels = (models ?? [])
                .Where(model => string.IsNullOrWhiteSpace(model) == false)
                .Select(model => model.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        private static LoggerConfiguration CreateLoggerConfiguration(string logFilePath)
        {
            var fileInfo = new FileInfo(logFilePath);
            if (string.IsNullOrEmpty(fileInfo.DirectoryName) == false)
            {
                if (fileInfo.Directory == null || fileInfo.Directory.Exists == false)
                {
                    Directory.CreateDirectory(fileInfo.DirectoryName);
                }

                if (string.IsNullOrEmpty(GlobalConfiguration.ProcessName) == true)
                {
                    logFilePath = fileInfo.FullName.Replace("\\", "/");
                }
                else
                {
                    logFilePath = PathExtensions.Combine(fileInfo.DirectoryName, GlobalConfiguration.ProcessName + "_" + fileInfo.Name);
                }
            }

            var loggerConfiguration = new LoggerConfiguration()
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
                    flushToDiskInterval: TimeSpan.FromSeconds(3),
                    shared: true);
            return loggerConfiguration;
        }

        public void Configure(IApplicationBuilder app, IWebHostEnvironment? environment, ICorsService corsService, ICorsPolicyProvider corsPolicyProvider)
        {
            var module = GlobalConfiguration.Modules.FirstOrDefault(p => p.ModuleID == ModuleID);
            if (string.IsNullOrEmpty(ModuleID) == false && module != null)
            {
                var wwwrootDirectory = PathExtensions.Combine(module.BasePath, "wwwroot", module.ModuleID);
                if (string.IsNullOrEmpty(wwwrootDirectory) == false && Directory.Exists(wwwrootDirectory) == true)
                {
                    app.UseStaticFiles(new StaticFileOptions
                    {
                        FileProvider = new PhysicalFileProvider(PathExtensions.Combine(wwwrootDirectory)),
                        RequestPath = "/" + ModuleID,
                        ServeUnknownFileTypes = true,
                        OnPrepareResponse = httpContext =>
                        {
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

            var client = new RestClient();
            foreach (var basePath in ModuleConfiguration.ContractBasePath)
            {
                if (Directory.Exists(basePath) == true && ModuleConfiguration.IsContractFileWatching == true)
                {
                    var fileSyncManager = new FileSyncManager(basePath, ModuleConfiguration.ContractFileWatcherFilter);
                    fileSyncManager.MonitoringFile += async (WatcherChangeTypes changeTypes, FileInfo fileInfo) =>
                    {
                        if (GlobalConfiguration.IsRunning == true && fileInfo.FullName.Replace("\\", "/").IndexOf(basePath) > -1 && (changeTypes == WatcherChangeTypes.Deleted || changeTypes == WatcherChangeTypes.Created || changeTypes == WatcherChangeTypes.Changed))
                        {
                            var filePath = fileInfo.FullName.Replace("\\", "/").Replace(basePath, "");
                            var hostUrl = $"http://localhost:{GlobalConfiguration.OriginPort}/prompter/api/query/refresh?changeType={changeTypes}&filePath={filePath}";

                            var request = new RestRequest(hostUrl, Method.Get)
                            {
                                Timeout = TimeSpan.FromSeconds(3)
                            };
                            request.AddHeader("AuthorizationKey", ModuleConfiguration.AuthorizationKey);
                            try
                            {
                                var response = await client.ExecuteAsync(request);
                                if (response.StatusCode != HttpStatusCode.OK)
                                {
                                    Log.Warning("[{LogCategory}] " + $"{filePath} 파일 갱신 확인 필요. {response.Content.ToStringSafe()}", $"{ModuleConfiguration.ModuleID} ModuleInitializer/Configure");
                                }
                            }
                            catch (Exception exception)
                            {
                                Log.Error(exception, "[{LogCategory}] " + $"{filePath} 파일 서버 확인 필요.", $"{ModuleConfiguration.ModuleID} ModuleInitializer/Configure");
                            }
                        }
                    };

                    Log.Information("[{LogCategory}] Prompt File Sync ContractBasePath: " + basePath, $"{ModuleConfiguration.ModuleID} ModuleInitializer/Configure");

                    fileSyncManager.Start();
                    ModuleConfiguration.PromptFileSyncManager.Add(basePath, fileSyncManager);
                }
            }
        }
    }

    internal class Program
    {
        static void Main()
        {
            Console.WriteLine("prompter");
        }
    }
}
