using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Dynamic;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.Entity;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.Contract;
using HandStack.Web.MessageContract.DataObject;
using HandStack.Web.MessageContract.Enumeration;
using HandStack.Web.MessageContract.Message;

using Mediator;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using RestSharp;

using Serilog;

namespace HandStack.Web.ApiClient
{
    public class TransactionClient(ILogger logger, IMediator? mediator = null)
    {
        private readonly ILogger logger = logger;
        private readonly IMediator? mediator = mediator;

        private static readonly ConcurrentDictionary<string, JObject> apiServices = new(StringComparer.Ordinal);

        public bool AddFindService(string systemID, string serverType)
        {
            var result = false;
            try
            {
                var findID = systemID + serverType;
                if (apiServices.ContainsKey(findID) == false)
                {
                    var uri = new Uri(TransactionConfig.DiscoveryApiServerUrl + $"?systemID={systemID}&serverType={serverType}");
                    using var client = new RestClient();

                    var apiRequest = new RestRequest(uri, Method.Get);
                    apiRequest.AddHeader("Content-Type", "application/json");
                    apiRequest.AddHeader("cache-control", "no-cache");

                    apiRequest.Timeout = TimeSpan.FromMilliseconds(TransactionConfig.TransactionTimeout);
                    var apiResponse = client.Execute<TransactionResponse>(apiRequest, Method.Get);

                    if (apiResponse.ResponseStatus == ResponseStatus.Completed)
                    {
                        var content = apiResponse.Content;
                        if (content != null)
                        {
                            var apiService = JObject.Parse(content);
                            if (apiService != null)
                            {
                                var exception = apiService["ExceptionText"];
                                var exceptionText = exception == null ? "" : exception.ToString();
                                if (string.IsNullOrWhiteSpace(exceptionText))
                                {
                                    result = apiServices.TryAdd(findID, apiService) || apiServices.ContainsKey(findID);
                                }
                            }
                            else
                            {
                                logger.Error($"systemID: {systemID}, serverType: {serverType} AddFindService 오류: {apiResponse.Content}");
                            }
                        }
                        else
                        {
                            logger.Error($"systemID: {systemID}, serverType: {serverType} AddFindService 오류: {uri}");
                        }
                    }
                }
                else
                {
                    result = true;
                }
            }
            catch (Exception exception)
            {
                logger.Error(exception, $"systemID: {systemID}, serverType: {serverType} AddFindService 오류");
            }

            return result;
        }

        public bool AddApiService(string systemID, string serverType, JObject apiService)
        {
            var result = false;
            try
            {
                var findID = systemID + serverType;
                result = apiServices.TryAdd(findID, apiService) || apiServices.ContainsKey(findID);
            }
            catch (Exception exception)
            {
                logger.Error(exception, $"systemID: {systemID}, serverType: {serverType} AddApiService 오류");
            }

            return result;
        }

        public async Task<Dictionary<string, JToken>> TransactionDirect(string businessServerUrl, TransactionClientObject transactionObject, string moduleID = "", string pathName = "")
        {
            return await TransactionDirect(businessServerUrl, transactionObject, null, moduleID, pathName);
        }

