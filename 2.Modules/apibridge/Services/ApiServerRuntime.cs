using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

using apibridge.Entity;

using Newtonsoft.Json.Linq;

namespace apibridge.Services
{
    public static class ServerStatuses
    {
        public const string Stopped = "Stopped";
        public const string Starting = "Starting";
        public const string Running = "Running";
        public const string Draining = "Draining";
        public const string Stopping = "Stopping";
        public const string Failed = "Failed";
        public const string Unreachable = "Unreachable";
    }

    public sealed class ApiServerRuntime(ApiServerDefinition definition) : IDisposable
    {
        private readonly object consoleLock = new();
        private StreamWriter? consoleWriter;

        public string ServerID { get; } = definition.ServerID;

        public ApiServerDefinition Definition { get; set; } = definition;

        public Process? Process { get; set; }

        public bool OwnsProcess { get; set; }

        public int? Pid { get; set; }

        public DateTimeOffset? StartedAt { get; set; }

        public string Status { get; set; } = ServerStatuses.Stopped;

        public bool Ready { get; set; }

        public string LastError { get; set; } = "";

        public int? LastExitCode { get; set; }

        public int RestartCount { get; set; }

        public List<DateTimeOffset> RestartTimes { get; } = [];

        public bool StopRequested { get; set; }

        public bool IsStarting { get; set; }

        public int Generation { get; set; }

        public DateTimeOffset? LastCheckedAt { get; set; }

        public JObject? LastStatus { get; set; }

        public SemaphoreSlim OperationLock { get; } = new(1, 1);

        public bool IsProcessAlive()
        {
            var process = Process;
            if (process == null)
            {
                return false;
            }

            try
            {
                return process.HasExited == false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        public void WriteConsole(string logFilePath, string stream, string? line)
        {
            if (line == null)
            {
                return;
            }

            lock (consoleLock)
            {
                try
                {
                    if (consoleWriter == null)
                    {
                        var directory = Path.GetDirectoryName(logFilePath);
                        if (string.IsNullOrWhiteSpace(directory) == false)
                        {
                            Directory.CreateDirectory(directory);
                        }

                        var fileStream = new FileStream(logFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                        consoleWriter = new StreamWriter(fileStream) { AutoFlush = true };
                    }

                    consoleWriter.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{stream}] {line}");
                }
                catch (IOException)
                {
                    consoleWriter?.Dispose();
                    consoleWriter = null;
                }
            }
        }

        public void Dispose()
        {
            lock (consoleLock)
            {
                consoleWriter?.Dispose();
                consoleWriter = null;
            }

            OperationLock.Dispose();
        }
    }
}
