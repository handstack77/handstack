using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using apibridge.Entity;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.Extensions;

using Serilog;

namespace apibridge.Extensions
{
    public static class BridgeMapper
    {
        public static readonly ConcurrentDictionary<string, BridgeMap> BridgeMappings = new(StringComparer.OrdinalIgnoreCase);

        public static BridgeMap? GetBridgeMap(string queryID)
        {
            if (string.IsNullOrWhiteSpace(queryID))
            {
                return null;
            }

            if (BridgeMappings.TryGetValue(queryID, out var result))
            {
                return result;
            }

            var items = queryID.Split('|', StringSplitOptions.RemoveEmptyEntries);
            if (items.Length < 4)
            {
                return null;
            }

            foreach (var basePath in ModuleConfiguration.ContractBasePath)
            {
                foreach (var extension in ModuleConfiguration.ContractFileExtensions)
                {
                    var filePath = PathExtensions.Combine(basePath, items[0], items[1], items[2] + extension);
                    if (IsInsideBasePath(basePath, filePath) && File.Exists(filePath))
                    {
                        AddBridgeMapFile(filePath, true, Log.Logger);
                        if (BridgeMappings.TryGetValue(queryID, out result))
                        {
                            return result;
                        }
                    }
                }
            }

            return null;
        }

        public static void LoadContract(ILogger logger)
        {
            ArgumentNullException.ThrowIfNull(logger);
            BridgeMappings.Clear();
            foreach (var basePath in ModuleConfiguration.ContractBasePath)
            {
                if (Directory.Exists(basePath) == false)
                {
                    continue;
                }

                foreach (var extension in ModuleConfiguration.ContractFileExtensions)
                {
                    foreach (var filePath in Directory.GetFiles(basePath, "*" + extension, SearchOption.AllDirectories))
                    {
                        AddBridgeMapFile(filePath, false, logger);
                    }
                }
            }

            logger.Information("[{LogCategory}] apibridge 계약 {Count}건 로드", "BridgeMapper/LoadContract", BridgeMappings.Count);
        }

        public static bool AddBridgeMapFile(string filePath, bool forceUpdate, ILogger logger)
        {
            ArgumentNullException.ThrowIfNull(logger);
            try
            {
                var bridgeMaps = ParseBridgeFile(filePath, out var errors);
                foreach (var error in errors)
                {
                    logger.Warning("[{LogCategory}] {FilePath} 계약 확인 필요: {Error}", "BridgeMapper/AddBridgeMapFile", filePath, error);
                }

                var result = false;
                foreach (var bridgeMap in bridgeMaps)
                {
                    if (forceUpdate == true)
                    {
                        BridgeMappings[bridgeMap.QueryID] = bridgeMap;
                        result = true;
                    }
                    else if (BridgeMappings.TryAdd(bridgeMap.QueryID, bridgeMap) == true)
                    {
                        result = true;
                    }
                    else
                    {
                        logger.Warning("[{LogCategory}] BridgeMap 중복 - {FilePath}, QueryID - {QueryID}", "BridgeMapper/AddBridgeMapFile", filePath, bridgeMap.QueryID);
                    }
                }

                return result;
            }
            catch (Exception exception)
            {
                logger.Error(exception, "[{LogCategory}] {FilePath} apibridge 계약 파일 오류", "BridgeMapper/AddBridgeMapFile", filePath);
                return false;
            }
        }

        public static int RemoveTransaction(string applicationID, string projectID, string transactionID)
        {
            var prefix = $"{applicationID}|{projectID}|{transactionID}|";
            var removed = 0;
            foreach (var key in BridgeMappings.Keys.Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                if (BridgeMappings.TryRemove(key, out _))
                {
                    removed++;
                }
            }

            return removed;
        }

        public static List<BridgeMap> ParseBridgeFile(string filePath, out List<string> errors)
        {
            var document = XDocument.Load(filePath, LoadOptions.PreserveWhitespace);
            var fileInfo = new FileInfo(filePath);
            return ParseBridgeDocument(document, fileInfo.Directory?.Parent?.Name ?? "", fileInfo.Directory?.Name ?? "", Path.GetFileNameWithoutExtension(fileInfo.Name), fileInfo.LastWriteTime, out errors);
        }

