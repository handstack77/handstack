using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;
using HandStack.Core.Helpers;
using HandStack.Web;
using HandStack.Web.ApiClient;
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

using transact.Entity;

namespace transact.Extensions
{
    public partial class TransactClient(Serilog.ILogger logger, TransactLoggerClient loggerClient, IMediator mediator, RestClient restClient)
    {
        private Serilog.ILogger logger { get; } = logger;

        private TransactLoggerClient loggerClient { get; } = loggerClient;

        private readonly IMediator mediator = mediator;

        private readonly RestClient restClient = restClient;

        public async Task<(TransactionResponse transactionResponse, string content)> TransactionRoute(TransactionInfo transactionInfo, TransactionRequest transactionRequest, CancellationToken cancellationToken = default)
        {
            (TransactionResponse transactionResponse, string content) result;
            var transactionContent = "";
            var transactionResponse = new TransactionResponse();
            DefaultResponseHeaderConfiguration(transactionRequest, transactionResponse, -1);

            try
            {
                var installType = TransactionConfig.Program.InstallType;
                var environment = TransactionConfig.Transaction.RunningEnvironment;
                var machineTypeID = TransactionConfig.Transaction.MachineTypeID;
                ArgumentNullException.ThrowIfNull(transactionRequest);
                var programID = transactionRequest.System.ProgramID.PadLeft(8, '0');
                var businessID = transactionRequest.Transaction.BusinessID.PadLeft(3, '0');
                var transactionID = transactionRequest.Transaction.TransactionID.PadLeft(6, '0');
                var functionID = transactionRequest.Transaction.FunctionID.PadLeft(4, '0');
                var tokenID = TransactionConfig.Program.ClientTokenID.SubstringSafe(0, 6).PadLeft(6, '0');
                var requestTime = DateTime.Now.ToString("HHmmss");

                transactionRequest.RequestID = $"{installType}{environment}{programID}{businessID}{transactionID}{functionID}{machineTypeID}{tokenID}{requestTime}";

                ArgumentNullException.ThrowIfNull(transactionInfo);
                var restRequest = new RestRequest(transactionInfo.RoutingCommandUri, Method.Post);
                restRequest.AddStringBody(JsonConvert.SerializeObject(transactionRequest), DataFormat.Json);

                restRequest.AddHeader("Content-Type", "application/json");
                restRequest.AddHeader("cache-control", "no-cache");
                restRequest.AddHeader("ClientTag", TransactionConfig.ClientTag);

                var restResponse = await restClient.ExecuteAsync(restRequest, cancellationToken);
                if (restResponse != null && restResponse.StatusCode != HttpStatusCode.NotFound && restResponse.ResponseStatus == ResponseStatus.Completed)
                {
                    switch (transactionInfo.ReturnType)
                    {
                        case "Xml":
                        case "Scalar":
                        case "NonQuery":
                            transactionContent = restResponse.Content.ToStringSafe();
                            break;
                        default:
                            var content = restResponse.Content;
                            if (content != null)
                            {
                                transactionResponse = JsonConvert.DeserializeObject<TransactionResponse>(content)!;
                            }
                            break;
                    }
                }
                else
                {
                    if (restResponse != null)
                    {
                        var responseStatus = restResponse.ResponseStatus;
                        var statusCode = restResponse.StatusCode;

                        transactionResponse.ExceptionText = $"TransactionRoute 응답 확인 필요 {statusCode}|{responseStatus}|{restResponse.ErrorMessage}";
                    }
                    else
                    {
                        transactionResponse.ExceptionText = $"TransactionRoute 연결 확인 필요";
                    }
                }
            }
            catch (Exception exception)
            {
                transactionResponse.ExceptionText = $"TransactionRoute 예외 확인 필요 {exception.Message}";
            }

            result = new(transactionResponse, transactionContent);
            return result;
        }

        public async Task<ApplicationResponse> ApplicationRequest(TransactionRequest request, TransactionResponse response, TransactionInfo? transactionInfo, TransactionObject transactionObject, List<Model> businessModels, List<ModelInputContract> inputContracts, List<ModelOutputContract> outputContracts, ApplicationResponse applicationResponse, CancellationToken cancellationToken = default)
        {
            if (transactionInfo != null)
            {
                switch (transactionInfo.CommandType)
                {
                    case "A":
                    case "C":
                    case "D":
                    case "F":
                    case "G":
                    case "P":
                        applicationResponse = await DataTransactionAsync(request, response, transactionInfo, transactionObject, businessModels, inputContracts, outputContracts, cancellationToken);
                        break;
                    case "S":
                        applicationResponse = await SequentialDataTransactionAsync(request, response, transactionInfo, transactionObject, businessModels, inputContracts, outputContracts, cancellationToken);
                        if (string.IsNullOrWhiteSpace(applicationResponse.ExceptionText))
                        {
                            applicationResponse = await SequentialResultContractValidation(applicationResponse, request, response, transactionInfo, transactionObject, businessModels, outputContracts);
                        }
                        break;
                    case "R":
                        applicationResponse = new ApplicationResponse();
                        if (transactionInfo != null)
                        {
                            ArgumentNullException.ThrowIfNull(request);

                            var applicationID = request.System.ProgramID;
                            var projectID = request.Transaction.BusinessID;
                            var transactionID = request.Transaction.TransactionID;

                            var dummyFileDirectory = PathExtensions.Combine(GlobalConfiguration.EntryBasePath, "..", "tmp", GlobalConfiguration.ApplicationID, "dummyfile");
                            if (Directory.Exists(dummyFileDirectory) == false)
                            {
                                Directory.CreateDirectory(dummyFileDirectory);
                            }

                            var dummyFile = PathExtensions.Combine(applicationID, projectID, transactionID, transactionInfo.ServiceID + ".dat");
                            var dummyFilePath = PathExtensions.Combine(dummyFileDirectory, dummyFile);
                            if (File.Exists(dummyFilePath) == false)
                            {
                                applicationResponse.ExceptionText = $"DummyFile: {dummyFile} 확인 필요";
                            }
                            else
                            {
                                var dummyData = File.ReadAllText(dummyFilePath);
                                ArgumentNullException.ThrowIfNull(transactionObject);
                                switch (Enum.Parse<ExecuteDynamicTypeObject>(transactionObject.ReturnType))
                                {
                                    case ExecuteDynamicTypeObject.Json:
                                        applicationResponse.ResultMeta = [];
                                        applicationResponse.ResultJson = dummyData;
                                        break;
                                    case ExecuteDynamicTypeObject.Scalar:
                                        applicationResponse.ResultObject = dummyData;
                                        break;
                                    case ExecuteDynamicTypeObject.NonQuery:
                                        applicationResponse.ResultInteger = dummyData.IsInteger() == true ? int.Parse(dummyData) : 0;
                                        break;
                                    case ExecuteDynamicTypeObject.SQLText:
                                        applicationResponse.ResultJson = dummyData;
                                        break;
                                    case ExecuteDynamicTypeObject.SchemeOnly:
                                        applicationResponse.ResultJson = dummyData;
                                        break;
                                    case ExecuteDynamicTypeObject.CodeHelp:
                                        applicationResponse.ResultJson = dummyData;
                                        break;
                                    case ExecuteDynamicTypeObject.Xml:
                                        applicationResponse.ResultObject = dummyData;
                                        break;
                                    case ExecuteDynamicTypeObject.DynamicJson:
                                        applicationResponse.ResultJson = dummyData;
                                        break;
                                }

                                applicationResponse = await DummyDataTransaction(request, response, transactionInfo, transactionObject, businessModels, inputContracts, outputContracts, applicationResponse);
                            }
                        }
                        else
                        {
                            applicationResponse.ExceptionText = "transactionInfo 확인 필요";
                        }
                        break;
                    default:
                        applicationResponse = new ApplicationResponse
                        {
                            ExceptionText = "CommandType 확인 필요"
                        };
                        break;
                }
            }
            else
            {
                (applicationResponse ?? throw new ArgumentNullException(nameof(applicationResponse))).ExceptionText = "transactionInfo 확인 필요";
            }

            return applicationResponse;
        }

        public string? DecryptInputData(string inputData, string decrptCode)
        {
            string? result;
            if (decrptCode.ParseBool() == true)
            {
                result = LZStringHelper.DecompressFromBase64(inputData);
            }
            else
            {
                result = inputData;
            }

            var maxDecompressedBytes = ModuleConfiguration.SecurityHardening.MaxDecompressedBytes;
            if (maxDecompressedBytes > 0 && result != null && result.Length > maxDecompressedBytes)
            {
                throw new InvalidOperationException($"입력 데이터 크기 한도 초과({result.Length} > {maxDecompressedBytes})");
            }

            return result;
        }

