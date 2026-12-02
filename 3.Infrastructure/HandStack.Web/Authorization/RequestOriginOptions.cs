using System.Collections.Generic;

namespace HandStack.Web.Authorization
{
    public class RequestOriginOptions
    {
        public const string SectionName = "AppSettings:Security:RequestOriginApiAccess";

        public bool Enabled { get; set; } = true;

        public bool AllowLoopback { get; set; } = true;

        public string HeaderName { get; set; } = "X-Api-Key";

        public bool IsPortComparison { get; set; } = false;

        public List<string> AllowedReferers { get; set; } = [];

        public List<string> ApiKeys { get; set; } = [];
    }
}
