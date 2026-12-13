using System.Collections.Generic;

using HandStack.Web;

namespace logger.Entity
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

        public List<string> AllowClientIP { get; set; }

        public string ModuleBasePath { get; set; }

        public string BusinessServerUrl { get; set; }

        public int LogDeleteRepeatSecond { get; set; }

        public int CircuitBreakResetSecond { get; set; }

        public int CircuitBreakFailureThreshold { get; set; }

        public string FallbackLogPath { get; set; }

        public List<DataSource> DataSource { get; set; }

        public ModuleConfig()
        {
            AuthorizationKey = "";
            AllowClientIP = [];
            ModuleBasePath = "";
            BusinessServerUrl = "";
            LogDeleteRepeatSecond = 43200;
            CircuitBreakResetSecond = 30;
            CircuitBreakFailureThreshold = 5;
            FallbackLogPath = "../log/logger/fallback";
            DataSource = [];
        }
    }
}
