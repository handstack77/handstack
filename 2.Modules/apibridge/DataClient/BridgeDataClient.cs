using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using apibridge.Encapsulation;
using apibridge.Entity;
using apibridge.Extensions;
using apibridge.Services;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.DataObject;
using HandStack.Web.MessageContract.Enumeration;
using HandStack.Web.MessageContract.Message;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace apibridge.DataClient
{
    public sealed class BridgeDataClient(IHttpClientFactory httpClientFactory, ApiServerSupervisor supervisor, Serilog.ILogger logger) : IBridgeDataClient
    {
        private readonly IHttpClientFactory httpClientFactory = httpClientFactory;
        private readonly ApiServerSupervisor supervisor = supervisor;
        private readonly Serilog.ILogger logger = logger;

        public async Task ExecuteDynamicBridgeMap(DynamicRequest request, DynamicResponse response, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(response);
            response.Acknowledge = AcknowledgeType.Failure;

            if (request.DynamicObjects == null || request.DynamicObjects.Count == 0)
            {
                response.ExceptionText = "거래 요청 정보 확인 필요: DynamicObjects가 비어 있습니다";
                return;
            }

            if (request.ReturnType != ExecuteDynamicTypeObject.Json && request.ReturnType != ExecuteDynamicTypeObject.DynamicJson)
            {
                response.ExceptionText = "지원하지 않는 결과 타입. Json 또는 DynamicJson만 지원합니다";
                return;
            }

            var bridgeMaps = new List<(QueryObject QueryObject, BridgeMap BridgeMap)>();
            foreach (var queryObject in request.DynamicObjects)
            {
                var bridgeMap = BridgeMapper.GetBridgeMap(queryObject.QueryID);
                if (bridgeMap == null)
                {
                    response.ExceptionText = $"QueryID - {queryObject.QueryID}에 대한 apibridge 매핑 정보 필요";
                    return;
                }

                if (bridgeMap.Use == false)
                {
                    response.ExceptionText = $"QueryID - {queryObject.QueryID} 비활성 계약 확인 필요";
                    return;
                }

                if (bridgeMap.Kind == BridgeMapKinds.Management && ModuleConfiguration.IsManagementActionAllowed(bridgeMap.Action) == false)
                {
                    response.ExceptionText = $"QueryID - {queryObject.QueryID} 허용되지 않은 관리 동작 '{bridgeMap.Action}'. apibridge module.json TransactionManagementActions 확인 필요";
                    return;
                }

                bridgeMaps.Add((queryObject, bridgeMap));
            }

            var resultMeta = new List<string>();
            var resultJson = new List<JObject>();
            var additionalData = new MappedTable();
            var outputIndex = 0;
            try
            {
                foreach (var (queryObject, bridgeMap) in bridgeMaps)
                {
                    if (ModuleConfiguration.IsTransactionLogging == true || bridgeMap.TransactionLog == true)
                    {
                        logger.Information("[{LogCategory}] [{GlobalID}] QueryID: {QueryID}, Kind: {Kind}", "BridgeDataClient/Execute", request.GlobalID, bridgeMap.QueryID, bridgeMap.Kind);
                    }

                    var parameters = BuildParameters(bridgeMap, queryObject);
                    var execution = bridgeMap.Kind == BridgeMapKinds.Management
                        ? await ExecuteManagementAsync(bridgeMap, parameters, cancellationToken)
                        : await ExecuteRequestAsync(bridgeMap, parameters, request.GlobalID, cancellationToken);

                    if (execution.Error != null)
                    {
                        response.ResultMeta = resultMeta;
                        response.ResultJson = resultJson;
                        response.ExceptionText = $"QueryID - {queryObject.QueryID} {execution.Error}";
                        return;
                    }

                    if (queryObject.IgnoreResult == true)
                    {
                        continue;
                    }

                    foreach (var output in execution.Outputs)
                    {
                        var jsonObjectType = ResolveJsonObjectType(queryObject, outputIndex, output.Type);
                        switch (jsonObjectType)
                        {
                            case JsonObjectType.GridJson:
                                resultMeta.Add(output.Table.ToMeta());
                                resultJson.Add(new JObject { ["ID"] = "GridData" + outputIndex.ToString(CultureInfo.InvariantCulture), ["Value"] = output.Table.ToGridValue() });
                                break;
                            case JsonObjectType.AdditionJson:
                                MergeTable(additionalData, output.Table);
                                break;
                            default:
                                resultMeta.Add(output.Table.ToMeta());
                                resultJson.Add(new JObject { ["ID"] = "FormData" + outputIndex.ToString(CultureInfo.InvariantCulture), ["Value"] = output.Table.ToFormValue() });
                                break;
                        }

                        outputIndex++;
                    }
                }

                if (additionalData.Rows.Count > 0)
                {
                    resultJson.Add(new JObject { ["ID"] = "AdditionalData", ["Value"] = additionalData.ToGridValue() });
                }

                response.ResultMeta = resultMeta;
                response.ResultJson = resultJson;
                response.Acknowledge = AcknowledgeType.Success;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                response.ExceptionText = "요청이 취소됐습니다";
            }
            catch (InvalidOperationException exception)
            {
                response.ResultMeta = resultMeta;
                response.ResultJson = resultJson;
                response.ExceptionText = exception.Message;
            }
            catch (Exception exception)
            {
                response.ResultMeta = resultMeta;
                response.ResultJson = resultJson;
                response.ExceptionText = exception.ToMessage();
                logger.Error(exception, "[{LogCategory}] [{GlobalID}] apibridge 실행 오류", "BridgeDataClient/Execute", request.GlobalID);
            }
        }

        private async Task<BridgeExecution> ExecuteRequestAsync(BridgeMap bridgeMap, Dictionary<string, object?> parameters, string globalID, CancellationToken cancellationToken)
        {
            var serverID = TemplateBinder.Apply(bridgeMap.ServerID, parameters, TemplateTarget.Text).Trim();
            var definition = ApiServerRegistry.Get(serverID);
            if (definition == null)
            {
                return BridgeExecution.Fail($"서버 정의 '{serverID}'를 찾을 수 없습니다");
            }

            if (supervisor.IsAcceptingTraffic(definition, out var reason) == false)
            {
                return BridgeExecution.Fail(reason);
            }

            var path = TemplateBinder.Apply(bridgeMap.Path, parameters, TemplateTarget.PathSegment);
            if (BridgePathPolicy.TryNormalizePath(path, out var normalizedPath, out var pathError) == false)
            {
                return BridgeExecution.Fail($"path 확인 필요: {pathError}");
            }

            if (BridgePathPolicy.IsReservedPath(normalizedPath))
            {
                return BridgeExecution.Fail("/admin, /health 경로는 request로 호출할 수 없습니다");
            }

            var query = BuildQueryString(bridgeMap.QueryStrings, parameters);
            var method = new HttpMethod(bridgeMap.Method);
            using var httpRequest = new HttpRequestMessage(method, BridgePathPolicy.CombineUrl(definition.ResolvedBaseUrl, normalizedPath, query));
            httpRequest.Content = CreateContent(bridgeMap, parameters, method);
            foreach (var header in bridgeMap.Headers)
            {
                var value = TemplateBinder.Apply(header.Value, parameters, TemplateTarget.Text);
                AddHeader(httpRequest, header.Key, value);
            }

            if (string.IsNullOrWhiteSpace(globalID) == false)
            {
                httpRequest.Headers.TryAddWithoutValidation(BridgePathPolicy.GlobalIDHeaderName, globalID);
            }

            var timeout = ResolveTimeout(bridgeMap.Timeout, definition.RequestTimeoutSeconds);
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(TimeSpan.FromSeconds(timeout));
            var httpClient = httpClientFactory.CreateClient(ModuleConfiguration.ModuleID);
            string content;
            int statusCode;
            string reasonPhrase;
            string? mediaType;
            try
            {
                using var httpResponse = await httpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token);
                statusCode = (int)httpResponse.StatusCode;
                reasonPhrase = httpResponse.ReasonPhrase ?? "";
                mediaType = httpResponse.Content.Headers.ContentType?.MediaType;
                var read = await ReadCappedAsync(httpResponse.Content, ModuleConfiguration.MaxResponseBytes, timeoutSource.Token);
                if (read.Truncated)
                {
                    return BridgeExecution.Fail($"응답 크기가 MaxResponseBytes({ModuleConfiguration.MaxResponseBytes})를 넘었습니다");
                }

                content = read.Content;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
            {
                return BridgeExecution.Fail($"{definition.ServerID} 응답 시간 초과({timeout}초)");
            }
            catch (HttpRequestException exception)
            {
                return BridgeExecution.Fail($"{definition.ServerID} 연결 오류: {exception.Message}");
            }

            var token = ParseContent(content, mediaType);
            if (statusCode < 200 || statusCode >= 300)
            {
                return BridgeExecution.Fail($"{statusCode} {reasonPhrase}: {ExtractErrorMessage(token, content)}");
            }

            var execution = new BridgeExecution();
            var outputs = bridgeMap.Outputs.Count > 0 ? bridgeMap.Outputs : [new BridgeOutputMap { Type = "", Path = "" }];
            foreach (var output in outputs)
            {
                execution.Outputs.Add(new BridgeOutput(output.Type, ResponseMapper.ToTable(ResponseMapper.SelectPath(token, output.Path))));
            }

            return execution;
        }

        private async Task<BridgeExecution> ExecuteManagementAsync(BridgeMap bridgeMap, Dictionary<string, object?> parameters, CancellationToken cancellationToken)
        {
            var execution = new BridgeExecution();
            var outputType = bridgeMap.Outputs.FirstOrDefault()?.Type ?? "";
            if (bridgeMap.Action == "list")
            {
                var snapshots = JArray.FromObject(supervisor.GetSnapshots());
                execution.Outputs.Add(new BridgeOutput(string.IsNullOrWhiteSpace(outputType) ? "Grid" : outputType, ResponseMapper.ToTable(snapshots)));
                return execution;
            }

            var serverID = TemplateBinder.Apply(bridgeMap.ServerID, parameters, TemplateTarget.Text).Trim();
            if (BridgePathPolicy.IsValidServerID(serverID) == false)
            {
                return BridgeExecution.Fail($"ServerID 확인 필요: '{serverID}'");
            }

            switch (bridgeMap.Action)
            {
                case "status":
                    {
                        var snapshot = await supervisor.RefreshAsync(serverID, cancellationToken);
                        if (snapshot == null)
                        {
                            return BridgeExecution.Fail($"서버 정의 '{serverID}'를 찾을 수 없습니다");
                        }

                        execution.Outputs.Add(new BridgeOutput(string.IsNullOrWhiteSpace(outputType) ? "Form" : outputType, ResponseMapper.ToTable(JObject.FromObject(snapshot))));
                        return execution;
                    }
                case "logs":
                    {
                        if (ApiServerRegistry.Get(serverID) == null)
                        {
                            return BridgeExecution.Fail($"서버 정의 '{serverID}'를 찾을 수 없습니다");
                        }

                        var lines = GetParameterText(parameters, "Lines").ParseInt(200);
                        var source = GetParameterText(parameters, "Source");
                        var logLines = supervisor.ReadLogLines(serverID, string.IsNullOrWhiteSpace(source) ? "console" : source, lines);
                        var rows = new JArray(logLines.Select((text, index) => new JObject { ["LineNo"] = index + 1, ["Text"] = text }));
                        var table = ResponseMapper.ToTable(rows);
                        if (table.Columns.Count == 0)
                        {
                            table.Columns.AddRange(["LineNo", "Text"]);
                        }

                        execution.Outputs.Add(new BridgeOutput(string.IsNullOrWhiteSpace(outputType) ? "Grid" : outputType, table));
                        return execution;
                    }
                default:
                    {
                        var result = await supervisor.ExecuteAsync(bridgeMap.Action, serverID);
                        if (result.Success == false)
                        {
                            return BridgeExecution.Fail($"{bridgeMap.Action} 실패: {result.Message}");
                        }

                        execution.Outputs.Add(new BridgeOutput(string.IsNullOrWhiteSpace(outputType) ? "Form" : outputType, ResponseMapper.ToTable(JObject.FromObject(result))));
                        return execution;
                    }
            }
        }

        private static Dictionary<string, object?> BuildParameters(BridgeMap bridgeMap, QueryObject queryObject)
        {
            var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var parameter in queryObject.Parameters)
            {
                AddParameterAliases(result, parameter.ParameterName, parameter.Value);
            }

            foreach (var parameterMap in bridgeMap.Parameters)
            {
                if (TryGetParameterValue(queryObject.Parameters, parameterMap.Name, out var value) == false)
                {
                    if (parameterMap.DefaultValue.Equals("NULL", StringComparison.OrdinalIgnoreCase) == false)
                    {
                        value = parameterMap.DefaultValue;
                    }
                    else if (parameterMap.Required == true)
                    {
                        throw new InvalidOperationException($"ParameterMap - {parameterMap.Name}에 대한 매핑 정보 필요");
                    }
                    else
                    {
                        value = null;
                    }
                }
                else if (parameterMap.Required == true && string.IsNullOrWhiteSpace(value.ToStringSafe()))
                {
                    throw new InvalidOperationException($"ParameterMap - {parameterMap.Name} 필수 값 확인 필요");
                }

                ValidateParameterValue(parameterMap, value);
                AddParameterAliases(result, parameterMap.Name, value);
            }

            return result;
        }

        private static void ValidateParameterValue(BridgeParameterMap parameterMap, object? value)
        {
            var text = value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            if (parameterMap.Length > 0 && text.Length > parameterMap.Length)
            {
                throw new InvalidOperationException($"ParameterMap - {parameterMap.Name}의 길이가 최대 {parameterMap.Length}자를 초과했습니다");
            }

            if (Enum.TryParse<DbType>(parameterMap.DbType, true, out var dbType) == false)
            {
                return;
            }

            var isValid = dbType switch
            {
                DbType.Byte or DbType.SByte or DbType.Int16 or DbType.Int32 or DbType.Int64 or DbType.UInt16 or DbType.UInt32 or DbType.UInt64
                    => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) || ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
                DbType.Decimal or DbType.Currency or DbType.VarNumeric or DbType.Double or DbType.Single
                    => decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _) || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
                DbType.Boolean
                    => text.Trim().ToLowerInvariant() is "true" or "false" or "y" or "n" or "yes" or "no" or "1" or "0",
                DbType.Date or DbType.DateTime or DbType.DateTime2 or DbType.DateTimeOffset or DbType.Time
                    => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                DbType.Guid
                    => Guid.TryParse(text, out _),
                _ => true,
            };

            if (isValid == false)
            {
                throw new InvalidOperationException($"ParameterMap - {parameterMap.Name}의 값이 {parameterMap.DbType} 형식이 아닙니다");
            }
        }

        private static bool TryGetParameterValue(List<DynamicParameter> parameters, string parameterName, out object? value)
        {
            value = null;
            var normalizedName = TemplateBinder.NormalizeParameterName(parameterName);
            var parameter = parameters.FirstOrDefault(item =>
                item.ParameterName.Equals(parameterName, StringComparison.OrdinalIgnoreCase) ||
                TemplateBinder.NormalizeParameterName(item.ParameterName).Equals(normalizedName, StringComparison.OrdinalIgnoreCase));
            if (parameter == null)
            {
                return false;
            }

            value = parameter.Value;
            return true;
        }

        private static void AddParameterAliases(Dictionary<string, object?> parameters, string parameterName, object? value)
        {
            if (string.IsNullOrWhiteSpace(parameterName))
            {
                return;
            }

            parameters[parameterName] = value;
            parameters[TemplateBinder.NormalizeParameterName(parameterName)] = value;
        }

        private static string GetParameterText(Dictionary<string, object?> parameters, string name)
        {
            return parameters.TryGetValue(name, out var value) ? value.ToStringSafe().Trim() : "";
        }

        private static string BuildQueryString(Dictionary<string, string> queryStrings, Dictionary<string, object?> parameters)
        {
            var pairs = new List<string>();
            foreach (var item in queryStrings)
            {
                var value = TemplateBinder.Apply(item.Value, parameters, TemplateTarget.Text);
                if (TemplateBinder.HasParameterReference(item.Value) && string.IsNullOrEmpty(value))
                {
                    continue;
                }

                pairs.Add($"{Uri.EscapeDataString(item.Key)}={Uri.EscapeDataString(value)}");
            }

            return string.Join("&", pairs);
        }

        private static HttpContent? CreateContent(BridgeMap bridgeMap, Dictionary<string, object?> parameters, HttpMethod method)
        {
            string body;
            switch (bridgeMap.BodyType)
            {
                case "params":
                    body = TemplateBinder.BuildParameterObject(bridgeMap.Parameters, parameters).ToString(Formatting.None);
                    break;
                case "raw":
                    body = TemplateBinder.Apply(bridgeMap.Body, parameters, TemplateTarget.Text);
                    break;
                case "json":
                    body = TemplateBinder.Apply(bridgeMap.Body, parameters, TemplateTarget.Json);
                    if (string.IsNullOrWhiteSpace(body) == false)
                    {
                        try
                        {
                            JToken.Parse(body);
                        }
                        catch (JsonException exception)
                        {
                            throw new InvalidOperationException($"CommandID - {bridgeMap.CommandID} body JSON 형식 확인 필요: {exception.Message}");
                        }
                    }

                    break;
                default:
                    return null;
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                return null;
            }

            if (method == HttpMethod.Get || method == HttpMethod.Head)
            {
                throw new InvalidOperationException($"CommandID - {bridgeMap.CommandID} {method.Method} 요청은 body를 지원하지 않습니다");
            }

            return new StringContent(body, Encoding.UTF8, string.IsNullOrWhiteSpace(bridgeMap.ContentType) ? "application/json" : bridgeMap.ContentType);
        }

        private static void AddHeader(HttpRequestMessage request, string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key) || BridgePathPolicy.IsBlockedRequestHeader(key))
            {
                return;
            }

            if (key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                if (request.Content != null)
                {
                    request.Content.Headers.Remove("Content-Type");
                    request.Content.Headers.TryAddWithoutValidation("Content-Type", value);
                }

                return;
            }

            if (request.Headers.TryAddWithoutValidation(key, value) == false && request.Content != null)
            {
                request.Content.Headers.TryAddWithoutValidation(key, value);
            }
        }

        private static int ResolveTimeout(int contractTimeout, int serverTimeout)
        {
            var timeout = contractTimeout > 0 ? contractTimeout : serverTimeout > 0 ? serverTimeout : ModuleConfiguration.DefaultRequestTimeoutSeconds;
            timeout = timeout <= 0 ? 30 : timeout;
            return ModuleConfiguration.MaxRequestTimeoutSeconds > 0 ? Math.Min(timeout, ModuleConfiguration.MaxRequestTimeoutSeconds) : timeout;
        }

        public static async Task<(string Content, bool Truncated)> ReadCappedAsync(HttpContent content, long maxBytes, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(content);
            using var stream = await content.ReadAsStreamAsync(cancellationToken);
            using var memory = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
            {
                if (maxBytes > 0 && memory.Length + read > maxBytes)
                {
                    return ("", true);
                }

                memory.Write(buffer, 0, read);
            }

            var encoding = Encoding.UTF8;
            var charSet = content.Headers.ContentType?.CharSet;
            if (string.IsNullOrWhiteSpace(charSet) == false)
            {
                try
                {
                    encoding = Encoding.GetEncoding(charSet.Trim('"'));
                }
                catch (ArgumentException)
                {
                }
            }

            return (encoding.GetString(memory.ToArray()), false);
        }

        public static JToken? ParseContent(string content, string? mediaType)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return null;
            }

            var trimmed = content.TrimStart();
            var looksLikeJson = trimmed.StartsWith('{') || trimmed.StartsWith('[') || (mediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) ?? false);
            if (looksLikeJson)
            {
                try
                {
                    using var reader = new JsonTextReader(new StringReader(content)) { DateParseHandling = DateParseHandling.None };
                    return JToken.ReadFrom(reader);
                }
                catch (JsonException)
                {
                }
            }

            return new JValue(content);
        }

        public static string ExtractErrorMessage(JToken? token, string content)
        {
            if (token is JObject jObject)
            {
                foreach (var name in new[] { "error", "message", "title", "detail" })
                {
                    var value = jObject.Properties().FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
                    if (value != null && value.Type == JTokenType.String && string.IsNullOrWhiteSpace(value.ToString()) == false)
                    {
                        return value.ToString();
                    }
                }
            }

            var text = content.Trim();
            return text.Length > 500 ? text[..500] : text;
        }

        private static JsonObjectType ResolveJsonObjectType(QueryObject queryObject, int outputIndex, string contractType)
        {
            if (queryObject.JsonObjects != null && outputIndex < queryObject.JsonObjects.Count)
            {
                return queryObject.JsonObjects[outputIndex];
            }

            if (string.IsNullOrWhiteSpace(contractType) == false && Enum.TryParse<JsonObjectType>(contractType.Trim() + "Json", true, out var parsed))
            {
                return parsed;
            }

            return queryObject.JsonObjects == null || queryObject.JsonObjects.Count == 0 ? queryObject.JsonObject : JsonObjectType.FormJson;
        }

        private static void MergeTable(MappedTable target, MappedTable source)
        {
            foreach (var column in source.Columns.Where(column => target.Columns.Contains(column) == false))
            {
                target.Columns.Add(column);
            }

            target.Rows.AddRange(source.Rows);
        }

        public void Dispose()
        {
        }

        private sealed class BridgeExecution
        {
            public string? Error { get; private init; }

            public List<BridgeOutput> Outputs { get; } = [];

            public static BridgeExecution Fail(string error)
            {
                return new BridgeExecution { Error = error };
            }
        }

        private sealed record BridgeOutput(string Type, MappedTable Table);
    }
}