        public async Task<Dictionary<string, JToken>> TransactionDirect(string businessServerUrl, TransactionClientObject transactionObject, IReadOnlyDictionary<string, string>? headers, string moduleID = "", string pathName = "")
        {
            dynamic hasException = new ExpandoObject();
            var result = new Dictionary<string, JToken>();
            try
            {
                ArgumentNullException.ThrowIfNull(transactionObject);

                transactionObject.ReturnType = string.IsNullOrWhiteSpace(transactionObject.ReturnType) ? "Json" : transactionObject.ReturnType;

                if (transactionObject.InputsItemCount.Count == 0)
                {
                    transactionObject.InputsItemCount.Add(transactionObject.Inputs.Count);
                }

                var requestID = GetRequestID(transactionObject);
                transactionObject.RequestID = requestID;

                var transactionRequest = CreateTransactionRequest("SYN", transactionObject, moduleID, pathName);
                using var client = new RestClient();

                if (!string.IsNullOrWhiteSpace(GlobalConfiguration.FindGlobalIDServer))
                {
                    var idRequest = new RestRequest(GlobalConfiguration.FindGlobalIDServer, Method.Post);
                    idRequest.AddStringBody(JsonConvert.SerializeObject(new
                    {
                        applicationID = transactionObject.ProgramID,
                        projectID = transactionObject.BusinessID,
                        transactionID = transactionObject.TransactionID,
                        serviceID = transactionObject.FunctionID,
                        screenID = transactionObject.ScreenID,
                        tokenID = TransactionConfig.Program.ClientTokenID.SubstringSafe(0, 6).PadLeft(6, '0')
                    }), DataFormat.Json);
                    idRequest.AddHeader("Content-Type", "application/json");
                    idRequest.AddHeader("cache-control", "no-cache");
                    var idResponse = await client.ExecuteAsync<string>(idRequest);
                    var globalID = idResponse.Data;
                    if (!string.IsNullOrWhiteSpace(globalID))
                    {
                        transactionRequest.Transaction.GlobalID = globalID;
                    }
                }

                ArgumentNullException.ThrowIfNull(businessServerUrl);
                if (businessServerUrl.IndexOf("event://") > -1)
                {
                    TransactionResponse? transactionResponse = null;
                    var moduleEventName = businessServerUrl.Replace("event://", "");
                    var type = Assembly.Load(moduleEventName.Split(".")[0])?.GetType(moduleEventName);
                    if (type != null)
                    {
                        var instance = Activator.CreateInstance(type, transactionRequest);
                        if (instance == null)
                        {
                            transactionResponse = new TransactionResponse
                            {
                                ExceptionText = $"moduleEventName: {moduleEventName} 확인 필요"
                            };
                        }
                        else
                        {
                            var eventResponse = mediator == null ? null : await mediator.Send(instance);
                            if (eventResponse != null)
                            {
                                transactionResponse = JsonConvert.DeserializeObject<TransactionResponse>(JsonConvert.SerializeObject(eventResponse));
                            }
                            else
                            {
                                transactionResponse = new TransactionResponse
                                {
                                    ExceptionText = $"moduleEventName: {moduleEventName} 확인 필요"
                                };
                            }
                        }
                    }
                    else
                    {
                        transactionResponse = new TransactionResponse
                        {
                            ExceptionText = $"moduleEventName: {moduleEventName} 확인 필요"
                        };
                    }

                    if (transactionResponse != null && transactionResponse.Acknowledge == AcknowledgeType.Success)
                    {
                        if (transactionResponse.Result.DataSet != null && transactionResponse.Result.DataSet.Count > 0)
                        {
                            foreach (var item in transactionResponse.Result.DataSet)
                            {
                                try
                                {
                                    if (item.Value is JToken)
                                    {
                                        result.Add(item.FieldID, (JToken)item.Value);
                                    }
                                    else if (item.Value != null)
                                    {
                                        result.Add(item.FieldID, JToken.FromObject(item.Value));
                                    }
                                    else
                                    {
                                        result.Add(item.FieldID, JToken.FromObject(""));
                                    }
                                }
                                catch (Exception exception)
                                {
                                    result.Clear();
                                    hasException.ErrorMessage = $"Ok|Completed|{string.Concat(item.FieldID, " ", exception.Message)}";
                                    result.Add("HasException", JObject.FromObject(hasException));
                                    break;
                                }
                            }
                        }
                    }
                    else
                    {
                        hasException.ErrorMessage = $"Ok|Completed|{string.Concat("응답 오류 - ", moduleEventName)}";
                        result.Add("HasException", JObject.FromObject(hasException));
                    }
                }
                else
                {
                    var restRequest = new RestRequest(businessServerUrl, Method.Post);
                    restRequest.AddStringBody(JsonConvert.SerializeObject(transactionRequest), DataFormat.Json);

                    AddTransactionHeaders(restRequest, headers);

                    var restResponse = await client.ExecuteAsync(restRequest);
                    if (restResponse != null && restResponse.StatusCode != HttpStatusCode.NotFound && restResponse.ResponseStatus == ResponseStatus.Completed)
                    {
                        var content = restResponse.Content;
                        if (content != null)
                        {
                            var transactionResponse = JsonConvert.DeserializeObject<TransactionResponse>(content);

                            if (transactionResponse != null && transactionResponse.Acknowledge == AcknowledgeType.Success)
                            {
                                if (transactionResponse.Result.DataSet != null && transactionResponse.Result.DataSet.Count > 0)
                                {
                                    foreach (var item in transactionResponse.Result.DataSet)
                                    {
                                        try
                                        {
                                            if (item.Value is JToken)
                                            {
                                                result.Add(item.FieldID, (JToken)item.Value);
                                            }
                                            else if (item.Value != null)
                                            {
                                                result.Add(item.FieldID, JToken.FromObject(item.Value));
                                            }
                                            else
                                            {
                                                result.Add(item.FieldID, JToken.FromObject(""));
                                            }
                                        }
                                        catch (Exception exception)
                                        {
                                            result.Clear();
                                            hasException.ErrorMessage = $"Ok|Completed|{string.Concat(item.FieldID, " ", exception.Message)}";
                                            result.Add("HasException", JObject.FromObject(hasException));
                                            break;
                                        }
                                    }
                                }
                            }
                            else
                            {
                                hasException.ErrorMessage = $"Ok|Completed|{string.Concat("응답 오류 - ", content)}";
                                result.Add("HasException", JObject.FromObject(hasException));
                            }
                        }
                    }
                    else
                    {
                        if (restResponse != null)
                        {
                            var responseStatus = restResponse.ResponseStatus;
                            var statusCode = restResponse.StatusCode;

                            hasException.ErrorMessage = $"{statusCode}|{responseStatus}|{restResponse.ErrorMessage}";
                        }
                        else
                        {
                            hasException.ErrorMessage = $"{HttpStatusCode.Gone}|None|연결 오류";
                        }

                        result.Add("HasException", JObject.FromObject(hasException));
                    }
                }
            }
            catch (Exception exception)
            {
                hasException.ErrorMessage = $"{HttpStatusCode.Gone}|None|{exception.Message}";
                result.Add("HasException", JObject.FromObject(hasException));
            }

            return result;
        }

