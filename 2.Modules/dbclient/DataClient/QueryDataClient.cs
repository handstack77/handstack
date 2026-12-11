using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Serialization;

using Dapper;

using dbclient.Encapsulation;
using dbclient.Entity;
using dbclient.Extensions;
using dbclient.NativeParameters;
using dbclient.Profiler;

using HandStack.Core.ExtensionMethod;
using HandStack.Core.Helpers;
using HandStack.Data;
using HandStack.Web;
using HandStack.Web.ApiClient;
using HandStack.Web.Entity;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.DataObject;
using HandStack.Web.MessageContract.Enumeration;
using HandStack.Web.MessageContract.Message;

using MySqlConnector;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using NpgsqlTypes;

using Oracle.ManagedDataAccess.Client;

using Serilog;

namespace dbclient.DataClient
{
    /// <code>
    /// using (QueryDataClient queryDataClient = new QueryDataClient())
    /// {
    ///     List<DynamicParameter> parameters = new List<DynamicParameter>();
    ///     parameters.Add("#ApplicationID", 0);
    ///     parameters.Add("@ApplicationID", 0);
    ///     parameters.Add("@BusinessID", 0);
    ///     parameters.Add("@CodeGroupID", "hello world");
    ///     
    ///	    var dynamicResult = queryDataClient.ExecuteDirectSQLMap("DZAAA001L00", parameters);
    ///	    if (string.IsNullOrWhiteSpace(dynamicResult.ExceptionText))
    ///	    {
    ///	    	List<DomainClient> clients = queryDataClient.DbConnection.Query<DomainClient>(dynamicResult.ParseSQL, dynamicResult.DynamicParameters).AsList();
    ///	    }
    /// }
    /// </code>
    public class QueryDataClient(Serilog.ILogger logger, TransactionClient businessApiClient, DbClientLoggerClient loggerClient) : IQueryDataClient
    {
        public DbConnection? DbConnection { get; private set; } = null;

        private readonly Encoding encoding = Encoding.UTF8;

        private Serilog.ILogger logger { get; } = logger;

        private DbClientLoggerClient loggerClient { get; } = loggerClient;

        private TransactionClient businessApiClient { get; } = businessApiClient;

        public DynamicResult ExecuteDirectSQLMap(string queryID, List<DynamicParameter> parameters, bool paddingParameter = false)
        {
            var request = new DynamicRequest();
            var response = new DynamicResponse();
            var dynamicObjects = new List<QueryObject>
            {
                new() { QueryID = queryID, Parameters = parameters }
            };

            request.DynamicObjects = dynamicObjects;

            var result = new DynamicResult();
            var transactionDynamicObjects = new Dictionary<string, TransactionDynamicObjects>();
            Tuple<string, DataProviders, string>? connectionInfo = null;

            try
            {
                var logQuerys = new List<string>();
                var i = 0;
                foreach (var queryObject in request.DynamicObjects)
                {

                    var statementMap = DatabaseMapper.GetStatementMap(queryObject.QueryID);
                    if (statementMap == null)
                    {
                        result.ExceptionText = $"QueryID - {queryObject.QueryID}에 대한 매핑 정보 필요";
                        return result;
                    }

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        if (logQuerys.Contains(queryObject.QueryID) == false)
                        {
                            logQuerys.Add(queryObject.QueryID);
                        }
                    }

                    connectionInfo = GetConnectionInfomation(queryObject, statementMap.ApplicationID, statementMap.ProjectID, statementMap.DataSourceID);

                    transactionDynamicObjects.Add(string.Concat(queryObject.QueryID, "_", i.ToString()), new TransactionDynamicObjects()
                    {
                        DynamicTransaction = queryObject,
                        Statement = statementMap,
                    });

                    i++;
                }

                if (logQuerys.Count > 0)
                {
                    if (ModuleConfiguration.IsTransactionLogging == true)
                    {
                        var logData = $"QueryID: {string.Join(", ", logQuerys.ToArray())}";
                        if (ModuleConfiguration.IsLogServer == true)
                        {
                            loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteDirectSQLMap", (string error) =>
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDirectSQLMap", request.GlobalID);
                            });
                        }
                        else
                        {
                            logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteDirectSQLMap", request.GlobalID);
                        }
                    }
                }

                if (connectionInfo == null)
                {
                    result.ExceptionText = $"{request.RequestID}에 대한 DataSourceID 데이터 원본 정보 필요";
                    return result;
                }

                var databaseProvider = connectionInfo.Item2;

                i = 0;
                foreach (var transactionDynamicObject in transactionDynamicObjects)
                {
                    var queryObject = transactionDynamicObject.Value.DynamicTransaction;
                    var statementMap = transactionDynamicObject.Value.Statement;

                    if (queryObject == null || statementMap == null)
                    {
                        result.ExceptionText = $"QueryObject 또는 StatementMap 정보 필요";
                        return result;
                    }

                    dynamic? dynamicParameters = CreateDynamicParameters(databaseProvider, statementMap);
                    var parseSQL = DatabaseMapper.Find(statementMap, queryObject, (object?)dynamicParameters, databaseProvider);
                    if (dynamicParameters != null && queryObject.Parameters != null)
                    {
                        var dbParameterMaps = statementMap.DbParameters;
                        foreach (var dbParameterMap in dbParameterMaps)
                        {
                            if (DatabaseMapper.IsFilterParameter(statementMap, dbParameterMap.Name))
                            {
                                continue;
                            }
                            var dynamicParameter = GetDbParameterMap(dbParameterMap.Name, queryObject.Parameters);
                            dynamicParameter = ApplySourceParameter(dbParameterMap, dynamicParameter, queryObject.Parameters);

                            if (dynamicParameter == null)
                            {
                                if (paddingParameter == true)
                                {
                                    dynamicParameter = new DynamicParameter()
                                    {
                                        ParameterName = dbParameterMap.Name,
                                        DbType = dbParameterMap.DbType,
                                        Value = null
                                    };
                                }
                                else
                                {
                                    result.ExceptionText = $"ParameterMap - {dbParameterMap.Name}에 대한 매핑 정보 필요";
                                    return result;
                                }
                            }

                            dynamicParameters?.Add(
                                    dynamicParameter.ParameterName,
                                    dynamicParameter.Value == null && dbParameterMap.DefaultValue != "NULL" ? dbParameterMap.DefaultValue : dynamicParameter.Value,
                                    Enum.Parse<DbType>(string.IsNullOrWhiteSpace(dbParameterMap.DbType) ? dynamicParameter.DbType : dbParameterMap.DbType),
                                    Enum.Parse<ParameterDirection>(dbParameterMap.Direction),
                                    dbParameterMap.Length <= 0 ? -1 : dbParameterMap.Length
                                );
                        }
                    }

                    result.ParseSQL = parseSQL;
                    result.DynamicParameters = dynamicParameters;

                    response.Acknowledge = AcknowledgeType.Success;
                }
            }
            catch (Exception exception)
            {
                result.ExceptionText = exception.ToMessage();
            }

            return result;
        }

        public async Task ExecuteDynamicSQLMap(DynamicRequest request, DynamicResponse response)
        {
            ArgumentNullException.ThrowIfNull(response);

            var isCommandError = false;
            ArgumentNullException.ThrowIfNull(request);
            request.RequestID ??= "NULL";
            var transactionDynamicObjects = new Dictionary<string, TransactionDynamicObjects>();
            var databaseTransactionObjects = new List<DatabaseTransactionObjects>();

            try
            {
                if (request.DynamicObjects == null || request.DynamicObjects.Count == 0)
                {
                    response.ExceptionText = $"거래 요청 정보 확인 필요 request: {JsonConvert.SerializeObject(request)}";
                    return;
                }

                var logQuerys = new List<string>();
                var i = 0;
                foreach (var queryObject in request.DynamicObjects)
                {

                    var statementMap = DatabaseMapper.GetStatementMap(queryObject.QueryID);
                    if (statementMap == null)
                    {
                        response.ExceptionText = $"QueryID - {queryObject.QueryID}에 대한 매핑 정보 필요";
                        return;
                    }

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        if (logQuerys.Contains(queryObject.QueryID) == false)
                        {
                            logQuerys.Add(queryObject.QueryID);
                        }
                    }

                    var connectionInfo = GetConnectionInfomation(queryObject, statementMap.ApplicationID, statementMap.ProjectID, statementMap.DataSourceID);

                    transactionDynamicObjects.Add(string.Concat(queryObject.QueryID, "_", i.ToString()), new TransactionDynamicObjects()
                    {
                        DynamicTransaction = queryObject,
                        Statement = statementMap,
                        ConnectionString = connectionInfo == null ? "" : (connectionInfo.Item2 == DataProviders.SQLite ? connectionInfo.Item1.Replace("\\", "/") : connectionInfo.Item1),
                        DataProvider = connectionInfo == null ? DataProviders.SQLite : connectionInfo.Item2,
                        TransactionIsolationLevel = connectionInfo == null ? "ReadCommitted" : connectionInfo.Item3
                    });

                    i++;
                }

                if (logQuerys.Count > 0)
                {
                    if (ModuleConfiguration.IsTransactionLogging == true)
                    {
                        var logData = $"QueryID: {string.Join(", ", logQuerys.ToArray())}";
                        if (ModuleConfiguration.IsLogServer == true)
                        {
                            loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMap", request.GlobalID);
                            });
                        }
                        else
                        {
                            logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteDynamicSQLMap", request.GlobalID);
                        }
                    }
                }

                foreach (var item in transactionDynamicObjects)
                {
                    if (string.IsNullOrWhiteSpace(item.Value.ConnectionString))
                    {
                        response.ExceptionText = $"{item.Key}에 대한 DataSourceID 데이터 원본 확인 필요";
                        return;
                    }
                }

                i = 0;
                var dataRows = new Dictionary<int, DataRow?>();
                var additionalData = new DataTable();
                additionalData.Columns.Add("MessageCode", typeof(string));
                additionalData.Columns.Add("MessageText", typeof(string));
                var mergeMetaDatas = new List<string>();
                var mergeDatas = new List<object>();
                foreach (var transactionDynamicObject in transactionDynamicObjects)
                {
                    var dynamicObject = transactionDynamicObject.Value.DynamicTransaction;
                    if (dynamicObject.Parameters.Count > 0 && dynamicObject.Parameters[0].ParameterName == "DefaultEmpty")
                    {
                        continue;
                    }

                    var statementMap = transactionDynamicObject.Value.Statement;

                    var databaseProvider = transactionDynamicObject.Value.DataProvider;
                    var databaseTransactionObject = CreateDatabaseTransactionFactory(request, databaseTransactionObjects, transactionDynamicObject, statementMap, databaseProvider);
                    var connectionFactory = databaseTransactionObject.ConnectionFactory!;
                    var databaseTransaction = databaseTransactionObject.DatabaseTransaction;

                    dynamic? dynamicParameters = CreateDynamicParameters(databaseProvider, statementMap);

                    if (dynamicObject.Parameters.Count > 0)
                    {
                        if (dynamicObject.BaseFieldMappings != null && dynamicObject.BaseFieldMappings.Count > 0)
                        {
                            var baseSequence = statementMap.Seq - 1;
                            DataRow? dataRow = null;
                            if (dataRows.Count > 0 && statementMap.Seq > 0)
                            {
                                dataRow = dataRows.GetValueOrDefault(baseSequence);
                            }

                            for (var baseFieldIndex = 0; baseFieldIndex < dynamicObject.BaseFieldMappings.Count; baseFieldIndex++)
                            {
                                var baseFieldMapping = dynamicObject.BaseFieldMappings[baseFieldIndex];

                                if (!string.IsNullOrWhiteSpace(baseFieldMapping.BaseSequence))
                                {
                                    var baseSequenceMapping = baseFieldMapping.BaseSequence.ParseInt(0);
                                    if (baseSequence != baseSequenceMapping)
                                    {
                                        baseSequence = baseSequenceMapping;
                                        dataRow = dataRows.GetValueOrDefault(baseSequence);
                                    }
                                }

                                if (dataRow == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - QueryID: '{dynamicObject.QueryID}', Sequence: '{baseSequence}'에 대한 매핑 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                if (dataRow[baseFieldMapping.SourceFieldID] == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - QueryID: '{dynamicObject.QueryID}', Sequence: '{baseSequence}'에 대한 SourceFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == baseFieldMapping.TargetFieldID);

                                if (dynamicParameter == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - {dynamicObject.QueryID}에 대한 TargetFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                dynamicParameter.Value = dataRow[baseFieldMapping.SourceFieldID];
                            }
                        }

                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }
                    else
                    {
                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }

                    var SQLID = "";
                    var executeDataID = dynamicObject.QueryID + "_" + i.ToString();

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        var logData = $"Pretreatment: {executeDataID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                        {
                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMap");
                        });
                    }

                    var (SQL, ResultType) = DatabaseMapper.FindPretreatment(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                    if (SQL != null && ResultType != null)
                    {
                        if (SQL.Replace(Environment.NewLine, "").Replace("\t", "").Trim() != "")
                        {
                            SQLID = executeDataID + "_pretreatment";

                            if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                            {
                                var sqlLogData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, sqlLogData, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + sqlLogData, "QueryDataClient/ExecuteDynamicSQLMap");
                                });
                            }

                            var pretreatmentProfiler = new ConsoleProfiler(request.RequestID, SQLID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);
                            var pretreatmentConnection = new ProfilerDbConnection(connectionFactory.Connection, pretreatmentProfiler);
                            using (var pretreatmentReader = await pretreatmentConnection.ExecuteReaderAsync(SQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                            {
                                try
                                {
                                    using (var ds = DataTableHelper.DataReaderToDataSet(pretreatmentReader))
                                    {
                                        var resultTypes = ResultType.Split(",");
                                        if (resultTypes.Length != (ds == null ? 0 : ds.Tables.Count))
                                        {
                                            response.ExceptionText = $"Pretreatment - 전처리 쿼리 실행 결과와 {ResultType} 설정 확인 필요";
                                            isCommandError = true;
                                            goto TransactionException;
                                        }

                                        if (ds != null)
                                        {
                                            for (var j = 0; j < ds.Tables.Count; j++)
                                            {
                                                var resultType = resultTypes[j].Trim();
                                                var table = ds.Tables[j];
                                                if (table.Columns.Count == 0)
                                                {
                                                    continue;
                                                }

                                                if (resultType == "Row")
                                                {
                                                    var rowItem = table.Rows[0];
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        PretreatmentAddParameter(databaseProvider, statementMap, dynamicParameters, rowItem, item);

                                                        var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                        if (dynamicParameter == null)
                                                        {
                                                            DataProviders? dataProvider = null;
                                                            if (statementMap.NativeDataClient == true)
                                                            {
                                                                dataProvider = databaseProvider;
                                                            }

                                                            dynamicParameter = new DynamicParameter
                                                            {
                                                                ParameterName = item.ColumnName,
                                                                Length = item.MaxLength,
                                                                DbType = GetProviderDbType(item, dataProvider),
                                                                Value = rowItem[item.ColumnName]
                                                            };
                                                            dynamicObject.Parameters.Add(dynamicParameter);
                                                        }
                                                        else
                                                        {
                                                            dynamicParameter.Value = rowItem[item.ColumnName];
                                                        }
                                                    }
                                                }
                                                else if (resultType == "List")
                                                {
                                                    var parameters = new List<object>();
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        var dataView = new DataView(table);
                                                        var dataTable = dataView.ToTable(true, item.ColumnName);
                                                        foreach (DataRow row in dataTable.Rows)
                                                        {
                                                            parameters.Add(row[0]);
                                                        }

                                                        if (parameters.Count > 0)
                                                        {
                                                            dynamicParameters?.Add(item.ColumnName, parameters);

                                                            var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                            if (dynamicParameter == null)
                                                            {
                                                                DataProviders? dataProvider = null;
                                                                if (statementMap.NativeDataClient == true)
                                                                {
                                                                    dataProvider = databaseProvider;
                                                                }

                                                                dynamicParameter = new DynamicParameter
                                                                {
                                                                    ParameterName = item.ColumnName,
                                                                    Length = item.MaxLength,
                                                                    DbType = GetProviderDbType(item, dataProvider),
                                                                    Value = parameters
                                                                };
                                                                dynamicObject.Parameters.Add(dynamicParameter);
                                                            }
                                                            else
                                                            {
                                                                dynamicParameter.Value = parameters;
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                    pretreatmentReader?.Close();
                                }
                                catch (Exception exception)
                                {
                                    response.ExceptionText = $"SQLID: {SQLID}, ExceptionText: {exception.ToMessage()}, ExecuteSQL: \n\n{pretreatmentProfiler.ExecuteSQL}";
                                    loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                                    {
                                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMap");
                                    });

                                    isCommandError = true;
                                    goto TransactionException;
                                }
                                finally
                                {
                                    pretreatmentReader?.Close();
                                }
                            }

                            var logData = $"SQLID: {SQLID}, ExecuteSQL: \n\n{pretreatmentProfiler.ExecuteSQL}";
                            if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                            {
                                loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMap");
                                });
                            }
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(statementMap.BeforeTransactionCommand))
                    {
                        var logData = "";
                        if (ModuleConfiguration.IsTransactionLogging == true)
                        {
                            logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, CommandID={statementMap.BeforeTransactionCommand}, , dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, $"ExecuteDynamicSQLMap/BeforeTransactionCommand", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "ExecuteDynamicSQLMap/BeforeTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "ExecuteDynamicSQLMap/BeforeTransactionCommand", request.GlobalID);
                            }
                        }

                        var transactionCommands = statementMap.BeforeTransactionCommand.Split('|');
                        var beforeCommandResult = await businessApiClient.OnewayTransactionCommandAsync(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                        if (!string.IsNullOrWhiteSpace(beforeCommandResult))
                        {
                            response.ExceptionText = $"ExecuteDynamicSQLMap.BeforeTransactionCommand Error: {beforeCommandResult}";

                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"ExecuteDynamicSQLMap/BeforeTransactionCommand", (string error) =>
                                {
                                    logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "ExecuteDynamicSQLMap/BeforeTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "ExecuteDynamicSQLMap/BeforeTransactionCommand", request.GlobalID);
                            }

                            isCommandError = true;
                            goto TransactionException;
                        }
                    }

                    SQLID = executeDataID + "_statement";
                    var profiler = new ConsoleProfiler(request.RequestID, executeDataID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);

                    try
                    {
                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMap");
                            });
                        }

                        var parseSQL = DatabaseMapper.Find(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                        if (IsEmptySql(parseSQL))
                        {
                            if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                            {
                                var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", empty SQL passing" + logData, "QueryDataClient/ExecuteDynamicSQLMap");
                                });
                            }

                            continue;
                        }

                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMap");
                            });
                        }

                        var connection = new ProfilerDbConnection(connectionFactory.Connection, profiler);
                        using (var mainReader = connection.ExecuteReader(parseSQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                        {
                            try
                            {
                                if (dynamicObject.IgnoreResult == true)
                                {
                                    using var dataTable = DataTableHelper.DataReaderToSingleRowTable(mainReader);
                                    if (dataTable == null)
                                    {
                                        continue;
                                    }

                                    if (dataTable.Rows.Count > 0)
                                    {
                                        dataRows[statementMap.Seq] = dataTable.Rows[^1];
                                    }
                                    else
                                    {
                                        dataRows[statementMap.Seq] = null;
                                    }
                                }
                                else
                                {
                                    using var ds = DataTableHelper.DataReaderToDataSet(mainReader);
                                    var jsonObjectType = JsonObjectType.FormJson;

                                    if (ds != null)
                                    {
                                        for (var j = 0; j < ds.Tables.Count; j++)
                                        {
                                            var table = ds.Tables[j];
                                            if (table.Columns.Count == 0)
                                            {
                                                continue;
                                            }

                                            if (dynamicObject.BaseFieldRelations != null && dynamicObject.BaseFieldRelations.Count > 0)
                                            {
                                                var baseFieldRelation = dynamicObject.BaseFieldRelations[j];
                                                if (baseFieldRelation != null && baseFieldRelation.BaseSequence >= 0 && ((ds.Tables.Count - 1) >= baseFieldRelation.BaseSequence))
                                                {
                                                    var baseTable = ds.Tables[baseFieldRelation.BaseSequence];
                                                    if (baseTable != null)
                                                    {
                                                        var baseColumnID = string.IsNullOrWhiteSpace(baseFieldRelation.RelationFieldID) ? "_Children" : baseFieldRelation.RelationFieldID;
                                                        if (baseTable.Columns.Contains(baseColumnID) == false && baseFieldRelation.RelationMappings.Count > 0)
                                                        {
                                                            baseTable.Columns.Add(baseColumnID, typeof(object));

                                                            var dvChildren = table.AsDataView();
                                                            foreach (DataRow row in baseTable.Rows)
                                                            {
                                                                var rowFilters = new List<string>() { "1<2" };
                                                                foreach (var item in baseFieldRelation.RelationMappings)
                                                                {
                                                                    if (baseTable.Columns.Contains(item.BaseFieldID) == true && table.Columns.Contains(item.ChildrenFieldID) == true)
                                                                    {
                                                                        rowFilters.Add($" AND {item.BaseFieldID} = '{row[item.ChildrenFieldID]}'");
                                                                    }
                                                                }

                                                                if (rowFilters.Count > 1)
                                                                {
                                                                    dvChildren.RowFilter = string.Join("", rowFilters);

                                                                    DataTable? dtChildren = null;
                                                                    if (baseFieldRelation.ColumnNames.Count > 0)
                                                                    {
                                                                        dtChildren = dvChildren.ToTable(false, baseFieldRelation.ColumnNames.ToArray());
                                                                    }
                                                                    else
                                                                    {
                                                                        dtChildren = dvChildren.ToTable();
                                                                        foreach (var item in baseFieldRelation.RelationMappings)
                                                                        {
                                                                            dtChildren.Columns.Remove(item.ChildrenFieldID);
                                                                        }
                                                                    }

                                                                    row[baseColumnID] = dtChildren;
                                                                }
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }

                                        for (var j = 0; j < ds.Tables.Count; j++)
                                        {
                                            var table = ds.Tables[j];
                                            if (table.Columns.Count == 0)
                                            {
                                                continue;
                                            }

                                            if (dynamicObject.BaseFieldRelations != null && dynamicObject.BaseFieldRelations.Count > 0)
                                            {
                                                var baseFieldRelation = dynamicObject.BaseFieldRelations[j];
                                                if (baseFieldRelation != null)
                                                {
                                                    if (baseFieldRelation.DisposeResult == true)
                                                    {
                                                        ds.Tables.Remove(table);
                                                    }
                                                }
                                            }
                                        }

                                        for (var j = 0; j < ds.Tables.Count; j++)
                                        {
                                            var table = ds.Tables[j];
                                            if (table.Columns.Count == 0)
                                            {
                                                continue;
                                            }

                                            if (dynamicObject.JsonObjects == null || dynamicObject.JsonObjects.Count == 0)
                                            {
                                                jsonObjectType = dynamicObject.JsonObject;
                                            }
                                            else
                                            {
                                                try
                                                {
                                                    jsonObjectType = dynamicObject.JsonObjects[i];
                                                }
                                                catch
                                                {
                                                    jsonObjectType = dynamicObject.JsonObject;
                                                }
                                            }

                                            var sb = new StringBuilder(256);
                                            for (var k = 0; k < table.Columns.Count; k++)
                                            {
                                                var column = table.Columns[k];
                                                string metaDataType = JsonExtensions.toMetaDataType(column.DataType.Name);
                                                if (metaDataType == "string")
                                                {
                                                    sb.Append($"{column.ColumnName}:{metaDataType}|{column.MaxLength};");
                                                }
                                                else
                                                {
                                                    sb.Append($"{column.ColumnName}:{metaDataType};");
                                                }
                                            }

                                            switch (jsonObjectType)
                                            {
                                                case JsonObjectType.FormJson:
                                                    mergeMetaDatas.Add(sb.ToString());
                                                    mergeDatas.Add(FormJson.ToJsonObject("FormData" + i.ToString(), table));
                                                    break;
                                                case JsonObjectType.GridJson:
                                                    mergeMetaDatas.Add(sb.ToString());
                                                    mergeDatas.Add(GridJson.ToJsonObject("GridData" + i.ToString(), table));
                                                    break;
                                                case JsonObjectType.ChartJson:
                                                    mergeMetaDatas.Add(sb.ToString());
                                                    mergeDatas.Add(ChartGridJson.ToJsonObject("ChartData" + i.ToString(), table));
                                                    break;
                                                case JsonObjectType.DataSetJson:
                                                    mergeMetaDatas.Add(sb.ToString());
                                                    mergeDatas.Add(DataTableJson.ToJsonObject("DataSetData" + i.ToString(), table));
                                                    break;
                                                case JsonObjectType.AdditionJson:
                                                    additionalData.Merge(table);
                                                    break;
                                            }

                                            if (table.Rows.Count > 0)
                                            {
                                                dataRows[statementMap.Seq] = table.Rows[^1];
                                            }
                                            else
                                            {
                                                dataRows[statementMap.Seq] = null;
                                            }

                                            i++;
                                        }
                                    }
                                }
                            }
                            catch (Exception exception)
                            {
                                response.ExceptionText = exception.ToMessage();
                                var logData = $"SQLID: {SQLID}, ExceptionText: {response.ExceptionText}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";

                                loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                                {
                                    logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMap");
                                });

                                if (!string.IsNullOrWhiteSpace(statementMap.FallbackTransactionCommand))
                                {
                                    logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, FallbackTransactionCommand: {statementMap.FallbackTransactionCommand}, dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                                    if (ModuleConfiguration.IsLogServer == true)
                                    {
                                        loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/FallbackTransactionCommand", (string error) =>
                                        {
                                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/FallbackTransactionCommand");
                                        });
                                    }
                                    else
                                    {
                                        logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                    }

                                    var transactionCommands = statementMap.FallbackTransactionCommand.Split('|');
                                    var fallbackCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                                    if (!string.IsNullOrWhiteSpace(fallbackCommandResult))
                                    {
                                        response.ExceptionText += $", ExecuteDynamicSQLMap.FallbackTransactionCommand Error: {fallbackCommandResult}";

                                        if (ModuleConfiguration.IsLogServer == true)
                                        {
                                            loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"QueryDataClient/FallbackTransactionCommand", (string error) =>
                                            {
                                                logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand");
                                            });
                                        }
                                        else
                                        {
                                            logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                mainReader?.Close();
                            }
                        }

                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMap");
                            });
                        }
                    }
                    catch (Exception exception)
                    {
                        response.ExceptionText = exception.ToMessage();
                        var logData = $"SQLID: {SQLID}, ExceptionText: {response.ExceptionText}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";

                        loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMap");
                        });

                        if (!string.IsNullOrWhiteSpace(statementMap.FallbackTransactionCommand))
                        {
                            logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, FallbackTransactionCommand: {statementMap.FallbackTransactionCommand}, dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/FallbackTransactionCommand", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/FallbackTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                            }

                            var transactionCommands = statementMap.FallbackTransactionCommand.Split('|');
                            var fallbackCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                            if (!string.IsNullOrWhiteSpace(fallbackCommandResult))
                            {
                                response.ExceptionText += $", ExecuteDynamicSQLMap.FallbackTransactionCommand Error: {fallbackCommandResult}";

                                if (ModuleConfiguration.IsLogServer == true)
                                {
                                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"QueryDataClient/FallbackTransactionCommand", (string error) =>
                                    {
                                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand");
                                    });
                                }
                                else
                                {
                                    logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                }
                            }
                        }
                    }

                    if (string.IsNullOrWhiteSpace(response.ExceptionText))
                    {
                        if (!string.IsNullOrWhiteSpace(statementMap.AfterTransactionCommand))
                        {
                            var transactionCommands = statementMap.AfterTransactionCommand.Split('|');
                            var afterCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                            if (!string.IsNullOrWhiteSpace(afterCommandResult))
                            {
                                response.ExceptionText = $"ExecuteDynamicSQLMap.AfterTransactionCommand Error: GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, CommandID={statementMap.AfterTransactionCommand}, CommandResult={afterCommandResult}";
                                isCommandError = true;
                                goto TransactionException;
                            }
                        }
                    }
                    else
                    {
                        if (response.ExceptionText.Length > 600)
                        {
                            response.ExceptionText = response.ExceptionText.SubstringSafe(0, 600) + "...";
                        }
                        isCommandError = true;
                        goto TransactionException;
                    }
                }

                if (request.IsTransaction == true)
                {
                    CommitTransactions(databaseTransactionObjects);
                }

                if (additionalData.Rows.Count > 0)
                {
                    mergeDatas.Add(GridJson.ToJsonObject("AdditionalData", additionalData));
                }

                response.ResultMeta = mergeMetaDatas;
                response.ResultJson = mergeDatas;
                response.Acknowledge = AcknowledgeType.Success;

