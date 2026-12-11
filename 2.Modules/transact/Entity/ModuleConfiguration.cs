using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using HandStack.Web;
using HandStack.Web.Extensions;
using transact.Extensions;

namespace transact.Entity
{
    public static class ModuleConfiguration
    {
        public static bool IsConfigure = false;
        public static string ModuleID = "transact";
        public static string Version = "";
        public static string AuthorizationKey = "";
        public static FrozenSet<string> AllowClientIP = new List<string>() { "*" }.ToFrozenSet();
        public static bool IsBundledWithHost = false;
        public static bool IsContractFileWatching = true;
        public static readonly string[] ContractFileExtensions = { ".json", ".txn" };
        public static readonly string ContractFileWatcherFilter = "*.json|*.txn";
        public static List<string> ContractBasePath = [];
        public static Dictionary<string, FileSyncManager> BusinessFileSyncManager = [];
        public static string BusinessServerUrl = "";
        public static bool IsTransactionLogging = false;
        public static string ModuleLogFilePath = "";
        public static string TransactionAggregateBasePath = "";
        public static int CircuitBreakResetSecond = 60;
        public static string ModuleBasePath = "";
        public static string DatabaseContractPath = "";
        public static bool IsValidationRequest = false;
        public static bool IsValidationGlobalID = false;
        public static FrozenSet<string> BypassGlobalIDTransactions = FrozenSet<string>.Empty;
        public static bool IsAllowDynamicRequest = false;
        public static bool IsLogServer = false;
        public static bool IsTransactAggregate = false;
        public static bool IsTransactAggregateRolling = false;
        public static string TransactAggregateDeleteOldCronTime = "0 1 * * *";
        public static bool IsDataMasking = false;
        public static char MaskingChar = '*';
        public static string MaskingMethod = "Syn";
        public static string LogServerUrl = "";
        public static string TrustedProxyIP = "";
        public static bool HasTrustedCheckIP = false;
        public static bool UseApiAuthorize = false;
        public static McpDelegationOptions McpDelegation = new();
        public static string DynamicWorkflowTransaction = "";
        public static string DynamicWorkflowServices = "";
        public static FrozenSet<string> BypassAuthorizeIP = FrozenSet<string>.Empty;
        public static string SystemID = "";
        public static FrozenSet<string> AvailableEnvironment = new List<string> { "D" }.ToFrozenSet();
        public static bool EnforceServerEnvironment = false;
        public static bool IsCodeDataCache = false;
        public static int CodeDataCacheTimeout = 20;
        public static FrozenDictionary<string, FrozenSet<string>> AllowRequestTransactions = FrozenDictionary<string, FrozenSet<string>>.Empty;
        public static ConcurrentDictionary<string, string> RoutingCommandUri = new();
        public static ExpiringList<PublicTransaction>? PublicTransactions = [];
        public static ExpiringList<string> RequestGlobalIDList = new(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(1));
        public static ConcurrentDictionary<string, byte> CacheKeys = new();

        public static SecurityHardeningConfig SecurityHardening = new();

        public static bool IsContractFileExtension(string extension)
        {
            return Array.Exists(ContractFileExtensions, item => item.Equals(extension, StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsServerEnvironment(string? environment)
        {
            return EnforceServerEnvironment == false || string.Equals(environment, GlobalConfiguration.RunningEnvironment, StringComparison.OrdinalIgnoreCase);
        }

        public static List<string> FindEnvironmentRoutingMismatches(IEnumerable<string> availableEnvironments, IEnumerable<string> routingKeys)
        {
            var result = new List<string>();
            var routingEnvironments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var routingKey in routingKeys)
            {
                var segments = routingKey.Split('|');
                if (segments.Length == 4)
                {
                    routingEnvironments.Add(segments[3]);
                }
            }

            var allowedEnvironments = new HashSet<string>(availableEnvironments, StringComparer.OrdinalIgnoreCase);
            foreach (var environment in allowedEnvironments.Where(item => routingEnvironments.Contains(item) == false).OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                result.Add($"AvailableEnvironment '{environment}'에 해당하는 RoutingCommandUri 키가 없어 이 환경의 거래는 실행 모듈로 라우팅되지 않습니다");
            }

            foreach (var environment in routingEnvironments.Where(item => allowedEnvironments.Contains(item) == false).OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                result.Add($"RoutingCommandUri 키의 환경 '{environment}'이 AvailableEnvironment에 없어 도달하지 않습니다");
            }

            return result;
        }
    }
}