        public async Task<Dictionary<string, JToken>> TransactionDirect(string businessServerUrl, TransactionClientObject transactionObject, Action<TransactionRequest> requestAction)
        {
            return await TransactionDirect(businessServerUrl, transactionObject, requestAction, null);
        }

        public async Task<Dictionary<string, JToken>> TransactionDirect(string businessServerUrl, TransactionClientObject transactionObject, Action<TransactionRequest> requestAction, IReadOnlyDictionary<string, string>? headers)
        {
            dynamic hasException = new ExpandoObject();
            var result = new Dictionary<string, JToken>();
            try
            {
                ArgumentNullException.ThrowIfNull(transactionObject);

                transactionObject.ReturnType = string.IsNullOrWhiteSpace(transactionObject.ReturnType) ? "Json" : transactionObject.ReturnType;

                if (transactionObject.InputsItemCount.Count == 0)
                {
                    transactionObject.InputsItemCount.Add(transactionObject.Inputs.Count);
                }

                var requestID = GetRequestID(transactionObject);
                transactionObject.RequestID = requestID;

                var transactionRequest = CreateTransactionRequest("SYN", transactionObject);

                ArgumentNullException.ThrowIfNull(requestAction);
                requestAction.Invoke(transactionRequest);
                using var client = new RestClient();

                if (!string.IsNullOrWhiteSpace(GlobalConfiguration.FindGlobalIDServer))
                {
                    var idRequest = new RestRequest(GlobalConfiguration.FindGlobalIDServer, Method.Post);
                    idRequest.AddStringBody(JsonConvert.SerializeObject(new
                    {
                        applicationID = transactionObject.ProgramID,
                        projectID = transactionObject.BusinessID,
                        transactionID = transactionObject.TransactionID,
                        serviceID = transactionObject.FunctionID,
                        screenID = transactionObject.ScreenID,
                        tokenID = TransactionConfig.Program.ClientTokenID.SubstringSafe(0, 6).PadLeft(6, '0')
                    }), DataFormat.Json);
                    idRequest.AddHeader("Content-Type", "application/json");
                    idRequest.AddHeader("cache-control", "no-cache");
                    var idResponse = await client.ExecuteAsync<string>(idRequest);
                    var globalID = idResponse.Data;
                    if (!string.IsNullOrWhiteSpace(globalID))
                    {
                        transactionRequest.Transaction.GlobalID = globalID;
                    }
                }

                ArgumentNullException.ThrowIfNull(businessServerUrl);
                if (businessServerUrl.IndexOf("event://") > -1)
                {
                    TransactionResponse? transactionResponse = null;
                    var moduleEventName = businessServerUrl.Replace("event://", "");
                    var type = Assembly.Load(moduleEventName.Split(".")[0])?.GetType(moduleEventName);
                    if (type != null)
                    {
                        var instance = Activator.CreateInstance(type, transactionRequest);
                        if (instance == null)
                        {
                            transactionResponse = new TransactionResponse
                            {
                                ExceptionText = $"moduleEventName: {moduleEventName} 확인 필요"
                            };
                        }
                        else
                        {
                            var eventResponse = mediator == null ? null : await mediator.Send(instance);
                            if (eventResponse != null)
                            {
                                transactionResponse = JsonConvert.DeserializeObject<TransactionResponse>(JsonConvert.SerializeObject(eventResponse));
                            }
                            else
                            {
                                transactionResponse = new TransactionResponse
                                {
                                    ExceptionText = $"moduleEventName: {moduleEventName} 확인 필요"
                                };
                            }
                        }
                    }
                    else
                    {
                        transactionResponse = new TransactionResponse
                        {
                            ExceptionText = $"moduleEventName: {moduleEventName} 확인 필요"
                        };
                    }

                    if (transactionResponse != null && transactionResponse.Acknowledge == AcknowledgeType.Success)
                    {
                        if (transactionResponse.Result.DataSet != null && transactionResponse.Result.DataSet.Count > 0)
                        {
                            foreach (var item in transactionResponse.Result.DataSet)
                            {
                                try
                                {
                                    if (item.Value is JToken)
                                    {
                                        result.Add(item.FieldID, (JToken)item.Value);
                                    }
                                    else if (item.Value != null)
                                    {
                                        result.Add(item.FieldID, JToken.FromObject(item.Value));
                                    }
                                    else
                                    {
                                        result.Add(item.FieldID, JToken.FromObject(""));
                                    }
                                }
                                catch (Exception exception)
                                {
                                    result.Clear();
                                    hasException.ErrorMessage = $"Ok|Completed|{string.Concat(item.FieldID, " ", exception.Message)}";
                                    result.Add("HasException", JObject.FromObject(hasException));
                                    break;
                                }
                            }
                        }
                    }
                    else
                    {
                        hasException.ErrorMessage = $"Ok|Completed|{string.Concat("응답 오류 - ", moduleEventName)}";
                        result.Add("HasException", JObject.FromObject(hasException));
                    }
                }
                else
                {
                    var restRequest = new RestRequest(businessServerUrl, Method.Post);
                    restRequest.AddStringBody(JsonConvert.SerializeObject(transactionRequest), DataFormat.Json);

                    AddTransactionHeaders(restRequest, headers);

                    var restResponse = await client.ExecuteAsync(restRequest);
                    if (restResponse != null && restResponse.StatusCode != HttpStatusCode.NotFound && restResponse.ResponseStatus == ResponseStatus.Completed)
                    {
                        var content = restResponse.Content;
                        if (content != null)
                        {
                            var transactionResponse = JsonConvert.DeserializeObject<TransactionResponse>(content);

                            if (transactionResponse != null && transactionResponse.Acknowledge == AcknowledgeType.Success)
                            {
                                if (transactionResponse.Result.DataSet != null && transactionResponse.Result.DataSet.Count > 0)
                                {
                                    foreach (var item in transactionResponse.Result.DataSet)
                                    {
                                        try
                                        {
                                            if (item.Value is JToken)
                                            {
                                                result.Add(item.FieldID, (JToken)item.Value);
                                            }
                                            else if (item.Value != null)
                                            {
                                                result.Add(item.FieldID, JToken.FromObject(item.Value));
                                            }
                                            else
                                            {
                                                result.Add(item.FieldID, JToken.FromObject(""));
                                            }
                                        }
                                        catch (Exception exception)
                                        {
                                            result.Clear();
                                            hasException.ErrorMessage = $"Ok|Completed|{string.Concat(item.FieldID, " ", exception.Message)}";
                                            result.Add("HasException", JObject.FromObject(hasException));
                                            break;
                                        }
                                    }
                                }
                            }
                            else
                            {
                                hasException.ErrorMessage = $"Ok|Completed|{string.Concat("응답 오류 - ", content)}";
                                result.Add("HasException", JObject.FromObject(hasException));
                            }
                        }
                    }
                    else
                    {
                        if (restResponse != null)
                        {
                            var responseStatus = restResponse.ResponseStatus;
                            var statusCode = restResponse.StatusCode;

                            hasException.ErrorMessage = $"{statusCode}|{responseStatus}|{restResponse.ErrorMessage}";
                        }
                        else
                        {
                            hasException.ErrorMessage = $"{HttpStatusCode.Gone}|None|연결 오류";
                        }

                        result.Add("HasException", JObject.FromObject(hasException));
                    }
                }
            }
            catch (Exception exception)
            {
                hasException.ErrorMessage = $"{HttpStatusCode.Gone}|None|{exception.Message}";
                result.Add("HasException", JObject.FromObject(hasException));
            }

            return result;
        }

