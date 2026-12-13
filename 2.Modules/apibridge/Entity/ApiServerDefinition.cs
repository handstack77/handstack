using System;
using System.Collections.Generic;

using Newtonsoft.Json;

namespace apibridge.Entity
{
    public static class ManagementModes
    {
        public const string Process = "Process";
        public const string External = "External";
    }

    public static class LaunchTypes
    {
        public const string Source = "Source";
        public const string Executable = "Executable";
    }

    public static class RestartPolicies
    {
        public const string Never = "Never";
        public const string OnFailure = "OnFailure";
    }

    public class ApiServerDefinition
    {
        public string ServerID { get; set; } = "";

        public string Name { get; set; } = "";

        public bool Use { get; set; } = true;

        public string ManagementMode { get; set; } = ManagementModes.Process;

        public string LaunchType { get; set; } = LaunchTypes.Source;

        public string WorkingDirectory { get; set; } = "";

        public string SourceFile { get; set; } = "api.cs";

        public string ExecutablePath { get; set; } = "";

        public string Arguments { get; set; } = "";

        public string BindAddress { get; set; } = "127.0.0.1";

        public int Port { get; set; }

        public string BaseUrl { get; set; } = "";

        public Dictionary<string, string> Environment { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public string AdminToken { get; set; } = "";

        public bool AutoStart { get; set; }

        public string RestartPolicy { get; set; } = RestartPolicies.OnFailure;

        public int MaxRestartCount { get; set; } = 5;

        public int StartTimeoutSeconds { get; set; } = 60;

        public int StopTimeoutSeconds { get; set; } = 30;

        public int RequestTimeoutSeconds { get; set; }

        public List<string> RelayPathPrefixes { get; set; } = ["/api/"];

        public string Comment { get; set; } = "";

        [JsonIgnore]
        public string DefinitionFilePath { get; set; } = "";

        [JsonIgnore]
        public string ResolvedWorkingDirectory { get; set; } = "";

        [JsonIgnore]
        public string ResolvedBaseUrl { get; set; } = "";

        [JsonIgnore]
        public bool IsProcessMode => ManagementMode.Equals(ManagementModes.Process, StringComparison.OrdinalIgnoreCase);

        [JsonIgnore]
        public bool IsSourceLaunch => LaunchType.Equals(LaunchTypes.Source, StringComparison.OrdinalIgnoreCase);

        [JsonIgnore]
        public bool IsRestartOnFailure => RestartPolicy.Equals(RestartPolicies.OnFailure, StringComparison.OrdinalIgnoreCase);
    }

    public class ApiServerSnapshot
    {
        public string ServerID { get; set; } = "";

        public string Name { get; set; } = "";

        public bool Use { get; set; }

        public string ManagementMode { get; set; } = "";

        public string LaunchType { get; set; } = "";

        public string BaseUrl { get; set; } = "";

        public string Status { get; set; } = "";

        public bool Ready { get; set; }

        public int? Pid { get; set; }

        public bool LogCaptured { get; set; }

        public string Version { get; set; } = "";

        public string Environment { get; set; } = "";

        public string StartedAt { get; set; } = "";

        public long? UptimeSeconds { get; set; }

        public long? RequestsTotal { get; set; }

        public long? RequestsFailed { get; set; }

        public int? InFlight { get; set; }

        public double? WorkingSetMb { get; set; }

        public double? GcHeapMb { get; set; }

        public int? Threads { get; set; }

        public string Runtime { get; set; } = "";

        public string Os { get; set; } = "";

        public bool AutoStart { get; set; }

        public string RestartPolicy { get; set; } = "";

        public int RestartCount { get; set; }

        public int? LastExitCode { get; set; }

        public string LastError { get; set; } = "";

        public string LastCheckedAt { get; set; } = "";

        public string Comment { get; set; } = "";
    }

    public class ServerOperationResult
    {
        public string ServerID { get; set; } = "";

        public string Action { get; set; } = "";

        public bool Success { get; set; }

        public string Status { get; set; } = "";

        public string Message { get; set; } = "";
    }

    public class ApiServerProcessState
    {
        public string ServerID { get; set; } = "";

        public int Pid { get; set; }

        public DateTime ProcessStartTime { get; set; }

        public string LaunchType { get; set; } = "";

        public string BaseUrl { get; set; } = "";

        public DateTimeOffset StartedAt { get; set; }
    }
}