TransactionException:
                if (isCommandError == true)
                {
                    if (request.IsTransaction == true)
                    {
                        RollbackTransactions(databaseTransactionObjects);
                    }

                    if (ModuleConfiguration.IsLogServer == true)
                    {
                        loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMap");
                        });
                    }
                    else
                    {
                        logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMap", request.GlobalID);
                    }
                }
            }
            catch (Exception exception)
            {
                if (request.IsTransaction == true)
                {
                    RollbackTransactions(databaseTransactionObjects);
                }

                response.ExceptionText = exception.ToMessage();
                if (ModuleConfiguration.IsLogServer == true)
                {
                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMap", (string error) =>
                    {
                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMap");
                    });
                }
                else
                {
                    logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMap", request.GlobalID);
                }
            }
            finally
            {
                CloseDatabaseConnections(databaseTransactionObjects);
            }
        }

        private static object? GetScalarValue(DataRow? dataRow)
        {
            if (dataRow == null || dataRow.Table.Columns.Count == 0 || dataRow.IsNull(0))
            {
                return null;
            }

            return dataRow[0];
        }

        public async Task ExecuteDynamicSQLMapToScalar(DynamicRequest request, DynamicResponse response)
        {
            ArgumentNullException.ThrowIfNull(response);

            var isCommandError = false;
            ArgumentNullException.ThrowIfNull(request);
            request.RequestID ??= "NULL";
            var transactionDynamicObjects = new Dictionary<string, TransactionDynamicObjects>();
            var databaseTransactionObjects = new List<DatabaseTransactionObjects>();

            try
            {
                if (request.DynamicObjects == null || request.DynamicObjects.Count == 0)
                {
                    response.ExceptionText = $"거래 요청 정보 확인 필요 request: {JsonConvert.SerializeObject(request)}";
                    return;
                }

                var logQuerys = new List<string>();
                var i = 0;
                foreach (var queryObject in request.DynamicObjects)
                {

                    var statementMap = DatabaseMapper.GetStatementMap(queryObject.QueryID);
                    if (statementMap == null)
                    {
                        response.ExceptionText = $"QueryID - {queryObject.QueryID}에 대한 매핑 정보 필요";
                        return;
                    }

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        if (logQuerys.Contains(queryObject.QueryID) == false)
                        {
                            logQuerys.Add(queryObject.QueryID);
                        }
                    }

                    var connectionInfo = GetConnectionInfomation(queryObject, statementMap.ApplicationID, statementMap.ProjectID, statementMap.DataSourceID);

                    transactionDynamicObjects.Add(string.Concat(queryObject.QueryID, "_", i.ToString()), new TransactionDynamicObjects()
                    {
                        DynamicTransaction = queryObject,
                        Statement = statementMap,
                        ConnectionString = connectionInfo == null ? "" : (connectionInfo.Item2 == DataProviders.SQLite ? connectionInfo.Item1.Replace("\\", "/") : connectionInfo.Item1),
                        DataProvider = connectionInfo == null ? DataProviders.SQLite : connectionInfo.Item2
                    });
                    i++;
                }

                if (logQuerys.Count > 0)
                {
                    if (ModuleConfiguration.IsTransactionLogging == true)
                    {
                        var logData = $"QueryID: {string.Join(", ", logQuerys.ToArray())}";
                        if (ModuleConfiguration.IsLogServer == true)
                        {
                            loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar", (string error) =>
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar", request.GlobalID);
                            });
                        }
                        else
                        {
                            logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar", request.GlobalID);
                        }
                    }
                }

                foreach (var item in transactionDynamicObjects)
                {
                    if (string.IsNullOrWhiteSpace(item.Value.ConnectionString))
                    {
                        response.ExceptionText = $"{item.Key}에 대한 DataSourceID 데이터 원본 확인 필요";
                        return;
                    }
                }

                i = 0;
                var dataRows = new Dictionary<int, DataRow?>();
                var additionalData = new DataTable();
                additionalData.Columns.Add("MessageCode", typeof(string));
                additionalData.Columns.Add("MessageText", typeof(string));
                object? result = null;
                foreach (var transactionDynamicObject in transactionDynamicObjects)
                {
                    var dynamicObject = transactionDynamicObject.Value.DynamicTransaction;
                    if (dynamicObject.Parameters.Count > 0 && dynamicObject.Parameters[0].ParameterName == "DefaultEmpty")
                    {
                        continue;
                    }
                    var statementMap = transactionDynamicObject.Value.Statement;

                    var databaseProvider = transactionDynamicObject.Value.DataProvider;
                    var databaseTransactionObject = CreateDatabaseTransactionFactory(request, databaseTransactionObjects, transactionDynamicObject, statementMap, databaseProvider);
                    var connectionFactory = databaseTransactionObject.ConnectionFactory!;
                    var databaseTransaction = databaseTransactionObject.DatabaseTransaction;

                    dynamic? dynamicParameters = CreateDynamicParameters(databaseProvider, statementMap);

                    if (dynamicObject.Parameters.Count > 0)
                    {
                        if (dynamicObject.BaseFieldMappings != null && dynamicObject.BaseFieldMappings.Count > 0)
                        {
                            var baseSequence = statementMap.Seq - 1;
                            DataRow? dataRow = null;
                            if (dataRows.Count > 0 && statementMap.Seq > 0)
                            {
                                dataRow = dataRows.GetValueOrDefault(baseSequence);
                            }

                            for (var baseFieldIndex = 0; baseFieldIndex < dynamicObject.BaseFieldMappings.Count; baseFieldIndex++)
                            {
                                var baseFieldMapping = dynamicObject.BaseFieldMappings[baseFieldIndex];

                                if (!string.IsNullOrWhiteSpace(baseFieldMapping.BaseSequence))
                                {
                                    var baseSequenceMapping = baseFieldMapping.BaseSequence.ParseInt(0);
                                    if (baseSequence != baseSequenceMapping)
                                    {
                                        baseSequence = baseSequenceMapping;
                                        dataRow = dataRows.GetValueOrDefault(baseSequence);
                                    }
                                }

                                if (dataRow == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - QueryID: '{dynamicObject.QueryID}', Sequence: '{baseSequence}'에 대한 매핑 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                if (dataRow[baseFieldMapping.SourceFieldID] == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - QueryID: '{dynamicObject.QueryID}', Sequence: '{baseSequence}'에 대한 SourceFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == baseFieldMapping.TargetFieldID);

                                if (dynamicParameter == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - {dynamicObject.QueryID}에 대한 TargetFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                dynamicParameter.Value = dataRow[baseFieldMapping.SourceFieldID];
                            }
                        }

                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }
                    else
                    {
                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }

                    var SQLID = "";
                    var executeDataID = dynamicObject.QueryID + "_" + i.ToString();

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        var logData = $"Pretreatment {executeDataID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToScalar", (string error) =>
                        {
                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLToScalar");
                        });
                    }

                    var (SQL, ResultType) = DatabaseMapper.FindPretreatment(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                    if (SQL != null && ResultType != null)
                    {
                        if (SQL.Replace(Environment.NewLine, "").Replace("\t", "").Trim() != "")
                        {
                            SQLID = executeDataID + "_pretreatment";

                            if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                            {
                                var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToScalar", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLToScalar");
                                });
                            }

                            var pretreatmentProfiler = new ConsoleProfiler(request.RequestID, SQLID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);
                            var pretreatmentConnection = new ProfilerDbConnection(connectionFactory.Connection, pretreatmentProfiler);
                            using (var pretreatmentReader = await pretreatmentConnection.ExecuteReaderAsync(SQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                            {
                                try
                                {
                                    using (var ds = DataTableHelper.DataReaderToDataSet(pretreatmentReader))
                                    {
                                        var resultTypes = ResultType.Split(",");
                                        if (resultTypes.Length != (ds == null ? 0 : ds.Tables.Count))
                                        {
                                            response.ExceptionText = $"Pretreatment - 전처리 쿼리 실행 결과와 {ResultType} 설정 확인 필요";
                                            isCommandError = true;
                                            goto TransactionException;
                                        }

                                        if (ds != null)
                                        {
                                            for (var j = 0; j < ds.Tables.Count; j++)
                                            {
                                                var resultType = resultTypes[j].Trim();
                                                var table = ds.Tables[j];
                                                if (table.Columns.Count == 0)
                                                {
                                                    continue;
                                                }

                                                if (resultType == "Row")
                                                {
                                                    var rowItem = table.Rows[0];
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        PretreatmentAddParameter(databaseProvider, statementMap, dynamicParameters, rowItem, item);

                                                        var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                        if (dynamicParameter == null)
                                                        {
                                                            DataProviders? dataProvider = null;
                                                            if (statementMap.NativeDataClient == true)
                                                            {
                                                                dataProvider = databaseProvider;
                                                            }

                                                            dynamicParameter = new DynamicParameter
                                                            {
                                                                ParameterName = item.ColumnName,
                                                                Length = item.MaxLength,
                                                                DbType = GetProviderDbType(item, dataProvider),
                                                                Value = rowItem[item.ColumnName]
                                                            };
                                                            dynamicObject.Parameters.Add(dynamicParameter);
                                                        }
                                                        else
                                                        {
                                                            dynamicParameter.Value = rowItem[item.ColumnName];
                                                        }
                                                    }
                                                }
                                                else if (resultType == "List")
                                                {
                                                    var parameters = new List<object>();
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        var dataView = new DataView(table);
                                                        var dataTable = dataView.ToTable(true, item.ColumnName);
                                                        foreach (DataRow row in dataTable.Rows)
                                                        {
                                                            parameters.Add(row[0]);
                                                        }

                                                        if (parameters.Count > 0)
                                                        {
                                                            dynamicParameters?.Add(item.ColumnName, parameters);

                                                            var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                            if (dynamicParameter == null)
                                                            {
                                                                DataProviders? dataProvider = null;
                                                                if (statementMap.NativeDataClient == true)
                                                                {
                                                                    dataProvider = databaseProvider;
                                                                }

                                                                dynamicParameter = new DynamicParameter
                                                                {
                                                                    ParameterName = item.ColumnName,
                                                                    Length = item.MaxLength,
                                                                    DbType = GetProviderDbType(item, dataProvider),
                                                                    Value = parameters
                                                                };
                                                                dynamicObject.Parameters.Add(dynamicParameter);
                                                            }
                                                            else
                                                            {
                                                                dynamicParameter.Value = parameters;
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }

                                    var logData = $"SQLID: {SQLID}, ExecuteSQL: \n\n{pretreatmentProfiler.ExecuteSQL}";
                                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                                    {
                                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToScalar", (string error) =>
                                        {
                                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLToScalar");
                                        });
                                    }
                                }
                                catch (Exception exception)
                                {
                                    response.ExceptionText = $"SQLID: {SQLID}, ExceptionText: {exception.ToMessage()}, ExecuteSQL: \n\n{pretreatmentProfiler.ExecuteSQL}";
                                    loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLToScalar", (string error) =>
                                    {
                                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLToScalar");
                                    });

                                    isCommandError = true;
                                    goto TransactionException;
                                }
                                finally
                                {
                                    pretreatmentReader?.Close();
                                }
                            }
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(statementMap.BeforeTransactionCommand))
                    {
                        var logData = "";
                        if (ModuleConfiguration.IsTransactionLogging == true)
                        {
                            logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, CommandID={statementMap.BeforeTransactionCommand}, , dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, $"ExecuteDynamicSQLMapToScalar/BeforeTransactionCommand", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "ExecuteDynamicSQLMapToScalar/BeforeTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "ExecuteDynamicSQLMapToScalar/BeforeTransactionCommand", request.GlobalID);
                            }
                        }

                        var transactionCommands = statementMap.BeforeTransactionCommand.Split('|');
                        var beforeCommandResult = await businessApiClient.OnewayTransactionCommandAsync(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                        if (!string.IsNullOrWhiteSpace(beforeCommandResult))
                        {
                            response.ExceptionText = $"ExecuteDynamicSQLMapToScalar.BeforeTransactionCommand Error: {beforeCommandResult}";

                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"ExecuteDynamicSQLMapToScalar/BeforeTransactionCommand", (string error) =>
                                {
                                    logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "ExecuteDynamicSQLMapToScalar/BeforeTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "ExecuteDynamicSQLMapToScalar/BeforeTransactionCommand", request.GlobalID);
                            }

                            isCommandError = true;
                            goto TransactionException;
                        }
                    }

                    SQLID = executeDataID + "_statement";
                    var profiler = new ConsoleProfiler(request.RequestID, executeDataID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);

                    try
                    {
                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar");
                            });
                        }

                        var parseSQL = DatabaseMapper.Find(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                        if (IsEmptySql(parseSQL))
                        {
                            if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                            {
                                var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToScalar", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", empty SQL passing" + logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar");
                                });
                            }

                            continue;
                        }

                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar");
                            });
                        }

                        var connection = new ProfilerDbConnection(connectionFactory.Connection, profiler);
                        using (var mainReader = connection.ExecuteReader(parseSQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                        {
                            try
                            {
                                if (dynamicObject.IgnoreResult == true)
                                {
                                    using var dataTable = DataTableHelper.DataReaderToSingleRowTable(mainReader);
                                    if (dataTable == null)
                                    {
                                        continue;
                                    }

                                    if (dataTable.Rows.Count > 0)
                                    {
                                        dataRows[statementMap.Seq] = dataTable.Rows[^1];
                                    }
                                    else
                                    {
                                        dataRows[statementMap.Seq] = null;
                                    }
                                }
                                else
                                {
                                    using var ds = DataTableHelper.DataReaderToDataSet(mainReader);
                                    if (ds != null && ds.Tables.Count > 0)
                                    {
                                        for (var j = 0; j < ds.Tables.Count; j++)
                                        {
                                            i++;
                                        }

                                        var table = ds.Tables[ds.Tables.Count - 1];
                                        if (table.Rows.Count > 0)
                                        {
                                            dataRows[statementMap.Seq] = table.Rows[^1];
                                        }
                                        else
                                        {
                                            dataRows[statementMap.Seq] = null;
                                        }
                                    }
                                    else
                                    {
                                        dataRows[statementMap.Seq] = null;
                                    }

                                    result = GetScalarValue(dataRows[statementMap.Seq]);
                                }

                                if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                                {
                                    var logData = $"SQLID: {SQLID}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                                    loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar", (string error) =>
                                    {
                                        logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar");
                                    });
                                }
                            }
                            catch (Exception exception)
                            {
                                response.ExceptionText = exception.ToMessage();
                                var logData = $"SQLID: {SQLID}, ExceptionText: {response.ExceptionText}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar", (string error) =>
                                {
                                    logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar");
                                });

                                if (!string.IsNullOrWhiteSpace(statementMap.FallbackTransactionCommand))
                                {
                                    logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, FallbackTransactionCommand: {statementMap.FallbackTransactionCommand}, dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                                    if (ModuleConfiguration.IsLogServer == true)
                                    {
                                        loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/FallbackTransactionCommand", (string error) =>
                                        {
                                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/FallbackTransactionCommand");
                                        });
                                    }
                                    else
                                    {
                                        logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                    }

                                    var transactionCommands = statementMap.FallbackTransactionCommand.Split('|');
                                    var fallbackCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                                    if (!string.IsNullOrWhiteSpace(fallbackCommandResult))
                                    {
                                        response.ExceptionText += $", ExecuteDynamicSQLMapToScalar.FallbackTransactionCommand Error: {fallbackCommandResult}";

                                        if (ModuleConfiguration.IsLogServer == true)
                                        {
                                            loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"QueryDataClient/FallbackTransactionCommand", (string error) =>
                                            {
                                                logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand");
                                            });
                                        }
                                        else
                                        {
                                            logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                mainReader?.Close();
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        response.ExceptionText = exception.ToMessage();
                        var logData = $"SQLID: {SQLID}, ExceptionText: {response.ExceptionText}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToScalar");
                        });

                        if (!string.IsNullOrWhiteSpace(statementMap.FallbackTransactionCommand))
                        {
                            logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, FallbackTransactionCommand: {statementMap.FallbackTransactionCommand}, dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/FallbackTransactionCommand", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/FallbackTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                            }

                            var transactionCommands = statementMap.FallbackTransactionCommand.Split('|');
                            var fallbackCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                            if (!string.IsNullOrWhiteSpace(fallbackCommandResult))
                            {
                                response.ExceptionText += $", ExecuteDynamicSQLMapToScalar.FallbackTransactionCommand Error: {fallbackCommandResult}";

                                if (ModuleConfiguration.IsLogServer == true)
                                {
                                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"QueryDataClient/FallbackTransactionCommand", (string error) =>
                                    {
                                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand");
                                    });
                                }
                                else
                                {
                                    logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                }
                            }
                        }
                    }

                    if (string.IsNullOrWhiteSpace(response.ExceptionText))
                    {
                        if (!string.IsNullOrWhiteSpace(statementMap.AfterTransactionCommand))
                        {
                            var transactionCommands = statementMap.AfterTransactionCommand.Split('|');
                            var afterCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                            if (!string.IsNullOrWhiteSpace(afterCommandResult))
                            {
                                response.ExceptionText = $"ExecuteDynamicSQLMapToScalar.AfterTransactionCommand Error: GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, CommandID={statementMap.AfterTransactionCommand}, CommandResult={afterCommandResult}";
                                isCommandError = true;
                                goto TransactionException;
                            }
                        }
                    }
                    else
                    {
                        if (response.ExceptionText.Length > 600)
                        {
                            response.ExceptionText = response.ExceptionText.SubstringSafe(0, 600) + "...";
                        }
                        isCommandError = true;
                        goto TransactionException;
                    }
                }

                if (request.IsTransaction == true)
                {
                    CommitTransactions(databaseTransactionObjects);
                }

                response.ResultObject = result;
                response.Acknowledge = AcknowledgeType.Success;

