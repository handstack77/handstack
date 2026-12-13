using System.Collections.Generic;

using HandStack.Web;

namespace wwwroot.Entity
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

        public List<string> SecretServerUrls { get; set; }

        public string BusinessServerUrl { get; set; }

        public string SystemVaultKey { get; set; }

        public string ContractRequestPath { get; set; }

        public string ContractBasePath { get; set; }

        public string WWWRootBasePath { get; set; }

        public string ModuleFilePath { get; set; }

        public bool IsModuleLogging { get; set; }

        public string ModuleLogFilePath { get; set; }

        public List<string> FileSyncTokens { get; set; }

        public CreateIDPolicyConfig CreateIDPolicy { get; set; }

        public string SharedFileConfigPath { get; set; }

        public DevAutoSignInConfig DevAutoSignIn { get; set; }

        public ModuleConfig()
        {
            AuthorizationKey = "";
            AllowClientIP = [];
            SecretServerUrls = [];
            BusinessServerUrl = "";
            SystemVaultKey = "";
            ContractRequestPath = "";
            ContractBasePath = "";
            WWWRootBasePath = "";
            ModuleFilePath = "";
            IsModuleLogging = false;
            ModuleLogFilePath = "";
            FileSyncTokens = [];
            CreateIDPolicy = new CreateIDPolicyConfig();
            SharedFileConfigPath = "";
            DevAutoSignIn = new DevAutoSignInConfig();
        }
    }

    public record CreateIDPolicyConfig
    {
        public bool Enabled { get; set; }

        public List<string> AllowedScreens { get; set; }

        public List<CreateIDAuthorizationKeyConfig> AuthorizationKeys { get; set; }

        public CreateIDPolicyConfig()
        {
            Enabled = false;
            AllowedScreens = [];
            AuthorizationKeys = [];
        }
    }

    public record CreateIDAuthorizationKeyConfig
    {
        public string Key { get; set; }

        public List<string> AllowedIPs { get; set; }

        public CreateIDAuthorizationKeyConfig()
        {
            Key = "";
            AllowedIPs = [];
        }
    }

    public record DevAutoSignInConfig
    {
        public string UserNo { get; set; }

        public string UserID { get; set; }

        public string UserName { get; set; }

        public string Email { get; set; }

        public List<string> Roles { get; set; }

        public string Celluar { get; set; }

        public string PositionName { get; set; }

        public string DepartmentName { get; set; }

        public string CompanyName { get; set; }

        public string BirthDate { get; set; }

        public string Gender { get; set; }

        public string Address { get; set; }

        public string ExtendOption { get; set; }

        public DevAutoSignInConfig()
        {
            UserNo = "";
            UserID = "";
            UserName = "";
            Email = "";
            Roles = [];
            Celluar = "";
            PositionName = "";
            DepartmentName = "";
            CompanyName = "";
            BirthDate = "";
            Gender = "";
            Address = "";
            ExtendOption = "";
        }
    }
}