        private static string GetHasExceptionMessage(Dictionary<string, JToken>? transactionResult)
        {
            if (transactionResult != null && transactionResult.TryGetValue("HasException", out var hasException))
            {
                return (hasException?["ErrorMessage"]).ToStringSafe();
            }

            return string.Empty;
        }

        private static void AddTransactionHeaders(RestRequest restRequest, IReadOnlyDictionary<string, string>? headers)
        {
            restRequest.AddHeader("Content-Type", "application/json");
            restRequest.AddHeader("cache-control", "no-cache");
            restRequest.AddHeader("ClientTag", TransactionConfig.ClientTag);

            if (headers == null)
            {
                return;
            }

            foreach (var header in headers)
            {
                if (string.IsNullOrWhiteSpace(header.Key) == true)
                {
                    continue;
                }

                restRequest.AddHeader(header.Key, header.Value ?? string.Empty);
            }
        }

        private static string GetRequestID(TransactionClientObject transactionObject)
        {
            string requestID;
            var installType = TransactionConfig.Program.InstallType;
            var environment = TransactionConfig.Transaction.RunningEnvironment;
            var machineTypeID = TransactionConfig.Transaction.MachineTypeID;
            var programID = transactionObject.ProgramID.PadLeft(8, '0');
            var businessID = transactionObject.BusinessID.PadLeft(3, '0');
            var transactionID = transactionObject.TransactionID.PadLeft(6, '0');
            var functionID = transactionObject.FunctionID.PadLeft(4, '0');
            var tokenID = TransactionConfig.Program.ClientTokenID.SubstringSafe(0, 6).PadLeft(6, '0');
            var requestTime = DateTime.Now.ToString("HHmmss");

            requestID = $"{installType}{environment}{programID}{businessID}{transactionID}{functionID}{machineTypeID}{tokenID}{requestTime}";
            return requestID;
        }