        public static List<BridgeMap> ParseBridgeDocument(XDocument document, string defaultApplicationID, string defaultProjectID, string defaultTransactionID, DateTime modifiedAt, out List<string> errors)
        {
            ArgumentNullException.ThrowIfNull(document);
            errors = [];
            var result = new List<BridgeMap>();
            var root = document.Root;
            if (root == null)
            {
                errors.Add("루트 요소가 없습니다");
                return result;
            }

            var header = Child(root, "header");
            if (ToFlag(ElementValue(header, "use"), true) == false)
            {
                return result;
            }

            var applicationID = FirstNotEmpty(ElementValue(header, "application"), defaultApplicationID);
            var projectID = FirstNotEmpty(ElementValue(header, "project"), defaultProjectID);
            var transactionID = FirstNotEmpty(ElementValue(header, "transaction"), defaultTransactionID);
            var headerServerID = ElementValue(header, "server");
            var headerTimeout = ElementValue(header, "timeout").ParseInt(0);

            var commands = Child(root, "commands");
            if (commands == null)
            {
                errors.Add("commands 요소가 없습니다");
                return result;
            }

            foreach (var element in commands.Elements())
            {
                var kind = element.Name.LocalName.ToLowerInvariant();
                if (kind != BridgeMapKinds.Request && kind != BridgeMapKinds.Management)
                {
                    continue;
                }

                var id = AttributeValue(element, "id");
                if (string.IsNullOrWhiteSpace(id))
                {
                    errors.Add($"{kind} id가 비어 있습니다");
                    continue;
                }

                var seq = AttributeValue(element, "seq").ParseInt(0);
                var bridgeMap = new BridgeMap
                {
                    ApplicationID = applicationID,
                    ProjectID = projectID,
                    TransactionID = transactionID,
                    ID = id,
                    Seq = seq,
                    CommandID = id + seq.ToString().PadLeft(2, '0'),
                    Kind = kind,
                    Use = ToFlag(AttributeValue(element, "use"), true),
                    Description = AttributeValue(element, "desc"),
                    TransactionLog = ToFlag(AttributeValue(element, "transactionLog"), false),
                    Timeout = FirstPositive(AttributeValue(element, "timeout").ParseInt(0), headerTimeout),
                    ServerID = FirstNotEmpty(AttributeValue(element, "server"), ElementValue(element, "server"), headerServerID),
                    Parameters = ReadParameters(element),
                    ModifiedAt = modifiedAt
                };

                if (kind == BridgeMapKinds.Management)
                {
                    bridgeMap.Action = AttributeValue(element, "action").ToLowerInvariant();
                    if (ModuleConfiguration.SupportedManagementActions.Contains(bridgeMap.Action) == false)
                    {
                        errors.Add($"{id}: 지원하지 않는 management action '{bridgeMap.Action}'");
                        continue;
                    }

                    if (bridgeMap.Action != "list" && string.IsNullOrWhiteSpace(bridgeMap.ServerID))
                    {
                        bridgeMap.ServerID = "{@ServerID}";
                    }
                }
                else
                {
                    bridgeMap.Method = FirstNotEmpty(ElementValue(element, "method"), "GET").ToUpperInvariant();
                    bridgeMap.Path = ElementValue(element, "path").Trim();
                    bridgeMap.QueryStrings = ReadNameValues(Child(element, "querystrings"), "value");
                    bridgeMap.Headers = ReadNameValues(Child(element, "headers"), "header");
                    var body = Child(element, "body");
                    if (body != null)
                    {
                        bridgeMap.BodyType = FirstNotEmpty(AttributeValue(body, "type"), "json").ToLowerInvariant();
                        bridgeMap.ContentType = FirstNotEmpty(AttributeValue(body, "contentType"), "application/json");
                        bridgeMap.Body = body.Value.Trim();
                    }

                    if (ValidateRequest(bridgeMap, out var requestError) == false)
                    {
                        errors.Add($"{id}: {requestError}");
                        continue;
                    }
                }

                foreach (var output in Children(element, "output"))
                {
                    bridgeMap.Outputs.Add(new BridgeOutputMap
                    {
                        Type = AttributeValue(output, "type"),
                        Path = AttributeValue(output, "path").Trim()
                    });
                }

                if (string.IsNullOrWhiteSpace(bridgeMap.ServerID) && bridgeMap.Action != "list")
                {
                    errors.Add($"{id}: server가 지정되지 않았습니다");
                    continue;
                }

                result.Add(bridgeMap);
            }

            return result;
        }

