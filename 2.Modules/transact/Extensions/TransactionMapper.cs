using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

using HandStack.Core.ExtensionMethod;
using HandStack.Core.Helpers;
using HandStack.Web;
using HandStack.Web.Entity;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.DataObject;

using Microsoft.Extensions.Configuration;

using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

using Serilog;

using transact.Entity;

namespace transact.Extensions
{
    public static class TransactionMapper
    {
        private const string DynamicKeyPrefix = "DYNAMIC|";

        public static readonly ConcurrentDictionary<string, BusinessContract> BusinessMappings = new();

        public static readonly ExpiringDictionary<string, BusinessContract> DynamicMappings = [];

        private static readonly object fileContractIndexLock = new();
        private static volatile Dictionary<string, BusinessContract> fileContractIndex = new(StringComparer.Ordinal);

        private static string CreateContractKey(string applicationID, string projectID, string transactionID)
        {
            return string.Concat(applicationID, "|", projectID, "|", transactionID);
        }

        private static string CreateDynamicKey(string applicationID, string projectID, string transactionID)
        {
            return PathExtensions.Combine(string.Concat(DynamicKeyPrefix, applicationID, "|", projectID, "|", transactionID));
        }

        public static void RefreshIndex()
        {
            lock (fileContractIndexLock)
            {
                var index = new Dictionary<string, BusinessContract>(StringComparer.Ordinal);
                foreach (var businessContract in BusinessMappings.Values)
                {
                    index.TryAdd(CreateContractKey(businessContract.ApplicationID, businessContract.ProjectID, businessContract.TransactionID), businessContract);
                }

                fileContractIndex = index;
            }
        }

        public static BusinessContract? GetBusinessContract(string applicationID, string projectID, string transactionID)
        {
            if (fileContractIndex.TryGetValue(CreateContractKey(applicationID, projectID, transactionID), out var businessContract) == true)
            {
                return businessContract;
            }

            DynamicMappings.TryGetValue(CreateDynamicKey(applicationID, projectID, transactionID), out businessContract);
            return businessContract;
        }

        public static string? GetRoutingCommandUri(string routeSegmentID)
        {
            ArgumentNullException.ThrowIfNull(routeSegmentID);
            ModuleConfiguration.RoutingCommandUri.TryGetValue(routeSegmentID, out var result);

            if (result == null)
            {
                var itemKeys = routeSegmentID.Split("|");
                if (itemKeys.Length == 4)
                {
                    var publicRouteSegmentID = $"{itemKeys[0]}|*|{itemKeys[2]}|{itemKeys[3]}";
                    ModuleConfiguration.RoutingCommandUri.TryGetValue(publicRouteSegmentID, out result);
                }
            }

            return result;
        }

        public static PublicTransaction? GetPublicTransaction(string applicationID, string projectID, string transactionID)
        {
            PublicTransaction? result = null;
            result = ModuleConfiguration.PublicTransactions?.FirstOrDefault(p => p.ApplicationID == applicationID
                && (p.ProjectID == "*" || p.ProjectID == projectID)
                && (p.TransactionID == "*" || p.TransactionID == transactionID)
            );

            return result;
        }

        public static bool HasContractFile(string fileRelativePath)
        {
            var result = false;
            foreach (var basePath in ModuleConfiguration.ContractBasePath)
            {
                var filePath = PathExtensions.Join(basePath, fileRelativePath);
                result = File.Exists(filePath);
                if (result == true)
                {
                    break;
                }
            }

            return result;
        }

        public static bool IsDynamicContract(string applicationID, string projectID, string transactionID)
        {
            var result = false;
            var hasFileContract = fileContractIndex.ContainsKey(CreateContractKey(applicationID, projectID, transactionID));
            if (hasFileContract == false)
            {
                result = DynamicMappings.ContainsKey(CreateDynamicKey(applicationID, projectID, transactionID));
            }

            return result;
        }

        public static bool Upsert(string key, BusinessContract businessContract, TimeSpan? expiryDuration = null)
        {
            var result = false;
            try
            {
                if (businessContract != null)
                {
                    if (key.StartsWith(DynamicKeyPrefix, StringComparison.Ordinal) == true)
                    {
                        lock (DynamicMappings)
                        {
                            if (DynamicMappings.ContainsKey(key) == true)
                            {
                                DynamicMappings.Remove(key);
                            }

                            DynamicMappings.Add(PathExtensions.Combine(key), businessContract, expiryDuration);
                        }
                    }
                    else
                    {
                        lock (BusinessMappings)
                        {
                            BusinessMappings.TryRemove(key, out _);
                            BusinessMappings[PathExtensions.Combine(key)] = businessContract;
                            RefreshIndex();
                        }
                    }

                    result = true;
                }
                else
                {
                    result = false;
                }
            }
            catch (Exception exception)
            {
                Log.Logger.Error("[{LogCategory}] " + $"{key} 업무 계약 추가 오류 - {exception.ToMessage()}", "TransactionMapper/Add");
                result = false;
            }

            return result;
        }