        public async Task<ApplicationResponse> SequentialResultContractValidation(ApplicationResponse applicationResponse, TransactionRequest request, TransactionResponse response, TransactionInfo transactionInfo, TransactionObject transactionObject, List<Model> businessModels, List<ModelOutputContract> outputContracts)
        {
            ArgumentNullException.ThrowIfNull(applicationResponse);
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(transactionObject);

            var outputs = JsonConvert.DeserializeObject<List<DataMapItem>>(applicationResponse.ResultJson);

            if (outputs != null && (outputContracts ?? throw new ArgumentNullException(nameof(outputContracts))).Count > 0)
            {
                if (outputContracts.Any(p => p.Type == "Dynamic"))
                {
                }
                else
                {
                    var additionCount = outputContracts.Count(p => p.Type == "Addition");
                    var disposeCount = outputContracts.Count(p => p.BaseFieldRelation?.DisposeResult == true);
                    if ((outputContracts.Count - disposeCount - additionCount + (additionCount > 0 ? 1 : 0)) != outputs.Count)
                    {

                        applicationResponse.ExceptionText = $"'{transactionObject.TransactionID}|{request.Transaction.FunctionID}' 거래 정보에 출력 모델 개수 및 SequentialResultContractValidation 확인 필요, 계약 건수 - '{outputContracts.Count}', 응답 건수 - '{outputs.Count}'";
                        return applicationResponse;
                    }

                    var lastIndex = outputs.Count - 1;
                    for (var i = 0; i < outputs.Count; i++)
                    {
                        var output = outputs[i];
                        var outputContract = outputContracts[i];
                        var model = businessModels.GetBusinessModel(outputContract.ModelID);

                        if (model == null && outputContract.ModelID != "Unknown" && outputContract.ModelID != "Dynamic")
                        {

                            applicationResponse.ExceptionText = $"'{transactionObject.TransactionID}|{request.Transaction.FunctionID}' 거래 정보에 '{outputContract.ModelID}' 출력 모델 ID가 계약에 있는지 확인";
                            return applicationResponse;
                        }

                        if (outputContract.ValidateRules != null && outputContract.ValidateRules.Count > 0)
                        {
                            ArgumentNullException.ThrowIfNull(response);

                            var (isValidate, value) = await TransactionValidateRules(applicationResponse, request, response, transactionObject, outputs, outputContract);
                            if (isValidate == false)
                            {
                                return value;
                            }
                        }

                        var responseData = new DataMapItem
                        {
                            FieldID = output.FieldID
                        };

                        if (additionCount > 0 && i == lastIndex)
                        {
                            continue;
                        }

                        dynamic tempParseJson;
                        if (model == null)
                        {
                            if (outputContract.ModelID == "Unknown")
                            {
                                if (outputContract.Type == "Form")
                                {
                                    tempParseJson = JObject.Parse(output.Value.ToStringSafe());
                                    var jObject = (JObject)tempParseJson;
                                    foreach (var property in jObject.Properties())
                                    {
                                        if (outputContract.Fields.Contains(property.Name) == false)
                                        {
                                            applicationResponse.ExceptionText = $"{outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                            return applicationResponse;
                                        }
                                    }
                                }
                                else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                                {
                                    tempParseJson = JArray.Parse(output.Value.ToStringSafe());
                                    if (tempParseJson.Count > 0)
                                    {
                                        var jObject = (JObject)tempParseJson.First;
                                        foreach (var property in jObject.Properties())
                                        {
                                            if (outputContract.Fields.Contains(property.Name) == false)
                                            {
                                                applicationResponse.ExceptionText = $"{outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                return applicationResponse;
                                            }
                                        }
                                    }
                                }
                                else if (outputContract.Type == "Chart")
                                {
                                    tempParseJson = JToken.Parse(output.Value.ToStringSafe());
                                }
                                else if (outputContract.Type == "Dynamic")
                                {
                                    tempParseJson = JToken.Parse(output.Value.ToStringSafe());
                                }
                            }
                            else if (outputContract.ModelID == "Dynamic")
                            {
                                if (outputContract.Type == "Form")
                                {
                                    tempParseJson = JObject.Parse(output.Value.ToStringSafe());
                                }
                                else if (outputContract.Type == "Grid")
                                {
                                    tempParseJson = JArray.Parse(output.Value.ToStringSafe());
                                }
                                else if (outputContract.Type == "Chart")
                                {
                                    tempParseJson = JToken.Parse(output.Value.ToStringSafe());
                                }
                                else if (outputContract.Type == "DataSet")
                                {
                                    tempParseJson = JToken.Parse(output.Value.ToStringSafe());
                                }
                                else if (outputContract.Type == "Dynamic")
                                {
                                    tempParseJson = JToken.Parse(output.Value.ToStringSafe());
                                }
                            }
                        }
                        else
                        {
                            if (outputContract.Type == "Form")
                            {
                                tempParseJson = JObject.Parse(output.Value.ToStringSafe());
                                var jObject = (JObject)tempParseJson;
                                foreach (var property in jObject.Properties())
                                {
                                    if (model.Columns.IsContain(property.Name) == false)
                                    {
                                        applicationResponse.ExceptionText = $"'{model.Name}' {outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                        return applicationResponse;
                                    }
                                }
                            }
                            else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                            {
                                tempParseJson = JArray.Parse(output.Value.ToStringSafe());
                                if (tempParseJson.Count > 0)
                                {
                                    var jObject = (JObject)tempParseJson.First;
                                    foreach (var property in jObject.Properties())
                                    {
                                        if (model.Columns.IsContain(property.Name) == false)
                                        {
                                            applicationResponse.ExceptionText = $"'{model.Name}' {outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                            return applicationResponse;
                                        }
                                    }
                                }
                            }
                            else if (outputContract.Type == "Chart")
                            {
                                tempParseJson = JToken.Parse(output.Value.ToStringSafe());
                            }
                            else if (outputContract.Type == "Dynamic")
                            {
                                tempParseJson = JToken.Parse(output.Value.ToStringSafe());
                            }
                        }
                    }
                }
            }

            return applicationResponse;
        }

        private async Task<(bool isValidate, ApplicationResponse value)> TransactionValidateRules(ApplicationResponse applicationResponse, TransactionRequest request, TransactionResponse response, TransactionObject transactionObject, List<DataMapItem> outputs, ModelOutputContract outputContract)
        {
            var validationResult = DataMapItemValidator.ValidateDataMapItems(outputs, string.Join(";", outputContract.ValidateRules ?? []));
            if (validationResult.IsValid == false)
            {
                applicationResponse.ExceptionText = $"'{transactionObject.TransactionID}|{request.Transaction.FunctionID}' 거래 정보에 출력 데이터 검증 규칙 및 DataTransactionAsync 확인 필요, 검증 정보 - '{string.Join(";", validationResult.Errors)}'";
                if (!string.IsNullOrWhiteSpace(outputContract.FallbackTransaction))
                {
                    try
                    {
                        TransactionClient transactionClient = new TransactionClient(logger);
                        var fallbackTransactionInfo = outputContract.FallbackTransaction.Split("|");
                        var fallbackTransactionObject = new TransactionClientObject
                        {
                            SystemID = TransactionConfig.Transaction.SystemID,
                            ProgramID = fallbackTransactionInfo[0],
                            BusinessID = fallbackTransactionInfo[1],
                            TransactionID = fallbackTransactionInfo[2],
                            FunctionID = fallbackTransactionInfo[3]
                        };
                        fallbackTransactionObject.ScreenID = fallbackTransactionObject.TransactionID;
                        fallbackTransactionObject.StartTraceID = $"{ModuleConfiguration.ModuleID}-module";

                        List<ServiceParameter> serviceParameters =
                        [
                            new ServiceParameter()
                            {
                                prop = "CorrelationID",
                                val = response.CorrelationID
                            },
                            new ServiceParameter()
                            {
                                prop = "TransactionRequest",
                                val = JsonConvert.SerializeObject(request)
                            },
                            new ServiceParameter()
                            {
                                prop = "ExceptionText",
                                val = applicationResponse.ExceptionText
                            },
                        ];

                        fallbackTransactionObject.Inputs.Add(serviceParameters);

                        string businessServerUrl = ModuleConfiguration.BusinessServerUrl;
                        if (fallbackTransactionInfo.Length == 5 && !string.IsNullOrWhiteSpace(fallbackTransactionInfo[4]))
                        {
                            businessServerUrl = fallbackTransactionInfo[4];
                        }

                        var transactionResult = await transactionClient.TransactionDirect(businessServerUrl, fallbackTransactionObject, ModuleConfiguration.ModuleID);
                        if (transactionResult.ContainsKey("HasException") == true)
                        {
                            var message = (transactionResult?["HasException"]?["ErrorMessage"]).ToStringSafe();
                            logger.Error("[{LogCategory}] " + $"FallbackTransactionObject: {JsonConvert.SerializeObject(fallbackTransactionObject)}, ErrorMessage: {message}", "TransactClient/TransactionValidateRules");
                        }
                    }
                    catch (Exception exception)
                    {
                        logger.Error("[{LogCategory}] " + $"FallbackTransaction: {outputContract.FallbackTransaction}, Message: " + exception.ToMessage(), "TransactClient/TransactionValidateRules");
                    }
                }

                return (isValidate: false, value: applicationResponse);
            }

            return (isValidate: true, value: applicationResponse);
        }