        public static bool ValidateRequest(BridgeMap bridgeMap, out string error)
        {
            ArgumentNullException.ThrowIfNull(bridgeMap);
            error = "";
            if (BridgePathPolicy.IsAllowedMethod(bridgeMap.Method) == false)
            {
                error = $"지원하지 않는 method '{bridgeMap.Method}'";
                return false;
            }

            var staticPath = TemplateBinder.Apply(bridgeMap.Path, new Dictionary<string, object?>(), TemplateTarget.PathSegment);
            if (BridgePathPolicy.TryNormalizePath(staticPath, out var normalizedPath, out var pathError) == false)
            {
                error = $"path 확인 필요: {pathError}";
                return false;
            }

            if (BridgePathPolicy.IsReservedPath(normalizedPath))
            {
                error = "path에 /admin, /health 경로를 사용할 수 없습니다. management 요소를 사용하세요";
                return false;
            }

            if (bridgeMap.BodyType != "" && bridgeMap.BodyType != "json" && bridgeMap.BodyType != "raw" && bridgeMap.BodyType != "params")
            {
                error = $"지원하지 않는 body type '{bridgeMap.BodyType}'";
                return false;
            }

            return true;
        }

        private static bool IsInsideBasePath(string basePath, string filePath)
        {
            var fullBasePath = Path.GetFullPath(basePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(filePath).StartsWith(fullBasePath, StringComparison.OrdinalIgnoreCase);
        }

        private static List<BridgeParameterMap> ReadParameters(XElement element)
        {
            return Children(element, "param").Select(item => new BridgeParameterMap
            {
                Name = AttributeValue(item, "id"),
                DbType = FirstNotEmpty(AttributeValue(item, "type"), "String"),
                Length = AttributeValue(item, "length").ParseInt(-1),
                DefaultValue = FirstNotEmpty(AttributeValue(item, "value"), "NULL"),
                Required = ToFlag(AttributeValue(item, "required"), false)
            }).Where(item => string.IsNullOrWhiteSpace(item.Name) == false).ToList();
        }

        private static Dictionary<string, string> ReadNameValues(XElement? container, string itemName)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in Children(container, itemName))
            {
                var id = AttributeValue(item, "id");
                if (string.IsNullOrWhiteSpace(id) == false)
                {
                    result[id] = item.Value.Trim();
                }
            }

            return result;
        }

        private static string FirstNotEmpty(params string[] values)
        {
            return values.FirstOrDefault(value => string.IsNullOrWhiteSpace(value) == false)?.Trim() ?? "";
        }

        private static int FirstPositive(params int[] values)
        {
            return values.FirstOrDefault(value => value > 0);
        }

        public static bool ToFlag(string? value, bool defaultValue)
        {
            return value?.Trim().ToLowerInvariant() switch
            {
                "y" or "yes" or "true" or "1" => true,
                "n" or "no" or "false" or "0" => false,
                _ => defaultValue
            };
        }

        private static IEnumerable<XElement> Children(XContainer? container, string localName)
        {
            return container == null ? [] : container.Elements().Where(item => item.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase));
        }

        private static XElement? Child(XContainer? container, string localName)
        {
            return Children(container, localName).FirstOrDefault();
        }

        private static string ElementValue(XContainer? container, string localName)
        {
            return Child(container, localName)?.Value.Trim() ?? "";
        }

        private static string AttributeValue(XElement? element, string localName)
        {
            return element?.Attributes().FirstOrDefault(item => item.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase))?.Value ?? "";
        }
    }
}
