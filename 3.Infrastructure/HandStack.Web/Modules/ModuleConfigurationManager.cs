using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.Entity;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HandStack.Web.Modules
{
    public class ModuleConfigurationManager : IModuleConfigurationManager
    {
        private static readonly HttpClient ModuleHttpClient = new() { Timeout = TimeSpan.FromSeconds(3) };
        private static readonly JsonSerializerSettings ModuleJsonSerializerSettings = new()
        {
            Converters = { new StringOrArrayConverter() }
        };

        public IEnumerable<ModuleInfo> GetModules()
        {
            List<ModuleInfo> modules = [];
            if (string.IsNullOrWhiteSpace(GlobalConfiguration.LoadModuleBasePath))
            {
                GlobalConfiguration.LoadModuleBasePath = PathExtensions.Combine(GlobalConfiguration.EntryBasePath, @"modules");
            }

            if (Directory.Exists(GlobalConfiguration.LoadModuleBasePath) == false)
            {
                Directory.CreateDirectory(GlobalConfiguration.LoadModuleBasePath);
            }

            var moduleSettingFile = "module.json";
            foreach (var moduleBasePath in Directory.GetDirectories(GlobalConfiguration.LoadModuleBasePath))
            {
                var directoryInfo = new DirectoryInfo(moduleBasePath);
                var moduleEntry = GlobalConfiguration.ModuleNames.Find((item) =>
                {
                    return item.Split('|')[0].Trim() == directoryInfo.Name;
                });

                if (!string.IsNullOrWhiteSpace(moduleEntry))
                {
                    var moduleID = directoryInfo.Name;
                    DefaultModuleConfigJson? module = null;
                    var moduleSettingFilePath = PathExtensions.Combine(moduleBasePath, moduleSettingFile);
                    if (moduleEntry.IndexOf('|') > -1)
                    {
                        var parts = moduleEntry.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        if (parts.Length < 2)
                        {
                            Console.WriteLine($"moduleID: {moduleID} 설정 URI 확인 필요.");
                            continue;
                        }

                        var fileUri = parts[1];

                        if (fileUri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true || fileUri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true)
                        {
                            try
                            {
                                using var request = new HttpRequestMessage(HttpMethod.Get, fileUri);

                                request.Headers.Add("HandStack-MachineID", GlobalConfiguration.HardwareID);
                                request.Headers.Add("HandStack-IP", GlobalConfiguration.ServerLocalIP);
                                request.Headers.Add("HandStack-HostName", GlobalConfiguration.HostName);
                                request.Headers.Add("HandStack-Environment", GlobalConfiguration.RunningEnvironment);

                                using var response = ModuleHttpClient.Send(request);
                                response.EnsureSuccessStatusCode();

                                var secretData = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                                var keyItem = JsonConvert.DeserializeObject<KeyItem>(secretData)!;
                                var content = keyItem.IsEncryption.ToBoolean() == true ? keyItem.Value.DecryptAES(keyItem.Key.PadRight(32, '0').SubstringSafe(0, 32)) : keyItem.Value;

                                module = JsonConvert.DeserializeObject<DefaultModuleConfigJson>(content, ModuleJsonSerializerSettings);
                            }
                            catch (Exception exception)
                            {
                                Console.WriteLine($"moduleID: {moduleID} 설정 URI 조회 실패: {exception.Message}");
                            }
                        }
                        else if (File.Exists(fileUri) == true)
                        {
                            moduleSettingFilePath = fileUri;

                            if (File.Exists(moduleSettingFilePath) == true)
                            {
                                var content = PlatformSettings.ReadAllText(moduleSettingFilePath);
                                module = JsonConvert.DeserializeObject<DefaultModuleConfigJson>(content, ModuleJsonSerializerSettings);
                            }
                        }
                    }
                    else if (File.Exists(moduleSettingFilePath) == true)
                    {
                        var content = PlatformSettings.ReadAllText(moduleSettingFilePath);
                        module = JsonConvert.DeserializeObject<DefaultModuleConfigJson>(content, ModuleJsonSerializerSettings);
                    }

                    if (module != null)
                    {
                        var moduleInfo = new ModuleInfo
                        {
                            ModuleID = moduleID,
                            BasePath = moduleBasePath,
                            ModuleSettingFilePath = moduleSettingFilePath,
                            Name = moduleID,
                            Version = Version.Parse(module.Version.ToString()),
                            IsBundledWithHost = module.IsBundledWithHost,
                            IsCopyContract = module.IsCopyContract,
                            IsPurgeContract = module.IsPurgeContract
                        };

                        if (module.ModuleConfig?.ContractBasePath != null)
                        {
                            moduleInfo.ContractBasePath = [.. module.ModuleConfig.ContractBasePath];
                        }

                        if (module.ModuleConfig?.EventAction != null)
                        {
                            moduleInfo.EventAction = [.. module.ModuleConfig.EventAction];
                        }

                        if (module.ModuleConfig?.SubscribeAction != null)
                        {
                            moduleInfo.SubscribeAction = [.. module.ModuleConfig.SubscribeAction];
                        }

                        if (module.LoadPassAssemblyPath != null)
                        {
                            var keyValues = new List<string>(module.LoadPassAssemblyPath.Count);
                            foreach (var item in module.LoadPassAssemblyPath)
                            {
                                var passAssemblyPath = PathExtensions.Join(moduleBasePath, item);
                                keyValues.Add(passAssemblyPath);
                            }

                            moduleInfo.LoadPassAssemblyPath = keyValues;
                        }

                        modules.Add(moduleInfo);
                    }
                    else
                    {
                        Console.WriteLine($"moduleID: {moduleID} 설정 경로 확인 필요.");
                    }
                }
            }

            return modules;
        }
    }

    public class DefaultModuleConfigJson : ModuleSetting
    {
        public List<string> LoadPassAssemblyPath { get; set; }

        public DefaultModuleConfig ModuleConfig { get; set; }

        public DefaultModuleConfigJson()
        {
            ModuleConfig = new DefaultModuleConfig();
            LoadPassAssemblyPath = [];
        }
    }

    public class DefaultModuleConfig
    {
        public List<string> ContractBasePath { get; set; }

        public List<string> EventAction { get; set; }

        public List<string> SubscribeAction { get; set; }

        public DefaultModuleConfig()
        {
            ContractBasePath = [];
            EventAction = [];
            SubscribeAction = [];
        }
    }

    public class StringOrArrayConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(List<string>);
        }

#pragma warning disable CS8765
        public override object? ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
#pragma warning restore CS8765
        {
            var token = JToken.Load(reader);
            if (token.Type == JTokenType.Array)
            {
                return token.ToObject<List<string>>();
            }
            return new List<string> { token.ToString() };
        }

#pragma warning disable CS8765
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
#pragma warning restore CS8765
        {
            ArgumentNullException.ThrowIfNull(value);
            ArgumentNullException.ThrowIfNull(writer);

            var list = (List<string>)value;
            if (list.Count == 1)
            {
                writer.WriteValue(list[0]);
            }
            else
            {
                writer.WriteStartArray();
                foreach (var item in list)
                {
                    writer.WriteValue(item);
                }
                writer.WriteEndArray();
            }
        }
    }
}