        public async Task<ApplicationResponse> SequentialDataTransactionAsync(TransactionRequest request, TransactionResponse response, TransactionInfo transactionInfo, TransactionObject transactionObject, List<Model> businessModels, List<ModelInputContract> inputContracts, List<ModelOutputContract> outputContracts, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            ArgumentNullException.ThrowIfNull(response);

            ArgumentNullException.ThrowIfNull(transactionObject);

            ArgumentNullException.ThrowIfNull(inputContracts);

            var applicationResponse = new ApplicationResponse();
            ArgumentNullException.ThrowIfNull(transactionInfo);
            foreach (var sequentialOption in transactionInfo.SequentialOptions)
            {
                var sequentialinputContracts = new List<ModelInputContract>();
                foreach (var inputIdex in sequentialOption.ServiceInputFields)
                {
                    sequentialinputContracts.Add(inputContracts[inputIdex]);
                }

                var sequentialOutputContracts = new List<ModelOutputContract>();
                foreach (var modelOutputContract in sequentialOption.ServiceOutputs)
                {
                    sequentialOutputContracts.Add(modelOutputContract);
                }

                applicationResponse = await SequentialRequestDataTransactionAsync(request, transactionObject, sequentialOption, sequentialinputContracts, sequentialOutputContracts, cancellationToken);

                if (!string.IsNullOrWhiteSpace(applicationResponse.ExceptionText))
                {
                    return applicationResponse;
                }

                var transactionID = string.IsNullOrWhiteSpace(sequentialOption.TransactionID) ? request.Transaction.TransactionID : sequentialOption.TransactionID;
                var serviceID = string.IsNullOrWhiteSpace(sequentialOption.ServiceID) ? transactionObject.ServiceID : sequentialOption.ServiceID;

                response.Result = new ResultType
                {
                    DataSet = []
                };

                if (transactionInfo.ReturnType == "Json")
                {
                    var outputs = JsonConvert.DeserializeObject<List<DataMapItem>>(applicationResponse.ResultJson);
                    if (outputs != null)
                    {
                        if (sequentialOption.ResultHandling == "ResultSet")
                        {
                            #region ResultSet

                            if (sequentialOutputContracts.Count > 0)
                            {
                                if (sequentialOutputContracts.Any(p => p.Type == "Dynamic"))
                                {
                                    for (var i = 0; i < outputs.Count; i++)
                                    {
                                        var output = outputs[i];
                                        dynamic outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        var responseData = new DataMapItem
                                        {
                                            FieldID = output.FieldID,
                                            Value = outputJson
                                        };
                                        response.Result.DataSet.Add(responseData);
                                    }
                                }
                                else
                                {
                                    var additionCount = sequentialOutputContracts.Count(p => p.Type == "Addition");
                                    var disposeCount = sequentialOutputContracts.Count(p => p.BaseFieldRelation?.DisposeResult == true);
                                    if ((sequentialOutputContracts.Count - disposeCount - additionCount + (additionCount > 0 ? 1 : 0)) != outputs.Count)
                                    {
                                        applicationResponse.ExceptionText = $"'{transactionID}|{serviceID}' 거래 정보에 출력 모델 개수 및 SequentialDataTransactionAsync 확인 필요, 계약 건수 - '{sequentialOutputContracts.Count}', 응답 건수 - '{outputs.Count}'";
                                        return applicationResponse;
                                    }

                                    var lastIndex = outputs.Count - 1;
                                    for (var i = 0; i < outputs.Count; i++)
                                    {
                                        var output = outputs[i];
                                        var outputContract = sequentialOutputContracts[i];
                                        var model = businessModels.GetBusinessModel(outputContract.ModelID);
                                        if (model == null && outputContract.ModelID != "Unknown" && outputContract.ModelID != "Dynamic")
                                        {
                                            applicationResponse.ExceptionText = $"'{transactionID}|{serviceID}' 거래 정보에 '{outputContract.ModelID}' 출력 모델 ID가 계약에 있는지 확인";
                                            return applicationResponse;
                                        }

                                        if (outputContract.ValidateRules != null && outputContract.ValidateRules.Count > 0)
                                        {
                                            var (isValidate, value) = await TransactionValidateRules(applicationResponse, request, response, transactionObject, outputs, outputContract);
                                            if (isValidate == false)
                                            {
                                                return value;
                                            }
                                        }

                                        dynamic? outputJson = null;
                                        var responseData = new DataMapItem
                                        {
                                            FieldID = output.FieldID
                                        };

                                        if (additionCount > 0 && i == lastIndex)
                                        {
                                            try
                                            {
                                                var messagesJson = JArray.Parse(output.Value.ToStringSafe());
                                                for (var j = 0; j < messagesJson.Count; j++)
                                                {
                                                    var adiMessage = new Addition
                                                    {
                                                        Type = "F",
                                                        Code = messagesJson[j]["MessageCode"].ToStringSafe(),
                                                        Text = messagesJson[j]["MessageText"].ToStringSafe()
                                                    };
                                                    response.Message.Additions.Add(adiMessage);
                                                }
                                            }
                                            catch (Exception exception)
                                            {
                                                var adiMessage = new Addition
                                                {
                                                    Type = "P",
                                                    Code = "E001",
                                                    Text = exception.ToMessage()
                                                };
                                                response.Message.Additions.Add(adiMessage);

                                                logger.Warning("[{LogCategory}] [{GlobalID}] " + adiMessage.Text, "Transaction/Additions", request.Transaction.GlobalID);
                                            }
                                            continue;
                                        }

                                        if (ModuleConfiguration.IsDataMasking == true && (ModuleConfiguration.MaskingMethod == "Syn" || ModuleConfiguration.MaskingMethod == "Aes"))
                                        {
                                            var correlationID = response.CorrelationID;
                                            foreach (var masking in outputContract.Maskings)
                                            {
                                                if (outputContract.Type == "Form")
                                                {
                                                    outputJson = JObject.Parse(output.Value.ToStringSafe());
                                                    var jObject = (JObject)outputJson;
                                                    SetDataMasking(correlationID, masking, jObject);
                                                    output.Value = outputJson;
                                                }
                                                else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                                                {
                                                    outputJson = JArray.Parse(output.Value.ToStringSafe());
                                                    if (outputJson.Count > 0)
                                                    {
                                                        foreach (JObject jObject in outputJson)
                                                        {
                                                            SetDataMasking(correlationID, masking, jObject);
                                                            output.Value = outputJson;
                                                        }
                                                    }
                                                }
                                            }
                                        }

                                        if (model == null)
                                        {
                                            if (outputContract.ModelID == "Unknown")
                                            {
                                                if (outputContract.Type == "Form")
                                                {
                                                    outputJson = JObject.Parse(output.Value.ToStringSafe());
                                                    var jObject = (JObject)outputJson;
                                                    foreach (var property in jObject.Properties())
                                                    {
                                                        if (outputContract.Fields.Contains(property.Name) == false)
                                                        {
                                                            applicationResponse.ExceptionText = $"{outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                            return applicationResponse;
                                                        }
                                                    }
                                                }
                                                else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                                                {
                                                    outputJson = JArray.Parse(output.Value.ToStringSafe());
                                                    if (outputJson.Count > 0)
                                                    {
                                                        var jObject = (JObject)outputJson.First;
                                                        foreach (var property in jObject.Properties())
                                                        {
                                                            if (outputContract.Fields.Contains(property.Name) == false)
                                                            {
                                                                applicationResponse.ExceptionText = $"{outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                                return applicationResponse;
                                                            }
                                                        }
                                                    }
                                                }
                                                else if (outputContract.Type == "Chart")
                                                {
                                                    outputJson = JToken.Parse(output.Value.ToStringSafe());
                                                }
                                                else if (outputContract.Type == "Dynamic")
                                                {
                                                    outputJson = JToken.Parse(output.Value.ToStringSafe());
                                                }
                                            }
                                            else if (outputContract.ModelID == "Dynamic")
                                            {
                                                if (outputContract.Type == "Form")
                                                {
                                                    outputJson = JObject.Parse(output.Value.ToStringSafe());
                                                }
                                                else if (outputContract.Type == "Grid")
                                                {
                                                    outputJson = JArray.Parse(output.Value.ToStringSafe());
                                                }
                                                else if (outputContract.Type == "Chart")
                                                {
                                                    outputJson = JToken.Parse(output.Value.ToStringSafe());
                                                }
                                                else if (outputContract.Type == "DataSet")
                                                {
                                                    outputJson = JToken.Parse(output.Value.ToStringSafe());
                                                }
                                                else if (outputContract.Type == "Dynamic")
                                                {
                                                    outputJson = JToken.Parse(output.Value.ToStringSafe());
                                                }
                                            }
                                        }
                                        else
                                        {
                                            if (outputContract.Type == "Form")
                                            {
                                                outputJson = JObject.Parse(output.Value.ToStringSafe());
                                                var jObject = (JObject)outputJson;
                                                foreach (var property in jObject.Properties())
                                                {
                                                    if (model.Columns.IsContain(property.Name) == false)
                                                    {
                                                        applicationResponse.ExceptionText = $"'{model.Name}' {outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                        return applicationResponse;
                                                    }
                                                }
                                            }
                                            else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                                            {
                                                outputJson = JArray.Parse(output.Value.ToStringSafe());
                                                if (outputJson.Count > 0)
                                                {
                                                    var jObject = (JObject)outputJson.First;
                                                    foreach (var property in jObject.Properties())
                                                    {
                                                        if (model.Columns.IsContain(property.Name) == false)
                                                        {
                                                            applicationResponse.ExceptionText = $"'{model.Name}' {outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                            return applicationResponse;
                                                        }
                                                    }
                                                }
                                            }
                                            else if (outputContract.Type == "Chart")
                                            {
                                                outputJson = JToken.Parse(output.Value.ToStringSafe());
                                            }
                                            else if (outputContract.Type == "Dynamic")
                                            {
                                                outputJson = JToken.Parse(output.Value.ToStringSafe());
                                            }
                                        }

                                        responseData.Value = outputJson;
                                        response.Result.DataSet.AddUnique(sequentialOption.ResultOutputFields[i], responseData);
                                    }
                                }
                            }

                            #endregion
                        }
                        else if (sequentialOption.ResultHandling == "FieldMapping")
                        {
                            #region FieldMapping

                            if (outputs.Count > 0)
                            {
                                foreach (var inputIdex in sequentialOption.TargetInputFields)
                                {
                                    var modelInputContract = inputContracts[inputIdex];
                                    MappingTransactionInputsValue(transactionObject, inputIdex, modelInputContract, JObject.Parse(outputs[0].Value.ToStringSafe()));
                                }
                            }

                            #endregion
                        }
                    }
                    else
                    {
                        applicationResponse.ExceptionText = $"'{transactionID}|{serviceID}' 거래 응답 없음";
                        return applicationResponse;
                    }
                }
                else
                {
                    applicationResponse.ExceptionText = $"'{transactionID}|{serviceID}' 순차 처리 되는 거래 응답은 Json만 지원";
                    return applicationResponse;
                }
            }

            return applicationResponse;
        }