        private static TransactionRequest CreateTransactionRequest(string action, TransactionClientObject transactionObject, string moduleID = "", string pathName = "")
        {
            var transactionRequest = new TransactionRequest
            {
                AccessToken = "",
                Action = action,
                Kind = transactionObject.Kind,
                ClientTag = string.Concat(TransactionConfig.Transaction.SystemID, "|", TransactionConfig.Transaction.MachineName, "|", TransactionConfig.Program.ProgramName, "|", TransactionConfig.Transaction.RunningEnvironment),
                LoadOptions = []
            };
            transactionRequest.LoadOptions.Add("encryptionType", TransactionConfig.Transaction.EncryptionType);
            transactionRequest.LoadOptions.Add("encryptionKey", TransactionConfig.Transaction.EncryptionKey);
            transactionRequest.LoadOptions.Add("platform", Environment.OSVersion.Platform.ToString());
            transactionRequest.RequestID = string.Concat(transactionObject.ProgramID, transactionObject.BusinessID, transactionObject.TransactionID, transactionObject.FunctionID, TransactionConfig.Transaction.RunningEnvironment, DateTime.Now.ToString("yyyyMMddHHmmss") + Guid.NewGuid().ToString("N").SubstringSafe(0, 6).ToUpper());
            transactionRequest.Version = TransactionConfig.Transaction.ProtocolVersion;
            transactionRequest.Environment = TransactionConfig.Transaction.RunningEnvironment;

            transactionRequest.System.ProgramID = transactionObject.ProgramID;
            transactionRequest.System.Version = TransactionConfig.Program.ProgramVersion;
            transactionRequest.System.LocaleID = TransactionConfig.Program.LanguageID;
            transactionRequest.System.HostName = TransactionConfig.Transaction.MachineName;
            transactionRequest.System.ModuleID = moduleID;
            transactionRequest.System.PathName = pathName;
            transactionRequest.System.Routes.Add(new Route()
            {
                SystemID = TransactionConfig.Transaction.SystemID,
                RequestTick = DateTimeExtensions.GetJavascriptTime()
            });

            transactionRequest.Interface.DevicePlatform = Environment.OSVersion.Platform.ToString();
            transactionRequest.Interface.InterfaceID = TransactionConfig.Transaction.MachineTypeID;
            transactionRequest.Interface.SourceIP = TransactionConfig.Program.IPAddress;
            transactionRequest.Interface.SourcePort = 0;
            transactionRequest.Interface.SourceMac = TransactionConfig.Program.MacAddress;
            transactionRequest.Interface.ConnectionType = TransactionConfig.Program.NetworkInterfaceType;
            transactionRequest.Interface.Timeout = TransactionConfig.TransactionTimeout;

            transactionRequest.Transaction.GlobalID = transactionRequest.RequestID;
            transactionRequest.Transaction.BusinessID = transactionObject.BusinessID;
            transactionRequest.Transaction.TransactionID = transactionObject.TransactionID;
            transactionRequest.Transaction.FunctionID = transactionObject.FunctionID;
            transactionRequest.Transaction.SimulationType = transactionObject.SimulationType;
            transactionRequest.Transaction.TerminalGroupID = TransactionConfig.Program.BranchCode;
            transactionRequest.Transaction.OperatorID = TransactionConfig.OperatorUser.UserID;
            transactionRequest.Transaction.ScreenID = string.IsNullOrWhiteSpace(transactionObject.ScreenID) ? transactionObject.TransactionID : transactionObject.ScreenID;
            transactionRequest.Transaction.DataFormat = TransactionConfig.Transaction.DataFormat;
            transactionRequest.Transaction.CompressionYN = TransactionConfig.Transaction.CompressionYN;
            transactionRequest.Transaction.StartTraceID = transactionObject.StartTraceID;

            transactionRequest.PayLoad.DataMapInterface = transactionObject.DataMapInterface;
            transactionRequest.PayLoad.DataMapCount = transactionObject.InputsItemCount;
            transactionRequest.PayLoad.DataMapSet = [];

            foreach (var inputs in transactionObject.Inputs)
            {
                var reqInputs = new List<DataMapItem>();
                foreach (var item in inputs)
                {
                    reqInputs.Add(new DataMapItem() { FieldID = item.prop, Value = item.val });
                }
                transactionRequest.PayLoad.DataMapSet.Add(reqInputs);
            }

            return transactionRequest;
        }

