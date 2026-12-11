using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Dapper;

using HandStack.Core.ExtensionMethod;
using HandStack.Core.Helpers;
using HandStack.Data;
using HandStack.Web.MessageContract.Message;

using logger.Encapsulation;
using logger.Entity;

using Newtonsoft.Json;

using Polly.CircuitBreaker;

using Serilog;

namespace logger.DataClient
{
    public class LoggerClient(ILogger logger) : ILoggerClient
    {
        private ILogger logger { get; } = logger;

        private static readonly ConcurrentDictionary<string, string> sqlScriptCache = new(StringComparer.Ordinal);

        private static string GetSqlScript(string operation, string dataProvider, string tableName, int? removePeriod = null)
        {
            var cacheKey = $"{operation}_{dataProvider}_{tableName}";
            if (removePeriod.HasValue)
            {
                cacheKey += $"_{removePeriod.Value}";
            }

            return sqlScriptCache.GetOrAdd(cacheKey, _ =>
            {
                var sqlFilePath = PathExtensions.Combine(ModuleConfiguration.ModuleBasePath, "SQL", operation, dataProvider + ".txt");
                if (File.Exists(sqlFilePath) == false)
                {
                    throw new FileNotFoundException($"SQL 파일을 찾을 수 없습니다: {sqlFilePath}");
                }

                var dmlScript = File.ReadAllText(sqlFilePath).Replace("{TableName}", tableName);

                if (removePeriod.HasValue)
                {
                    dmlScript = dmlScript.Replace("{RemovePeriod}", removePeriod.Value.ToString());
                }

                return dmlScript;
            });
        }