        public async Task<ApplicationResponse> DummyDataTransaction(TransactionRequest request, TransactionResponse response, TransactionInfo transactionInfo, TransactionObject transactionObject, List<Model> businessModels, List<ModelInputContract> inputContracts, List<ModelOutputContract> outputContracts, ApplicationResponse applicationResponse)
        {
            ArgumentNullException.ThrowIfNull(applicationResponse);
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(transactionObject);
            ArgumentNullException.ThrowIfNull(outputContracts);

            if (!string.IsNullOrWhiteSpace(applicationResponse.ExceptionText))
            {
                return applicationResponse;
            }

            ArgumentNullException.ThrowIfNull(response);
            response.Result = new ResultType
            {
                DataSet = []
            };

            ArgumentNullException.ThrowIfNull(transactionInfo);
            switch (transactionInfo.ReturnType)
            {
                case "DynamicJson":
                    response.Result.DataSet.Add(new DataMapItem()
                    {
                        FieldID = "DynamicJson",
                        Value = JsonConvert.DeserializeObject<dynamic>(applicationResponse.ResultJson)
                    });

                    break;
                case "CodeHelp":
                    var responseCodeObject = JsonConvert.DeserializeObject<ResponseCodeObject>(applicationResponse.ResultJson);
                    var input = request.PayLoad?.DataMapSet?[0].FirstOrDefault(p => p.FieldID == "CodeHelpID");

                    response.Result.DataSet.Add(new DataMapItem()
                    {
                        FieldID = input == null ? "CodeHelp" : input.Value.ToStringSafe(),
                        Value = responseCodeObject
                    });

                    break;
                case "SchemeOnly":
                    var resultJson = JObject.Parse(applicationResponse.ResultJson);
                    foreach (var property in resultJson.Properties())
                    {
                        response.Result.DataSet.Add(new DataMapItem()
                        {
                            FieldID = property.Name,
                            Value = property.Value.ToString(Formatting.None)
                        });
                    }

                    break;
                case "SQLText":
                    var sqlJson = JObject.Parse(applicationResponse.ResultJson);
                    var sqlData = new DataMapItem
                    {
                        FieldID = "SQLText",
                        Value = sqlJson
                    };
                    response.Result.DataSet.Add(sqlData);

                    break;
                case "Json":
                    var outputs = JsonConvert.DeserializeObject<List<DataMapItem>>(applicationResponse.ResultJson);
                    if (outputs != null && outputContracts.Count > 0)
                    {
                        if (outputContracts.Any(p => p.Type == "Dynamic"))
                        {
                            for (var i = 0; i < outputs.Count; i++)
                            {
                                var output = outputs[i];
                                dynamic outputJson = JToken.Parse(output.Value.ToStringSafe());
                                var responseData = new DataMapItem
                                {
                                    FieldID = output.FieldID,
                                    Value = outputJson
                                };
                                response.Result.DataSet.Add(responseData);
                            }
                        }
                        else
                        {
                            var additionCount = outputContracts.Count(p => p.Type == "Addition");
                            var disposeCount = outputContracts.Count(p => p.BaseFieldRelation?.DisposeResult == true);
                            if ((outputContracts.Count - disposeCount - additionCount + (additionCount > 0 ? 1 : 0)) != outputs.Count)
                            {
                                applicationResponse.ExceptionText = $"'{transactionObject.TransactionID}|{request.Transaction.FunctionID}' 거래 정보에 출력 모델 개수 및 DataTransactionAsync 확인 필요, 계약 건수 - '{outputContracts.Count}', 응답 건수 - '{outputs.Count}'";
                                return applicationResponse;
                            }

                            var lastIndex = outputs.Count - 1;
                            for (var i = 0; i < outputs.Count; i++)
                            {
                                var output = outputs[i];
                                var outputContract = outputContracts[i];
                                var model = businessModels.GetBusinessModel(outputContract.ModelID);
                                if (model == null && outputContract.ModelID != "Unknown" && outputContract.ModelID != "Dynamic")
                                {
                                    applicationResponse.ExceptionText = $"'{transactionObject.TransactionID}|{request.Transaction.FunctionID}' 거래 정보에 '{outputContract.ModelID}' 출력 모델 ID가 계약에 있는지 확인";
                                    return applicationResponse;
                                }

                                if (outputContract.ValidateRules != null && outputContract.ValidateRules.Count > 0)
                                {
                                    var (isValidate, value) = await TransactionValidateRules(applicationResponse, request, response, transactionObject, outputs, outputContract);
                                    if (isValidate == false)
                                    {
                                        return value;
                                    }
                                }

                                dynamic? outputJson = null;
                                var responseData = new DataMapItem
                                {
                                    FieldID = output.FieldID
                                };

                                if (additionCount > 0 && i == lastIndex)
                                {
                                    try
                                    {
                                        var messagesJson = JArray.Parse(output.Value.ToStringSafe());
                                        for (var j = 0; j < messagesJson.Count; j++)
                                        {
                                            var adiMessage = new Addition
                                            {
                                                Code = messagesJson[j]["MessageCode"].ToStringSafe(),
                                                Text = messagesJson[j]["MessageText"].ToStringSafe()
                                            };
                                            response.Message.Additions.Add(adiMessage);
                                        }
                                    }
                                    catch (Exception exception)
                                    {
                                        var adiMessage = new Addition
                                        {
                                            Code = "E001",
                                            Text = exception.ToMessage()
                                        };
                                        logger.Warning("[{LogCategory}] [{GlobalID}] " + adiMessage.Text, "Transaction/Additions", request.Transaction.GlobalID);
                                        response.Message.Additions.Add(adiMessage);
                                    }
                                    continue;
                                }

                                if (ModuleConfiguration.IsDataMasking == true && (ModuleConfiguration.MaskingMethod == "Syn" || ModuleConfiguration.MaskingMethod == "Aes"))
                                {
                                    var correlationID = response.CorrelationID;
                                    foreach (var masking in outputContract.Maskings)
                                    {
                                        if (outputContract.Type == "Form")
                                        {
                                            outputJson = JObject.Parse(output.Value.ToStringSafe());
                                            var jObject = (JObject)outputJson;
                                            SetDataMasking(correlationID, masking, jObject);
                                            output.Value = outputJson;
                                        }
                                        else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                                        {
                                            outputJson = JArray.Parse(output.Value.ToStringSafe());
                                            if (outputJson.Count > 0)
                                            {
                                                foreach (JObject jObject in outputJson)
                                                {
                                                    SetDataMasking(correlationID, masking, jObject);
                                                    output.Value = outputJson;
                                                }
                                            }
                                        }
                                    }
                                }

                                if (model == null)
                                {
                                    if (outputContract.ModelID == "Unknown")
                                    {
                                        if (outputContract.Type == "Form")
                                        {
                                            outputJson = JObject.Parse(output.Value.ToStringSafe());
                                            var jObject = (JObject)outputJson;
                                            foreach (var property in jObject.Properties())
                                            {
                                                if (outputContract.Fields.Contains(property.Name) == false)
                                                {
                                                    applicationResponse.ExceptionText = $"{outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                    return applicationResponse;
                                                }
                                            }
                                        }
                                        else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                                        {
                                            outputJson = JArray.Parse(output.Value.ToStringSafe());
                                            if (outputJson.Count > 0)
                                            {
                                                var jObject = (JObject)outputJson.First;
                                                foreach (var property in jObject.Properties())
                                                {
                                                    if (outputContract.Fields.Contains(property.Name) == false)
                                                    {
                                                        applicationResponse.ExceptionText = $"{outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                        return applicationResponse;
                                                    }
                                                }
                                            }
                                        }
                                        else if (outputContract.Type == "Chart")
                                        {
                                            outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        }
                                        else if (outputContract.Type == "Dynamic")
                                        {
                                            outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        }
                                    }
                                    else if (outputContract.ModelID == "Dynamic")
                                    {
                                        if (outputContract.Type == "Form")
                                        {
                                            outputJson = JObject.Parse(output.Value.ToStringSafe());
                                        }
                                        else if (outputContract.Type == "Grid")
                                        {
                                            outputJson = JArray.Parse(output.Value.ToStringSafe());
                                        }
                                        else if (outputContract.Type == "Chart")
                                        {
                                            outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        }
                                        else if (outputContract.Type == "DataSet")
                                        {
                                            outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        }
                                        else if (outputContract.Type == "Dynamic")
                                        {
                                            outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        }
                                    }
                                }
                                else
                                {
                                    if (outputContract.Type == "Form")
                                    {
                                        outputJson = JObject.Parse(output.Value.ToStringSafe());
                                        var jObject = (JObject)outputJson;
                                        foreach (var property in jObject.Properties())
                                        {
                                            if (model.Columns.IsContain(property.Name) == false)
                                            {
                                                applicationResponse.ExceptionText = $"'{model.Name}' {outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                return applicationResponse;
                                            }
                                        }
                                    }
                                    else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                                    {
                                        outputJson = JArray.Parse(output.Value.ToStringSafe());
                                        if (outputJson.Count > 0)
                                        {
                                            var jObject = (JObject)outputJson.First;
                                            foreach (var property in jObject.Properties())
                                            {
                                                if (model.Columns.IsContain(property.Name) == false)
                                                {
                                                    applicationResponse.ExceptionText = $"'{model.Name}' {outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                    return applicationResponse;
                                                }
                                            }
                                        }
                                    }
                                    else if (outputContract.Type == "Chart")
                                    {
                                        outputJson = JToken.Parse(output.Value.ToStringSafe());
                                    }
                                    else if (outputContract.Type == "Dynamic")
                                    {
                                        outputJson = JToken.Parse(output.Value.ToStringSafe());
                                    }
                                }

                                responseData.Value = outputJson;
                                response.Result.DataSet.Add(responseData);
                            }
                        }
                    }
                    break;
            }

            return applicationResponse;
        }

