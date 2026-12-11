using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using dbclient.Entity;
using dbclient.Extensions;

using HandStack.Core.ExtensionMethod;
using HandStack.Data;
using HandStack.Web.Entity;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.Message;

using Mediator;

using Newtonsoft.Json;

using Serilog;

namespace dbclient.Events
{
    public class ManagedRequest(MediatorRequest request) : IRequest<object?>
    {
        public string Method { get; set; } = request.Parameters.Get<string>("Method").ToStringSafe();

        public Dictionary<string, object>? Arguments { get; set; } = request.Parameters.Get<Dictionary<string, object>>("Arguments");
    }

    public class ManagedRequestHandler(ILogger logger) : IRequestHandler<ManagedRequest, object?>
    {
        private ILogger logger { get; } = logger;

        public ValueTask<object?> Handle(ManagedRequest managedAction, CancellationToken cancellationToken)
        {
            object? response = null;
            try
            {
                ArgumentNullException.ThrowIfNull(managedAction);

                if (managedAction.Method == "AddModuleDataSource")
                {
                    if (managedAction.Arguments != null)
                    {
                        var item = new DataSource()
                        {
                            ApplicationID = managedAction.Arguments.Get<string>("applicationID").ToStringSafe(),
                            ProjectID = managedAction.Arguments.Get<string>("projectID").ToStringSafe(),
                            DataSourceID = managedAction.Arguments.Get<string>("dataSourceID").ToStringSafe(),
                            TransactionIsolationLevel = managedAction.Arguments.Get<string>("isolationLevel").ToStringSafe(),
                            DataProvider = managedAction.Arguments.Get<string>("dataProvider").ToStringSafe(),
                            ConnectionString = managedAction.Arguments.Get<string>("connectionString").ToStringSafe(),
                            IsEncryption = managedAction.Arguments.Get<string>("isEncryption").ToStringSafe(),
                            TanantPattern = managedAction.Arguments.Get<string>("tanantPattern").ToStringSafe(),
                            TanantValue = managedAction.Arguments.Get<string>("tanantValue").ToStringSafe(),
                        };

                        lock (DatabaseMapper.DataSourceMappings)
                        {
                            try
                            {
                                var connectionString = item.ConnectionString;
                                if (item.IsEncryption.ParseBool() == true)
                                {
                                    connectionString = DatabaseMapper.DecryptConnectionString(item);
                                    if (string.IsNullOrWhiteSpace(connectionString))
                                    {
                                        Log.Logger.Error("[{LogCategory}] " + $"DataSourceID '{item.DataSourceID}' 연결 문자열 복호화 실패", "ManagedRequestHandler/AddModuleDataSource");
                                        return ValueTask.FromResult<object?>("AddModuleDataSource 오류, 연결 문자열 복호화 실패");
                                    }
                                }

                                var dataSourceMappings = DatabaseMapper.DataSourceMappings.Where(x => x.Key.DataSourceID == item.DataSourceID
                                    && x.Value.ApplicationID == item.ApplicationID).ToList();

                                for (var i = dataSourceMappings.Count; i > 0; i--)
                                {
                                    var mappingItem = dataSourceMappings[i - 1].Key;
                                    DatabaseMapper.DataSourceMappings.Remove(mappingItem);
                                }

                                var tanantMap = new DataSourceTanantKey
                                {
                                    ApplicationID = item.ApplicationID,
                                    DataSourceID = item.DataSourceID,
                                    TanantPattern = "",
                                    TanantValue = ""
                                };

                                if (DatabaseMapper.DataSourceMappings.ContainsKey(tanantMap) == false)
                                {
                                    var dataSourceMap = new DataSourceMap
                                    {
                                        ApplicationID = item.ApplicationID,
                                        ProjectListID = item.ProjectID.Split(",").Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList(),
                                        DataProvider = Enum.Parse<DataProviders>(item.DataProvider),
                                        ConnectionString = connectionString,
                                        TransactionIsolationLevel = string.IsNullOrWhiteSpace(item.TransactionIsolationLevel) ? "ReadCommitted" : item.TransactionIsolationLevel
                                    };

                                    if (DatabaseMapper.DataSourceMappings.ContainsKey(tanantMap) == false)
                                    {
                                        DatabaseMapper.DataSourceMappings.Add(tanantMap, dataSourceMap, TimeSpan.FromDays(36500));
                                    }
                                }
                                else
                                {
                                    Log.Logger.Error("[{LogCategory}] " + $"DataSourceMappings {JsonConvert.SerializeObject(item)} 등록 실패", "ManagedRequestHandler/AddModuleDataSource");
                                    response = "AddModuleDataSource 오류, 요청값 확인 필요";
                                }
                            }
                            catch (Exception exception)
                            {
                                Log.Logger.Error("[{LogCategory}] " + $"DataSourceMappings {JsonConvert.SerializeObject(item)} 등록 실패, 오류 - {exception.ToMessage()}", "ManagedRequestHandler/AddModuleDataSource");
                            }
                        }
                    }
                }
                else
                {
                    logger.Warning("[{LogCategory}] " + $"{managedAction.Method} Method 확인 필요", "ManagedRequestHandler/Handle");
                }
            }
            catch (Exception exception)
            {
                logger.Error("[{LogCategory}] " + exception.ToMessage(), "ManagedRequestHandler/Handle");
            }

            return ValueTask.FromResult(response);
        }
    }
}