        public async Task<string?> OnewayTransactionCommandAsync(string[] transactionCommands, string globalID, string queryID, dynamic? dynamicParameters, List<ServiceParameter>? serviceParameters = null)
        {
            string? result = null;
            try
            {
                if (dynamicParameters is List<DynamicParameter>)
                {
                    ArgumentNullException.ThrowIfNull(transactionCommands);

                    var applicationID = transactionCommands[0];
                    var projectID = transactionCommands[1];
                    var transactionID = transactionCommands[2];
                    var serviceID = transactionCommands[3];

                    var transactionObject = new TransactionClientObject
                    {
                        SystemID = TransactionConfig.Transaction.SystemID,
                        ProgramID = applicationID,
                        BusinessID = projectID,
                        TransactionID = transactionID,
                        FunctionID = serviceID,
                        ScreenID = "MessageServer"
                    };

                    var inputs = new List<ServiceParameter>
                    {
                        { "GlobalID", globalID },
                        { "QueryID", queryID }
                    };

                    if (serviceParameters != null)
                    {
                        foreach (var item in serviceParameters)
                        {
                            inputs.Add(item.prop, item.val);
                        }
                    }

                    foreach (var item in dynamicParameters)
                    {
                        if (item != null)
                        {
                            if (item.ParameterName is string && item.Value is string)
                            {
                                inputs.Add((string)item.ParameterName, (string)item.Value);
                            }
                        }
                    }

                    transactionObject.Inputs.Add(inputs);

                    var transactionResult = await TransactionDirect(GlobalConfiguration.BusinessServerUrl, transactionObject);
                    result = GetHasExceptionMessage(transactionResult);
                }
            }
            catch (Exception exception)
            {
                result = exception.ToMessage();
                logger.Error("[{LogCategory}] " + $"GlobalID: {globalID}, {result}", "TransactionClient/OnewayTransactionCommand");
            }

            return result;
        }