TransactionException:
                if (isCommandError == true)
                {
                    if (request.IsTransaction == true)
                    {
                        RollbackTransactions(databaseTransactionObjects);
                    }

                    if (ModuleConfiguration.IsLogServer == true)
                    {
                        loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapScalar", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapScalar");
                        });
                    }
                    else
                    {
                        logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapScalar", request.GlobalID);
                    }
                }
            }
            catch (Exception exception)
            {
                if (request.IsTransaction == true)
                {
                    RollbackTransactions(databaseTransactionObjects);
                }

                response.ExceptionText = exception.ToMessage();

                if (ModuleConfiguration.IsLogServer == true)
                {
                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapScalar", (string error) =>
                    {
                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapScalar");
                    });
                }
                else
                {
                    logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapScalar", request.GlobalID);
                }
            }
            finally
            {
                CloseDatabaseConnections(databaseTransactionObjects);
            }
        }

        public async Task ExecuteDynamicSQLMapToNonQuery(DynamicRequest request, DynamicResponse response)
        {
            ArgumentNullException.ThrowIfNull(response);

            var isCommandError = false;
            ArgumentNullException.ThrowIfNull(request);
            request.RequestID ??= "NULL";
            var transactionDynamicObjects = new Dictionary<string, TransactionDynamicObjects>();
            var databaseTransactionObjects = new List<DatabaseTransactionObjects>();

            try
            {
                if (request.DynamicObjects == null || request.DynamicObjects.Count == 0)
                {
                    response.ExceptionText = $"거래 요청 정보 확인 필요 request: {JsonConvert.SerializeObject(request)}";
                    return;
                }

                var logQuerys = new List<string>();
                var i = 0;
                foreach (var queryObject in request.DynamicObjects)
                {

                    var statementMap = DatabaseMapper.GetStatementMap(queryObject.QueryID);
                    if (statementMap == null)
                    {
                        response.ExceptionText = $"QueryID - {queryObject.QueryID}에 대한 매핑 정보 필요";
                        return;
                    }

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        if (logQuerys.Contains(queryObject.QueryID) == false)
                        {
                            logQuerys.Add(queryObject.QueryID);
                        }
                    }

                    var connectionInfo = GetConnectionInfomation(queryObject, statementMap.ApplicationID, statementMap.ProjectID, statementMap.DataSourceID);

                    transactionDynamicObjects.Add(string.Concat(queryObject.QueryID, "_", i.ToString()), new TransactionDynamicObjects()
                    {
                        DynamicTransaction = queryObject,
                        Statement = statementMap,
                        ConnectionString = connectionInfo == null ? "" : (connectionInfo.Item2 == DataProviders.SQLite ? connectionInfo.Item1.Replace("\\", "/") : connectionInfo.Item1),
                        DataProvider = connectionInfo == null ? DataProviders.SQLite : connectionInfo.Item2
                    });

                    i++;
                }

                if (logQuerys.Count > 0)
                {
                    if (ModuleConfiguration.IsTransactionLogging == true)
                    {
                        var logData = $"QueryID: {string.Join(", ", logQuerys.ToArray())}";
                        if (ModuleConfiguration.IsLogServer == true)
                        {
                            loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", (string error) =>
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", request.GlobalID);
                            });
                        }
                        else
                        {
                            logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", request.GlobalID);
                        }
                    }
                }

                foreach (var item in transactionDynamicObjects)
                {
                    if (string.IsNullOrWhiteSpace(item.Value.ConnectionString))
                    {
                        response.ExceptionText = $"{item.Key}에 대한 DataSourceID 데이터 원본 확인 필요";
                        return;
                    }
                }

                i = 0;
                var dataRows = new Dictionary<int, DataRow?>();
                var additionalData = new DataTable();
                additionalData.Columns.Add("MessageCode", typeof(string));
                additionalData.Columns.Add("MessageText", typeof(string));
                var result = 0;
                foreach (var transactionDynamicObject in transactionDynamicObjects)
                {
                    var dynamicObject = transactionDynamicObject.Value.DynamicTransaction;
                    if (dynamicObject.Parameters.Count > 0 && dynamicObject.Parameters[0].ParameterName == "DefaultEmpty")
                    {
                        continue;
                    }
                    var statementMap = transactionDynamicObject.Value.Statement;

                    var databaseProvider = transactionDynamicObject.Value.DataProvider;
                    var databaseTransactionObject = CreateDatabaseTransactionFactory(request, databaseTransactionObjects, transactionDynamicObject, statementMap, databaseProvider);
                    var connectionFactory = databaseTransactionObject.ConnectionFactory!;
                    var databaseTransaction = databaseTransactionObject.DatabaseTransaction;

                    dynamic? dynamicParameters = CreateDynamicParameters(databaseProvider, statementMap);
                    if (dynamicObject.Parameters.Count > 0)
                    {
                        if (dynamicObject.BaseFieldMappings != null && dynamicObject.BaseFieldMappings.Count > 0)
                        {
                            var baseSequence = statementMap.Seq - 1;
                            DataRow? dataRow = null;
                            if (dataRows.Count > 0 && statementMap.Seq > 0)
                            {
                                dataRow = dataRows.GetValueOrDefault(baseSequence);
                            }

                            for (var baseFieldIndex = 0; baseFieldIndex < dynamicObject.BaseFieldMappings.Count; baseFieldIndex++)
                            {
                                var baseFieldMapping = dynamicObject.BaseFieldMappings[baseFieldIndex];

                                if (!string.IsNullOrWhiteSpace(baseFieldMapping.BaseSequence))
                                {
                                    var baseSequenceMapping = baseFieldMapping.BaseSequence.ParseInt(0);
                                    if (baseSequence != baseSequenceMapping)
                                    {
                                        baseSequence = baseSequenceMapping;
                                        dataRow = dataRows.GetValueOrDefault(baseSequence);
                                    }
                                }

                                if (dataRow == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - QueryID: '{dynamicObject.QueryID}', Sequence: '{baseSequence}'에 대한 매핑 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                if (dataRow[baseFieldMapping.SourceFieldID] == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - QueryID: '{dynamicObject.QueryID}', Sequence: '{baseSequence}'에 대한 SourceFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == baseFieldMapping.TargetFieldID);

                                if (dynamicParameter == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - {dynamicObject.QueryID}에 대한 TargetFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                dynamicParameter.Value = dataRow[baseFieldMapping.SourceFieldID];
                            }
                        }

                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }
                    else
                    {
                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }

                    var SQLID = "";
                    var executeDataID = dynamicObject.QueryID + "_" + i.ToString();

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        var logData = $"Pretreatment {executeDataID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToNonQuery", (string error) =>
                        {
                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLToNonQuery");
                        });
                    }

                    var (SQL, ResultType) = DatabaseMapper.FindPretreatment(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                    if (SQL != null && ResultType != null)
                    {
                        if (SQL.Replace(Environment.NewLine, "").Replace("\t", "").Trim() != "")
                        {
                            SQLID = executeDataID + "_pretreatment";

                            if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                            {
                                var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToNonQuery", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLToNonQuery");
                                });
                            }

                            var pretreatmentProfiler = new ConsoleProfiler(request.RequestID, SQLID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);
                            var pretreatmentConnection = new ProfilerDbConnection(connectionFactory.Connection, pretreatmentProfiler);
                            using (var pretreatmentReader = await pretreatmentConnection.ExecuteReaderAsync(SQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                            {
                                try
                                {
                                    using (var ds = DataTableHelper.DataReaderToDataSet(pretreatmentReader))
                                    {
                                        var resultTypes = ResultType.Split(",");
                                        if (resultTypes.Length != (ds == null ? 0 : ds.Tables.Count))
                                        {
                                            response.ExceptionText = $"Pretreatment - 전처리 쿼리 실행 결과와 {ResultType} 설정 확인 필요";
                                            isCommandError = true;
                                            goto TransactionException;
                                        }

                                        if (ds != null)
                                        {
                                            for (var j = 0; j < ds.Tables.Count; j++)
                                            {
                                                var resultType = resultTypes[j].Trim();
                                                var table = ds.Tables[j];
                                                if (table.Columns.Count == 0)
                                                {
                                                    continue;
                                                }

                                                if (resultType == "Row")
                                                {
                                                    var rowItem = table.Rows[0];
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        PretreatmentAddParameter(databaseProvider, statementMap, dynamicParameters, rowItem, item);

                                                        var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                        if (dynamicParameter == null)
                                                        {
                                                            DataProviders? dataProvider = null;
                                                            if (statementMap.NativeDataClient == true)
                                                            {
                                                                dataProvider = databaseProvider;
                                                            }

                                                            dynamicParameter = new DynamicParameter
                                                            {
                                                                ParameterName = item.ColumnName,
                                                                Length = item.MaxLength,
                                                                DbType = GetProviderDbType(item, dataProvider),
                                                                Value = rowItem[item.ColumnName]
                                                            };
                                                            dynamicObject.Parameters.Add(dynamicParameter);
                                                        }
                                                        else
                                                        {
                                                            dynamicParameter.Value = rowItem[item.ColumnName];
                                                        }
                                                    }
                                                }
                                                else if (resultType == "List")
                                                {
                                                    var parameters = new List<object>();
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        var dataView = new DataView(table);
                                                        var dataTable = dataView.ToTable(true, item.ColumnName);
                                                        foreach (DataRow row in dataTable.Rows)
                                                        {
                                                            parameters.Add(row[0]);
                                                        }

                                                        if (parameters.Count > 0)
                                                        {
                                                            dynamicParameters?.Add(item.ColumnName, parameters);

                                                            var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                            if (dynamicParameter == null)
                                                            {
                                                                DataProviders? dataProvider = null;
                                                                if (statementMap.NativeDataClient == true)
                                                                {
                                                                    dataProvider = databaseProvider;
                                                                }

                                                                dynamicParameter = new DynamicParameter
                                                                {
                                                                    ParameterName = item.ColumnName,
                                                                    Length = item.MaxLength,
                                                                    DbType = GetProviderDbType(item, dataProvider),
                                                                    Value = parameters
                                                                };
                                                                dynamicObject.Parameters.Add(dynamicParameter);
                                                            }
                                                            else
                                                            {
                                                                dynamicParameter.Value = parameters;
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }

                                    var logData = $"SQLID: {SQLID}, ExecuteSQL: \n\n{pretreatmentProfiler.ExecuteSQL}";
                                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                                    {
                                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToNonQuery", (string error) =>
                                        {
                                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLToNonQuery");
                                        });
                                    }
                                }
                                catch (Exception exception)
                                {
                                    response.ExceptionText = $"SQLID: {SQLID}, ExceptionText: {exception.ToMessage()}, ExecuteSQL: \n\n{pretreatmentProfiler.ExecuteSQL}";
                                    loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLToNonQuery", (string error) =>
                                    {
                                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLToNonQuery");
                                    });

                                    isCommandError = true;
                                    goto TransactionException;
                                }
                                finally
                                {
                                    pretreatmentReader?.Close();
                                }
                            }
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(statementMap.BeforeTransactionCommand))
                    {
                        var logData = "";
                        if (ModuleConfiguration.IsTransactionLogging == true)
                        {
                            logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, CommandID={statementMap.BeforeTransactionCommand}, , dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, $"ExecuteDynamicSQLMapToNonQuery/BeforeTransactionCommand", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "ExecuteDynamicSQLMapToNonQuery/BeforeTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "ExecuteDynamicSQLMapToNonQuery/BeforeTransactionCommand", request.GlobalID);
                            }
                        }

                        var transactionCommands = statementMap.BeforeTransactionCommand.Split('|');
                        var beforeCommandResult = await businessApiClient.OnewayTransactionCommandAsync(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                        if (!string.IsNullOrWhiteSpace(beforeCommandResult))
                        {
                            response.ExceptionText = $"ExecuteDynamicSQLMapToNonQuery.BeforeTransactionCommand Error: {beforeCommandResult}";

                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"ExecuteDynamicSQLMapToNonQuery/BeforeTransactionCommand", (string error) =>
                                {
                                    logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "ExecuteDynamicSQLMapToNonQuery/BeforeTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "ExecuteDynamicSQLMapToNonQuery/BeforeTransactionCommand", request.GlobalID);
                            }

                            isCommandError = true;
                            goto TransactionException;
                        }
                    }

                    SQLID = executeDataID + "_statement";
                    var profiler = new ConsoleProfiler(request.RequestID, executeDataID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);

                    try
                    {
                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery");
                            });
                        }

                        var parseSQL = DatabaseMapper.Find(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                        if (IsEmptySql(parseSQL))
                        {
                            if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                            {
                                var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToNonQuery", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", empty SQL passing" + logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery");
                                });
                            }

                            continue;
                        }

                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery");
                            });
                        }

                        var connection = new ProfilerDbConnection(connectionFactory.Connection, profiler);
                        using (var mainReader = connection.ExecuteReader(parseSQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                        {
                            try
                            {
                                if (dynamicObject.IgnoreResult == true)
                                {
                                    using var dataTable = DataTableHelper.DataReaderToSingleRowTable(mainReader, beforeRead: () => result += mainReader.RecordsAffected);
                                    if (dataTable == null)
                                    {
                                        continue;
                                    }

                                    if (dataTable.Rows.Count > 0)
                                    {
                                        dataRows[statementMap.Seq] = dataTable.Rows[^1];
                                    }
                                    else
                                    {
                                        dataRows[statementMap.Seq] = null;
                                    }
                                }
                                else
                                {
                                    using (var ds = DataTableHelper.DataReaderToDataSet(mainReader))
                                    {
                                        if (ds != null && ds.Tables.Count > 0)
                                        {
                                            for (var j = 0; j < ds.Tables.Count; j++)
                                            {
                                                i++;
                                            }

                                            var table = ds.Tables[ds.Tables.Count - 1];
                                            if (table.Rows.Count > 0)
                                            {
                                                dataRows[statementMap.Seq] = table.Rows[^1];
                                            }
                                            else
                                            {
                                                dataRows[statementMap.Seq] = null;
                                            }
                                        }
                                        else
                                        {
                                            dataRows[statementMap.Seq] = null;
                                        }
                                    }

                                    result += mainReader.RecordsAffected;
                                }

                                if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                                {
                                    var logData = $"SQLID: {SQLID}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                                    loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", (string error) =>
                                    {
                                        logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery");
                                    });
                                }
                            }
                            catch (Exception exception)
                            {
                                response.ExceptionText = exception.ToMessage();
                                var logData = $"SQLID: {SQLID}, ExceptionText: {response.ExceptionText}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", (string error) =>
                                {
                                    logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery");
                                });

                                if (!string.IsNullOrWhiteSpace(statementMap.FallbackTransactionCommand))
                                {
                                    logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, FallbackTransactionCommand: {statementMap.FallbackTransactionCommand}, dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                                    if (ModuleConfiguration.IsLogServer == true)
                                    {
                                        loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/FallbackTransactionCommand", (string error) =>
                                        {
                                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/FallbackTransactionCommand");
                                        });
                                    }
                                    else
                                    {
                                        logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                    }

                                    var transactionCommands = statementMap.FallbackTransactionCommand.Split('|');
                                    var fallbackCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                                    if (!string.IsNullOrWhiteSpace(fallbackCommandResult))
                                    {
                                        response.ExceptionText += $", ExecuteDynamicSQLMapToNonQuery.FallbackTransactionCommand Error: {fallbackCommandResult}";

                                        if (ModuleConfiguration.IsLogServer == true)
                                        {
                                            loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"QueryDataClient/FallbackTransactionCommand", (string error) =>
                                            {
                                                logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand");
                                            });
                                        }
                                        else
                                        {
                                            logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                mainReader?.Close();
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        response.ExceptionText = exception.ToMessage();
                        var logData = $"SQLID: {SQLID}, ExceptionText: {response.ExceptionText}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery");
                        });

                        if (!string.IsNullOrWhiteSpace(statementMap.FallbackTransactionCommand))
                        {
                            logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, FallbackTransactionCommand: {statementMap.FallbackTransactionCommand}, dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/FallbackTransactionCommand", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/FallbackTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                            }

                            var transactionCommands = statementMap.FallbackTransactionCommand.Split('|');
                            var fallbackCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                            if (!string.IsNullOrWhiteSpace(fallbackCommandResult))
                            {
                                response.ExceptionText += $", ExecuteDynamicSQLMapToNonQuery.FallbackTransactionCommand Error: {fallbackCommandResult}";

                                if (ModuleConfiguration.IsLogServer == true)
                                {
                                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"QueryDataClient/FallbackTransactionCommand", (string error) =>
                                    {
                                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand");
                                    });
                                }
                                else
                                {
                                    logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                }
                            }
                        }
                    }

                    if (string.IsNullOrWhiteSpace(response.ExceptionText))
                    {
                        if (!string.IsNullOrWhiteSpace(statementMap.AfterTransactionCommand))
                        {
                            var transactionCommands = statementMap.AfterTransactionCommand.Split('|');
                            var afterCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                            if (!string.IsNullOrWhiteSpace(afterCommandResult))
                            {
                                response.ExceptionText = $"ExecuteDynamicSQLMapToNonQuery.AfterTransactionCommand Error: GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, CommandID={statementMap.AfterTransactionCommand}, CommandResult={afterCommandResult}";
                                isCommandError = true;
                                goto TransactionException;
                            }
                        }
                    }
                    else
                    {
                        if (response.ExceptionText.Length > 600)
                        {
                            response.ExceptionText = response.ExceptionText.SubstringSafe(0, 600) + "...";
                        }
                        isCommandError = true;
                        goto TransactionException;
                    }
                }

                if (request.IsTransaction == true)
                {
                    CommitTransactions(databaseTransactionObjects);
                }

                response.ResultInteger = result;
                response.Acknowledge = AcknowledgeType.Success;

