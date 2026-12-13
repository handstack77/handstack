using System.Collections.Generic;

using HandStack.Web;

namespace apibridge.Entity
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
        public string SystemID { get; set; } = "";

        public string AuthorizationKey { get; set; } = "";

        public string BusinessServerUrl { get; set; } = "";

        public bool IsLogServer { get; set; }

        public string LogServerUrl { get; set; } = "";

        public bool IsTransactionLogging { get; set; }

        public string ModuleLogFilePath { get; set; } = "";

        public bool IsContractFileWatching { get; set; } = true;

        public List<string> ContractBasePath { get; set; } = [];

        public string ServerDefinitionPath { get; set; } = "../contracts/apibridge/servers";

        public string ServerBasePath { get; set; } = "../apiservers";

        public string StateBasePath { get; set; } = "../tmp/apibridge/state";

        public string ServerLogBasePath { get; set; } = "../log/apibridge/servers";

        public string DotNetExecutablePath { get; set; } = "dotnet";

        public int HealthCheckIntervalSeconds { get; set; } = 10;

        public int HealthCheckTimeoutSeconds { get; set; } = 3;

        public int DefaultRequestTimeoutSeconds { get; set; } = 30;

        public int MaxRequestTimeoutSeconds { get; set; } = 300;

        public int MaxResponseBytes { get; set; } = 10485760;

        public int BuildTimeoutSeconds { get; set; } = 300;

        public int MaxLogLines { get; set; } = 2000;

        public List<string>? TransactionManagementActions { get; set; }

        public List<string> AllowClientIP { get; set; } = [];

        public List<string> EventAction { get; set; } = [];

        public List<string> SubscribeAction { get; set; } = [];
    }
}
