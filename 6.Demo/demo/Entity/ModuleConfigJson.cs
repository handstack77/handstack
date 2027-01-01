using HandStack.Web;

namespace demo.Entity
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
        public string SystemID { get; set; }

        public string AuthorizationKey { get; set; }

        public string BusinessServerUrl { get; set; }

        public string ModuleBasePath { get; set; }

        public string ModuleFilePath { get; set; }

        public string ModuleLogFilePath { get; set; }

        public ModuleConfig()
        {
            SystemID = "";
            AuthorizationKey = "";
            BusinessServerUrl = "";
            ModuleBasePath = "";
            ModuleFilePath = "";
            ModuleLogFilePath = "";
        }
    }
}
