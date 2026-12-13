using System;
using System.Collections.Generic;

namespace apibridge.Entity
{
    public static class BridgeMapKinds
    {
        public const string Request = "request";
        public const string Management = "management";
    }

    public class BridgeMap
    {
        public string ApplicationID { get; set; } = "";

        public string ProjectID { get; set; } = "";

        public string TransactionID { get; set; } = "";

        public string ID { get; set; } = "";

        public int Seq { get; set; }

        public string CommandID { get; set; } = "";

        public string Kind { get; set; } = BridgeMapKinds.Request;

        public bool Use { get; set; } = true;

        public string Description { get; set; } = "";

        public bool TransactionLog { get; set; }

        public int Timeout { get; set; }

        public string ServerID { get; set; } = "";

        public string Method { get; set; } = "GET";

        public string Path { get; set; } = "";

        public Dictionary<string, string> QueryStrings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public string BodyType { get; set; } = "";

        public string ContentType { get; set; } = "application/json";

        public string Body { get; set; } = "";

        public string Action { get; set; } = "";

        public List<BridgeOutputMap> Outputs { get; set; } = [];

        public List<BridgeParameterMap> Parameters { get; set; } = [];

        public DateTime ModifiedAt { get; set; }

        public string QueryID => $"{ApplicationID}|{ProjectID}|{TransactionID}|{CommandID}";
    }

    public class BridgeOutputMap
    {
        public string Type { get; set; } = "";

        public string Path { get; set; } = "";
    }

    public class BridgeParameterMap
    {
        public string Name { get; set; } = "";

        public string DbType { get; set; } = "String";

        public int Length { get; set; } = -1;

        public string DefaultValue { get; set; } = "NULL";

        public bool Required { get; set; }
    }
}