        public static bool Remove(string filePath)
        {
            var result = false;
            lock (BusinessMappings)
            {
                try
                {
                    var normalizedPath = PathExtensions.Combine(filePath);
                    var comparison = OperatingSystem.IsWindows() == true ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                    var existingKeys = BusinessMappings.Keys.Where(key => string.Equals(key, normalizedPath, comparison) == true).ToList();
                    foreach (var existingKey in existingKeys)
                    {
                        BusinessMappings.TryRemove(existingKey, out _);
                        result = true;
                    }

                    if (result == true)
                    {
                        RefreshIndex();
                    }
                }
                catch (Exception exception)
                {
                    Log.Logger.Error("[{LogCategory}] " + $"{filePath} 업무 계약 파일 오류 - {exception.ToMessage()}", "TransactionMapper/Remove");
                    result = false;
                }
            }

            return result;
        }

        public static int HasCount(string applicationID, string projectID, string transactionID)
        {
            var result = 0;
            lock (BusinessMappings)
            {
                var findContracts = from item in BusinessMappings.Values
                                    where item.ApplicationID == applicationID && item.ProjectID == projectID && item.TransactionID == transactionID
                                    select item;

                result = findContracts.Count();
            }

            lock (DynamicMappings)
            {
                var findDynamicContracts = from item in DynamicMappings.Values
                                           where item.ApplicationID == applicationID && item.ProjectID == projectID && item.TransactionID == transactionID
                                           select item;

                result += findDynamicContracts.Count();
            }

            return result;
        }