        public async Task<ApplicationResponse> DataTransactionAsync(TransactionRequest request, TransactionResponse response, TransactionInfo transactionInfo, TransactionObject transactionObject, List<Model> businessModels, List<ModelInputContract> inputContracts, List<ModelOutputContract> outputContracts, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            ArgumentNullException.ThrowIfNull(transactionObject);

            ArgumentNullException.ThrowIfNull(outputContracts);

            var applicationResponse = await RequestDataTransactionAsync(request, transactionInfo, transactionObject, inputContracts, outputContracts, cancellationToken);

            if (!string.IsNullOrWhiteSpace(applicationResponse.ExceptionText))
            {
                return applicationResponse;
            }

            ArgumentNullException.ThrowIfNull(response);
            response.Result = new ResultType
            {
                DataSet = []
            };

            ArgumentNullException.ThrowIfNull(transactionInfo);
            switch (transactionInfo.ReturnType)
            {
                case "DynamicJson":
                    response.Result.DataSet.Add(new DataMapItem()
                    {
                        FieldID = "DynamicJson",
                        Value = JsonConvert.DeserializeObject<dynamic>(applicationResponse.ResultJson)
                    });

                    break;
                case "CodeHelp":
                    var responseCodeObject = JsonConvert.DeserializeObject<ResponseCodeObject>(applicationResponse.ResultJson);
                    var input = request.PayLoad?.DataMapSet?[0].FirstOrDefault(p => p.FieldID == "CodeHelpID");

                    response.Result.DataSet.Add(new DataMapItem()
                    {
                        FieldID = input == null ? "CodeHelp" : input.Value.ToStringSafe(),
                        Value = responseCodeObject
                    });

                    break;
                case "SchemeOnly":
                    var resultJson = JObject.Parse(applicationResponse.ResultJson);
                    foreach (var property in resultJson.Properties())
                    {
                        response.Result.DataSet.Add(new DataMapItem()
                        {
                            FieldID = property.Name,
                            Value = property.Value.ToString(Formatting.None)
                        });
                    }

                    break;
                case "SQLText":
                    var sqlJson = JObject.Parse(applicationResponse.ResultJson);
                    var sqlData = new DataMapItem
                    {
                        FieldID = "SQLText",
                        Value = sqlJson
                    };
                    response.Result.DataSet.Add(sqlData);

                    break;
                case "Json":
                    var outputs = JsonConvert.DeserializeObject<List<DataMapItem>>(applicationResponse.ResultJson);
                    if (outputs != null && outputContracts.Count > 0)
                    {
                        if (outputContracts.Any(p => p.Type == "Dynamic"))
                        {
                            for (var i = 0; i < outputs.Count; i++)
                            {
                                var output = outputs[i];
                                dynamic outputJson = JToken.Parse(output.Value.ToStringSafe());
                                var responseData = new DataMapItem
                                {
                                    FieldID = output.FieldID,
                                    Value = outputJson
                                };
                                response.Result.DataSet.Add(responseData);
                            }
                        }
                        else
                        {
                            var additionCount = outputContracts.Count(p => p.Type == "Addition");
                            var disposeCount = outputContracts.Count(p => p.BaseFieldRelation?.DisposeResult == true);
                            if ((outputContracts.Count - disposeCount - additionCount + (additionCount > 0 ? 1 : 0)) != outputs.Count)
                            {
                                applicationResponse.ExceptionText = $"'{transactionObject.TransactionID}|{request.Transaction.FunctionID}' 거래 정보에 출력 모델 개수 및 DataTransactionAsync 확인 필요, 계약 건수 - '{outputContracts.Count}', 응답 건수 - '{outputs.Count}'";
                                return applicationResponse;
                            }

                            var lastIndex = outputs.Count - 1;
                            for (var i = 0; i < outputs.Count; i++)
                            {
                                var output = outputs[i];
                                var outputContract = outputContracts[i];
                                var model = businessModels.GetBusinessModel(outputContract.ModelID);
                                if (model == null && outputContract.ModelID != "Unknown" && outputContract.ModelID != "Dynamic")
                                {
                                    applicationResponse.ExceptionText = $"'{transactionObject.TransactionID}|{request.Transaction.FunctionID}' 거래 정보에 '{outputContract.ModelID}' 출력 모델 ID가 계약에 있는지 확인";
                                    return applicationResponse;
                                }

                                if (outputContract.ValidateRules != null && outputContract.ValidateRules.Count > 0)
                                {
                                    var (isValidate, value) = await TransactionValidateRules(applicationResponse, request, response, transactionObject, outputs, outputContract);
                                    if (isValidate == false)
                                    {
                                        return value;
                                    }
                                }

                                dynamic? outputJson = null;
                                var responseData = new DataMapItem
                                {
                                    FieldID = output.FieldID
                                };

                                if (additionCount > 0 && i == lastIndex)
                                {
                                    try
                                    {
                                        var messagesJson = JArray.Parse(output.Value.ToStringSafe());
                                        for (var j = 0; j < messagesJson.Count; j++)
                                        {
                                            var adiMessage = new Addition
                                            {
                                                Code = messagesJson[j]["MessageCode"].ToStringSafe(),
                                                Text = messagesJson[j]["MessageText"].ToStringSafe()
                                            };
                                            response.Message.Additions.Add(adiMessage);
                                        }
                                    }
                                    catch (Exception exception)
                                    {
                                        var adiMessage = new Addition
                                        {
                                            Code = "E001",
                                            Text = exception.ToMessage()
                                        };
                                        logger.Warning("[{LogCategory}] [{GlobalID}] " + adiMessage.Text, "Transaction/Additions", request.Transaction.GlobalID);
                                        response.Message.Additions.Add(adiMessage);
                                    }
                                    continue;
                                }

                                if (ModuleConfiguration.IsDataMasking == true && (ModuleConfiguration.MaskingMethod == "Syn" || ModuleConfiguration.MaskingMethod == "Aes"))
                                {
                                    var correlationID = response.CorrelationID;
                                    foreach (var masking in outputContract.Maskings)
                                    {
                                        if (outputContract.Type == "Form")
                                        {
                                            outputJson = JObject.Parse(output.Value.ToStringSafe());
                                            var jObject = (JObject)outputJson;
                                            SetDataMasking(correlationID, masking, jObject);
                                            output.Value = outputJson;
                                        }
                                        else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                                        {
                                            outputJson = JArray.Parse(output.Value.ToStringSafe());
                                            if (outputJson.Count > 0)
                                            {
                                                foreach (JObject jObject in outputJson)
                                                {
                                                    SetDataMasking(correlationID, masking, jObject);
                                                    output.Value = outputJson;
                                                }
                                            }
                                        }
                                    }
                                }

                                if (model == null)
                                {
                                    if (outputContract.ModelID == "Unknown")
                                    {
                                        if (outputContract.Type == "Form")
                                        {
                                            outputJson = JObject.Parse(output.Value.ToStringSafe());
                                            var jObject = (JObject)outputJson;
                                            foreach (var property in jObject.Properties())
                                            {
                                                if (outputContract.Fields.Contains(property.Name) == false)
                                                {
                                                    applicationResponse.ExceptionText = $"{outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                    return applicationResponse;
                                                }
                                            }
                                        }
                                        else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                                        {
                                            outputJson = JArray.Parse(output.Value.ToStringSafe());
                                            if (outputJson.Count > 0)
                                            {
                                                var jObject = (JObject)outputJson.First;
                                                foreach (var property in jObject.Properties())
                                                {
                                                    if (outputContract.Fields.Contains(property.Name) == false)
                                                    {
                                                        applicationResponse.ExceptionText = $"{outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                        return applicationResponse;
                                                    }
                                                }
                                            }
                                        }
                                        else if (outputContract.Type == "Chart")
                                        {
                                            outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        }
                                        else if (outputContract.Type == "Dynamic")
                                        {
                                            outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        }
                                    }
                                    else if (outputContract.ModelID == "Dynamic")
                                    {
                                        if (outputContract.Type == "Form")
                                        {
                                            outputJson = JObject.Parse(output.Value.ToStringSafe());
                                        }
                                        else if (outputContract.Type == "Grid")
                                        {
                                            outputJson = JArray.Parse(output.Value.ToStringSafe());
                                        }
                                        else if (outputContract.Type == "Chart")
                                        {
                                            outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        }
                                        else if (outputContract.Type == "DataSet")
                                        {
                                            outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        }
                                        else if (outputContract.Type == "Dynamic")
                                        {
                                            outputJson = JToken.Parse(output.Value.ToStringSafe());
                                        }
                                    }
                                }
                                else
                                {
                                    if (outputContract.Type == "Form")
                                    {
                                        outputJson = JObject.Parse(output.Value.ToStringSafe());
                                        var jObject = (JObject)outputJson;
                                        foreach (var property in jObject.Properties())
                                        {
                                            if (model.Columns.IsContain(property.Name) == false)
                                            {
                                                applicationResponse.ExceptionText = $"'{model.Name}' {outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                return applicationResponse;
                                            }
                                        }
                                    }
                                    else if (outputContract.Type == "Grid" || outputContract.Type == "DataSet")
                                    {
                                        outputJson = JArray.Parse(output.Value.ToStringSafe());
                                        if (outputJson.Count > 0)
                                        {
                                            var jObject = (JObject)outputJson.First;
                                            foreach (var property in jObject.Properties())
                                            {
                                                if (model.Columns.IsContain(property.Name) == false)
                                                {
                                                    applicationResponse.ExceptionText = $"'{model.Name}' {outputContract.Type} 출력 모델에 '{property.Name}' 항목 확인 필요";
                                                    return applicationResponse;
                                                }
                                            }
                                        }
                                    }
                                    else if (outputContract.Type == "Chart")
                                    {
                                        outputJson = JToken.Parse(output.Value.ToStringSafe());
                                    }
                                    else if (outputContract.Type == "Dynamic")
                                    {
                                        outputJson = JToken.Parse(output.Value.ToStringSafe());
                                    }
                                }

                                responseData.Value = outputJson;
                                response.Result.DataSet.Add(responseData);
                            }
                        }
                    }
                    break;
            }

            return applicationResponse;
        }

        public void SetDataMasking(string correlationID, Masking masking, JObject jObject)
        {
            ArgumentNullException.ThrowIfNull(masking);

            var targetFieldID = masking.TargetFieldID;
            ArgumentNullException.ThrowIfNull(jObject);
            var targetField = jObject[targetFieldID];
            if (targetField != null)
            {
                var targetFieldValue = targetField.ToStringSafe();
                if (ModuleConfiguration.MaskingMethod == "Syn")
                {
                    jObject[targetFieldID + "_$MASKING"] = SynCryptoHelper.Encrypt(targetFieldValue, correlationID);
                }
                else
                {
                    var (iv, encrypted) = CryptoHelper.AesEncode(targetFieldValue, correlationID);
                    jObject[targetFieldID + "_$MASKING"] = $"{iv}|{encrypted}";
                }

                var matchPattern = masking.MatchPattern;
                if (string.IsNullOrWhiteSpace(matchPattern))
                {
                    jObject[targetFieldID] = targetFieldValue.Replace(0, targetFieldValue.Length, "".PadLeft(targetFieldValue.Length, ModuleConfiguration.MaskingChar));
                }
                else
                {
                    var regex = new Regex(matchPattern);
                    var matches = regex.Matches(targetFieldValue);
                    foreach (Match match in matches)
                    {
                        targetFieldValue = targetFieldValue.Replace(match.Index, match.Length, "".PadLeft(match.Length, ModuleConfiguration.MaskingChar));
                    }

                    jObject[targetFieldID] = targetFieldValue;
                }
            }
        }

