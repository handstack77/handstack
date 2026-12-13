using System;
using System.Collections.Generic;

using apibridge.Extensions;

using Serilog;

namespace apibridge.Entity
{
    public static class ModuleConfiguration
    {
        public static readonly string[] SupportedManagementActions = ["list", "status", "logs", "start", "stop", "restart", "drain", "resume"];

        public static bool IsConfigure = false;
        public static string ModuleID = "apibridge";
        public static string Version = "";
        public static string SystemID = "";
        public static string AuthorizationKey = "";
        public static List<string> AllowClientIP = [];
        public static bool IsBundledWithHost = false;
        public static string BusinessServerUrl = "";
        public static bool IsLogServer = false;
        public static string LogServerUrl = "";
        public static bool IsTransactionLogging = false;
        public static string ModuleLogFilePath = "";
        public static ILogger? ModuleLogger = null;
        public static bool IsContractFileWatching = true;
        public static readonly string[] ContractFileExtensions = [".abr"];
        public static readonly string ContractFileWatcherFilter = "*.abr|*.json";
        public static List<string> ContractBasePath = [];
        public static Dictionary<string, FileSyncManager> BridgeFileSyncManager = [];
        public static string ServerDefinitionPath = "";
        public static string ServerBasePath = "";
        public static string StateBasePath = "";
        public static string ServerLogBasePath = "";
        public static string DotNetExecutablePath = "dotnet";
        public static int HealthCheckIntervalSeconds = 10;
        public static int HealthCheckTimeoutSeconds = 3;
        public static int DefaultRequestTimeoutSeconds = 30;
        public static int MaxRequestTimeoutSeconds = 300;
        public static int MaxResponseBytes = 10485760;
        public static int BuildTimeoutSeconds = 300;
        public static int MaxLogLines = 2000;
        public static List<string> TransactionManagementActions = [.. SupportedManagementActions];

        public static bool IsContractFileExtension(string extension)
        {
            return Array.Exists(ContractFileExtensions, item => item.Equals(extension, StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsManagementActionAllowed(string action)
        {
            return TransactionManagementActions.Exists(item => item.Equals(action, StringComparison.OrdinalIgnoreCase));
        }
    }
}