        public string? OnewayTransactionCommand(string[] transactionCommands, string globalID, string queryID, dynamic? dynamicParameters, List<ServiceParameter>? serviceParameters = null)
        {
            string? result = null;
            try
            {
                if (dynamicParameters is List<DynamicParameter>)
                {
                    ArgumentNullException.ThrowIfNull(transactionCommands);

                    var applicationID = transactionCommands[0];
                    var projectID = transactionCommands[1];
                    var transactionID = transactionCommands[2];
                    var serviceID = transactionCommands[3];

                    var transactionObject = new TransactionClientObject
                    {
                        SystemID = TransactionConfig.Transaction.SystemID,
                        ProgramID = applicationID,
                        BusinessID = projectID,
                        TransactionID = transactionID,
                        FunctionID = serviceID,
                        ScreenID = "MessageServer"
                    };

                    var inputs = new List<ServiceParameter>
                    {
                        { "GlobalID", globalID },
                        { "QueryID", queryID }
                    };

                    if (serviceParameters != null)
                    {
                        foreach (var item in serviceParameters)
                        {
                            inputs.Add(item.prop, item.val);
                        }
                    }

                    foreach (var item in dynamicParameters)
                    {
                        if (item != null)
                        {
                            if (item.ParameterName is string && item.Value is string)
                            {
                                inputs.Add((string)item.ParameterName, (string)item.Value);
                            }
                        }
                    }

                    transactionObject.Inputs.Add(inputs);

                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var transactionResult = await TransactionDirect(GlobalConfiguration.BusinessServerUrl, transactionObject);
                            var exceptionMessage = GetHasExceptionMessage(transactionResult);
                            if (string.IsNullOrWhiteSpace(exceptionMessage) == false)
                            {
                                logger.Error("[{LogCategory}] " + $"GlobalID: {globalID}, {exceptionMessage}", "TransactionClient/OnewayTransactionCommand");
                            }
                        }
                        catch (Exception exception)
                        {
                            logger.Error("[{LogCategory}] " + $"GlobalID: {globalID}, {exception.ToMessage()}, None", "TransactionClient/OnewayTransactionCommandAsync");
                        }
                    });
                }
            }
            catch (Exception exception)
            {
                result = exception.ToMessage();
                logger.Error("[{LogCategory}] " + $"GlobalID: {globalID}, {result}", "TransactionClient/OnewayTransactionCommandAsync");
            }

            return result;
        }

        public string? FallbackTransactionCommand(string[] transactionCommands, string globalID, string queryID, dynamic? dynamicParameters)
        {
            string? result = null;
            try
            {
                if (dynamicParameters is List<DynamicParameter>)
                {
                    ArgumentNullException.ThrowIfNull(transactionCommands);

                    var applicationID = transactionCommands[0];
                    var projectID = transactionCommands[1];
                    var transactionID = transactionCommands[2];
                    var serviceID = transactionCommands[3];

                    var transactionObject = new TransactionClientObject
                    {
                        SystemID = TransactionConfig.Transaction.SystemID,
                        ProgramID = applicationID,
                        BusinessID = projectID,
                        TransactionID = transactionID,
                        FunctionID = serviceID,
                        ScreenID = "MessageServer"
                    };

                    var inputs = new List<ServiceParameter>
                    {
                        { "GlobalID", globalID },
                        { "QueryID", queryID }
                    };

                    foreach (var item in dynamicParameters)
                    {
                        if (item != null)
                        {
                            if (item.ParameterName is string && item.Value is string)
                            {
                                inputs.Add((string)item.ParameterName, (string)item.Value);
                            }
                        }
                    }

                    transactionObject.Inputs.Add(inputs);

                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var transactionResult = await TransactionDirect(GlobalConfiguration.BusinessServerUrl, transactionObject);
                            var exceptionMessage = GetHasExceptionMessage(transactionResult);
                            if (string.IsNullOrWhiteSpace(exceptionMessage) == false)
                            {
                                logger.Error("[{LogCategory}] " + $"GlobalID: {globalID}, {exceptionMessage}", "TransactionClient/FallbackTransactionCommand");
                            }
                        }
                        catch (Exception exception)
                        {
                            logger.Error("[{LogCategory}] " + $"GlobalID: {globalID}, {exception.ToMessage()}", "TransactionClient/FallbackTransactionNone");
                        }
                    });
                }
            }
            catch (Exception exception)
            {
                result = exception.ToMessage();
                logger.Error("[{LogCategory}] " + $"GlobalID: {globalID}, {result}", "TransactionClient/FallbackTransactionCommand");
            }

            return result;
        }
    }
}