TransactionException:
                if (isCommandError == true)
                {
                    if (request.IsTransaction == true)
                    {
                        RollbackTransactions(databaseTransactionObjects);
                    }

                    if (ModuleConfiguration.IsLogServer == true)
                    {
                        loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery");
                        });
                    }
                    else
                    {
                        logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", request.GlobalID);
                    }
                }
            }
            catch (Exception exception)
            {
                if (request.IsTransaction == true)
                {
                    RollbackTransactions(databaseTransactionObjects);
                }

                response.ExceptionText = exception.ToMessage();
                if (ModuleConfiguration.IsLogServer == true)
                {
                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", (string error) =>
                    {
                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery");
                    });
                }
                else
                {
                    logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToNonQuery", request.GlobalID);
                }
            }
            finally
            {
                CloseDatabaseConnections(databaseTransactionObjects);
            }
        }

        public async Task ExecuteDynamicSQLMapToXml(DynamicRequest request, DynamicResponse response)
        {
            ArgumentNullException.ThrowIfNull(response);

            var isCommandError = false;
            ArgumentNullException.ThrowIfNull(request);
            request.RequestID ??= "NULL";
            var transactionDynamicObjects = new Dictionary<string, TransactionDynamicObjects>();
            var databaseTransactionObjects = new List<DatabaseTransactionObjects>();

            try
            {
                if (request.DynamicObjects == null || request.DynamicObjects.Count == 0)
                {
                    response.ExceptionText = $"거래 요청 정보 확인 필요 request: {JsonConvert.SerializeObject(request)}";
                    return;
                }

                var logQuerys = new List<string>();
                var i = 0;
                foreach (var queryObject in request.DynamicObjects)
                {

                    var statementMap = DatabaseMapper.GetStatementMap(queryObject.QueryID);
                    if (statementMap == null)
                    {
                        response.ExceptionText = $"QueryID - {queryObject.QueryID}에 대한 매핑 정보 필요";
                        return;
                    }

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        if (logQuerys.Contains(queryObject.QueryID) == false)
                        {
                            logQuerys.Add(queryObject.QueryID);
                        }
                    }

                    var connectionInfo = GetConnectionInfomation(queryObject, statementMap.ApplicationID, statementMap.ProjectID, statementMap.DataSourceID);

                    transactionDynamicObjects.Add(string.Concat(queryObject.QueryID, "_", i.ToString()), new TransactionDynamicObjects()
                    {
                        DynamicTransaction = queryObject,
                        Statement = statementMap,
                        ConnectionString = connectionInfo == null ? "" : (connectionInfo.Item2 == DataProviders.SQLite ? connectionInfo.Item1.Replace("\\", "/") : connectionInfo.Item1),
                        DataProvider = connectionInfo == null ? DataProviders.SQLite : connectionInfo.Item2
                    });

                    i++;
                }

                if (logQuerys.Count > 0)
                {
                    if (ModuleConfiguration.IsTransactionLogging == true)
                    {
                        var logData = $"QueryID: {string.Join(", ", logQuerys.ToArray())}";
                        if (ModuleConfiguration.IsLogServer == true)
                        {
                            loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteDynamicSQLMapToXml", (string error) =>
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToXml", request.GlobalID);
                            });
                        }
                        else
                        {
                            logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteDynamicSQLMapToXml", request.GlobalID);
                        }
                    }
                }

                foreach (var item in transactionDynamicObjects)
                {
                    if (string.IsNullOrWhiteSpace(item.Value.ConnectionString))
                    {
                        response.ExceptionText = $"{item.Key}에 대한 DataSourceID 데이터 원본 확인 필요";
                        return;
                    }
                }

                i = 0;
                var results = new List<DataTable>();
                var dataRows = new Dictionary<int, DataRow?>();
                foreach (var transactionDynamicObject in transactionDynamicObjects)
                {
                    var dynamicObject = transactionDynamicObject.Value.DynamicTransaction;
                    if (dynamicObject.Parameters.Count > 0 && dynamicObject.Parameters[0].ParameterName == "DefaultEmpty")
                    {
                        continue;
                    }
                    var statementMap = transactionDynamicObject.Value.Statement;

                    var databaseProvider = transactionDynamicObject.Value.DataProvider;
                    var databaseTransactionObject = CreateDatabaseTransactionFactory(request, databaseTransactionObjects, transactionDynamicObject, statementMap, databaseProvider);
                    var connectionFactory = databaseTransactionObject.ConnectionFactory!;
                    var databaseTransaction = databaseTransactionObject.DatabaseTransaction;

                    dynamic? dynamicParameters = CreateDynamicParameters(databaseProvider, statementMap);
                    if (dynamicObject.Parameters.Count > 0)
                    {
                        if (dynamicObject.BaseFieldMappings != null && dynamicObject.BaseFieldMappings.Count > 0)
                        {
                            var baseSequence = statementMap.Seq - 1;
                            DataRow? dataRow = null;
                            if (dataRows.Count > 0 && statementMap.Seq > 0)
                            {
                                dataRow = dataRows.GetValueOrDefault(baseSequence);
                            }

                            for (var baseFieldIndex = 0; baseFieldIndex < dynamicObject.BaseFieldMappings.Count; baseFieldIndex++)
                            {
                                var baseFieldMapping = dynamicObject.BaseFieldMappings[baseFieldIndex];

                                if (!string.IsNullOrWhiteSpace(baseFieldMapping.BaseSequence))
                                {
                                    var baseSequenceMapping = baseFieldMapping.BaseSequence.ParseInt(0);
                                    if (baseSequence != baseSequenceMapping)
                                    {
                                        baseSequence = baseSequenceMapping;
                                        dataRow = dataRows.GetValueOrDefault(baseSequence);
                                    }
                                }

                                if (dataRow == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - QueryID: '{dynamicObject.QueryID}', Sequence: '{baseSequence}'에 대한 매핑 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                if (dataRow[baseFieldMapping.SourceFieldID] == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - QueryID: '{dynamicObject.QueryID}', Sequence: '{baseSequence}'에 대한 SourceFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == baseFieldMapping.TargetFieldID);

                                if (dynamicParameter == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - {dynamicObject.QueryID}에 대한 TargetFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                dynamicParameter.Value = dataRow[baseFieldMapping.SourceFieldID];
                            }
                        }

                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }
                    else
                    {
                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }

                    var SQLID = "";
                    var executeDataID = dynamicObject.QueryID + "_" + i.ToString();
                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        var logData = $"Pretreatment {executeDataID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToXml", (string error) =>
                        {
                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLToXml");
                        });
                    }

                    var (SQL, ResultType) = DatabaseMapper.FindPretreatment(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                    if (SQL != null && ResultType != null)
                    {
                        if (SQL.Replace(Environment.NewLine, "").Replace("\t", "").Trim() != "")
                        {
                            SQLID = executeDataID + "_pretreatment";

                            if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                            {
                                var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToXml", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLToXml");
                                });
                            }

                            var pretreatmentProfiler = new ConsoleProfiler(request.RequestID, SQLID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);
                            var pretreatmentConnection = new ProfilerDbConnection(connectionFactory.Connection, pretreatmentProfiler);
                            using (var pretreatmentReader = await pretreatmentConnection.ExecuteReaderAsync(SQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                            {
                                try
                                {
                                    using (var ds = DataTableHelper.DataReaderToDataSet(pretreatmentReader))
                                    {
                                        var resultTypes = ResultType.Split(",");
                                        if (resultTypes.Length != (ds == null ? 0 : ds.Tables.Count))
                                        {
                                            response.ExceptionText = $"Pretreatment - 전처리 쿼리 실행 결과와 {ResultType} 설정 확인 필요";
                                            isCommandError = true;
                                            goto TransactionException;
                                        }

                                        if (ds != null)
                                        {
                                            for (var j = 0; j < ds.Tables.Count; j++)
                                            {
                                                var resultType = resultTypes[j].Trim();
                                                var table = ds.Tables[j];
                                                if (table.Columns.Count == 0)
                                                {
                                                    continue;
                                                }

                                                if (resultType == "Row")
                                                {
                                                    var rowItem = table.Rows[0];
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        PretreatmentAddParameter(databaseProvider, statementMap, dynamicParameters, rowItem, item);

                                                        var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                        if (dynamicParameter == null)
                                                        {
                                                            DataProviders? dataProvider = null;
                                                            if (statementMap.NativeDataClient == true)
                                                            {
                                                                dataProvider = databaseProvider;
                                                            }

                                                            dynamicParameter = new DynamicParameter
                                                            {
                                                                ParameterName = item.ColumnName,
                                                                Length = item.MaxLength,
                                                                DbType = GetProviderDbType(item, dataProvider),
                                                                Value = rowItem[item.ColumnName]
                                                            };
                                                            dynamicObject.Parameters.Add(dynamicParameter);
                                                        }
                                                        else
                                                        {
                                                            dynamicParameter.Value = rowItem[item.ColumnName];
                                                        }
                                                    }
                                                }
                                                else if (resultType == "List")
                                                {
                                                    var parameters = new List<object>();
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        var dataView = new DataView(table);
                                                        var dataTable = dataView.ToTable(true, item.ColumnName);
                                                        foreach (DataRow row in dataTable.Rows)
                                                        {
                                                            parameters.Add(row[0]);
                                                        }

                                                        if (parameters.Count > 0)
                                                        {
                                                            dynamicParameters?.Add(item.ColumnName, parameters);

                                                            var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                            if (dynamicParameter == null)
                                                            {
                                                                DataProviders? dataProvider = null;
                                                                if (statementMap.NativeDataClient == true)
                                                                {
                                                                    dataProvider = databaseProvider;
                                                                }

                                                                dynamicParameter = new DynamicParameter
                                                                {
                                                                    ParameterName = item.ColumnName,
                                                                    Length = item.MaxLength,
                                                                    DbType = GetProviderDbType(item, dataProvider),
                                                                    Value = parameters
                                                                };
                                                                dynamicObject.Parameters.Add(dynamicParameter);
                                                            }
                                                            else
                                                            {
                                                                dynamicParameter.Value = parameters;
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }

                                    var logData = $"SQLID: {SQLID}, ExecuteSQL: \n\n{pretreatmentProfiler.ExecuteSQL}";
                                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                                    {
                                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToXml", (string error) =>
                                        {
                                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLToXml");
                                        });
                                    }
                                }
                                catch (Exception exception)
                                {
                                    response.ExceptionText = $"SQLID: {SQLID}, ExceptionText: {exception.ToMessage()}, ExecuteSQL: \n\n{pretreatmentProfiler.ExecuteSQL}";
                                    loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLToXml", (string error) =>
                                    {
                                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLToXml");
                                    });

                                    isCommandError = true;
                                    goto TransactionException;
                                }
                                finally
                                {
                                    pretreatmentReader?.Close();
                                }
                            }
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(statementMap.BeforeTransactionCommand))
                    {
                        var logData = "";
                        if (ModuleConfiguration.IsTransactionLogging == true)
                        {
                            logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, CommandID={statementMap.BeforeTransactionCommand}, , dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, $"ExecuteDynamicSQLMapToXml/BeforeTransactionCommand", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "ExecuteDynamicSQLMapToXml/BeforeTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "ExecuteDynamicSQLMapToXml/BeforeTransactionCommand", request.GlobalID);
                            }
                        }

                        var transactionCommands = statementMap.BeforeTransactionCommand.Split('|');
                        var beforeCommandResult = await businessApiClient.OnewayTransactionCommandAsync(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                        if (!string.IsNullOrWhiteSpace(beforeCommandResult))
                        {
                            response.ExceptionText = $"ExecuteDynamicSQLMapToXml.BeforeTransactionCommand Error: {beforeCommandResult}";

                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"ExecuteDynamicSQLMapToXml/BeforeTransactionCommand", (string error) =>
                                {
                                    logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "ExecuteDynamicSQLMapToXml/BeforeTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "ExecuteDynamicSQLMapToXml/BeforeTransactionCommand", request.GlobalID);
                            }

                            isCommandError = true;
                            goto TransactionException;
                        }
                    }

                    SQLID = executeDataID + "_statement";
                    var profiler = new ConsoleProfiler(request.RequestID, executeDataID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);

                    try
                    {
                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToXml", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToXml");
                            });
                        }

                        var parseSQL = DatabaseMapper.Find(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                        if (IsEmptySql(parseSQL))
                        {
                            if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                            {
                                var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLToXml", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", empty SQL passing" + logData, "QueryDataClient/ExecuteDynamicSQLMapToXml");
                                });
                            }

                            continue;
                        }

                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToXml", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToXml");
                            });
                        }

                        var connection = new ProfilerDbConnection(connectionFactory.Connection, profiler);
                        using (var mainReader = connection.ExecuteReader(parseSQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                        {
                            try
                            {
                                if (dynamicObject.IgnoreResult == true)
                                {
                                    using var dataTable = DataTableHelper.DataReaderToSingleRowTable(mainReader);
                                    if (dataTable == null)
                                    {
                                        continue;
                                    }

                                    if (dataTable.Rows.Count > 0)
                                    {
                                        dataRows[statementMap.Seq] = dataTable.Rows[^1];
                                    }
                                    else
                                    {
                                        dataRows[statementMap.Seq] = null;
                                    }
                                }
                                else
                                {
                                    using var ds = DataTableHelper.DataReaderToDataSet(mainReader, "Table" + statementMap.Seq.ToString(), 1);
                                    if (ds != null)
                                    {
                                        for (var j = 0; j < ds.Tables.Count; j++)
                                        {
                                            var table = ds.Tables[j];
                                            if (table.Columns.Count == 0)
                                            {
                                                continue;
                                            }

                                            if (dynamicObject.BaseFieldRelations != null && dynamicObject.BaseFieldRelations.Count > 0)
                                            {
                                                var baseFieldRelation = dynamicObject.BaseFieldRelations[j];
                                                if (baseFieldRelation != null && baseFieldRelation.BaseSequence >= 0 && ((ds.Tables.Count - 1) >= baseFieldRelation.BaseSequence))
                                                {
                                                    var baseTable = ds.Tables[baseFieldRelation.BaseSequence];
                                                    if (baseTable != null)
                                                    {
                                                        var baseColumnID = string.IsNullOrWhiteSpace(baseFieldRelation.RelationFieldID) ? "_Children" : baseFieldRelation.RelationFieldID;
                                                        if (baseTable.Columns.Contains(baseColumnID) == false && baseFieldRelation.RelationMappings.Count > 0)
                                                        {
                                                            baseTable.Columns.Add(baseColumnID, typeof(object));

                                                            var dvChildren = table.AsDataView();
                                                            foreach (DataRow row in baseTable.Rows)
                                                            {
                                                                var rowFilters = new List<string>() { "1<2" };
                                                                foreach (var item in baseFieldRelation.RelationMappings)
                                                                {
                                                                    if (baseTable.Columns.Contains(item.BaseFieldID) == true && table.Columns.Contains(item.ChildrenFieldID) == true)
                                                                    {
                                                                        rowFilters.Add($" AND {item.BaseFieldID} = '{row[item.ChildrenFieldID]}'");
                                                                    }
                                                                }

                                                                if (rowFilters.Count > 1)
                                                                {
                                                                    dvChildren.RowFilter = string.Join("", rowFilters);

                                                                    DataTable? dtChildren = null;
                                                                    if (baseFieldRelation.ColumnNames.Count > 0)
                                                                    {
                                                                        dtChildren = dvChildren.ToTable(false, baseFieldRelation.ColumnNames.ToArray());
                                                                    }
                                                                    else
                                                                    {
                                                                        dtChildren = dvChildren.ToTable();
                                                                        foreach (var item in baseFieldRelation.RelationMappings)
                                                                        {
                                                                            dtChildren.Columns.Remove(item.ChildrenFieldID);
                                                                        }
                                                                    }

                                                                    row[baseColumnID] = dtChildren;
                                                                }
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }

                                        for (var j = 0; j < ds.Tables.Count; j++)
                                        {
                                            var table = ds.Tables[j];
                                            if (table.Columns.Count == 0)
                                            {
                                                continue;
                                            }

                                            if (dynamicObject.BaseFieldRelations != null && dynamicObject.BaseFieldRelations.Count > 0)
                                            {
                                                var baseFieldRelation = dynamicObject.BaseFieldRelations[j];
                                                if (baseFieldRelation != null)
                                                {
                                                    if (baseFieldRelation.DisposeResult == true)
                                                    {
                                                        ds.Tables.Remove(table);
                                                    }
                                                }
                                            }
                                        }

                                        for (var j = 0; j < ds.Tables.Count; j++)
                                        {
                                            var table = ds.Tables[j];
                                            if (table.Columns.Count == 0)
                                            {
                                                continue;
                                            }

                                            if (table.Rows.Count > 0)
                                            {
                                                dataRows[statementMap.Seq] = table.Rows[^1];
                                            }
                                            else
                                            {
                                                dataRows[statementMap.Seq] = null;
                                            }

                                            results.Add(table.Copy());

                                            i++;
                                        }
                                    }
                                }

                                if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                                {
                                    var logData = $"SQLID: {SQLID}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                                    loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToXml", (string error) =>
                                    {
                                        logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToXml");
                                    });
                                }
                            }
                            catch (Exception exception)
                            {
                                response.ExceptionText = exception.ToMessage();
                                var logData = $"SQLID: {SQLID}, ExceptionText: {response.ExceptionText}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToXml", (string error) =>
                                {
                                    logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToXml");
                                });

                                if (!string.IsNullOrWhiteSpace(statementMap.FallbackTransactionCommand))
                                {
                                    logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, FallbackTransactionCommand: {statementMap.FallbackTransactionCommand}, dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                                    if (ModuleConfiguration.IsLogServer == true)
                                    {
                                        loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/FallbackTransactionCommand", (string error) =>
                                        {
                                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/FallbackTransactionCommand");
                                        });
                                    }
                                    else
                                    {
                                        logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                    }

                                    var transactionCommands = statementMap.FallbackTransactionCommand.Split('|');
                                    var fallbackCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                                    if (!string.IsNullOrWhiteSpace(fallbackCommandResult))
                                    {
                                        response.ExceptionText += $", ExecuteDynamicSQLMapToXml.FallbackTransactionCommand Error: {fallbackCommandResult}";

                                        if (ModuleConfiguration.IsLogServer == true)
                                        {
                                            loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"QueryDataClient/FallbackTransactionCommand", (string error) =>
                                            {
                                                logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand");
                                            });
                                        }
                                        else
                                        {
                                            logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                mainReader?.Close();
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        response.ExceptionText = exception.ToMessage();
                        var logData = $"SQLID: {SQLID}, ExceptionText: {response.ExceptionText}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLMapToXml", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLMapToXml");
                        });

                        if (!string.IsNullOrWhiteSpace(statementMap.FallbackTransactionCommand))
                        {
                            logData = $"GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, FallbackTransactionCommand: {statementMap.FallbackTransactionCommand}, dynamicParameters={JsonConvert.SerializeObject(dynamicParameters)}";
                            if (ModuleConfiguration.IsLogServer == true)
                            {
                                loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/FallbackTransactionCommand", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/FallbackTransactionCommand");
                                });
                            }
                            else
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                            }

                            var transactionCommands = statementMap.FallbackTransactionCommand.Split('|');
                            var fallbackCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                            if (!string.IsNullOrWhiteSpace(fallbackCommandResult))
                            {
                                response.ExceptionText += $", ExecuteDynamicSQLMapToXml.FallbackTransactionCommand Error: {fallbackCommandResult}";

                                if (ModuleConfiguration.IsLogServer == true)
                                {
                                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, $"{response.ExceptionText}, {logData}", $"QueryDataClient/FallbackTransactionCommand", (string error) =>
                                    {
                                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand");
                                    });
                                }
                                else
                                {
                                    logger.Error("[{LogCategory}] [{GlobalID}] " + $"{response.ExceptionText}, {logData}", "QueryDataClient/FallbackTransactionCommand", request.GlobalID);
                                }
                            }
                        }
                    }

                    if (string.IsNullOrWhiteSpace(response.ExceptionText))
                    {
                        if (!string.IsNullOrWhiteSpace(statementMap.AfterTransactionCommand))
                        {
                            var transactionCommands = statementMap.AfterTransactionCommand.Split('|');
                            var afterCommandResult = businessApiClient.OnewayTransactionCommand(transactionCommands, request.GlobalID, dynamicObject.QueryID, CreateTransactionCommandParameters(dynamicObject, statementMap));
                            if (!string.IsNullOrWhiteSpace(afterCommandResult))
                            {
                                response.ExceptionText = $"ExecuteDynamicSQLMapToXml.AfterTransactionCommand Error: GlobalID={request.GlobalID}, QueryID={dynamicObject.QueryID}, CommandID={statementMap.AfterTransactionCommand}, CommandResult={afterCommandResult}";
                                isCommandError = true;
                                goto TransactionException;
                            }
                        }
                    }
                    else
                    {
                        if (response.ExceptionText.Length > 600)
                        {
                            response.ExceptionText = response.ExceptionText.SubstringSafe(0, 600) + "...";
                        }
                        isCommandError = true;
                        goto TransactionException;
                    }
                }

                if (request.IsTransaction == true)
                {
                    CommitTransactions(databaseTransactionObjects);
                }

                using (var ds = new DataSet())
                using (var memoryStream = new MemoryStream())
                using (TextWriter streamWriter = new StreamWriter(memoryStream))
                {
                    ds.Tables.AddRange(results.ToArray());
                    var xmlSerializer = new XmlSerializer(typeof(DataSet));
                    xmlSerializer.Serialize(streamWriter, ds);
                    response.ResultObject = Encoding.UTF8.GetString(memoryStream.ToArray());
                }

                response.Acknowledge = AcknowledgeType.Success;

