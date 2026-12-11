using System;
using System.Collections.Generic;
using System.Linq;

using HandStack.Web;
using HandStack.Web.Extensions;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace transact.Entity
{
    public class ModuleConfigJson : ModuleSetting
    {
        public ModuleConfig ModuleConfig { get; set; }

        public ModuleConfigJson()
        {
            ModuleConfig = new ModuleConfig();
        }
    }

    public record ModuleConfig
    {
        public string AuthorizationKey { get; set; }

        public string SystemID { get; set; }

        public string BusinessServerUrl { get; set; }

        public int CircuitBreakResetSecond { get; set; }

        public bool IsTransactAggregate { get; set; }

        public bool IsTransactAggregateRolling { get; set; }

        public string TransactAggregateDeleteOldCronTime { get; set; }

        public bool IsDataMasking { get; set; }

        public string MaskingChar { get; set; }

        public string MaskingMethod { get; set; }

        public bool IsLogServer { get; set; }

        public bool IsValidationRequest { get; set; }

        public bool IsValidationGlobalID { get; set; }

        public List<string> BypassGlobalIDTransactions { get; set; }

        public bool IsAllowDynamicRequest { get; set; }

        public string ModuleBasePath { get; set; }

        public bool IsContractFileWatching { get; set; }

        public List<string> ContractBasePath { get; set; }

        public string TrustedProxyIP { get; set; }

        public bool HasTrustedCheckIP { get; set; }

        public bool UseApiAuthorize { get; set; }

        public string DynamicWorkflowTransaction { get; set; }

        public string DynamicWorkflowServices { get; set; }

        public List<string> BypassAuthorizeIP { get; set; }

        [JsonConverter(typeof(AvailableEnvironmentConverter))]
        public List<string> AvailableEnvironment { get; set; }

        public bool EnforceServerEnvironment { get; set; }

        public string LogServerUrl { get; set; }

        public bool IsCodeDataCache { get; set; }

        public int CodeDataCacheTimeout { get; set; }

        public string DatabaseContractPath { get; set; }

        public bool IsTransactionLogging { get; set; }

        public string ModuleLogFilePath { get; set; }

        public string TransactionAggregateBasePath { get; set; }

        public ExpiringList<PublicTransaction> PublicTransactions { get; set; }

        public Dictionary<string, string> RoutingCommandUri { get; set; }

        public Dictionary<string, List<string>> AllowRequestTransactions { get; set; }

        public List<string> AllowClientIP { get; set; }

        public McpDelegationOptions McpDelegation { get; set; } = new();

        public SecurityHardeningConfig SecurityHardening { get; set; }

        public ModuleConfig()
        {
            AuthorizationKey = "";
            SystemID = "";
            BusinessServerUrl = "";
            CircuitBreakResetSecond = 60;
            IsLogServer = false;
            IsTransactAggregate = false;
            IsTransactAggregateRolling = false;
            TransactAggregateDeleteOldCronTime = "0 1 * * *";
            IsDataMasking = false;
            IsValidationRequest = false;
            IsValidationGlobalID = false;
            BypassGlobalIDTransactions = [];
            IsAllowDynamicRequest = false;
            MaskingChar = "";
            MaskingMethod = "";
            ModuleBasePath = "";
            IsContractFileWatching = false;
            ContractBasePath = [];
            TrustedProxyIP = "";
            HasTrustedCheckIP = false;
            UseApiAuthorize = false;
            DynamicWorkflowTransaction = "";
            DynamicWorkflowServices = "";
            BypassAuthorizeIP = [];
            AvailableEnvironment = ["D"];
            LogServerUrl = "";
            IsCodeDataCache = true;
            CodeDataCacheTimeout = 20;
            DatabaseContractPath = "";
            IsTransactionLogging = false;
            ModuleLogFilePath = "";
            TransactionAggregateBasePath = "";
            PublicTransactions = [];
            RoutingCommandUri = [];
            AllowRequestTransactions = [];
            AllowClientIP = ["*"];
            SecurityHardening = new SecurityHardeningConfig();
        }
    }

    public record SecurityHardeningConfig
    {
        public bool EnforceRealClientIP { get; set; }

        public bool TrustedLocalhostBypass { get; set; }

        public bool LockdownMetadataEndpoints { get; set; }

        public RateLimitConfig RateLimit { get; set; }

        public int MaxDataMapSetCount { get; set; }
        public long MaxDecompressedBytes { get; set; }
        public int MaxRoutes { get; set; }

        public bool SanitizeErrorText { get; set; }

        public int RegexTimeoutMilliseconds { get; set; }

        public int MaxConcurrentPushTasks { get; set; }

        public bool EnforceWorkflowContractGuard { get; set; }

        public SecurityHardeningConfig()
        {
            EnforceRealClientIP = false;
            TrustedLocalhostBypass = true;
            LockdownMetadataEndpoints = false;
            RateLimit = new RateLimitConfig();
            MaxDataMapSetCount = 0;
            MaxDecompressedBytes = 0;
            MaxRoutes = 0;
            SanitizeErrorText = false;
            RegexTimeoutMilliseconds = 0;
            MaxConcurrentPushTasks = 0;
            EnforceWorkflowContractGuard = false;
        }
    }

    public record RateLimitConfig
    {
        public bool Enabled { get; set; }
        public int PerIpPerMinute { get; set; }
        public int PerTokenPerMinute { get; set; }

        public string Mode { get; set; }

        public RateLimitConfig()
        {
            Enabled = false;
            PerIpPerMinute = 600;
            PerTokenPerMinute = 1200;
            Mode = "AuditOnly";
        }
    }

    public class AvailableEnvironmentConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(List<string>);
        }

        public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
        {
            var token = JToken.Load(reader);
            if (token.Type == JTokenType.Array)
            {
                return token.ToObject<List<string>>();
            }
            else if (token.Type == JTokenType.String)
            {
                return token.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
            }

            return new List<string>() { "D" };
        }

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            if (value is List<string> list)
            {
                ArgumentNullException.ThrowIfNull(writer);

                writer.WriteValue(string.Join(",", list));
            }
        }
    }
}