        public async Task<bool> InsertWithPolicy(LogMessage request, IReadOnlyDictionary<string, object?>? extraPayload = null)
        {
            var result = false;

            try
            {
                ArgumentNullException.ThrowIfNull(request);

                var applicationCircuitBreakerPolicy = ModuleConfiguration.ApplicationIDCircuitBreakers[request.ApplicationID];

                if (applicationCircuitBreakerPolicy.ApplicationCircuitBreaker != null)
                {
                    await applicationCircuitBreakerPolicy.ApplicationCircuitBreaker.ExecuteAsync(async () =>
                    {
                        var dataSource = ModuleConfiguration.DataSource.Find(p => p.ApplicationID == request.ApplicationID);
                        if (dataSource != null)
                        {
                            var connectionString = dataSource.ConnectionString;
                            if (dataSource.IsDailyFileRotation() == true)
                            {
                                var now = DateTime.Now;
                                if (string.IsNullOrWhiteSpace(request.CreatedAt) == true)
                                {
                                    request.CreatedAt = now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                                }

                                var dailyConnectionString = SQLiteDailyFile.PrepareInsert(dataSource, request.CreatedAt, now);
                                if (dailyConnectionString == null)
                                {
                                    return;
                                }

                                connectionString = dailyConnectionString;
                            }

                            var provider = dataSource.DataProvider;
                            var tableName = dataSource.TableName;
                            var dataProvider = Enum.Parse<DataProviders>(provider);

                            using var databaseFactory = new DatabaseFactory(connectionString, dataProvider);
                            if (databaseFactory.Connection == null)
                            {
                                Log.Logger.Error("[{LogCategory}] Connection 생성 실패. 요청 정보 확인 필요", "LoggerClient/InsertWithPolicy");
                                return;
                            }

                            try
                            {
                                var dmlScript = string.Empty;
                                DynamicParameters dynamicParameters;

                                if (dataSource.HasDynamicSchema() == true)
                                {
                                    var command = LogDataSourceSchemaSqlBuilder.BuildInsert(dataSource, dataProvider, request, extraPayload);
                                    dmlScript = command.CommandText;
                                    dynamicParameters = command.Parameters;
                                }
                                else
                                {
                                    dmlScript = GetSqlScript("Insert", dataProvider.ToString(), tableName);
                                    dynamicParameters = new DynamicParameters();
                                    dynamicParameters.Add("@ServerID", request.ServerID, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@RunningEnvironment", request.RunningEnvironment, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@ProgramName", request.ProgramName, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@GlobalID", request.GlobalID, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@Acknowledge", request.Acknowledge, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@ApplicationID", request.ApplicationID, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@ProjectID", request.ProjectID, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@TransactionID", request.TransactionID, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@ServiceID", request.ServiceID, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@Type", request.Type, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@Flow", request.Flow, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add(dataProvider == DataProviders.Oracle ? "@LogLevel" : "@Level", request.Level, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@Format", request.Format, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@Message", string.IsNullOrWhiteSpace(request.Message) ? "" : request.Message, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@Properties", request.Properties, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@UserID", request.UserID, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@CreatedAt", string.IsNullOrWhiteSpace(request.CreatedAt) ? DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") : request.CreatedAt, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@IpAddress", request.IpAddress, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@DeviceID", request.DeviceID, DbType.String, ParameterDirection.Input);
                                    dynamicParameters.Add("@ProgramID", request.ProgramID, DbType.String, ParameterDirection.Input);
                                }

                                if (databaseFactory.Connection.IsConnectionOpen() == false)
                                {
                                    await databaseFactory.Connection.OpenAsync();
                                }

                                await databaseFactory.Connection.ExecuteAsync(dmlScript, dynamicParameters);
                                result = true;
                            }
                            catch (DynamicLogValidationException)
                            {
                                throw;
                            }
                            catch (FileNotFoundException fileNotFoundException)
                            {
                                Log.Logger.Error("[{LogCategory}] " + fileNotFoundException.Message, "LoggerClient/InsertWithPolicy");
                                throw;
                            }
                            finally
                            {
                                if (databaseFactory.Connection?.IsConnectionOpen() == true)
                                {
                                    await databaseFactory.Connection.CloseAsync();
                                }
                            }
                        }
                    });
                }
            }
            catch (DynamicLogValidationException exception)
            {
                logger.Warning("[{LogCategory}] " + exception.Message + ": " + JsonConvert.SerializeObject(request), "LoggerClient/InsertWithPolicy");
                throw;
            }
            catch (BrokenCircuitException exception)
            {
                logger.Verbose("[{LogCategory}] 로그 저장 차단 중이라 대체 파일에 기록합니다 ApplicationID: {ApplicationID}", "LoggerClient/InsertWithPolicy", request.ApplicationID);
                LogFallbackWriter.Write(request, extraPayload, "CircuitOpen: " + exception.Message);
            }
            catch (Exception exception)
            {
                logger.Error(exception, "[{LogCategory}] 로그 입력 오류: " + JsonConvert.SerializeObject(request), "LoggerClient/InsertWithPolicy");
                LogFallbackWriter.Write(request, extraPayload, exception.GetType().Name + ": " + exception.Message);
            }

            return result;
        }

        public static (string StartedAt, string EndedAt) NormalizeListPeriod(string? startedAt, string? endedAt, DateTime now, DateTime defaultStartedAt)
        {
            const string logTimeFormat = "yyyy-MM-dd HH:mm:ss.fff";

            var started = defaultStartedAt;
            var startedText = startedAt.ToStringSafe().Trim();
            if (startedText.Length > 0 && SQLiteDailyFile.TryParseLogTime(startedText, out var parsedStarted) == true)
            {
                started = parsedStarted;
            }
            else if (startedText.Length > 0)
            {
                return (startedText, endedAt.ToStringSafe().Trim());
            }

            var ended = now;
            var endedText = endedAt.ToStringSafe().Trim();
            if (endedText.Length > 0 && SQLiteDailyFile.TryParseLogTime(endedText, out var parsedEnded) == true)
            {
                ended = endedText.Contains(':') == true ? parsedEnded : parsedEnded.Date.AddDays(1).AddMilliseconds(-1);
            }
            else if (endedText.Length > 0)
            {
                return (started.ToString(logTimeFormat, CultureInfo.InvariantCulture), endedText);
            }

            return (started.ToString(logTimeFormat, CultureInfo.InvariantCulture), ended.ToString(logTimeFormat, CultureInfo.InvariantCulture));
        }