TransactionException:
                if (isCommandError == true)
                {
                    if (request.IsTransaction == true)
                    {
                        RollbackTransactions(databaseTransactionObjects);
                    }

                    if (ModuleConfiguration.IsLogServer == true)
                    {
                        loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToXml", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToXml");
                        });
                    }
                    else
                    {
                        logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToXml", request.GlobalID);
                    }
                }
            }
            catch (Exception exception)
            {
                if (request.IsTransaction == true)
                {
                    RollbackTransactions(databaseTransactionObjects);
                }

                response.ExceptionText = exception.ToMessage();

                if (ModuleConfiguration.IsLogServer == true)
                {
                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToXml", (string error) =>
                    {
                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToXml");
                    });
                }
                else
                {
                    logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLMapToXml", request.GlobalID);
                }
            }
            finally
            {
                CloseDatabaseConnections(databaseTransactionObjects);
            }
        }

        public async Task ExecuteCodeHelpSQLMap(DynamicRequest request, DynamicResponse response)
        {
            ArgumentNullException.ThrowIfNull(response);

            var isCommandError = false;
            ArgumentNullException.ThrowIfNull(request);
            request.RequestID ??= "NULL";
            var transactionDynamicObjects = new Dictionary<string, TransactionDynamicObjects>();
            var databaseTransactionObjects = new List<DatabaseTransactionObjects>();

            try
            {
                if (request.DynamicObjects == null || request.DynamicObjects.Count == 0)
                {
                    response.ExceptionText = $"거래 요청 정보 확인 필요 request: {JsonConvert.SerializeObject(request)}";
                    return;
                }

                var logQuerys = new List<string>();
                var i = 0;
                foreach (var queryObject in request.DynamicObjects)
                {

                    var statementMap = DatabaseMapper.GetStatementMap(queryObject.QueryID);
                    if (statementMap == null)
                    {
                        response.ExceptionText = $"QueryID - {queryObject.QueryID}에 대한 매핑 정보 필요";
                        return;
                    }

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        if (logQuerys.Contains(queryObject.QueryID) == false)
                        {
                            logQuerys.Add(queryObject.QueryID);
                        }
                    }

                    var connectionInfo = GetConnectionInfomation(queryObject, statementMap.ApplicationID, statementMap.ProjectID, statementMap.DataSourceID);

                    transactionDynamicObjects.Add(string.Concat(queryObject.QueryID, "_", i.ToString()), new TransactionDynamicObjects()
                    {
                        DynamicTransaction = queryObject,
                        Statement = statementMap,
                        ConnectionString = connectionInfo == null ? "" : (connectionInfo.Item2 == DataProviders.SQLite ? connectionInfo.Item1.Replace("\\", "/") : connectionInfo.Item1),
                        DataProvider = connectionInfo == null ? DataProviders.SQLite : connectionInfo.Item2
                    });

                    i++;
                }

                if (logQuerys.Count > 0)
                {
                    if (ModuleConfiguration.IsTransactionLogging == true)
                    {
                        var logData = $"QueryID: {string.Join(", ", logQuerys.ToArray())}";
                        if (ModuleConfiguration.IsLogServer == true)
                        {
                            loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteCodeHelpSQLMap", (string error) =>
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteCodeHelpSQLMap", request.GlobalID);
                            });
                        }
                        else
                        {
                            logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteCodeHelpSQLMap", request.GlobalID);
                        }
                    }
                }

                foreach (var item in transactionDynamicObjects)
                {
                    if (string.IsNullOrWhiteSpace(item.Value.ConnectionString))
                    {
                        response.ExceptionText = $"{item.Key}에 대한 DataSourceID 데이터 원본 확인 필요";
                        return;
                    }
                }

                i = 0;
                var responseCodeObject = new ResponseCodeObject();
                foreach (var transactionDynamicObject in transactionDynamicObjects)
                {
                    var queryObject = transactionDynamicObject.Value.DynamicTransaction;
                    var statementMap = transactionDynamicObject.Value.Statement;

                    var databaseProvider = transactionDynamicObject.Value.DataProvider;
                    var databaseTransactionObject = CreateDatabaseTransactionFactory(request, databaseTransactionObjects, transactionDynamicObject, statementMap, databaseProvider);
                    var connectionFactory = databaseTransactionObject.ConnectionFactory!;
                    var databaseTransaction = databaseTransactionObject.DatabaseTransaction;

                    var SQLID = queryObject.QueryID + "_" + i.ToString();
                    var profiler = new ConsoleProfiler(request.RequestID, queryObject.QueryID + "_" + i.ToString() + "_statment", ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);

                    try
                    {
                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, ParseSQL Parameters: {JsonConvert.SerializeObject(queryObject)}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteCodeHelpSQLMap", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteCodeHelpSQLMap");
                            });
                        }

                        dynamic? dynamicParameters = CreateDynamicParameters(databaseProvider, statementMap);
                        var parseSQL = DatabaseMapper.Find(statementMap, queryObject, (object?)dynamicParameters, databaseProvider);
                        SetDbParameterMapping(connectionFactory, databaseProvider, queryObject, statementMap, dynamicParameters);

                        var connection = new ProfilerDbConnection(connectionFactory.Connection, profiler);
                        using (DbDataReader dataReader = await connection.ExecuteReaderAsync(parseSQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                        {
                            try
                            {
                                if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                                {
                                    var logData = $"SQLID: {SQLID}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                                    loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteCodeHelpSQLMap", (string error) =>
                                    {
                                        logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteCodeHelpSQLMap");
                                    });
                                }

                                using var ds = DataTableHelper.DataReaderToDataSet(dataReader);
                                {
                                    if (ds == null || ds.Tables.Count < 2)
                                    {
                                        response.ExceptionText = $"TransactionID: {statementMap.TransactionID}, StatementID: {statementMap.StatementID}에 대한 데이터 정보 확인 필요";
                                        isCommandError = true;
                                        goto TransactionException;
                                    }

                                    var table = ds.Tables[0];
                                    if (table.Rows.Count == 1)
                                    {
                                        var item = table.Rows[0];
                                        var businessConnectionInfo = GetConnectionInfomation(queryObject, statementMap.ApplicationID, statementMap.ProjectID, item.GetStringSafe("DataSourceID"));
                                        if (businessConnectionInfo == null)
                                        {
                                            response.ExceptionText = $"DataSourceID - {statementMap.ApplicationID}_{statementMap.ProjectID}_{item.GetStringSafe("DataSourceID")}에 대한 데이터 원본 정보 필요";
                                            isCommandError = true;
                                            goto TransactionException;
                                        }

                                        var commandText = item["CommandText"]?.ToStringSafe();
                                        var parameters = queryObject.Parameters[2]?.Value == null ? "" : queryObject.Parameters[2]?.Value?.ToStringSafe();

                                        var businessParameters = new ProviderDynamicParameters();
                                        var adHocParameters = new JObject();

                                        if (parameters != null)
                                        {
                                            var codeHelpParameters = parameters.Split(';');
                                            foreach (var codeHelpParameter in codeHelpParameters)
                                            {
                                                if (codeHelpParameter.Length > 0)
                                                {
                                                    var parameterName = codeHelpParameter.Split(':')[0].Trim();
                                                    var parameterValue = codeHelpParameter.Split(':')[1].Trim();

                                                    businessParameters.Add(
                                                        parameterName,
                                                        parameterValue,
                                                        DbType.String,
                                                        ParameterDirection.Input,
                                                        -1
                                                    );

                                                    adHocParameters.Add(GetParameterName(parameterName), string.IsNullOrWhiteSpace(parameterValue) ? null : JToken.FromObject(parameterValue));
                                                }
                                            }
                                        }

                                        responseCodeObject.Comment = item.GetStringSafe("Comment");
                                        responseCodeObject.CodeColumnID = item.GetStringSafe("CodeColumnID");
                                        responseCodeObject.ValueColumnID = item.GetStringSafe("ValueColumnID");
                                        responseCodeObject.CreatedAt = item.GetStringSafe("CreatedAt");
                                        responseCodeObject.Scheme = [];

                                        var schemeDataTable = ds.Tables[1];
                                        foreach (DataRow row in schemeDataTable.Rows)
                                        {
                                            var val = row.GetStringSafe("HiddenYN");

                                            responseCodeObject.Scheme.Add(new Scheme()
                                            {
                                                ColumnID = row.GetStringSafe("ColumnID"),
                                                ColumnText = row.GetStringSafe("ColumnText"),
                                                ColumnType = row.GetStringSafe("ColumnType"),
                                                HiddenYN = val.ToBoolean()
                                            });
                                        }

                                        var keyString = "";
                                        commandText = DatabaseMapper.RecursiveParameters(commandText.ToStringSafe(), adHocParameters, keyString);

                                        var businessDatabase = new DatabaseFactory(businessConnectionInfo.Item1, businessConnectionInfo.Item2);
                                        if (businessDatabase.Connection != null)
                                        {
                                            using (var businessReader = await businessDatabase.Connection.ExecuteReaderAsync(commandText, businessParameters))
                                            using (var dsCodes = DataTableHelper.DataReaderToDataSet(businessReader))
                                            {
                                                try
                                                {
                                                    if (dsCodes == null || dsCodes.Tables.Count == 0)
                                                    {
                                                    }
                                                    else
                                                    {
                                                        responseCodeObject.DataSource = dsCodes.Tables[0];
                                                        if (dsCodes.Tables.Count > 1)
                                                        {
                                                            responseCodeObject.Comment = dsCodes.Tables[1].Columns.Contains("Comment") ? dsCodes.Tables[1].Rows[0]["Comment"].ToStringSafe() : responseCodeObject.Comment;
                                                        }
                                                    }
                                                }
                                                finally
                                                {
                                                    businessReader.Close();
                                                    businessDatabase.Connection.Close();
                                                    businessDatabase.Dispose();
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                            catch (Exception exception)
                            {
                                response.ExceptionText = exception.ToMessage();
                                var logData = $"SQLID: {SQLID}, ExceptionText: {response.ExceptionText}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteCodeHelpSQLMap", (string error) =>
                                {
                                    logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteCodeHelpSQLMap");
                                });
                            }
                            finally
                            {
                                dataReader?.Close();
                                connection.Close();
                                connectionFactory.Dispose();
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        response.ExceptionText = exception.ToMessage();
                        var logData = $"SQLID: {SQLID}, ExceptionText: {response.ExceptionText}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteCodeHelpSQLMap", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteCodeHelpSQLMap");
                        });
                    }

                    if (string.IsNullOrWhiteSpace(response.ExceptionText))
                    {
                    }
                    else
                    {
                        if (response.ExceptionText.Length > 600)
                        {
                            response.ExceptionText = response.ExceptionText.SubstringSafe(0, 600) + "...";
                        }
                        isCommandError = true;
                        goto TransactionException;
                    }
                }

                response.ResultJson = responseCodeObject;
                response.Acknowledge = AcknowledgeType.Success;

TransactionException:
                if (isCommandError == true)
                {
                    if (ModuleConfiguration.IsLogServer == true)
                    {
                        loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteCodeHelpSQLMap", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteCodeHelpSQLMap");
                        });
                    }
                    else
                    {
                        logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteCodeHelpSQLMap", request.GlobalID);
                    }
                }
            }
            catch (Exception exception)
            {
                response.ExceptionText = exception.ToMessage();

                if (ModuleConfiguration.IsLogServer == true)
                {
                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteCodeHelpSQLMap", (string error) =>
                    {
                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteCodeHelpSQLMap");
                    });
                }
                else
                {
                    logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteCodeHelpSQLMap", request.GlobalID);
                }
            }
            finally
            {
                CloseDatabaseConnections(databaseTransactionObjects);
            }
        }

        public async Task ExecuteSchemeOnlySQLMap(DynamicRequest request, DynamicResponse response)
        {
            ArgumentNullException.ThrowIfNull(response);

            var isCommandError = false;
            ArgumentNullException.ThrowIfNull(request);
            request.RequestID ??= "NULL";
            var transactionDynamicObjects = new Dictionary<string, TransactionDynamicObjects>();
            var databaseTransactionObjects = new List<DatabaseTransactionObjects>();

            try
            {
                if (request.DynamicObjects == null || request.DynamicObjects.Count == 0)
                {
                    response.ExceptionText = $"거래 요청 정보 확인 필요 request: {JsonConvert.SerializeObject(request)}";
                    return;
                }

                var logQuerys = new List<string>();
                var i = 0;
                foreach (var queryObject in request.DynamicObjects)
                {

                    var statementMap = DatabaseMapper.GetStatementMap(queryObject.QueryID);
                    if (statementMap == null)
                    {
                        response.ExceptionText = $"QueryID - {queryObject.QueryID}에 대한 매핑 정보 필요";
                        return;
                    }

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        if (logQuerys.Contains(queryObject.QueryID) == false)
                        {
                            logQuerys.Add(queryObject.QueryID);
                        }
                    }

                    var connectionInfo = GetConnectionInfomation(queryObject, statementMap.ApplicationID, statementMap.ProjectID, statementMap.DataSourceID);

                    transactionDynamicObjects.Add(string.Concat(queryObject.QueryID, "_", i.ToString()), new TransactionDynamicObjects()
                    {
                        DynamicTransaction = queryObject,
                        Statement = statementMap,
                        ConnectionString = connectionInfo == null ? "" : (connectionInfo.Item2 == DataProviders.SQLite ? connectionInfo.Item1.Replace("\\", "/") : connectionInfo.Item1),
                        DataProvider = connectionInfo == null ? DataProviders.SQLite : connectionInfo.Item2
                    });

                    i++;
                }

                if (logQuerys.Count > 0)
                {
                    if (ModuleConfiguration.IsTransactionLogging == true)
                    {
                        var logData = $"QueryID: {string.Join(", ", logQuerys.ToArray())}";
                        if (ModuleConfiguration.IsLogServer == true)
                        {
                            loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteSchemeOnlySQLMap", (string error) =>
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteSchemeOnlySQLMap", request.GlobalID);
                            });
                        }
                        else
                        {
                            logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteSchemeOnlySQLMap", request.GlobalID);
                        }
                    }
                }

                foreach (var item in transactionDynamicObjects)
                {
                    if (string.IsNullOrWhiteSpace(item.Value.ConnectionString))
                    {
                        response.ExceptionText = $"{item.Key}에 대한 DataSourceID 데이터 원본 확인 필요";
                        return;
                    }
                }

                i = 0;
                DataRow? dataRow = null;
                var additionalData = new DataTable();
                additionalData.Columns.Add("MessageCode", typeof(string));
                additionalData.Columns.Add("MessageText", typeof(string));
                var mergeDatas = new Dictionary<string, List<DatabaseColumn>>();
                foreach (var transactionDynamicObject in transactionDynamicObjects)
                {
                    var dynamicObject = transactionDynamicObject.Value.DynamicTransaction;
                    if (dynamicObject.Parameters.Count > 0 && dynamicObject.Parameters[0].ParameterName == "DefaultEmpty")
                    {
                        continue;
                    }
                    var statementMap = transactionDynamicObject.Value.Statement;

                    var databaseProvider = transactionDynamicObject.Value.DataProvider;
                    var databaseTransactionObject = CreateDatabaseTransactionFactory(request, databaseTransactionObjects, transactionDynamicObject, statementMap, databaseProvider);
                    var connectionFactory = databaseTransactionObject.ConnectionFactory!;
                    var databaseTransaction = databaseTransactionObject.DatabaseTransaction;

                    dynamic? dynamicParameters = CreateDynamicParameters(databaseProvider, statementMap);
                    if (dynamicObject.Parameters.Count > 0)
                    {
                        if (dynamicObject.BaseFieldMappings != null && dynamicObject.BaseFieldMappings.Count > 0)
                        {
                            if (dataRow == null)
                            {
                                response.ExceptionText = $"BaseFieldMappings - {dynamicObject.QueryID}에 대한 매핑 정보 필요";
                                isCommandError = true;
                                goto TransactionException;
                            }

                            for (var baseFieldIndex = 0; baseFieldIndex < dynamicObject.BaseFieldMappings.Count; baseFieldIndex++)
                            {
                                var baseFieldMapping = dynamicObject.BaseFieldMappings[baseFieldIndex];

                                if (dataRow[baseFieldMapping.SourceFieldID] == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - {dynamicObject.QueryID}에 대한 SourceFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == baseFieldMapping.TargetFieldID);

                                if (dynamicParameter == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - {dynamicObject.QueryID}에 대한 TargetFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                dynamicParameter.Value = dataRow[baseFieldMapping.SourceFieldID];
                            }
                        }

                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }
                    else
                    {
                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }

                    var SQLID = "";
                    var executeDataID = dynamicObject.QueryID + "_" + i.ToString();
                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        var logData = $"Pretreatment {executeDataID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteSchemeOnlySQLMap", (string error) =>
                        {
                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteSchemeOnlySQLMap");
                        });
                    }

                    var (SQL, ResultType) = DatabaseMapper.FindPretreatment(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                    if (SQL != null && ResultType != null)
                    {
                        if (SQL.Replace(Environment.NewLine, "").Replace("\t", "").Trim() != "")
                        {
                            SQLID = executeDataID + "_pretreatment";

                            if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                            {
                                var logData = $"SQLID: {SQLID}, Parameters: {JsonConvert.SerializeObject(dynamicParameters)}";
                                loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteSchemeOnlySQLMap", (string error) =>
                                {
                                    logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteSchemeOnlySQLMap");
                                });
                            }

                            var pretreatmentProfiler = new ConsoleProfiler(request.RequestID, SQLID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);
                            var pretreatmentConnection = new ProfilerDbConnection(connectionFactory.Connection, pretreatmentProfiler);
                            using (var pretreatmentReader = await pretreatmentConnection.ExecuteReaderAsync(SQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                            {
                                try
                                {
                                    using (var ds = DataTableHelper.DataReaderToDataSet(pretreatmentReader))
                                    {
                                        var resultTypes = ResultType.Split(",");
                                        if (resultTypes.Length != (ds == null ? 0 : ds.Tables.Count))
                                        {
                                            response.ExceptionText = $"Pretreatment - 전처리 쿼리 실행 결과와 {ResultType} 설정 확인 필요";
                                            isCommandError = true;
                                            goto TransactionException;
                                        }

                                        if (ds != null)
                                        {
                                            for (var j = 0; j < ds.Tables.Count; j++)
                                            {
                                                var resultType = resultTypes[j].Trim();
                                                var table = ds.Tables[j];
                                                if (table.Columns.Count == 0)
                                                {
                                                    continue;
                                                }

                                                if (resultType == "Row")
                                                {
                                                    var rowItem = table.Rows[0];
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        PretreatmentAddParameter(databaseProvider, statementMap, dynamicParameters, rowItem, item);

                                                        var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                        if (dynamicParameter == null)
                                                        {
                                                            DataProviders? dataProvider = null;
                                                            if (statementMap.NativeDataClient == true)
                                                            {
                                                                dataProvider = databaseProvider;
                                                            }

                                                            dynamicParameter = new DynamicParameter
                                                            {
                                                                ParameterName = item.ColumnName,
                                                                Length = item.MaxLength,
                                                                DbType = GetProviderDbType(item, dataProvider),
                                                                Value = rowItem[item.ColumnName]
                                                            };
                                                            dynamicObject.Parameters.Add(dynamicParameter);
                                                        }
                                                        else
                                                        {
                                                            dynamicParameter.Value = rowItem[item.ColumnName];
                                                        }
                                                    }
                                                }
                                                else if (resultType == "List")
                                                {
                                                    var parameters = new List<object>();
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        var dataView = new DataView(table);
                                                        var dataTable = dataView.ToTable(true, item.ColumnName);
                                                        foreach (DataRow row in dataTable.Rows)
                                                        {
                                                            parameters.Add(row[0]);
                                                        }

                                                        if (parameters.Count > 0)
                                                        {
                                                            dynamicParameters?.Add(item.ColumnName, parameters);

                                                            var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                            if (dynamicParameter == null)
                                                            {
                                                                DataProviders? dataProvider = null;
                                                                if (statementMap.NativeDataClient == true)
                                                                {
                                                                    dataProvider = databaseProvider;
                                                                }

                                                                dynamicParameter = new DynamicParameter
                                                                {
                                                                    ParameterName = item.ColumnName,
                                                                    Length = item.MaxLength,
                                                                    DbType = GetProviderDbType(item, dataProvider),
                                                                    Value = parameters
                                                                };
                                                                dynamicObject.Parameters.Add(dynamicParameter);
                                                            }
                                                            else
                                                            {
                                                                dynamicParameter.Value = parameters;
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }

                                    var logData = $"SQLID: {SQLID}, ExecuteSQL: \n\n{pretreatmentProfiler.ExecuteSQL}";
                                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                                    {
                                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteSchemeOnlySQLMap", (string error) =>
                                        {
                                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteSchemeOnlySQLMap");
                                        });
                                    }
                                }
                                catch (Exception exception)
                                {
                                    response.ExceptionText = $"SQLID: {SQLID}, ExceptionText: {exception.ToMessage()}, ExecuteSQL: \n\n{pretreatmentProfiler.ExecuteSQL}";
                                    loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, response.ExceptionText, "QueryDataClient/ExecuteSchemeOnlySQLMap", (string error) =>
                                    {
                                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteSchemeOnlySQLMap");
                                    });

                                    isCommandError = true;
                                    goto TransactionException;
                                }
                                finally
                                {
                                    pretreatmentReader?.Close();
                                }
                            }
                        }
                    }

                    SQLID = dynamicObject.QueryID + "_" + i.ToString();
                    var profiler = new ConsoleProfiler(request.RequestID, executeDataID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        SQLID = dynamicObject.QueryID + "_" + i.ToString();
                        var logData = $"SQLID: {SQLID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteSchemeOnlySQLMap", (string error) =>
                        {
                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteSchemeOnlySQLMap");
                        });
                    }

                    var parseSQL = DatabaseMapper.Find(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);

                    var connection = new ProfilerDbConnection(connectionFactory.Connection, profiler);
                    using (var mainReader = connection.ExecuteReader(parseSQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                    {
                        try
                        {
                            if (dynamicObject.IgnoreResult == true)
                            {
                                using var dataTable = DataTableHelper.DataReaderToSingleRowTable(mainReader, retainFirstRow: true);
                                if (dataTable == null)
                                {
                                    continue;
                                }

                                if (dataTable.Rows.Count > 0)
                                {
                                    dataRow = dataTable.Rows[0];
                                }
                                else
                                {
                                    dataRow = null;
                                }
                            }
                            else
                            {
                                using var ds = DataTableHelper.DataReaderToSchemeOnly(mainReader, "Table", 1);
                                var jsonObjectType = JsonObjectType.FormJson;

                                if (ds != null)
                                {
                                    for (var j = 0; j < ds.Tables.Count; j++)
                                    {
                                        var table = ds.Tables[j];
                                        if (table.Columns.Count == 0)
                                        {
                                            continue;
                                        }

                                        if (dynamicObject.JsonObjects == null || dynamicObject.JsonObjects.Count == 0)
                                        {
                                            jsonObjectType = dynamicObject.JsonObject;
                                        }
                                        else
                                        {
                                            try
                                            {
                                                jsonObjectType = dynamicObject.JsonObjects[i];
                                            }
                                            catch
                                            {
                                                jsonObjectType = dynamicObject.JsonObject;
                                            }
                                        }

                                        switch (jsonObjectType)
                                        {
                                            case JsonObjectType.FormJson:
                                                mergeDatas.Add("FormData" + i.ToString(), table.GetDbColumns());
                                                break;
                                            case JsonObjectType.GridJson:
                                                mergeDatas.Add("GridData" + i.ToString(), table.GetDbColumns());
                                                break;
                                            case JsonObjectType.ChartJson:
                                                mergeDatas.Add("ChartData" + i.ToString(), table.GetDbColumns());
                                                break;
                                            case JsonObjectType.DataSetJson:
                                                mergeDatas.Add("DataTable" + i.ToString(), table.GetDbColumns());
                                                break;
                                        }

                                        if (table.Rows.Count > 0)
                                        {
                                            dataRow = table.Rows[0];
                                        }
                                        else
                                        {
                                            dataRow = null;
                                        }

                                        i++;
                                    }
                                }
                            }
                        }
                        catch (Exception exception)
                        {
                            response.ExceptionText = $"SQLID: {SQLID}, ExceptionText: {exception.ToMessage()}, ExecuteSQL: \n\n{profiler.ExecuteSQL}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "N", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, response.ExceptionText, "QueryDataClient/ExecuteSchemeOnlySQLMap", (string error) =>
                            {
                                logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteSchemeOnlySQLMap");
                            });

                            isCommandError = true;
                            goto TransactionException;
                        }
                        finally
                        {
                            mainReader?.Close();
                        }
                    }
                }

                if (request.IsTransaction == true)
                {
                    CommitTransactions(databaseTransactionObjects);
                }

                response.ResultJson = mergeDatas;
                response.Acknowledge = AcknowledgeType.Success;

TransactionException:
                if (isCommandError == true)
                {
                    if (request.IsTransaction == true)
                    {
                        RollbackTransactions(databaseTransactionObjects);
                    }

                    if (ModuleConfiguration.IsLogServer == true)
                    {
                        loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteSchemeOnlySQLMap", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteSchemeOnlySQLMap");
                        });
                    }
                    else
                    {
                        logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteSchemeOnlySQLMap", request.GlobalID);
                    }
                }
            }
            catch (Exception exception)
            {
                if (request.IsTransaction == true)
                {
                    RollbackTransactions(databaseTransactionObjects);
                }

                response.ExceptionText = exception.ToMessage();

                if (ModuleConfiguration.IsLogServer == true)
                {
                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteSchemeOnlySQLMap", (string error) =>
                    {
                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteSchemeOnlySQLMap");
                    });
                }
                else
                {
                    logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteSchemeOnlySQLMap", request.GlobalID);
                }
            }
            finally
            {
                CloseDatabaseConnections(databaseTransactionObjects);
            }
        }

        public async Task ExecuteDynamicSQLText(DynamicRequest request, DynamicResponse response)
        {
            ArgumentNullException.ThrowIfNull(response);

            var result = new SQLMapMeta();
            var isCommandError = false;
            ArgumentNullException.ThrowIfNull(request);
            request.RequestID ??= "NULL";
            var transactionDynamicObjects = new Dictionary<string, TransactionDynamicObjects>();
            var databaseTransactionObjects = new List<DatabaseTransactionObjects>();

            try
            {
                if (request.DynamicObjects == null || request.DynamicObjects.Count == 0)
                {
                    response.ExceptionText = $"거래 요청 정보 확인 필요 request: {JsonConvert.SerializeObject(request)}";
                    return;
                }

                var logQuerys = new List<string>();
                var i = 0;
                foreach (var queryObject in request.DynamicObjects)
                {

                    var statementMap = DatabaseMapper.GetStatementMap(queryObject.QueryID);
                    if (statementMap == null)
                    {
                        response.ExceptionText = $"QueryID - {queryObject.QueryID}에 대한 매핑 정보 필요";
                        return;
                    }

                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        if (logQuerys.Contains(queryObject.QueryID) == false)
                        {
                            logQuerys.Add(queryObject.QueryID);
                        }
                    }

                    var connectionInfo = GetConnectionInfomation(queryObject, statementMap.ApplicationID, statementMap.ProjectID, statementMap.DataSourceID);

                    transactionDynamicObjects.Add(string.Concat(queryObject.QueryID, "_", i.ToString()), new TransactionDynamicObjects()
                    {
                        DynamicTransaction = queryObject,
                        Statement = statementMap,
                        ConnectionString = connectionInfo == null ? "" : (connectionInfo.Item2 == DataProviders.SQLite ? connectionInfo.Item1.Replace("\\", "/") : connectionInfo.Item1),
                        DataProvider = connectionInfo == null ? DataProviders.SQLite : connectionInfo.Item2
                    });

                    i++;
                }

                if (logQuerys.Count > 0)
                {
                    if (ModuleConfiguration.IsTransactionLogging == true)
                    {
                        var logData = $"QueryID: {string.Join(", ", logQuerys.ToArray())}";
                        if (ModuleConfiguration.IsLogServer == true)
                        {
                            loggerClient.ProgramMessageLogging(request.GlobalID, "Y", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteDynamicSQLText", (string error) =>
                            {
                                logger.Information("[{LogCategory}] [{GlobalID}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLText", request.GlobalID);
                            });
                        }
                        else
                        {
                            logger.Information("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteDynamicSQLText", request.GlobalID);
                        }
                    }
                }

                foreach (var item in transactionDynamicObjects)
                {
                    if (string.IsNullOrWhiteSpace(item.Value.ConnectionString))
                    {
                        response.ExceptionText = $"{item.Key}에 대한 DataSourceID 데이터 원본 확인 필요";
                        return;
                    }
                }

                i = 0;
                DataRow? dataRow = null;
                var additionalData = new DataTable();
                additionalData.Columns.Add("MessageCode", typeof(string));
                additionalData.Columns.Add("MessageText", typeof(string));
                foreach (var transactionDynamicObject in transactionDynamicObjects)
                {
                    var dynamicObject = transactionDynamicObject.Value.DynamicTransaction;
                    if (dynamicObject.Parameters.Count > 0 && dynamicObject.Parameters[0].ParameterName == "DefaultEmpty")
                    {
                        continue;
                    }
                    var statementMap = transactionDynamicObject.Value.Statement;

                    var databaseProvider = transactionDynamicObject.Value.DataProvider;
                    var databaseTransactionObject = CreateDatabaseTransactionFactory(request, databaseTransactionObjects, transactionDynamicObject, statementMap, databaseProvider, forceTransaction: true);
                    var connectionFactory = databaseTransactionObject.ConnectionFactory!;
                    var databaseTransaction = databaseTransactionObject.DatabaseTransaction;

                    var cloneStatement = statementMap.ShallowCopy();
                    if (cloneStatement != null)
                    {
                        cloneStatement.SQL = cloneStatement.SQL.EncodeBase64();
                        if (result.Statements.Contains(cloneStatement) == false)
                        {
                            result.Statements.Add(cloneStatement);
                        }
                    }

                    dynamic? dynamicParameters = CreateDynamicParameters(databaseProvider, statementMap);
                    if (dynamicObject.Parameters.Count > 0)
                    {
                        if (dynamicObject.BaseFieldMappings != null && dynamicObject.BaseFieldMappings.Count > 0)
                        {
                            if (dataRow == null)
                            {
                                response.ExceptionText = $"BaseFieldMappings - {dynamicObject.QueryID}에 대한 매핑 정보 필요";
                                isCommandError = true;
                                goto TransactionException;
                            }

                            for (var baseFieldIndex = 0; baseFieldIndex < dynamicObject.BaseFieldMappings.Count; baseFieldIndex++)
                            {
                                var baseFieldMapping = dynamicObject.BaseFieldMappings[baseFieldIndex];

                                if (dataRow[baseFieldMapping.SourceFieldID] == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - {dynamicObject.QueryID}에 대한 SourceFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == baseFieldMapping.TargetFieldID);

                                if (dynamicParameter == null)
                                {
                                    response.ExceptionText = $"BaseFieldMappings - {dynamicObject.QueryID}에 대한 TargetFieldID {baseFieldMapping.SourceFieldID} 컬럼 정보 필요";
                                    isCommandError = true;
                                    goto TransactionException;
                                }

                                dynamicParameter.Value = dataRow[baseFieldMapping.SourceFieldID];
                            }
                        }

                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }
                    else
                    {
                        SetDbParameterMapping(connectionFactory, databaseProvider, dynamicObject, statementMap, dynamicParameters);
                    }

                    var SQLID = "";
                    var executeDataID = dynamicObject.QueryID + "_" + i.ToString();
                    if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                    {
                        var logData = $"Pretreatment {executeDataID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                        loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLText", (string error) =>
                        {
                            logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLText");
                        });
                    }

                    var (SQL, ResultType) = DatabaseMapper.FindPretreatment(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                    if (SQL != null && ResultType != null)
                    {
                        if (SQL.Replace(Environment.NewLine, "").Replace("\t", "").Trim() != "")
                        {
                            var pretreatmentSQLID = executeDataID + "_pretreatment";
                            result.DefinedSQL.Add(pretreatmentSQLID, SQL.EncodeBase64());

                            Dictionary<string, object?>? pretreatmentParametersDictionary = null;
                            if (dynamicParameters is SqlServerDynamicParameters)
                            {
                                pretreatmentParametersDictionary = ((SqlServerDynamicParameters)dynamicParameters).ToParametersDictionary();
                            }
                            else if (dynamicParameters is OracleDynamicParameters)
                            {
                                pretreatmentParametersDictionary = ((OracleDynamicParameters)dynamicParameters).ToParametersDictionary();
                            }
                            else if (dynamicParameters is MySqlDynamicParameters)
                            {
                                pretreatmentParametersDictionary = ((MySqlDynamicParameters)dynamicParameters).ToParametersDictionary();
                            }
                            else if (dynamicParameters is NpgsqlDynamicParameters)
                            {
                                pretreatmentParametersDictionary = ((NpgsqlDynamicParameters)dynamicParameters).ToParametersDictionary();
                            }
                            else if (dynamicParameters is SQLiteDynamicParameters)
                            {
                                pretreatmentParametersDictionary = ((SQLiteDynamicParameters)dynamicParameters).ToParametersDictionary();
                            }
                            else
                            {
                                pretreatmentParametersDictionary = dynamicParameters?.ToParametersDictionary();
                            }

                            result.Parameters.Add(pretreatmentSQLID, pretreatmentParametersDictionary);

                            var pretreatmentProfiler = new ConsoleProfiler(request.RequestID, pretreatmentSQLID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);
                            var pretreatmentConnection = new ProfilerDbConnection(connectionFactory.Connection, pretreatmentProfiler);
                            using (var pretreatmentReader = await pretreatmentConnection.ExecuteReaderAsync(SQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                            {
                                try
                                {
                                    using (var ds = DataTableHelper.DataReaderToDataSet(pretreatmentReader))
                                    {
                                        var resultTypes = ResultType.Split(",");
                                        if (resultTypes.Length != (ds == null ? 0 : ds.Tables.Count))
                                        {
                                            response.ExceptionText = $"Pretreatment - 전처리 쿼리 실행 결과와 {ResultType} 설정 확인 필요";
                                            isCommandError = true;
                                            goto TransactionException;
                                        }

                                        if (ds != null)
                                        {
                                            for (var j = 0; j < ds.Tables.Count; j++)
                                            {
                                                var resultType = resultTypes[j].Trim();
                                                var table = ds.Tables[j];
                                                if (table.Columns.Count == 0)
                                                {
                                                    continue;
                                                }

                                                if (resultType == "Row")
                                                {
                                                    var rowItem = table.Rows[0];
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        PretreatmentAddParameter(databaseProvider, statementMap, dynamicParameters, rowItem, item);

                                                        var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                        if (dynamicParameter == null)
                                                        {
                                                            DataProviders? dataProvider = null;
                                                            if (statementMap.NativeDataClient == true)
                                                            {
                                                                dataProvider = databaseProvider;
                                                            }

                                                            dynamicParameter = new DynamicParameter
                                                            {
                                                                ParameterName = item.ColumnName,
                                                                Length = item.MaxLength,
                                                                DbType = GetProviderDbType(item, dataProvider),
                                                                Value = rowItem[item.ColumnName]
                                                            };
                                                            dynamicObject.Parameters.Add(dynamicParameter);
                                                        }
                                                        else
                                                        {
                                                            dynamicParameter.Value = rowItem[item.ColumnName];
                                                        }
                                                    }
                                                }
                                                else if (resultType == "List")
                                                {
                                                    var parameters = new List<object>();
                                                    var colItems = table.Columns;
                                                    foreach (DataColumn item in colItems)
                                                    {
                                                        var dataView = new DataView(table);
                                                        var dataTable = dataView.ToTable(true, item.ColumnName);
                                                        foreach (DataRow row in dataTable.Rows)
                                                        {
                                                            parameters.Add(row[0]);
                                                        }

                                                        if (parameters.Count > 0)
                                                        {
                                                            dynamicParameters?.Add(item.ColumnName, parameters);

                                                            var dynamicParameter = dynamicObject.Parameters.FirstOrDefault(p => p.ParameterName == item.ColumnName);

                                                            if (dynamicParameter == null)
                                                            {
                                                                DataProviders? dataProvider = null;
                                                                if (statementMap.NativeDataClient == true)
                                                                {
                                                                    dataProvider = databaseProvider;
                                                                }

                                                                dynamicParameter = new DynamicParameter
                                                                {
                                                                    ParameterName = item.ColumnName,
                                                                    Length = item.MaxLength,
                                                                    DbType = GetProviderDbType(item, dataProvider),
                                                                    Value = parameters
                                                                };
                                                                dynamicObject.Parameters.Add(dynamicParameter);
                                                            }
                                                            else
                                                            {
                                                                dynamicParameter.Value = parameters;
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                                catch (Exception exception)
                                {
                                    var logData = $"ExecuteSQL: {pretreatmentProfiler.ExecuteSQL}, Exception{exception.ToMessage()}";

                                    if (ModuleConfiguration.IsLogServer == true)
                                    {
                                        loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteDynamicSQLText", (string error) =>
                                        {
                                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLText");
                                        });
                                    }
                                    else
                                    {
                                        logger.Error("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteDynamicSQLText", request.GlobalID);
                                    }

                                    result.ExecuteSQL.Add(pretreatmentSQLID, pretreatmentProfiler.ExecuteSQL.ToStringSafe().EncodeBase64());
                                }
                                finally
                                {
                                    pretreatmentReader?.Close();
                                }
                            }
                        }
                    }

                    SQLID = executeDataID + "_statement";
                    var profiler = new ConsoleProfiler(request.RequestID, SQLID, ModuleConfiguration.IsTransactionLogging == true ? ModuleConfiguration.ModuleLogFilePath : null);

                    try
                    {
                        if (ModuleConfiguration.IsTransactionLogging == true || statementMap.TransactionLog == true)
                        {
                            var logData = $"SQLID: {SQLID}, ParseSQL Parameters: {JsonConvert.SerializeObject(dynamicObject)}";
                            loggerClient.TransactionMessageLogging(request.GlobalID, "Y", statementMap.ApplicationID, statementMap.ProjectID, statementMap.TransactionID, statementMap.StatementID, logData, "QueryDataClient/ExecuteDynamicSQLText", (string error) =>
                            {
                                logger.Information("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLText");
                            });
                        }

                        var parseSQL = DatabaseMapper.Find(statementMap, dynamicObject, (object?)dynamicParameters, databaseProvider);
                        result.DefinedSQL.Add(SQLID, parseSQL.EncodeBase64());

                        Dictionary<string, object?>? parametersDictionary = null;
                        if (dynamicParameters is SqlServerDynamicParameters)
                        {
                            parametersDictionary = ((SqlServerDynamicParameters)dynamicParameters).ToParametersDictionary();
                        }
                        else if (dynamicParameters is OracleDynamicParameters)
                        {
                            parametersDictionary = ((OracleDynamicParameters)dynamicParameters).ToParametersDictionary();
                        }
                        else if (dynamicParameters is MySqlDynamicParameters)
                        {
                            parametersDictionary = ((MySqlDynamicParameters)dynamicParameters).ToParametersDictionary();
                        }
                        else if (dynamicParameters is NpgsqlDynamicParameters)
                        {
                            parametersDictionary = ((NpgsqlDynamicParameters)dynamicParameters).ToParametersDictionary();
                        }
                        else if (dynamicParameters is SQLiteDynamicParameters)
                        {
                            parametersDictionary = ((SQLiteDynamicParameters)dynamicParameters).ToParametersDictionary();
                        }
                        else
                        {
                            parametersDictionary = ((DynamicParameters?)dynamicParameters)?.ToParametersDictionary();
                        }

                        result.Parameters.Add(SQLID, parametersDictionary);

                        var connection = new ProfilerDbConnection(connectionFactory.Connection, profiler);
                        using (var mainReader = connection.ExecuteReader(parseSQL, (SqlMapper.IDynamicParameters?)dynamicParameters, databaseTransaction, statementMap.Timeout < 0 ? ModuleConfiguration.DefaultCommandTimeout : statementMap.Timeout))
                        {
                            try
                            {
                                if (dynamicObject.IgnoreResult == true)
                                {
                                    using var dataTable = DataTableHelper.DataReaderToSingleRowTable(mainReader, retainFirstRow: true);
                                    if (dataTable == null)
                                    {
                                        continue;
                                    }

                                    if (dataTable.Rows.Count > 0)
                                    {
                                        dataRow = dataTable.Rows[0];
                                    }
                                    else
                                    {
                                        dataRow = null;
                                    }
                                }
                            }
                            catch (Exception exception)
                            {
                                var logData = $"ExecuteSQL: {profiler.ExecuteSQL}, ExceptionText: {exception.ToMessage()}";

                                if (ModuleConfiguration.IsLogServer == true)
                                {
                                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteDynamicSQLText", (string error) =>
                                    {
                                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLText");
                                    });
                                }
                                else
                                {
                                    logger.Error("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteDynamicSQLText", request.GlobalID);
                                }

                                result.ExecuteSQL.Add(SQLID, profiler.ExecuteSQL.ToStringSafe().EncodeBase64());
                            }
                            finally
                            {
                                mainReader?.Close();
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        var logData = $"ExecuteSQL: {profiler.ExecuteSQL}, ExceptionText: {exception.ToMessage()}";

                        if (ModuleConfiguration.IsLogServer == true)
                        {
                            loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, logData, "QueryDataClient/ExecuteDynamicSQLText", (string error) =>
                            {
                                logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + logData, "QueryDataClient/ExecuteDynamicSQLText");
                            });
                        }
                        else
                        {
                            logger.Error("[{LogCategory}] [{GlobalID}] " + logData, "QueryDataClient/ExecuteDynamicSQLText", request.GlobalID);
                        }

                        result.ExecuteSQL.Add(SQLID, profiler.ExecuteSQL.ToStringSafe().EncodeBase64());
                    }
                }

                response.ResultJson = result;
                response.Acknowledge = AcknowledgeType.Success;

TransactionException:
                if (isCommandError == true)
                {
                    if (ModuleConfiguration.IsLogServer == true)
                    {
                        loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLText", (string error) =>
                        {
                            logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLText");
                        });
                    }
                    else
                    {
                        logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLText", request.GlobalID);
                    }
                }
            }
            catch (Exception exception)
            {
                response.ResultJson = result;
                response.ExceptionText = exception.ToMessage();

                if (ModuleConfiguration.IsLogServer == true)
                {
                    loggerClient.ProgramMessageLogging(request.GlobalID, "N", GlobalConfiguration.ApplicationID, response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLText", (string error) =>
                    {
                        logger.Error("[{LogCategory}] " + "fallback error: " + error + ", " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLText");
                    });
                }
                else
                {
                    logger.Error("[{LogCategory}] [{GlobalID}] " + response.ExceptionText, "QueryDataClient/ExecuteDynamicSQLText", request.GlobalID);
                }
            }
            finally
            {
                RollbackTransactions(databaseTransactionObjects);
                CloseDatabaseConnections(databaseTransactionObjects);
            }
        }

        private static string GetProviderDbType(DataColumn column, DataProviders? databaseProvider = null)
        {
            var result = "";

            if (databaseProvider == null)
            {
                result = "String";
                switch (column.DataType.Name)
                {
                    case "Int16":
                    case "Int32":
                    case "Int64":
                    case "Decimal":
                    case "Double":
                    case "Single":
                    case "Boolean":
                    case "DateTime":
                    case "DateTimeOffset":
                    case "Byte":
                        result = column.DataType.Name;
                        break;
                    case "TimeSpan":
                        result = "Time";
                        break;
                    case "Byte[]":
                        result = "Binary";
                        break;
                    case "Guid":
                        result = "Guid";
                        break;
                }
            }
            else
            {
                switch (databaseProvider)
                {
                    case DataProviders.SqlServer:
                        result = "NVarChar";
                        switch (column.DataType.Name)
                        {
                            case "Int16":
                                result = "SmallInt";
                                break;
                            case "Int32":
                                result = "Int";
                                break;
                            case "Int64":
                                result = "BigInt";
                                break;
                            case "Decimal":
                                result = "Decimal";
                                break;
                            case "Double":
                                result = "Float";
                                break;
                            case "Single":
                                result = "Real";
                                break;
                            case "Boolean":
                                result = "Bit";
                                break;
                            case "DateTime":
                                result = "DateTime";
                                break;
                            case "DateTimeOffset":
                                result = "DateTimeOffset";
                                break;
                            case "TimeSpan":
                                result = "Time";
                                break;
                            case "Byte":
                                result = "TinyInt";
                                break;
                            case "Byte[]":
                                result = "VarBinary";
                                break;
                            case "Guid":
                                result = "UniqueIdentifier";
                                break;
                        }
                        break;
                    case DataProviders.Oracle:
                        result = "NVarchar2";
                        switch (column.DataType.Name)
                        {
                            case "Int16":
                                result = "Int16";
                                break;
                            case "Int32":
                                result = "Int32";
                                break;
                            case "Int64":
                                result = "Int64";
                                break;
                            case "Decimal":
                                result = "Decimal";
                                break;
                            case "Double":
                                result = "Double";
                                break;
                            case "Single":
                                result = "Double";
                                break;
                            case "Boolean":
                                result = "Boolean";
                                break;
                            case "DateTime":
                                result = "Date";
                                break;
                            case "DateTimeOffset":
                                result = "TimeStampTZ";
                                break;
                            case "TimeSpan":
                                result = "IntervalDS";
                                break;
                            case "Byte":
                                result = "Byte";
                                break;
                            case "Byte[]":
                                result = "Raw";
                                break;
                            case "Guid":
                                result = "Varchar2";
                                break;
                        }
                        break;
                    case DataProviders.MySQL:
                        result = "Text";
                        switch (column.DataType.Name)
                        {
                            case "Int16":
                                result = "Int16";
                                break;
                            case "Int32":
                                result = "Int32";
                                break;
                            case "Int64":
                                result = "Int64";
                                break;
                            case "Decimal":
                                result = "Decimal";
                                break;
                            case "Double":
                                result = "Double";
                                break;
                            case "Single":
                                result = "Float";
                                break;
                            case "Boolean":
                                result = "Bit";
                                break;
                            case "DateTime":
                                result = "DateTime";
                                break;
                            case "DateTimeOffset":
                                result = "Timestamp";
                                break;
                            case "TimeSpan":
                                result = "Time";
                                break;
                            case "Byte":
                                result = "Byte";
                                break;
                            case "Byte[]":
                                result = "VarBinary";
                                break;
                            case "Guid":
                                result = "Guid";
                                break;
                        }
                        break;
                    case DataProviders.PostgreSQL:
                        result = "Varchar";
                        switch (column.DataType.Name)
                        {
                            case "Int16":
                                result = "Smallint";
                                break;
                            case "Int32":
                                result = "Integer";
                                break;
                            case "Int64":
                                result = "Bigint";
                                break;
                            case "Decimal":
                                result = "Numeric";
                                break;
                            case "Double":
                                result = "Double";
                                break;
                            case "Single":
                                result = "Real";
                                break;
                            case "Boolean":
                                result = "Boolean";
                                break;
                            case "DateTime":
                                result = "Timestamp";
                                break;
                            case "DateTimeOffset":
                                result = "TimestampTZ";
                                break;
                            case "TimeSpan":
                                result = "Time";
                                break;
                            case "Byte":
                                result = "Char";
                                break;
                            case "Byte[]":
                                result = "Bytea";
                                break;
                            case "Guid":
                                result = "Uuid";
                                break;
                        }
                        break;
                }
            }

            return result;
        }

        public static string ReplaceEvalString(string evalString, JObject parameters)
        {
            ArgumentNullException.ThrowIfNull(parameters);

            foreach (var parameter in parameters)
            {
                if (parameter.Value != null)
                {
                    var replacePrefix = "";
                    var replacePostfix = "";
                    Regex paramRegex;

                    if (parameter.Value.Type.ToString() == "Object")
                    {
                        replacePostfix = "";
                        paramRegex = new Regex("(^|[^a-zA-Z0-9])(" + parameter.Key + "\\.)([a-zA-Z0-9]+)");
                    }
                    else
                    {
                        replacePostfix = " ";
                        paramRegex = new Regex("(^|[^a-zA-Z0-9])(" + parameter.Key + ")($|[^a-zA-Z0-9])");
                    }

                    if (paramRegex.IsMatch(evalString) == true)
                    {
                        evalString = paramRegex.Replace(evalString, "$1" + replacePrefix + "$2" + replacePostfix + "$3");
                    }
                }
            }

            return evalString;
        }

        /// <summary>
        /// 파라미터 선언에 source(예: $AgencyNo)가 있고 요청에 그 이름의 값(Bearer 토큰 Variable 필드)이 있으면,
        /// 요청이 보낸 같은 이름 값 대신 그 값을 쓴다. 토큰 값은 서버가 주입하므로 클라이언트가 덮어쓸 수 없다.
        /// 토큰 값이 비어 있으면 아무것도 바꾸지 않아 기존 요청 값·기본값 규칙을 따른다(예: 본사 관리자가 센터를 직접 고르는 경우).
        /// </summary>
        private static DynamicParameter? ApplySourceParameter(DbParameterMap dbParameterMap, DynamicParameter? dynamicParameter, List<DynamicParameter>? dynamicParameters)
        {
            if (string.IsNullOrWhiteSpace(dbParameterMap.Source) == true || dbParameterMap.Direction.IndexOf("Input") < 0)
            {
                return dynamicParameter;
            }

            var sourceParameter = GetDbParameterMap(dbParameterMap.Source, dynamicParameters);
            if (sourceParameter == null || string.IsNullOrWhiteSpace(sourceParameter.Value.ToStringSafe()) == true)
            {
                return dynamicParameter;
            }

            return new DynamicParameter
            {
                ParameterName = GetParameterName(dbParameterMap.Name),
                DbType = string.IsNullOrWhiteSpace(dbParameterMap.DbType) == true ? sourceParameter.DbType : dbParameterMap.DbType,
                Length = dbParameterMap.Length,
                Value = sourceParameter.Value
            };
        }

        private static DynamicParameter? GetDbParameterMap(string parameterName, List<DynamicParameter>? dynamicParameters)
        {
            DynamicParameter? result = null;

            if (dynamicParameters != null)
            {
                var maps = from p in dynamicParameters
                           where p.ParameterName == GetParameterName(parameterName)
                           select p;

                if (maps.Any())
                {
                    foreach (var item in maps)
                    {
                        result = item;
                        break;
                    }
                }
            }

            return result;
        }

        private static string GetParameterName(string parameterName)
        {
            if (string.IsNullOrEmpty(parameterName))
            {
                return parameterName;
            }

            return parameterName[0] switch
            {
                '@' or '#' or ':' => parameterName[1..],
                _ => parameterName
            };
        }

        private static List<DynamicParameter> CreateTransactionCommandParameters(QueryObject queryObject, StatementMap statementMap)
        {
            var result = new List<DynamicParameter>();
            foreach (var dbParameterMap in statementMap.DbParameters)
            {
                if (dbParameterMap.Direction.IndexOf("Input") < 0 || DatabaseMapper.IsFilterParameter(statementMap, dbParameterMap.Name) == true)
                {
                    continue;
                }

                var dynamicParameter = ApplySourceParameter(dbParameterMap, GetDbParameterMap(dbParameterMap.Name, queryObject.Parameters), queryObject.Parameters);
                var value = dynamicParameter?.Value.ToStringSafe();
                if (string.IsNullOrWhiteSpace(value) == true)
                {
                    var defaultValue = dbParameterMap.DefaultValue;
                    if (string.IsNullOrWhiteSpace(defaultValue) == true || defaultValue.StartsWith('@') == true || defaultValue.Equals("NULL", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        continue;
                    }

                    value = defaultValue;
                }

                result.Add(new DynamicParameter
                {
                    ParameterName = GetParameterName(dbParameterMap.Name),
                    Value = value,
                    DbType = string.IsNullOrWhiteSpace(dbParameterMap.DbType) == true ? "String" : dbParameterMap.DbType,
                    Length = dbParameterMap.Length
                });
            }

            return result;
        }

        private static dynamic? CreateDynamicParameters(DataProviders databaseProvider, StatementMap statementMap)
        {
            dynamic? dynamicParameters = null;
            if (statementMap.NativeDataClient == true)
            {
                switch (databaseProvider)
                {
                    case DataProviders.SqlServer:
                        dynamicParameters = new SqlServerDynamicParameters();
                        break;
                    case DataProviders.Oracle:
                        dynamicParameters = new OracleDynamicParameters();
                        break;
                    case DataProviders.MySQL:
                        dynamicParameters = new MySqlDynamicParameters();
                        break;
                    case DataProviders.PostgreSQL:
                        dynamicParameters = new NpgsqlDynamicParameters();
                        break;
                    case DataProviders.SQLite:
                        dynamicParameters = new SQLiteDynamicParameters();
                        break;
                }
            }
            else
            {
                dynamicParameters = new ProviderDynamicParameters();
            }

            return dynamicParameters;
        }

        private void SetDbParameterMapping(DatabaseFactory databaseFactory, DataProviders databaseProvider, QueryObject queryObject, StatementMap statementMap, dynamic? dynamicParameters)
        {
            if (dynamicParameters == null)
            {
                return;
            }

            SequentialIdGenerator sequentialIdGenerator = new SequentialIdGenerator();
            var dbParameterMaps = statementMap.DbParameters;
            foreach (var dbParameterMap in dbParameterMaps)
            {
                if (DatabaseMapper.IsFilterParameter(statementMap, dbParameterMap.Name))
                {
                    continue;
                }
                if (dbParameterMap.Direction.IndexOf("Input") > -1)
                {
                    var dynamicParameter = GetDbParameterMap(dbParameterMap.Name, queryObject.Parameters);
                    dynamicParameter = ApplySourceParameter(dbParameterMap, dynamicParameter, queryObject.Parameters);
                    if (dynamicParameter == null && dbParameterMap.DefaultValue.Equals("NULL", StringComparison.CurrentCultureIgnoreCase))
                    {
                        continue;
                    }

                    if (dynamicParameter == null || string.IsNullOrWhiteSpace(dynamicParameter.Value.ToStringSafe()) == true)
                    {
                        dynamicParameter ??= new DynamicParameter
                        {
                            ParameterName = GetParameterName(dbParameterMap.Name),
                            Length = dbParameterMap.Length,
                            DbType = dbParameterMap.DbType
                        };

                        dynamicParameter.Value = dbParameterMap.DefaultValue switch
                        {
                            "@SUID" => sequentialIdGenerator.NewId().ToString("N"),
                            "@GUID" => Guid.NewGuid(),
                            "@NOW" => DateTime.Now,
                            "@UTCNOW" => DateTime.UtcNow,
                            "@TRUE" => true,
                            "@FALSE" => false,
                            "@DBNULL" => DBNull.Value,
                            "NULL" => "",
                            _ => dbParameterMap.DefaultValue,
                        };
                    }

                    if (statementMap.NativeDataClient == true)
                    {
                        dynamic? dynamicValue = null;
                        dynamic? dynamicDbType = null;
                        switch (databaseProvider)
                        {
                            case DataProviders.SqlServer:
                                dynamicDbType = Enum.Parse<SqlDbType>(string.IsNullOrWhiteSpace(dbParameterMap.DbType) ? dynamicParameter.DbType : dbParameterMap.DbType);
                                dynamicValue = dynamicParameter.Value;
                                break;
                            case DataProviders.Oracle:
                                dynamicDbType = Enum.Parse<OracleDbType>(string.IsNullOrWhiteSpace(dbParameterMap.DbType) ? dynamicParameter.DbType : dbParameterMap.DbType);
                                if (dynamicDbType == OracleDbType.Clob)
                                {
                                    var oracleClobParameter = new OracleClobParameter(dynamicParameter.Value);
                                    if (databaseFactory.Connection != null && databaseFactory.Connection.IsConnectionOpen() == false)
                                    {
                                        databaseFactory.Connection.EnsureOpen();
                                    }
                                    dynamicValue = oracleClobParameter.GetClobValue(databaseFactory.Connection);
                                }
                                else
                                {
                                    dynamicValue = dynamicParameter.Value;
                                }
                                break;
                            case DataProviders.MySQL:
                                dynamicDbType = Enum.Parse<MySqlDbType>(string.IsNullOrWhiteSpace(dbParameterMap.DbType) ? dynamicParameter.DbType : dbParameterMap.DbType);
                                dynamicValue = dynamicParameter.Value;
                                break;
                            case DataProviders.PostgreSQL:
                                dynamicDbType = Enum.Parse<NpgsqlDbType>(string.IsNullOrWhiteSpace(dbParameterMap.DbType) ? dynamicParameter.DbType : dbParameterMap.DbType);
                                dynamicValue = dynamicParameter.Value;
                                break;
                            case DataProviders.SQLite:
                                dynamicDbType = Enum.Parse<DbType>(string.IsNullOrWhiteSpace(dbParameterMap.DbType) ? dynamicParameter.DbType : dbParameterMap.DbType);
                                dynamicValue = dynamicParameter.Value;
                                break;
                        }

                        dynamicParameters.Add(
                            dynamicParameter.ParameterName,
                            dynamicValue ?? DBNull.Value,
                            dynamicDbType,
                            Enum.Parse<ParameterDirection>(dbParameterMap.Direction),
                            dbParameterMap.Length <= 0 ? -1 : dbParameterMap.Length
                        );
                    }
                    else
                    {
                        var dynamicDbType = Enum.Parse<DbType>(string.IsNullOrWhiteSpace(dbParameterMap.DbType) ? dynamicParameter.DbType : dbParameterMap.DbType);

                        if (dynamicDbType == DbType.String)
                        {
                            if (dynamicParameter.Value == null)
                            {
                                if (dbParameterMap.DefaultValue == "NULL")
                                {
                                    dynamicParameter.Value = DBNull.Value;
                                }
                                else if (!string.IsNullOrWhiteSpace(dbParameterMap.DefaultValue))
                                {
                                    dynamicParameter.Value = dbParameterMap.DefaultValue;
                                }
                                else
                                {
                                    dynamicParameter.Value = "";
                                }
                            }
                        }
                        else
                        {
                            if (dynamicParameter.Value == null || dynamicParameter.Value.ToStringSafe() == "")
                            {
                                if (dbParameterMap.DefaultValue == "NULL")
                                {
                                    dynamicParameter.Value = DBNull.Value;
                                }
                                else if (!string.IsNullOrWhiteSpace(dbParameterMap.DefaultValue))
                                {
                                    dynamicParameter.Value = dbParameterMap.DefaultValue;
                                }
                            }
                        }

                        var isTransformed = TransformValue(dbParameterMap, dynamicParameter);
                        if (isTransformed == false)
                        {
                            dynamicParameters.Add(
                                dynamicParameter.ParameterName,
                                dynamicParameter.Value,
                                dynamicDbType,
                                Enum.Parse<ParameterDirection>(dbParameterMap.Direction),
                                dbParameterMap.Length <= 0 ? -1 : dbParameterMap.Length
                            );
                        }
                    }
                }
                else
                {
                    if (statementMap.NativeDataClient == true)
                    {
                        dynamic? dynamicDbType = null;
                        switch (databaseProvider)
                        {
                            case DataProviders.SqlServer:
                                dynamicDbType = Enum.Parse<SqlDbType>(dbParameterMap.DbType);
                                break;
                            case DataProviders.Oracle:
                                dynamicDbType = Enum.Parse<OracleDbType>(dbParameterMap.DbType);
                                break;
                            case DataProviders.MySQL:
                                dynamicDbType = Enum.Parse<MySqlDbType>(dbParameterMap.DbType);
                                break;
                            case DataProviders.PostgreSQL:
                                dynamicDbType = Enum.Parse<NpgsqlDbType>(dbParameterMap.DbType);
                                break;
                            case DataProviders.SQLite:
                                dynamicDbType = Enum.Parse<DbType>(dbParameterMap.DbType);
                                break;
                        }

                        dynamicParameters.Add(
                            GetParameterName(dbParameterMap.Name),
                            null,
                            dynamicDbType,
                            Enum.Parse<ParameterDirection>(dbParameterMap.Direction),
                            dbParameterMap.Length <= 0 ? -1 : dbParameterMap.Length
                        );
                    }
                    else
                    {
                        var dynamicDbType = Enum.Parse<DbType>(dbParameterMap.DbType);

                        dynamicParameters.Add(
                            GetParameterName(dbParameterMap.Name),
                            null,
                            dynamicDbType,
                            Enum.Parse<ParameterDirection>(dbParameterMap.Direction),
                            dbParameterMap.Length <= 0 ? -1 : dbParameterMap.Length
                        );
                    }
                }
            }
        }

        private bool TransformValue(DbParameterMap dbParameterMap, DynamicParameter dynamicParameter)
        {
            var isTransformed = false;
            var transformParts = dbParameterMap.Transform.Split('|');
            var transformCommand = transformParts[0];

            try
            {

                switch (transformCommand)
                {
                    case "@FOREACH":
                        var jsonArrayString = JsonConvert.SerializeObject(dynamicParameter.Value.ToStringSafe().Split(','));
                        dynamicParameter.Value = JArray.Parse(jsonArrayString);
                        isTransformed = true;
                        break;
                    case "@LOWER":
                        dynamicParameter.Value = dynamicParameter.Value.ToStringSafe().ToLower();
                        break;
                    case "@UPPER":
                        dynamicParameter.Value = dynamicParameter.Value.ToStringSafe().ToUpper();
                        break;
                    case "@STRING2DATETIME":
                        var datetimeString = dynamicParameter.Value.ToStringSafe();

                        if (transformParts.Length >= 2)
                        {
                            var format = transformParts[1];
                            if (DateTime.TryParseExact(datetimeString, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedExact))
                            {
                                dynamicParameter.Value = parsedExact;
                            }
                            else
                            {
                                dynamicParameter.Value = null;
                            }
                        }
                        else
                        {
                            if (DateTime.TryParse(datetimeString, out var parsedDefault))
                            {
                                dynamicParameter.Value = parsedDefault;
                            }
                            else
                            {
                                dynamicParameter.Value = null;
                            }
                        }
                        break;
                    case "@DATETIME2STRING":
                        if (transformParts.Length >= 2)
                        {
                            var format = transformParts[1];
                            if (DateTime.TryParse(dynamicParameter.Value.ToStringSafe(), out var parsedDateTime))
                            {
                                dynamicParameter.Value = parsedDateTime.ToString(format);
                            }
                            else
                            {
                                dynamicParameter.Value = "";
                            }
                        }
                        break;
                    case "@SUBSTRING":
                        if (transformParts.Length >= 3)
                        {
                            if (int.TryParse(transformParts[1], out var startIndex) == true &&
                                int.TryParse(transformParts[2], out var length) == true)
                            {
                                var sourceString = dynamicParameter.Value.ToStringSafe();
                                dynamicParameter.Value = sourceString.Length > startIndex ?
                                    sourceString.SubstringSafe(startIndex, Math.Min(length, sourceString.Length - startIndex)) : "";
                            }
                        }
                        break;

                    case "@SUBSTRING_START":
                        if (transformParts.Length >= 2)
                        {
                            if (int.TryParse(transformParts[1], out var startIndex) == true)
                            {
                                var sourceString = dynamicParameter.Value.ToStringSafe();
                                dynamicParameter.Value = sourceString.Length > startIndex ? sourceString.SubstringSafe(startIndex) : "";
                            }
                        }
                        break;

                    case "@REPLACE":
                        if (transformParts.Length >= 3)
                        {
                            var oldValue = transformParts[1];
                            var newValue = transformParts[2];
                            dynamicParameter.Value = dynamicParameter.Value.ToStringSafe().Replace(oldValue, newValue);
                        }
                        break;

                    case "@REPLACE_REGEX":
                        if (transformParts.Length >= 3)
                        {
                            var pattern = transformParts[1];
                            var replacement = transformParts[2];
                            dynamicParameter.Value = Regex.Replace(dynamicParameter.Value.ToStringSafe(), pattern, replacement);
                        }
                        break;

                    case "@CONTAINS":
                        if (transformParts.Length >= 2)
                        {
                            var searchString = transformParts[1];
                            dynamicParameter.Value = dynamicParameter.Value.ToStringSafe().Contains(searchString);
                        }
                        break;

                    case "@STARTS_WITH":
                        if (transformParts.Length >= 2)
                        {
                            var prefix = transformParts[1];
                            dynamicParameter.Value = dynamicParameter.Value.ToStringSafe().StartsWith(prefix);
                        }
                        break;

                    case "@ENDS_WITH":
                        if (transformParts.Length >= 2)
                        {
                            var suffix = transformParts[1];
                            dynamicParameter.Value = dynamicParameter.Value.ToStringSafe().EndsWith(suffix);
                        }
                        break;

                    case "@PADLEFT":
                        if (transformParts.Length >= 3)
                        {
                            if (int.TryParse(transformParts[1], out var totalWidth) == true)
                            {
                                var paddingChar = transformParts[2].Length > 0 ? transformParts[2][0] : ' ';
                                dynamicParameter.Value = dynamicParameter.Value.ToStringSafe().PadLeft(totalWidth, paddingChar);
                            }
                        }
                        break;

                    case "@PADRIGHT":
                        if (transformParts.Length >= 3)
                        {
                            if (int.TryParse(transformParts[1], out var totalWidth) == true)
                            {
                                var paddingChar = transformParts[2].Length > 0 ? transformParts[2][0] : ' ';
                                dynamicParameter.Value = dynamicParameter.Value.ToStringSafe().PadRight(totalWidth, paddingChar);
                            }
                        }
                        break;

                    case "@SPLIT_CUSTOM":
                        if (transformParts.Length >= 2)
                        {
                            var delimiter = transformParts[1];
                            dynamicParameter.Value = dynamicParameter.Value.ToStringSafe().Split(new string[] { delimiter }, StringSplitOptions.None);
                        }
                        break;

                    case "@JOIN_CUSTOM":
                        if (dynamicParameter.Value != null && transformParts.Length >= 2)
                        {
                            var separator = transformParts[1];
                            dynamicParameter.Value = string.Join(separator, (IEnumerable<object>)dynamicParameter.Value);
                        }
                        break;

                    case "@DEFAULT_IF_NULL":
                        if (transformParts.Length >= 2)
                        {
                            var defaultValue = transformParts[1];
                            dynamicParameter.Value ??= defaultValue;
                        }
                        break;

                    case "@DEFAULT_IF_EMPTY":
                        if (transformParts.Length >= 2)
                        {
                            var defaultValue = transformParts[1];
                            dynamicParameter.Value = string.IsNullOrWhiteSpace(dynamicParameter.Value.ToStringSafe()) ? defaultValue : dynamicParameter.Value;
                        }
                        break;

                    case "@DEFAULT_IF_WHITESPACE":
                        if (transformParts.Length >= 2)
                        {
                            var defaultValue = transformParts[1];
                            dynamicParameter.Value = string.IsNullOrWhiteSpace(dynamicParameter.Value.ToStringSafe()) ? defaultValue : dynamicParameter.Value;
                        }
                        break;

                    case "@ROUND_DECIMAL":
                        if (transformParts.Length >= 2)
                        {
                            if (int.TryParse(transformParts[1], out var decimals) == true &&
                                double.TryParse(dynamicParameter.Value.ToStringSafe(), out var number) == true)
                            {
                                dynamicParameter.Value = Math.Round(number, decimals);
                            }
                        }
                        break;

                    case "@FORMAT_NUMBER":
                        if (transformParts.Length >= 2)
                        {
                            var format = transformParts[1];
                            if (double.TryParse(dynamicParameter.Value.ToStringSafe(), out var number) == true)
                            {
                                dynamicParameter.Value = number.ToString(format);
                            }
                        }
                        break;

                    case "@FORMAT_DATETIME":
                        if (transformParts.Length >= 2)
                        {
                            var format = transformParts[1];
                            dynamicParameter.Value = dynamicParameter.Value == null ? null : ((DateTime)dynamicParameter.Value).ToString(format);
                        }
                        break;

                    case "@ADD_DAYS":
                        if (transformParts.Length >= 2)
                        {
                            if (int.TryParse(transformParts[1], out var days) == true && dynamicParameter.Value is DateTime dateTime)
                            {
                                dynamicParameter.Value = dateTime.AddDays(days);
                            }
                        }
                        break;

                    case "@ADD_HOURS":
                        if (transformParts.Length >= 2)
                        {
                            if (int.TryParse(transformParts[1], out var hours) == true && dynamicParameter.Value is DateTime dateTime)
                            {
                                dynamicParameter.Value = dateTime.AddHours(hours);
                            }
                        }
                        break;

                    case "@ADD_MINUTES":
                        if (transformParts.Length >= 2)
                        {
                            if (int.TryParse(transformParts[1], out var minutes) == true && dynamicParameter.Value is DateTime dateTime)
                            {
                                dynamicParameter.Value = dateTime.AddMinutes(minutes);
                            }
                        }
                        break;

                    case "@RANDOM_STRING":
                        if (transformParts.Length >= 2)
                        {
                            if (int.TryParse(transformParts[1], out var length) == true && length > 0)
                            {
                                var characters = transformParts.Length >= 3 && string.IsNullOrEmpty(transformParts[2]) == false ? transformParts[2] : "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

                                var random = new Random();
                                var result = new StringBuilder(length);
                                for (var i = 0; i < length; i++)
                                {
                                    result.Append(characters[random.Next(characters.Length)]);
                                }
                                dynamicParameter.Value = result.ToString();
                            }
                        }
                        break;

                    case "@RANDOM_NUMBER":
                        if (transformParts.Length >= 3)
                        {
                            if (int.TryParse(transformParts[1], out var min) == true &&
                                int.TryParse(transformParts[2], out var max) == true &&
                                min <= max)
                            {
                                dynamicParameter.Value = new Random().Next(min, max + 1);
                            }
                        }
                        else
                        {
                            dynamicParameter.Value = new Random().Next();
                        }
                        break;

                    case "@ARRAY_SLICE":
                        if (dynamicParameter.Value != null && transformParts.Length >= 3)
                        {
                            if (int.TryParse(transformParts[1], out var startIndex) == true &&
                                int.TryParse(transformParts[2], out var count) == true &&
                                dynamicParameter.Value is IEnumerable<object> values)
                            {
                                var array = values.ToArray();
                                dynamicParameter.Value = array.Skip(startIndex).Take(count).ToArray();
                            }
                        }
                        break;

                    case "@ARRAY_SKIP":
                        if (dynamicParameter.Value != null && transformParts.Length >= 2)
                        {
                            if (int.TryParse(transformParts[1], out var count) == true && dynamicParameter.Value is IEnumerable<object> values)
                            {
                                dynamicParameter.Value = values.Skip(count).ToArray();
                            }
                        }
                        break;

                    case "@ARRAY_TAKE":
                        if (dynamicParameter.Value != null && transformParts.Length >= 2)
                        {
                            if (int.TryParse(transformParts[1], out var count) == true && dynamicParameter.Value is IEnumerable<object> values)
                            {
                                dynamicParameter.Value = values.Take(count).ToArray();
                            }
                        }
                        break;

                    case "@ARRAY_ELEMENT":
                        if (dynamicParameter.Value != null && transformParts.Length >= 2)
                        {
                            if (int.TryParse(transformParts[1], out var index) == true && dynamicParameter.Value is IEnumerable<object> values)
                            {
                                var array = values.ToArray();
                                dynamicParameter.Value = index >= 0 && index < array.Length ? array[index] : null;
                            }
                        }
                        break;

                    case "@CLAMP":
                        if (transformParts.Length >= 3)
                        {
                            if (double.TryParse(transformParts[1], out var min) == true &&
                                double.TryParse(transformParts[2], out var max) == true &&
                                double.TryParse(dynamicParameter.Value.ToStringSafe(), out var value) == true)
                            {
                                dynamicParameter.Value = Math.Max(min, Math.Min(max, value));
                            }
                        }
                        break;

                    case "@MULTIPLY":
                        if (transformParts.Length >= 2)
                        {
                            if (double.TryParse(transformParts[1], out var factor) == true &&
                                double.TryParse(dynamicParameter.Value.ToStringSafe(), out var value) == true)
                            {
                                dynamicParameter.Value = value * factor;
                            }
                        }
                        break;

                    case "@ADD":
                        if (transformParts.Length >= 2)
                        {
                            if (double.TryParse(transformParts[1], out var addValue) == true &&
                                double.TryParse(dynamicParameter.Value.ToStringSafe(), out var value) == true)
                            {
                                dynamicParameter.Value = value + addValue;
                            }
                        }
                        break;

                    case "@PERCENTAGE":
                        if (transformParts.Length >= 3)
                        {
                            if (double.TryParse(transformParts[1], out var total) == true &&
                                int.TryParse(transformParts[2], out var decimals) == true &&
                                total != 0 &&
                                double.TryParse(dynamicParameter.Value.ToStringSafe(), out var value) == true)
                            {
                                var percentage = (value / total) * 100;
                                dynamicParameter.Value = Math.Round(percentage, decimals);
                            }
                        }
                        break;

                    case "@REGEX_MATCH":
                        if (transformParts.Length >= 2)
                        {
                            var pattern = transformParts[1];
                            var match = Regex.Match(dynamicParameter.Value.ToStringSafe(), pattern);
                            dynamicParameter.Value = match.Success ? match.Value : "";
                        }
                        break;

                    case "@REGEX_EXTRACT":
                        if (transformParts.Length >= 3)
                        {
                            var pattern = transformParts[1];
                            if (int.TryParse(transformParts[2], out var groupIndex) == true)
                            {
                                var match = Regex.Match(dynamicParameter.Value.ToStringSafe(), pattern);
                                dynamicParameter.Value = match.Success && match.Groups.Count > groupIndex ? match.Groups[groupIndex].Value : "";
                            }
                        }
                        break;

                    default:
                        break;
                }
            }
            catch (Exception exception)
            {
                logger.Warning("[{LogCategory}] [{ParameterName}] " + $"transformCommand: {transformCommand}: {exception.ToMessage()}", "QueryDataClient/TransformValue", dynamicParameter.ParameterName);
            }

            return isTransformed;
        }

        private static void PretreatmentAddParameter(DataProviders databaseProvider, StatementMap statementMap, dynamic? dynamicParameters, DataRow rowItem, DataColumn item)
        {
            if (dynamicParameters == null)
            {
                return;
            }

            if (statementMap.NativeDataClient == true)
            {
                dynamic? dynamicDbType = null;
                switch (databaseProvider)
                {
                    case DataProviders.SqlServer:
                        dynamicDbType = Enum.Parse<SqlDbType>(GetProviderDbType(item, databaseProvider));
                        break;
                    case DataProviders.Oracle:
                        dynamicDbType = Enum.Parse<OracleDbType>(GetProviderDbType(item, databaseProvider));
                        break;
                    case DataProviders.MySQL:
                        dynamicDbType = Enum.Parse<MySqlDbType>(GetProviderDbType(item, databaseProvider));
                        break;
                    case DataProviders.PostgreSQL:
                        dynamicDbType = Enum.Parse<NpgsqlDbType>(GetProviderDbType(item, databaseProvider));
                        break;
                    case DataProviders.SQLite:
                        dynamicDbType = Enum.Parse<DbType>(GetProviderDbType(item, databaseProvider));
                        break;
                }

                dynamicParameters.Add(
                    item.ColumnName,
                    rowItem[item.ColumnName],
                    dynamicDbType,
                    ParameterDirection.Input,
                    item.MaxLength
                );
            }
            else
            {
                var dynamicDbType = Enum.Parse<DbType>(GetProviderDbType(item));

                dynamicParameters.Add(
                    item.ColumnName,
                    rowItem[item.ColumnName],
                    dynamicDbType,
                    ParameterDirection.Input,
                    item.MaxLength
                );
            }
        }

        private static Tuple<string, DataProviders, string>? GetConnectionInfomation(QueryObject queryObject, string applicationID, string projectID, string dataSourceID)
        {
            Tuple<string, DataProviders, string>? result = null;
            if (!string.IsNullOrWhiteSpace(dataSourceID))
            {
                var dataSourceMap = DatabaseMapper.GetDataSourceMap(queryObject, applicationID, projectID, dataSourceID);
                if (dataSourceMap != null)
                {
                    result = new Tuple<string, DataProviders, string>(dataSourceMap.ConnectionString, dataSourceMap.DataProvider, dataSourceMap.TransactionIsolationLevel);
                }
            }

            return result;
        }

        private static void CloseDatabaseFactory(DatabaseFactory? databaseFactory, bool isTransaction)
        {
            if (databaseFactory != null)
            {
                if (isTransaction == true)
                {
                    databaseFactory.RollbackTransaction();
                }

                if (databaseFactory.Connection != null && databaseFactory.Connection.IsConnectionOpen() == true)
                {
                    databaseFactory.Connection.Close();
                }

                databaseFactory.Dispose();
            }
        }

        private static void CommitTransactions(List<DatabaseTransactionObjects> databaseTransactionObjects)
        {
            var committedCount = 0;
            foreach (var databaseTransactionObject in databaseTransactionObjects)
            {
                try
                {
                    databaseTransactionObject.ConnectionFactory?.CommitTransaction();
                    if (databaseTransactionObject.ConnectionFactory != null)
                    {
                        committedCount++;
                    }
                }
                catch (Exception exception)
                {
                    Log.Error(exception, $"명령 커밋 중 오류: {exception.Message}");

                    var message = $"커밋 실패 - {exception.Message}";
                    if (committedCount > 0)
                    {
                        message += $" (데이터 원본 {committedCount}개는 이미 커밋됨)";
                    }

                    throw new InvalidOperationException(message, exception);
                }
            }
        }

        private static void RollbackTransactions(List<DatabaseTransactionObjects> databaseTransactionObjects)
        {
            foreach (var databaseTransactionObject in databaseTransactionObjects)
            {
                try
                {
                    databaseTransactionObject.ConnectionFactory?.RollbackTransaction();
                }
                catch (Exception exception)
                {
                    Log.Error(exception, $"명령 롤백 중 오류: {exception.Message}");
                }
            }
        }

        private static void CloseDatabaseConnections(List<DatabaseTransactionObjects> databaseTransactionObjects)
        {
            foreach (var databaseTransactionObject in databaseTransactionObjects)
            {
                try
                {
                    if (databaseTransactionObject.ConnectionFactory?.Connection?.IsConnectionOpen() == true)
                    {
                        databaseTransactionObject.ConnectionFactory?.Connection.Close();
                    }
                    databaseTransactionObject.ConnectionFactory?.Dispose();
                }
                catch (Exception exception)
                {
                    Log.Error(exception, $"연결 종료 중 오류: {exception.Message}");
                }
            }
        }

        internal static DatabaseTransactionObjects CreateDatabaseTransactionFactory(DynamicRequest request, List<DatabaseTransactionObjects> databaseTransactionObjects, KeyValuePair<string, TransactionDynamicObjects> transactionDynamicObject, StatementMap statementMap, DataProviders databaseProvider, bool forceTransaction = false)
        {
            var connectionString = transactionDynamicObject.Value.ConnectionString.ToStringSafe();
            var connectionKey = string.Concat(databaseProvider, "|", connectionString);
            var result = databaseTransactionObjects.FirstOrDefault(item => item.ConnectionKey == connectionKey);
            if (result == null)
            {
                var connectionFactory = new DatabaseFactory(connectionString, databaseProvider);
                DbTransaction? databaseTransaction = null;

                if (request.IsTransaction == true || forceTransaction == true)
                {
                    var isolationLevel = string.IsNullOrWhiteSpace(statementMap.TransactionIsolationLevel) ? transactionDynamicObject.Value.TransactionIsolationLevel.ToStringSafe() : statementMap.TransactionIsolationLevel;
                    isolationLevel = string.IsNullOrWhiteSpace(isolationLevel) ? "ReadCommitted" : isolationLevel;
                    if (Enum.TryParse<IsolationLevel>(isolationLevel, out var transactionIsolationLevel) == true)
                    {
                        databaseTransaction = connectionFactory.BeginTransaction(transactionIsolationLevel);
                    }
                    else if (forceTransaction == true)
                    {
                        databaseTransaction = connectionFactory.BeginTransaction();
                    }
                }

                result = new DatabaseTransactionObjects()
                {
                    ConnectionKey = connectionKey,
                    DataProvider = databaseProvider,
                    ConnectionFactory = connectionFactory,
                    DatabaseTransaction = databaseTransaction
                };

                databaseTransactionObjects.Add(result);
            }

            return result;
        }

        private static bool IsEmptySql(string? parseSQL)
        {
            return string.IsNullOrWhiteSpace(parseSQL)
                || parseSQL.Replace(Environment.NewLine, string.Empty).Replace("\t", string.Empty).Trim().Length == 0;
        }

        public void Dispose()
        {
            if (this.DbConnection != null)
            {
                if (this.DbConnection.State != ConnectionState.Closed)
                {
                    this.DbConnection.Close();
                    this.DbConnection.Dispose();
                    this.DbConnection = null;
                }
            }
            GC.SuppressFinalize(this);
        }
    }
}




