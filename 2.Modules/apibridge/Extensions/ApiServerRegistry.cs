using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using apibridge.Entity;

using Newtonsoft.Json;

using Serilog;

namespace apibridge.Extensions
{
    public static class ApiServerRegistry
    {
        private static readonly ConcurrentDictionary<string, ApiServerDefinition> definitions = new(StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyList<ApiServerDefinition> GetAll()
        {
            return definitions.Values.OrderBy(item => item.ServerID, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static ApiServerDefinition? Get(string? serverID)
        {
            if (string.IsNullOrWhiteSpace(serverID))
            {
                return null;
            }

            definitions.TryGetValue(serverID.Trim(), out var result);
            return result;
        }

        public static void LoadAll(ILogger logger)
        {
            ArgumentNullException.ThrowIfNull(logger);
            var loaded = new Dictionary<string, ApiServerDefinition>(StringComparer.OrdinalIgnoreCase);
            var definitionPath = ModuleConfiguration.ServerDefinitionPath;
            if (string.IsNullOrWhiteSpace(definitionPath) == false && Directory.Exists(definitionPath) == true)
            {
                foreach (var filePath in Directory.GetFiles(definitionPath, "*.json", SearchOption.TopDirectoryOnly))
                {
                    if (TryLoadFile(filePath, out var definition, out var errors) == true && definition != null)
                    {
                        if (loaded.TryAdd(definition.ServerID, definition) == false)
                        {
                            logger.Warning("[{LogCategory}] ServerID 중복 - {FilePath}", "ApiServerRegistry/LoadAll", filePath);
                        }
                    }
                    else
                    {
                        logger.Warning("[{LogCategory}] 서버 정의 확인 필요 - {FilePath}: {Errors}", "ApiServerRegistry/LoadAll", filePath, string.Join(", ", errors));
                    }
                }
            }

            definitions.Clear();
            foreach (var item in loaded)
            {
                definitions[item.Key] = item.Value;
            }

            logger.Information("[{LogCategory}] apibridge 서버 정의 {Count}건 로드: {DefinitionPath}", "ApiServerRegistry/LoadAll", definitions.Count, definitionPath);
        }

        public static bool ReloadFile(string filePath, ILogger logger)
        {
            ArgumentNullException.ThrowIfNull(logger);
            var serverID = Path.GetFileNameWithoutExtension(filePath);
            if (File.Exists(filePath) == false)
            {
                var removed = definitions.TryRemove(serverID, out _);
                logger.Information("[{LogCategory}] 서버 정의 삭제 반영 - {ServerID}", "ApiServerRegistry/ReloadFile", serverID);
                return removed;
            }

            if (TryLoadFile(filePath, out var definition, out var errors) == false || definition == null)
            {
                logger.Warning("[{LogCategory}] 서버 정의 확인 필요, 이전 정의 유지 - {FilePath}: {Errors}", "ApiServerRegistry/ReloadFile", filePath, string.Join(", ", errors));
                return false;
            }

            definitions[definition.ServerID] = definition;
            logger.Information("[{LogCategory}] 서버 정의 반영 - {ServerID}", "ApiServerRegistry/ReloadFile", definition.ServerID);
            return true;
        }

        public static bool IsDefinitionFile(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(ModuleConfiguration.ServerDefinitionPath) || fullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == false)
            {
                return false;
            }

            var directory = Path.GetDirectoryName(Path.GetFullPath(fullPath)) ?? "";
            return string.Equals(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), Path.GetFullPath(ModuleConfiguration.ServerDefinitionPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryLoadFile(string filePath, out ApiServerDefinition? definition, out List<string> errors)
        {
            definition = null;
            errors = [];
            try
            {
                definition = JsonConvert.DeserializeObject<ApiServerDefinition>(File.ReadAllText(filePath));
            }
            catch (Exception exception)
            {
                errors.Add("JSON 형식 오류: " + exception.Message);
                return false;
            }

            if (definition == null)
            {
                errors.Add("빈 정의 파일");
                return false;
            }

            definition.DefinitionFilePath = filePath;
            return Validate(definition, Path.GetFileNameWithoutExtension(filePath), errors);
        }

        public static bool Validate(ApiServerDefinition definition, string fileServerID, List<string> errors)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ArgumentNullException.ThrowIfNull(errors);

            if (BridgePathPolicy.IsValidServerID(definition.ServerID) == false)
            {
                errors.Add("ServerID는 영문·숫자·'_'·'-' 1~64자여야 합니다");
            }
            else if (string.IsNullOrWhiteSpace(fileServerID) == false && definition.ServerID.Equals(fileServerID, StringComparison.OrdinalIgnoreCase) == false)
            {
                errors.Add($"ServerID '{definition.ServerID}'가 파일 이름 '{fileServerID}'과 다릅니다");
            }

            definition.ManagementMode = Normalize(definition.ManagementMode, [ManagementModes.Process, ManagementModes.External], "ManagementMode", errors);
            definition.LaunchType = Normalize(definition.LaunchType, [LaunchTypes.Source, LaunchTypes.Executable], "LaunchType", errors);
            definition.RestartPolicy = Normalize(definition.RestartPolicy, [RestartPolicies.Never, RestartPolicies.OnFailure], "RestartPolicy", errors);
            definition.RelayPathPrefixes = (definition.RelayPathPrefixes ?? []).Where(item => string.IsNullOrWhiteSpace(item) == false).Select(item => item.Trim()).ToList();
            definition.Environment ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prefix in definition.RelayPathPrefixes)
            {
                if (BridgePathPolicy.TryNormalizePath(prefix, out var normalizedPrefix, out _) == false || BridgePathPolicy.IsReservedPath(normalizedPrefix))
                {
                    errors.Add($"RelayPathPrefixes '{prefix}'는 '/'로 시작하는 업무 경로여야 합니다");
                }
            }

            if (definition.StartTimeoutSeconds <= 0)
            {
                definition.StartTimeoutSeconds = 60;
            }

            if (definition.StopTimeoutSeconds <= 0)
            {
                definition.StopTimeoutSeconds = 30;
            }

            if (definition.MaxRestartCount < 0)
            {
                definition.MaxRestartCount = 0;
            }

            if (definition.IsProcessMode)
            {
                if (definition.Port <= 0 || definition.Port > 65535)
                {
                    errors.Add("Process 모드는 Port(1~65535)가 필요합니다");
                }

                if (string.IsNullOrWhiteSpace(definition.BindAddress))
                {
                    definition.BindAddress = "127.0.0.1";
                }

                if (string.IsNullOrWhiteSpace(definition.WorkingDirectory))
                {
                    errors.Add("Process 모드는 WorkingDirectory가 필요합니다");
                }
                else
                {
                    definition.ResolvedWorkingDirectory = ResolveDirectory(definition.WorkingDirectory);
                }

                if (definition.IsSourceLaunch && string.IsNullOrWhiteSpace(definition.SourceFile))
                {
                    errors.Add("LaunchType Source는 SourceFile이 필요합니다");
                }

                if (definition.IsSourceLaunch == false && string.IsNullOrWhiteSpace(definition.ExecutablePath))
                {
                    errors.Add("LaunchType Executable은 ExecutablePath가 필요합니다");
                }

                var host = definition.BindAddress is "0.0.0.0" or "*" or "+" or "::" ? "127.0.0.1" : definition.BindAddress;
                definition.ResolvedBaseUrl = string.IsNullOrWhiteSpace(definition.BaseUrl) ? $"http://{host}:{definition.Port}" : definition.BaseUrl.TrimEnd('/');
            }
            else
            {
                definition.ResolvedBaseUrl = definition.BaseUrl.Trim().TrimEnd('/');
            }

            if (Uri.TryCreate(definition.ResolvedBaseUrl, UriKind.Absolute, out var baseUri) == false
                || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps)
                || (baseUri.AbsolutePath != "/" && string.IsNullOrEmpty(baseUri.AbsolutePath) == false))
            {
                errors.Add("BaseUrl은 경로 없는 http(s) 주소여야 합니다");
            }

            return errors.Count == 0;
        }

        public static string ResolveDirectory(string path)
        {
            if (Path.IsPathRooted(path))
            {
                return Path.GetFullPath(path);
            }

            var basePath = string.IsNullOrWhiteSpace(ModuleConfiguration.ServerBasePath) ? AppContext.BaseDirectory : ModuleConfiguration.ServerBasePath;
            return Path.GetFullPath(path, basePath);
        }

        private static string Normalize(string? value, string[] allowed, string name, List<string> errors)
        {
            var match = allowed.FirstOrDefault(item => item.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                errors.Add($"{name} 값 '{value}'는 {string.Join("|", allowed)} 중 하나여야 합니다");
                return value ?? "";
            }

            return match;
        }
    }
}
