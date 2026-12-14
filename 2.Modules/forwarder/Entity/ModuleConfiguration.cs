using System.Collections.Generic;

namespace forwarder.Entity
{
    public static class ModuleConfiguration
    {
        public static bool IsConfigure = false;
        public static string ModuleID = "forwarder";
        public static string Version = "";
        public static string AuthorizationKey = "";
        public static bool IsBundledWithHost = false;
        public static string BusinessServerUrl = "";
        public static string ModuleBasePath = "";
        public static string ModuleFilePath = "";
        public static string ModuleLogFilePath = "";
        public static bool UseProxy = true;
        public static string ProxyServer = "";
        public static string ProxyUsername = "";
        public static string ProxyPassword = "";
        public static string ProxyBypass = "";
        public static bool IgnoreHTTPSErrors = false;
        public static bool AutomaticDecompression = false;
        public static int RequestTimeoutMS = 30000;
        public static int MaxRedirects = 10;
        public static Dictionary<string, string> ForwardUrls = [];
        public static List<string> AllowClientIP = ["*"];
        public static Dictionary<string, List<string>> ForwardCookies = [];
        public static bool LabContentSecurityPolicy = true;
    }
}
