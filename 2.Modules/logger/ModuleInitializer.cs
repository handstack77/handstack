using System;
using System.Data;
using System.IO;
using System.Linq;

using HandStack.Core.ExtensionMethod;
using HandStack.Data;
using HandStack.Web;
using HandStack.Web.Authorization;
using HandStack.Web.Modules;

using logger.DataClient;
using logger.Encapsulation;
using logger.Entity;
using logger.Events;
using logger.Services;

using Mediator;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

using Newtonsoft.Json;

using Polly;
using Polly.CircuitBreaker;

using Serilog;

namespace logger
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
                        ModuleConfiguration.AuthorizationKey = ModuleAuthorization.ResolveAuthorizationKey(moduleConfig.AuthorizationKey);
                        ModuleConfiguration.IsBundledWithHost = moduleConfigJson.IsBundledWithHost;
                        ModuleConfiguration.BusinessServerUrl = moduleConfig.BusinessServerUrl;
                        ModuleConfiguration.LogDeleteRepeatSecond = moduleConfig.LogDeleteRepeatSecond;
                        ModuleConfiguration.CircuitBreakResetSecond = moduleConfig.CircuitBreakResetSecond;
                        ModuleConfiguration.CircuitBreakFailureThreshold = moduleConfig.CircuitBreakFailureThreshold > 0 ? moduleConfig.CircuitBreakFailureThreshold : 5;
                        ModuleConfiguration.FallbackLogPath = string.IsNullOrWhiteSpace(moduleConfig.FallbackLogPath) == true ? "../log/logger/fallback" : moduleConfig.FallbackLogPath;
                        ModuleConfiguration.AllowClientIP = (moduleConfig.AllowClientIP ?? [])
                            .Where(p => string.IsNullOrWhiteSpace(p) == false)
                            .Select(p => p.Trim())
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        ModuleConfiguration.DataSource.Clear();
                        if (moduleConfig.DataSource != null && moduleConfig.DataSource.Count > 0)
                        {
                            foreach (var item in moduleConfig.DataSource)
                            {
                                if (item != null)
                                {
                                    var dataSource = new DataSource()
                                    {
                                        ApplicationID = item.ApplicationID,
                                        TableName = item.TableName,
                                        DataProvider = item.DataProvider,
                                        RemovePeriod = item.RemovePeriod,
                                        ConnectionString = item.ConnectionString,
                                        IsEncryption = item.IsEncryption,
                                        Schema = item.Schema,
                                        SQLiteKeepDays = item.SQLiteKeepDays,
                                        SQLiteDeleteAfterDays = item.SQLiteDeleteAfterDays,
                                        SQLiteArchiveTime = item.SQLiteArchiveTime
                                    };

                                    SQLiteDailyFile.Normalize(dataSource);
                                    ModuleConfiguration.DataSource.Add(dataSource);
                                }
                            }

                            foreach (var item in ModuleConfiguration.DataSource)
                            {
                                var applicationCircuitBreakerPolicy = new ApplicationCircuitBreakerPolicy
                                {
                                    ApplicationCircuitBreaker = Policy
                                        .Handle<Exception>(exception => exception is not DynamicLogValidationException)
                                        .CircuitBreakerAsync(ModuleConfiguration.CircuitBreakFailureThreshold, TimeSpan.FromSeconds(ModuleConfiguration.CircuitBreakResetSecond), onBreak: (exception, timespan, context) =>
                                        {
                                            Log.Error(exception, $"[{{LogCategory}}] CircuitBreaker 차단 ApplicationID: {item.ApplicationID}, {timespan.TotalSeconds:0}초 동안 로그를 대체 파일에 기록합니다. Reason: {exception.Message}", "ModuleInitializer/ConfigureServices");
                                        },
                                        onReset: (context) =>
                                        {
                                            Log.Information($"[{{LogCategory}}] CircuitBreaker 복구 ApplicationID: {item.ApplicationID}, DateTime={DateTime.Now}", "ModuleInitializer/ConfigureServices");
                                        })
                                };

                                ModuleConfiguration.ApplicationIDCircuitBreakers.TryAdd(item.ApplicationID, applicationCircuitBreakerPolicy);

                                try
                                {
                                    if (item.IsDailyFileRotation() == true)
                                    {
                                        SQLiteDailyFile.EnsureDayTable(item, DateTime.Now.Date);
                                    }
                                    else
                                    {
                                        CreateNotExistTable(item);
                                    }
                                }
                                catch (Exception exception)
                                {
                                    Log.Logger.Error(exception, "[{LogCategory}] " + $"'{item.ApplicationID}' '{item.DataProvider}' 데이터베이스 연결문자열 또는 권한 확인 필요", $"ModuleInitializer/ConfigureServices");
                                }
                            }
                        }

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

                services.AddTransient<ILoggerClient, LoggerClient>();
                services.AddTransient<INotificationHandler<LoggerRequest>, LoggerRequestHandler>();
                services.AddHostedService<LogDeleteService>();
                services.AddHostedService<SQLiteArchiveService>();
            }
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

        internal static bool CreateNotExistTable(DataSource dataSource)
        {
            var result = false;
            var provider = dataSource.DataProvider;
            var connectionString = dataSource.ConnectionString;
            var tableName = dataSource.TableName;
            var dataProvider = Enum.Parse<DataProviders>(provider);
            var commandText = string.Empty;

            switch (dataProvider)
            {
                case DataProviders.SqlServer:
                    commandText = $"SELECT COUNT(*) AS IsExists FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = '{tableName}'";
                    break;
                case DataProviders.Oracle:
                    commandText = $"SELECT COUNT(*) AS IsExists FROM user_tables WHERE table_name = '{tableName}'";
                    break;
                case DataProviders.MySQL:
                    commandText = $"SELECT COUNT(*) AS IsExists FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = '{tableName}';";
                    break;
                case DataProviders.PostgreSQL:
                    commandText = $"SELECT COUNT(*) AS IsExists FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = '{tableName}';";
                    break;
                case DataProviders.SQLite:
                    commandText = $"SELECT COUNT(*) AS IsExists FROM sqlite_master WHERE type='table' AND name ='{tableName}';";
                    break;
            }

            using (var databaseFactory = new DatabaseFactory(connectionString, dataProvider))
            {
                if (databaseFactory.Connection == null)
                {
                    Log.Logger.Error("[{LogCategory}] " + "Connection 생성 실패. 요청 정보 확인 필요", "ModuleInitializer/CreateNotExistTable");
                }
                else
                {
                    if (databaseFactory.Connection.IsConnectionOpen() == false)
                    {
                        databaseFactory.Connection.Open();
                    }

                    using var command = databaseFactory.Connection.CreateCommand();
                    command.CommandTimeout = 3000;
                    command.CommandText = commandText;
                    command.CommandType = CommandType.Text;
                    var isExists = command.ExecuteScalar().ToStringSafe().ToBoolean();

                    if (isExists == false)
                    {
                        if (dataSource.HasDynamicSchema() == true)
                        {
                            var ddlScript = LogDataSourceSchemaSqlBuilder.BuildCreateTable(dataSource, dataProvider);

                            command.CommandText = ddlScript;
                            command.ExecuteNonQuery();

                            result = true;
                        }
                        else
                        {
                            var sqlFilePath = PathExtensions.Combine(ModuleConfiguration.ModuleBasePath, "SQL", "Create", dataProvider.ToString() + ".txt");
                            if (File.Exists(sqlFilePath) == true)
                            {
                                var ddlScript = File.ReadAllText(sqlFilePath).Replace("{TableName}", tableName);

                                command.CommandText = ddlScript;
                                command.ExecuteNonQuery();

                                result = true;
                            }
                            else
                            {
                                Log.Logger.Error("[{LogCategory}] " + $"sqlFilePath: {sqlFilePath} 확인 필요", "ModuleInitializer/CreateNotExistTable");
                            }
                        }
                    }
                    else
                    {
                        result = true;
                    }
                }
            }

            return result;
        }
    }

    internal class Program
    {
        static void Main()
        {
            Console.WriteLine("logger");
        }
    }
}