        public async Task<DataSet?> LogList(string applicationID, string? serverID, string? globalID, string? environment, string? projectID, string? serviceID, string? transactionID, string? startedAt, string? endedAt)
        {
            DataSet? result = null;

            try
            {
                var dataSource = ModuleConfiguration.DataSource.Find(p => p.ApplicationID == applicationID);
                if (dataSource != null && dataSource.IsDailyFileRotation() == true)
                {
                    var listTime = DateTime.Now;
                    (startedAt, endedAt) = NormalizeListPeriod(startedAt, endedAt, listTime, SQLiteDailyFile.KeepStartDate(dataSource, listTime));
                    return await LogListDaily(dataSource, applicationID, serverID, globalID, environment, projectID, serviceID, transactionID, startedAt, endedAt);
                }

                if (dataSource != null)
                {
                    var now = DateTime.Now;
                    (startedAt, endedAt) = NormalizeListPeriod(startedAt, endedAt, now, now.AddHours(-24));
                    var connectionString = dataSource.ConnectionString;
                    var provider = dataSource.DataProvider;
                    var tableName = dataSource.TableName;
                    var dataProvider = Enum.Parse<DataProviders>(provider);

                    using var databaseFactory = new DatabaseFactory(connectionString, dataProvider);
                    if (databaseFactory.Connection == null)
                    {
                        Log.Logger.Error("[{LogCategory}] Connection 생성 실패. 요청 정보 확인 필요", "LoggerClient/LogList");
                        return null;
                    }

                    try
                    {
                        var (dmlScript, dynamicParameters) = BuildListCommand(dataSource, dataProvider, applicationID, serverID, globalID, environment, projectID, serviceID, transactionID, startedAt, endedAt);

                        if (databaseFactory.Connection.IsConnectionOpen() == false)
                        {
                            await databaseFactory.Connection.OpenAsync();
                        }

                        using var reader = await databaseFactory.Connection.ExecuteReaderAsync(dmlScript, dynamicParameters);
                        using var ds = DataTableHelper.DataReaderToDataSet(reader);
                        result = ds;
                    }
                    catch (FileNotFoundException fileNotFoundException)
                    {
                        Log.Logger.Error("[{LogCategory}] " + fileNotFoundException.Message, "LoggerClient/LogList");
                    }
                    finally
                    {
                        if (databaseFactory.Connection?.IsConnectionOpen() == true)
                        {
                            await databaseFactory.Connection.CloseAsync();
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                logger.Error(exception, $"[{{LogCategory}}] 로그 목록 조회 오류 applicationID: {applicationID}, serverID: {serverID}, globalID: {globalID}, environment: {environment}, projectID: {projectID}, serviceID: {serviceID}, transactionID: {transactionID}, startedAt: {startedAt}, endedAt: {endedAt}", "LoggerClient/LogList");
            }

            return result;
        }

        public async Task<DataSet?> LogDetail(string applicationID, string logNo, string? logDate = null)
        {
            DataSet? result = null;

            try
            {
                var dataSource = ModuleConfiguration.DataSource.Find(p => p.ApplicationID == applicationID);
                if (dataSource != null && dataSource.IsDailyFileRotation() == true)
                {
                    return await LogDetailDaily(dataSource, applicationID, logNo, logDate);
                }

                if (dataSource != null)
                {
                    var connectionString = dataSource.ConnectionString;
                    var provider = dataSource.DataProvider;
                    var tableName = dataSource.TableName;
                    var dataProvider = Enum.Parse<DataProviders>(provider);

                    using var databaseFactory = new DatabaseFactory(connectionString, dataProvider);
                    if (databaseFactory.Connection == null)
                    {
                        Log.Logger.Error("[{LogCategory}] Connection 생성 실패. 요청 정보 확인 필요", "LoggerClient/LogDetail");
                        return null;
                    }

                    try
                    {
                        var (dmlScript, dynamicParameters) = BuildDetailCommand(dataSource, dataProvider, applicationID, logNo);

                        if (databaseFactory.Connection.IsConnectionOpen() == false)
                        {
                            await databaseFactory.Connection.OpenAsync();
                        }

                        using var reader = await databaseFactory.Connection.ExecuteReaderAsync(dmlScript, dynamicParameters);
                        using var ds = DataTableHelper.DataReaderToDataSet(reader);
                        result = ds;
                    }
                    catch (FileNotFoundException fileNotFoundException)
                    {
                        Log.Logger.Error("[{LogCategory}] " + fileNotFoundException.Message, "LoggerClient/LogDetail");
                    }
                    finally
                    {
                        if (databaseFactory.Connection?.IsConnectionOpen() == true)
                        {
                            await databaseFactory.Connection.CloseAsync();
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                logger.Error(exception, $"[{{LogCategory}}] 로그 조회 오류 applicationID: {applicationID}, logNo: {logNo}", "LoggerClient/LogDetail");
            }

            return result;
        }

        private const int MaxListRows = 500;

        private static (string CommandText, DynamicParameters Parameters) BuildListCommand(DataSource dataSource, DataProviders dataProvider, string applicationID, string? serverID, string? globalID, string? environment, string? projectID, string? serviceID, string? transactionID, string? startedAt, string? endedAt)
        {
            if (dataSource.HasDynamicSchema() == true)
            {
                var command = LogDataSourceSchemaSqlBuilder.BuildList(dataSource, dataProvider, serverID, globalID, environment, projectID, serviceID, transactionID, startedAt, endedAt);
                return (command.CommandText, command.Parameters);
            }

            var dmlScript = GetSqlScript("List", dataProvider.ToString(), dataSource.TableName);
            var dynamicParameters = new DynamicParameters();
            dynamicParameters.Add("@ServerID", serverID.ToStringSafe(), DbType.String, ParameterDirection.Input);
            dynamicParameters.Add("@Environment", environment.ToStringSafe(), DbType.String, ParameterDirection.Input);
            dynamicParameters.Add("@GlobalID", globalID.ToStringSafe(), DbType.String, ParameterDirection.Input);
            dynamicParameters.Add("@ApplicationID", applicationID.ToStringSafe(), DbType.String, ParameterDirection.Input);
            dynamicParameters.Add("@ProjectID", projectID.ToStringSafe(), DbType.String, ParameterDirection.Input);
            dynamicParameters.Add("@TransactionID", transactionID.ToStringSafe(), DbType.String, ParameterDirection.Input);
            dynamicParameters.Add("@ServiceID", serviceID.ToStringSafe(), DbType.String, ParameterDirection.Input);
            dynamicParameters.Add("@StartedAt", startedAt.ToStringSafe(), DbType.String, ParameterDirection.Input);
            dynamicParameters.Add("@EndedAt", endedAt.ToStringSafe(), DbType.String, ParameterDirection.Input);
            return (dmlScript, dynamicParameters);
        }

        private static (string CommandText, DynamicParameters Parameters) BuildDetailCommand(DataSource dataSource, DataProviders dataProvider, string applicationID, string logNo)
        {
            if (dataSource.HasDynamicSchema() == true)
            {
                var command = LogDataSourceSchemaSqlBuilder.BuildDetail(dataSource, dataProvider, logNo);
                return (command.CommandText, command.Parameters);
            }

            var dmlScript = GetSqlScript("Get", dataProvider.ToString(), dataSource.TableName);
            var dynamicParameters = new DynamicParameters();
            dynamicParameters.Add("@ApplicationID", applicationID, DbType.String, ParameterDirection.Input);
            dynamicParameters.Add("@LogNo", logNo, DbType.Int32, ParameterDirection.Input);
            return (dmlScript, dynamicParameters);
        }

        /// <summary>
        /// 날짜별 파일을 최신 날짜부터 차례로 조회해 한 목록으로 합칩니다. 최대 500건이며 LogDate(yyyy-MM-dd) 컬럼이 추가됩니다.
        /// 이미 압축된 날짜(SQLiteKeepDays 이전)는 조회하지 않습니다.
        /// </summary>
        private async Task<DataSet?> LogListDaily(DataSource dataSource, string applicationID, string? serverID, string? globalID, string? environment, string? projectID, string? serviceID, string? transactionID, string? startedAt, string? endedAt)
        {
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString);
            if (layout == null)
            {
                Log.Logger.Error("[{LogCategory}] " + $"ApplicationID: {applicationID} ConnectionString 의 file: 경로 확인 필요", "LoggerClient/LogListDaily");
                return null;
            }

            var now = DateTime.Now;
            var keepStart = SQLiteDailyFile.KeepStartDate(dataSource, now);
            var rangeStart = SQLiteDailyFile.TryParseLogTime(startedAt, out var started) == true ? started.Date : keepStart;
            var rangeEnd = SQLiteDailyFile.TryParseLogTime(endedAt, out var ended) == true ? ended.Date : now.Date;
            if (rangeStart < keepStart)
            {
                SQLiteDailyFile.Warn(applicationID + "/list", $"ApplicationID: {applicationID} 조회 시작일({rangeStart:yyyy-MM-dd})이 SQLite 보관 범위({keepStart:yyyy-MM-dd} 이후)보다 앞서 압축 보관된 날짜는 조회하지 않습니다", "LoggerClient/LogListDaily");
            }

            DataTable? merged = null;
            foreach (var file in layout.ListFiles().Where(item => item.Date >= rangeStart && item.Date <= rangeEnd))
            {
                var remaining = MaxListRows - (merged?.Rows.Count ?? 0);
                if (remaining <= 0)
                {
                    break;
                }

                using var databaseFactory = new DatabaseFactory(layout.ConnectionStringFor(file.Date), DataProviders.SQLite);
                if (databaseFactory.Connection == null)
                {
                    Log.Logger.Error("[{LogCategory}] " + $"Connection 생성 실패. {file.Path}", "LoggerClient/LogListDaily");
                    continue;
                }

                try
                {
                    var (dmlScript, dynamicParameters) = BuildListCommand(dataSource, DataProviders.SQLite, applicationID, serverID, globalID, environment, projectID, serviceID, transactionID, startedAt, endedAt);

                    if (databaseFactory.Connection.IsConnectionOpen() == false)
                    {
                        await databaseFactory.Connection.OpenAsync();
                    }

                    using var reader = await databaseFactory.Connection.ExecuteReaderAsync(dmlScript, dynamicParameters);
                    using var ds = DataTableHelper.DataReaderToDataSet(reader);
                    if (ds == null || ds.Tables.Count == 0)
                    {
                        continue;
                    }

                    var table = ds.Tables[0];
                    if (merged == null)
                    {
                        merged = table.Clone();
                        if (merged.Columns.Contains("LogDate") == false)
                        {
                            merged.Columns.Add("LogDate", typeof(string));
                        }
                    }

                    var logDate = file.Date.ToString("yyyy-MM-dd");
                    foreach (var row in table.Rows.Cast<DataRow>().Take(remaining))
                    {
                        var target = merged.NewRow();
                        foreach (DataColumn column in table.Columns)
                        {
                            target[column.ColumnName] = row[column];
                        }

                        target["LogDate"] = logDate;
                        merged.Rows.Add(target);
                    }
                }
                catch (Exception exception)
                {
                    logger.Error(exception, $"[{{LogCategory}}] 날짜별 로그 목록 조회 오류 applicationID: {applicationID}, file: {file.Path}", "LoggerClient/LogListDaily");
                }
                finally
                {
                    if (databaseFactory.Connection?.IsConnectionOpen() == true)
                    {
                        await databaseFactory.Connection.CloseAsync();
                    }
                }
            }

            if (merged == null)
            {
                return null;
            }

            var result = new DataSet();
            result.Tables.Add(merged);
            return result;
        }

        /// <summary>
        /// logDate 가 있으면 그 날짜 파일에서, 없으면 최신 날짜부터 차례로 찾아 처음 일치하는 로그를 반환합니다.
        /// 날짜별 파일은 LogNo 가 날짜마다 1부터 시작하므로 목록의 LogDate 를 함께 전달하는 것이 정확합니다.
        /// </summary>
        private async Task<DataSet?> LogDetailDaily(DataSource dataSource, string applicationID, string logNo, string? logDate)
        {
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString);
            if (layout == null)
            {
                Log.Logger.Error("[{LogCategory}] " + $"ApplicationID: {applicationID} ConnectionString 의 file: 경로 확인 필요", "LoggerClient/LogDetailDaily");
                return null;
            }

            var files = layout.ListFiles();
            if (string.IsNullOrWhiteSpace(logDate) == false)
            {
                if (SQLiteDailyFile.TryParseLogTime(logDate, out var date) == false)
                {
                    logger.Warning($"[{{LogCategory}}] logDate 형식 확인 필요: {logDate}", "LoggerClient/LogDetailDaily");
                    return null;
                }

                files = files.Where(item => item.Date == date.Date).ToList();
            }

            foreach (var file in files)
            {
                using var databaseFactory = new DatabaseFactory(layout.ConnectionStringFor(file.Date), DataProviders.SQLite);
                if (databaseFactory.Connection == null)
                {
                    Log.Logger.Error("[{LogCategory}] " + $"Connection 생성 실패. {file.Path}", "LoggerClient/LogDetailDaily");
                    continue;
                }

                try
                {
                    var (dmlScript, dynamicParameters) = BuildDetailCommand(dataSource, DataProviders.SQLite, applicationID, logNo);

                    if (databaseFactory.Connection.IsConnectionOpen() == false)
                    {
                        await databaseFactory.Connection.OpenAsync();
                    }

                    using var reader = await databaseFactory.Connection.ExecuteReaderAsync(dmlScript, dynamicParameters);
                    var ds = DataTableHelper.DataReaderToDataSet(reader);
                    if (ds != null && ds.Tables.Count > 0 && ds.Tables[0].Rows.Count > 0)
                    {
                        return ds;
                    }

                    ds?.Dispose();
                }
                catch (Exception exception)
                {
                    logger.Error(exception, $"[{{LogCategory}}] 날짜별 로그 조회 오류 applicationID: {applicationID}, logNo: {logNo}, file: {file.Path}", "LoggerClient/LogDetailDaily");
                }
                finally
                {
                    if (databaseFactory.Connection?.IsConnectionOpen() == true)
                    {
                        await databaseFactory.Connection.CloseAsync();
                    }
                }
            }

            return null;
        }

        public async Task Delete(CancellationToken cancellationToken = default)
        {
            for (var i = 0; i < ModuleConfiguration.DataSource.Count; i++)
            {
                var dataSource = ModuleConfiguration.DataSource[i];
                if (dataSource.IsDailyFileRotation() == true)
                {
                    continue;
                }

                using var cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                try
                {
                    var connectionString = dataSource.ConnectionString;
                    var provider = dataSource.DataProvider;
                    var tableName = dataSource.TableName;
                    var dataProvider = Enum.Parse<DataProviders>(provider);

                    using var databaseFactory = new DatabaseFactory(connectionString, dataProvider);
                    if (databaseFactory.Connection == null)
                    {
                        Log.Logger.Error("[{LogCategory}] Connection 생성 실패. 요청 정보 확인 필요", "LoggerClient/Delete");
                        continue;
                    }

                    try
                    {
                        var dmlScript = dataSource.HasDynamicSchema() == true
                            ? LogDataSourceSchemaSqlBuilder.BuildDelete(dataSource, dataProvider)
                            : GetSqlScript("Delete", dataProvider.ToString(), tableName, dataSource.RemovePeriod);

                        if (string.IsNullOrWhiteSpace(dmlScript) == true)
                        {
                            continue;
                        }

                        cancellationTokenSource.CancelAfter(60000);
                        if (databaseFactory.Connection.IsConnectionOpen() == false)
                        {
                            await databaseFactory.Connection.OpenAsync(cancellationTokenSource.Token);
                        }

                        await databaseFactory.Connection.ExecuteScalarAsync(dmlScript);
                    }
                    catch (FileNotFoundException fileNotFoundException)
                    {
                        Log.Logger.Error("[{LogCategory}] " + fileNotFoundException.Message, "LoggerClient/Delete");
                    }
                    finally
                    {
                        if (databaseFactory.Connection?.IsConnectionOpen() == true)
                        {
                            await databaseFactory.Connection.CloseAsync();
                        }
                    }
                }
                catch (OperationCanceledException operationCanceledException)
                {
                    logger.Warning(operationCanceledException, $"[{{LogCategory}}] 로그 삭제 타임아웃 applicationID: {dataSource.ApplicationID}, provider: {dataSource.DataProvider}", "LoggerClient/Delete");
                }
                catch (Exception exception)
                {
                    logger.Error(exception, $"[{{LogCategory}}] 로그 삭제 오류 applicationID: {dataSource.ApplicationID}, provider: {dataSource.DataProvider}", "LoggerClient/Delete");
                }
            }
        }
    }
}