        public static void LoadContract(string environmentName, ILogger logger, IConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(logger);

            try
            {
                if (ModuleConfiguration.ContractBasePath.Count == 0)
                {
                    ModuleConfiguration.ContractBasePath.Add(GlobalConfiguration.GetBaseDirectoryPath($"../contracts/{ModuleConfiguration.ModuleID}"));
                }

                var loadedContracts = new Dictionary<string, BusinessContract>(StringComparer.Ordinal);
                var hasScannedBasePath = false;
                foreach (var basePath in ModuleConfiguration.ContractBasePath)
                {
                    if (Directory.Exists(basePath) == false)
                    {
                        continue;
                    }

                    hasScannedBasePath = true;
                    var businessFiles = ModuleConfiguration.ContractFileExtensions
                        .SelectMany(extension => Directory.GetFiles(basePath, "*" + extension, SearchOption.AllDirectories));
                    foreach (var businessFile in businessFiles)
                    {
                        try
                        {
                            var fileInfo = new FileInfo(businessFile);
                            var configData = File.ReadAllText(businessFile);

                            JsonNode? root = JsonNode.Parse(configData, documentOptions: new JsonDocumentOptions
                            {
                                CommentHandling = JsonCommentHandling.Skip,
                                AllowTrailingCommas = true
                            });
                            if (root is JsonObject rootNode)
                            {
                                var hasSignatureKey = rootNode.TryGetPropertyValue("SignatureKey", out var signatureKeyNode) && signatureKeyNode is JsonValue;
                                var hasEncrypt = rootNode.TryGetPropertyValue("EncryptServices", out var encryptNode) && encryptNode is JsonValue;
                                if (hasSignatureKey == true && hasEncrypt == true)
                                {
                                    var signatureKey = signatureKeyNode!.GetValue<string>();
                                    var licenseItem = GlobalConfiguration.LoadModuleLicenses.Values.FirstOrDefault(li => li.AssemblyToken == signatureKey);
                                    if (licenseItem == null)
                                    {
                                        logger.Error("[{LogCategory}] " + $"{businessFile} 업무 계약 파일 오류 - 서명 키 불일치", "TransactionMapper/LoadContract");
                                        continue;
                                    }

                                    var cipher = encryptNode!.GetValue<string>();
                                    var plain = LZStringHelper.DecompressFromUint8Array(cipher.DecryptAESBytes(licenseItem.AssemblyKey.NormalizeKey())) ?? string.Empty;

                                    JsonNode? restored;
                                    try
                                    {
                                        restored = JsonNode.Parse(plain);

                                        if (restored is not JsonArray restoredArr)
                                        {
                                            logger.Error("[{LogCategory}] " + $"Decrypted Services는 {businessFile} 내의 JSON 배열이 아닙니다.", "TransactionMapper/LoadContract");
                                            continue;
                                        }

                                        rootNode["Services"] = restoredArr;
                                    }
                                    catch (Exception exception)
                                    {
                                        logger.Error(exception, "[{LogCategory}] " + $"업무 계약 파일 역 직렬화 오류 - {businessFile}", "TransactionMapper/LoadContract");
                                        continue;
                                    }

                                    rootNode.Remove("SignatureKey");
                                    rootNode.Remove("EncryptServices");

                                    configData = rootNode.ToJsonString();
                                }
                            }

                            var businessContract = BusinessContract.FromJson(configData);
                            if (businessContract == null)
                            {
                                logger.Error("[{LogCategory}] " + $"업무 계약 파일 역 직렬화 오류 - {businessFile}", "TransactionMapper/LoadContract");
                            }
                            else
                            {
                                businessContract.ApplicationID = string.IsNullOrWhiteSpace(businessContract.ApplicationID) ? (fileInfo.Directory?.Parent?.Name).ToStringSafe() : businessContract.ApplicationID;
                                businessContract.ProjectID = string.IsNullOrWhiteSpace(businessContract.ProjectID) ? (fileInfo.Directory?.Name).ToStringSafe() : businessContract.ProjectID;
                                businessContract.TransactionID = string.IsNullOrWhiteSpace(businessContract.TransactionID) ? fileInfo.Name.Replace(fileInfo.Extension, "") : businessContract.TransactionID;
                                businessContract.TransactionProjectID = string.IsNullOrWhiteSpace(businessContract.TransactionProjectID) ? businessContract.ProjectID : businessContract.TransactionProjectID;

                                var contractFileKey = PathExtensions.Combine(businessFile);
                                var isDuplicateContract = loadedContracts.ContainsKey(contractFileKey) == true
                                    || loadedContracts.Values.Any(item => item.ApplicationID == businessContract.ApplicationID && item.ProjectID == businessContract.ProjectID && item.TransactionID == businessContract.TransactionID) == true
                                    || DynamicMappings.Values.Any(item => item.ApplicationID == businessContract.ApplicationID && item.ProjectID == businessContract.ProjectID && item.TransactionID == businessContract.TransactionID) == true;
                                if (isDuplicateContract == false)
                                {
                                    loadedContracts[contractFileKey] = businessContract;
                                }
                                else
                                {
                                    logger.Warning("[{LogCategory}] " + $"업무 계약 파일 또는 거래 정보 중복 오류 - {businessFile}, ProjectID - {businessContract.ApplicationID}, BusinessID - {businessContract.ProjectID}, TransactionID - {businessContract.TransactionID}", "TransactionMapper/LoadContract");
                                }
                            }
                        }
                        catch (Exception exception)
                        {
                            logger.Error("[{LogCategory}] " + $"업무 계약 파일 역 직렬화 오류 - {businessFile}, {exception.ToMessage()}", "TransactionMapper/LoadContract");
                        }
                    }
                }

                if (hasScannedBasePath == true)
                {
                    lock (BusinessMappings)
                    {
                        var staleKeys = BusinessMappings.Keys.Where(key => loadedContracts.ContainsKey(key) == false).ToList();
                        foreach (var staleKey in staleKeys)
                        {
                            BusinessMappings.TryRemove(staleKey, out _);
                        }

                        foreach (var loadedContract in loadedContracts)
                        {
                            BusinessMappings[loadedContract.Key] = loadedContract.Value;
                        }

                        RefreshIndex();
                    }
                }
            }
            catch (Exception exception)
            {
                logger.Error("[{LogCategory}] " + $"LoadContract 오류 - {exception.ToMessage()}", "TransactionMapper/LoadContract");
            }
        }
    }

    public static class Serialize
    {
        public static string ToJson(this List<Entity.Transaction> self) => JsonConvert.SerializeObject(self, Converter.Settings);
    }

    internal static class Converter
    {
        public static readonly JsonSerializerSettings Settings = new()
        {
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
            DateParseHandling = DateParseHandling.None,
            Converters = {
                new IsoDateTimeConverter { DateTimeStyles = DateTimeStyles.AssumeUniversal }
            },
        };
    }
}