        public void SetInputDefaultValue(DefaultValue defaultValue, DatabaseColumn? column, DataMapItem tempReqInput)
        {
            ArgumentNullException.ThrowIfNull(tempReqInput);

            if (column == null)
            {
                tempReqInput.Value = "";
            }
            else
            {
                switch (column.DataType)
                {
                    case "String":
                        tempReqInput.Value = defaultValue.String;
                        break;
                    case "Int32":
                        tempReqInput.Value = defaultValue.Integer;
                        break;
                    case "Boolean":
                        tempReqInput.Value = defaultValue.Boolean;
                        break;
                    case "DateTime":
                        if (DateTime.TryParseExact(defaultValue.String, "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateValue) == true)
                        {
                            tempReqInput.Value = dateValue;
                        }
                        else
                        {
                            tempReqInput.Value = DateTime.Now;
                        }
                        break;
                    default:
                        tempReqInput.Value = "";
                        break;
                }
            }
        }

        public void MappingTransactionInputsValue(TransactionObject transactionObject, int modelInputIndex, ModelInputContract modelInputContract, JObject formOutput)
        {
            ArgumentNullException.ThrowIfNull(transactionObject);
            ArgumentNullException.ThrowIfNull(formOutput);

            var transactInputs = transactionObject.Inputs;
            var inputCount = 0;
            var inputOffset = 0;
            for (var i = 0; i < transactionObject.InputsItemCount.Count; i++)
            {
                inputCount = transactionObject.InputsItemCount[i];

                if (i >= modelInputIndex)
                {
                    break;
                }

                inputOffset += inputCount;
            }

            var inputs = transactInputs.Skip(inputOffset).Take(inputCount).ToList();
            static TransactField? FindCustomField(List<TransactField> parameters, string fieldID)
            {
                return parameters.FirstOrDefault(parameter => parameter.FieldID == fieldID);
            }

            static TransactField? FindField(List<TransactField> parameters, string fieldID)
            {
                ArgumentNullException.ThrowIfNull(parameters, "source");
                if (parameters.GetType() != typeof(List<TransactField>))
                {
                    return FindCustomField(parameters, fieldID);
                }
                foreach (var parameter in CollectionsMarshal.AsSpan(parameters))
                {
                    if (parameter.FieldID == fieldID)
                    {
                        return parameter;
                    }
                }
                return null;
            }

            ArgumentNullException.ThrowIfNull(modelInputContract);
            if (modelInputContract.Type == "Row")
            {
                if (inputs.Count > 0)
                {
                    var serviceParameters = inputs[0];

                    foreach (var item in formOutput)
                    {
                        var fieldItem = FindField(serviceParameters, item.Key);
                        if (fieldItem != null)
                        {
                            if (item.Value == null)
                            {
                                fieldItem.Value = null;
                            }
                            else
                            {
                                fieldItem.Value = ((JValue)item.Value).Value;
                            }
                        }
                    }
                }
            }
            else if (modelInputContract.Type == "List")
            {
                if (inputs.Count > 0)
                {
                    var findParameters = inputs[0];

                    foreach (var item in formOutput)
                    {
                        var findItem = FindField(findParameters, item.Key);
                        if (findItem != null)
                        {
                            for (var i = 0; i < inputs.Count; i++)
                            {
                                var serviceParameters = inputs[i];

                                var fieldItem = FindField(serviceParameters, item.Key);
                                if (fieldItem != null)
                                {
                                    if (item.Value == null)
                                    {
                                        fieldItem.Value = null;
                                    }
                                    else
                                    {
                                        fieldItem.Value = ((JValue)item.Value).Value;
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        private static string ToResultJson(string? commandType, object? resultJson)
        {
            var json = resultJson == null ? "[]" : resultJson.ToString().ToStringSafe();
            if (commandType != "C")
            {
                return json;
            }

            var commandResults = JArray.Parse(json);
            var dataMapItems = commandResults.Select((commandResult, index) => new JObject
            {
                ["id"] = $"FormData{index}",
                ["value"] = commandResult
            });
            return new JArray(dataMapItems).ToString(Formatting.None);
        }

        public async Task<ApplicationResponse> SequentialRequestDataTransactionAsync(TransactionRequest request, TransactionObject transactionObject, SequentialOption sequentialOption, List<ModelInputContract> inputContracts, List<ModelOutputContract> outputContracts, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            ArgumentNullException.ThrowIfNull(transactionObject);

            ArgumentNullException.ThrowIfNull(outputContracts);

            var responseObject = new ApplicationResponse
            {
                Acknowledge = AcknowledgeType.Failure
            };

            try
            {
                ArgumentNullException.ThrowIfNull(sequentialOption);

                var transactionID = string.IsNullOrWhiteSpace(sequentialOption.TransactionID) ? request.Transaction.TransactionID : sequentialOption.TransactionID;
                var serviceID = string.IsNullOrWhiteSpace(sequentialOption.ServiceID) ? transactionObject.ServiceID : sequentialOption.ServiceID;

                var transactionApplicationID = transactionObject.TransactionID.Split("|")[0];
                var transactionProjectID = transactionObject.TransactionID.Split("|")[1];

                var routeSegmentID = $"{transactionApplicationID}|{transactionProjectID}|{sequentialOption.CommandType}|{request.Environment}";

                var transactionUserWorkID = request.LoadOptions?.Get<string>("work-id").ToStringSafe();
                if (!string.IsNullOrWhiteSpace(transactionUserWorkID))
                {
                    routeSegmentID = transactionUserWorkID + "|" + routeSegmentID;
                }

                var messageServerUrl = TransactionMapper.GetRoutingCommandUri(routeSegmentID);

                if (string.IsNullOrWhiteSpace(messageServerUrl))
                {
                    responseObject.ExceptionText = $"routeSegmentID: {routeSegmentID} 환경변수 확인";
                    return responseObject;
                }

                var dynamicRequest = new DynamicRequest
                {
                    AccessToken = request.AccessToken,
                    Action = request.Action,
                    ClientTag = request.ClientTag,
                    Environment = request.Environment,
                    RequestID = request.RequestID,
                    GlobalID = request.Transaction.GlobalID,
                    Version = request.Version,
                    LoadOptions = transactionObject.LoadOptions,
                    IsTransaction = transactionObject.TransactionScope,
                    ReturnType = Enum.Parse<ExecuteDynamicTypeObject>(transactionObject.ReturnType)
                };
                var dynamicObjects = new List<QueryObject>();

                var transactInputs = transactionObject.Inputs;

                var inputOffset = 0;

                if (transactionObject.InputsItemCount.Count == 0)
                {
                    var queryObject = new QueryObject
                    {
                        QueryID = string.Concat(transactionApplicationID, "|", transactionProjectID, "|", transactionID, "|", serviceID, "00")
                    };

                    var baseFieldRelations = new List<BaseFieldRelation?>();
                    var jsonObjectTypes = new List<JsonObjectType>();
                    foreach (var item in outputContracts)
                    {
                        var jsonObjectType = Enum.Parse<JsonObjectType>(item.Type + "Json");
                        jsonObjectTypes.Add(jsonObjectType);

                        if (jsonObjectType == JsonObjectType.AdditionJson)
                        {
                            queryObject.JsonObject = jsonObjectType;
                        }

                        if (item.BaseFieldRelation != null)
                        {
                            baseFieldRelations.Add(item.BaseFieldRelation);
                        }
                    }
                    queryObject.JsonObjects = jsonObjectTypes;
                    queryObject.Parameters = [];
                    queryObject.BaseFieldMappings = [];
                    queryObject.BaseFieldRelations = baseFieldRelations;
                    queryObject.IgnoreResult = false;
                    dynamicObjects.Add(queryObject);
                }
                else
                {
                    for (var i = 0; i < transactionObject.InputsItemCount.Count; i++)
                    {
                        var inputCount = transactionObject.InputsItemCount[i];
                        if (inputCount > 0 && (inputContracts ?? throw new ArgumentNullException(nameof(inputContracts))).Count > 0)
                        {
                            var inputContract = inputContracts[i];
                            var inputs = transactInputs.Skip(inputOffset).Take(inputCount).ToList();

                            for (var j = 0; j < inputs.Count; j++)
                            {
                                var serviceParameters = inputs[j];

                                var queryObject = new QueryObject
                                {
                                    QueryID = string.Concat(transactionApplicationID, "|", transactionProjectID, "|", transactionID, "|", serviceID, i.ToString().PadLeft(2, '0'))
                                };

                                var baseFieldRelations = new List<BaseFieldRelation?>();
                                var jsonObjectTypes = new List<JsonObjectType>();
                                foreach (var item in outputContracts)
                                {
                                    var jsonObjectType = Enum.Parse<JsonObjectType>(item.Type + "Json");
                                    jsonObjectTypes.Add(jsonObjectType);

                                    if (jsonObjectType == JsonObjectType.AdditionJson)
                                    {
                                        queryObject.JsonObject = jsonObjectType;
                                    }

                                    if (item.BaseFieldRelation != null)
                                    {
                                        baseFieldRelations.Add(item.BaseFieldRelation);
                                    }
                                }
                                queryObject.JsonObjects = jsonObjectTypes;

                                var parameters = new List<DynamicParameter>();
                                foreach (var item in serviceParameters)
                                {
                                    parameters.Append(item.FieldID, Enum.Parse<DbType>(item.DataType), item.Value);
                                }

                                queryObject.Parameters = parameters;
                                queryObject.BaseFieldMappings = inputContract.BaseFieldMappings;
                                queryObject.BaseFieldRelations = baseFieldRelations;
                                queryObject.IgnoreResult = inputContract.IgnoreResult;
                                dynamicObjects.Add(queryObject);
                            }
                        }
                        else
                        {
                            var queryObject = new QueryObject
                            {
                                QueryID = string.Concat(transactionApplicationID, "|", transactionProjectID, "|", transactionID, "|", serviceID, i.ToString().PadLeft(2, '0'))
                            };

                            var baseFieldRelations = new List<BaseFieldRelation?>();
                            var jsonObjectTypes = new List<JsonObjectType>();
                            foreach (var item in outputContracts)
                            {
                                var jsonObjectType = Enum.Parse<JsonObjectType>(item.Type + "Json");
                                jsonObjectTypes.Add(jsonObjectType);

                                if (jsonObjectType == JsonObjectType.AdditionJson)
                                {
                                    queryObject.JsonObject = jsonObjectType;
                                }

                                if (item.BaseFieldRelation != null)
                                {
                                    baseFieldRelations.Add(item.BaseFieldRelation);
                                }
                            }
                            queryObject.JsonObjects = jsonObjectTypes;
                            queryObject.Parameters = [];
                            queryObject.BaseFieldMappings = [];
                            queryObject.BaseFieldRelations = baseFieldRelations;
                            queryObject.IgnoreResult = false;
                            dynamicObjects.Add(queryObject);
                        }

                        inputOffset += inputCount;
                    }
                }

                dynamicRequest.DynamicObjects = dynamicObjects;
                dynamicRequest.ClientTag = transactionObject.ClientTag;

                var restRequest = new RestRequest(messageServerUrl, Method.Post);

                restRequest.AddHeader("Content-Type", "application/json");
                restRequest.AddHeader("AuthorizationKey", ModuleConfiguration.AuthorizationKey);
                var json = JsonConvert.SerializeObject(dynamicRequest);
                restRequest.AddParameter("application/json", json, ParameterType.RequestBody);

                DynamicResponse? response;
                var restResponse = await restClient.ExecuteAsync(restRequest, cancellationToken);

                if (restResponse.StatusCode == HttpStatusCode.OK)
                {
                    var content = restResponse.Content;
                    if (content != null)
                    {
                        if (dynamicRequest.ReturnType == ExecuteDynamicTypeObject.Xml)
                        {
                            response = new DynamicResponse
                            {
                                ResultObject = content
                            };
                        }
                        else
                        {
                            response = JsonConvert.DeserializeObject<DynamicResponse>(content);
                            response ??= new DynamicResponse();
                        }

                        responseObject.Acknowledge = response.Acknowledge;

                        if (responseObject.Acknowledge == AcknowledgeType.Success)
                        {
                            switch (dynamicRequest.ReturnType)
                            {
                                case ExecuteDynamicTypeObject.Json:
                                    responseObject.ResultMeta = response.ResultMeta;
                                    responseObject.ResultJson = ToResultJson(sequentialOption.CommandType, response.ResultJson);
                                    break;
                                case ExecuteDynamicTypeObject.Scalar:
                                    responseObject.ResultObject = response.ResultObject;
                                    break;
                                case ExecuteDynamicTypeObject.NonQuery:
                                    responseObject.ResultInteger = response.ResultInteger;
                                    break;
                                case ExecuteDynamicTypeObject.SQLText:
                                    responseObject.ResultJson = response.ResultJson == null ? "[]" : response.ResultJson.ToString();
                                    break;
                                case ExecuteDynamicTypeObject.SchemeOnly:
                                    responseObject.ResultJson = response.ResultJson == null ? "[]" : response.ResultJson.ToString();
                                    break;
                                case ExecuteDynamicTypeObject.CodeHelp:
                                    responseObject.ResultJson = response.ResultJson == null ? "[]" : response.ResultJson.ToString();
                                    break;
                                case ExecuteDynamicTypeObject.Xml:
                                    responseObject.ResultObject = response.ResultObject as string;
                                    break;
                                case ExecuteDynamicTypeObject.DynamicJson:
                                    responseObject.ResultJson = response.ResultJson == null ? "[]" : response.ResultJson.ToString();
                                    break;
                            }
                        }
                        else
                        {
                            responseObject.ExceptionText = response.ExceptionText;
                        }
                    }
                    else
                    {
                        responseObject.ExceptionText = $"AP X-Requested Response Error: {restResponse.Content}";
                    }
                }
                else
                {
                    responseObject.ExceptionText = $"AP X-Requested Transfort Error: {restResponse.ErrorMessage}";
                }
            }
            catch (Exception exception)
            {
                responseObject.ExceptionText = exception.ToMessage();
                if (ModuleConfiguration.IsLogServer == true)
                {
                    loggerClient.ProgramMessageLogging(request.Transaction.GlobalID, "N", responseObject.ExceptionText, "Transaction/SequentialRequestDataTransaction", (string error) =>
                    {
                        logger.Error("[{LogCategory}] [{GlobalID}] " + "fallback error: " + error + ", " + responseObject.ExceptionText, "Transaction/SequentialRequestDataTransaction", request.Transaction.GlobalID);
                    });
                }
                else
                {
                    logger.Error("[{LogCategory}] [{GlobalID}] " + responseObject.ExceptionText, "Transaction/SequentialRequestDataTransaction", request.Transaction.GlobalID);
                }
            }

            return responseObject;
        }

        public async Task<ApplicationResponse> RequestDataTransactionAsync(TransactionRequest request, TransactionInfo transactionInfo, TransactionObject transactionObject, List<ModelInputContract> inputContracts, List<ModelOutputContract> outputContracts, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            ArgumentNullException.ThrowIfNull(outputContracts);

            var responseObject = new ApplicationResponse
            {
                Acknowledge = AcknowledgeType.Failure
            };

            try
            {
                ArgumentNullException.ThrowIfNull(transactionObject);

                var transactionApplicationID = transactionObject.TransactionID.Split("|")[0];
                var transactionProjectID = transactionObject.TransactionID.Split("|")[1];
                var routeSegmentID = $"{transactionApplicationID}|{transactionProjectID}|{request.Transaction.CommandType}|{request.Environment}";

                var transactionUserWorkID = request.LoadOptions?.Get<string>("work-id").ToStringSafe();
                if (!string.IsNullOrWhiteSpace(transactionUserWorkID))
                {
                    routeSegmentID = transactionUserWorkID + "|" + routeSegmentID;
                }

                var messageServerUrl = TransactionMapper.GetRoutingCommandUri(routeSegmentID);

                if (string.IsNullOrWhiteSpace(messageServerUrl))
                {
                    responseObject.ExceptionText = $"routeSegmentID: {routeSegmentID} 환경변수 확인";
                    return responseObject;
                }

                var dynamicRequest = new DynamicRequest
                {
                    AccessToken = request.AccessToken,
                    Action = request.Action,
                    ClientTag = request.ClientTag,
                    Environment = request.Environment,
                    RequestID = request.RequestID,
                    GlobalID = request.Transaction.GlobalID,
                    Version = request.Version,
                    LoadOptions = transactionObject.LoadOptions,
                    IsTransaction = transactionObject.TransactionScope,
                    ReturnType = Enum.Parse<ExecuteDynamicTypeObject>(transactionObject.ReturnType)
                };
                var dynamicObjects = new List<QueryObject>();

                var transactInputs = transactionObject.Inputs;

                var inputOffset = 0;

                if (transactionObject.InputsItemCount.Count <= 0)
                {
                    var queryObject = new QueryObject
                    {
                        QueryID = string.Concat(transactionObject.TransactionID, "|", transactionObject.ServiceID, "00")
                    };

                    var baseFieldRelations = new List<BaseFieldRelation?>();
                    var jsonObjectTypes = new List<JsonObjectType>();
                    foreach (var item in outputContracts)
                    {
                        var jsonObjectType = Enum.Parse<JsonObjectType>(item.Type + "Json");
                        jsonObjectTypes.Add(jsonObjectType);

                        if (jsonObjectType == JsonObjectType.AdditionJson)
                        {
                            queryObject.JsonObject = jsonObjectType;
                        }

                        if (item.BaseFieldRelation != null)
                        {
                            baseFieldRelations.Add(item.BaseFieldRelation);
                        }
                    }
                    queryObject.JsonObjects = jsonObjectTypes;
                    queryObject.Parameters = [];
                    queryObject.BaseFieldMappings = [];
                    queryObject.BaseFieldRelations = baseFieldRelations;
                    queryObject.IgnoreResult = false;
                    dynamicObjects.Add(queryObject);
                }
                else
                {
                    for (var i = 0; i < transactionObject.InputsItemCount.Count; i++)
                    {
                        var inputCount = transactionObject.InputsItemCount[i];
                        if (inputCount > 0 && (inputContracts ?? throw new ArgumentNullException(nameof(inputContracts))).Count > 0)
                        {
                            var inputContract = inputContracts[i];
                            var inputs = transactInputs.Skip(inputOffset).Take(inputCount).ToList();

                            for (var j = 0; j < inputs.Count; j++)
                            {
                                var serviceParameters = inputs[j];

                                var queryObject = new QueryObject
                                {
                                    QueryID = string.Concat(transactionObject.TransactionID, "|", transactionObject.ServiceID, i.ToString().PadLeft(2, '0'))
                                };

                                var baseFieldRelations = new List<BaseFieldRelation?>();
                                var jsonObjectTypes = new List<JsonObjectType>();
                                foreach (var item in outputContracts)
                                {
                                    var jsonObjectType = Enum.Parse<JsonObjectType>(item.Type + "Json");
                                    jsonObjectTypes.Add(jsonObjectType);

                                    if (jsonObjectType == JsonObjectType.AdditionJson)
                                    {
                                        queryObject.JsonObject = jsonObjectType;
                                    }

                                    if (item.BaseFieldRelation != null)
                                    {
                                        baseFieldRelations.Add(item.BaseFieldRelation);
                                    }
                                }
                                queryObject.JsonObjects = jsonObjectTypes;

                                var parameters = new List<DynamicParameter>();
                                foreach (var item in serviceParameters)
                                {
                                    parameters.Append(item.FieldID, Enum.Parse<DbType>(item.DataType), item.Value);
                                }

                                queryObject.Parameters = parameters;
                                queryObject.BaseFieldMappings = inputContract.BaseFieldMappings;
                                queryObject.BaseFieldRelations = baseFieldRelations;
                                queryObject.IgnoreResult = inputContract.IgnoreResult;
                                dynamicObjects.Add(queryObject);
                            }
                        }
                        else
                        {
                            var queryObject = new QueryObject
                            {
                                QueryID = string.Concat(transactionObject.TransactionID, "|", transactionObject.ServiceID, i.ToString().PadLeft(2, '0'))
                            };

                            var baseFieldRelations = new List<BaseFieldRelation?>();
                            var jsonObjectTypes = new List<JsonObjectType>();
                            foreach (var item in outputContracts)
                            {
                                var jsonObjectType = Enum.Parse<JsonObjectType>(item.Type + "Json");
                                jsonObjectTypes.Add(jsonObjectType);

                                if (jsonObjectType == JsonObjectType.AdditionJson)
                                {
                                    queryObject.JsonObject = jsonObjectType;
                                }

                                if (item.BaseFieldRelation != null)
                                {
                                    baseFieldRelations.Add(item.BaseFieldRelation);
                                }
                            }
                            queryObject.JsonObjects = jsonObjectTypes;
                            queryObject.Parameters = [];
                            queryObject.BaseFieldMappings = [];
                            queryObject.BaseFieldRelations = baseFieldRelations;
                            queryObject.IgnoreResult = false;
                            dynamicObjects.Add(queryObject);
                        }

                        inputOffset += inputCount;
                    }
                }

                dynamicRequest.DynamicObjects = dynamicObjects;
                dynamicRequest.ClientTag = transactionObject.ClientTag;

                DynamicResponse? response = null;

                if (messageServerUrl.IndexOf("event://") > -1)
                {
                    var moduleEventName = messageServerUrl.Replace("event://", "");
                    var type = Assembly.Load(moduleEventName.Split(".")[0])?.GetType(moduleEventName);
                    if (type != null)
                    {
                        var instance = Activator.CreateInstance(type, dynamicRequest);
                        if (instance == null)
                        {
                            response = new DynamicResponse
                            {
                                ExceptionText = $"moduleEventName: {moduleEventName} 확인 필요"
                            };
                        }
                        else
                        {
                            var eventResponse = await mediator.Send(instance);
                            if (eventResponse != null)
                            {
                                response = JsonConvert.DeserializeObject<DynamicResponse>(JsonConvert.SerializeObject(eventResponse));
                            }
                            else
                            {
                                response = new DynamicResponse
                                {
                                    ExceptionText = $"moduleEventName: {moduleEventName} 확인 필요"
                                };
                            }
                        }
                    }
                    else
                    {
                        response = new DynamicResponse
                        {
                            ExceptionText = $"moduleEventName: {moduleEventName} 확인 필요"
                        };
                    }
                }
                else
                {
                    var restRequest = new RestRequest(messageServerUrl, Method.Post);

                    restRequest.AddHeader("Content-Type", "application/json");
                    restRequest.AddHeader("AuthorizationKey", ModuleConfiguration.AuthorizationKey);
                    var json = JsonConvert.SerializeObject(dynamicRequest);
                    restRequest.AddParameter("application/json", json, ParameterType.RequestBody);

                    var restResponse = await restClient.ExecuteAsync(restRequest, cancellationToken);

                    if (restResponse.StatusCode == HttpStatusCode.OK)
                    {
                        var content = restResponse.Content;
                        if (content != null)
                        {
                            if (dynamicRequest.ReturnType == ExecuteDynamicTypeObject.Xml)
                            {
                                response = new DynamicResponse
                                {
                                    ResultObject = content
                                };
                            }
                            else
                            {
                                response = JsonConvert.DeserializeObject<DynamicResponse>(content);
                                response ??= new DynamicResponse();
                            }
                        }
                    }
                    else
                    {
                        responseObject.ExceptionText = $"AP X-Requested Transfort Error: {restResponse.ErrorMessage}";
                    }
                }

                if (response != null)
                {
                    responseObject.Acknowledge = response.Acknowledge;

                    if (responseObject.Acknowledge == AcknowledgeType.Success)
                    {
                        switch (dynamicRequest.ReturnType)
                        {
                            case ExecuteDynamicTypeObject.Json:
                                responseObject.ResultMeta = response.ResultMeta;
                                responseObject.ResultJson = ToResultJson(request.Transaction.CommandType, response.ResultJson);
                                break;
                            case ExecuteDynamicTypeObject.Scalar:
                                responseObject.ResultObject = response.ResultObject;
                                break;
                            case ExecuteDynamicTypeObject.NonQuery:
                                responseObject.ResultInteger = response.ResultInteger;
                                break;
                            case ExecuteDynamicTypeObject.SQLText:
                                responseObject.ResultJson = response.ResultJson == null ? "[]" : response.ResultJson.ToString();
                                break;
                            case ExecuteDynamicTypeObject.SchemeOnly:
                                responseObject.ResultJson = response.ResultJson == null ? "[]" : response.ResultJson.ToString();
                                break;
                            case ExecuteDynamicTypeObject.CodeHelp:
                                responseObject.ResultJson = response.ResultJson == null ? "[]" : response.ResultJson.ToString();
                                break;
                            case ExecuteDynamicTypeObject.Xml:
                                responseObject.ResultObject = response.ResultObject as string;
                                break;
                            case ExecuteDynamicTypeObject.DynamicJson:
                                responseObject.ResultJson = response.ResultJson == null ? "[]" : response.ResultJson.ToString();
                                break;
                        }
                    }
                    else
                    {
                        if (string.IsNullOrWhiteSpace(response.ExceptionText))
                        {
                            responseObject.ExceptionText = $"GlobalID: {dynamicRequest.GlobalID} 거래 확인 필요";
                        }
                        else
                        {
                            responseObject.ExceptionText = response.ExceptionText;
                        }
                    }
                }
                else
                {
                    responseObject.ExceptionText = $"AP X-Requested {messageServerUrl} 확인 필요";
                }
            }
            catch (Exception exception)
            {
                responseObject.ExceptionText = exception.ToMessage();
                if (ModuleConfiguration.IsLogServer == true)
                {
                    loggerClient.ProgramMessageLogging(request.Transaction.GlobalID, "N", responseObject.ExceptionText, "Transaction/RequestDataTransaction", (string error) =>
                    {
                        logger.Error("[{LogCategory}] [{GlobalID}] " + "fallback error: " + error + ", " + responseObject.ExceptionText, "Transaction/RequestDataTransaction", request.Transaction.GlobalID);
                    });
                }
                else
                {
                    logger.Error("[{LogCategory}] [{GlobalID}] " + responseObject.ExceptionText, "Transaction/RequestDataTransaction", request.Transaction.GlobalID);
                }
            }

            return responseObject;
        }

        public JArray ToJson(string? val)
        {
            var result = new JArray();

            if (val != null)
            {
                var delimeter = '｜';
                var newline = '↵';
                var lines = val.Split(newline);
                var headers = lines[0].Split(delimeter);

                for (var i = 0; i < headers.Length; i++)
                {
                    headers[i] = Regex.Replace(headers[i], @"(^[\s""]+|[\s""]+$)", "");
                }

                var lineLength = lines.Length;
                for (var i = 1; i < lineLength; i++)
                {
                    var row = lines[i].Split(delimeter);
                    var item = new JObject();
                    for (var j = 0; j < headers.Length; j++)
                    {
                        item[headers[j]] = ToDynamic(row[j]);
                    }
                    result.Add(item);
                }
            }

            return result;
        }

        public dynamic ToDynamic(string val)
        {
            dynamic result;

            ArgumentNullException.ThrowIfNull(val);
            if (val == "true" || val == "True" || val == "TRUE")
            {
                result = true;
            }
            else if (val == "false" || val == "False" || val == "FALSE")
            {
                result = false;
            }
            else if (val.Length > 1 && !val.Contains('.') && val.StartsWith('0') == true)
            {
                result = val;
            }
            else if (MyRegex().IsMatch(val) == true)
            {
                var isParsable = int.TryParse(val, out var intValue);
                if (isParsable == true)
                {
                    result = intValue;
                }
                else
                {
                    isParsable = float.TryParse(val, out var floatValue);
                    if (isParsable == true)
                    {
                        result = floatValue;
                    }
                    else
                    {
                        result = 0;
                    }
                }
            }
            else if (MyRegex1().IsMatch(val) == true)
            {
                result = DateTime.TryParse(val, out var dateTimeValue) == true ? dateTimeValue : val;
            }
            else
            {
                result = val;
            }

            return result;
        }

        public void DefaultResponseHeaderConfiguration(TransactionRequest request, TransactionResponse response, int transactionRouteCount)
        {
            ArgumentNullException.ThrowIfNull(request);

            request.AcceptDateTime = DateTime.Now;
            ArgumentNullException.ThrowIfNull(response);
            response.AcceptDateTime = request.AcceptDateTime;

            response.CorrelationID = request.RequestID;
            response.Environment = request.Environment;
            response.Version = request.Version;
            response.System.ProgramID = request.System.ProgramID;
            response.System.LocaleID = request.System.LocaleID;
            response.System.HostName = GlobalConfiguration.HostName;
            response.System.PathName = "event";
            response.Transaction.GlobalID = request.Transaction.GlobalID;
            response.Transaction.BusinessID = request.Transaction.BusinessID;
            response.Transaction.TransactionID = request.Transaction.TransactionID;
            response.Transaction.FunctionID = request.Transaction.FunctionID;
            response.Transaction.CommandType = request.Transaction.CommandType;
            response.Transaction.SimulationType = request.Transaction.SimulationType;
            response.Transaction.TerminalGroupID = request.Transaction.TerminalGroupID;
            response.Transaction.OperatorID = request.Transaction.OperatorID;
            response.Transaction.ScreenID = request.Transaction.ScreenID;
            response.Transaction.StartTraceID = request.Transaction.StartTraceID;
            response.Transaction.CompressionYN = request.Transaction.CompressionYN;
            response.Transaction.DataFormat = request.Transaction.DataFormat;
            response.System.Routes = request.System.Routes;

            if (transactionRouteCount >= 0 && response.System.Routes.Count > transactionRouteCount)
            {
                var route = response.System.Routes[transactionRouteCount];
                route.SystemID = GlobalConfiguration.SystemID;
                route.HostName = GlobalConfiguration.HostName;
                route.Environment = request.Environment;
                route.AcceptTick = DateTime.UtcNow.GetJavascriptTime();
            }
        }

        [GeneratedRegex(@"^\s*-?(\d*\.?\d+|\d+\.?\d*)(e[-+]?\d+)?\s*$")]
        private static partial Regex MyRegex();
        [GeneratedRegex(@"(\d{4}-[01]\d-[0-3]\dT[0-2]\d:[0-5]\d:[0-5]\d\.\d+([+-][0-2]\d:[0-5]\d|Z))|(\d{4}-[01]\d-[0-3]\dT[0-2]\d:[0-5]\d:[0-5]\d([+-][0-2]\d:[0-5]\d|Z))|(\d{4}-[01]\d-[0-3]\dT[0-2]\d:[0-5]\d([+-][0-2]\d:[0-5]\d|Z))")]
        private static partial Regex MyRegex1();
    }
}


